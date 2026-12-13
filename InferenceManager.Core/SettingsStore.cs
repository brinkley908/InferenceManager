using System.Text.Json;

namespace InferenceManager.Core;

/// <summary>
/// Persists <see cref="InferenceServerSettings"/> as JSON in a local user
/// configuration directory with atomic writes. The store is platform
/// independent: Environment.SpecialFolder.ApplicationData resolves to the
/// appropriate per-user location on both Windows and Linux.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    private readonly string _directory;

    public SettingsStore(string? directoryOverride = null)
    {
        _directory = directoryOverride
            ?? System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "InferenceManager");
    }

    /// <summary>Absolute path of the settings file.</summary>
    public string FilePath => System.IO.Path.Combine(_directory, "settings.json");

    /// <summary>
    /// Loads the saved settings. Missing or corrupted files fall back to
    /// default settings so the application always starts.
    /// </summary>
    public InferenceServerSettings Load()
    {
        try
        {
            if (System.IO.File.Exists(FilePath))
            {
                var settings = JsonSerializer.Deserialize<InferenceServerSettings>(
                    System.IO.File.ReadAllText(FilePath), JsonOptions);
                if (settings is not null)
                {
                    return settings;
                }
            }
        }
        catch (Exception e) when (e is JsonException or System.IO.IOException or UnauthorizedAccessException)
        {
            // Corrupted or unreadable settings: recover with defaults.
        }

        return new InferenceServerSettings();
    }

    /// <summary>Atomically saves the settings, replacing any previous file.</summary>
    public void Save(InferenceServerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        System.IO.Directory.CreateDirectory(_directory);
        var temporaryPath = FilePath + ".tmp";
        System.IO.File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings, JsonOptions));
        System.IO.File.Move(temporaryPath, FilePath, overwrite: true);
    }
}