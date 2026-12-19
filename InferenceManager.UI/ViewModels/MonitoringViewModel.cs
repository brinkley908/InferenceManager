using System;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferenceManager.Core;

namespace InferenceManager.UI.ViewModels;

/// <summary>
/// Live hardware monitoring section. All values shown here are real
/// system-wide measurements or explicit placeholders — nothing is simulated.
/// Sampling runs on background threads owned by <see cref="HardwareMonitorService"/>;
/// this view model only marshals snapshots to the UI thread.
/// </summary>
public sealed partial class MonitoringViewModel : ViewModelBase
{
    private readonly HardwareMonitorService? _monitor;
    private readonly Action<Action> _uiPost;
    private readonly IServerTelemetrySource? _telemetry;
    private readonly MonitoringSettings _monitoringSettings;
    private long _lastTelemetryRefreshUtcTicks;

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(HostnameText),
        nameof(OperatingSystemText),
        nameof(CpuModelText),
        nameof(ProcessorCountText),
        nameof(InventoryMemoryText),
        nameof(DriverText),
        nameof(GpuCountText),
        nameof(MonitoringStatusText),
        nameof(CpuUtilizationValue),
        nameof(CpuUtilizationProgress),
        nameof(SystemMemoryValue),
        nameof(SystemMemoryProgress))]
    private HardwareSnapshot? _snapshot;

    /// <summary>One card per detected NVIDIA GPU; rebuilt on every snapshot.</summary>
    public ObservableCollection<GpuCardModel> Gpus { get; } = new();

    /// <summary>One card per tracked inference slot; rebuilt on every telemetry snapshot.</summary>
    public ObservableCollection<SlotTelemetryCardModel> Slots { get; } = new();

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
        nameof(ActiveSlotsText),
        nameof(ContextUtilizationText),
        nameof(ContextUtilizationProgress),
        nameof(ContextOccupancyPercentText),
        nameof(ContextOccupancyOccupiedCapacityText),
        nameof(ContextOccupancyBasisSlotText),
        nameof(HasContextOccupancy),
        nameof(ContextOccupancyWarningLevel),
        nameof(PrefixSimilarityText),
        nameof(TruncationText),
        nameof(KvCacheText),
        nameof(KvCacheDetail),
        nameof(InferenceTelemetryStatusText),
        nameof(InferenceTelemetryStatusAccentBrush))]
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

    public MonitoringViewModel()
        : this(null)
    {
    }

    public MonitoringViewModel(HardwareMonitorService? monitor)
        : this(monitor, static action => Avalonia.Threading.Dispatcher.UIThread.Post(action))
    {
    }

    /// <summary>
    /// Creates the monitoring section with an injectable UI-thread dispatcher so
    /// view-model logic can be exercised without a GUI or real hardware.
    /// </summary>
    public MonitoringViewModel(HardwareMonitorService? monitor, Action<Action> uiPost)
        : this(monitor, uiPost, null)
    {
    }

    /// <summary>
    /// Creates the monitoring section with an optional backend-independent
    /// inference telemetry source. Null means inference telemetry is unavailable.
    /// </summary>
    public MonitoringViewModel(HardwareMonitorService? monitor, Action<Action> uiPost, IServerTelemetrySource? telemetry)
        : this(monitor, uiPost, telemetry, null)
    {
    }

    /// <summary>
    /// Creates the monitoring section with user monitoring preferences controlling
    /// meter visibility and telemetry display refresh.
    /// </summary>
    public MonitoringViewModel(HardwareMonitorService? monitor, Action<Action> uiPost, IServerTelemetrySource? telemetry, MonitoringSettings? monitoringSettings)
        : this(monitor, uiPost, telemetry, monitoringSettings, null)
    {
    }

    /// <summary>
    /// Creates the monitoring section with the shared inference activity monitor
    /// that derives the activity indicator from lifecycle and telemetry evidence.
    /// </summary>
    public MonitoringViewModel(HardwareMonitorService? monitor, Action<Action> uiPost, IServerTelemetrySource? telemetry, MonitoringSettings? monitoringSettings, InferenceActivityMonitor? activityMonitor)
    {
        _monitor = monitor;
        _uiPost = uiPost ?? throw new ArgumentNullException(nameof(uiPost));
        _telemetry = telemetry;
        _monitoringSettings = monitoringSettings ?? new MonitoringSettings();
        _monitoringSettings.MetricsChanged += OnMonitoringMetricsChanged;

        if (activityMonitor is not null)
        {
            activityMonitor.ActivityChanged += OnActivityChanged;
            ActivityStatus = activityMonitor.Status;
        }

        if (_monitor is not null)
        {
            _monitor.Sampled += OnSampled;
            ApplySnapshot(_monitor.Latest);
            _monitor.Start();
        }

        if (_telemetry is not null)
        {
            _telemetry.TelemetryUpdated += OnTelemetryUpdated;
            ApplyTelemetry(_telemetry.Latest);
        }
    }

    // ---- Monitoring visibility preferences (hidden/disabled meters collapse) ----

    public bool IsCpuUtilizationVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.CpuUtilization);

    public bool IsSystemMemoryVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.SystemMemory);

    public bool IsGenerationThroughputVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.GenerationThroughput);

    public bool IsPromptThroughputVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.PromptProcessingThroughput);

    public bool IsContextUtilizationVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.ContextUtilization);

    public bool IsSlotActivityVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.SlotActivity);

    /// <summary>
    /// True while optional telemetry monitoring is suspended (Minimal mode or
    /// every telemetry metric disabled). The last telemetry snapshot then
    /// freezes, so derived live presentation must not claim live collection.
    /// </summary>
    public bool IsTelemetrySuspended => !_monitoringSettings.IsAnyTelemetryCollecting;

    /// <summary>
    /// True when the Inference slots section may be shown: at least one slot
    /// card exists, the SlotActivity metric is displayed and telemetry
    /// monitoring is not suspended. Frozen historical slot cards are hidden
    /// while suspended so past activity is never presented as live; the
    /// underlying data is retained, not cleared.
    /// </summary>
    public bool IsSlotsSectionVisible => Slots.Count > 0 && IsSlotActivityVisible && _monitoringSettings.IsAnyTelemetryCollecting;

    public bool IsPrefixCacheVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.PrefixCache);

    public bool IsTruncationVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.Truncation);

    public bool IsKvCacheVisible => _monitoringSettings.IsDisplayed(MonitoringMetric.KvCacheUtilization);

    private void OnMonitoringMetricsChanged() => _uiPost(() =>
    {
        OnPropertyChanged(nameof(IsCpuUtilizationVisible));
        OnPropertyChanged(nameof(CpuUtilizationValue));
        OnPropertyChanged(nameof(SystemMemoryValue));
        OnPropertyChanged(nameof(IsSystemMemoryVisible));
        OnPropertyChanged(nameof(IsGenerationThroughputVisible));
        OnPropertyChanged(nameof(IsPromptThroughputVisible));
        OnPropertyChanged(nameof(IsContextUtilizationVisible));
        OnPropertyChanged(nameof(IsSlotActivityVisible));
        OnPropertyChanged(nameof(IsPrefixCacheVisible));
        OnPropertyChanged(nameof(IsTruncationVisible));
        OnPropertyChanged(nameof(IsKvCacheVisible));
        OnPropertyChanged(nameof(IsTelemetrySuspended));
        OnPropertyChanged(nameof(IsSlotsSectionVisible));
        OnPropertyChanged(nameof(InferenceTelemetryStatusText));
        OnPropertyChanged(nameof(InferenceTelemetryStatusAccentBrush));
        OnPropertyChanged(nameof(ActivitySlotsText));
        OnPropertyChanged(nameof(ActiveSlotsText));
        OnPropertyChanged(nameof(StatisticsWindowText));
        RefreshGpuCardVisibility();
    });

    private void RefreshGpuCardVisibility()
    {
        for (var i = 0; i < Gpus.Count; i++)
        {
            Gpus[i].ApplyMonitoringSettings(_monitoringSettings);
        }
    }

    /// <summary>True when a background hardware sampler is attached.</summary>
    public bool IsMonitoring => _monitor is not null;

    public string MonitoringStatusText => _monitor is null
        ? "Hardware monitoring is not available on this platform."
        : Snapshot?.LastError is { Length: > 0 } error
            ? "Sampling degraded: " + error
            : "Live hardware sampling active (real measurements).";

    /// <summary>
    /// Platform-aware note about the managed inference process lifecycle. The
    /// Windows simulated-operation wording is never shown on Linux.
    /// </summary>
    public string ProcessAttributionText =>
        "Inference figures below are parsed from the managed server's real output; em dash means the measurement is not available. " +
        (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "On this platform the Windows inference process lifecycle is simulated; all hardware figures above are real."
            : "On this platform the managed inference process lifecycle is real (Linux process supervision); all hardware figures above are real.");

    public string HostnameText => MetricFormat.OrNotAvailable(Snapshot?.Inventory?.Hostname);

    public string OperatingSystemText => MetricFormat.OrNotAvailable(Snapshot?.Inventory?.OperatingSystem);

    public string CpuModelText => MetricFormat.OrNotAvailable(Snapshot?.Inventory?.CpuModel);

    public string ProcessorCountText => Snapshot?.Inventory?.LogicalProcessorCount is int count
        ? count.ToString()
        : MetricFormat.NotAvailable;

    public string InventoryMemoryText => MetricFormat.FormatBytes(Snapshot?.Inventory?.TotalMemoryBytes);

    public string DriverText => MetricFormat.OrNotAvailable(Snapshot?.Inventory?.Driver?.Description);

    public string GpuCountText => Snapshot?.Inventory?.Gpus.Count > 0
        ? Snapshot.Inventory.Gpus.Count.ToString()
        : Snapshot is null ? MetricFormat.NotAvailable : "0";

    public string CpuUtilizationValue => SensorReliabilityText.Apply(
        MetricFormat.FormatPercent(Snapshot?.CpuUtilizationPercent),
        _monitoringSettings.IsUnreliable(MonitoringMetric.CpuUtilization));

    public double? CpuUtilizationProgress => Snapshot?.CpuUtilizationPercent;

    public string SystemMemoryValue => SensorReliabilityText.Apply(
        MetricFormat.FormatBytesPair(Snapshot?.SystemMemoryUsedBytes, Snapshot?.SystemMemoryTotalBytes),
        _monitoringSettings.IsUnreliable(MonitoringMetric.SystemMemory));

    public double? SystemMemoryProgress => RatioPercent(
        Snapshot?.SystemMemoryUsedBytes, Snapshot?.SystemMemoryTotalBytes);

    // ---- Live inference telemetry (parsed from managed server output) ----

    /// <summary>
    /// Current generation throughput: the live rate while generation is active,
    /// "Idle" when the phase is inactive, or the not-available placeholder when
    /// not collecting. Never rendered as zero.
    /// </summary>
    public string GenerationCurrentText => ThroughputText.Current(
        Telemetry.GenerationStatistics.CurrentTokensPerSecond,
        Telemetry.IsCollecting);

    /// <summary>Lowest valid generation throughput since the statistics reset.</summary>
    public string GenerationMinText => ThroughputText.Statistic(Telemetry.GenerationStatistics.MinimumTokensPerSecond);

    /// <summary>Highest valid generation throughput since the statistics reset.</summary>
    public string GenerationMaxText => ThroughputText.Statistic(Telemetry.GenerationStatistics.MaximumTokensPerSecond);

    /// <summary>Token-weighted average generation throughput since the statistics reset.</summary>
    public string GenerationAvgText => ThroughputText.Statistic(Telemetry.GenerationStatistics.AverageTokensPerSecond);

    /// <summary>Generation throughput of the most recent completed request.</summary>
    public string GenerationLastText => ThroughputText.Statistic(Telemetry.GenerationStatistics.LastRequestTokensPerSecond);

    /// <summary>Current prompt processing throughput, with the same semantics as generation.</summary>
    public string PromptCurrentText => ThroughputText.Current(
        Telemetry.PromptProcessingStatistics.CurrentTokensPerSecond,
        Telemetry.IsCollecting);

    /// <summary>Prompt processing throughput of the most recent completed request.</summary>
    public string PromptLastText => ThroughputText.Statistic(Telemetry.PromptProcessingStatistics.LastRequestTokensPerSecond);

    /// <summary>
    /// Elapsed duration of the current statistics collection window. Suppressed to
    /// the not-available placeholder while telemetry monitoring is suspended, so
    /// the duration never implies active collection when none is happening.
    /// </summary>
    public string StatisticsWindowText => !_monitoringSettings.IsAnyTelemetryCollecting
        ? MetricFormat.NotAvailable
        : Telemetry.StatisticsResetUtc.HasValue
            ? "Statistics collected for " + MetricFormat.FormatDuration(DateTimeOffset.UtcNow - Telemetry.StatisticsResetUtc.Value)
            : MetricFormat.NotAvailable;

    /// <summary>Statistics reset is available whenever a telemetry source is attached.</summary>
    public bool CanResetStatistics => _telemetry is not null;

    /// <summary>
    /// Clears the cumulative throughput statistics only: inference is never
    /// restarted and its context is not modified.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanResetStatistics))]
    private void ResetStatistics() => _telemetry?.ResetStatistics();

    /// <summary>
    /// Active versus configured inference slots for the current server instance.
    /// Suppressed to the not-available placeholder while telemetry monitoring is
    /// suspended, so stale counts are never presented as live (nor as zero).
    /// </summary>
    public string ActiveSlotsText => _monitoringSettings.IsAnyTelemetryCollecting
        ? MetricFormat.FormatSlotPair(Telemetry.ActiveSlots, Telemetry.ConfiguredSlots)
        : MetricFormat.NotAvailable;

    /// <summary>Context occupancy against per-slot capacity after the most recent completed request.</summary>
    public string ContextUtilizationText => Telemetry.LastContextTokensOccupied.HasValue || Telemetry.PerSlotContextCapacityTokens.HasValue
        ? MetricFormat.FormatTokenPair(Telemetry.LastContextTokensOccupied, Telemetry.PerSlotContextCapacityTokens)
            + (Telemetry.LastContextUtilizationPercent.HasValue
                ? " (" + MetricFormat.FormatPercent(Telemetry.LastContextUtilizationPercent) + ")"
                : string.Empty)
        : MetricFormat.NotAvailable;

    public double? ContextUtilizationProgress => Telemetry.LastContextUtilizationPercent;

    /// <summary>
    /// Occupancy percentage driving the context occupancy card. The progress bar
    /// and this percentage always come from the same value.
    /// </summary>
    private double? ContextOccupancyPercentValue => Telemetry.LastContextUtilizationPercent;

    /// <summary>Prominent occupancy percentage; the not-available placeholder when unmeasured.</summary>
    public string ContextOccupancyPercentText =>
        ContextOccupancyPercentValue.HasValue
            ? MetricFormat.FormatPercent(ContextOccupancyPercentValue)
            : MetricFormat.NotAvailable;

    /// <summary>False while occupancy is unavailable; hides the progress bar.</summary>
    public bool HasContextOccupancy => ContextOccupancyPercentValue.HasValue;

    /// <summary>Occupancy warning band: 0 normal, 1 ≥ 80 %, 2 ≥ 90 %, 3 ≥ 95 %.</summary>
    public int ContextOccupancyWarningLevel =>
        (int)MetricFormat.GetOccupancyWarningLevel(ContextOccupancyPercentValue);

    /// <summary>Occupied tokens and capacity on a separate line (new layout).</summary>
    public string ContextOccupancyOccupiedCapacityText =>
        InferenceActivityText.OccupancyOccupiedCapacityText(
            Telemetry.LastContextTokensOccupied,
            Telemetry.PerSlotContextCapacityTokens);

    /// <summary>Measurement basis and slot identification on another line (new layout).</summary>
    public string ContextOccupancyBasisSlotText => InferenceActivityText.OccupancyBasisSlotText(
        Telemetry.LastContextTokensOccupied.HasValue,
        Telemetry.LastContextOccupancySlotId);

    // ---- Inference activity indicator (shared state machine) ----

    /// <summary>Current inferred inference activity.</summary>
    public string ActivityStateText => InferenceActivityText.StateText(ActivityStatus);

    /// <summary>
    /// Presentation-only accent for the static activity status indicator dot,
    /// derived exclusively from the inferred activity state.
    /// </summary>
    public Avalonia.Media.IBrush ActivityStateAccentBrush =>
        InferenceActivityText.StateAccentBrush(ActivityStatus);

    /// <summary>
    /// Active / configured inference slots for the activity card. Suppressed to
    /// the not-available placeholder while telemetry monitoring is suspended,
    /// so stale counts are never presented as live (nor as zero).
    /// </summary>
    public string ActivitySlotsText => _monitoringSettings.IsAnyTelemetryCollecting
        ? InferenceActivityText.SlotsText(ActivityStatus)
        : MetricFormat.NotAvailable;

    /// <summary>Completed inference request count for the current window.</summary>
    public string CompletedRequestsText => InferenceActivityText.CompletedRequestsText(ActivityStatus);

    /// <summary>Elapsed duration of the current contiguous activity burst.</summary>
    public string ActiveRequestDurationText => InferenceActivityText.ActiveRequestDurationText(ActivityStatus);

    /// <summary>Time since the last observed inference activity.</summary>
    public string SinceLastActivityText => InferenceActivityText.SinceLastActivityText(ActivityStatus);

    /// <summary>Uptime of the current managed server instance.</summary>
    public string ServerUptimeText => InferenceActivityText.ServerUptimeText(ActivityStatus);

    private void OnActivityChanged(InferenceActivityStatus status) => _uiPost(() => ActivityStatus = status);

    /// <summary>Most recent prefix (LCP) similarity, when the backend reported one.</summary>
    public string PrefixSimilarityText => Telemetry.LastPrefixSimilarity.HasValue
        ? Telemetry.LastPrefixSimilarity.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
        : MetricFormat.NotAvailable;

    /// <summary>Context truncation flag of the most recent completed request.</summary>
    public string TruncationText => Telemetry.LastRequestTruncated switch
    {
        true => "Context was truncated",
        false => "No truncation",
        null => MetricFormat.NotAvailable,
    };

    /// <summary>
    /// KV cache utilisation, shown as the primary metric: a large em dash when the
    /// backend doesn't report it, never fabricated as zero. Valid zero and non-zero
    /// measurements are preserved.
    /// </summary>
    public string KvCacheText => Telemetry.KvCacheUtilizationPercent.HasValue
        ? MetricFormat.FormatPercent(Telemetry.KvCacheUtilizationPercent)
        : MetricFormat.NotAvailable;

    /// <summary>
    /// Secondary line of the KV cache card: "Not reported by backend" while the
    /// measurement is unavailable, rendered in smaller muted text by MetricCard.
    /// </summary>
    public string KvCacheDetail => Telemetry.KvCacheUtilizationPercent.HasValue
        ? "physical memory"
        : "Not reported by backend";

    public string InferenceTelemetryStatusText => IsTelemetrySuspended
        ? Telemetry.LastRequestCompletedUtc.HasValue
            ? "Telemetry monitoring suspended — showing the last completed request's statistics only."
            : "Telemetry monitoring suspended — no live telemetry is being collected."
        : !Telemetry.IsCollecting
            ? Telemetry.LastRequestCompletedUtc.HasValue
                ? "Server stopped — showing the last completed request's statistics only."
                : "No live inference measurements yet."
            : Telemetry.ActiveSlots is > 0
                ? "Collecting live telemetry — request in flight."
                : "Collecting live telemetry — server idle.";

    /// <summary>
    /// The telemetry collection state behind <see cref="InferenceTelemetryStatusText"/>:
    /// the same conditions select the same indicator colour as the text, so the
    /// colour-coded dot never disagrees with the status it accompanies.
    /// </summary>
    private InferenceActivityText.TelemetryCollectionStatus TelemetryCollectionState =>
        IsTelemetrySuspended
            ? InferenceActivityText.TelemetryCollectionStatus.Suspended
            : !Telemetry.IsCollecting
                ? InferenceActivityText.TelemetryCollectionStatus.Unavailable
                : Telemetry.ActiveSlots is > 0
                    ? InferenceActivityText.TelemetryCollectionStatus.CollectingActive
                    : InferenceActivityText.TelemetryCollectionStatus.CollectingIdle;

    /// <summary>
    /// Presentation-only accent brush for the telemetry collection status
    /// indicator dot beside <see cref="InferenceTelemetryStatusText"/>, using the
    /// same palette as the inference activity indicator. The status text always
    /// names the state, so meaning never depends on colour alone.
    /// </summary>
    public Avalonia.Media.IBrush InferenceTelemetryStatusAccentBrush =>
        InferenceActivityText.TelemetryCollectionAccentBrush(TelemetryCollectionState);

    private InferenceTelemetrySnapshot Telemetry => InferenceTelemetry;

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

        _uiPost(() => ApplyTelemetry(snapshot));
    }

    private void ApplyTelemetry(InferenceTelemetrySnapshot snapshot)
    {
        InferenceTelemetry = snapshot ?? InferenceTelemetrySnapshot.Empty;
        RebuildSlotCards(InferenceTelemetry.Slots);
        OnPropertyChanged(nameof(IsSlotsSectionVisible));
    }

    private void RebuildSlotCards(System.Collections.Generic.IReadOnlyList<SlotInferenceTelemetry> slots)
    {
        // Update in place when the card count is unchanged to keep the ItemsControl stable.
        if (Slots.Count == slots.Count)
        {
            for (var i = 0; i < slots.Count; i++)
            {
                Slots[i].UpdateFrom(slots[i]);
            }

            return;
        }

        Slots.Clear();
        foreach (var slot in slots)
        {
            Slots.Add(new SlotTelemetryCardModel(slot));
        }
    }

    private void OnSampled(HardwareSnapshot snapshot) => _uiPost(() => ApplySnapshot(snapshot));

    private void ApplySnapshot(HardwareSnapshot? snapshot)
    {
        Snapshot = snapshot;
        RebuildGpuCards(snapshot);
    }

    private void RebuildGpuCards(HardwareSnapshot? snapshot)
    {
        var merged = GpuStatusMerger.Merge(snapshot?.Inventory, snapshot?.Gpus ?? Array.Empty<GpuLiveSample>());

        // Update in place when the card count is unchanged to keep the ItemsControl stable.
        if (Gpus.Count == merged.Count)
        {
            for (var i = 0; i < merged.Count; i++)
            {
                // UpdateFrom derives every displayed reading (including the
                // reliability indicators) from the new sample and the current
                // preferences in a single idempotent formatting pass, so no
                // second pass is needed on this path.
                Gpus[i].UpdateFrom(merged[i]);
            }

            return;
        }

        Gpus.Clear();
        foreach (var gpu in merged)
        {
            Gpus.Add(new GpuCardModel(gpu));
        }

        RefreshGpuCardVisibility();
    }

    private static double? RatioPercent(long? used, long? total) =>
        used.HasValue && total.HasValue && total.Value > 0
            ? Math.Clamp(used.Value / (double)total.Value * 100.0, 0, 100)
            : null;
}

/// <summary>
/// Single source of the sensor reliability warning wording. The suffix is always
/// appended to a freshly formatted reading, never to an already-suffixed string,
/// so repeated formatting can never accumulate duplicate warnings and clearing
/// the preference immediately restores the plain reading.
/// </summary>
internal static class SensorReliabilityText
{
    internal const string UnreliableSuffix = " (sensor unreliable)";

    internal static string Apply(string value, bool unreliable) =>
        unreliable ? value + UnreliableSuffix : value;
}

/// <summary>
/// Display model for a single GPU card on the Monitoring page. Formatted text
/// is computed once per snapshot so the view stays free of logic.
/// </summary>
public sealed partial class GpuCardModel : ViewModelBase
{
    [ObservableProperty]
    private string _title = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _identity = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _utilization = MetricFormat.NotAvailable;

    [ObservableProperty]
    private double? _utilizationProgress;

    [ObservableProperty]
    private string _memory = MetricFormat.NotAvailable;

    [ObservableProperty]
    private double? _memoryProgress;

    [ObservableProperty]
    private string _temperature = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _power = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _fan = MetricFormat.NotAvailable;

    [ObservableProperty]
    private bool _hasUtilization;

    [ObservableProperty]
    private bool _hasMemory;

    // Per-row visibility driven by the user's monitoring preferences. Hidden or
    // disabled meters collapse their rows, leaving no empty space.
    [ObservableProperty]
    private bool _isUtilizationVisible = true;

    [ObservableProperty]
    private bool _isMemoryVisible = true;

    [ObservableProperty]
    private bool _isTemperatureVisible = true;

    [ObservableProperty]
    private bool _isPowerVisible = true;

    [ObservableProperty]
    private bool _isFanVisible = true;

    private string _stableKey = MonitoringSettings.StableKey(null, -1);

    public GpuCardModel()
    {
    }

    public GpuCardModel(GpuDisplayInfo gpu) => UpdateFrom(gpu);

    /// <summary>Stable configuration key for this GPU's monitoring preferences.</summary>
    public string StableKey => _stableKey;

    /// <summary>The shared monitoring settings backing this card's preferences, once applied.</summary>
    private MonitoringSettings? _settings;

    /// <summary>
    /// Effective reliability for one GPU metric: the global preference OR the
    /// individual per-GPU preference. Clearing the global flag never touches
    /// stored per-GPU flags, and changing either never affects the metric's
    /// enabled state.
    /// </summary>
    private static bool IsSensorFlagged(MonitoringSettings? settings, string gpuKey, MonitoringMetric metric) =>
        settings is not null && (settings.IsUnreliable(metric) || settings.IsGpuMetricUnreliable(gpuKey, metric));

    /// <summary>
    /// Derives every sensor display string (utilisation, memory, temperature,
    /// power and fan) from the latest underlying measurements and the current
    /// reliability preferences. This is the single formatting path for sensor
    /// text: it is idempotent, so calling it after every sample and every
    /// preference change always yields exactly one warning suffix per flagged
    /// sensor, and clearing all applicable flags immediately restores the plain
    /// reading. Measurements and their units are always the real ones.
    /// </summary>
    private void FormatSensorReadings()
    {
        var settings = _settings;
        var key = StableKey;

        Utilization = SensorReliabilityText.Apply(
            MetricFormat.FormatPercent(LatestUtilizationPercent),
            IsSensorFlagged(settings, key, MonitoringMetric.GpuUtilization));
        Memory = SensorReliabilityText.Apply(
            MetricFormat.FormatBytesPair(LatestMemoryUsedBytes, LatestMemoryTotalBytes),
            IsSensorFlagged(settings, key, MonitoringMetric.GpuMemory));
        Fan = SensorReliabilityText.Apply(
            MetricFormat.FormatFanSpeed(LatestFanPercent),
            IsSensorFlagged(settings, key, MonitoringMetric.GpuFan));
        Temperature = SensorReliabilityText.Apply(
            MetricFormat.FormatTemperature(LatestTemperatureCelsius),
            IsSensorFlagged(settings, key, MonitoringMetric.GpuTemperature));
        Power = SensorReliabilityText.Apply(
            MetricFormat.FormatPower(LatestPowerWatts),
            IsSensorFlagged(settings, key, MonitoringMetric.GpuPower));
    }

    /// <summary>Applies this GPU's per-GPU and global visibility preferences to the card rows.</summary>
    public void ApplyMonitoringSettings(MonitoringSettings settings)
    {
        _settings = settings;
        ApplyMetricVisibility();

        // Unreliable sensors are displayed but clearly flagged. The reading is
        // re-derived from the latest measurement every time, so this is safe to
        // call repeatedly without duplicating the warning suffix.
        FormatSensorReadings();
    }

    /// <summary>
    /// Recomputes all five metric row visibility flags from the current
    /// preferences for this card's stable GPU key. No-op until monitoring
    /// settings have been applied. Called on every identity change so that a
    /// replacement GPU at the same index inherits its own preferences rather
    /// than the previous device's.
    /// </summary>
    private void ApplyMetricVisibility()
    {
        var settings = _settings;
        if (settings is null)
        {
            return;
        }

        var key = StableKey;
        IsUtilizationVisible = IsMetricRowVisible(settings, key, MonitoringMetric.GpuUtilization);
        IsMemoryVisible = IsMetricRowVisible(settings, key, MonitoringMetric.GpuMemory);
        IsTemperatureVisible = IsMetricRowVisible(settings, key, MonitoringMetric.GpuTemperature);
        IsPowerVisible = IsMetricRowVisible(settings, key, MonitoringMetric.GpuPower);
        IsFanVisible = IsMetricRowVisible(settings, key, MonitoringMetric.GpuFan);
    }

    private static bool IsMetricRowVisible(MonitoringSettings settings, string gpuKey, MonitoringMetric metric) =>
        settings.GetGpuState(gpuKey, metric) != MonitoringMetricState.Disabled
        && settings.GetGpuState(gpuKey, metric) != MonitoringMetricState.Hidden;

    private double? LatestUtilizationPercent;
    private long? LatestMemoryUsedBytes;
    private long? LatestMemoryTotalBytes;
    private double? LatestFanPercent;
    private double? LatestTemperatureCelsius;
    private double? LatestPowerWatts;

    public void UpdateFrom(GpuDisplayInfo gpu)
    {
        // When the physical GPU behind this card changes (e.g. a replacement
        // device at the same index), the stable key changes with it and the
        // metric visibility preferences must be recalculated for the new
        // identity. Unchanged identities skip the recalculation entirely.
        var previousKey = _stableKey;
        _stableKey = MonitoringSettings.StableKey(gpu.Uuid, gpu.DeviceId, gpu.Index);
        var identityChanged = !string.Equals(previousKey, _stableKey, StringComparison.Ordinal);

        var name = MetricFormat.OrNotAvailable(gpu.Name);
        Title = "GPU " + gpu.Index + " — " + name;

        var identity = MetricFormat.OrNotAvailable(gpu.DeviceId);
        if (gpu.DedicatedMemoryBytes.HasValue)
        {
            identity += "  ·  " + MetricFormat.FormatBytes(gpu.DedicatedMemoryBytes.Value) + " dedicated";
        }

        Identity = identity;

        var sample = gpu.Sample;
        UtilizationProgress = sample?.UtilizationPercent;
        HasUtilization = sample?.UtilizationPercent.HasValue == true;
        MemoryProgress = sample is { MemoryUsedBytes: { } used, MemoryTotalBytes: { } total } && total > 0
            ? Math.Clamp(used / (double)total * 100.0, 0, 100)
            : null;
        HasMemory = MemoryProgress.HasValue;
        LatestUtilizationPercent = sample?.UtilizationPercent;
        LatestMemoryUsedBytes = sample?.MemoryUsedBytes;
        LatestMemoryTotalBytes = sample?.MemoryTotalBytes;
        LatestTemperatureCelsius = sample?.TemperatureCelsius;
        LatestPowerWatts = sample?.PowerDrawWatts;
        LatestFanPercent = sample?.FanSpeedPercent;

        if (identityChanged)
        {
            ApplyMetricVisibility();
        }

        FormatSensorReadings();
    }
}

/// <summary>
/// Display model for a single inference slot on the Monitoring page. Every row
/// distinguishes live measurements from the last completed request, and shows an
/// em dash for anything the backend did not report.
/// </summary>
public sealed partial class SlotTelemetryCardModel : ViewModelBase
{
    [ObservableProperty]
    private string _title = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _state = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _contextOccupancy = MetricFormat.NotAvailable;

    [ObservableProperty]
    private double? _contextProgress;

    [ObservableProperty]
    private string _prefixSimilarity = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _lastRequest = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _truncation = MetricFormat.NotAvailable;

    public SlotTelemetryCardModel()
    {
    }

    public SlotTelemetryCardModel(SlotInferenceTelemetry slot) => UpdateFrom(slot);

    public void UpdateFrom(SlotInferenceTelemetry slot)
    {
        Title = slot.IsAttributed ? "Slot " + slot.SlotId.ToString() : "Unattributed slot";
        State = slot.IsProcessing ? "Processing" : "Idle";

        ContextOccupancy = MetricFormat.FormatTokenPair(slot.ContextTokensOccupied, slot.ContextCapacityTokens);
        ContextProgress = slot.ContextUtilizationPercent;
        PrefixSimilarity = slot.PrefixSimilarity.HasValue
            ? slot.PrefixSimilarity.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
            : MetricFormat.NotAvailable;

        var prompt = slot.LastRequestPromptTokens.HasValue
            ? slot.LastRequestPromptTokens.Value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)
            : MetricFormat.NotAvailable;
        var generated = slot.LastRequestGeneratedTokens.HasValue
            ? slot.LastRequestGeneratedTokens.Value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)
            : MetricFormat.NotAvailable;
        var promptRate = MetricFormat.FormatRate(slot.LastRequestPromptTokensPerSecond);
        var generationRate = MetricFormat.FormatRate(slot.LastRequestGenerationTokensPerSecond);
        LastRequest = "Last request: " + prompt + " prompt tokens (" + promptRate + "), "
            + generated + " generated tokens (" + generationRate + ")";

        Truncation = slot.LastRequestTruncated switch
        {
            true => "Context was truncated",
            false => "No truncation",
            null => MetricFormat.NotAvailable,
        };
    }
}