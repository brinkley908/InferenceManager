using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace InferenceManager.Core;

/// <summary>
/// Process runner used on platforms where a real llama.cpp process cannot run.
/// It never executes anything; it simulates the server lifecycle so the
/// application remains usable for development and automated tests, and it
/// clearly identifies simulated operation to UI consumers.
/// </summary>
public sealed class SimulatedProcessRunner : IProcessRunner
{
    private readonly ConcurrentQueue<SimulatedProcess> _launched = new();

    public bool IsSimulated => true;

    /// <summary>
    /// When true (default), the simulated process emits a scripted startup
    /// sequence and can be stopped explicitly. When false, output is produced
    /// only by explicit writes, which lets tests drive timing deterministically.
    /// </summary>
    public bool AutoEmit { get; set; } = true;

    /// <summary>All processes handed out by this runner, in launch order.</summary>
    public IReadOnlyList<SimulatedProcess> LaunchedProcesses => _launched.ToArray();

    public IInferenceProcess Start(
        string executable,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Nothing is ever executed here, so a configured executable is not
        // required in simulated mode; an empty path is recorded as-is.
        var process = new SimulatedProcess(executable, arguments, AutoEmit);
        _launched.Enqueue(process);
        return process;
    }
}

/// <summary>Simulated inference server process. Never touches the operating system.</summary>
public sealed class SimulatedProcess : IInferenceProcess
{
    private static readonly System.TimeZoneInfo _utc = System.TimeZoneInfo.Utc;

    private readonly string _executable;
    private readonly IReadOnlyList<string> _arguments;
    private readonly bool _autoEmit;
    private readonly ConcurrentQueue<(ServerLogStream Stream, string Text)> _pending = new();
    private readonly SemaphoreSlim _dataSignal = new(0);
    private readonly System.Threading.Tasks.TaskCompletionSource<int> _exit =
        new(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
    private int _exitRaised;

    internal SimulatedProcess(string executable, IReadOnlyList<string> arguments, bool autoEmit)
    {
        _executable = executable;
        _arguments = arguments;
        _autoEmit = autoEmit;
    }

    public bool HasExited => _exit.Task.IsCompleted;

    public int? ExitCode => HasExited ? _exit.Task.Result : null;

    public event System.EventHandler<int>? Exited;

    /// <summary>Produces an output line as if the simulated server wrote it to stdout.</summary>
    public void WriteOutput(string text) => Enqueue(ServerLogStream.StandardOutput, text);

    /// <summary>Produces an output line as if the simulated server wrote it to stderr.</summary>
    public void WriteError(string text) => Enqueue(ServerLogStream.StandardError, text);

    /// <summary>
    /// Ends the simulated process as if it crashed or was killed externally.
    /// </summary>
    public void SimulateUnexpectedExit(int exitCode = 1) => CompleteExit(exitCode);

    private void Enqueue(ServerLogStream stream, string text)
    {
        if (HasExited)
        {
            return;
        }

        _pending.Enqueue((stream, text));
        _dataSignal.Release();
    }

    public async System.Threading.Tasks.Task PumpOutputAsync(
        System.Func<ServerLogStream, string, System.Threading.Tasks.Task> onLine,
        System.Threading.CancellationToken cancellationToken)
    {
        try
        {
            if (_autoEmit)
            {
                await EmitScriptedStartupAsync(cancellationToken).ConfigureAwait(false);
            }

            await PumpUntilExitedAsync(onLine, cancellationToken).ConfigureAwait(false);
        }
        catch (System.OperationCanceledException)
        {
            // Cancellation simply ends output streaming.
        }
    }

    private async System.Threading.Tasks.Task EmitScriptedStartupAsync(System.Threading.CancellationToken cancellationToken)
    {
        var name = string.IsNullOrWhiteSpace(_executable)
            ? InferenceServerSettings.UnsetExecutablePlaceholder
            : System.IO.Path.GetFileName(_executable);
        var script = new[]
        {
            $"(simulated) {name} started with {_arguments.Count} argument(s) — simulated operation; no real inference is performed on this platform",
            "(simulated) loading model weights…",
            "(simulated) HTTP server listening — readiness detected",
        };

        foreach (var line in script)
        {
            if (HasExited || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            await System.Threading.Tasks.Task.Delay(300, cancellationToken).ConfigureAwait(false);
            WriteOutput(line);
        }
    }

    private async System.Threading.Tasks.Task PumpUntilExitedAsync(
        System.Func<ServerLogStream, string, System.Threading.Tasks.Task> onLine,
        System.Threading.CancellationToken cancellationToken)
    {
        while (!HasExited && !cancellationToken.IsCancellationRequested)
        {
            DrainPending(onLine);
            if (HasExited || cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await _dataSignal.WaitAsync(System.TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
            }
            catch (System.OperationCanceledException)
            {
                break;
            }
        }

        DrainPending(onLine);
    }

    private void DrainPending(System.Func<ServerLogStream, string, System.Threading.Tasks.Task> onLine)
    {
        while (_pending.TryDequeue(out var entry))
        {
            onLine(entry.Stream, entry.Text).GetAwaiter().GetResult();
        }
    }

    public System.Threading.Tasks.Task<int?> StopAsync(System.TimeSpan gracePeriod, System.Threading.CancellationToken cancellationToken)
    {
        if (!HasExited)
        {
            if (_autoEmit)
            {
                WriteOutput("(simulated) graceful shutdown requested");
            }

            CompleteExit(0);
        }

        return System.Threading.Tasks.Task.FromResult(ExitCode);
    }

    private void CompleteExit(int exitCode)
    {
        if (System.Threading.Interlocked.Exchange(ref _exitRaised, 1) != 0)
        {
            return;
        }

        _exit.TrySetResult(exitCode);
        _dataSignal.Release();

        try
        {
            Exited?.Invoke(this, exitCode);
        }
        catch
        {
            // Never let a handler fault the process lifecycle.
        }
    }
}