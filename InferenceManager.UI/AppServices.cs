using InferenceManager.Core;
using InferenceManager.Infrastructure.Hardware;

namespace InferenceManager.UI;

/// <summary>
/// Composition root for the shared services used by the section view models.
/// Keeps business logic out of GUI event handlers.
/// </summary>
public sealed class AppServices
{
    public AppServices()
        : this(new SettingsStore())
    {
    }

    public AppServices(SettingsStore settingsStore)
    {
        SettingsStore = settingsStore;
        Settings = settingsStore.Load();
        ServerController = InferenceRuntimeFactory.CreateController(Settings);
        HardwareMonitor = HardwareFactory.IsSupported ? HardwareFactory.CreateMonitor() : null;
    }

    public SettingsStore SettingsStore { get; }

    public InferenceServerSettings Settings { get; }

    /// <summary>Owns the managed inference server lifecycle for this platform.</summary>
    public InferenceServerController ServerController { get; }

    /// <summary>
    /// Background hardware sampler, or null when the current platform provides
    /// no real hardware telemetry. Sampling is completely independent of the
    /// inference server lifecycle.
    /// </summary>
    public HardwareMonitorService? HardwareMonitor { get; }
}