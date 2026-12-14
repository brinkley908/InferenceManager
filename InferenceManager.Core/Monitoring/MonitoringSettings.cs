using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace InferenceManager.Core;

/// <summary>
/// Overall monitoring configuration preset. Standard preserves the current
/// monitoring behaviour (everything visible and collected); Performance
/// disables nonessential monitoring and its background processing; Custom
/// keeps whatever individual configuration the user has chosen.
/// </summary>
public enum MonitoringMode
{
    Standard = 0,
    Performance = 1,
    Custom = 2,
}

/// <summary>
/// The individually configurable monitoring metrics. Hardware metrics map to
/// a shared data source (host resource reader or GPU metrics reader); telemetry
/// metrics are derived from the managed server's output.
/// </summary>
public enum MonitoringMetric
{
    CpuUtilization = 0,
    SystemMemory = 1,
    GpuUtilization = 2,
    GpuMemory = 3,
    GpuTemperature = 4,
    GpuPower = 5,
    GpuFan = 6,
    GenerationThroughput = 7,
    PromptProcessingThroughput = 8,
    ContextUtilization = 9,
    SlotActivity = 10,
    PrefixCache = 11,
    Truncation = 12,
}

/// <summary>
/// Per-metric visibility preference. Distinguishes hiding from disabling:
/// a Hidden metric is still collected (its data source keeps running) but is
/// never displayed; a Disabled metric is neither displayed nor collected.
/// </summary>
public enum MonitoringMetricState
{
    Displayed = 0,
    Hidden = 1,
    Disabled = 2,
}

/// <summary>Mutable per-metric preference record used for JSON persistence.</summary>
public sealed class MonitoringMetricPreference
{
    public MonitoringMetricState State { get; set; } = MonitoringMetricState.Displayed;

    /// <summary>
    /// True when the underlying sensor is known to be unreliable — for example
    /// a GPU that physically has spinning fans but always reports 0 % fan speed.
    /// Unreliable metrics are still displayed, clearly flagged, so users are not
    /// misled by the fabricated-looking value.
    /// </summary>
    public bool Unreliable { get; set; }
}

/// <summary>
/// User-controlled monitoring configuration: preset mode, sampling intervals,
/// live log viewer toggle and per-metric visibility preferences, including
/// per-GPU overrides keyed by stable hardware identifiers. The default
/// configuration reproduces the previous fixed behaviour exactly, so existing
/// users without any monitoring preferences keep their current behaviour.
/// All members are thread-safe.
/// </summary>
public sealed class MonitoringSettings : INotifyPropertyChanged
{
    /// <summary>Default hardware sampling interval, matching the original fixed two seconds.</summary>
    public const int DefaultHardwareSamplingIntervalMs = 2000;

    /// <summary>Smallest permitted hardware sampling interval, matching the sampler's own minimum.</summary>
    public const int MinimumHardwareSamplingIntervalMs = 100;

    /// <summary>Default telemetry display refresh interval: 0 means every update is shown.</summary>
    public const int DefaultTelemetryDisplayRefreshIntervalMs = 0;

    /// <summary>All individually configurable metrics, in display order.</summary>
    public static readonly IReadOnlyList<MonitoringMetric> AllMetrics = new[]
    {
        MonitoringMetric.CpuUtilization,
        MonitoringMetric.SystemMemory,
        MonitoringMetric.GpuUtilization,
        MonitoringMetric.GpuMemory,
        MonitoringMetric.GpuTemperature,
        MonitoringMetric.GpuPower,
        MonitoringMetric.GpuFan,
        MonitoringMetric.GenerationThroughput,
        MonitoringMetric.PromptProcessingThroughput,
        MonitoringMetric.ContextUtilization,
        MonitoringMetric.SlotActivity,
        MonitoringMetric.PrefixCache,
        MonitoringMetric.Truncation,
    };

    /// <summary>Metrics sourced from the per-GPU reader (one shared nvidia-smi query).</summary>
    public static readonly IReadOnlyList<MonitoringMetric> GpuMetrics = new[]
    {
        MonitoringMetric.GpuUtilization,
        MonitoringMetric.GpuMemory,
        MonitoringMetric.GpuTemperature,
        MonitoringMetric.GpuPower,
        MonitoringMetric.GpuFan,
    };

    /// <summary>Metrics derived from the managed server's output rather than hardware.</summary>
    public static readonly IReadOnlyList<MonitoringMetric> TelemetryMetrics = new[]
    {
        MonitoringMetric.GenerationThroughput,
        MonitoringMetric.PromptProcessingThroughput,
        MonitoringMetric.ContextUtilization,
        MonitoringMetric.SlotActivity,
        MonitoringMetric.PrefixCache,
        MonitoringMetric.Truncation,
    };

    /// <summary>Hardware sensor metrics that may be individually marked unreliable.</summary>
    public static readonly IReadOnlyList<MonitoringMetric> HardwareSensorMetrics = new[]
    {
        MonitoringMetric.CpuUtilization,
        MonitoringMetric.SystemMemory,
        MonitoringMetric.GpuUtilization,
        MonitoringMetric.GpuMemory,
        MonitoringMetric.GpuTemperature,
        MonitoringMetric.GpuPower,
        MonitoringMetric.GpuFan,
    };

    /// <summary>Metrics Performance mode disables as nonessential.</summary>
    private static readonly MonitoringMetric[] NonEssentialMetrics =
    {
        MonitoringMetric.GpuTemperature,
        MonitoringMetric.GpuPower,
        MonitoringMetric.GpuFan,
        MonitoringMetric.PrefixCache,
        MonitoringMetric.Truncation,
    };

    private readonly object _gate = new();
    private Dictionary<MonitoringMetric, MonitoringMetricPreference> _metricPreferences = new();
    private Dictionary<string, Dictionary<MonitoringMetric, MonitoringMetricPreference>> _gpuMetricPreferences = new();
    private MonitoringMode _mode = MonitoringMode.Standard;
    private int _hardwareSamplingIntervalMs = DefaultHardwareSamplingIntervalMs;
    private int _telemetryDisplayRefreshIntervalMs = DefaultTelemetryDisplayRefreshIntervalMs;
    private bool _enableLiveLogViewer = true;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Current preset mode. Use <see cref="ApplyMode"/> to reconfigure the
    /// individual metric preferences; the setter exists for JSON persistence.
    /// </summary>
    public MonitoringMode Mode
    {
        get => _mode;
        set => Set(ref _mode, value);
    }

    /// <summary>Hardware sampling interval in milliseconds; always at least <see cref="MinimumHardwareSamplingIntervalMs"/>.</summary>
    public int HardwareSamplingIntervalMs
    {
        get => Volatile.Read(ref _hardwareSamplingIntervalMs);
        set => Set(ref _hardwareSamplingIntervalMs, Math.Max(MinimumHardwareSamplingIntervalMs, value));
    }

    /// <summary>
    /// Telemetry display refresh interval in milliseconds. 0 displays every
    /// telemetry update immediately (the historical behaviour).
    /// </summary>
    public int TelemetryDisplayRefreshIntervalMs
    {
        get => Volatile.Read(ref _telemetryDisplayRefreshIntervalMs);
        set => Set(ref _telemetryDisplayRefreshIntervalMs, Math.Max(0, value));
    }

    /// <summary>Enables or disables live additions to the log viewer.</summary>
    public bool EnableLiveLogViewer
    {
        get => _enableLiveLogViewer;
        set => Set(ref _enableLiveLogViewer, value);
    }

    /// <summary>Global per-metric preferences (JSON-visible; mutate through the methods below).</summary>
    public Dictionary<MonitoringMetric, MonitoringMetricPreference> MetricPreferences
    {
        get { lock (_gate) { return _metricPreferences; } }
        set { lock (_gate) { _metricPreferences = value ?? new(); } RaiseMetricsChanged(); }
    }

    /// <summary>Per-GPU overrides keyed by stable hardware identifier (JSON-visible).</summary>
    public Dictionary<string, Dictionary<MonitoringMetric, MonitoringMetricPreference>> GpuMetricPreferences
    {
        get { lock (_gate) { return _gpuMetricPreferences; } }
        set { lock (_gate) { _gpuMetricPreferences = value ?? new(); } RaiseMetricsChanged(); }
    }

    // ---- Global metric state ----

    /// <summary>Effective state of a globally configured metric.</summary>
    public MonitoringMetricState GetState(MonitoringMetric metric)
    {
        lock (_gate)
        {
            return _metricPreferences.TryGetValue(metric, out var preference)
                ? preference.State
                : MonitoringMetricState.Displayed;
        }
    }

    public void SetState(MonitoringMetric metric, MonitoringMetricState state)
    {
        lock (_gate)
        {
            _metricPreferences[metric] = new MonitoringMetricPreference
            {
                State = state,
                Unreliable = _metricPreferences.TryGetValue(metric, out var existing) && existing.Unreliable,
            };
        }

        RaiseMetricsChanged();
    }

    /// <summary>True when a disabled metric must not be collected.</summary>
    public bool IsCollecting(MonitoringMetric metric) => GetState(metric) != MonitoringMetricState.Disabled;

    /// <summary>True when a non-disabled metric may be displayed.</summary>
    public bool IsDisplayed(MonitoringMetric metric) => GetState(metric) == MonitoringMetricState.Displayed;

    public bool IsUnreliable(MonitoringMetric metric)
    {
        lock (_gate)
        {
            return _metricPreferences.TryGetValue(metric, out var preference) && preference.Unreliable;
        }
    }

    /// <summary>
    /// Marks a hardware sensor as unreliable. Only hardware sensor metrics can
    /// be unreliable; marking a telemetry metric throws.
    /// </summary>
    public void SetUnreliable(MonitoringMetric metric, bool unreliable)
    {
        if (!HardwareSensorMetrics.Contains(metric))
        {
            throw new ArgumentException($"Metric {metric} is not a hardware sensor and cannot be marked unreliable.", nameof(metric));
        }

        lock (_gate)
        {
            _metricPreferences[metric] = new MonitoringMetricPreference
            {
                State = _metricPreferences.TryGetValue(metric, out var existing) ? existing.State : MonitoringMetricState.Displayed,
                Unreliable = unreliable,
            };
        }

        RaiseMetricsChanged();
    }

    /// <summary>
    /// Stable configuration key for a discovered GPU: the PCI device identifier
    /// when known, otherwise the enumeration index. Keys survive GPU reordering
    /// across reboots when the device id is available.
    /// </summary>
    public static string StableKey(string? deviceId, int index) =>
        string.IsNullOrWhiteSpace(deviceId) ? "index:" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) : deviceId.Trim();

    // ---- Per-GPU metric state ----

    /// <summary>
    /// Effective state of a GPU metric for one GPU: the per-GPU override when
    /// present, otherwise the global preference.
    /// </summary>
    public MonitoringMetricState GetGpuState(string gpuKey, MonitoringMetric metric)
    {
        if (!GpuMetrics.Contains(metric))
        {
            throw new ArgumentException($"Metric {metric} is not a GPU metric.", nameof(metric));
        }

        lock (_gate)
        {
            if (_gpuMetricPreferences.TryGetValue(gpuKey, out var overrides)
                && overrides.TryGetValue(metric, out var preference))
            {
                return preference.State;
            }
        }

        return GetState(metric);
    }

    public void SetGpuState(string gpuKey, MonitoringMetric metric, MonitoringMetricState state)
    {
        if (!GpuMetrics.Contains(metric))
        {
            throw new ArgumentException($"Metric {metric} is not a GPU metric.", nameof(metric));
        }

        lock (_gate)
        {
            if (!_gpuMetricPreferences.TryGetValue(gpuKey, out var overrides))
            {
                overrides = new Dictionary<MonitoringMetric, MonitoringMetricPreference>();
                _gpuMetricPreferences[gpuKey] = overrides;
            }

            overrides[metric] = new MonitoringMetricPreference
            {
                State = state,
                Unreliable = overrides.TryGetValue(metric, out var existing) && existing.Unreliable,
            };
        }

        RaiseMetricsChanged();
    }

    public bool IsGpuMetricUnreliable(string gpuKey, MonitoringMetric metric)
    {
        lock (_gate)
        {
            return _gpuMetricPreferences.TryGetValue(gpuKey, out var overrides)
                && overrides.TryGetValue(metric, out var preference)
                && preference.Unreliable;
        }
    }

    /// <summary>Marks one sensor of one GPU as unreliable, without affecting any other metric or GPU.</summary>
    public void SetGpuUnreliable(string gpuKey, MonitoringMetric metric, bool unreliable)
    {
        if (!GpuMetrics.Contains(metric))
        {
            throw new ArgumentException($"Metric {metric} is not a GPU metric.", nameof(metric));
        }

        lock (_gate)
        {
            if (!_gpuMetricPreferences.TryGetValue(gpuKey, out var overrides))
            {
                overrides = new Dictionary<MonitoringMetric, MonitoringMetricPreference>();
                _gpuMetricPreferences[gpuKey] = overrides;
            }

            overrides[metric] = new MonitoringMetricPreference
            {
                State = overrides.TryGetValue(metric, out var existing) ? existing.State : MonitoringMetricState.Displayed,
                Unreliable = unreliable,
            };
        }

        RaiseMetricsChanged();
    }

    /// <summary>
    /// True when at least one GPU metric must be collected, meaning the shared
    /// GPU data source (nvidia-smi query and inventory discovery) has to keep
    /// running. A source is only stopped when no enabled metric needs it.
    /// </summary>
    public bool IsGpuSourceNeeded => GpuMetrics.Any(metric => GetState(metric) != MonitoringMetricState.Disabled)
        || GpuMetricPreferences.Values.Any(overrides => overrides.Values.Any(preference => preference.State != MonitoringMetricState.Disabled));

    /// <summary>True when at least one telemetry-derived metric is still collected.</summary>
    public bool IsAnyTelemetryCollecting => TelemetryMetrics.Any(IsCollecting);

    /// <summary>Applies a preset mode to the individual metric preferences.</summary>
    public void ApplyMode(MonitoringMode mode)
    {
        Mode = mode;
        switch (mode)
        {
            case MonitoringMode.Standard:
                ResetToDefaults();
                break;

            case MonitoringMode.Performance:
                lock (_gate)
                {
                    foreach (var metric in NonEssentialMetrics)
                    {
                        _metricPreferences[metric] = new MonitoringMetricPreference
                        {
                            State = MonitoringMetricState.Disabled,
                            Unreliable = false,
                        };
                    }
                }

                EnableLiveLogViewer = false;
                RaiseMetricsChanged();
                break;

            case MonitoringMode.Custom:
                // Keep every individual preference exactly as configured.
                break;
        }
    }

    /// <summary>Restores the default configuration: Standard mode, everything visible and collected.</summary>
    public void ResetToDefaults()
    {
        lock (_gate)
        {
            _metricPreferences = new Dictionary<MonitoringMetric, MonitoringMetricPreference>();
            _gpuMetricPreferences = new Dictionary<string, Dictionary<MonitoringMetric, MonitoringMetricPreference>>();
        }

        _hardwareSamplingIntervalMs = DefaultHardwareSamplingIntervalMs;
        _telemetryDisplayRefreshIntervalMs = DefaultTelemetryDisplayRefreshIntervalMs;
        _enableLiveLogViewer = true;
        _mode = MonitoringMode.Standard;

        RaiseMetricsChanged();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HardwareSamplingIntervalMs)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TelemetryDisplayRefreshIntervalMs)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EnableLiveLogViewer)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Mode)));
    }

    /// <summary>
    /// Validates the monitoring configuration. Intervals are clamped on assignment,
    /// so they can never become invalid; the method exists so the settings page
    /// can aggregate all validation issues in one place.
    /// </summary>
    public IReadOnlyList<string> Validate() => Array.Empty<string>();

    /// <summary>Coarse notification that some metric preference changed; consumers recompute derived state.</summary>
    public event Action? MetricsChanged;

    private void RaiseMetricsChanged() => MetricsChanged?.Invoke();

    private void Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}