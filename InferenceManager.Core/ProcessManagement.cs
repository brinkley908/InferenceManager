namespace InferenceManager.Core;

/// <summary>Identifies which output stream a server log line originated from.</summary>
public enum ServerLogStream
{
    StandardOutput = 0,
    StandardError = 1,
}

/// <summary>
/// A single captured server output line. Secrets must be redacted before the
/// line reaches any consumer; <see cref="InferenceServerController"/> guarantees this.
/// </summary>
public sealed record ServerLogLine(
    System.DateTimeOffset TimestampUtc,
    ServerLogStream Stream,
    string Text,
    ServerLogCategory Category = ServerLogCategory.Informational)
{
    public string DisplayText =>
        $"[{TimestampUtc.ToLocalTime():HH:mm:ss}] [{Stream switch
        {
            ServerLogStream.StandardError when Category == ServerLogCategory.Error => "stderr error",
            ServerLogStream.StandardError when Category == ServerLogCategory.Warning => "stderr warn",
            ServerLogStream.StandardError => "stderr",
            _ => "stdout",
        }}] {Text}";
}

/// <summary>
/// Platform-independent handle for a running inference server process.
/// Implementations exist for real operating-system processes
/// (InferenceManager.Infrastructure.Linux) and for simulation (Windows
/// development and automated tests).
/// </summary>
public interface IInferenceProcess
{
    /// <summary>True once the process has exited.</summary>
    bool HasExited { get; }

    /// <summary>Exit code once the process has exited; otherwise null.</summary>
    int? ExitCode { get; }

    /// <summary>Raised exactly once when the process exits, with its exit code.</summary>
    event System.EventHandler<int>? Exited;

    /// <summary>
    /// Streams output lines from stdout and stderr. Completes when the process
    /// exits or the cancellation token is triggered.
    /// </summary>
    System.Threading.Tasks.Task PumpOutputAsync(
        System.Func<ServerLogStream, string, System.Threading.Tasks.Task> onLine,
        System.Threading.CancellationToken cancellationToken);

    /// <summary>
    /// Requests a graceful shutdown of the process this controller owns.
    /// Returns the exit code once the process has exited, or null when it is
    /// still running after the grace period elapsed.
    /// </summary>
    System.Threading.Tasks.Task<int?> StopAsync(System.TimeSpan gracePeriod, System.Threading.CancellationToken cancellationToken);
}

/// <summary>
/// Starts inference server processes. Processes are always started with
/// structured arguments — never through a shell command string.
/// </summary>
public interface IProcessRunner
{
    /// <summary>
    /// True when this runner simulates a process without executing anything.
    /// UI consumers must clearly identify simulated operation.
    /// </summary>
    bool IsSimulated { get; }

    /// <summary>
    /// Starts the configured executable with the given structured arguments and
    /// environment overrides. Throws when the process cannot be started.
    /// </summary>
    IInferenceProcess Start(
        string executable,
        System.Collections.Generic.IReadOnlyList<string> arguments,
        System.Collections.Generic.IReadOnlyDictionary<string, string?> environment,
        System.Threading.CancellationToken cancellationToken);
}

/// <summary>
/// Describes an inference process that is already running but was not started
/// by this application. External processes are reported only; they are never
/// terminated or adopted.
/// </summary>
public sealed record ExternalInferenceProcessInfo(int ProcessId, string ExecutableName, string CommandLine);

/// <summary>Scans for externally launched, compatible inference server processes.</summary>
public interface IExternalInferenceProcessScanner
{
    /// <summary>
    /// Returns currently running inference server processes that were not started
    /// by this application. Scanning must never modify or terminate anything.
    /// </summary>
    System.Collections.Generic.IReadOnlyList<ExternalInferenceProcessInfo> ScanRunningInferenceProcesses();
}

/// <summary>Scanner used on platforms without an implementation; always reports nothing.</summary>
public sealed class NoExternalProcessScanner : IExternalInferenceProcessScanner
{
    public static readonly NoExternalProcessScanner Instance = new();

    public System.Collections.Generic.IReadOnlyList<ExternalInferenceProcessInfo> ScanRunningInferenceProcesses() =>
        System.Array.Empty<ExternalInferenceProcessInfo>();
}