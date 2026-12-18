using System;
using System.ComponentModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferenceManager.Core;

namespace InferenceManager.UI.ViewModels;

public sealed partial class DashboardViewModel : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(ServerStatusText),
        nameof(SelectedModelText),
        nameof(SelectedBackendText),
        nameof(ActiveDriverText),
        nameof(ApiEndpointText),
        nameof(IsRunning),
        nameof(GpuUtilizationValue),
        nameof(GpuMemoryValue),
        nameof(GpuMemoryProgress),
        nameof(SystemMemoryValue),
        nameof(SystemMemoryProgress),
        nameof(CpuUtilizationValue),
        nameof(CpuUtilizationProgress),
        nameof(GenerationCurrentText),
        nameof(GenerationMinText),
        nameof(GenerationMaxText),
        nameof(GenerationAvgText),
        nameof(GenerationLastText),
        nameof(PromptCurrentText),
        nameof(PromptLastText),
        nameof(StatisticsWindowText),
        nameof(ContextUtilizationText),
        nameof(ContextUtilizationProgress),
        nameof(ContextOccupancyPercentText),
        nameof(ContextOccupancyOccupiedCapacityText),
        nameof(ContextOccupancyBasisSlotText),
        nameof(HasContextOccupancy),
        nameof(ContextOccupancyWarningLevel),
        nameof(ActiveSlotsText),
        nameof(IsRunning),
        nameof(OperationModeText),
        nameof(FailureReasonText))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand), nameof(RestartCommand))]
    private ServerStatusSnapshot _snapshot = ServerStatusSnapshot.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(GenerationCurrentText),
        nameof(GenerationMinText),
        nameof(GenerationMaxText),
        nameof(GenerationAvgText),
        nameof(GenerationLastText),
        nameof(PromptCurrentText),
        nameof(PromptLastText),
        nameof(StatisticsWindowText),
        nameof(ContextUtilizationText),
        nameof(ContextUtilizationProgress),
        nameof(ContextOccupancyPercentText),
        nameof(ContextOccupancyOccupiedCapacityText),
        nameof(ContextOccupancyBasisSlotText),
        nameof(HasContextOccupancy),
        nameof(ContextOccupancyWarningLevel),
        nameof(ActiveSlotsText))]
    private InferenceTelemetrySnapshot _inferenceTelemetry = InferenceTelemetrySnapshot.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(ActivityStateText),
        nameof(ActivityStateAccentBrush),
        nameof(ActivitySlotsText),
        nameof(CompletedRequestsText),
        nameof(ActiveRequestDurationText),
        nameof(SinceLastActivityText),
        nameof(ServerUptimeText),
        nameof(StatisticsWindowText))]
    private InferenceActivityStatus _activityStatus = InferenceActivityStatus.Empty;

    private readonly InferenceServerController? _controller;
    private readonly Action<Action> _uiPost;
    private readonly HardwareMonitorService? _hardwareMonitor;
    private readonly InferenceServerSettings? _settings;
    private readonly IServerTelemetrySource? _telemetry;
    private readonly MonitoringSettings _monitoringSettings;
    private string? _failureReason;
    private HardwareSnapshot? _hardwareSnapshot;
    private long _lastTelemetryRefreshUtcTicks;

    /// <summary>Server control is disabled until a controller is supplied.</summary>
    public bool CanManageServer => _controller is not null;

    public DashboardViewModel()
    {
        _uiPost = static action => Avalonia.Threading.Dispatcher.UIThread.Post(action);
        _monitoringSettings = new MonitoringSettings();
    }

    public DashboardViewModel(InferenceServerController controller)
        : this(controller, static action => Avalonia.Threading.Dispatcher.UIThread.Post(action))
    {
    }

    /// <summary>
    /// Creates the dashboard for a controller, using an injectable UI-thread
    /// dispatcher so view-model logic can be exercised without a GUI.
    /// </summary>
    /// <param name="hardwareMonitor">
    /// Optional real hardware monitor. When supplied, the system-wide metric
    /// cards (CPU, system memory, GPU) show live measurements taken from the
    /// host, independent of the inference server lifecycle.
    /// </param>
    /// <param name="settings">
    /// Optional shared settings instance. When supplied, the selected model and
    /// backend cards reflect the shared configuration and update immediately
    /// when any page changes it.
    /// </param>
    public DashboardViewModel(
        InferenceServerController controller,
        Action<Action> uiPost,
        HardwareMonitorService? hardwareMonitor = null,
        InferenceServerSettings? settings = null,
        IServerTelemetrySource? telemetry = null,
        InferenceActivityMonitor? activityMonitor = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _uiPost = uiPost ?? throw new ArgumentNullException(nameof(uiPost));
        _hardwareMonitor = hardwareMonitor;
        _settings = settings;
        _telemetry = telemetry;
        _monitoringSettings = settings?.Monitoring ?? new MonitoringSettings();
        _hardwareSnapshot = hardwareMonitor?.Latest;
        _inferenceTelemetry = telemetry?.Latest ?? InferenceTelemetrySnapshot.Empty;
        if (_hardwareMonitor is not null)
        {
            _hardwareMonitor.Sampled += OnHardwareSampled;
        }
        if (_settings is not null)
        {
            _settings.PropertyChanged += OnSettingsPropertyChanged;
        }

        _monitoringSettings.MetricsChanged += OnMonitoringMetricsChanged;
        if (telemetry is not null)
        {
            telemetry.TelemetryUpdated += OnTelemetryUpdated;
        }
        if (activityMonitor is not null)
        {
            activityMonitor.ActivityChanged += OnActivityChanged;
            ActivityStatus = activityMonitor.Status;
        }
        _controller.StateChanged += OnControllerStateChanged;
        _controller.LogLineReceived += OnControllerLogLine;
    }

    // ---- Monitoring visibility preferences (hidden/disabled cards collapse) ----

    public bool IsCpuUtilizationVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.CpuUtilization);

    public bool IsSystemMemoryVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.SystemMemory);

    public bool IsGpuUtilizationVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.GpuUtilization);

    public bool IsGpuMemoryVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.GpuMemory);

    public bool IsGenerationThroughputVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.GenerationThroughput);

    public bool IsPromptThroughputVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.PromptProcessingThroughput);

    public bool IsContextUtilizationVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.ContextUtilization);

    // Inference activity card is essential for showing lifecycle information;
    // it is never hidden regardless of monitoring mode.
    public bool IsSlotActivityVisible => true;

    private void OnMonitoringMetricsChanged() => _uiPost(() =>
    {
        OnPropertyChanged(nameof(IsCpuUtilizationVisible));
        OnPropertyChanged(nameof(IsSystemMemoryVisible));
        OnPropertyChanged(nameof(IsGpuUtilizationVisible));
        OnPropertyChanged(nameof(IsGpuMemoryVisible));
        OnPropertyChanged(nameof(IsGenerationThroughputVisible));
        OnPropertyChanged(nameof(IsPromptThroughputVisible));
        OnPropertyChanged(nameof(IsContextUtilizationVisible));
        OnPropertyChanged(nameof(IsSlotActivityVisible));
        OnPropertyChanged(nameof(ActiveSlotsText));
        OnPropertyChanged(nameof(StatisticsWindowText));
    });

    public bool IsRunning => Snapshot.State == ServerState.Running;

    /// <summary>
    /// States in which starting the managed server is meaningful: it is not
    /// running and no lifecycle transition is in progress.
    /// </summary>
    public bool CanStart => CanManageServer && Snapshot.State is not (ServerState.Starting or ServerState.Running or ServerState.Stopping);

    /// <summary>Stopping is only meaningful while a transition is in progress.</summary>
    public bool CanStop => CanManageServer && Snapshot.State is ServerState.Starting or ServerState.Running;

    /// <summary>
    /// Restart is meaningful while the server is running and as a recovery path
    /// from the failed state; both remain subject to normal start validation.
    /// </summary>
    public bool CanRestart => CanManageServer && Snapshot.State is ServerState.Running or ServerState.Failed;

    /// <summary>
    /// Plain-language indication of whether the dashboard reflects real or
    /// simulated operation. Simulated data is never presented as real.
    /// </summary>
    public string OperationModeText =>
        _controller is null
            ? "Not available"
            : _controller.IsSimulated
                ? "SIMULATED - inference operation is simulated; hardware measurements are real"
                : "Live - managed process";

    /// <summary>Most recent error reported by the managed server, if any.</summary>
    public string FailureReasonText => string.IsNullOrWhiteSpace(_failureReason) ? "None" : _failureReason;

    public string ServerStatusText => MetricFormat.FormatState(Snapshot.State);

    public string SelectedModelText => _settings is not null && !string.IsNullOrWhiteSpace(_settings.SelectedModelPath)
        ? System.IO.Path.GetFileName(_settings.SelectedModelPath)
        : MetricFormat.OrNotAvailable(Snapshot.SelectedModelName);

    public string SelectedBackendText => _settings is not null && !string.IsNullOrWhiteSpace(_settings.LlamaServerPath)
        ? _settings.LlamaServerPath
        : MetricFormat.OrNotAvailable(Snapshot.SelectedBackendName);

    /// <summary>
    /// The active GPU driver, taken from real hardware discovery when available
    /// (loaded kernel module evidence), never fabricated.
    /// </summary>
    public string ActiveDriverText =>
        MetricFormat.OrNotAvailable(_hardwareSnapshot?.Inventory?.Driver?.Description) != MetricFormat.NotAvailable
            ? _hardwareSnapshot!.Inventory!.Driver!.Description!
            : MetricFormat.OrNotAvailable(Snapshot.ActiveDriverName);

    /// <summary>
    /// The API endpoint of the managed server, built from the actual server
    /// configuration while that server is running; a placeholder otherwise.
    /// </summary>
    public string ApiEndpointText =>
        _settings is not null && Snapshot.State == ServerState.Running
            ? LaunchCommandBuilder.BuildEndpoint(_settings)
            : MetricFormat.OrNotAvailable(Snapshot.ApiEndpoint);

    /// <summary>Real host hardware telemetry behind the system-wide cards, or null before the first sample.</summary>
    public HardwareSnapshot? HardwareSnapshot => _hardwareSnapshot;

    /// <summary>
    /// Average live GPU utilisation across all detected NVIDIA GPUs, from real
    /// measurements. Null when no GPU sample is available.
    /// </summary>
    private double? AggregateGpuUtilizationPercent
    {
        get
        {
            var samples = _hardwareSnapshot?.Gpus;
            if (samples is null || samples.Count == 0)
            {
                return null;
            }

            double sum = 0;
            int count = 0;
            foreach (var sample in samples)
            {
                if (sample.UtilizationPercent.HasValue)
                {
                    sum += sample.UtilizationPercent.Value;
                    count++;
                }
            }

            return count > 0 ? sum / count : null;
        }
    }

    private long? AggregateGpuMemory(long? used, long? total, bool useUsed)
    {
        var samples = _hardwareSnapshot?.Gpus;
        if (samples is null || samples.Count == 0)
        {
            return null;
        }

        long sum = 0;
        bool any = false;
        foreach (var sample in samples)
        {
            long? value = useUsed ? sample.MemoryUsedBytes : sample.MemoryTotalBytes;
            if (value.HasValue)
            {
                sum += value.Value;
                any = true;
            }
        }

        return any ? sum : null;
    }

    public string GpuUtilizationValue =>
        MetricFormat.FormatPercent(AggregateGpuUtilizationPercent ?? Snapshot.GpuUtilizationPercent);

    public double? GpuUtilizationProgress =>
        AggregateGpuUtilizationPercent ?? Snapshot.GpuUtilizationPercent;

    public string GpuMemoryValue =>
        MetricFormat.FormatBytesPair(
            AggregateGpuMemory(null, null, true), AggregateGpuMemory(null, null, false));

    public double? GpuMemoryProgress => RatioPercent(
        AggregateGpuMemory(null, null, true), AggregateGpuMemory(null, null, false));

    public string SystemMemoryValue =>
        MetricFormat.FormatBytesPair(
            _hardwareSnapshot?.SystemMemoryUsedBytes, _hardwareSnapshot?.SystemMemoryTotalBytes);

    public double? SystemMemoryProgress => RatioPercent(
        _hardwareSnapshot?.SystemMemoryUsedBytes, _hardwareSnapshot?.SystemMemoryTotalBytes);

    public string CpuUtilizationValue =>
        MetricFormat.FormatPercent(_hardwareSnapshot?.CpuUtilizationPercent ?? Snapshot.CpuUtilizationPercent);

    public double? CpuUtilizationProgress =>
        _hardwareSnapshot?.CpuUtilizationPercent ?? Snapshot.CpuUtilizationPercent;

    /// <summary>
    /// Current generation throughput: the largest and most prominent value on the
    /// consolidated card. Live rate while generation is active, "Idle" when the
    /// phase is inactive, or the not-available placeholder when not collecting.
    /// </summary>
    public string GenerationCurrentText => ThroughputText.Current(
        InferenceTelemetry.GenerationStatistics.CurrentTokensPerSecond,
        InferenceTelemetry.IsCollecting);

    /// <summary>Lowest valid generation throughput since the statistics reset.</summary>
    public string GenerationMinText => ThroughputText.Statistic(InferenceTelemetry.GenerationStatistics.MinimumTokensPerSecond);

    /// <summary>Highest valid generation throughput since the statistics reset.</summary>
    public string GenerationMaxText => ThroughputText.Statistic(InferenceTelemetry.GenerationStatistics.MaximumTokensPerSecond);

    /// <summary>Token-weighted average generation throughput since the statistics reset.</summary>
    public string GenerationAvgText => ThroughputText.Statistic(InferenceTelemetry.GenerationStatistics.AverageTokensPerSecond);

    /// <summary>Generation throughput of the most recent completed request.</summary>
    public string GenerationLastText => ThroughputText.Statistic(InferenceTelemetry.GenerationStatistics.LastRequestTokensPerSecond);

    /// <summary>
    /// Current prompt processing throughput, with the same semantics as
    /// <see cref="GenerationCurrentText"/> for the prompt processing phase.
    /// </summary>
    public string PromptCurrentText => ThroughputText.Current(
        InferenceTelemetry.PromptProcessingStatistics.CurrentTokensPerSecond,
        InferenceTelemetry.IsCollecting);

    /// <summary>Prompt processing throughput of the most recent completed request.</summary>
    public string PromptLastText => ThroughputText.Statistic(InferenceTelemetry.PromptProcessingStatistics.LastRequestTokensPerSecond);

    /// <summary>
    /// Elapsed duration of the current statistics collection window. Suppressed to
    /// the not-available placeholder while telemetry monitoring is suspended, so
    /// the duration never implies active collection when none is happening.
    /// </summary>
    public string StatisticsWindowText => !_monitoringSettings.IsAnyTelemetryCollecting
        ? MetricFormat.NotAvailable
        : InferenceTelemetry.StatisticsResetUtc.HasValue
            ? "Statistics collected for " + MetricFormat.FormatDuration(DateTimeOffset.UtcNow - InferenceTelemetry.StatisticsResetUtc.Value)
            : MetricFormat.NotAvailable;

    /// <summary>Statistics reset is available whenever a telemetry source is attached.</summary>
    public bool CanResetStatistics => _telemetry is not null;

    /// <summary>
    /// Context occupancy of the most recently completed request against the
    /// backend-reported per-slot context capacity.
    /// </summary>
    public string ContextUtilizationText =>
        MetricFormat.FormatTokenPair(
            InferenceTelemetry.LastContextTokensOccupied ?? Snapshot.ContextTokensUsed,
            InferenceTelemetry.PerSlotContextCapacityTokens ?? Snapshot.ContextTokensCapacity);

    public double? ContextUtilizationProgress => RatioPercent(
        InferenceTelemetry.LastContextTokensOccupied ?? Snapshot.ContextTokensUsed,
        InferenceTelemetry.PerSlotContextCapacityTokens ?? Snapshot.ContextTokensCapacity);

    /// <summary>
    /// Occupancy percentage driving the context occupancy card. The progress bar
    /// and this percentage always come from the same value.
    /// </summary>
    private double? ContextOccupancyPercentValue =>
        InferenceTelemetry.LastContextUtilizationPercent ?? ContextUtilizationProgress;

    /// <summary>Prominent occupancy percentage with one decimal place including trailing zeros; the not-available placeholder when unmeasured.</summary>
    public string ContextOccupancyPercentText =>
        ContextOccupancyPercentValue.HasValue
            ? MetricFormat.FormatPercentWithTrailingZeros(ContextOccupancyPercentValue)
            : MetricFormat.NotAvailable;

    /// <summary>False while occupancy is unavailable; hides the progress bar.</summary>
    public bool HasContextOccupancy => ContextOccupancyPercentValue.HasValue;

    /// <summary>Occupancy warning band: 0 normal, 1 ≥ 80 %, 2 ≥ 90 %, 3 ≥ 95 %.</summary>
    public int ContextOccupancyWarningLevel =>
        (int)MetricFormat.GetOccupancyWarningLevel(ContextOccupancyPercentValue);

    /// <summary>Occupied tokens and capacity on a separate line (new layout).</summary>
    public string ContextOccupancyOccupiedCapacityText =>
        InferenceActivityText.OccupancyOccupiedCapacityText(
            InferenceTelemetry.LastContextTokensOccupied ?? Snapshot.ContextTokensUsed,
            InferenceTelemetry.PerSlotContextCapacityTokens ?? Snapshot.ContextTokensCapacity);

    /// <summary>Measurement basis and slot identification on another line (new layout).</summary>
    public string ContextOccupancyBasisSlotText => InferenceActivityText.OccupancyBasisSlotText(
        (InferenceTelemetry.LastContextTokensOccupied ?? Snapshot.ContextTokensUsed).HasValue,
        InferenceTelemetry.LastContextOccupancySlotId);

    /// <summary>Occupied tokens, capacity, measurement basis and slot attribution (legacy). Obsolete.</summary>
    [Obsolete("Use ContextOccupancyOccupiedCapacityText and ContextOccupancyBasisSlotText instead.")]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public string ContextOccupancyDetailText => InferenceActivityText.OccupancyDetailText(
        InferenceTelemetry.LastContextTokensOccupied ?? Snapshot.ContextTokensUsed,
        InferenceTelemetry.PerSlotContextCapacityTokens ?? Snapshot.ContextTokensCapacity,
        InferenceTelemetry.ActiveSlots,
        InferenceTelemetry.LastContextOccupancySlotId);

    /// <summary>
    /// Slots currently processing a request out of the configured slot count.
    /// Suppressed to the not-available placeholder while telemetry monitoring
    /// is suspended, so stale counts are never presented as live (nor as zero).
    /// </summary>
    public string ActiveSlotsText =>
        _monitoringSettings.IsAnyTelemetryCollecting
            ? MetricFormat.FormatSlotPair(
                InferenceTelemetry.ActiveSlots ?? Snapshot.ActiveSlots,
                InferenceTelemetry.ConfiguredSlots ?? Snapshot.TotalSlots)
            : MetricFormat.NotAvailable;

    // ---- Inference activity indicator (shared state machine) ----

    /// <summary>Current inferred inference activity.</summary>
    public string ActivityStateText => InferenceActivityText.StateText(ActivityStatus);

    /// <summary>
    /// Presentation-only accent for the static activity status indicator dot,
    /// derived exclusively from the inferred activity state.
    /// </summary>
    public Avalonia.Media.IBrush ActivityStateAccentBrush =>
        InferenceActivityText.StateAccentBrush(ActivityStatus);

    /// <summary>Active / configured inference slots.</summary>
    public string ActivitySlotsText => InferenceActivityText.SlotsText(ActivityStatus);

    /// <summary>Completed inference request count for the current window.</summary>
    public string CompletedRequestsText => InferenceActivityText.CompletedRequestsText(ActivityStatus);

    /// <summary>Elapsed duration of the current contiguous activity burst.</summary>
    public string ActiveRequestDurationText => InferenceActivityText.ActiveRequestDurationText(ActivityStatus);

    /// <summary>Time since the last observed inference activity.</summary>
    public string SinceLastActivityText => InferenceActivityText.SinceLastActivityText(ActivityStatus);

    /// <summary>Uptime of the current managed server instance.</summary>
    public string ServerUptimeText => InferenceActivityText.ServerUptimeText(ActivityStatus);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task Start()
    {
        if (_controller is not null)
        {
            await _controller.StartAsync();
        }
    }

    [RelayCommand(CanExecute = nameof(CanStop))]
    private async Task Stop()
    {
        if (_controller is not null)
        {
            await _controller.StopAsync();
        }
    }

    [RelayCommand(CanExecute = nameof(CanRestart))]
    private async Task Restart()
    {
        if (_controller is not null)
        {
            await _controller.RestartAsync();
        }
    }

    /// <summary>
    /// Clears the cumulative throughput statistics only: inference is never
    /// restarted and its context is not modified.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanResetStatistics))]
    private void ResetStatistics() => _telemetry?.ResetStatistics();

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InferenceServerSettings.SelectedModelPath)
            or nameof(InferenceServerSettings.LlamaServerPath))
        {
            _uiPost(() =>
            {
                OnPropertyChanged(nameof(SelectedModelText));
                OnPropertyChanged(nameof(SelectedBackendText));
            });
        }
    }

    private void OnHardwareSampled(HardwareSnapshot snapshot)
    {
        _uiPost(() =>
        {
            _hardwareSnapshot = snapshot;
            OnPropertyChanged(nameof(HardwareSnapshot));
            OnPropertyChanged(nameof(GpuUtilizationValue));
            OnPropertyChanged(nameof(GpuUtilizationProgress));
            OnPropertyChanged(nameof(GpuMemoryValue));
            OnPropertyChanged(nameof(GpuMemoryProgress));
            OnPropertyChanged(nameof(SystemMemoryValue));
            OnPropertyChanged(nameof(SystemMemoryProgress));
            OnPropertyChanged(nameof(CpuUtilizationValue));
            OnPropertyChanged(nameof(CpuUtilizationProgress));
            OnPropertyChanged(nameof(ActiveDriverText));
        });
    }

    private void OnTelemetryUpdated(InferenceTelemetrySnapshot snapshot)
    {
        // Optional telemetry display refresh throttling: 0 (the default) shows
        // every update immediately, preserving the historical behaviour.
        var intervalMs = _monitoringSettings.TelemetryDisplayRefreshIntervalMs;
        if (intervalMs > 0)
        {
            var now = Environment.TickCount64;
            if (now - _lastTelemetryRefreshUtcTicks < intervalMs)
            {
                return;
            }

            _lastTelemetryRefreshUtcTicks = now;
        }

        _uiPost(() => InferenceTelemetry = snapshot);
    }

    private void OnActivityChanged(InferenceActivityStatus status) => _uiPost(() => ActivityStatus = status);

    private void OnControllerStateChanged(ServerState state)
    {
        _uiPost(() =>
        {
            Snapshot = Snapshot with { State = state };
            OnPropertyChanged(nameof(ApiEndpointText));
            if (state == ServerState.Running)
            {
                _failureReason = null;
                OnPropertyChanged(nameof(FailureReasonText));
            }
        });
    }

    private void OnControllerLogLine(ServerLogLine line)
    {
        // llama.cpp writes ordinary informational messages and warnings to
        // stderr; only genuinely error-bearing lines become the "last error".
        if (line.Category == ServerLogCategory.Error)
        {
            _uiPost(() =>
            {
                _failureReason = line.Text;
                OnPropertyChanged(nameof(FailureReasonText));
            });
        }
    }

    private static double? RatioPercent(long? used, long? capacity) => RatioPercentInternal(
        used.HasValue ? used.Value : null, capacity.HasValue ? capacity.Value : null);

    private static double? RatioPercent(double? used, double? capacity) => RatioPercentInternal(used, capacity);

    private static double? RatioPercentInternal(double? used, double? capacity) =>
        used.HasValue && capacity.HasValue && capacity.Value > 0
            ? Math.Clamp(used.Value / capacity.Value * 100.0, 0, 100)
            : null;
}