using System.Text.Json;
using InferenceManager.Core;
using InferenceManager.UI.ViewModels;
using InferenceManager.UI.Views;

namespace InferenceManager.Tests;

/// <summary>
/// Focused regression tests for the read-only configuration profile
/// comparison facility: typed comparison semantics, credential exclusion,
/// monitoring state equivalence (legacy Hidden, inherited preferences,
/// per-GPU identity), snapshot-unavailable handling, non-mutation and
/// display filtering. All settings are synthetic; no real user settings or
/// credentials are touched.
/// </summary>
public sealed class ConfigurationComparisonTests
{
    private const string Credential = "secret-api-key-never-comparable";

    private static InferenceServerSettings CreateSettings() => new()
    {
        LlamaServerPath = "/opt/llama.cpp/llama-server",
        BackendLibraryDirectories = ["/usr/lib/cuda"],
        ModelSearchDirectories = ["/mnt/ai/Models"],
        SelectedModelPath = "/mnt/ai/Models/qwen.gguf",
        ApiHost = "127.0.0.1",
        ApiPort = 1234,
        ContextSize = 98304,
        ParallelSlots = 4,
        GpuDevices = ["CUDA0"],
        SplitMode = "layer",
        AutoFit = true,
        FlashAttention = true,
        KvUnified = true,
        KvUnifiedPerSlotContext = 65536,
        KCacheQuantization = "q8_0",
        VCacheQuantization = "q8_0",
        ApiKey = Credential,
        UseMockModels = false,
        EnableVision = false,
        SelectedProjectorPath = null,
    };

    private static List<ConfigurationComparisonRow> Rows(ConfigurationComparisonResult result) =>
        result.Groups.SelectMany(group => group.Rows).ToList();

    // ------------------------------------------------------------------
    // Baseline behaviour: identical configurations, metadata exclusion.
    // ------------------------------------------------------------------

    [Fact]
    public void IdenticalProfilesReportZeroDifferences()
    {
        var settings = CreateSettings();
        var left = ConfigurationProfileOperations.CreateProfile("Experiment", settings);
        var right = ConfigurationProfileOperations.CreateProfile("Experiment copy", settings);

        var result = ConfigurationComparer.Compare(left.Snapshot, right.Snapshot);

        Assert.True(result.IsComplete);
        Assert.Equal(0, result.TotalDifferences);
        Assert.All(Rows(result), row => Assert.False(row.IsDifferent));
    }

    [Fact]
    public void DifferentProfileMetadataDoesNotCauseDifferences()
    {
        var settings = CreateSettings();

        // Same configuration, but every piece of profile metadata differs
        // (name, identity, creation timestamp, protected designation).
        var left = ConfigurationProfileOperations.CreateProfile("First", settings);
        var right = ConfigurationProfileOperations.CreateProfile("Second", settings, isProtectedBaseline: true);
        Assert.NotEqual(left.Id, right.Id);
        Assert.NotEqual(left.CreatedUtc, right.CreatedUtc);

        var result = ConfigurationComparer.Compare(left.Snapshot, right.Snapshot);

        Assert.Equal(0, result.TotalDifferences);
    }

    [Fact]
    public void SingleChangedSettingProducesExactlyOneExpectedDifference()
    {
        var left = CreateSettings();
        var right = CreateSettings();
        right.ContextSize = 65536;

        var result = ConfigurationComparer.Compare(left, right);

        Assert.Equal(1, result.TotalDifferences);
        var row = Assert.Single(Rows(result), row => row.IsDifferent);
        Assert.Equal("Context length (tokens)", row.Setting);
        Assert.Equal(98304, row.LeftValue);
        Assert.Equal(65536, row.RightValue);
    }

    [Fact]
    public void MultipleDifferencesAreGroupedCorrectly()
    {
        var left = CreateSettings();
        var right = CreateSettings();
        right.ContextSize = 4096;          // Inference
        right.KCacheQuantization = "f16"; // KV cache
        right.ApiPort = 8080;             // Network
        right.EnableVision = true;         // Vision

        var result = ConfigurationComparer.Compare(left, right);

        Assert.Equal(4, result.TotalDifferences);
        var titles = result.Groups.Select(group => group.Title).ToList();
        Assert.Contains("Inference", titles);
        Assert.Contains("KV cache", titles);
        Assert.Contains("Network", titles);
        Assert.Contains("Vision", titles);

        var differing = Rows(result).Where(row => row.IsDifferent).Select(row => row.Setting).ToList();
        Assert.Contains("Context length (tokens)", differing);
        Assert.Contains("K cache quantisation", differing);
        Assert.Contains("API port", differing);
        Assert.Contains("Enable vision", differing);
    }

    // ------------------------------------------------------------------
    // Coverage: every supported non-secret setting is compared.
    // ------------------------------------------------------------------

    [Fact]
    public void EverySupportedSettingIsCompared()
    {
        // One mutation per supported configuration setting; each must produce
        // a difference (and the simple settings exactly one).
        (string Name, Action<InferenceServerSettings> Mutate)[] mutations =
        [
            ("LlamaServerPath", s => s.LlamaServerPath = "/other/llama-server"),
            ("BackendLibraryDirectories", s => s.BackendLibraryDirectories.Add("/usr/lib/rocm")),
            ("ModelSearchDirectories", s => s.ModelSearchDirectories.Add("/mnt/extra")),
            ("SelectedModelPath", s => s.SelectedModelPath = "/mnt/ai/Models/other.gguf"),
            ("UseMockModels", s => s.UseMockModels = true),
            ("ApiHost", s => s.ApiHost = "0.0.0.0"),
            ("ApiPort", s => s.ApiPort = 8080),
            ("ContextSize", s => s.ContextSize = 16384),
            ("ParallelSlots", s => s.ParallelSlots = 2),
            ("GpuDevices", s => s.GpuDevices = ["CUDA1"]),
            ("SplitMode", s => s.SplitMode = "row"),
            ("AutoFit", s => s.AutoFit = false),
            ("FlashAttention", s => s.FlashAttention = false),
            ("KvUnified", s => s.KvUnified = false),
            ("KvUnifiedPerSlotContext", s => s.KvUnifiedPerSlotContext = null),
            ("KCacheQuantization", s => s.KCacheQuantization = "f16"),
            ("VCacheQuantization", s => s.VCacheQuantization = "f16"),
            ("EnableVision", s => s.EnableVision = true),
            ("SelectedProjectorPath", s => s.SelectedProjectorPath = "/mnt/ai/Models/mmproj.gguf"),
            ("Monitoring.Mode", s => s.Monitoring.ApplyMode(MonitoringMode.Custom)),
            ("HardwareSamplingIntervalMs", s => s.Monitoring.HardwareSamplingIntervalMs = 2500),
            ("HardwareInventoryRefreshIntervalMs", s => s.Monitoring.HardwareInventoryRefreshIntervalMs = 30000),
            ("TelemetryDisplayRefreshIntervalMs", s => s.Monitoring.TelemetryDisplayRefreshIntervalMs = 500),
            ("EnableLiveLogViewer", s => s.Monitoring.EnableLiveLogViewer = false),
            ("ResetStatisticsOnModeChange", s => s.Monitoring.ResetStatisticsOnModeChange = false),
            ("GlobalMetricState", s => s.Monitoring.SetState(MonitoringMetric.GpuFan, MonitoringMetricState.Disabled)),
            ("GlobalSensorReliability", s => s.Monitoring.SetUnreliable(MonitoringMetric.CpuUtilization, true)),
            ("GpuMetricOverride", s => s.Monitoring.SetGpuState("GPU-uuid-1", MonitoringMetric.GpuTemperature, MonitoringMetricState.Disabled)),
            ("GpuSensorReliability", s => s.Monitoring.SetGpuUnreliable("GPU-uuid-1", MonitoringMetric.GpuFan, true)),
        ];

        foreach (var (name, mutate) in mutations)
        {
            var left = CreateSettings();
            var right = CreateSettings();
            mutate(right);

            var result = ConfigurationComparer.Compare(left, right);

            // Every mutation touches exactly one compared setting; monitoring
            // preset overrides are compared as effective values, so even the
            // preset-mode change yields a single differing row.
            Assert.Equal(1, result.TotalDifferences);
        }
    }

    // ------------------------------------------------------------------
    // Credential exclusion.
    // ------------------------------------------------------------------

    [Fact]
    public void ConfigurationsDifferingOnlyInApiKeyCompareAsIdentical()
    {
        var left = CreateSettings();
        var right = CreateSettings();
        right.ApiKey = "an-entirely-different-key";

        var result = ConfigurationComparer.Compare(left, right);

        Assert.Equal(0, result.TotalDifferences);
    }

    [Fact]
    public void ComparisonNeverExposesCredentialValues()
    {
        var left = CreateSettings();
        var right = CreateSettings();
        right.ApiKey = Credential;
        left.ApiKey = "another-secret";

        var result = ConfigurationComparer.Compare(left, right);

        // No row label, value or group title may contain either credential.
        foreach (var group in result.Groups)
        {
            Assert.DoesNotContain(Credential, group.Title, StringComparison.Ordinal);
            foreach (var row in group.Rows)
            {
                Assert.DoesNotContain(Credential, row.Setting, StringComparison.Ordinal);
                Assert.DoesNotContain(Credential, ConfigurationComparisonDisplay.FormatValue(row.LeftValue), StringComparison.Ordinal);
                Assert.DoesNotContain(Credential, ConfigurationComparisonDisplay.FormatValue(row.RightValue), StringComparison.Ordinal);
            }
        }

        Assert.DoesNotContain("ApiKey", Rows(result).Select(row => row.Setting).ToList());
    }

    // ------------------------------------------------------------------
    // Comparison semantics.
    // ------------------------------------------------------------------

    [Fact]
    public void ComparisonAgainstUnsavedCurrentWorkingSettings()
    {
        // A profile captured from an older configuration; the live settings
        // have unsaved changes that were never persisted anywhere.
        var saved = CreateSettings();
        var profile = ConfigurationProfileOperations.CreateProfile("Saved", saved);

        var live = CreateSettings();
        live.ContextSize = 1234;
        live.KvUnified = false;

        var result = ConfigurationComparer.Compare(profile.Snapshot, live);

        Assert.Equal(2, result.TotalDifferences);
        Assert.Contains(Rows(result), row => row.IsDifferent && row.Setting == "Context length (tokens)");
        Assert.Contains(Rows(result), row => row.IsDifferent && row.Setting == "Unified KV cache");
    }

    [Fact]
    public void TypedValuesUseReadableDisplayFormatting()
    {
        Assert.Equal("On", ConfigurationComparisonDisplay.FormatValue(true));
        Assert.Equal("Off", ConfigurationComparisonDisplay.FormatValue(false));
        Assert.Equal("98,304", ConfigurationComparisonDisplay.FormatValue(98304));
        Assert.Equal("0", ConfigurationComparisonDisplay.FormatValue(0));
        Assert.Equal(ConfigurationComparisonDisplay.UnsetValueLabel, ConfigurationComparisonDisplay.FormatValue(null));
        Assert.Equal("a, b", ConfigurationComparisonDisplay.FormatValue(new List<string> { "a", "b" }));
        Assert.Equal(ConfigurationComparisonDisplay.EmptyCollectionLabel, ConfigurationComparisonDisplay.FormatValue(new List<string>()));
        Assert.Equal("Standard", ConfigurationComparisonDisplay.FormatValue(MonitoringMode.Standard));
        Assert.Equal("Off", ConfigurationComparisonDisplay.FormatValue(new MonitoringMetricComparison(MonitoringMetricState.Disabled, StateIsExplicit: true, Unreliable: false)));
        Assert.Equal("Off (inherited) · unreliable", ConfigurationComparisonDisplay.FormatValue(new MonitoringMetricComparison(MonitoringMetricState.Disabled, StateIsExplicit: false, Unreliable: true)));
    }

    [Fact]
    public void NullableAndBooleanValuesPreserveUnsetMeaning()
    {
        var left = CreateSettings();
        var right = CreateSettings();
        right.KvUnifiedPerSlotContext = null; // left has a value

        var result = ConfigurationComparer.Compare(left, right);

        var row = Assert.Single(Rows(result), row => row.IsDifferent);
        Assert.Equal("Per-slot context limit (tokens)", row.Setting);
        Assert.Equal(65536, row.LeftValue);
        Assert.Null(row.RightValue);
        Assert.Equal("Not set", ConfigurationComparisonDisplay.FormatValue(row.RightValue));
    }

    [Fact]
    public void ListOrderIsSignificant()
    {
        var left = CreateSettings();
        left.GpuDevices = ["CUDA0", "CUDA1"];
        var right = CreateSettings();
        right.GpuDevices = ["CUDA1", "CUDA0"];

        var result = ConfigurationComparer.Compare(left, right);

        var row = Assert.Single(Rows(result), row => row.Setting == "GPU devices");
        Assert.True(row.IsDifferent);
    }

    [Fact]
    public void ModelAndBackendPathsAreCaseSensitive()
    {
        var left = CreateSettings();
        var right = CreateSettings();
        right.SelectedModelPath = "/mnt/ai/models/qwen.gguf";
        right.LlamaServerPath = "/opt/LLAMA.CPP/llama-server";

        var result = ConfigurationComparer.Compare(left, right);

        Assert.Equal(2, result.TotalDifferences);
        Assert.Contains(Rows(result), row => row.IsDifferent && row.Setting == "Selected model path");
        Assert.Contains(Rows(result), row => row.IsDifferent && row.Setting == "llama-server executable");
    }

    [Fact]
    public void DictionaryInsertionOrderDoesNotAffectComparison()
    {
        var left = new InferenceServerSettings();
        left.Monitoring.SetGpuState("GPU-uuid-1", MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);
        left.Monitoring.SetGpuState("GPU-uuid-2", MonitoringMetric.GpuMemory, MonitoringMetricState.Disabled);
        left.Monitoring.SetState(MonitoringMetric.GpuPower, MonitoringMetricState.Disabled);

        var right = new InferenceServerSettings();
        right.Monitoring.SetGpuState("GPU-uuid-2", MonitoringMetric.GpuMemory, MonitoringMetricState.Disabled);
        right.Monitoring.SetGpuState("GPU-uuid-1", MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);
        right.Monitoring.SetState(MonitoringMetric.GpuPower, MonitoringMetricState.Disabled);

        var result = ConfigurationComparer.Compare(left, right);

        Assert.Equal(0, result.TotalDifferences);
    }

    [Fact]
    public void LegacyHiddenIsEquivalentToDisabled()
    {
        var left = new InferenceServerSettings();
        left.Monitoring.SetState(MonitoringMetric.GpuFan, MonitoringMetricState.Hidden);
        left.Monitoring.SetGpuState("GPU-uuid-1", MonitoringMetric.GpuFan, MonitoringMetricState.Hidden);

        var right = new InferenceServerSettings();
        right.Monitoring.SetState(MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);
        right.Monitoring.SetGpuState("GPU-uuid-1", MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);

        var result = ConfigurationComparer.Compare(left, right);

        Assert.Equal(0, result.TotalDifferences);
    }

    [Fact]
    public void PerGpuPreferencesMatchByIdentityNotDisplayName()
    {
        // Two GPUs with the same display name but different stable identities
        // get independent preferences; only the configured GPU differs.
        var left = new InferenceServerSettings();
        left.Monitoring.SetGpuState("GPU-uuid-aaa", MonitoringMetric.GpuTemperature, MonitoringMetricState.Disabled);

        var right = new InferenceServerSettings();
        right.Monitoring.SetGpuState("GPU-uuid-bbb", MonitoringMetric.GpuTemperature, MonitoringMetricState.Disabled);

        var result = ConfigurationComparer.Compare(left, right);

        // Every known per-GPU metric is compared for each GPU identity present
        // on either side, matched by stable identity key rather than display
        // name. Only the explicitly configured GPU temperature differs.
        var gpuRows = Rows(result)
            .Where(row => row.Setting.Contains("GPU-uuid", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(2 * MonitoringSettings.GpuMetrics.Count, gpuRows.Count);

        var differingRows = gpuRows.Where(row => row.IsDifferent).ToList();
        Assert.Equal(2, differingRows.Count);
        Assert.All(differingRows, row => row.Setting.Contains("GPU temperature", StringComparison.Ordinal));
        Assert.Equal(result.TotalDifferences, differingRows.Count);
    }

    [Fact]
    public void ReliabilityOnlyEntriesInheritTheGlobalPreference()
    {
        var left = new InferenceServerSettings();
        left.Monitoring.SetGpuUnreliable("GPU-uuid-1", MonitoringMetric.GpuFan, true); // state stays null

        var right = new InferenceServerSettings();

        var result = ConfigurationComparer.Compare(left, right);

        // Exactly the flagged metric row differs: the effective state is still
        // inherited (On) on both sides; only the reliability flag differs.
        Assert.Equal(1, result.TotalDifferences);
        var row = Assert.Single(Rows(result), row => row.IsDifferent);
        Assert.Contains("GPU fan", row.Setting, StringComparison.Ordinal);
        var leftState = (MonitoringMetricComparison)row.LeftValue!;
        var rightState = (MonitoringMetricComparison)row.RightValue!;
        Assert.Equal(MonitoringMetricState.Displayed, leftState.State);
        Assert.False(leftState.StateIsExplicit);
        Assert.True(leftState.Unreliable);
        Assert.False(rightState.Unreliable);

        // Changing the global preference changes the inherited per-GPU state.
        left.Monitoring.SetState(MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);
        var updated = ConfigurationComparer.Compare(left, right);
        Assert.Equal(2, updated.TotalDifferences); // global row + inherited per-GPU row
    }

    [Fact]
    public void ProtectedBaselineSnapshotComparesNormally()
    {
        var settings = CreateSettings();
        var baseline = ConfigurationProfileOperations.CreateProfile(
            ProfilesViewModel.ProtectedBaselineName, settings, isProtectedBaseline: true);

        // A baseline compared with itself has no differences, and comparing a
        // modified copy against it reports exactly the modified settings.
        Assert.Equal(0, ConfigurationComparer.Compare(baseline.Snapshot, baseline.Snapshot).TotalDifferences);

        settings.ContextSize = 8192;
        var experiment = ConfigurationProfileOperations.CreateProfile("Experiment", settings);
        var result = ConfigurationComparer.Compare(baseline.Snapshot, experiment.Snapshot);
        Assert.Equal(1, result.TotalDifferences);
    }

    [Fact]
    public void ComparisonNeverMutatesEitherSource()
    {
        var left = CreateSettings();
        var right = CreateSettings();
        right.ContextSize = 4096;
        right.Monitoring.SetGpuState("GPU-uuid-1", MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);
        right.Monitoring.SetUnreliable(MonitoringMetric.GpuTemperature, true);

        var leftBefore = JsonSerializer.Serialize(left);
        var rightBefore = JsonSerializer.Serialize(right);

        ConfigurationComparer.Compare(left, right);
        ConfigurationComparer.Compare(right, left); // both orientations

        Assert.Equal(leftBefore, JsonSerializer.Serialize(left));
        Assert.Equal(rightBefore, JsonSerializer.Serialize(right));
    }

    [Fact]
    public void MissingSnapshotsAreHandledSafely()
    {
        var settings = CreateSettings();

        var leftMissing = ConfigurationComparer.Compare(null, settings);
        Assert.False(leftMissing.IsComplete);
        Assert.Equal(ConfigurationComparer.SnapshotUnavailableMessage, leftMissing.LeftMessage);
        Assert.Null(leftMissing.RightMessage);
        Assert.Equal(0, leftMissing.TotalDifferences);
        Assert.Empty(leftMissing.Groups);

        var rightMissing = ConfigurationComparer.Compare(settings, null);
        Assert.False(rightMissing.IsComplete);
        Assert.Null(rightMissing.LeftMessage);
        Assert.Equal(ConfigurationComparer.SnapshotUnavailableMessage, rightMissing.RightMessage);
        Assert.Equal(0, rightMissing.TotalDifferences);

        var bothMissing = ConfigurationComparer.Compare(null, null);
        Assert.False(bothMissing.IsComplete);
        Assert.Equal(0, bothMissing.TotalDifferences);
    }

    // ------------------------------------------------------------------
    // Presentation-layer behaviour: filtering and refresh semantics.
    // ------------------------------------------------------------------

    [Fact]
    public void ShowDifferencesOnlyFilteringKeepsOnlyDifferingRowsAndGroups()
    {
        var left = CreateSettings();
        var right = CreateSettings();
        right.ContextSize = 4096;
        right.KvUnified = false;

        var result = ConfigurationComparer.Compare(left, right);

        var all = ConfigurationComparisonDisplay.Filter(result.Groups, differencesOnly: false);
        Assert.Equal(result.TotalDifferences, all.SelectMany(g => g.Rows).Count(row => row.IsDifferent));

        var filtered = ConfigurationComparisonDisplay.Filter(result.Groups, differencesOnly: true);
        Assert.All(filtered, group => Assert.NotEmpty(group.Rows));
        Assert.All(filtered.SelectMany(group => group.Rows), row => Assert.True(row.IsDifferent));
        Assert.DoesNotContain(filtered, group => group.Title == "Network");
        Assert.Contains(filtered, group => group.Title == "Inference");

        // The original result is never mutated by filtering.
        Assert.Contains(result.Groups, group => group.Rows.Any(row => !row.IsDifferent));
    }

    [Fact]
    public void ComparingDifferentSelectionsRefreshesToDifferentTotals()
    {
        var settings = CreateSettings();
        var other = CreateSettings();
        other.ContextSize = 4096;
        other.KCacheQuantization = "f16";

        // The same configuration always compares as identical, including
        // against a fresh profile snapshot of itself.
        Assert.Equal(0, ConfigurationComparer.Compare(settings, settings).TotalDifferences);
        var profileSnapshot = ConfigurationProfileOperations.CreateProfile("x", settings).Snapshot;
        Assert.Equal(0, ConfigurationComparer.Compare(settings, profileSnapshot).TotalDifferences);
        Assert.Equal(0, ConfigurationComparer.Compare(other, other).TotalDifferences);

        // Switching the right-hand selection to a genuinely different
        // configuration refreshes the totals immediately.
        Assert.Equal(2, ConfigurationComparer.Compare(settings, other).TotalDifferences);
        Assert.Equal(2, ConfigurationComparer.Compare(other, settings).TotalDifferences);
    }

    // ------------------------------------------------------------------
    // 9d.1: invalid nested monitoring entries, global default equivalence
    // and selector identity semantics.
    // ------------------------------------------------------------------

    [Fact]
    public void NullGlobalMetricPreferenceEntryMarksAffectedSideUnavailable()
    {
        // The exact fixture Atlas reproduced: {"Monitoring":{"MetricPreferences":{"GpuFan":null}}}
        var invalid = JsonSerializer.Deserialize<InferenceServerSettings>(
            """{"Monitoring":{"MetricPreferences":{"GpuFan":null}}}""");

        var result = ConfigurationComparer.Compare(new InferenceServerSettings(), invalid);
        Assert.False(result.IsComplete);
        Assert.Null(result.LeftMessage);
        Assert.Equal(ConfigurationComparer.InvalidMonitoringMessage, result.RightMessage);
        Assert.Empty(result.Groups);

        // The same entry injected directly into an in-memory configuration,
        // on the left side this time.
        var live = CreateSettings();
        live.Monitoring.MetricPreferences[MonitoringMetric.GpuFan] = null!;
        var flipped = ConfigurationComparer.Compare(live, CreateSettings());
        Assert.False(flipped.IsComplete);
        Assert.Equal(ConfigurationComparer.InvalidMonitoringMessage, flipped.LeftMessage);
        Assert.Null(flipped.RightMessage);
    }

    [Fact]
    public void NullPerGpuEntriesMarkAffectedSideUnavailable()
    {
        // A null per-GPU overrides dictionary: {"Monitoring":{"GpuMetricPreferences":{"GPU-A":null}}}
        var invalid = JsonSerializer.Deserialize<InferenceServerSettings>(
            """{"Monitoring":{"GpuMetricPreferences":{"GPU-A":null}}}""");

        var result = ConfigurationComparer.Compare(new InferenceServerSettings(), invalid);
        Assert.False(result.IsComplete);
        Assert.Equal(ConfigurationComparer.InvalidMonitoringMessage, result.RightMessage);
        Assert.Empty(result.Groups);

        // A null individual per-GPU preference entry is equally invalid.
        var live = CreateSettings();
        live.Monitoring.SetGpuState("GPU-A", MonitoringMetric.GpuTemperature, MonitoringMetricState.Disabled);
        live.Monitoring.GpuMetricPreferences["GPU-A"][MonitoringMetric.GpuTemperature] = null!;
        var flipped = ConfigurationComparer.Compare(live, CreateSettings());
        Assert.False(flipped.IsComplete);
        Assert.Equal(ConfigurationComparer.InvalidMonitoringMessage, flipped.LeftMessage);

        // Both sides invalid: both messages are reported, never silently merged.
        var other = CreateSettings();
        other.Monitoring.MetricPreferences[MonitoringMetric.GpuFan] = null!;
        var both = ConfigurationComparer.Compare(live, other);
        Assert.False(both.IsComplete);
        Assert.Equal(ConfigurationComparer.InvalidMonitoringMessage, both.LeftMessage);
        Assert.Equal(ConfigurationComparer.InvalidMonitoringMessage, both.RightMessage);
        Assert.Empty(both.Groups);
    }

    [Fact]
    public void GlobalDefaultEquivalenceWithExplicitDisplayedReportsNoDifferences()
    {
        var left = CreateSettings(); // default: GpuFan effectively displayed
        var right = CreateSettings();
        right.Monitoring.SetState(MonitoringMetric.GpuFan, MonitoringMetricState.Displayed);

        var result = ConfigurationComparer.Compare(left, right);
        Assert.Equal(0, result.TotalDifferences);

        // The normalised global row is not labelled inherited.
        var row = Assert.Single(Rows(result), row => row.Setting == "GPU fan");
        Assert.Equal("On", ConfigurationComparisonDisplay.FormatValue(row.LeftValue));
        Assert.False(row.IsDifferent);
    }

    [Fact]
    public void SelectorSourcesDistinguishLiveSettingsFromSameNamedProfile()
    {
        var live = CreateSettings();
        var namesake = ConfigurationProfileOperations.CreateProfile(
            ConfigurationComparisonDisplay.CurrentSettingsLabel, live);
        var profiles = new List<ConfigurationProfile> { namesake };

        var sources = ConfigurationComparisonDisplay.BuildSources(profiles, live);
        Assert.Equal(2, sources.Count);

        // The live source is a distinct identity even though a saved profile
        // shares its exact label.
        Assert.True(sources[0].IsCurrentSettings);
        Assert.False(sources[1].IsCurrentSettings);
        Assert.Equal(namesake, sources[1].Profile);

        // Initial selection follows profile identity, not the shared name.
        Assert.Equal(1, ConfigurationComparisonDisplay.SelectInitialLeftIndex(sources, namesake));
        Assert.Equal(0, ConfigurationComparisonDisplay.SelectInitialRightIndex(sources));
    }

    [Fact]
    public void InitialLeftSelectionFallsBackToProtectedBaseline()
    {
        var live = CreateSettings();
        var profiles = new List<ConfigurationProfile>
        {
            ConfigurationProfileOperations.CreateProfile("Experiment", live),
            ConfigurationProfileOperations.CreateProfile(
                ProfilesViewModel.ProtectedBaselineName, live, isProtectedBaseline: true),
        };
        var sources = ConfigurationComparisonDisplay.BuildSources(profiles, live);

        // No selection in Manage profiles: the protected baseline is preferred.
        Assert.Equal(2, ConfigurationComparisonDisplay.SelectInitialLeftIndex(sources, null));

        // A real selection wins over the baseline fallback, matched by identity.
        Assert.Equal(1, ConfigurationComparisonDisplay.SelectInitialLeftIndex(sources, profiles[0]));

        // Without any baseline the live source is used.
        var noBaseline = ConfigurationComparisonDisplay.BuildSources([profiles[0]], live);
        Assert.Equal(0, ConfigurationComparisonDisplay.SelectInitialLeftIndex(noBaseline, null));
    }
}