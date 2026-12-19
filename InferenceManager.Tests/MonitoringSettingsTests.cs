using System.Text.Json;
using InferenceManager.Core;
using InferenceManager.UI;
using InferenceManager.UI.ViewModels;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Regression tests for the monitoring settings model itself: default settings
/// and backward compatibility, persistence, Standard/Performance/Custom modes,
/// independent per-GPU configuration, legacy Hidden compatibility,
/// sampling interval rules and unreliable sensor marking.
/// </summary>
public sealed class MonitoringSettingsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "InferenceManagerMonitoring-" + Guid.NewGuid().ToString("N"));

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

    // ---- Defaults and backward compatibility ----

    [Fact]
    public void DefaultSettingsDisplayAndCollectEveryMetric()
    {
        var settings = new MonitoringSettings();

        Assert.Equal(MonitoringMode.Standard, settings.Mode);
        Assert.Equal(MonitoringSettings.DefaultHardwareSamplingIntervalMs, settings.HardwareSamplingIntervalMs);
        Assert.Equal(MonitoringSettings.DefaultTelemetryDisplayRefreshIntervalMs, settings.TelemetryDisplayRefreshIntervalMs);
        Assert.True(settings.EnableLiveLogViewer);

        foreach (var metric in MonitoringSettings.AllMetrics)
        {
            Assert.Equal(MonitoringMetricState.Displayed, settings.GetState(metric));
            Assert.True(settings.IsCollecting(metric));
            Assert.True(settings.IsDisplayed(metric));
        }

        Assert.True(settings.IsGpuSourceNeeded);
        Assert.True(settings.IsAnyTelemetryCollecting);
    }

    [Fact]
    public void LegacySettingsFileWithoutMonitoringSectionLoadsStandardDefaults()
    {
        // Simulates a configuration file written by an older version of the
        // application: it contains no Monitoring member at all.
        const string legacyJson = """{"ApiPort":4321,"SelectedModelPath":"/models/model.gguf"}""";

        var settings = JsonSerializer.Deserialize<InferenceServerSettings>(legacyJson);

        Assert.NotNull(settings);
        Assert.NotNull(settings!.Monitoring);
        Assert.Equal(4321, settings.ApiPort);
        Assert.Equal(MonitoringMode.Standard, settings.Monitoring.Mode);
        Assert.Equal(MonitoringSettings.DefaultHardwareSamplingIntervalMs, settings.Monitoring.HardwareSamplingIntervalMs);
        Assert.True(settings.Monitoring.EnableLiveLogViewer);
        foreach (var metric in MonitoringSettings.AllMetrics)
        {
            Assert.Equal(MonitoringMetricState.Displayed, settings.Monitoring.GetState(metric));
        }
    }

    [Fact]
    public void MonitoringPreferencesSurviveSettingsRoundTrip()
    {
        var store = new SettingsStore(_directory);
        var settings = new InferenceServerSettings
        {
            ApiPort = 1234,
            SelectedModelPath = "/models/model.gguf",
            ApiKey = "secret",
        };

        settings.Monitoring.ApplyMode(MonitoringMode.Performance);
        // Simulates a settings file written by an older version: Hidden is the
        // legacy off state and must read back as off without being rewritten.
        settings.Monitoring.SetState(MonitoringMetric.CpuUtilization, MonitoringMetricState.Hidden);
        settings.Monitoring.SetGpuState("0000:01:00.0", MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);
        settings.Monitoring.SetGpuUnreliable("0000:01:00.0", MonitoringMetric.GpuFan, true);
        settings.Monitoring.HardwareSamplingIntervalMs = 5000;
        settings.Monitoring.TelemetryDisplayRefreshIntervalMs = 250;

        store.Save(settings);
        var loaded = new SettingsStore(_directory).Load();

        // Unrelated inference configuration is untouched.
        Assert.Equal(1234, loaded.ApiPort);
        Assert.Equal("/models/model.gguf", loaded.SelectedModelPath);
        Assert.Equal("secret", loaded.ApiKey);

        var monitoring = loaded.Monitoring;
        Assert.Equal(MonitoringMode.Performance, monitoring.Mode);
        // The legacy Hidden value loads and behaves exactly like Disabled (off).
        Assert.Equal(MonitoringMetricState.Disabled, monitoring.GetState(MonitoringMetric.CpuUtilization));
        Assert.False(monitoring.IsCollecting(MonitoringMetric.CpuUtilization));
        Assert.False(monitoring.IsDisplayed(MonitoringMetric.CpuUtilization));
        Assert.Equal(MonitoringMetricState.Disabled, monitoring.GetGpuState("0000:01:00.0", MonitoringMetric.GpuFan));
        Assert.True(monitoring.IsGpuMetricUnreliable("0000:01:00.0", MonitoringMetric.GpuFan));
        Assert.Equal(5000, monitoring.HardwareSamplingIntervalMs);
        Assert.Equal(250, monitoring.TelemetryDisplayRefreshIntervalMs);

        // Performance mode disabled the nonessential metrics...
        Assert.Equal(MonitoringMetricState.Disabled, monitoring.GetState(MonitoringMetric.GpuPower));
        Assert.Equal(MonitoringMetricState.Disabled, monitoring.GetState(MonitoringMetric.PrefixCache));
        // ...while essential ones remained visible.
        Assert.True(monitoring.IsDisplayed(MonitoringMetric.GpuUtilization));
        Assert.True(monitoring.IsDisplayed(MonitoringMetric.GenerationThroughput));
    }

    // ---- Monitoring modes ----

    [Fact]
    public void PerformanceModeDisablesNonEssentialMetricsAndKeepsEssentialOnes()
    {
        var settings = new MonitoringSettings();

        settings.ApplyMode(MonitoringMode.Performance);

        Assert.Equal(MonitoringMode.Performance, settings.Mode);
        Assert.False(settings.EnableLiveLogViewer);
        Assert.False(settings.IsCollecting(MonitoringMetric.GpuTemperature));
        Assert.False(settings.IsCollecting(MonitoringMetric.GpuPower));
        Assert.False(settings.IsCollecting(MonitoringMetric.GpuFan));
        Assert.False(settings.IsCollecting(MonitoringMetric.PrefixCache));
        Assert.False(settings.IsCollecting(MonitoringMetric.Truncation));

        // Essential monitoring continues.
        Assert.True(settings.IsCollecting(MonitoringMetric.CpuUtilization));
        Assert.True(settings.IsCollecting(MonitoringMetric.SystemMemory));
        Assert.True(settings.IsCollecting(MonitoringMetric.GpuUtilization));
        Assert.True(settings.IsCollecting(MonitoringMetric.GpuMemory));
        Assert.True(settings.IsCollecting(MonitoringMetric.GenerationThroughput));
        Assert.True(settings.IsCollecting(MonitoringMetric.PromptProcessingThroughput));
        Assert.True(settings.IsCollecting(MonitoringMetric.ContextUtilization));
        Assert.True(settings.IsCollecting(MonitoringMetric.SlotActivity));
    }

    [Fact]
    public void StandardModeRestoresFullMonitoring()
    {
        var settings = new MonitoringSettings();
        settings.ApplyMode(MonitoringMode.Performance);
        settings.HardwareSamplingIntervalMs = 7500;

        settings.ApplyMode(MonitoringMode.Standard);

        Assert.Equal(MonitoringMode.Standard, settings.Mode);
        Assert.True(settings.EnableLiveLogViewer);
        Assert.Equal(MonitoringSettings.DefaultHardwareSamplingIntervalMs, settings.HardwareSamplingIntervalMs);
        foreach (var metric in MonitoringSettings.AllMetrics)
        {
            Assert.Equal(MonitoringMetricState.Displayed, settings.GetState(metric));
        }
    }

    [Fact]
    public void CustomModeKeepsIndividualPreferences()
    {
        var settings = new MonitoringSettings();
        settings.SetState(MonitoringMetric.GpuFan, MonitoringMetricState.Hidden); // legacy off state
        settings.SetState(MonitoringMetric.CpuUtilization, MonitoringMetricState.Disabled);
        settings.EnableLiveLogViewer = false;

        settings.ApplyMode(MonitoringMode.Custom);

        Assert.Equal(MonitoringMode.Custom, settings.Mode);
        Assert.Equal(MonitoringMetricState.Disabled, settings.GetState(MonitoringMetric.GpuFan));
        Assert.Equal(MonitoringMetricState.Disabled, settings.GetState(MonitoringMetric.CpuUtilization));
        Assert.False(settings.EnableLiveLogViewer);
    }

    // ---- On/off switches and legacy compatibility ----

    [Fact]
    public void LegacyHiddenStateBehavesLikeDisabled()
    {
        var settings = new MonitoringSettings();

        settings.SetState(MonitoringMetric.GpuUtilization, MonitoringMetricState.Hidden);
        settings.SetState(MonitoringMetric.GpuMemory, MonitoringMetricState.Disabled);

        // Both legacy Hidden and Disabled mean off: neither displayed nor collected.
        Assert.False(settings.IsDisplayed(MonitoringMetric.GpuUtilization));
        Assert.False(settings.IsCollecting(MonitoringMetric.GpuUtilization));
        Assert.False(settings.IsDisplayed(MonitoringMetric.GpuMemory));
        Assert.False(settings.IsCollecting(MonitoringMetric.GpuMemory));

        // Switching the legacy Hidden metric back on restores display and collection.
        settings.SetState(MonitoringMetric.GpuUtilization, MonitoringMetricState.Displayed);
        Assert.True(settings.IsDisplayed(MonitoringMetric.GpuUtilization));
        Assert.True(settings.IsCollecting(MonitoringMetric.GpuUtilization));
    }

    [Fact]
    public void LegacyHiddenPreferenceInSavedSettingsLoadsAsOff()
    {
        // A settings file written by an older version: state 1 is the legacy
        // Hidden value. It must load without error and behave as off; the
        // numeric enum values are never renumbered.
        const string legacyJson = """{"Monitoring":{"MetricPreferences":{"4":{"State":1},"2":{"State":2}}}}""";

        var settings = JsonSerializer.Deserialize<InferenceServerSettings>(legacyJson);

        Assert.NotNull(settings);
        Assert.False(settings!.Monitoring.IsDisplayed(MonitoringMetric.GpuTemperature));
        Assert.False(settings.Monitoring.IsCollecting(MonitoringMetric.GpuTemperature));
        Assert.False(settings.Monitoring.IsDisplayed(MonitoringMetric.GpuUtilization));
        Assert.False(settings.Monitoring.IsCollecting(MonitoringMetric.GpuUtilization));
        // Metrics absent from the file default to on.
        Assert.True(settings.Monitoring.IsDisplayed(MonitoringMetric.CpuUtilization));
    }

    [Fact]
    public void UnreliablePreferenceSurvivesSwitchingOffAndOn()
    {
        var settings = new MonitoringSettings();

        settings.SetUnreliable(MonitoringMetric.GpuFan, true);
        Assert.True(settings.IsUnreliable(MonitoringMetric.GpuFan));

        settings.SetState(MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);
        Assert.True(settings.IsUnreliable(MonitoringMetric.GpuFan));

        settings.SetState(MonitoringMetric.GpuFan, MonitoringMetricState.Displayed);
        Assert.True(settings.IsUnreliable(MonitoringMetric.GpuFan));
        Assert.True(settings.IsDisplayed(MonitoringMetric.GpuFan));
    }

    [Fact]
    public void GpuUnreliableFlagNeverEnablesAnOffMetric()
    {
        // Global off (both Disabled and legacy Hidden), no per-GPU override:
        // marking a sensor unreliable must not independently enable monitoring.
        var settings = new MonitoringSettings();
        foreach (var metric in MonitoringSettings.GpuMetrics)
        {
            settings.SetState(metric, metric == MonitoringMetric.GpuTemperature
                ? MonitoringMetricState.Hidden   // legacy off state
                : MonitoringMetricState.Disabled);
        }
        Assert.False(settings.IsGpuSourceNeeded);

        settings.SetGpuUnreliable("0000:01:00.0", MonitoringMetric.GpuFan, true);
        Assert.True(settings.IsGpuMetricUnreliable("0000:01:00.0", MonitoringMetric.GpuFan));
        Assert.Equal(MonitoringMetricState.Disabled, settings.GetGpuState("0000:01:00.0", MonitoringMetric.GpuFan));
        Assert.Equal(MonitoringMetricState.Disabled, settings.GetGpuState("0000:01:00.0", MonitoringMetric.GpuTemperature));

        // The reliability change alone must not reactivate the shared GPU source.
        Assert.False(settings.IsGpuSourceNeeded);

        // No unintended permanent override: later global changes still take effect.
        settings.SetState(MonitoringMetric.GpuFan, MonitoringMetricState.Displayed);
        Assert.True(settings.IsDisplayed(MonitoringMetric.GpuFan));
        Assert.True(settings.IsGpuSourceNeeded);
        settings.SetState(MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);
        Assert.False(settings.IsGpuSourceNeeded);
    }

    [Fact]
    public void ReliabilityOnlyPerGpuPreferenceOmitsStateFromSavedSettings()
    {
        // A reliability-only preference must serialize without a State member
        // (never an explicit null): the previous assembly cannot deserialize
        // "State": null and would fall back to default settings.
        var settings = new InferenceServerSettings();
        settings.Monitoring.SetGpuUnreliable("0000:01:00.0", MonitoringMetric.GpuFan, true);

        var store = new SettingsStore(_directory);
        store.Save(settings);

        using var document = JsonDocument.Parse(File.ReadAllText(store.FilePath));
        // Enum dictionary keys serialize as their names ("GpuFan").
        var overrides = document.RootElement
            .GetProperty("Monitoring").GetProperty("GpuMetricPreferences")
            .GetProperty("0000:01:00.0").GetProperty("GpuFan");
        Assert.False(overrides.TryGetProperty("State", out _), "A reliability-only preference must omit the State property.");
        Assert.True(overrides.GetProperty("Unreliable").GetBoolean());

        var loaded = new SettingsStore(_directory).Load();
        Assert.True(loaded.Monitoring.IsGpuMetricUnreliable("0000:01:00.0", MonitoringMetric.GpuFan));
        // Absent State inherits the global preference (default: on).
        Assert.Equal(MonitoringMetricState.Displayed, loaded.Monitoring.GetGpuState("0000:01:00.0", MonitoringMetric.GpuFan));
    }

    [Fact]
    public void ReliabilityOnlyPerGpuPreferenceOmitsStateFromSavedProfiles()
    {
        var settings = new InferenceServerSettings();
        settings.Monitoring.SetGpuUnreliable("0000:01:00.0", MonitoringMetric.GpuFan, true);
        var profile = new ConfigurationProfile { Name = "Reliability-only", Snapshot = settings };

        var store = new ConfigurationProfileStore(_directory);
        store.SaveAll([profile]);

        Assert.DoesNotContain("\"State\"", File.ReadAllText(store.FilePath));

        var reloaded = Assert.Single(store.Load());
        Assert.NotNull(reloaded.Snapshot);
        Assert.True(reloaded.Snapshot!.Monitoring.IsGpuMetricUnreliable("0000:01:00.0", MonitoringMetric.GpuFan));

        var live = new InferenceServerSettings();
        ConfigurationProfileOperations.ApplyToLiveSettings(reloaded.Snapshot, live);
        Assert.True(live.Monitoring.IsGpuMetricUnreliable("0000:01:00.0", MonitoringMetric.GpuFan));
        // Inherited state: the metric follows the global preference (default on).
        Assert.True(live.Monitoring.IsDisplayed(MonitoringMetric.GpuFan));
    }

    [Fact]
    public void ExplicitMetricStatesRoundTripThroughSavedSettings()
    {
        // Explicit Displayed (enum 0), Disabled (2) and legacy Hidden (1) must
        // all be serialized as numeric values and survive the round trip.
        var settings = new InferenceServerSettings();
        settings.Monitoring.SetState(MonitoringMetric.GpuFan, MonitoringMetricState.Displayed);
        settings.Monitoring.SetState(MonitoringMetric.GpuPower, MonitoringMetricState.Disabled);
        settings.Monitoring.SetState(MonitoringMetric.GpuTemperature, MonitoringMetricState.Hidden);
        settings.Monitoring.SetGpuState("0000:01:00.0", MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);

        var store = new SettingsStore(_directory);
        store.Save(settings);
        var json = File.ReadAllText(store.FilePath);
        Assert.Contains("\"State\": 0", json); // Displayed is written, never omitted
        Assert.Contains("\"State\": 2", json);
        Assert.Contains("\"State\": 1", json); // legacy Hidden keeps its numeric value

        var loaded = new SettingsStore(_directory).Load();
        Assert.True(loaded.Monitoring.IsDisplayed(MonitoringMetric.GpuFan));
        Assert.Equal(MonitoringMetricState.Disabled, loaded.Monitoring.GetState(MonitoringMetric.GpuPower));
        Assert.False(loaded.Monitoring.IsDisplayed(MonitoringMetric.GpuTemperature));
        Assert.Equal(MonitoringMetricState.Disabled, loaded.Monitoring.GetGpuState("0000:01:00.0", MonitoringMetric.GpuFan));
    }

    [Fact]
    public void RowModelEnabledReadsAndWritesUnderlyingSettings()
    {
        var settings = new MonitoringSettings();
        var row = new MonitoringMetricRowModel(
            "GPU fan",
            showUnreliable: true,
            () => settings.GetState(MonitoringMetric.GpuFan),
            state => settings.SetState(MonitoringMetric.GpuFan, state),
            () => settings.IsUnreliable(MonitoringMetric.GpuFan),
            unreliable => settings.SetUnreliable(MonitoringMetric.GpuFan, unreliable));

        Assert.True(row.Enabled); // default: on

        row.Enabled = false;
        Assert.False(settings.IsCollecting(MonitoringMetric.GpuFan));
        Assert.False(row.Enabled);

        row.Unreliable = true;
        Assert.True(row.Unreliable);
        Assert.False(row.Enabled); // reliability changes never re-enable the metric

        row.Enabled = true;
        Assert.True(settings.IsDisplayed(MonitoringMetric.GpuFan));
    }

    [Fact]
    public void ApplyingMonitoringProfileRefreshesConfigurationSwitchRows()
    {
        var services = new AppServices(new SettingsStore(_directory));
        var configuration = new ConfigurationViewModel(services);

        var fanRow = configuration.MonitoringHardwareRows.Single(r => r.DisplayName.Contains("fan"));
        Assert.True(fanRow.Enabled);

        // A profile snapshot with one metric switched off, applied to the live
        // settings: the Configuration page rows must refresh immediately.
        var snapshot = new InferenceServerSettings();
        snapshot.Monitoring.SetState(MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);
        ConfigurationProfileOperations.ApplyToLiveSettings(snapshot, services.Settings);

        Assert.False(fanRow.Enabled);
        Assert.False(services.Settings.Monitoring.IsCollecting(MonitoringMetric.GpuFan));

        // Toggling the switch still writes through to the shared settings.
        fanRow.Enabled = true;
        Assert.True(services.Settings.Monitoring.IsDisplayed(MonitoringMetric.GpuFan));
    }

    [Fact]
    public void ResetToDefaultsRestoresBaselineConfiguration()
    {
        var settings = new MonitoringSettings();
        settings.SetState(MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);
        settings.SetGpuState("0000:01:00.0", MonitoringMetric.GpuPower, MonitoringMetricState.Hidden);
        settings.HardwareSamplingIntervalMs = 7500;
        settings.EnableLiveLogViewer = false;

        settings.ResetToDefaults();

        Assert.Equal(MonitoringMode.Standard, settings.Mode);
        Assert.Equal(MonitoringSettings.DefaultHardwareSamplingIntervalMs, settings.HardwareSamplingIntervalMs);
        Assert.True(settings.EnableLiveLogViewer);
        foreach (var metric in MonitoringSettings.AllMetrics)
        {
            Assert.Equal(MonitoringMetricState.Displayed, settings.GetState(metric));
        }

        Assert.False(settings.GpuMetricPreferences.ContainsKey("0000:01:00.0"));
    }

    // ---- Per-GPU configuration ----

    [Fact]
    public void PerGpuPreferenceDoesNotAffectOtherGpusOrOtherMetrics()
    {
        // Real-world scenario: an RTX 3070 with spinning fans that always
        // reports 0 % fan speed must not affect the RTX 4070's fan monitoring
        // or any other metric of either card.
        var settings = new MonitoringSettings();
        const string rtx3070Key = "10de:2484";
        const string rtx4070Key = "10de:2786";

        settings.SetGpuState(rtx3070Key, MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);
        settings.SetGpuUnreliable(rtx3070Key, MonitoringMetric.GpuFan, true);

        Assert.Equal(MonitoringMetricState.Disabled, settings.GetGpuState(rtx3070Key, MonitoringMetric.GpuFan));
        Assert.True(settings.IsGpuMetricUnreliable(rtx3070Key, MonitoringMetric.GpuFan));
        // Other metrics of the same GPU and everything of the other GPU are untouched.
        Assert.Equal(MonitoringMetricState.Displayed, settings.GetGpuState(rtx3070Key, MonitoringMetric.GpuTemperature));
        Assert.Equal(MonitoringMetricState.Displayed, settings.GetGpuState(rtx4070Key, MonitoringMetric.GpuFan));
        Assert.Equal(MonitoringMetricState.Displayed, settings.GetGpuState(rtx4070Key, MonitoringMetric.GpuUtilization));
        // The global fan preference is unchanged.
        Assert.Equal(MonitoringMetricState.Displayed, settings.GetState(MonitoringMetric.GpuFan));
    }

    [Fact]
    public void StableKeyPrefersHardwareIdentifierAndFallsBackToIndex()
    {
        Assert.Equal("10de:2484", MonitoringSettings.StableKey("10de:2484", 0));
        Assert.Equal("10de:2484", MonitoringSettings.StableKey("  10de:2484  ", 1));
        Assert.Equal("index:2", MonitoringSettings.StableKey(null, 2));
        Assert.Equal("index:2", MonitoringSettings.StableKey("   ", 2));
    }

    [Fact]
    public void UnreliableFlagIsRejectedForNonSensorMetricsAndNonGpuMetrics()
    {
        var settings = new MonitoringSettings();

        settings.SetUnreliable(MonitoringMetric.GpuFan, true);
        Assert.True(settings.IsUnreliable(MonitoringMetric.GpuFan));

        // Telemetry metrics are derived, not sensors.
        Assert.Throws<ArgumentException>(() => settings.SetUnreliable(MonitoringMetric.GenerationThroughput, true));
        // Only GPU metrics may use the per-GPU unreliable API.
        Assert.Throws<ArgumentException>(() => settings.SetGpuUnreliable("10de:2484", MonitoringMetric.CpuUtilization, true));
        Assert.Throws<ArgumentException>(() => settings.SetGpuState("10de:2484", MonitoringMetric.PrefixCache, MonitoringMetricState.Disabled));
    }

    [Fact]
    public void MetricsChangedEventRaisedOnPreferenceChanges()
    {
        var settings = new MonitoringSettings();
        var changes = 0;
        settings.MetricsChanged += () => changes++;

        settings.SetState(MonitoringMetric.CpuUtilization, MonitoringMetricState.Disabled);
        settings.SetGpuState("10de:2484", MonitoringMetric.GpuFan, MonitoringMetricState.Hidden);
        settings.SetGpuUnreliable("10de:2484", MonitoringMetric.GpuFan, true);

        Assert.Equal(3, changes);
    }

    [Fact]
    public void SamplingIntervalsAreClampedToSafeMinimums()
    {
        var settings = new MonitoringSettings();

        settings.HardwareSamplingIntervalMs = 1;
        Assert.Equal(MonitoringSettings.MinimumHardwareSamplingIntervalMs, settings.HardwareSamplingIntervalMs);

        settings.TelemetryDisplayRefreshIntervalMs = -100;
        Assert.Equal(0, settings.TelemetryDisplayRefreshIntervalMs);
    }
}