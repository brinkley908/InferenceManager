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
    /// Trims a user-supplied profile name and rejects an empty result. This is
    /// the single validation entry point shared by every profile naming
    /// operation (create, rename, duplicate).
    /// </summary>
    public static string NormalizeProfileName(string? name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("A profile name is required.");
        }

        return trimmed;
    }

    /// <summary>
    /// Rejects a name that conflicts with an existing profile (case-insensitive).
    /// </summary>
    /// <param name="allowedProfileId">
    /// Identity of the profile being renamed, so keeping its own current name
    /// never counts as a conflict.
    /// </param>
    public static void EnsureNameIsUnique(
        string name,
        IEnumerable<ConfigurationProfile> existing,
        string? allowedProfileId = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(existing);

        if (existing.Any(profile =>
                !string.Equals(profile.Id, allowedProfileId, StringComparison.Ordinal) &&
                string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException($"A profile named '{name}' already exists.");
        }
    }

    /// <summary>
    /// Renames a profile in place, preserving its identity and configuration
    /// snapshot. The protected verified baseline can never be renamed: the
    /// guard lives here in the management logic, not only in the UI.
    /// </summary>
    /// <exception cref="InvalidOperationException">The profile is the protected baseline.</exception>
    /// <exception cref="ArgumentException">The new name is empty or conflicts with another profile.</exception>
    public static void RenameProfile(
        ConfigurationProfile profile,
        string? newName,
        IEnumerable<ConfigurationProfile> existing)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(existing);

        if (profile.IsProtectedBaseline)
        {
            throw new InvalidOperationException("The protected verified baseline cannot be renamed.");
        }

        var name = NormalizeProfileName(newName);
        EnsureNameIsUnique(name, existing, allowedProfileId: profile.Id);
        profile.Name = name;
    }

    /// <summary>
    /// Creates a new, independent profile from an existing profile's stored
    /// configuration snapshot (never from the live settings). The duplicate has
    /// a new identity, its snapshot never contains credentials, and it is never
    /// protected — even when the source is the protected verified baseline.
    /// </summary>
    /// <param name="desiredName">
    /// An explicit name for the duplicate, validated like every other profile
    /// name; when null, a unique "&lt;source name&gt; (copy)" name is generated.
    /// </param>
    public static ConfigurationProfile DuplicateProfile(
        ConfigurationProfile source,
        IEnumerable<ConfigurationProfile> existing,
        string? desiredName = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(existing);

        string name;
        if (desiredName is not null)
        {
            name = NormalizeProfileName(desiredName);
            EnsureNameIsUnique(name, existing);
        }
        else
        {
            name = GenerateUniqueCopyName(source.Name, existing);
        }

        return new ConfigurationProfile
        {
            Name = name,
            CreatedUtc = DateTime.UtcNow,
            IsProtectedBaseline = false,
            Snapshot = source.Snapshot is null ? null : CloneSnapshotWithoutCredentials(source.Snapshot),
        };
    }

    /// <summary>
    /// Explicitly overwrites an ordinary profile's snapshot with a fresh,
    /// independent copy of the current live settings (excluding credentials).
    /// The profile's identity, name and creation date are preserved. The
    /// protected verified baseline can never be overwritten: the guard lives
    /// here in the management logic so no caller can silently replace the
    /// restore point.
    /// </summary>
    /// <exception cref="InvalidOperationException">The profile is the protected baseline.</exception>
    public static void UpdateProfileSnapshot(ConfigurationProfile profile, InferenceServerSettings source)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(source);

        if (profile.IsProtectedBaseline)
        {
            throw new InvalidOperationException("The protected verified baseline cannot be overwritten.");
        }

        profile.Snapshot = CloneSnapshotWithoutCredentials(source);
    }

    /// <summary>
    /// Guards deletion of a profile: the protected verified baseline can never
    /// be deleted. The guard lives in the management logic so no caller — UI
    /// or otherwise — can remove the restore point.
    /// </summary>
    /// <exception cref="InvalidOperationException">The profile is the protected baseline.</exception>
    public static void EnsureDeletable(ConfigurationProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (profile.IsProtectedBaseline)
        {
            throw new InvalidOperationException("The protected verified baseline cannot be deleted.");
        }
    }

    private static string GenerateUniqueCopyName(
        string baseName,
        IEnumerable<ConfigurationProfile> existing)
    {
        var firstCandidate = baseName + " (copy)";
        if (!ConflictsWithExisting(firstCandidate, existing))
        {
            return firstCandidate;
        }

        for (var suffix = 2; ; suffix++)
        {
            var candidate = $"{baseName} (copy {suffix})";
            if (!ConflictsWithExisting(candidate, existing))
            {
                return candidate;
            }
        }
    }

    private static bool ConflictsWithExisting(
        string name,
        IEnumerable<ConfigurationProfile> existing) =>
        existing.Any(profile => string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase));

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