using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace InferenceManager.Core;

/// <summary>
/// Overall monitoring configuration preset. Standard preserves the current
/// monitoring behaviour (everything visible and collected); Performance
/// disables nonessential monitoring and its background processing; Minimal
/// disables every optional monitoring source while essential process
/// supervision remains active; Custom keeps whatever individual
/// configuration the user has chosen.
/// </summary>
public enum MonitoringMode
{
    Standard = 0,
    Performance = 1,
    Custom = 2,
    Minimal = 3,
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
    KvCacheUtilization = 13,
}

/// <summary>
/// Per-metric on/off preference. Displayed means the metric is shown and its
/// optional collection is enabled; Disabled means it is hidden and its optional
/// collection is stopped. Hidden is a legacy value kept only so that settings
/// files and profiles written by older versions remain readable: it is treated
/// exactly like Disabled (off). New code only writes Displayed or Disabled.
/// The numeric values must never be renumbered.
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
    /// <summary>
    /// The explicit per-metric state override. Null means no explicit override:
    /// the metric inherits the global preference. Entries created only to record
    /// an unreliable-sensor flag leave this null so that later global changes
    /// still take effect. The property is omitted from JSON when null so that
    /// files written by this build remain readable by the previous assembly,
    /// which requires a State value (it interprets its absence as Displayed).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MonitoringMetricState? State { get; set; }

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

    /// <summary>Default static hardware inventory refresh interval: 60 seconds.</summary>
    public const int DefaultHardwareInventoryRefreshIntervalMs = 60000;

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
    private int _hardwareInventoryRefreshIntervalMs = DefaultHardwareInventoryRefreshIntervalMs;
    private int _telemetryDisplayRefreshIntervalMs = DefaultTelemetryDisplayRefreshIntervalMs;
    private bool _enableLiveLogViewer = true;
    private bool _resetStatisticsOnModeChange = true;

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
    /// Static hardware inventory refresh interval in milliseconds. Inventory
    /// discovery (host identity, GPU information, driver information) is cached
    /// and only repeated when the cache expires or the user requests a manual
    /// refresh; live measurements are never cached.
    /// </summary>
    public int HardwareInventoryRefreshIntervalMs
    {
        get => Volatile.Read(ref _hardwareInventoryRefreshIntervalMs);
        set => Set(ref _hardwareInventoryRefreshIntervalMs, Math.Max(MinimumHardwareSamplingIntervalMs, value));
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

    /// <summary>
    /// When true (the default), switching the monitoring preset mode automatically
    /// resets the cumulative throughput statistics so that a mode transition never
    /// blends samples from differently-configured collection regimes. When false,
    /// statistics are retained across mode changes.
    /// </summary>
    public bool ResetStatisticsOnModeChange
    {
        get => _resetStatisticsOnModeChange;
        set => Set(ref _resetStatisticsOnModeChange, value);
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

    /// <summary>
    /// Maps the legacy Hidden state onto the current off state so that settings
    /// and profiles written by older versions behave like Disabled without being
    /// rewritten. The persisted numeric values are preserved untouched.
    /// </summary>
    private static MonitoringMetricState NormalizeState(MonitoringMetricState state)
        => state == MonitoringMetricState.Hidden ? MonitoringMetricState.Disabled : state;

    /// <summary>Effective state of a globally configured metric.</summary>
    public MonitoringMetricState GetState(MonitoringMetric metric)
    {
        lock (_gate)
        {
            return _metricPreferences.TryGetValue(metric, out var preference)
                   && preference.State is MonitoringMetricState state
                ? NormalizeState(state)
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

    /// <summary>True when an enabled (on) metric is collected.</summary>
    public bool IsCollecting(MonitoringMetric metric) => GetState(metric) == MonitoringMetricState.Displayed;

    /// <summary>True when an enabled (on) metric may be displayed.</summary>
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
                State = _metricPreferences.TryGetValue(metric, out var existing) ? existing.State : null,
                Unreliable = unreliable,
            };
        }

        RaiseMetricsChanged();
    }

    /// <summary>
    /// Stable configuration key for a discovered GPU: the GPU UUID when known,
    /// then the PCI bus address, otherwise the enumeration index. UUIDs are the
    /// only identifier that stays unique across two physically identical cards,
    /// so they give each card independent monitoring preferences.
    /// </summary>
    public static string StableKey(string? uuid, string? deviceId, int index)
    {
        if (!string.IsNullOrWhiteSpace(uuid))
        {
            return uuid.Trim();
        }

        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            return deviceId.Trim();
        }

        return "index:" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Legacy two-argument form retained for compatibility: resolves to the PCI
    /// bus address when known, otherwise the enumeration index.
    /// </summary>
    public static string StableKey(string? deviceId, int index) => StableKey(null, deviceId, index);

    /// <summary>
    /// Migrates legacy per-GPU preference entries to the current UUID-based
    /// stable keys once a hardware inventory has been discovered.
    /// Migration is deliberately conservative: an entry is moved only when it
    /// resolves unambiguously to exactly one discovered GPU (a PCI bus address
    /// or enumeration index key belonging to one card). Keys that could belong
    /// to more than one identical card — for example device-type identifiers —
    /// are left untouched rather than silently assigned to the wrong GPU.
    /// </summary>
    /// <returns>Number of preference entries migrated to a new key.</returns>
    public int MigrateGpuPreferences(IReadOnlyList<GpuInventoryInfo>? discoveredGpus)
    {
        if (discoveredGpus is null || discoveredGpus.Count == 0)
        {
            return 0;
        }

        var migrated = 0;
        lock (_gate)
        {
            foreach (var legacyKey in _gpuMetricPreferences.Keys.ToList())
            {
                var matches = discoveredGpus.Count(gpu => MatchesLegacyKey(legacyKey, gpu));
                if (matches != 1)
                {
                    // Ambiguous or unknown: never guess which GPU a key belonged to.
                    continue;
                }

                var target = discoveredGpus.First(gpu => MatchesLegacyKey(legacyKey, gpu));
                var newKey = StableKey(target.Uuid, target.DeviceId, target.Index);
                if (newKey == legacyKey)
                {
                    continue; // Already the current stable key.
                }

                var overrides = _gpuMetricPreferences[legacyKey];
                _gpuMetricPreferences.Remove(legacyKey);

                if (!_gpuMetricPreferences.TryGetValue(newKey, out var existing))
                {
                    _gpuMetricPreferences[newKey] = overrides;
                }
                else
                {
                    // Merge without overwriting entries that already exist for the target GPU.
                    foreach (var (metric, preference) in overrides)
                    {
                        existing.TryAdd(metric, preference);
                    }
                }

                migrated++;
            }
        }

        if (migrated > 0)
        {
            RaiseMetricsChanged();
        }

        return migrated;
    }

    private static bool MatchesLegacyKey(string key, GpuInventoryInfo gpu)
    {
        if (key.StartsWith("index:", StringComparison.Ordinal)
            && int.TryParse(key.Substring("index:".Length), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var index))
        {
            return gpu.Index == index;
        }

        return (!string.IsNullOrWhiteSpace(gpu.Uuid) && key == gpu.Uuid.Trim())
            || (!string.IsNullOrWhiteSpace(gpu.DeviceId) && key == gpu.DeviceId.Trim());
    }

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
                && overrides.TryGetValue(metric, out var preference)
                && preference.State is MonitoringMetricState state)
            {
                return NormalizeState(state);
            }
        }

        // No explicit per-GPU state override (or the entry only records the
        // unreliable flag): inherit the effective global preference.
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

            // A null state means "inherit the global preference": changing the
            // reliability flag must never enable (or disable) a metric on its
            // own, and must not pin the state so that later global changes are
            // shadowed for this GPU.
            overrides[metric] = new MonitoringMetricPreference
            {
                State = overrides.TryGetValue(metric, out var existing) ? existing.State : null,
                Unreliable = unreliable,
            };
        }

        RaiseMetricsChanged();
    }

    /// <summary>
    /// True when at least one GPU metric is switched on, meaning the shared
    /// GPU data source (nvidia-smi query and inventory discovery) has to keep
    /// running. A source is only stopped when no enabled metric needs it; in
    /// Minimal mode the GPU source is suspended unconditionally. Legacy Hidden
    /// states count as off and never keep a source alive on their own.
    /// </summary>
    public bool IsGpuSourceNeeded => Mode != MonitoringMode.Minimal
        && (GpuMetrics.Any(metric => GetState(metric) == MonitoringMetricState.Displayed)
            || GpuMetricPreferences.Values.Any(overrides => overrides.Values.Any(preference => preference.State is MonitoringMetricState state && NormalizeState(state) == MonitoringMetricState.Displayed)));

    /// <summary>True when at least one telemetry-derived metric is still collected.</summary>
    public bool IsAnyTelemetryCollecting => Mode != MonitoringMode.Minimal && TelemetryMetrics.Any(IsCollecting);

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

            case MonitoringMode.Minimal:
                // Suspend every optional monitoring source: all metrics are
                // disabled and live log viewer updates stop. Essential process
                // supervision (state changes, error detection, graceful
                // shutdown, output draining) is unaffected.
                lock (_gate)
                {
                    foreach (var metric in AllMetrics)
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
        _hardwareInventoryRefreshIntervalMs = DefaultHardwareInventoryRefreshIntervalMs;
        _telemetryDisplayRefreshIntervalMs = DefaultTelemetryDisplayRefreshIntervalMs;
        _enableLiveLogViewer = true;
        _resetStatisticsOnModeChange = true;
        _mode = MonitoringMode.Standard;

        RaiseMetricsChanged();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HardwareSamplingIntervalMs)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HardwareInventoryRefreshIntervalMs)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TelemetryDisplayRefreshIntervalMs)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EnableLiveLogViewer)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ResetStatisticsOnModeChange)));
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