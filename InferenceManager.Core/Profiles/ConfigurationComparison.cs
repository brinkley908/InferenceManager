namespace InferenceManager.Core;

/// <summary>
/// The effective monitoring metric configuration visible from one comparison
/// side: the normalised effective state (legacy Hidden already mapped onto
/// Disabled), whether the state is an explicit non-default override, the
/// sensor reliability flag, and whether the value comes from a global
/// (as opposed to per-GPU) preference. Value equality (record struct) drives
/// the row difference check: for global rows a stored state equal to the
/// global default is normalised to match an absent preference, while per-GPU
/// rows keep the explicit-versus-inherited distinction.
/// </summary>
public readonly record struct MonitoringMetricComparison(
    MonitoringMetricState State,
    bool StateIsExplicit,
    bool Unreliable,
    bool IsGlobal = false);

/// <summary>
/// One comparable configuration setting. Values are typed (not pre-formatted):
/// presentation, unit formatting and On/Off rendering stay in the UI layer.
/// A null value means "not set"; lists preserve their configured order;
/// API keys are never read, stored or exposed here.
/// </summary>
public sealed class ConfigurationComparisonRow
{
    /// <summary>Human-friendly setting label.</summary>
    public required string Setting { get; init; }

    /// <summary>Typed left value, or null when unset.</summary>
    public object? LeftValue { get; init; }

    /// <summary>Typed right value, or null when unset.</summary>
    public object? RightValue { get; init; }

    /// <summary>True when the two values differ under the comparison semantics.</summary>
    public required bool IsDifferent { get; init; }
}

/// <summary>A logical group of comparable settings (for example "KV cache").</summary>
public sealed class ConfigurationComparisonGroup
{
    /// <summary>Group heading.</summary>
    public required string Title { get; init; }

    /// <summary>The compared rows, in display order.</summary>
    public required IReadOnlyList<ConfigurationComparisonRow> Rows { get; init; }
}

/// <summary>
/// The result of a read-only configuration comparison. When either side is
/// unavailable (for example a profile without a snapshot) the corresponding
/// message explains it and no rows are produced; the comparison never throws
/// and never mutates either source.
/// </summary>
public sealed class ConfigurationComparisonResult
{
    public ConfigurationComparisonResult(
        IReadOnlyList<ConfigurationComparisonGroup> groups,
        int totalDifferences,
        string? leftMessage,
        string? rightMessage)
    {
        Groups = groups;
        TotalDifferences = totalDifferences;
        LeftMessage = leftMessage;
        RightMessage = rightMessage;
    }

    /// <summary>Grouped comparison rows; empty when a side is unavailable.</summary>
    public IReadOnlyList<ConfigurationComparisonGroup> Groups { get; }

    /// <summary>Total number of differing settings across all groups.</summary>
    public int TotalDifferences { get; }

    /// <summary>Explains why the left configuration could not be compared, or null.</summary>
    public string? LeftMessage { get; }

    /// <summary>Explains why the right configuration could not be compared, or null.</summary>
    public string? RightMessage { get; }

    /// <summary>True when both sides were compared successfully.</summary>
    public bool IsComplete => LeftMessage is null && RightMessage is null;
}

/// <summary>
/// Read-only comparison of two configuration snapshots using an explicit
/// allowlist of every currently supported non-secret configuration setting.
/// Credentials (ApiKey) are never read or exposed; profile metadata (name,
/// identity, creation timestamp, protected designation) is not part of the
/// comparison because it lives on <see cref="ConfigurationProfile"/>, not on
/// the settings snapshots compared here. String and path values use
/// case-sensitive ordinal comparison, preserving Linux path semantics;
/// collection order is significant where order affects launch behaviour;
/// monitoring dictionaries are compared by key and value independent of
/// enumeration order, with legacy Hidden treated exactly like Disabled and
/// per-GPU preferences matched by their stable GPU identity keys.
/// </summary>
public static class ConfigurationComparer
{
    /// <summary>Message reported when a comparison side has no snapshot.</summary>
    public const string SnapshotUnavailableMessage = "Configuration snapshot unavailable.";

    /// <summary>
    /// Message reported when a comparison side contains invalid nested
    /// monitoring preference entries (for example null values produced by a
    /// partially hand-edited or corrupted settings file). The affected side is
    /// marked unavailable; the entries are never repaired or written back.
    /// </summary>
    public const string InvalidMonitoringMessage = "Configuration contains invalid monitoring preference entries.";

    /// <summary>
    /// Setting label of the API port row. Shared as a constant so the
    /// presentation layer can apply port-specific formatting (no thousands
    /// separators) without duplicating the literal.
    /// </summary>
    public const string ApiPortSettingLabel = "API port";

    /// <summary>
    /// Setting label of the backend library directories row. Shared as a
    /// constant so the presentation layer can render directory lists one
    /// entry per line without duplicating the literal.
    /// </summary>
    public const string BackendLibraryDirectoriesSettingLabel = "Backend library directories";

    /// <summary>
    /// Setting label of the model search directories row. Shared as a constant
    /// so the presentation layer can render directory lists one entry per line
    /// without duplicating the literal.
    /// </summary>
    public const string ModelSearchDirectoriesSettingLabel = "Model search directories";

    /// <summary>
    /// Setting label of the GPU offload layers row. A null value means the
    /// engine-managed automatic behaviour and is displayed as "Auto" by the
    /// presentation layer.
    /// </summary>
    public const string GpuOffloadLayersSettingLabel = "GPU offload layers";

    /// <summary>
    /// Setting label of the CPU thread pool size row. A null value means the
    /// engine-managed automatic behaviour and is displayed as "Auto" by the
    /// presentation layer.
    /// </summary>
    public const string CpuThreadsSettingLabel = "CPU thread pool size";

    private const string GpuRowPrefix = "GPU ";
    private const string GpuRowSeparator = " — ";

    /// <summary>
    /// Builds the setting label of a per-GPU monitoring row. The label always
    /// starts with the raw stable GPU identity key followed by the separator
    /// and the metric label, so the presentation layer can swap in a friendly
    /// GPU name while keeping the stable key available (for example as a
    /// tooltip).
    /// </summary>
    public static string BuildGpuRowSetting(string gpuKey, string metricLabel) =>
        GpuRowPrefix + gpuKey + GpuRowSeparator + metricLabel;

    /// <summary>
    /// Parses a per-GPU row setting label back into its stable GPU identity
    /// key and metric label. Returns false for any other setting label; the
    /// out values are then empty. Parsing never guesses an identity.
    /// </summary>
    public static bool TryParseGpuRowSetting(string setting, out string gpuKey, out string metricLabel)
    {
        gpuKey = string.Empty;
        metricLabel = string.Empty;
        if (string.IsNullOrEmpty(setting) || !setting.StartsWith(GpuRowPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var rest = setting.Substring(GpuRowPrefix.Length);
        var separatorIndex = rest.IndexOf(GpuRowSeparator, StringComparison.Ordinal);
        if (separatorIndex <= 0)
        {
            // No separator, or an empty identity key: not a per-GPU row label.
            return false;
        }

        gpuKey = rest.Substring(0, separatorIndex);
        metricLabel = rest.Substring(separatorIndex + GpuRowSeparator.Length);
        return true;
    }

    private static readonly IReadOnlyDictionary<MonitoringMetric, string> MetricLabels =
        new Dictionary<MonitoringMetric, string>
        {
            [MonitoringMetric.CpuUtilization] = "CPU utilisation",
            [MonitoringMetric.SystemMemory] = "System memory",
            [MonitoringMetric.GpuUtilization] = "GPU utilisation",
            [MonitoringMetric.GpuMemory] = "GPU memory",
            [MonitoringMetric.GpuTemperature] = "GPU temperature",
            [MonitoringMetric.GpuPower] = "GPU power",
            [MonitoringMetric.GpuFan] = "GPU fan",
            [MonitoringMetric.GenerationThroughput] = "Generation throughput",
            [MonitoringMetric.PromptProcessingThroughput] = "Prompt processing throughput",
            [MonitoringMetric.ContextUtilization] = "Context utilisation",
            [MonitoringMetric.SlotActivity] = "Slot activity",
            [MonitoringMetric.PrefixCache] = "Prefix cache",
            [MonitoringMetric.Truncation] = "Truncation",
            [MonitoringMetric.KvCacheUtilization] = "KV cache utilisation",
        };

    /// <summary>
    /// Compares two configurations. Passing null for either side represents an
    /// unavailable snapshot and yields the corresponding message without
    /// throwing. Neither source is modified.
    /// </summary>
    public static ConfigurationComparisonResult Compare(InferenceServerSettings? left, InferenceServerSettings? right)
    {
        if (left is null || HasInvalidMonitoringPreferences(left)
            || right is null || HasInvalidMonitoringPreferences(right))
        {
            return new ConfigurationComparisonResult(
                [], totalDifferences: 0,
                leftMessage: SideUnavailableMessage(left),
                rightMessage: SideUnavailableMessage(right));
        }

        var groups = new List<ConfigurationComparisonGroup>
        {
            new()
            {
                Title = "Backend and paths",
                Rows =
                [
                    Row("llama-server executable", left.LlamaServerPath, right.LlamaServerPath),
                    Row(BackendLibraryDirectoriesSettingLabel, left.BackendLibraryDirectories, right.BackendLibraryDirectories),
                    Row(ModelSearchDirectoriesSettingLabel, left.ModelSearchDirectories, right.ModelSearchDirectories),
                    Row("Selected model path", left.SelectedModelPath, right.SelectedModelPath),
                    Row("Simulation mode (mock model catalogue)", left.UseMockModels, right.UseMockModels),
                ],
            },
            new()
            {
                Title = "Network",
                Rows =
                [
                    Row("API host", left.ApiHost, right.ApiHost),
                    Row(ApiPortSettingLabel, left.ApiPort, right.ApiPort),
                ],
            },
            new()
            {
                Title = "Inference",
                Rows =
                [
                    Row("Context length (tokens)", left.ContextSize, right.ContextSize),
                    Row("Parallel slots", left.ParallelSlots, right.ParallelSlots),
                    Row("GPU devices", left.GpuDevices, right.GpuDevices),
                    Row("Split mode", left.SplitMode, right.SplitMode),
                    Row(GpuOffloadLayersSettingLabel, left.GpuOffloadLayers, right.GpuOffloadLayers),
                    Row(CpuThreadsSettingLabel, left.CpuThreads, right.CpuThreads),
                    Row("Automatic GPU fitting", left.AutoFit, right.AutoFit),
                    Row("Flash attention", left.FlashAttention, right.FlashAttention),
                ],
            },
            new()
            {
                Title = "KV cache",
                Rows =
                [
                    Row("Unified KV cache", left.KvUnified, right.KvUnified),
                    Row("Per-slot context limit (tokens)", left.KvUnifiedPerSlotContext, right.KvUnifiedPerSlotContext),
                    Row("K cache quantisation", left.KCacheQuantization, right.KCacheQuantization),
                    Row("V cache quantisation", left.VCacheQuantization, right.VCacheQuantization),
                ],
            },
            new()
            {
                Title = "Vision",
                Rows =
                [
                    Row("Enable vision", left.EnableVision, right.EnableVision),
                    Row("Selected multimodal projector", left.SelectedProjectorPath, right.SelectedProjectorPath),
                ],
            },
            MonitoringGroup(left.Monitoring, right.Monitoring),
        };

        var differences = groups.Sum(group => group.Rows.Count(row => row.IsDifferent));
        return new ConfigurationComparisonResult(groups, differences, leftMessage: null, rightMessage: null);
    }

    /// <summary>
    /// Returns the message explaining why a comparison side cannot be compared,
    /// or null when it can. Invalid nested monitoring entries are detected
    /// before anything dereferences them, so a corrupted side never throws.
    /// </summary>
    private static string? SideUnavailableMessage(InferenceServerSettings? settings)
    {
        if (settings is null)
        {
            return SnapshotUnavailableMessage;
        }

        return HasInvalidMonitoringPreferences(settings) ? InvalidMonitoringMessage : null;
    }

    /// <summary>
    /// Detects invalid nested monitoring entries produced by corrupted or
    /// partially hand-edited settings: a null global preference entry, a null
    /// per-GPU override dictionary or a null individual per-GPU preference.
    /// Nothing is repaired and no source file is written.
    /// </summary>
    private static bool HasInvalidMonitoringPreferences(InferenceServerSettings settings)
    {
        if (settings.Monitoring is not { } monitoring)
        {
            return true;
        }

        if (monitoring.MetricPreferences.Any(entry => entry.Value is null))
        {
            return true;
        }

        foreach (var overrides in monitoring.GpuMetricPreferences.Values)
        {
            if (overrides is null || overrides.Any(entry => entry.Value is null))
            {
                return true;
            }
        }

        return false;
    }

    private static ConfigurationComparisonGroup MonitoringGroup(MonitoringSettings leftMonitoring, MonitoringSettings rightMonitoring)
    {
        var rows = new List<ConfigurationComparisonRow>
        {
            Row("Monitoring mode", leftMonitoring.Mode, rightMonitoring.Mode),
            Row("Hardware sampling interval (ms)", leftMonitoring.HardwareSamplingIntervalMs, rightMonitoring.HardwareSamplingIntervalMs),
            Row("Hardware inventory refresh interval (ms)", leftMonitoring.HardwareInventoryRefreshIntervalMs, rightMonitoring.HardwareInventoryRefreshIntervalMs),
            Row("Telemetry display refresh interval (ms)", leftMonitoring.TelemetryDisplayRefreshIntervalMs, rightMonitoring.TelemetryDisplayRefreshIntervalMs),
            Row("Live log viewer updates", leftMonitoring.EnableLiveLogViewer, rightMonitoring.EnableLiveLogViewer),
            Row("Reset statistics on mode change", leftMonitoring.ResetStatisticsOnModeChange, rightMonitoring.ResetStatisticsOnModeChange),
        };

        // Global per-metric states: every known metric is compared, including
        // any metric key present in a persisted dictionary that newer builds no
        // longer list as configurable.
        foreach (var metric in Union(MonitoringSettings.AllMetrics, leftMonitoring.MetricPreferences.Keys, rightMonitoring.MetricPreferences.Keys))
        {
            rows.Add(Row(MetricLabel(metric), EffectiveGlobal(leftMonitoring, metric), EffectiveGlobal(rightMonitoring, metric)));
        }

        // Per-GPU overrides, matched by stable GPU identity keys (never by
        // display name) and compared independent of dictionary order.
        var gpuKeys = leftMonitoring.GpuMetricPreferences.Keys
            .Concat(rightMonitoring.GpuMetricPreferences.Keys)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(key => key, StringComparer.Ordinal);

        foreach (var gpuKey in gpuKeys)
        {
            foreach (var metric in MonitoringSettings.GpuMetrics)
            {
                rows.Add(Row(BuildGpuRowSetting(gpuKey, MetricLabel(metric)), EffectiveGpu(leftMonitoring, gpuKey, metric), EffectiveGpu(rightMonitoring, gpuKey, metric)));
            }
        }

        return new ConfigurationComparisonGroup { Title = "Monitoring", Rows = rows };
    }

    private static MonitoringMetricComparison EffectiveGlobal(MonitoringSettings settings, MonitoringMetric metric)
    {
        // GetState already maps the legacy Hidden state onto Disabled and
        // defaults absent preferences to Displayed. A stored global state equal
        // to the global default is equivalent to an absent preference: both
        // compare as equal and neither is labelled as an explicit override.
        var state = settings.GetState(metric);
        settings.MetricPreferences.TryGetValue(metric, out var preference);
        return new MonitoringMetricComparison(
            State: state,
            StateIsExplicit: preference is { State: { } } && state != MonitoringMetricState.Displayed,
            Unreliable: preference?.Unreliable ?? false,
            IsGlobal: true);
    }

    private static MonitoringMetricComparison EffectiveGpu(MonitoringSettings settings, string gpuKey, MonitoringMetric metric)
    {
        // GetGpuState normalises legacy states and inherits the global
        // preference when the per-GPU entry only records reliability.
        var state = settings.GetGpuState(gpuKey, metric);
        MonitoringMetricPreference? preference = null;
        if (settings.GpuMetricPreferences.TryGetValue(gpuKey, out var overrides)
            && overrides.TryGetValue(metric, out var entry))
        {
            preference = entry;
        }

        return new MonitoringMetricComparison(
            State: state,
            StateIsExplicit: preference?.State is { },
            Unreliable: preference?.Unreliable ?? false);
    }

    private static string MetricLabel(MonitoringMetric metric) =>
        MetricLabels.TryGetValue(metric, out var label) ? label : metric.ToString();

    private static IEnumerable<T> Union<T>(IEnumerable<T> primary, IEnumerable<T> extraA, IEnumerable<T> extraB)
    {
        var seen = new HashSet<T>();
        foreach (var item in primary.Concat(extraA).Concat(extraB))
        {
            if (seen.Add(item))
            {
                yield return item;
            }
        }
    }

    private static ConfigurationComparisonRow Row(string setting, object? left, object? right) =>
        new()
        {
            Setting = setting,
            LeftValue = left,
            RightValue = right,
            IsDifferent = !ValuesEqual(left, right),
        };

    /// <summary>
    /// Typed comparison semantics: strings (including paths) use case-sensitive
    /// ordinal comparison to preserve Linux path semantics; lists are compared
    /// in order; nullable and boolean values compare by value.
    /// </summary>
    private static bool ValuesEqual(object? left, object? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        if (left is string leftText && right is string rightText)
        {
            return string.Equals(leftText, rightText, StringComparison.Ordinal);
        }

        if (left is System.Collections.IEnumerable leftSequence && right is System.Collections.IEnumerable rightSequence)
        {
            var leftItems = leftSequence.Cast<object?>().ToList();
            var rightItems = rightSequence.Cast<object?>().ToList();
            if (leftItems.Count != rightItems.Count)
            {
                return false;
            }

            for (var index = 0; index < leftItems.Count; index++)
            {
                if (!ValuesEqual(leftItems[index], rightItems[index]))
                {
                    return false;
                }
            }

            return true;
        }

        return Equals(left, right);
    }
}