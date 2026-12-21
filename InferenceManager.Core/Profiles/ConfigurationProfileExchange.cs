using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace InferenceManager.Core;

/// <summary>
/// The outcome of importing a portable profile document. Structural
/// validation errors block the import (no partially constructed profile is
/// ever returned); compatibility warnings describe machine-specific concerns
/// that cannot be resolved without inspecting this host and never block.
/// Error and warning messages never echo raw imported content.
/// </summary>
public sealed class ProfileImportResult
{
    internal ProfileImportResult(bool success, ConfigurationProfile? profile, IReadOnlyList<string> errors, IReadOnlyList<string> warnings)
    {
        Success = success;
        Profile = profile;
        Errors = errors;
        Warnings = warnings;
    }

    /// <summary>True when the document passed every structural check and produced a validated candidate.</summary>
    public bool Success { get; }

    /// <summary>The validated, ordinary, editable candidate profile; always null when the import failed.</summary>
    public ConfigurationProfile? Profile { get; }

    /// <summary>Structural validation errors; empty on success.</summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>Non-blocking machine-compatibility warnings; empty when none apply.</summary>
    public IReadOnlyList<string> Warnings { get; }
}

/// <summary>
/// Exports and imports individual AIM configuration profiles as a versioned,
/// validated, credential-free JSON document. The exchange format is
/// deliberately separate from the internal profiles.json storage: it carries
/// exactly one profile's portable, non-secret configuration and never carries
/// the API key, the internal profile identifier, the protected-baseline
/// designation or any persistence metadata.
///
/// The pure in-memory export/import operations never modify or access any
/// file, directory, backend executable or credential, so a Linux path
/// remains importable on Windows unchanged. The file-backed operations
/// (see the Files partial) add bounded reading, strict UTF-8 decoding,
/// destination protection and explicit overwrite authorisation.
/// </summary>
public static partial class ConfigurationProfileExchange
{
    /// <summary>The fixed format identifier every exchange document must carry.</summary>
    public const string FormatIdentifier = "AIM.ConfigurationProfile";

    /// <summary>The highest schema version this build can import and export.</summary>
    public const int SchemaVersion = 2;

    // Schema version 1 carries no trace of the nullable GPU offload and CPU
    // thread controls; absent controls mean automatic engine-managed behaviour.
    private const int LegacySchemaVersion = 1;

    /// <summary>Maximum accepted document size in UTF-8 bytes.</summary>
    public const int MaximumDocumentBytes = 256 * 1024;

    /// <summary>Maximum accepted JSON nesting depth (the document root counts as depth 1).</summary>
    public const int MaximumDepth = 16;

    private static readonly JsonSerializerOptions ExportJsonOptions = new() { WriteIndented = true };

    // Explicit allowlist of portable, non-secret configuration properties.
    // ApiKey and every internal/diagnostic member are deliberately absent.
    private static readonly HashSet<string> NullableStringConfigurationProperties = new(StringComparer.Ordinal)
    {
        "LlamaServerPath", "SelectedModelPath", "SplitMode", "KCacheQuantization", "VCacheQuantization", "SelectedProjectorPath",
    };

    private static readonly HashSet<string> StringConfigurationProperties = new(StringComparer.Ordinal)
    {
        "ApiHost",
    };

    private static readonly HashSet<string> BooleanConfigurationProperties = new(StringComparer.Ordinal)
    {
        "AutoFit", "FlashAttention", "KvUnified", "UseMockModels", "EnableVision",
    };

    private static readonly Dictionary<string, (int Minimum, int Maximum)> IntegerConfigurationProperties = new(StringComparer.Ordinal)
    {
        ["ApiPort"] = (1, 65535),
        ["ContextSize"] = (1, int.MaxValue),
        ["ParallelSlots"] = (1, int.MaxValue),
    };

    private static readonly HashSet<string> StringListConfigurationProperties = new(StringComparer.Ordinal)
    {
        "BackendLibraryDirectories", "ModelSearchDirectories", "GpuDevices",
    };

    private const string NullablePerSlotContextProperty = "KvUnifiedPerSlotContext";
    private const string NullableGpuOffloadLayersProperty = "GpuOffloadLayers";
    private const string NullableCpuThreadsProperty = "CpuThreads";
    private const string MonitoringProperty = "Monitoring";

    // Monitoring allowlist.
    private static readonly HashSet<string> BooleanMonitoringProperties = new(StringComparer.Ordinal)
    {
        "EnableLiveLogViewer", "ResetStatisticsOnModeChange",
    };

    private static readonly Dictionary<string, (int Minimum, string Label)> MonitoringIntervalProperties = new(StringComparer.Ordinal)
    {
        ["HardwareSamplingIntervalMs"] = (MonitoringSettings.MinimumHardwareSamplingIntervalMs, "hardware sampling interval"),
        ["HardwareInventoryRefreshIntervalMs"] = (MonitoringSettings.MinimumHardwareSamplingIntervalMs, "hardware inventory refresh interval"),
        ["TelemetryDisplayRefreshIntervalMs"] = (0, "telemetry display refresh interval"),
    };

    // Schema version 1 represents a complete configuration snapshot: every
    // property emitted by the production exporter must be present. Absent
    // properties are rejected; explicitly permitted null values remain valid.
    // Schema version 2 additionally requires both new nullable inference
    // controls (GpuOffloadLayers and CpuThreads) to be present.
    private static readonly string[] RequiredConfigurationProperties =
    {
        "LlamaServerPath", "BackendLibraryDirectories", "ModelSearchDirectories", "SelectedModelPath",
        "ApiHost", "ApiPort", "ContextSize", "ParallelSlots", "GpuDevices", "SplitMode",
        "AutoFit", "FlashAttention", "KvUnified", "KvUnifiedPerSlotContext",
        "KCacheQuantization", "VCacheQuantization", "UseMockModels", "EnableVision",
        "SelectedProjectorPath", "Monitoring",
    };

    private static readonly string[] RequiredConfigurationPropertiesV2 =
    [
        .. RequiredConfigurationProperties,
        NullableGpuOffloadLayersProperty,
        NullableCpuThreadsProperty,
    ];

    private static readonly string[] RequiredMonitoringProperties =
    {
        "Mode", "HardwareSamplingIntervalMs", "HardwareInventoryRefreshIntervalMs",
        "TelemetryDisplayRefreshIntervalMs", "EnableLiveLogViewer",
        "ResetStatisticsOnModeChange", "MetricPreferences", "GpuMetricPreferences",
    };

    // Canonical metric-key resolution tables (built once).
    private static readonly HashSet<string> DefinedMetricNames = new(Enum.GetNames<MonitoringMetric>(), StringComparer.Ordinal);
    private static readonly HashSet<long> DefinedMetricValues = BuildUnderlyingValues(Enum.GetValues<MonitoringMetric>());
    private static readonly HashSet<long> GpuMetricValues = BuildUnderlyingValues(MonitoringSettings.GpuMetrics);

    private static HashSet<long> BuildUnderlyingValues(IEnumerable<MonitoringMetric> metrics)
    {
        var values = new HashSet<long>();
        foreach (var metric in metrics)
        {
            values.Add(Convert.ToInt64(Convert.ChangeType(metric, Enum.GetUnderlyingType(typeof(MonitoringMetric)))));
        }

        return values;
    }

    /// <summary>
    /// Exports one saved profile as an indented, versioned JSON document.
    /// The source profile is never modified. Exporting the protected verified
    /// baseline is permitted: it becomes an ordinary portable snapshot.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The profile has no configuration snapshot.</exception>
    public static string ExportProfile(ConfigurationProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var snapshot = profile.Snapshot
            ?? throw new InvalidOperationException("The profile has no configuration snapshot to export.");

        var exported = ExportedConfiguration.FromSettings(snapshot);
        var configurationNode = JsonSerializer.SerializeToNode(exported, ExportJsonOptions)!.AsObject();

        // Version 1 exports carry no trace of the two new nullable controls,
        // preserving the legacy document shape. Version 2 exports always
        // include both properties, with explicit nulls for automatic values.
        bool bothAutomatic = exported.GpuOffloadLayers is null && exported.CpuThreads is null;
        if (bothAutomatic)
        {
            configurationNode.Remove(NullableGpuOffloadLayersProperty);
            configurationNode.Remove(NullableCpuThreadsProperty);
        }

        var document = new ExportedDocument
        {
            Name = profile.Name,
            SchemaVersion = bothAutomatic ? LegacySchemaVersion : SchemaVersion,
            Configuration = configurationNode,
        };
        return JsonSerializer.Serialize(document, ExportJsonOptions);
    }

    /// <summary>
    /// Validates a portable profile document and, when structurally valid,
    /// produces a fresh, ordinary, editable candidate profile with a new
    /// unique identity. Nothing is persisted or applied, and no raw imported
    /// content is echoed in errors.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="json"/> is null.</exception>
    public static ProfileImportResult ImportProfile(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        var errors = new List<string>();
        if (Encoding.UTF8.GetByteCount(json) > MaximumDocumentBytes)
        {
            return ProfileImportResultFactory.Failure($"Document exceeds the maximum supported size of {MaximumDocumentBytes} bytes.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return ProfileImportResultFactory.Failure("Document is not well-formed JSON.");
        }
        catch (InvalidOperationException)
        {
            // The reader rejects unpaired Unicode surrogates while decoding.
            // This catch is scoped to the parse call only, so unrelated
            // programming errors are never suppressed.
            return ProfileImportResultFactory.Failure("Document contains malformed Unicode.");
        }
        catch (ArgumentException)
        {
            // JsonDocument.Parse rejects an input string that contains raw
            // unpaired UTF-16 surrogate code units outright. Scoped to the
            // parse call only, so unrelated programming errors still surface.
            return ProfileImportResultFactory.Failure("Document contains malformed Unicode.");
        }

        using (document)
        {
            // Reject hazardous content anywhere in the tree first: excessive
            // nesting, duplicate properties and credential-like fields.
            ScanForHazards(document.RootElement, depth: 1, errors);
            if (errors.Count > 0)
            {
                return ProfileImportResultFactory.Failure(errors);
            }

            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return ProfileImportResultFactory.Failure("Document root must be a JSON object.");
            }

            var schemaVersion = ValidateEnvelope(document.RootElement, errors);
            if (errors.Count > 0)
            {
                return ProfileImportResultFactory.Failure(errors);
            }

            var configuration = document.RootElement.GetProperty("Configuration");

            ValidateConfiguration(configuration, errors, schemaVersion);
            if (errors.Count > 0)
            {
                return ProfileImportResultFactory.Failure(errors);
            }

            // Envelope and allowlist validation guarantee the shape, so the
            // configuration can be materialised through the same serialization
            // conventions used for internal storage.
            InferenceServerSettings settings;
            try
            {
                settings = JsonSerializer.Deserialize<InferenceServerSettings>(configuration.GetRawText())
                    ?? throw new JsonException();
            }
            catch (JsonException)
            {
                return ProfileImportResultFactory.Failure("Document contains a configuration value with an unsupported type.");
            }

            // Imported identity and protection metadata are never trusted: the
            // candidate is ordinary and editable, with a fresh identity.
            settings.ApiKey = null;

            var validationIssues = settings.Validate();
            if (validationIssues.Count > 0)
            {
                return ProfileImportResultFactory.Failure(validationIssues);
            }

            var profile = new ConfigurationProfile
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = document.RootElement.GetProperty("Name").GetString()!.Trim(),
                CreatedUtc = DateTime.UtcNow,
                IsProtectedBaseline = false,
                Snapshot = settings,
            };

            return ProfileImportResultFactory.Success(profile, BuildCompatibilityWarnings(settings));
        }
    }

    // ---- Envelope and configuration validation ----

    private static readonly string[] RequiredEnvelopeProperties = { "Format", "SchemaVersion", "Name", "Configuration" };

    private static int ValidateEnvelope(JsonElement root, List<string> errors)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (!RequiredEnvelopeProperties.Contains(property.Name, StringComparer.Ordinal))
            {
                errors.Add("Document contains an unexpected top-level property.");
                return 0;
            }
        }

        foreach (var required in RequiredEnvelopeProperties)
        {
            if (!root.TryGetProperty(required, out _))
            {
                errors.Add($"Document is missing the required top-level property '{required}'.");
            }
        }

        if (errors.Count > 0)
        {
            return 0;
        }

        if (!TryReadWellFormedString(root.GetProperty("Format"), out var formatText)
            || !string.Equals(formatText, FormatIdentifier, StringComparison.Ordinal))
        {
            errors.Add($"Document format identifier must be '{FormatIdentifier}'.");
        }

        var schemaVersionElement = root.GetProperty("SchemaVersion");
        int schemaVersion = 0;
        if (schemaVersionElement.ValueKind != JsonValueKind.Number || !schemaVersionElement.TryGetInt32(out schemaVersion))
        {
            errors.Add("Schema version must be an integer.");
        }
        else if (schemaVersion > SchemaVersion)
        {
            errors.Add($"Document uses schema version {schemaVersion}, which is newer than the highest version supported by this build (version {SchemaVersion}). Update Inference Manager to import it.");
        }
        else if (schemaVersion < 1)
        {
            errors.Add($"Schema version {schemaVersion} is not supported; this build imports version 1 and version 2 documents.");
        }

        var name = root.GetProperty("Name");
        if (!TryReadWellFormedString(name, out var nameText) || nameText!.Trim().Length == 0)
        {
            errors.Add("Profile name must be a non-empty, well-formed string.");
        }

        if (root.GetProperty("Configuration").ValueKind != JsonValueKind.Object)
        {
            errors.Add("Configuration must be a JSON object.");
        }

        return schemaVersion;
    }

    private static void ValidateConfiguration(JsonElement configuration, List<string> errors, int schemaVersion)
    {
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in configuration.EnumerateObject())
        {
            var name = property.Name;
            present.Add(name);
            if (StringConfigurationProperties.Contains(name))
            {
                RequireString(property.Value, errors, "must be a string");
            }
            else if (NullableStringConfigurationProperties.Contains(name))
            {
                RequireStringOrNull(property.Value, errors);
            }
            else if (BooleanConfigurationProperties.Contains(name))
            {
                RequireBoolean(property.Value, errors);
            }
            else if (IntegerConfigurationProperties.TryGetValue(name, out var range))
            {
                RequireIntegerInRange(property.Value, range.Minimum, range.Maximum, errors);
            }
            else if (name == NullablePerSlotContextProperty)
            {
                if (property.Value.ValueKind == JsonValueKind.Number)
                {
                    RequireIntegerInRange(property.Value, 1, int.MaxValue, errors);
                }
                else if (property.Value.ValueKind != JsonValueKind.Null)
                {
                    errors.Add("Per-slot context limit must be null or a positive integer.");
                }
            }
            else if (name == NullableGpuOffloadLayersProperty && schemaVersion >= 2)
            {
                if (property.Value.ValueKind == JsonValueKind.Number)
                {
                    RequireIntegerInRange(property.Value, 0, int.MaxValue, errors);
                }
                else if (property.Value.ValueKind != JsonValueKind.Null)
                {
                    errors.Add("GPU offload layers must be null or a non-negative integer.");
                }
            }
            else if (name == NullableCpuThreadsProperty && schemaVersion >= 2)
            {
                if (property.Value.ValueKind == JsonValueKind.Number)
                {
                    RequireIntegerInRange(property.Value, 1, int.MaxValue, errors);
                }
                else if (property.Value.ValueKind != JsonValueKind.Null)
                {
                    errors.Add("CPU thread pool size must be null or a positive integer.");
                }
            }
            else if (StringListConfigurationProperties.Contains(name))
            {
                RequireStringArray(property.Value, errors);
            }
            else if (name == MonitoringProperty)
            {
                ValidateMonitoring(property.Value, errors);
            }
            else
            {
                errors.Add("Configuration contains an unsupported property.");
            }
        }

        foreach (var required in schemaVersion >= 2 ? RequiredConfigurationPropertiesV2 : RequiredConfigurationProperties)
        {
            if (!present.Contains(required))
            {
                errors.Add($"Configuration is missing the required property '{required}'.");
            }
        }
    }

    private static void ValidateMonitoring(JsonElement monitoring, List<string> errors)
    {
        if (monitoring.ValueKind != JsonValueKind.Object)
        {
            errors.Add("Monitoring must be a JSON object.");
            return;
        }

        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in monitoring.EnumerateObject())
        {
            var name = property.Name;
            present.Add(name);
            switch (name)
            {
                case "Mode":
                    RequireEnumValue<MonitoringMode>(property.Value, errors);
                    break;

                case "MetricPreferences" when property.Value.ValueKind == JsonValueKind.Object:
                    ValidateMetricKeyedPreferences(property.Value, errors, requireGpuMetric: false);
                    break;

                case "GpuMetricPreferences" when property.Value.ValueKind == JsonValueKind.Object:
                    // Each GPU entry is itself a metric-keyed preference object.
                    foreach (var gpuEntry in property.Value.EnumerateObject())
                    {
                        if (gpuEntry.Name.Trim().Length == 0)
                        {
                            errors.Add("Monitoring GPU preferences contain an empty or blank key.");
                            continue;
                        }

                        if (gpuEntry.Value.ValueKind != JsonValueKind.Object)
                        {
                            errors.Add("Monitoring GPU preference entries must be JSON objects; null or malformed entries are rejected.");
                            continue;
                        }

                        ValidateMetricKeyedPreferences(gpuEntry.Value, errors, requireGpuMetric: true);
                    }

                    break;

                case var _ when BooleanMonitoringProperties.Contains(name):
                    RequireBoolean(property.Value, errors);
                    break;

                case var _ when MonitoringIntervalProperties.TryGetValue(name, out var interval):
                    RequireIntegerInRange(property.Value, interval.Minimum, int.MaxValue, errors);
                    break;

                default:
                    errors.Add("Monitoring contains an unsupported or malformed property.");
                    break;
            }
        }

        foreach (var required in RequiredMonitoringProperties)
        {
            if (!present.Contains(required))
            {
                errors.Add($"Monitoring is missing the required property '{required}'.");
            }
        }
    }

    /// <summary>
    /// Validates a metric-keyed preference object: every key must be an exact,
    /// canonical <see cref="MonitoringMetric"/> identifier, duplicate equivalent
    /// identities are rejected before deserialization, and every value must be
    /// a preference object.
    /// </summary>
    private static void ValidateMetricKeyedPreferences(JsonElement preferences, List<string> errors, bool requireGpuMetric)
    {
        var resolvedKeys = new HashSet<long>();
        foreach (var entry in preferences.EnumerateObject())
        {
            if (entry.Name.Trim().Length == 0)
            {
                errors.Add("Monitoring metric preferences contain an empty or blank key.");
                continue;
            }

            if (!TryResolveMetricKey(entry.Name, out var resolvedValue))
            {
                errors.Add("Monitoring metric preferences contain an unsupported metric key.");
                continue;
            }

            if (requireGpuMetric && !GpuMetricValues.Contains(resolvedValue))
            {
                errors.Add("Per-GPU monitoring preferences may only reference GPU metrics.");
                continue;
            }

            // Two keys describing the same metric (for example a name and its
            // numeric value) would silently overwrite each other during
            // deserialization; that is rejected before any deserialization.
            if (!resolvedKeys.Add(resolvedValue))
            {
                errors.Add("Monitoring metric preferences contain duplicate equivalent metric identities.");
                continue;
            }

            if (entry.Value.ValueKind != JsonValueKind.Object)
            {
                errors.Add("Monitoring metric preference entries must be JSON objects; null or malformed entries are rejected.");
                continue;
            }

            foreach (var field in entry.Value.EnumerateObject())
            {
                if (field.Name == "State")
                {
                    RequireEnumValue<MonitoringMetricState>(field.Value, errors);
                }
                else if (field.Name == "Unreliable")
                {
                    RequireBoolean(field.Value, errors);
                }
                else
                {
                    errors.Add("Monitoring metric preference contains an unsupported property.");
                }
            }
        }
    }

    /// <summary>
    /// Resolves a metric key to its canonical underlying value. Only exact,
    /// canonical identifiers are accepted: a single defined enum name (ordinal)
    /// or a canonical numeric string without leading zeros, signs or padding.
    /// Combined names, case variants, undefined numbers and non-canonical
    /// numerics are rejected.
    /// </summary>
    private static bool TryResolveMetricKey(string key, out long resolved)
    {
        resolved = 0;
        if (key.Length == 0)
        {
            return false;
        }

        if (DefinedMetricNames.Contains(key))
        {
            resolved = Convert.ToInt64(Convert.ChangeType(Enum.Parse<MonitoringMetric>(key), Enum.GetUnderlyingType(typeof(MonitoringMetric))));
            return true;
        }

        if (long.TryParse(key, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var numeric)
            && numeric.ToString(System.Globalization.CultureInfo.InvariantCulture) == key
            && DefinedMetricValues.Contains(numeric))
        {
            resolved = numeric;
            return true;
        }

        return false;
    }

    // ---- Value shape checks ----

    private static void RequireString(JsonElement value, List<string> errors, string expectation)
    {
        if (value.ValueKind != JsonValueKind.String)
        {
            errors.Add($"Configuration value {expectation}.");
            return;
        }

        if (!TryReadWellFormedString(value, out _))
        {
            errors.Add("Document contains a malformed Unicode string.");
        }
    }

    private static void RequireStringOrNull(JsonElement value, List<string> errors)
    {
        if (value.ValueKind is JsonValueKind.String)
        {
            if (!TryReadWellFormedString(value, out _))
            {
                errors.Add("Document contains a malformed Unicode string.");
            }
        }
        else if (value.ValueKind != JsonValueKind.Null)
        {
            errors.Add("Configuration value must be a string or null.");
        }
    }

    /// <summary>
    /// Reads a JSON string value, returning false when the reader rejects the
    /// value as malformed Unicode (an unpaired surrogate escape throws
    /// InvalidOperationException on read). Containing the failure here turns
    /// malformed Unicode into a controlled validation error instead of an
    /// exception escaping the import, without suppressing any other error.
    /// </summary>
    private static bool TryReadWellFormedString(JsonElement value, out string? text)
    {
        text = null;
        if (value.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        try
        {
            text = value.GetString();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static void RequireBoolean(JsonElement value, List<string> errors)
    {
        if (value.ValueKind != JsonValueKind.True && value.ValueKind != JsonValueKind.False)
        {
            errors.Add("Configuration value must be a boolean.");
        }
    }

    private static void RequireIntegerInRange(JsonElement value, int minimum, int maximum, List<string> errors)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number) || number < minimum || number > maximum)
        {
            errors.Add("Configuration value must be an integer within the supported range.");
        }
    }

    private static void RequireStringArray(JsonElement value, List<string> errors)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            errors.Add("Configuration value must be an array of strings.");
            return;
        }

        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                errors.Add("Configuration array entries must be strings.");
                return;
            }

            if (!TryReadWellFormedString(item, out _))
            {
                errors.Add("Document contains a malformed Unicode string.");
                return;
            }
        }
    }

    /// <summary>
    /// Enum values are stored as their defined numeric values (the same
    /// convention as internal persistence), including the legacy Hidden = 1
    /// monitoring state. Names and out-of-range numbers are rejected.
    /// </summary>
    private static void RequireEnumValue<TEnum>(JsonElement value, List<string> errors)
        where TEnum : struct
    {
        long number;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out number))
        {
            errors.Add("A configuration value is not a supported enumeration value.");
            return;
        }

        // The JSON number must fit the enum's underlying type and be defined.
        try
        {
            var converted = Convert.ChangeType(number, Enum.GetUnderlyingType(typeof(TEnum)));
            if (Enum.IsDefined(typeof(TEnum), converted))
            {
                return;
            }
        }
        catch (OverflowException)
        {
            // Out of range for the underlying type: reject below.
        }

        errors.Add("A configuration value is not a supported enumeration value.");
    }

    // ---- Hazard scan: depth, duplicates and credential-like fields ----

    private static readonly string[] CredentialNameParts =
    {
        "apikey", "secret", "password", "token", "credential", "authorization", "bearer",
    };

    private static void ScanForHazards(JsonElement element, int depth, List<string> errors)
    {
        if (depth > MaximumDepth)
        {
            errors.Add($"Document nesting exceeds the maximum supported depth of {MaximumDepth}.");
            return;
        }

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var property in element.EnumerateObject())
                {
                    string propertyName;
                    try
                    {
                        propertyName = property.Name;
                    }
                    catch (InvalidOperationException)
                    {
                        // A malformed Unicode escape in a property name; the
                        // document is rejected without echoing its content.
                        errors.Add("Document contains a malformed Unicode string.");
                        return;
                    }

                    if (!seen.Add(propertyName))
                    {
                        errors.Add("Document contains duplicate JSON properties.");
                    }

                    if (IsCredentialLikeName(propertyName))
                    {
                        errors.Add("Document contains a credential-bearing field, which is never accepted by profile import.");
                    }

                    ScanForHazards(property.Value, depth + 1, errors);
                }

                break;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    ScanForHazards(item, depth + 1, errors);
                }

                break;
        }
    }

    private static bool IsCredentialLikeName(string propertyName)
    {
        // Compare ignoring casing and separators so ApiKey, api_key and
        // API-KEY are all rejected as credential-bearing fields.
        var normalized = propertyName.ToLowerInvariant();
        foreach (var part in CredentialNameParts)
        {
            if (normalized.Contains(part, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    // ---- Compatibility warnings (never echo raw content) ----

    private static IReadOnlyList<string> BuildCompatibilityWarnings(InferenceServerSettings settings)
    {
        var warnings = new List<string>();

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && ContainsPosixStylePath(settings))
        {
            warnings.Add("Imported configuration references POSIX-style paths; verify they resolve on this host before relying on them.");
        }

        if (settings.GpuDevices.Count > 0)
        {
            warnings.Add("Imported GPU device preferences reference device identifiers that must be verified against this host's hardware.");
        }

        if (settings.Monitoring.GpuMetricPreferences.Count > 0)
        {
            warnings.Add("Imported per-GPU monitoring preferences reference hardware identifiers that must be verified against this host's GPUs.");
        }

        return warnings;
    }

    private static bool ContainsPosixStylePath(InferenceServerSettings settings)
    {
        static bool IsPosix(string? path) => !string.IsNullOrWhiteSpace(path) && path!.StartsWith('/');

        return IsPosix(settings.LlamaServerPath)
            || IsPosix(settings.SelectedModelPath)
            || IsPosix(settings.SelectedProjectorPath)
            || settings.BackendLibraryDirectories.Any(entry => IsPosix(entry))
            || settings.ModelSearchDirectories.Any(entry => IsPosix(entry));
    }

    // ---- Internal persistence metadata (never trusted, never exported) ----

    private static class ProfileImportResultFactory
    {
        public static ProfileImportResult Failure(IEnumerable<string> errors) =>
            new(false, null, errors.ToList(), Array.Empty<string>());

        public static ProfileImportResult Failure(string error) =>
            new(false, null, new[] { error }, Array.Empty<string>());

        public static ProfileImportResult Success(ConfigurationProfile profile, IReadOnlyList<string> warnings) =>
            new(true, profile, Array.Empty<string>(), warnings);
    }

    // ---- Export document shape (explicit allowlist) ----

    private sealed class ExportedDocument
    {
        public string Format { get; set; } = FormatIdentifier;
        public int SchemaVersion { get; set; } = ConfigurationProfileExchange.SchemaVersion;
        public string Name { get; set; } = string.Empty;
        public JsonNode Configuration { get; set; } = new JsonObject();
    }

    private sealed class ExportedConfiguration
    {
        public string? LlamaServerPath { get; set; }
        public List<string> BackendLibraryDirectories { get; set; } = new();
        public List<string> ModelSearchDirectories { get; set; } = new();
        public string? SelectedModelPath { get; set; }
        public string ApiHost { get; set; } = string.Empty;
        public int ApiPort { get; set; }
        public int ContextSize { get; set; }
        public int ParallelSlots { get; set; }
        public List<string> GpuDevices { get; set; } = new();
        public string? SplitMode { get; set; }
        public bool AutoFit { get; set; }
        public bool FlashAttention { get; set; }
        public bool KvUnified { get; set; }
        public int? KvUnifiedPerSlotContext { get; set; }
        public string? KCacheQuantization { get; set; }
        public string? VCacheQuantization { get; set; }
        public bool UseMockModels { get; set; }
        public bool EnableVision { get; set; }
        public string? SelectedProjectorPath { get; set; }
        public int? GpuOffloadLayers { get; set; }
        public int? CpuThreads { get; set; }
        public ExportedMonitoring Monitoring { get; set; } = new();

        public static ExportedConfiguration FromSettings(InferenceServerSettings settings) => new()
        {
            LlamaServerPath = settings.LlamaServerPath,
            BackendLibraryDirectories = [.. settings.BackendLibraryDirectories],
            ModelSearchDirectories = [.. settings.ModelSearchDirectories],
            SelectedModelPath = settings.SelectedModelPath,
            ApiHost = settings.ApiHost,
            ApiPort = settings.ApiPort,
            ContextSize = settings.ContextSize,
            ParallelSlots = settings.ParallelSlots,
            GpuDevices = [.. settings.GpuDevices],
            SplitMode = settings.SplitMode,
            AutoFit = settings.AutoFit,
            FlashAttention = settings.FlashAttention,
            KvUnified = settings.KvUnified,
            KvUnifiedPerSlotContext = settings.KvUnifiedPerSlotContext,
            KCacheQuantization = settings.KCacheQuantization,
            VCacheQuantization = settings.VCacheQuantization,
            UseMockModels = settings.UseMockModels,
            EnableVision = settings.EnableVision,
            SelectedProjectorPath = settings.SelectedProjectorPath,
            GpuOffloadLayers = settings.GpuOffloadLayers,
            CpuThreads = settings.CpuThreads,
            Monitoring = ExportedMonitoring.FromSettings(settings.Monitoring),
        };
    }

    private sealed class ExportedMonitoring
    {
        public MonitoringMode Mode { get; set; }
        public int HardwareSamplingIntervalMs { get; set; }
        public int HardwareInventoryRefreshIntervalMs { get; set; }
        public int TelemetryDisplayRefreshIntervalMs { get; set; }
        public bool EnableLiveLogViewer { get; set; }
        public bool ResetStatisticsOnModeChange { get; set; }
        public Dictionary<MonitoringMetric, MonitoringMetricPreference> MetricPreferences { get; set; } = new();
        public Dictionary<string, Dictionary<MonitoringMetric, MonitoringMetricPreference>> GpuMetricPreferences { get; set; } = new();

        public static ExportedMonitoring FromSettings(MonitoringSettings source) => new()
        {
            Mode = source.Mode,
            HardwareSamplingIntervalMs = source.HardwareSamplingIntervalMs,
            HardwareInventoryRefreshIntervalMs = source.HardwareInventoryRefreshIntervalMs,
            TelemetryDisplayRefreshIntervalMs = source.TelemetryDisplayRefreshIntervalMs,
            EnableLiveLogViewer = source.EnableLiveLogViewer,
            ResetStatisticsOnModeChange = source.ResetStatisticsOnModeChange,
            MetricPreferences = source.MetricPreferences.ToDictionary(entry => entry.Key, entry => entry.Value),
            GpuMetricPreferences = source.GpuMetricPreferences.ToDictionary(
                entry => entry.Key,
                entry => entry.Value.ToDictionary(inner => inner.Key, inner => inner.Value)),
        };
    }
}