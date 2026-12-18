using System.Text.Json;

namespace InferenceManager.Core;

/// <summary>
/// Creates independent configuration snapshots from the shared live settings
/// object and applies profile snapshots back into it. Applying a profile only
/// mutates the live settings instance (whose PropertyChanged fan-out updates
/// every page); it never starts, stops or restarts inference and never
/// touches the API key, which always stays whatever the user currently has
/// configured.
/// </summary>
public static class ConfigurationProfileOperations
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    /// <summary>
    /// Creates a new profile whose snapshot is a deep, independent copy of the
    /// supplied live settings. The snapshot never contains an API key and never
    /// shares mutable collections with the live settings.
    /// </summary>
    public static ConfigurationProfile CreateProfile(
        string name,
        InferenceServerSettings source,
        bool isProtectedBaseline = false)
    {
        ArgumentNullException.ThrowIfNull(source);

        return new ConfigurationProfile
        {
            Name = name,
            CreatedUtc = DateTime.UtcNow,
            IsProtectedBaseline = isProtectedBaseline,
            Snapshot = CloneSnapshotWithoutCredentials(source),
        };
    }

    /// <summary>
    /// Deep-copies the supplied settings, excluding the API key. The copy is
    /// produced through the same JSON serialization conventions used for
    /// settings persistence, so every mutable collection is a fresh instance.
    /// </summary>
    public static InferenceServerSettings CloneSnapshotWithoutCredentials(InferenceServerSettings source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var clone = JsonSerializer.Deserialize<InferenceServerSettings>(
            JsonSerializer.Serialize(source, JsonOptions), JsonOptions)
            ?? throw new InvalidOperationException("Configuration snapshot deserialization failed.");

        // Credentials are never part of a profile snapshot.
        clone.ApiKey = null;
        return clone;
    }

    /// <summary>
    /// Applies a profile snapshot onto the shared live settings object. Every
    /// supported configuration field is restored; the live API key is
    /// deliberately left untouched so applying a profile never replaces the
    /// currently configured credential. Inference-related changes take effect
    /// on the next manual start or restart.
    /// </summary>
    public static void ApplyToLiveSettings(InferenceServerSettings snapshot, InferenceServerSettings live)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(live);

        live.LlamaServerPath = snapshot.LlamaServerPath;
        live.BackendLibraryDirectories = [.. snapshot.BackendLibraryDirectories];
        live.ModelSearchDirectories = [.. snapshot.ModelSearchDirectories];
        live.SelectedModelPath = snapshot.SelectedModelPath;
        live.ApiHost = snapshot.ApiHost;
        live.ApiPort = snapshot.ApiPort;
        live.ContextSize = snapshot.ContextSize;
        live.ParallelSlots = snapshot.ParallelSlots;
        live.GpuDevices = [.. snapshot.GpuDevices];
        live.SplitMode = snapshot.SplitMode;
        live.AutoFit = snapshot.AutoFit;
        live.FlashAttention = snapshot.FlashAttention;
        live.KvUnified = snapshot.KvUnified;
        live.KvUnifiedPerSlotContext = snapshot.KvUnifiedPerSlotContext;
        live.KCacheQuantization = snapshot.KCacheQuantization;
        live.VCacheQuantization = snapshot.VCacheQuantization;
        live.UseMockModels = snapshot.UseMockModels;
        live.EnableVision = snapshot.EnableVision;
        live.SelectedProjectorPath = snapshot.SelectedProjectorPath;

        // ApiKey is intentionally NOT copied: applying a profile preserves the
        // currently configured credential.

        ApplyMonitoring(snapshot.Monitoring, live.Monitoring);
    }

    private static void ApplyMonitoring(MonitoringSettings source, MonitoringSettings live)
    {
        live.Mode = source.Mode;
        live.HardwareSamplingIntervalMs = source.HardwareSamplingIntervalMs;
        live.HardwareInventoryRefreshIntervalMs = source.HardwareInventoryRefreshIntervalMs;
        live.TelemetryDisplayRefreshIntervalMs = source.TelemetryDisplayRefreshIntervalMs;
        live.EnableLiveLogViewer = source.EnableLiveLogViewer;
        live.ResetStatisticsOnModeChange = source.ResetStatisticsOnModeChange;

        // Replace with fresh collections so live settings never share mutable
        // state with the persisted snapshot.
        live.MetricPreferences = new Dictionary<MonitoringMetric, MonitoringMetricPreference>(source.MetricPreferences);
        live.GpuMetricPreferences = source.GpuMetricPreferences.ToDictionary(
            entry => entry.Key,
            entry => new Dictionary<MonitoringMetric, MonitoringMetricPreference>(entry.Value));
    }
}