using System.ComponentModel;
using InferenceManager.Core;
using InferenceManager.Infrastructure.Hardware;
using InferenceManager.Infrastructure.LlamaCpp;

namespace InferenceManager.UI;

/// <summary>
/// Composition root for the shared services used by the section view models.
/// Keeps business logic out of GUI event handlers.
/// </summary>
public sealed class AppServices : IDisposable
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
        HardwareMonitor = HardwareFactory.IsSupported
            ? HardwareFactory.CreateMonitor(TimeSpan.FromMilliseconds(Settings.Monitoring.HardwareSamplingIntervalMs), Settings.Monitoring)
            : null;
        InferenceTelemetry = new LlamaCppTelemetrySource();
        TelemetryCoordinator = new ServerTelemetryCoordinator(ServerController, InferenceTelemetry, Settings.Monitoring);

        // Shared inference activity state machine: derives one accurate activity
        // description from real lifecycle and telemetry evidence. The periodic
        // tick keeps elapsed-time displays updating during periods without
        // telemetry events.
        ActivityMonitor = new InferenceActivityMonitor(null, Settings.Monitoring, TimeSpan.FromSeconds(1));
        ServerController.StateChanged += OnServerStateChanged;
        InferenceTelemetry.TelemetryUpdated += OnTelemetrySnapshot;
        Settings.Monitoring.MetricsChanged += OnMonitoringMetricsChanged;

        // Sampling interval changes take effect immediately, without restarting
        // anything: the monitor reads its interval on every tick.
        Settings.Monitoring.PropertyChanged += OnMonitoringPropertyChanged;
    }

    private void OnServerStateChanged(ServerState state) => ActivityMonitor.ObserveState(state);

    private void OnTelemetrySnapshot(InferenceTelemetrySnapshot snapshot) => ActivityMonitor.Observe(snapshot);

    private void OnMonitoringMetricsChanged() => ActivityMonitor.ObserveMonitoringChanged();

    private void OnMonitoringPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MonitoringSettings.HardwareSamplingIntervalMs))
        {
            HardwareMonitor?.Interval = TimeSpan.FromMilliseconds(Settings.Monitoring.HardwareSamplingIntervalMs);
        }
    }

    public SettingsStore SettingsStore { get; }

    public InferenceServerSettings Settings { get; }

    /// <summary>Owns the managed inference server lifecycle for this platform.</summary>
    public InferenceServerController ServerController { get; }

    /// <summary>
    /// Backend-independent live inference telemetry (generation throughput,
    /// prompt throughput, slots, context occupancy) for the current managed
    /// server instance. Populated from llama.cpp output; unavailable
    /// measurements stay null rather than being fabricated.
    /// </summary>
    public IServerTelemetrySource InferenceTelemetry { get; }

    /// <summary>Ties telemetry collection to the managed server lifecycle.</summary>
    public ServerTelemetryCoordinator TelemetryCoordinator { get; }

    /// <summary>
    /// Shared inference activity state machine consumed by both the dashboard
    /// and monitoring pages, so they always display the same activity state,
    /// counters and elapsed timings.
    /// </summary>
    public InferenceActivityMonitor ActivityMonitor { get; }

    /// <summary>
    /// Background hardware sampler, or null when the current platform provides
    /// no real hardware telemetry. Sampling is completely independent of the
    /// inference server lifecycle.
    /// </summary>
    public HardwareMonitorService? HardwareMonitor { get; }

    /// <summary>
    /// Releases every lifecycle-bound resource: telemetry subscriptions, the
    /// hardware monitoring loop and the managed inference process. Called only
    /// after the managed process has been stopped during application shutdown.
    /// </summary>
    public void Dispose()
    {
        Settings.Monitoring.PropertyChanged -= OnMonitoringPropertyChanged;
        ServerController.StateChanged -= OnServerStateChanged;
        InferenceTelemetry.TelemetryUpdated -= OnTelemetrySnapshot;
        Settings.Monitoring.MetricsChanged -= OnMonitoringMetricsChanged;
        ActivityMonitor.Dispose();
        TelemetryCoordinator.Dispose();
        HardwareMonitor?.Dispose();
        InferenceTelemetry.Dispose();
        ServerController.Dispose();
    }
}