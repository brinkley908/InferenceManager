using System.Diagnostics;

namespace InferenceManager.Core;

/// <summary>
/// Platform-independent orchestrator for the managed inference server. Owns the
/// server lifecycle: pre-launch validation, competing-process detection,
/// structured process launch, API readiness detection, output capture with
/// secret redaction, and graceful shutdown. Contains no Avalonia types and no
/// shell execution.
/// </summary>
public sealed class InferenceServerController : IDisposable
{
    private readonly InferenceServerSettings _settings;
    private readonly IProcessRunner _runner;
    private readonly IServerReadinessProbe _readinessProbe;
    private readonly IExternalInferenceProcessScanner _externalScanner;
    private readonly PreLaunchValidator _validator;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly object _stateGuard = new();
    private readonly TimeSpan _readinessTimeout;
    private readonly TimeSpan _readinessPollInterval;
    private readonly TimeSpan _stopGracePeriod;

    private ServerState _state = ServerState.Stopped;
    private IInferenceProcess? _process;
    private CancellationTokenSource? _outputPumpCts;

    public InferenceServerController(
        InferenceServerSettings settings,
        IProcessRunner runner,
        IServerReadinessProbe readinessProbe,
        IExternalInferenceProcessScanner? externalScanner = null,
        IPortAvailabilityChecker? portChecker = null,
        Func<string, bool>? fileExists = null,
        bool checkPortAvailability = true,
        TimeSpan? readinessTimeout = null,
        TimeSpan? readinessPollInterval = null,
        TimeSpan? stopGracePeriod = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _readinessProbe = readinessProbe ?? throw new ArgumentNullException(nameof(readinessProbe));
        _externalScanner = externalScanner ?? NoExternalProcessScanner.Instance;

        // Relaxed pre-launch validation is tied exclusively to the simulated
        // process runner, never to settings or callers, so real (Linux)
        // operation keeps every validation requirement.
        _validator = new PreLaunchValidator(
            portChecker,
            fileExists,
            checkPortAvailability && !runner.IsSimulated,
            simulatedOperation: runner.IsSimulated);
        _readinessTimeout = readinessTimeout ?? TimeSpan.FromSeconds(60);
        _readinessPollInterval = readinessPollInterval ?? TimeSpan.FromMilliseconds(200);
        _stopGracePeriod = stopGracePeriod ?? TimeSpan.FromSeconds(10);
    }

    /// <summary>Current lifecycle state of the managed server.</summary>
    public ServerState State => _state;

    /// <summary>True when the underlying process runner simulates operation.</summary>
    public bool IsSimulated => _runner.IsSimulated;

    public event Action<ServerState>? StateChanged;

    /// <summary>Server output lines with secrets already redacted.</summary>
    public event Action<ServerLogLine>? LogLineReceived;

    /// <summary>
    /// Starts the managed server. Duplicate starts and starts while another
    /// lifecycle operation is in progress are ignored and reported through the
    /// log event; nothing is ever started twice.
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (!await _operationGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            EmitLog(ServerLogStream.StandardError, "A lifecycle operation is already in progress; the start request was ignored.");
            return;
        }

        try
        {
            if (State is ServerState.Starting or ServerState.Running or ServerState.Stopping)
            {
                EmitLog(ServerLogStream.StandardError, "The server is already running or transitioning; the start request was ignored.");
                return;
            }

            await StartCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    /// <summary>Gracefully stops the managed server, escalating if it ignores the request.</summary>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (!await _operationGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            EmitLog(ServerLogStream.StandardError, "A lifecycle operation is already in progress; the stop request was ignored.");
            return;
        }

        try
        {
            if (State is not (ServerState.Running or ServerState.Starting))
            {
                EmitLog(ServerLogStream.StandardOutput, "The server is not running; nothing to stop.");
                return;
            }

            await StopCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    /// <summary>Stops the managed server when running, then starts it again.</summary>
    public async Task RestartAsync(CancellationToken cancellationToken = default)
    {
        if (!await _operationGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            EmitLog(ServerLogStream.StandardError, "A lifecycle operation is already in progress; the restart request was ignored.");
            return;
        }

        try
        {
            if (State is ServerState.Starting or ServerState.Stopping)
            {
                EmitLog(ServerLogStream.StandardError, "The server is transitioning; the restart request was ignored.");
                return;
            }

            if (State == ServerState.Running)
            {
                await StopCoreAsync(cancellationToken).ConfigureAwait(false);
                if (State == ServerState.Failed)
                {
                    EmitLog(ServerLogStream.StandardError, "Restart aborted because the server could not be stopped.");
                    return;
                }
            }

            await StartCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private async Task StartCoreAsync(CancellationToken cancellationToken)
    {
        // 1. Validate configuration, executables, model file and port.
        var validation = _validator.Validate(_settings);
        if (!validation.IsValid)
        {
            foreach (var issue in validation.Issues)
            {
                EmitLog(ServerLogStream.StandardError, $"Pre-launch validation failed: {issue}");
            }

            SetState(ServerState.Failed);
            return;
        }

        // 2. Report competing external processes. Never terminate or adopt them.
        var external = _externalScanner.ScanRunningInferenceProcesses();
        if (external.Count > 0)
        {
            EmitLog(
                ServerLogStream.StandardError,
                $"Detected {external.Count} externally launched inference process(es): " +
                string.Join(", ", external.Select(info => $"PID {info.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)} ({info.ExecutableName})")) +
                ". They were not started, modified or stopped by this application.");
        }

        if (IsSimulated)
        {
            EmitLog(ServerLogStream.StandardOutput, "SIMULATED operation: no real llama-server process is started on this platform.");
        }

        var arguments = LaunchCommandBuilder.BuildArguments(_settings);
        var environment = LaunchCommandBuilder.BuildEnvironment(_settings);
        var executablePreview = string.IsNullOrWhiteSpace(_settings.LlamaServerPath)
            ? InferenceServerSettings.UnsetExecutablePlaceholder
            : _settings.LlamaServerPath;
        EmitLog(
            ServerLogStream.StandardOutput,
            $"Launch command: {executablePreview} {string.Join(" ", arguments)}");

        SetState(ServerState.Starting);

        // 3. Launch with structured arguments — never through a shell.
        IInferenceProcess process;
        try
        {
            process = _runner.Start(_settings.LlamaServerPath!, arguments, environment, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            EmitLog(ServerLogStream.StandardError, $"Failed to launch the server: {e.Message}");
            SetState(ServerState.Failed);
            return;
        }

        _process = process;
        process.Exited += OnProcessExited;

        StartOutputPump(process);

        // 4. Wait for API readiness.
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (process.HasExited)
            {
                EmitLog(
                    ServerLogStream.StandardError,
                    $"The server process exited during startup with code {process.ExitCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"} before the API became ready.");
                SetState(ServerState.Failed);
                return;
            }

            var ready = false;
            try
            {
                ready = await _readinessProbe.IsReadyAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                EmitLog(ServerLogStream.StandardError, $"Readiness probe error: {e.Message}");
            }

            if (ready)
            {
                EmitLog(ServerLogStream.StandardOutput, $"API ready at {LaunchCommandBuilder.BuildEndpoint(_settings)}.");
                SetState(ServerState.Running);
                return;
            }

            if (stopwatch.Elapsed >= _readinessTimeout)
            {
                EmitLog(
                    ServerLogStream.StandardError,
                    $"The server API did not become ready within {_readinessTimeout.TotalSeconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture)} s.");
                SetState(ServerState.Failed);
                return;
            }

            await Task.Delay(_readinessPollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task StopCoreAsync(CancellationToken cancellationToken)
    {
        SetState(ServerState.Stopping);

        var process = _process;
        if (process is null)
        {
            SetState(ServerState.Stopped);
            return;
        }

        _process = null;
        process.Exited -= OnProcessExited;

        int? exitCode;
        try
        {
            exitCode = await process.StopAsync(_stopGracePeriod, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            EmitLog(ServerLogStream.StandardError, $"Failed to stop the server: {e.Message}");
            SetState(ServerState.Failed);
            return;
        }

        StopOutputPump();

        if (exitCode.HasValue)
        {
            EmitLog(
                ServerLogStream.StandardOutput,
                $"The server stopped with exit code {exitCode.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}.");
            SetState(ServerState.Stopped);
        }
        else
        {
            EmitLog(ServerLogStream.StandardError, "The server did not exit within the grace period; it may still be shutting down.");
            SetState(ServerState.Failed);
        }
    }

    private void OnProcessExited(object? sender, int exitCode)
    {
        if (!ReferenceEquals(_process, sender))
        {
            return;
        }

        // Unexpected termination while managed: report and enter the failed state.
        EmitLog(
            ServerLogStream.StandardError,
            $"The server process terminated unexpectedly with exit code {exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture)}.");
        SetState(ServerState.Failed);
    }

    private void StartOutputPump(IInferenceProcess process)
    {
        var cts = new CancellationTokenSource();
        _outputPumpCts = cts;

        _ = Task.Run(
            async () =>
            {
                try
                {
                    await process.PumpOutputAsync(CaptureLineAsync, cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Normal termination of the output pump.
                }
                catch (Exception e)
                {
                    EmitLog(ServerLogStream.StandardError, $"Server output stream error: {e.Message}");
                }
            },
            CancellationToken.None);
    }

    private void StopOutputPump()
    {
        var cts = Interlocked.Exchange(ref _outputPumpCts, null);
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private Task CaptureLineAsync(ServerLogStream stream, string text)
    {
        EmitLog(stream, text);
        return Task.CompletedTask;
    }

    private void EmitLog(ServerLogStream stream, string text)
    {
        // Secrets are redacted at the single point where log lines are produced,
        // so no consumer can observe the API key.
        var line = new ServerLogLine(DateTimeOffset.UtcNow, stream, SecretRedactor.Redact(text, _settings.ApiKey));
        LogLineReceived?.Invoke(line);
    }

    private void SetState(ServerState newState)
    {
        lock (_stateGuard)
        {
            if (_state == newState)
            {
                return;
            }

            _state = newState;
        }

        StateChanged?.Invoke(newState);
    }

    public void Dispose()
    {
        StopOutputPump();
        _operationGate.Dispose();
    }
}