using System.Text.Json;

namespace InferenceManager.Core;

/// <summary>
/// Raised when saving is refused because existing profile storage is
/// unreadable or corrupt. It derives from <see cref="IOException"/> so the
/// existing UI error handling in ProfilesViewModel.Persist (which catches
/// IOException and rolls the in-memory list back) reports the refusal and
/// rolls back exactly like any other storage failure. No other exception
/// type is swallowed anywhere in this contract.
/// </summary>
public sealed class ProfileStorageException : IOException
{
    public ProfileStorageException(string message) : base(message)
    {
    }
}

/// <summary>The storage state reported by <see cref="ConfigurationProfileStore.LoadDetailed"/>.</summary>
public enum ProfileStoreLoadStatus
{
    /// <summary>No profile storage file exists yet.</summary>
    Missing,

    /// <summary>Storage exists and parsed successfully into a profile list.</summary>
    Valid,

    /// <summary>Storage exists but could not be read or parsed (corrupt or inaccessible).</summary>
    UnreadableOrCorrupt,
}

/// <summary>
/// The failure-aware result of loading profile storage: the storage status
/// plus the profiles (empty unless the status is
/// <see cref="ProfileStoreLoadStatus.Valid"/>). Callers must never treat
/// <see cref="ProfileStoreLoadStatus.UnreadableOrCorrupt"/> as an empty
/// profile list authorising a replacement save.
/// </summary>
public sealed record ProfileStoreLoadResult(ProfileStoreLoadStatus Status, IReadOnlyList<ConfigurationProfile> Profiles);

/// <summary>
/// Persists saved <see cref="ConfigurationProfile"/> entries as JSON in the
/// same configurable per-user application data directory used by
/// <see cref="SettingsStore"/>, but as a separate file so profile storage can
/// never destroy the live settings file. Missing or corrupted storage falls
/// back to an empty profile list on load; the corrupted file is left
/// untouched so a later fix can recover it. Saves refuse to replace storage
/// that already exists but is unreadable or corrupt, so the empty fallback
/// can never authorise destroying recoverable data. Writes use the same
/// atomic temporary-file replacement pattern as <see cref="SettingsStore"/>.
/// </summary>
public sealed class ConfigurationProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    private readonly string _directory;

    public ConfigurationProfileStore(string? directoryOverride = null)
    {
        _directory = directoryOverride
            ?? System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "InferenceManager");
    }

    /// <summary>Absolute path of the profile storage file.</summary>
    public string FilePath => System.IO.Path.Combine(_directory, "profiles.json");

    /// <summary>
    /// Loads the saved profiles. Missing or corrupted storage yields an empty
    /// list so the application always starts, without touching settings.json.
    /// Use <see cref="LoadDetailed"/> when the caller must distinguish the
    /// storage state.
    /// </summary>
    public IReadOnlyList<ConfigurationProfile> Load() => LoadDetailed().Profiles;

    /// <summary>
    /// Failure-aware load: distinguishes genuinely missing storage, valid
    /// storage and unreadable or corrupt storage. The damaged file is left
    /// untouched, so a later fix can recover it.
    /// </summary>
    public ProfileStoreLoadResult LoadDetailed() => ReadStoredProfiles();

    /// <summary>
    /// The single storage validation shared by <see cref="LoadDetailed"/>
    /// and the save guard: the file is opened directly (so genuine absence
    /// is distinguished from access failures), the JSON must parse into a
    /// profile list and every entry must be a real profile — null entries
    /// make the storage structurally unusable and are rejected.
    /// </summary>
    private ProfileStoreLoadResult ReadStoredProfiles()
    {
        try
        {
            var profiles = JsonSerializer.Deserialize<List<ConfigurationProfile>>(
                System.IO.File.ReadAllText(FilePath), JsonOptions);
            return profiles is not null && !profiles.Any(profile => profile is null)
                ? new ProfileStoreLoadResult(ProfileStoreLoadStatus.Valid, profiles)
                : new ProfileStoreLoadResult(ProfileStoreLoadStatus.UnreadableOrCorrupt, []);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            // Genuinely missing storage: the application starts empty.
            return new ProfileStoreLoadResult(ProfileStoreLoadStatus.Missing, []);
        }
        catch (Exception e) when (e is JsonException or System.IO.IOException or UnauthorizedAccessException)
        {
            // Corrupted, inaccessible or structurally unusable storage:
            // recover with an empty list; the file is left untouched.
            return new ProfileStoreLoadResult(ProfileStoreLoadStatus.UnreadableOrCorrupt, []);
        }
    }

    /// <summary>
    /// Atomically saves the complete profile list, replacing any previous file.
    /// Saving is refused when the existing storage file is unreadable or
    /// corrupt: the empty fallback from a failed load is never authorisation
    /// to replace possibly recoverable data.
    /// </summary>
    /// <exception cref="ProfileStorageException">
    /// Profile storage already exists but is unreadable or corrupt. Derived
    /// from <see cref="IOException"/> so existing UI error handling and
    /// rollback treat it like any other storage failure.
    /// </exception>
    public void SaveAll(IReadOnlyList<ConfigurationProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        EnsureExistingStorageIsNotDamaged();

        System.IO.Directory.CreateDirectory(_directory);
        var temporaryPath = FilePath + ".tmp";
        System.IO.File.WriteAllText(temporaryPath, JsonSerializer.Serialize(profiles, JsonOptions));
        System.IO.File.Move(temporaryPath, FilePath, overwrite: true);
    }

    /// <summary>
    /// Refuses any save that would replace existing profile storage which is
    /// unreadable or corrupt, preserving the damaged file for recovery. Uses
    /// the same validation as <see cref="LoadDetailed"/> so null profile
    /// entries and other structurally unusable data can never be
    /// silently replaced.
    /// </summary>
    private void EnsureExistingStorageIsNotDamaged()
    {
        if (ReadStoredProfiles().Status == ProfileStoreLoadStatus.UnreadableOrCorrupt)
        {
            // The message is deliberately fixed: it never echoes storage
            // content, and the damaged file is left untouched.
            throw new ProfileStorageException(
                "Refusing to overwrite unreadable or corrupt profile storage. Restore or repair the profile storage file before saving.");
        }
    }
}