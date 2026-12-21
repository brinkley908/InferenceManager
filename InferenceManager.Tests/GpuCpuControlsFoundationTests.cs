using System.Text.Json;
using System.Text.Json.Nodes;
using InferenceManager.Core;
using InferenceManager.UI.Views;

namespace InferenceManager.Tests;

/// <summary>
/// Regression coverage for the two nullable inference configuration controls
/// introduced by task 9f.2: GPU offload layers (--gpu-layers) and the CPU
/// generation thread pool size (--threads). Null means automatic,
/// engine-managed behaviour and must never become an explicit launch
/// argument.
/// </summary>
public class GpuCpuControlsFoundationTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "InferenceManagerGpuCpuTests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    private static string Mutate(string document, Action<JsonObject> mutate)
    {
        var node = JsonNode.Parse(document)!.AsObject();
        mutate(node);
        return node.ToJsonString();
    }

    private static ConfigurationComparisonRow Row(ConfigurationComparisonResult result, string setting) =>
        result.Groups.SelectMany(group => group.Rows).Single(row => row.Setting == setting);

    // ---- Settings validation ----

    [Fact]
    public void DefaultSettingsLeaveBothControlsAutomatic()
    {
        var settings = new InferenceServerSettings();

        Assert.Null(settings.GpuOffloadLayers);
        Assert.Null(settings.CpuThreads);
        var issues = settings.Validate();
        Assert.DoesNotContain(issues, issue => issue.Contains("GPU offload", StringComparison.Ordinal));
        Assert.DoesNotContain(issues, issue => issue.Contains("CPU thread", StringComparison.Ordinal));
    }

    [Fact]
    public void NegativeGpuOffloadLayersIsRejectedByValidation()
    {
        var settings = new InferenceServerSettings { GpuOffloadLayers = -1 };

        Assert.Contains(settings.Validate(), issue => issue.Contains("GPU offload layers must not be negative", StringComparison.Ordinal));
    }

    [Fact]
    public void ZeroGpuOffloadLayersIsAValidExplicitManualValue()
    {
        var settings = new InferenceServerSettings { GpuOffloadLayers = 0 };

        Assert.DoesNotContain(settings.Validate(), issue => issue.Contains("GPU offload", StringComparison.Ordinal));
    }

    [Fact]
    public void NonPositiveCpuThreadsIsRejectedByValidation()
    {
        Assert.Contains(
            new InferenceServerSettings { CpuThreads = 0 }.Validate(),
            issue => issue.Contains("CPU thread pool size must be a positive whole number", StringComparison.Ordinal));

        Assert.Contains(
            new InferenceServerSettings { CpuThreads = -8 }.Validate(),
            issue => issue.Contains("CPU thread pool size must be a positive whole number", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidManualValuesPassValidation()
    {
        var settings = new InferenceServerSettings { GpuOffloadLayers = 32, CpuThreads = 8 };

        Assert.Empty(settings.Validate());
    }

    // ---- Launch command generation ----

    [Fact]
    public void AutomaticControlsOmitBothArguments()
    {
        var arguments = LaunchCommandBuilder.BuildArguments(new InferenceServerSettings());

        Assert.DoesNotContain(arguments, argument => argument.StartsWith("--gpu-layers", StringComparison.Ordinal));
        Assert.DoesNotContain(arguments, argument => argument.StartsWith("--threads", StringComparison.Ordinal));
    }

    [Fact]
    public void ExplicitZeroGpuOffloadLayersGeneratesExactArgument()
    {
        var arguments = LaunchCommandBuilder.BuildArguments(new InferenceServerSettings { GpuOffloadLayers = 0 });

        var index = arguments.ToList().IndexOf("--gpu-layers");
        Assert.True(index >= 0);
        Assert.Equal("0", arguments[index + 1]);
        Assert.Equal(1, arguments.Count(argument => argument == "--gpu-layers"));
        Assert.DoesNotContain(arguments, argument => argument.StartsWith("--threads", StringComparison.Ordinal));
    }

    [Fact]
    public void ExplicitManualValuesGenerateExactArguments()
    {
        var arguments = LaunchCommandBuilder.BuildArguments(new InferenceServerSettings
        {
            GpuOffloadLayers = 32,
            CpuThreads = 8,
        });

        Assert.Contains("--gpu-layers", arguments);
        Assert.Contains("32", arguments);
        Assert.Contains("--threads", arguments);
        Assert.Contains("8", arguments);

        Assert.Equal(1, arguments.Count(argument => argument == "--gpu-layers"));
        Assert.Equal(1, arguments.Count(argument => argument == "--threads"));
        Assert.DoesNotContain(arguments, argument => argument.StartsWith("--threads-batch", StringComparison.Ordinal));
    }

    [Fact]
    public void AboveRangeValuesArePreservedExactlyWithoutGrouping()
    {
        // 100000 exceeds any realistic model layer count or processor count;
        // the value must survive unchanged with invariant formatting.
        var arguments = LaunchCommandBuilder.BuildArguments(new InferenceServerSettings
        {
            GpuOffloadLayers = 100_000,
            CpuThreads = 4096,
        });

        var gpuIndex = arguments.ToList().IndexOf("--gpu-layers");
        var threadsIndex = arguments.ToList().IndexOf("--threads");
        Assert.Equal("100000", arguments[gpuIndex + 1]);
        Assert.Equal("4096", arguments[threadsIndex + 1]);
    }

    [Fact]
    public void PreviewMirrorsLaunchArgumentsAndKeepsRedaction()
    {
        var settings = new InferenceServerSettings
        {
            GpuOffloadLayers = 32,
            CpuThreads = 8,
            ApiKey = "synthetic-secret-9f2",
        };

        var preview = LaunchCommandBuilder.BuildPreview(settings);

        Assert.Contains("--gpu-layers 32", preview, StringComparison.Ordinal);
        Assert.Contains("--threads 8", preview, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic-secret-9f2", preview, StringComparison.Ordinal);
        Assert.Contains(LaunchCommandBuilder.RedactedSecret, preview, StringComparison.Ordinal);
    }

    [Fact]
    public void AutoFitBehaviourIsUnchangedByTheNewControls()
    {
        Assert.Contains("--fit", LaunchCommandBuilder.BuildArguments(new InferenceServerSettings { AutoFit = true }));
        Assert.DoesNotContain("--fit", LaunchCommandBuilder.BuildArguments(new InferenceServerSettings { AutoFit = false }));

        // The new controls do not influence --fit in either direction.
        var both = LaunchCommandBuilder.BuildArguments(new InferenceServerSettings
        {
            AutoFit = true,
            GpuOffloadLayers = 32,
            CpuThreads = 8,
        });
        Assert.Contains("--fit", both);
        Assert.Equal(1, both.Count(argument => argument == "--fit"));
    }

    // ---- Settings persistence ----

    [Fact]
    public void SettingsRoundTripThroughTheStorePreservesBothControls()
    {
        var store = new SettingsStore(_directory);
        var settings = new InferenceServerSettings { GpuOffloadLayers = 24, CpuThreads = 6 };

        store.Save(settings);
        var loaded = new SettingsStore(_directory).Load();

        Assert.Equal(24, loaded.GpuOffloadLayers);
        Assert.Equal(6, loaded.CpuThreads);
    }

    [Fact]
    public void LegacySettingsFileWithoutTheNewPropertiesLoadsAsAutomatic()
    {
        var store = new SettingsStore(_directory);
        store.Save(new InferenceServerSettings { GpuOffloadLayers = 24, CpuThreads = 6 });

        // Simulate a settings file written by an older build.
        var legacy = JsonNode.Parse(File.ReadAllText(store.FilePath))!.AsObject();
        legacy.Remove("GpuOffloadLayers");
        legacy.Remove("CpuThreads");
        File.WriteAllText(store.FilePath, legacy.ToJsonString());

        var loaded = new SettingsStore(_directory).Load();

        Assert.Null(loaded.GpuOffloadLayers);
        Assert.Null(loaded.CpuThreads);
    }

    // ---- Profile operations ----

    [Fact]
    public void ProfileOperationsPreserveTheNewControls()
    {
        var source = new InferenceServerSettings { GpuOffloadLayers = 16, CpuThreads = 4 };
        var profile = ConfigurationProfileOperations.CreateProfile("Manual", source);
        Assert.Equal(16, profile.Snapshot!.GpuOffloadLayers);
        Assert.Equal(4, profile.Snapshot!.CpuThreads);

        var duplicate = ConfigurationProfileOperations.DuplicateProfile(profile, [profile], "Manual copy");
        Assert.Equal(16, duplicate.Snapshot!.GpuOffloadLayers);
        Assert.Equal(4, duplicate.Snapshot!.CpuThreads);

        ConfigurationProfileOperations.UpdateProfileSnapshot(profile, new InferenceServerSettings());
        Assert.Null(profile.Snapshot!.GpuOffloadLayers);
        Assert.Null(profile.Snapshot!.CpuThreads);
    }

    [Fact]
    public void ProfileSnapshotIsIndependentOfLaterSourceChanges()
    {
        var source = new InferenceServerSettings { GpuOffloadLayers = 16, CpuThreads = 4 };
        var profile = ConfigurationProfileOperations.CreateProfile("Snapshot", source);

        source.GpuOffloadLayers = 8;
        source.CpuThreads = 2;

        Assert.Equal(16, profile.Snapshot!.GpuOffloadLayers);
        Assert.Equal(4, profile.Snapshot!.CpuThreads);
    }

    [Fact]
    public void ApplyToLiveSettingsCopiesExplicitValues()
    {
        var live = new InferenceServerSettings();
        var snapshot = new InferenceServerSettings { GpuOffloadLayers = 12, CpuThreads = 6 };

        ConfigurationProfileOperations.ApplyToLiveSettings(snapshot, live);

        Assert.Equal(12, live.GpuOffloadLayers);
        Assert.Equal(6, live.CpuThreads);
    }

    [Fact]
    public void ApplyingAnAutomaticSnapshotClearsManualOverrides()
    {
        var live = new InferenceServerSettings { GpuOffloadLayers = 12, CpuThreads = 6 };
        var automaticSnapshot = new InferenceServerSettings();

        ConfigurationProfileOperations.ApplyToLiveSettings(automaticSnapshot, live);

        Assert.Null(live.GpuOffloadLayers);
        Assert.Null(live.CpuThreads);
    }

    // ---- Configuration comparison ----

    [Fact]
    public void AutomaticVersusAutomaticComparesIdentically()
    {
        var result = ConfigurationComparer.Compare(new InferenceServerSettings(), new InferenceServerSettings());

        Assert.False(Row(result, ConfigurationComparer.GpuOffloadLayersSettingLabel).IsDifferent);
        Assert.False(Row(result, ConfigurationComparer.CpuThreadsSettingLabel).IsDifferent);
    }

    [Fact]
    public void AutomaticVersusExplicitComparesAsDifferent()
    {
        var result = ConfigurationComparer.Compare(
            new InferenceServerSettings(),
            new InferenceServerSettings { GpuOffloadLayers = 32, CpuThreads = 8 });

        Assert.True(Row(result, ConfigurationComparer.GpuOffloadLayersSettingLabel).IsDifferent);
        Assert.True(Row(result, ConfigurationComparer.CpuThreadsSettingLabel).IsDifferent);
    }

    [Fact]
    public void ExplicitZeroGpuOffloadLayersDiffersFromAutomatic()
    {
        var result = ConfigurationComparer.Compare(
            new InferenceServerSettings(),
            new InferenceServerSettings { GpuOffloadLayers = 0 });

        Assert.True(Row(result, ConfigurationComparer.GpuOffloadLayersSettingLabel).IsDifferent);
    }

    [Fact]
    public void EqualManualValuesCompareIdentically()
    {
        var result = ConfigurationComparer.Compare(
            new InferenceServerSettings { GpuOffloadLayers = 32, CpuThreads = 8 },
            new InferenceServerSettings { GpuOffloadLayers = 32, CpuThreads = 8 });

        Assert.False(Row(result, ConfigurationComparer.GpuOffloadLayersSettingLabel).IsDifferent);
        Assert.False(Row(result, ConfigurationComparer.CpuThreadsSettingLabel).IsDifferent);
    }

    [Fact]
    public void ComparisonDisplayRendersUnsetValuesAsAuto()
    {
        Assert.Equal(
            ConfigurationComparisonDisplay.ComparisonValueFormat.UnsetAsAutomatic,
            ConfigurationComparisonDisplay.FormatForSetting(ConfigurationComparer.GpuOffloadLayersSettingLabel));
        Assert.Equal(
            ConfigurationComparisonDisplay.ComparisonValueFormat.UnsetAsAutomatic,
            ConfigurationComparisonDisplay.FormatForSetting(ConfigurationComparer.CpuThreadsSettingLabel));

        Assert.Equal("Auto", ConfigurationComparisonDisplay.FormatValue(
            null, ConfigurationComparisonDisplay.ComparisonValueFormat.UnsetAsAutomatic));
        Assert.Equal("Not set", ConfigurationComparisonDisplay.FormatValue(
            null, ConfigurationComparisonDisplay.ComparisonValueFormat.Auto));
        Assert.Equal("8", ConfigurationComparisonDisplay.FormatValue(
            8, ConfigurationComparisonDisplay.ComparisonValueFormat.UnsetAsAutomatic));
    }

    // ---- Profile exchange ----

    [Fact]
    public void BothAutomaticControlsExportAsLegacyVersionOneWithoutTheNewProperties()
    {
        var document = ConfigurationProfileExchange.ExportProfile(
            ConfigurationProfileOperations.CreateProfile("Automatic", new InferenceServerSettings()));

        using var parsed = JsonDocument.Parse(document);
        Assert.Equal(1, parsed.RootElement.GetProperty("SchemaVersion").GetInt32());
        Assert.False(parsed.RootElement.GetProperty("Configuration").TryGetProperty("GpuOffloadLayers", out _));
        Assert.False(parsed.RootElement.GetProperty("Configuration").TryGetProperty("CpuThreads", out _));

        var result = ConfigurationProfileExchange.ImportProfile(document);
        Assert.True(result.Success);
        Assert.Null(result.Profile!.Snapshot!.GpuOffloadLayers);
        Assert.Null(result.Profile.Snapshot!.CpuThreads);
    }

    [Fact]
    public void ExplicitValuesExportAsVersionTwoWithBothPropertiesPresent()
    {
        var document = ConfigurationProfileExchange.ExportProfile(ConfigurationProfileOperations.CreateProfile(
            "Manual",
            new InferenceServerSettings { GpuOffloadLayers = 32, CpuThreads = 8 }));

        using var parsed = JsonDocument.Parse(document);
        Assert.Equal(ConfigurationProfileExchange.SchemaVersion, parsed.RootElement.GetProperty("SchemaVersion").GetInt32());
        Assert.Equal(2, parsed.RootElement.GetProperty("SchemaVersion").GetInt32());
        Assert.Equal(32, parsed.RootElement.GetProperty("Configuration").GetProperty("GpuOffloadLayers").GetInt32());
        Assert.Equal(8, parsed.RootElement.GetProperty("Configuration").GetProperty("CpuThreads").GetInt32());

        var result = ConfigurationProfileExchange.ImportProfile(document);
        Assert.True(result.Success);
        Assert.Equal(32, result.Profile!.Snapshot!.GpuOffloadLayers);
        Assert.Equal(8, result.Profile.Snapshot!.CpuThreads);
    }

    [Fact]
    public void MixedValuesExportAsVersionTwoWithExplicitNullForTheAutomaticControl()
    {
        var document = ConfigurationProfileExchange.ExportProfile(ConfigurationProfileOperations.CreateProfile(
            "Mixed",
            new InferenceServerSettings { GpuOffloadLayers = 32 }));

        using var parsed = JsonDocument.Parse(document);
        Assert.Equal(2, parsed.RootElement.GetProperty("SchemaVersion").GetInt32());

        var configuration = parsed.RootElement.GetProperty("Configuration");
        Assert.Equal(32, configuration.GetProperty("GpuOffloadLayers").GetInt32());
        Assert.Equal(JsonValueKind.Null, configuration.GetProperty("CpuThreads").ValueKind);

        var result = ConfigurationProfileExchange.ImportProfile(document);
        Assert.True(result.Success);
        Assert.Equal(32, result.Profile!.Snapshot!.GpuOffloadLayers);
        Assert.Null(result.Profile.Snapshot!.CpuThreads);
    }

    [Fact]
    public void ExplicitZeroGpuOffloadLayersExportsAsVersionTwo()
    {
        var document = ConfigurationProfileExchange.ExportProfile(ConfigurationProfileOperations.CreateProfile(
            "ZeroOffload",
            new InferenceServerSettings { GpuOffloadLayers = 0 }));

        using var parsed = JsonDocument.Parse(document);
        Assert.Equal(2, parsed.RootElement.GetProperty("SchemaVersion").GetInt32());
        Assert.Equal(0, parsed.RootElement.GetProperty("Configuration").GetProperty("GpuOffloadLayers").GetInt32());

        var result = ConfigurationProfileExchange.ImportProfile(document);
        Assert.True(result.Success);
        Assert.Equal(0, result.Profile!.Snapshot!.GpuOffloadLayers);
    }

    [Fact]
    public void VersionTwoImportRejectsMissingNewProperties()
    {
        var document = Mutate(
            ConfigurationProfileExchange.ExportProfile(ConfigurationProfileOperations.CreateProfile(
                "Manual",
                new InferenceServerSettings { GpuOffloadLayers = 32, CpuThreads = 8 })),
            node =>
            {
                node["Configuration"]!.AsObject().Remove("CpuThreads");
            });

        var result = ConfigurationProfileExchange.ImportProfile(document);
        Assert.False(result.Success);
        Assert.Contains(result.Errors, error => error.Contains("CpuThreads", StringComparison.Ordinal));
    }

    [Fact]
    public void VersionTwoImportRejectsInvalidNewPropertyTypesAndRanges()
    {
        string ExportWithNewProperties(Action<JsonObject> configure) => Mutate(
            ConfigurationProfileExchange.ExportProfile(ConfigurationProfileOperations.CreateProfile(
                "Manual",
                new InferenceServerSettings { GpuOffloadLayers = 32, CpuThreads = 8 })),
            configure);

        Assert.False(ConfigurationProfileExchange.ImportProfile(ExportWithNewProperties(node => node["Configuration"]!.AsObject()["GpuOffloadLayers"] = -1)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(ExportWithNewProperties(node => node["Configuration"]!.AsObject()["CpuThreads"] = 0)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(ExportWithNewProperties(node => node["Configuration"]!.AsObject()["CpuThreads"] = -4)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(ExportWithNewProperties(node => node["Configuration"]!.AsObject()["GpuOffloadLayers"] = "32")).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(ExportWithNewProperties(node => node["Configuration"]!.AsObject()["CpuThreads"] = new JsonArray())).Success);
    }

    [Fact]
    public void LegacyVersionOneDocumentWithTheNewPropertiesIsRejected()
    {
        // A version 1 document must not smuggle in the new controls; only
        // version 2 documents may carry them.
        var document = Mutate(
            ConfigurationProfileExchange.ExportProfile(ConfigurationProfileOperations.CreateProfile(
                "Automatic",
                new InferenceServerSettings())),
            node =>
            {
                node["SchemaVersion"] = 1;
                node["Configuration"]!.AsObject()["GpuOffloadLayers"] = 32;
                node["Configuration"]!.AsObject()["CpuThreads"] = 8;
            });

        var result = ConfigurationProfileExchange.ImportProfile(document);
        Assert.False(result.Success);
    }

    [Fact]
    public void UnsupportedFutureSchemaVersionIsStillRejected()
    {
        var document = Mutate(
            ConfigurationProfileExchange.ExportProfile(ConfigurationProfileOperations.CreateProfile(
                "Future",
                new InferenceServerSettings())),
            node => node["SchemaVersion"] = ConfigurationProfileExchange.SchemaVersion + 1);

        var result = ConfigurationProfileExchange.ImportProfile(document);
        Assert.False(result.Success);
    }

    [Fact]
    public void VersionTwoExchangeStillExcludesCredentials()
    {
        const string syntheticSecret = "synthetic-credential-9f2";
        var source = new InferenceServerSettings
        {
            GpuOffloadLayers = 32,
            CpuThreads = 8,
            ApiKey = syntheticSecret,
        };

        var document = ConfigurationProfileExchange.ExportProfile(ConfigurationProfileOperations.CreateProfile("Secret", source));

        Assert.DoesNotContain(syntheticSecret, document, StringComparison.Ordinal);
        Assert.DoesNotContain("ApiKey", document, StringComparison.OrdinalIgnoreCase);

        var result = ConfigurationProfileExchange.ImportProfile(document);
        Assert.True(result.Success);
        Assert.Null(result.Profile!.Snapshot!.ApiKey);
    }
}