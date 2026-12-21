using System.Text.Json;
using System.Text.Json.Nodes;
using InferenceManager.Core;

namespace InferenceManager.Tests;

/// <summary>
/// Focused tests for the credential-free profile exchange foundation:
/// export/import round trips, explicit credential exclusion, import
/// validation and rejection, imported-profile safeguards, document size
/// and nesting limits, cross-platform path preservation and legacy
/// compatibility. All data is synthetic; no file, credential or backend
/// is ever accessed.
/// </summary>
public sealed class ConfigurationProfileExchangeTests
{
    private const string SyntheticSecret = "synthetic-credential-value-9f3a";

    /// <summary>Settings exercising every portable, non-secret configuration field.</summary>
    private static InferenceServerSettings CreateRichSettings()
    {
        var settings = new InferenceServerSettings
        {
            LlamaServerPath = "/opt/llama.cpp/llama-server",
            BackendLibraryDirectories = ["/opt/vendor/cuda"],
            ModelSearchDirectories = ["/mnt/ai/Models", "/mnt/ai/Other"],
            SelectedModelPath = "/mnt/ai/Models/model-Q4_K_M.gguf",
            ApiHost = "192.168.1.149",
            ApiPort = 1234,
            ContextSize = 98304,
            ParallelSlots = 4,
            GpuDevices = ["CUDA0", "CUDA1"],
            SplitMode = "layer",
            AutoFit = false,
            FlashAttention = true,
            KvUnified = true,
            KvUnifiedPerSlotContext = 24576,
            KCacheQuantization = "q8_0",
            VCacheQuantization = "f16",
            ApiKey = SyntheticSecret,
            UseMockModels = false,
            EnableVision = true,
            SelectedProjectorPath = "/mnt/ai/Models/projector-mmproj.gguf",
        };

        settings.Monitoring.Mode = MonitoringMode.Performance;
        settings.Monitoring.HardwareSamplingIntervalMs = 500;
        settings.Monitoring.HardwareInventoryRefreshIntervalMs = 30000;
        settings.Monitoring.TelemetryDisplayRefreshIntervalMs = 250;
        settings.Monitoring.EnableLiveLogViewer = false;
        settings.Monitoring.ResetStatisticsOnModeChange = false;
        settings.Monitoring.SetState(MonitoringMetric.GenerationThroughput, MonitoringMetricState.Disabled);
        settings.Monitoring.SetUnreliable(MonitoringMetric.CpuUtilization, true);
        settings.Monitoring.SetGpuState("GPU-abc123", MonitoringMetric.GpuUtilization, MonitoringMetricState.Disabled);
        settings.Monitoring.SetGpuState("GPU-abc123", MonitoringMetric.GpuTemperature, MonitoringMetricState.Hidden); // legacy value
        settings.Monitoring.SetGpuUnreliable("GPU-def456", MonitoringMetric.GpuFan, true);

        return settings;
    }

    private static string ValidExport() =>
        ConfigurationProfileExchange.ExportProfile(ConfigurationProfileOperations.CreateProfile("RoundTrip", new InferenceServerSettings()));

    /// <summary>Parses a valid export, mutates it and re-serialises it for rejection tests.</summary>
    private static string Mutate(Action<JsonObject> mutate)
    {
        var node = JsonNode.Parse(ValidExport())!.AsObject();
        mutate(node);
        return node.ToJsonString();
    }

    // ---- Round trips ----

    [Fact]
    public void ExportImportRoundTripPreservesEverySupportedConfigurationField()
    {
        var source = CreateRichSettings();
        var profile = ConfigurationProfileOperations.CreateProfile("RoundTrip", source);

        var document = ConfigurationProfileExchange.ExportProfile(profile);
        var result = ConfigurationProfileExchange.ImportProfile(document);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var imported = result.Profile!;

        // The existing comparison engine confirms full equivalence.
        var comparison = ConfigurationComparer.Compare(source, imported.Snapshot);
        Assert.Equal(0, comparison.TotalDifferences);

        // Direct assertions on fields whose stored representation matters.
        var snapshot = imported.Snapshot!;
        Assert.Equal(source.LlamaServerPath, snapshot.LlamaServerPath);
        Assert.Equal(source.BackendLibraryDirectories, snapshot.BackendLibraryDirectories);
        Assert.Equal(source.ModelSearchDirectories, snapshot.ModelSearchDirectories);
        Assert.Equal(source.SelectedModelPath, snapshot.SelectedModelPath);
        Assert.Equal(source.ApiHost, snapshot.ApiHost);
        Assert.Equal(source.ApiPort, snapshot.ApiPort);
        Assert.Equal(source.ContextSize, snapshot.ContextSize);
        Assert.Equal(source.ParallelSlots, snapshot.ParallelSlots);
        Assert.Equal(source.GpuDevices, snapshot.GpuDevices);
        Assert.Equal(source.SplitMode, snapshot.SplitMode);
        Assert.Equal(source.AutoFit, snapshot.AutoFit);
        Assert.Equal(source.FlashAttention, snapshot.FlashAttention);
        Assert.Equal(source.KvUnified, snapshot.KvUnified);
        Assert.Equal(source.KvUnifiedPerSlotContext, snapshot.KvUnifiedPerSlotContext);
        Assert.Equal(source.KCacheQuantization, snapshot.KCacheQuantization);
        Assert.Equal(source.VCacheQuantization, snapshot.VCacheQuantization);
        Assert.Equal(source.UseMockModels, snapshot.UseMockModels);
        Assert.Equal(source.EnableVision, snapshot.EnableVision);
        Assert.Equal(source.SelectedProjectorPath, snapshot.SelectedProjectorPath);

        Assert.Equal(source.Monitoring.Mode, snapshot.Monitoring.Mode);
        Assert.Equal(source.Monitoring.HardwareSamplingIntervalMs, snapshot.Monitoring.HardwareSamplingIntervalMs);
        Assert.Equal(source.Monitoring.HardwareInventoryRefreshIntervalMs, snapshot.Monitoring.HardwareInventoryRefreshIntervalMs);
        Assert.Equal(source.Monitoring.TelemetryDisplayRefreshIntervalMs, snapshot.Monitoring.TelemetryDisplayRefreshIntervalMs);
        Assert.Equal(source.Monitoring.EnableLiveLogViewer, snapshot.Monitoring.EnableLiveLogViewer);
        Assert.Equal(source.Monitoring.ResetStatisticsOnModeChange, snapshot.Monitoring.ResetStatisticsOnModeChange);
    }

    [Fact]
    public void ExportedDocumentUsesTheVersionedEnvelopeWithReadableIndentation()
    {
        var document = ValidExport();

        using var parsed = JsonDocument.Parse(document);
        Assert.Equal(JsonValueKind.Object, parsed.RootElement.ValueKind);
        Assert.Equal(ConfigurationProfileExchange.FormatIdentifier, parsed.RootElement.GetProperty("Format").GetString());

        // Both new nullable controls are automatic (null) in the default
        // settings, so the export keeps the legacy version 1 envelope shape
        // without those properties.
        Assert.Equal(1, parsed.RootElement.GetProperty("SchemaVersion").GetInt32());
        Assert.False(parsed.RootElement.GetProperty("Configuration").TryGetProperty("GpuOffloadLayers", out _));
        Assert.False(parsed.RootElement.GetProperty("Configuration").TryGetProperty("CpuThreads", out _));

        Assert.Equal("RoundTrip", parsed.RootElement.GetProperty("Name").GetString());
        Assert.Equal(JsonValueKind.Object, parsed.RootElement.GetProperty("Configuration").ValueKind);

        // The exchange format is readable: indented, not a single line.
        Assert.Contains("\n", document, StringComparison.Ordinal);
    }

    [Fact]
    public void ExportNeverContainsTheApiKeyPropertyOrItsValue()
    {
        var source = CreateRichSettings();
        Assert.Equal(SyntheticSecret, source.ApiKey);

        var document = ConfigurationProfileExchange.ExportProfile(
            ConfigurationProfileOperations.CreateProfile("WithSecret", source));

        Assert.DoesNotContain("ApiKey", document, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(SyntheticSecret, document, StringComparison.Ordinal);

        var result = ConfigurationProfileExchange.ImportProfile(document);
        Assert.True(result.Success);
        Assert.Null(result.Profile!.Snapshot!.ApiKey);
    }

    [Fact]
    public void ProtectedBaselineExportsAsAnOrdinaryImportableSnapshot()
    {
        var baseline = ConfigurationProfileOperations.CreateProfile(
            "Verified baseline", CreateRichSettings(), isProtectedBaseline: true);

        var document = ConfigurationProfileExchange.ExportProfile(baseline);
        Assert.DoesNotContain("IsProtectedBaseline", document, StringComparison.OrdinalIgnoreCase);

        var result = ConfigurationProfileExchange.ImportProfile(document);

        Assert.True(result.Success);
        var imported = result.Profile!;
        Assert.False(imported.IsProtectedBaseline);
        Assert.NotEqual(baseline.Id, imported.Id);
        Assert.Equal("Verified baseline", imported.Name);
        Assert.NotNull(imported.Snapshot);
        Assert.Null(imported.Snapshot!.ApiKey);
    }

    // ---- Imported profile safeguards ----

    [Fact]
    public void ImportedProfilesAlwaysReceiveFreshIndependentIdentities()
    {
        var document = ValidExport();
        var first = ConfigurationProfileExchange.ImportProfile(document);
        var second = ConfigurationProfileExchange.ImportProfile(document);

        Assert.True(first.Success && second.Success);
        Assert.NotEqual(first.Profile!.Id, second.Profile!.Id);
        Assert.NotSame(first.Profile!.Snapshot, second.Profile!.Snapshot);

        // Mutating one imported candidate never affects the other.
        first.Profile!.Snapshot!.GpuDevices.Add("CUDA9");
        first.Profile!.Snapshot!.Monitoring.SetState(MonitoringMetric.GpuUtilization, MonitoringMetricState.Disabled);
        Assert.Empty(second.Profile!.Snapshot!.GpuDevices);
        Assert.Equal(MonitoringMetricState.Displayed, second.Profile!.Snapshot!.Monitoring.GetState(MonitoringMetric.GpuUtilization));
    }

    [Fact]
    public void ImportedSnapshotCollectionsAreIndependentOfTheSourceSettings()
    {
        var source = CreateRichSettings();
        var profile = ConfigurationProfileOperations.CreateProfile("Source", source);
        var imported = ConfigurationProfileExchange.ImportProfile(ConfigurationProfileExchange.ExportProfile(profile));

        Assert.True(imported.Success);
        imported.Profile!.Snapshot!.GpuDevices.Add("CUDA9");
        imported.Profile!.Snapshot!.ModelSearchDirectories.Clear();
        // PrefixCache is deliberately left at its default so the source stays Displayed.
        imported.Profile!.Snapshot!.Monitoring.SetState(MonitoringMetric.PrefixCache, MonitoringMetricState.Disabled);

        Assert.Contains("CUDA0", source.GpuDevices);
        Assert.Equal(2, source.GpuDevices.Count);
        Assert.Equal(2, source.ModelSearchDirectories.Count);
        Assert.Equal(MonitoringMetricState.Displayed, source.Monitoring.GetState(MonitoringMetric.PrefixCache));
    }

    [Fact]
    public void ImportNeverTouchesSettingsOrProfileStorage()
    {
        var directory = Path.Combine(Path.GetTempPath(), "InferenceManagerExchange-" + Guid.NewGuid().ToString("N"));
        try
        {
            var settingsStore = new SettingsStore(directory);
            settingsStore.Save(new InferenceServerSettings { ApiPort = 4321 });
            var profileStore = new ConfigurationProfileStore(directory);
            profileStore.SaveAll([ConfigurationProfileOperations.CreateProfile("Stored", new InferenceServerSettings())]);

            var settingsBefore = File.ReadAllText(settingsStore.FilePath);
            var profilesBefore = File.ReadAllText(profileStore.FilePath);

            // Exercise every exchange entry point, including rejections.
            ConfigurationProfileExchange.ImportProfile(ValidExport());
            ConfigurationProfileExchange.ImportProfile("{ not json");
            ConfigurationProfileExchange.ImportProfile(Mutate(node => node["ApiKey"] = "injected"));
            ConfigurationProfileExchange.ExportProfile(ConfigurationProfileOperations.CreateProfile("Ephemeral", new InferenceServerSettings()));

            Assert.Equal(settingsBefore, File.ReadAllText(settingsStore.FilePath));
            Assert.Equal(profilesBefore, File.ReadAllText(profileStore.FilePath));
            Assert.False(File.Exists(profileStore.FilePath + ".tmp"));
        }
        finally
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }
    }

    // ---- Credential protection ----

    [Fact]
    public void ImportRejectsCredentialBearingDocumentsInEveryLocation()
    {
        // Top level, alternate casing and separators, nested inside the
        // configuration, inside monitoring and inside a nested preference.
        var variants = new[]
        {
            Mutate(node => node["ApiKey"] = SyntheticSecret),
            Mutate(node => node["Configuration"]!["API_KEY"] = SyntheticSecret),
            Mutate(node => node["Configuration"]!["api-key"] = SyntheticSecret),
            Mutate(node => node["Configuration"]!["Monitoring"]!["ApiKey"] = SyntheticSecret),
            Mutate(node => node["Configuration"]!["Monitoring"]!["MetricPreferences"]!["0"] =
                new JsonObject { ["State"] = 0, ["Unreliable"] = false, ["access_token"] = SyntheticSecret }),
            Mutate(node => node["Configuration"]!["Monitoring"]!["GpuMetricPreferences"]!["GPU-x"] =
                new JsonObject { ["user_password"] = SyntheticSecret }),
        };

        foreach (var variant in variants)
        {
            var result = ConfigurationProfileExchange.ImportProfile(variant);
            Assert.False(result.Success);
            Assert.Null(result.Profile);
            Assert.NotEmpty(result.Errors);

            // Errors never echo the credential value or the offending field.
            var combined = string.Join("; ", result.Errors);
            Assert.DoesNotContain(SyntheticSecret, combined, StringComparison.Ordinal);
            Assert.DoesNotContain("ApiKey", combined, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---- Structural rejection ----

    [Fact]
    public void UnsupportedSchemaVersionsAreRejectedWithAClearExplanation()
    {
        var newer = Mutate(node => node["SchemaVersion"] = ConfigurationProfileExchange.SchemaVersion + 1);
        var result = ConfigurationProfileExchange.ImportProfile(newer);
        Assert.False(result.Success);
        Assert.Contains(result.Errors, error => error.Contains("schema version", StringComparison.OrdinalIgnoreCase));

        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["SchemaVersion"] = 0)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["SchemaVersion"] = -1)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["SchemaVersion"] = "1")).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["SchemaVersion"] = 1.5)).Success);
    }

    [Fact]
    public void IncorrectFormatIdentifierAndStructureAreRejected()
    {
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Format"] = "Other.Format")).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Format"] = 1)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node.Remove("Format"))).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node.Remove("Configuration"))).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"] = null)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"] = new JsonArray())).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile("[1,2,3]").Success);
    }

    [Fact]
    public void MalformedJsonIsRejectedWithoutEchoingContent()
    {
        foreach (var malformed in new[] { "{ not valid json", "", "   ", ValidExport()[..^5] })
        {
            var result = ConfigurationProfileExchange.ImportProfile(malformed);
            Assert.False(result.Success);
            Assert.Null(result.Profile);
            var combined = string.Join("; ", result.Errors);
            Assert.DoesNotContain("not valid json", combined, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void InvalidProfileNamesAreRejected()
    {
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Name"] = "")).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Name"] = "   ")).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Name"] = null)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Name"] = 42)).Success);
    }

    [Fact]
    public void InvalidNumericValuesAreRejected()
    {
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["ApiPort"] = 0)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["ApiPort"] = 70000)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["ApiPort"] = 1.5)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["ContextSize"] = 0)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["ParallelSlots"] = -1)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["KvUnifiedPerSlotContext"] = 0)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["KvUnifiedPerSlotContext"] = "24576")).Success);

        // Valid optional null is accepted.
        Assert.True(ConfigurationProfileExchange.ImportProfile(
            Mutate(node => node["Configuration"]!["KvUnifiedPerSlotContext"] = null)).Success);
    }

    [Fact]
    public void InvalidEnumValuesAreRejected()
    {
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["Monitoring"]!["Mode"] = 99)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["Monitoring"]!["Mode"] = "Bogus")).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["Monitoring"]!["MetricPreferences"]!["999"] =
            new JsonObject { ["Unreliable"] = false })).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["Monitoring"]!["MetricPreferences"]!["NotAMetric"] =
            new JsonObject { ["Unreliable"] = false })).Success);

        // The defined legacy Hidden state (numeric 1) is accepted.
        Assert.True(ConfigurationProfileExchange.ImportProfile(
            Mutate(node => node["Configuration"]!["Monitoring"]!["MetricPreferences"]!["7"] =
                new JsonObject { ["State"] = 1, ["Unreliable"] = false })).Success);
    }

    [Fact]
    public void InvalidNestedMonitoringEntriesAreRejected()
    {
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["Monitoring"] = JsonValue.Create<string>(null))).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["Monitoring"] = new JsonArray())).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["Monitoring"]!["MetricPreferences"] =
            new JsonObject { ["0"] = JsonValue.Create<string>(null) })).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["Monitoring"]!["MetricPreferences"] =
            new JsonObject { ["0"] = "Displayed" })).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["Monitoring"]!["GpuMetricPreferences"] =
            new JsonObject { ["GPU-x"] = new JsonObject { ["Unreliable"] = "yes" } })).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["Monitoring"]!["GpuMetricPreferences"] =
            new JsonObject { [""] = new JsonObject { ["Unreliable"] = true } })).Success);
    }

    [Fact]
    public void DuplicateJsonPropertiesAreRejected()
    {
        var valid = ValidExport();

        // Duplicate top-level property.
        var duplicateTopLevel = valid.Replace("{", "{\n  \"Name\": \"Dup\",", StringComparison.Ordinal);
        Assert.False(ConfigurationProfileExchange.ImportProfile(duplicateTopLevel).Success);

        // Duplicate configuration property (numeric, so only the duplicate check can catch it).
        var duplicateConfiguration = valid.Replace(
            "\"ApiPort\": 1234,",
            "\"ApiPort\": 1234,\n    \"ApiPort\": 4321,",
            StringComparison.Ordinal);
        Assert.Contains("\"ApiPort\": 4321", duplicateConfiguration, StringComparison.Ordinal);
        Assert.False(ConfigurationProfileExchange.ImportProfile(duplicateConfiguration).Success);
    }

    [Fact]
    public void UnexpectedPropertiesAreRejected()
    {
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Extra"] = 1)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["Extra"] = 1)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["Monitoring"]!["Extra"] = 1)).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["Monitoring"]!["MetricPreferences"]!["0"] =
            new JsonObject { ["State"] = 0, ["Unreliable"] = false, ["Extra"] = 1 })).Success);
        Assert.False(ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"]!["Monitoring"]!["GpuMetricPreferences"]!["GPU-x"] =
            new JsonObject { ["Unknown"] = true })).Success);
    }

    [Fact]
    public void OversizedDocumentsAreRejected()
    {
        var oversized = Mutate(node => node["Configuration"]!["LlamaServerPath"] = new string('x', ConfigurationProfileExchange.MaximumDocumentBytes));
        var result = ConfigurationProfileExchange.ImportProfile(oversized);
        Assert.False(result.Success);
        Assert.Contains(result.Errors, error => error.Contains("size", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ExcessiveNestingIsRejected()
    {
        var deeplyNested = Mutate(node =>
        {
            JsonNode? deep = JsonValue.Create(1);
            for (var level = 0; level < ConfigurationProfileExchange.MaximumDepth + 4; level++)
            {
                deep = new JsonObject { ["Level"] = deep };
            }

            node["Configuration"]!["LlamaServerPath"] = deep;
        });

        var result = ConfigurationProfileExchange.ImportProfile(deeplyNested);
        Assert.False(result.Success);
        Assert.Contains(result.Errors, error => error.Contains("depth", StringComparison.OrdinalIgnoreCase) || error.Contains("nesting", StringComparison.OrdinalIgnoreCase));
    }

    // ---- Compatibility and legacy behaviour ----

    [Fact]
    public void CrossPlatformPathsArePreservedWithoutFileSystemAccess()
    {
        var source = CreateRichSettings();
        var document = ConfigurationProfileExchange.ExportProfile(ConfigurationProfileOperations.CreateProfile("CrossPlatform", source));
        var result = ConfigurationProfileExchange.ImportProfile(document);

        Assert.True(result.Success);
        var snapshot = result.Profile!.Snapshot!;

        // A Linux path stays byte-identical when imported on any platform;
        // nothing is normalised, probed or resolved.
        Assert.Equal("/opt/llama.cpp/llama-server", snapshot.LlamaServerPath);
        Assert.Equal("/mnt/ai/Models/model-Q4_K_M.gguf", snapshot.SelectedModelPath);
        Assert.Equal("/mnt/ai/Models/projector-mmproj.gguf", snapshot.SelectedProjectorPath);
        Assert.Equal(new[] { "/opt/vendor/cuda" }, snapshot.BackendLibraryDirectories);
        Assert.Equal(new[] { "/mnt/ai/Models", "/mnt/ai/Other" }, snapshot.ModelSearchDirectories);
    }

    [Fact]
    public void PerGpuPreferencesReliabilityFlagsAndLegacyHiddenRoundTrip()
    {
        var source = CreateRichSettings();
        var imported = ConfigurationProfileExchange.ImportProfile(
            ConfigurationProfileExchange.ExportProfile(ConfigurationProfileOperations.CreateProfile("Gpu", source)));

        Assert.True(imported.Success);
        var monitoring = imported.Profile!.Snapshot!.Monitoring;

        // Explicit per-GPU override survives.
        Assert.Equal(MonitoringMetricState.Disabled, monitoring.GetGpuState("GPU-abc123", MonitoringMetric.GpuUtilization));

        // Legacy Hidden is treated exactly like Disabled (off).
        Assert.Equal(MonitoringMetricState.Disabled, monitoring.GetGpuState("GPU-abc123", MonitoringMetric.GpuTemperature));

        // Reliability flags survive independently of state.
        Assert.True(monitoring.IsGpuMetricUnreliable("GPU-def456", MonitoringMetric.GpuFan));
        Assert.True(monitoring.IsUnreliable(MonitoringMetric.CpuUtilization));

        // The reliability-only entry keeps inheriting the global preference.
        Assert.Equal(MonitoringMetricState.Displayed, monitoring.GetGpuState("GPU-def456", MonitoringMetric.GpuFan));
    }

    [Fact]
    public void NullableMonitoringInheritanceSemanticsArePreserved()
    {
        var settings = new InferenceServerSettings();

        // An entry created purely to record an unreliable flag leaves State null
        // so later global changes still take effect.
        settings.Monitoring.SetGpuUnreliable("GPU-x", MonitoringMetric.GpuPower, true);

        var imported = ConfigurationProfileExchange.ImportProfile(
            ConfigurationProfileExchange.ExportProfile(ConfigurationProfileOperations.CreateProfile("Inherit", settings)));

        Assert.True(imported.Success);
        var monitoring = imported.Profile!.Snapshot!.Monitoring;

        Assert.True(monitoring.IsGpuMetricUnreliable("GPU-x", MonitoringMetric.GpuPower));
        Assert.Equal(MonitoringMetricState.Displayed, monitoring.GetGpuState("GPU-x", MonitoringMetric.GpuPower));

        // Inheritance still works after import: a global change flows through.
        monitoring.SetState(MonitoringMetric.GpuPower, MonitoringMetricState.Disabled);
        Assert.Equal(MonitoringMetricState.Disabled, monitoring.GetGpuState("GPU-x", MonitoringMetric.GpuPower));
    }

    [Fact]
    public void ImportedConfigurationIsCheckedAgainstExistingValidationRules()
    {
        // Vision enabled without a projector fails the existing configuration validation.
        var result = ConfigurationProfileExchange.ImportProfile(Mutate(node =>
        {
            node["Configuration"]!["EnableVision"] = true;
            node["Configuration"]!["SelectedProjectorPath"] = null;
        }));
        Assert.False(result.Success);
        Assert.Contains(result.Errors, error => error.Contains("projector", StringComparison.OrdinalIgnoreCase));

        // Unified KV with a non-positive per-slot limit fails the existing validation rule.
        var kvResult = ConfigurationProfileExchange.ImportProfile(Mutate(node =>
        {
            node["Configuration"]!["KvUnified"] = true;
            node["Configuration"]!["KvUnifiedPerSlotContext"] = JsonValue.Create(0);
        }));
        Assert.False(kvResult.Success);
    }

    [Fact]
    public void CompatibilityWarningsAreReportedWithoutBlockingTheImport()
    {
        var source = CreateRichSettings();
        var result = ConfigurationProfileExchange.ImportProfile(
            ConfigurationProfileExchange.ExportProfile(ConfigurationProfileOperations.CreateProfile("Warned", source)));

        Assert.True(result.Success);

        if (OperatingSystem.IsWindows())
        {
            // Linux-style paths on Windows are a compatibility concern, not a rejection.
            Assert.Contains(result.Warnings, warning => warning.Contains("POSIX", StringComparison.OrdinalIgnoreCase));
        }

        Assert.Contains(result.Warnings, warning => warning.Contains("GPU", StringComparison.OrdinalIgnoreCase));

        // A default document with no paths and no GPU preferences produces no warnings.
        var plain = ConfigurationProfileExchange.ImportProfile(ValidExport());
        Assert.True(plain.Success);
        Assert.Empty(plain.Warnings);
    }

    // ---- 9e.1a: complete-snapshot, metric-key and Unicode corrections ----

    [Fact]
    public void EmptyConfigurationObjectIsRejected()
    {
        var result = ConfigurationProfileExchange.ImportProfile(Mutate(node => node["Configuration"] = new JsonObject()));
        Assert.False(result.Success);
        Assert.Null(result.Profile);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void EveryRequiredConfigurationPropertyMustBePresent()
    {
        // Schema version 1 is a complete snapshot: each of the 20 exported
        // configuration properties must be present exactly once.
        var required = new[]
        {
            "LlamaServerPath", "BackendLibraryDirectories", "ModelSearchDirectories", "SelectedModelPath",
            "ApiHost", "ApiPort", "ContextSize", "ParallelSlots", "GpuDevices", "SplitMode",
            "AutoFit", "FlashAttention", "KvUnified", "KvUnifiedPerSlotContext",
            "KCacheQuantization", "VCacheQuantization", "UseMockModels", "EnableVision",
            "SelectedProjectorPath", "Monitoring",
        };
        Assert.Equal(20, required.Length);

        foreach (var property in required)
        {
            var result = ConfigurationProfileExchange.ImportProfile(
                Mutate(node => node["Configuration"]!.AsObject().Remove(property)));
            Assert.False(result.Success, $"Removing '{property}' from a valid export must be rejected.");
            Assert.Null(result.Profile);
            Assert.Contains(result.Errors, error => error.Contains(property, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void MissingMonitoringSectionOrPropertiesAreRejected()
    {
        Assert.False(ConfigurationProfileExchange.ImportProfile(
            Mutate(node => node["Configuration"]!.AsObject().Remove("Monitoring"))).Success);

        var required = new[]
        {
            "Mode", "HardwareSamplingIntervalMs", "HardwareInventoryRefreshIntervalMs",
            "TelemetryDisplayRefreshIntervalMs", "EnableLiveLogViewer",
            "ResetStatisticsOnModeChange", "MetricPreferences", "GpuMetricPreferences",
        };
        Assert.Equal(8, required.Length);

        foreach (var property in required)
        {
            var result = ConfigurationProfileExchange.ImportProfile(
                Mutate(node => node["Configuration"]!["Monitoring"]!.AsObject().Remove(property)));
            Assert.False(result.Success, $"Removing Monitoring.'{property}' must be rejected.");
            Assert.Null(result.Profile);
        }
    }

    [Fact]
    public void ExplicitlyPermittedNullsAndEmptyCollectionsStillImport()
    {
        // Explicit nulls for every nullable field remain legitimate, and
        // legitimate empty collections are preserved, not replaced.
        var result = ConfigurationProfileExchange.ImportProfile(Mutate(node =>
        {
            node["Configuration"]!["LlamaServerPath"] = JsonValue.Create<string>(null);
            node["Configuration"]!["SelectedModelPath"] = JsonValue.Create<string>(null);
            node["Configuration"]!["SplitMode"] = JsonValue.Create<string>(null);
            node["Configuration"]!["KCacheQuantization"] = JsonValue.Create<string>(null);
            node["Configuration"]!["VCacheQuantization"] = JsonValue.Create<string>(null);
            node["Configuration"]!["SelectedProjectorPath"] = JsonValue.Create<string>(null);
            node["Configuration"]!["KvUnifiedPerSlotContext"] = JsonValue.Create<int?>(null);
        }));

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var snapshot = result.Profile!.Snapshot!;
        Assert.Null(snapshot.LlamaServerPath);
        Assert.Null(snapshot.KvUnifiedPerSlotContext);
        Assert.Empty(snapshot.BackendLibraryDirectories);
        Assert.Empty(snapshot.ModelSearchDirectories);
        Assert.Empty(snapshot.GpuDevices);
        Assert.Empty(snapshot.Monitoring.MetricPreferences);
        Assert.Empty(snapshot.Monitoring.GpuMetricPreferences);
    }

    [Fact]
    public void CombinedAndNonCanonicalMetricKeysAreRejected()
    {
        // Combined enum names are inappropriate for this schema, and numeric
        // keys must be canonical (no leading zeros, signs or padding).
        var rejected = new[] { "GpuFan, SystemMemory", "GpuFan,SystemMemory", "gpubfan", "GpuFan ", "06", "+6", " 6", "14", "NotAMetric" };
        foreach (var key in rejected)
        {
            var result = ConfigurationProfileExchange.ImportProfile(Mutate(node =>
                node["Configuration"]!["Monitoring"]!["MetricPreferences"]!.AsObject()[key] =
                    new JsonObject { ["Unreliable"] = false }));
            Assert.False(result.Success, $"Metric key '{key}' must be rejected.");
            Assert.Null(result.Profile);
        }
    }

    [Fact]
    public void DuplicateEquivalentMetricIdentitiesAreRejected()
    {
        // A named key and its canonical numeric value describe the same metric
        // and must never silently overwrite each other during deserialization.
        var numericKey = ((long)MonitoringMetric.GpuFan).ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal("6", numericKey); // Guards against enum renumbering invalidating this test.

        var globalResult = ConfigurationProfileExchange.ImportProfile(Mutate(node =>
        {
            var preferences = node["Configuration"]!["Monitoring"]!["MetricPreferences"]!.AsObject();
            preferences["GpuFan"] = new JsonObject { ["State"] = 0 };
            preferences[numericKey] = new JsonObject { ["State"] = 0 };
        }));
        Assert.False(globalResult.Success);
        Assert.Null(globalResult.Profile);

        var gpuResult = ConfigurationProfileExchange.ImportProfile(Mutate(node =>
        {
            var gpu = node["Configuration"]!["Monitoring"]!["GpuMetricPreferences"]!.AsObject();
            gpu["GPU-x"] = new JsonObject
            {
                ["GpuFan"] = new JsonObject { ["State"] = 0 },
                [numericKey] = new JsonObject { ["State"] = 0 },
            };
        }));
        Assert.False(gpuResult.Success);
        Assert.Null(gpuResult.Profile);
    }

    [Fact]
    public void NonGpuMetricsAndBlankGpuKeysAreRejectedInPerGpuPreferences()
    {
        // Per-GPU preference dictionaries may only reference GPU metrics.
        foreach (var key in new[] { nameof(MonitoringMetric.CpuUtilization), nameof(MonitoringMetric.GenerationThroughput), "7" })
        {
            var result = ConfigurationProfileExchange.ImportProfile(Mutate(node =>
                node["Configuration"]!["Monitoring"]!["GpuMetricPreferences"]!.AsObject()["GPU-x"] =
                    new JsonObject { [key] = new JsonObject { ["State"] = 0 } }));
            Assert.False(result.Success, $"Per-GPU metric key '{key}' must be rejected.");
            Assert.Null(result.Profile);
        }

        // Blank GPU identifiers are rejected.
        foreach (var key in new[] { "   ", "\t" })
        {
            var result = ConfigurationProfileExchange.ImportProfile(Mutate(node =>
                node["Configuration"]!["Monitoring"]!["GpuMetricPreferences"]!.AsObject()[key] =
                    new JsonObject { ["GpuFan"] = new JsonObject { ["State"] = 0 } }));
            Assert.False(result.Success);
            Assert.Null(result.Profile);
        }

        // A valid GPU metric key with a stable identity still imports.
        Assert.True(ConfigurationProfileExchange.ImportProfile(Mutate(node =>
            node["Configuration"]!["Monitoring"]!["GpuMetricPreferences"]!.AsObject()["GPU-abc123"] =
                new JsonObject { ["GpuFan"] = new JsonObject { ["State"] = 0 } })).Success);
    }

    [Fact]
    public void MalformedUnicodeIsRejectedSafely()
    {
        // Each fixture contains a single JSON escape for an unpaired high
        // surrogate, placed in the profile name, the format identifier and a
        // JSON property name respectively.
        var valid = ValidExport();
        var fixtures = new[]
        {
            valid.Replace("\"RoundTrip\"", "\"\\uD800\"", StringComparison.Ordinal),
            valid.Replace("\"AIM.ConfigurationProfile\"", "\"\\uD800\"", StringComparison.Ordinal),
            valid.Replace("\"ApiHost\":", "\"\\uD800\":", StringComparison.Ordinal),
        };

        foreach (var fixture in fixtures)
        {
            Assert.Contains("\\uD800", fixture, StringComparison.Ordinal);

            ProfileImportResult result;
            try
            {
                result = ConfigurationProfileExchange.ImportProfile(fixture);
            }
            catch (Exception exception)
            {
                Assert.Fail($"ImportProfile must return a controlled failure, not throw {exception.GetType().Name}.");
                continue;
            }

            Assert.False(result.Success);
            Assert.Null(result.Profile);
            Assert.NotEmpty(result.Errors);

            // Raw imported content is never echoed in errors.
            var combined = string.Join("; ", result.Errors);
            Assert.DoesNotContain("\uD800", combined, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ValidInternationalNamesAndSurrogatePairsRoundTrip()
    {
        // Legitimate international text and complete surrogate pairs survive.
        const string international = "?????? ?? Café";
        var profile = ConfigurationProfileOperations.CreateProfile(international, new InferenceServerSettings());
        var result = ConfigurationProfileExchange.ImportProfile(ConfigurationProfileExchange.ExportProfile(profile));

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(international, result.Profile!.Name);
    }
}