using System.Runtime.InteropServices;
using InferenceManager.Core;
using InferenceManager.Infrastructure.Linux;

namespace InferenceManager.UI;

/// <summary>
/// Selects the platform-appropriate process-management implementation.
/// On Linux the real llama-server process is launched through the dedicated
/// Infrastructure.Linux project; everywhere else the app runs in an explicitly
/// simulated mode so development and automated validation remain possible.
/// </summary>
public static class InferenceRuntimeFactory
{
    public static bool IsLinux => RuntimeInformation.IsOSPlatform(OSPlatform.Linux);

    /// <summary>Creates the process runner for the current platform.</summary>
    public static IProcessRunner CreateProcessRunner() =>
        IsLinux ? new LinuxProcessRunner() : new SimulatedProcessRunner();

    /// <summary>Creates the external-process scanner for the current platform.</summary>
    public static IExternalInferenceProcessScanner CreateExternalProcessScanner() =>
        IsLinux ? new LinuxExternalProcessScanner() : NoExternalProcessScanner.Instance;

    /// <summary>
    /// Creates the readiness probe matching the runner: real HTTP health checks
    /// for real processes, a scripted delay for simulated ones.
    /// </summary>
    public static IServerReadinessProbe CreateReadinessProbe(InferenceServerSettings settings, IProcessRunner runner) =>
        runner.IsSimulated ? new DelayedReadinessProbe(TimeSpan.FromSeconds(1)) : new HttpServerReadinessProbe(settings);

    /// <summary>Creates the fully composed server controller for the current platform.</summary>
    public static InferenceServerController CreateController(InferenceServerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var runner = CreateProcessRunner();
        bool simulated = runner.IsSimulated;

        // The controller ties pre-launch validation relaxation exclusively to
        // the process runner: simulated operation (Windows development) does
        // not require a real llama-server binary, GGUF model file or free
        // port, while real Linux operation keeps every validation check.
        return new InferenceServerController(
            settings,
            runner,
            CreateReadinessProbe(settings, runner),
            externalScanner: simulated ? null : CreateExternalProcessScanner(),
            portChecker: simulated ? null : TcpPortAvailabilityChecker.Instance);
    }
}