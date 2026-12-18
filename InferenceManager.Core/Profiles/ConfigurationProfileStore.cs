using System.Text.Json;

namespace InferenceManager.Core;

/// <summary>
/// Persists saved <see cref="ConfigurationProfile"/> entries as JSON in the
/// same configurable per-user application data directory used by
/// <see cref="SettingsStore"/>, but as a separate file so profile storage can
/// never destroy the live settings file. Missing or corrupted storage falls
/// back to an empty profile list; the corrupted file is left untouched so a
/// later fix can recover it. Writes use the same atomic temporary-file
/// replacement pattern as <see cref="SettingsStore"/>.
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
    /// </summary>
    public IReadOnlyList<ConfigurationProfile> Load()
    {
        try
        {
            if (System.IO.File.Exists(FilePath))
            {
                var profiles = JsonSerializer.Deserialize<List<ConfigurationProfile>>(
                    System.IO.File.ReadAllText(FilePath), JsonOptions);
                if (profiles is not null)
                {
                    return profiles;
                }
            }
        }
        catch (Exception e) when (e is JsonException or System.IO.IOException or UnauthorizedAccessException)
        {
            // Corrupted or unreadable profile storage: recover with an empty
            // list. The file itself is intentionally left untouched.
        }

        return [];
    }

    /// <summary>Atomically saves the complete profile list, replacing any previous file.</summary>
    public void SaveAll(IReadOnlyList<ConfigurationProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);

        System.IO.Directory.CreateDirectory(_directory);
        var temporaryPath = FilePath + ".tmp";
        System.IO.File.WriteAllText(temporaryPath, JsonSerializer.Serialize(profiles, JsonOptions));
        System.IO.File.Move(temporaryPath, FilePath, overwrite: true);
    }
}