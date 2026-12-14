namespace InferenceManager.Core;

/// <summary>
/// Connects a telemetry source to a server controller's lifecycle: a new managed
/// server instance begins collection when the controller enters Starting, and
/// collection stops when that instance stops or fails. This keeps telemetry
/// correctly attributed to the current managed process instance and resets stale
/// measurements across restarts. Disposing the coordinator detaches everything.
/// </summary>
public sealed class ServerTelemetryCoordinator : IDisposable
{
    private readonly InferenceServerController _controller;
    private readonly IServerTelemetrySource _source;
    private readonly MonitoringSettings? _monitoringSettings;
    private int _disposed;

    public ServerTelemetryCoordinator(
        InferenceServerController controller,
        IServerTelemetrySource source,
        MonitoringSettings? monitoringSettings = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _monitoringSettings = monitoringSettings;

        _controller.StateChanged += OnStateChanged;
        _controller.LogLineReceived += OnLogLine;
        if (_monitoringSettings is not null)
        {
            _monitoringSettings.PropertyChanged += OnMonitoringPropertyChanged;
        }
    }

    private void OnMonitoringPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (Volatile.Read(ref _disposed) != 0
            || _monitoringSettings is null
            || e.PropertyName != nameof(MonitoringSettings.Mode))
        {
            return;
        }

        // Automatic statistics reset on monitoring-mode transitions, unless the
        // user configured statistics to be retained across mode changes.
        if (_monitoringSettings.ResetStatisticsOnModeChange)
        {
            _source.ResetStatistics();
        }
    }

    private void OnStateChanged(ServerState state)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        switch (state)
        {
            case ServerState.Starting:
                // A new managed process instance is being launched: reset every
                // stale measurement from the previous instance.
                _source.BeginInstance();
                break;

            case ServerState.Running:
                _source.BeginInstance();
                break;

            case ServerState.Stopped:
            case ServerState.Failed:
                _source.EndInstance();
                break;
        }
    }

    private void OnLogLine(ServerLogLine line)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        // When every telemetry-derived metric is disabled there is no consumer
        // for parsed telemetry: skip parsing entirely. The controller still
        // drains the process output streams, so the server can never block.
        if (_monitoringSettings is not null && !_monitoringSettings.IsAnyTelemetryCollecting)
        {
            return;
        }

        _source.ProcessLine(line.Stream, line.Text);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _controller.StateChanged -= OnStateChanged;
        _controller.LogLineReceived -= OnLogLine;
        if (_monitoringSettings is not null)
        {
            _monitoringSettings.PropertyChanged -= OnMonitoringPropertyChanged;
        }

        _source.EndInstance();
    }
}