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
    private int _shutdownRequested;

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

    /// <summary>
    /// True once <see cref="ShutdownAsync"/> has been requested. Once set, start
    /// and restart requests are permanently refused so the application can exit
    /// without ever launching an orphaned inference process.
    /// </summary>
    public bool IsShutdownRequested => Volatile.Read(ref _shutdownRequested) != 0;

    /// <summary>
    /// True while a managed process handle is attached — including processes left
    /// behind by a failed startup — meaning closing the application would orphan
    /// a live inference server unless a shutdown is performed.
    /// </summary>
    public bool HasManagedProcess => _process is not null;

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
            EmitClassifiedLog(ServerLogStream.StandardError, "A lifecycle operation is already in progress; the start request was ignored.", ServerLogCategory.Warning);
            return;
        }

        try
        {
            if (IsShutdownRequested)
            {
                EmitClassifiedLog(ServerLogStream.StandardError, "Application shutdown has been requested; the start request was ignored.", ServerLogCategory.Warning);
                return;
            }

            if (State is ServerState.Starting or ServerState.Running or ServerState.Stopping)
            {
                EmitClassifiedLog(ServerLogStream.StandardError, "The server is already running or transitioning; the start request was ignored.", ServerLogCategory.Warning);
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
            EmitClassifiedLog(ServerLogStream.StandardError, "A lifecycle operation is already in progress; the stop request was ignored.", ServerLogCategory.Warning);
            return;
        }

        try
        {
            if (State is not (ServerState.Running or ServerState.Starting))
            {
                EmitClassifiedLog(ServerLogStream.StandardOutput, "The server is not running; nothing to stop.", ServerLogCategory.Informational);
                return;
            }

            await StopCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    /// <summary>
    /// Permanently shuts down the managed inference server so the owning
    /// application can exit without orphaning the process. Duplicate calls are
    /// no-ops: the shutdown is serialized against every other lifecycle
    /// operation, start and restart requests are refused afterwards, and the
    /// output pump and cancellation resources are released exactly once.
    /// </summary>
    public async Task ShutdownAsync()
    {
        if (Interlocked.Exchange(ref _shutdownRequested, 1) != 0)
        {
            // A shutdown operation is already under way or completed.
            return;
        }

        // Serialize against any in-flight lifecycle operation so shutdown can
        // never race with a concurrent start, stop or restart.
        await _operationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_process is not null)
            {
                // Graceful stop with the configured grace period and forced
                // termination fallback — the same mechanism as StopAsync.
                await StopCoreAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            StopOutputPump();
            _operationGate.Release();
        }
    }

    /// <summary>Stops the managed server when running, then starts it again.</summary>
    public async Task RestartAsync(CancellationToken cancellationToken = default)
    {
        if (!await _operationGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            EmitClassifiedLog(ServerLogStream.StandardError, "A lifecycle operation is already in progress; the restart request was ignored.", ServerLogCategory.Warning);
            return;
        }

        try
        {
            if (IsShutdownRequested)
            {
                EmitClassifiedLog(ServerLogStream.StandardError, "Application shutdown has been requested; the restart request was ignored.", ServerLogCategory.Warning);
                return;
            }

            if (State is ServerState.Starting or ServerState.Stopping)
            {
                EmitClassifiedLog(ServerLogStream.StandardError, "The server is transitioning; the restart request was ignored.", ServerLogCategory.Warning);
                return;
            }

            if (State == ServerState.Running)
            {
                await StopCoreAsync(cancellationToken).ConfigureAwait(false);
                if (State == ServerState.Failed)
                {
                    EmitClassifiedLog(ServerLogStream.StandardError, "Restart aborted because the server could not be stopped.", ServerLogCategory.Error);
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
        // 0. Clean up any managed process left behind by a previous failed
        // startup (for example a readiness timeout) so recovery via Start or
        // Restart does not collide with the still-running leftover process.
        if (_process is not null)
        {
            EmitClassifiedLog(
                ServerLogStream.StandardOutput,
                "Stopping a managed process left behind by a previous failed startup before launching a new one.",
                ServerLogCategory.Informational);
            await StopCoreAsync(cancellationToken).ConfigureAwait(false);
        }

        // 1. Validate configuration, executables, model file and port.
        var validation = _validator.Validate(_settings);
        if (validation.Warnings is { Count: > 0 } warnings)
        {
            foreach (var warning in warnings)
            {
                EmitClassifiedLog(ServerLogStream.StandardError, $"Pre-launch validation warning: {warning}", ServerLogCategory.Warning);
            }
        }

        if (!validation.IsValid)
        {
            foreach (var issue in validation.Issues)
            {
                EmitClassifiedLog(ServerLogStream.StandardError, $"Pre-launch validation failed: {issue}", ServerLogCategory.Error);
            }

            SetState(ServerState.Failed);
            return;
        }

        // 2. Report competing external processes. Never terminate or adopt them.
        var external = _externalScanner.ScanRunningInferenceProcesses();
        if (external.Count > 0)
        {
            EmitClassifiedLog(
                ServerLogStream.StandardError,
                $"Detected {external.Count} externally launched inference process(es): " +
                string.Join(", ", external.Select(info => $"PID {info.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)} ({info.ExecutableName})")) +
                ". They were not started, modified or stopped by this application.",
                ServerLogCategory.Warning);
        }

        if (IsSimulated)
        {
            EmitClassifiedLog(ServerLogStream.StandardOutput, "SIMULATED operation: no real llama-server process is started on this platform.", ServerLogCategory.Informational);
        }

        var arguments = LaunchCommandBuilder.BuildArguments(_settings);
        var environment = LaunchCommandBuilder.BuildEnvironment(_settings);
        var executablePreview = string.IsNullOrWhiteSpace(_settings.LlamaServerPath)
            ? InferenceServerSettings.UnsetExecutablePlaceholder
            : _settings.LlamaServerPath;
        EmitClassifiedLog(
            ServerLogStream.StandardOutput,
            $"Launch command: {executablePreview} {string.Join(" ", arguments)}",
            ServerLogCategory.Informational);

        SetState(ServerState.Starting);

        // 3. Launch with structured arguments — never through a shell.
        IInferenceProcess process;
        try
        {
            process = _runner.Start(_settings.LlamaServerPath!, arguments, environment, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            EmitClassifiedLog(ServerLogStream.StandardError, $"Failed to launch the server: {e.Message}", ServerLogCategory.Error);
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
                EmitClassifiedLog(
                    ServerLogStream.StandardError,
                    $"The server process exited during startup with code {process.ExitCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"} before the API became ready.",
                    ServerLogCategory.Error);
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
                EmitClassifiedLog(ServerLogStream.StandardError, $"Readiness probe error: {e.Message}", ServerLogCategory.Warning);
            }

            if (ready)
            {
                EmitClassifiedLog(ServerLogStream.StandardOutput, $"API ready at {LaunchCommandBuilder.BuildEndpoint(_settings)}.", ServerLogCategory.Informational);
                SetState(ServerState.Running);
                return;
            }

            if (stopwatch.Elapsed >= _readinessTimeout)
            {
                EmitClassifiedLog(
                    ServerLogStream.StandardError,
                    $"The server API did not become ready within {_readinessTimeout.TotalSeconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture)} s.",
                    ServerLogCategory.Error);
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
            EmitClassifiedLog(ServerLogStream.StandardError, $"Failed to stop the server: {e.Message}", ServerLogCategory.Error);
            SetState(ServerState.Failed);
            return;
        }

        StopOutputPump();

        if (exitCode.HasValue)
        {
            EmitClassifiedLog(
                ServerLogStream.StandardOutput,
                $"The server stopped with exit code {exitCode.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}.",
                ServerLogCategory.Informational);
            SetState(ServerState.Stopped);
        }
        else
        {
            EmitClassifiedLog(ServerLogStream.StandardError, "The server did not exit within the grace period; it may still be shutting down.", ServerLogCategory.Error);
            SetState(ServerState.Failed);
        }
    }

    private void OnProcessExited(object? sender, int exitCode)
    {
        if (!ReferenceEquals(_process, sender))
        {
            return;
        }

        // The managed process is gone; the controller no longer owns one.
        _process = null;

        // Unexpected termination while managed: report and enter the failed state.
        EmitClassifiedLog(
            ServerLogStream.StandardError,
            $"The server process terminated unexpectedly with exit code {exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture)}.",
            ServerLogCategory.Error);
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
                    EmitClassifiedLog(ServerLogStream.StandardError, $"Server output stream error: {e.Message}", ServerLogCategory.Error);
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

    /// <summary>
    /// Emits a line produced by the managed process. Severity is classified from
    /// the line content: llama.cpp writes ordinary informational messages to
    /// stderr, so the stream alone must never imply an error.
    /// </summary>
    private void EmitLog(ServerLogStream stream, string text)
    {
        EmitClassifiedLog(stream, text, ServerLogClassifier.Classify(stream, text));
    }

    /// <summary>
    /// Emits a line whose severity this application already knows, such as
    /// lifecycle notices it generates itself.
    /// </summary>
    private void EmitClassifiedLog(ServerLogStream stream, string text, ServerLogCategory category)
    {
        // Secrets are redacted at the single point where log lines are produced,
        // so no consumer can observe the API key.
        var line = new ServerLogLine(DateTimeOffset.UtcNow, stream, SecretRedactor.Redact(text, _settings.ApiKey), category);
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