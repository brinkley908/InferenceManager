using System.ComponentModel;
using System.Diagnostics;
using InferenceManager.Core;
using InferenceManager.UI.ViewModels;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Regression tests for persistent sensor reliability indicators (Tasks 9c.2 /
/// 9c.2c / 9c.2d). Every hardware sensor exposed in Configuration with an
/// "unreliable" checkbox must have a meaningful, consistent effect on the
/// Monitoring page: global CPU/system-memory flags affect the corresponding
/// readings, and GPU metrics use "global unreliable OR individual GPU
/// unreliable = display warning". All hardware sources are synthetic; nothing
/// is launched on the host and no real hardware is queried.
/// </summary>
public sealed class MonitoringSensorReliabilityTests
{
    private const string UnreliableSuffix = " (sensor unreliable)";

    private const string Gpu0Uuid = "GPU-3fb5-reliability-a";
    private const string Gpu1Uuid = "GPU-7c21-reliability-b";

    // ---- Task 9c.2c: two GPUs, only one fan marked unreliable ----

    [Fact]
    public async Task OnlyTheFlaggedGpusFanShowsTheReliabilityIndicator()
    {
        using var harness = new MonitoringHarness();
        // Mark only GPU 0's fan unreliable, as on the RTX 3070 acceptance test.
        harness.Settings.SetGpuUnreliable(Gpu0Uuid, MonitoringMetric.GpuFan, true);

        await harness.WaitForAppliedSamplesAsync(4);

        Assert.Equal(2, harness.ViewModel.Gpus.Count);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[0].Fan);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[1].Fan);
    }

    [Fact]
    public async Task ReliabilityWarningSurvivesRepeatedSamplingWhileGpuCountUnchanged()
    {
        using var harness = new MonitoringHarness();
        harness.Settings.SetGpuUnreliable(Gpu0Uuid, MonitoringMetric.GpuFan, true);

        await harness.WaitForAppliedSamplesAsync(2);
        var fanAfterFirstRead = harness.ViewModel.Gpus[0].Fan;
        Assert.EndsWith(UnreliableSuffix, fanAfterFirstRead);

        // The sampler keeps producing new readings; the card count stays at two,
        // so every update goes through the in-place path in RebuildGpuCards.
        await harness.WaitForAppliedSamplesAsync(6);

        var fanAfterLaterRead = harness.ViewModel.Gpus[0].Fan;
        Assert.EndsWith(UnreliableSuffix, fanAfterLaterRead);
        // The warning never duplicates and the reading reflects newer samples.
        Assert.NotEqual(fanAfterFirstRead, fanAfterLaterRead);
        Assert.Equal(1, CountOccurrences(fanAfterLaterRead, UnreliableSuffix));
    }

    [Fact]
    public async Task ClearingTheUnreliablePreferenceImmediatelyRestoresThePlainReading()
    {
        using var harness = new MonitoringHarness();
        harness.Settings.SetGpuUnreliable(Gpu0Uuid, MonitoringMetric.GpuFan, true);

        await harness.WaitForAppliedSamplesAsync(3);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[0].Fan);

        // Clearing the flag restores the normal reading immediately, and later
        // sampling cycles never re-introduce the suffix.
        harness.Settings.SetGpuUnreliable(Gpu0Uuid, MonitoringMetric.GpuFan, false);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[0].Fan);

        await harness.WaitForAppliedSamplesAsync(5);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[0].Fan);
    }

    [Fact]
    public void RepeatedPreferenceApplicationAndUpdatesNeverDuplicateTheWarning()
    {
        var settings = new MonitoringSettings();
        settings.SetGpuUnreliable(Gpu0Uuid, MonitoringMetric.GpuFan, true);

        var card = new GpuCardModel(new GpuDisplayInfo
        {
            Index = 0,
            Name = "NVIDIA GeForce RTX 3070",
            Uuid = Gpu0Uuid,
            DeviceId = "0000:01:00.0",
            Sample = new GpuLiveSample { Index = 0, FanSpeedPercent = 30, TemperatureCelsius = 55, PowerDrawWatts = 120 },
        });

        // ApplyMonitoringSettings must be idempotent: five applications produce
        // exactly one warning suffix, not five.
        for (var i = 0; i < 5; i++)
        {
            card.ApplyMonitoringSettings(settings);
        }

        Assert.Equal("30 %" + UnreliableSuffix, card.Fan);
        // The unflagged temperature and power render as plain readings.
        Assert.Equal(MetricFormat.FormatTemperature(55), card.Temperature);
        Assert.Equal(MetricFormat.FormatPower(120), card.Power);
        Assert.DoesNotContain(UnreliableSuffix, card.Temperature);
        Assert.DoesNotContain(UnreliableSuffix, card.Power);

        // Repeated hardware updates keep the warning exactly once.
        for (var i = 0; i < 3; i++)
        {
            card.UpdateFrom(new GpuDisplayInfo
            {
                Index = 0,
                Uuid = Gpu0Uuid,
                Sample = new GpuLiveSample { Index = 0, FanSpeedPercent = 40 + i },
            });
            card.ApplyMonitoringSettings(settings);
        }

        Assert.Equal("42 %" + UnreliableSuffix, card.Fan);

        // Clearing the preference removes the suffix on the next application.
        settings.SetGpuUnreliable(Gpu0Uuid, MonitoringMetric.GpuFan, false);
        card.ApplyMonitoringSettings(settings);
        Assert.Equal("42 %", card.Fan);
    }

    [Fact]
    public async Task FlaggingOneGpusSensorLeavesEveryOtherCardMetricPlain()
    {
        using var harness = new MonitoringHarness();
        harness.Settings.SetGpuUnreliable(Gpu0Uuid, MonitoringMetric.GpuTemperature, true);

        await harness.WaitForAppliedSamplesAsync(4);

        Assert.Equal(2, harness.ViewModel.Gpus.Count);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[0].Temperature);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[1].Temperature);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[0].Fan);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[1].Fan);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[0].Power);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[1].Power);

        // The unflagged GPU's readings keep updating normally.
        var otherFan = harness.ViewModel.Gpus[1].Fan;
        await harness.WaitForAppliedSamplesAsync(6);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[1].Fan);
        Assert.NotEqual(otherFan, harness.ViewModel.Gpus[1].Fan);
    }

    [Fact]
    public async Task TemperatureAndPowerReliabilityIndicatorsPersistAcrossUpdates()
    {
        using var harness = new MonitoringHarness();
        harness.Settings.SetGpuUnreliable(Gpu0Uuid, MonitoringMetric.GpuTemperature, true);
        harness.Settings.SetGpuUnreliable(Gpu0Uuid, MonitoringMetric.GpuPower, true);

        await harness.WaitForAppliedSamplesAsync(4);

        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[0].Temperature);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[0].Power);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[1].Temperature);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[1].Power);

        // The indicators survive several further sampling cycles with the
        // unchanged GPU count, without duplicating.
        await harness.WaitForAppliedSamplesAsync(6);

        Assert.Equal(1, CountOccurrences(harness.ViewModel.Gpus[0].Temperature, UnreliableSuffix));
        Assert.Equal(1, CountOccurrences(harness.ViewModel.Gpus[0].Power, UnreliableSuffix));
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[1].Temperature);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[1].Power);
    }

    // ---- Task 9c.2d: CPU utilisation and system memory reliability ----

    [Fact]
    public async Task CpuUtilizationReliabilityPreferenceFlagsTheMonitoringReading()
    {
        using var harness = new MonitoringHarness();

        // Before the flag the reading is plain and carries the real measurement.
        await harness.WaitForAppliedSamplesAsync(3);
        var plain = harness.ViewModel.CpuUtilizationValue;
        Assert.DoesNotContain(UnreliableSuffix, plain);
        Assert.Contains("%", plain);

        harness.Settings.SetUnreliable(MonitoringMetric.CpuUtilization, true);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.CpuUtilizationValue);

        // The suffix persists through further sampling cycles and never
        // duplicates, while the measurement itself remains real.
        await harness.WaitForAppliedSamplesAsync(5);
        var flagged = harness.ViewModel.CpuUtilizationValue;
        Assert.EndsWith(UnreliableSuffix, flagged);
        Assert.Equal(1, CountOccurrences(flagged, UnreliableSuffix));
        Assert.Contains("%", flagged);

        // Clearing the global flag restores the plain reading.
        harness.Settings.SetUnreliable(MonitoringMetric.CpuUtilization, false);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.CpuUtilizationValue);
    }

    [Fact]
    public async Task SystemMemoryReliabilityPreferenceFlagsTheMonitoringReading()
    {
        using var harness = new MonitoringHarness();

        await harness.WaitForAppliedSamplesAsync(3);
        var plain = harness.ViewModel.SystemMemoryValue;
        Assert.DoesNotContain(UnreliableSuffix, plain);
        Assert.Contains("GB", plain);

        harness.Settings.SetUnreliable(MonitoringMetric.SystemMemory, true);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.SystemMemoryValue);

        await harness.WaitForAppliedSamplesAsync(5);
        var flagged = harness.ViewModel.SystemMemoryValue;
        Assert.EndsWith(UnreliableSuffix, flagged);
        Assert.Equal(1, CountOccurrences(flagged, UnreliableSuffix));
        // The real measurement and its units are preserved, not replaced.
        Assert.Contains("GB", flagged);

        harness.Settings.SetUnreliable(MonitoringMetric.SystemMemory, false);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.SystemMemoryValue);
    }

    // ---- Task 9c.2d: per-GPU utilisation and memory flags ----

    [Fact]
    public async Task PerGpuUtilizationAndMemoryFlagsFlagOnlyTheirOwnGpusReadings()
    {
        using var harness = new MonitoringHarness();
        harness.Settings.SetGpuUnreliable(Gpu0Uuid, MonitoringMetric.GpuUtilization, true);
        harness.Settings.SetGpuUnreliable(Gpu1Uuid, MonitoringMetric.GpuMemory, true);

        await harness.WaitForAppliedSamplesAsync(4);

        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[0].Utilization);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[1].Utilization);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[1].Memory);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[0].Memory);

        // Other metrics on the same cards stay plain.
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[0].Fan);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[1].Fan);

        // The warnings survive further sampling on the unchanged card set.
        await harness.WaitForAppliedSamplesAsync(6);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[0].Utilization);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[1].Memory);
    }

    [Fact]
    public async Task GlobalGpuFlagFlagsEverySyntheticGpu()
    {
        using var harness = new MonitoringHarness();
        // A global GPU fan flag affects every GPU card at once.
        harness.Settings.SetUnreliable(MonitoringMetric.GpuFan, true);

        await harness.WaitForAppliedSamplesAsync(4);

        Assert.Equal(2, harness.ViewModel.Gpus.Count);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[0].Fan);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[1].Fan);

        // A global GPU utilisation flag likewise flags every card.
        harness.Settings.SetUnreliable(MonitoringMetric.GpuUtilization, true);
        await harness.WaitForAppliedSamplesAsync(2);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[0].Utilization);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[1].Utilization);
    }

    [Fact]
    public async Task ClearingGlobalFlagPreservesIndividualGpuFlags()
    {
        using var harness = new MonitoringHarness();
        harness.Settings.SetUnreliable(MonitoringMetric.GpuFan, true);
        harness.Settings.SetGpuUnreliable(Gpu1Uuid, MonitoringMetric.GpuFan, true);

        await harness.WaitForAppliedSamplesAsync(3);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[0].Fan);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[1].Fan);

        // Clearing the global flag must not overwrite the stored per-GPU flag:
        // GPU 0 falls back to the plain reading, GPU 1 stays flagged.
        harness.Settings.SetUnreliable(MonitoringMetric.GpuFan, false);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[0].Fan);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[1].Fan);

        // And the surviving individual flag persists through sampling.
        await harness.WaitForAppliedSamplesAsync(4);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[0].Fan);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[1].Fan);

        // Clearing the last applicable flag restores the plain reading.
        harness.Settings.SetGpuUnreliable(Gpu1Uuid, MonitoringMetric.GpuFan, false);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[1].Fan);
    }

    // ---- Task 9c.2d: reliability never affects enabled states ----

    [Fact]
    public async Task ReliabilityChangesNeverAlterEnabledStatesOrVisibility()
    {
        using var harness = new MonitoringHarness();
        await harness.WaitForAppliedSamplesAsync(3);

        var before = harness.ViewModel.Gpus.Select(card => (
            card.IsUtilizationVisible,
            card.IsMemoryVisible,
            card.IsTemperatureVisible,
            card.IsPowerVisible,
            card.IsFanVisible)).ToList();

        // Toggle every reliability flag on and off; visibility and enabled
        // states must never change, and sampling continues throughout.
        foreach (var metric in new[]
        {
            MonitoringMetric.GpuUtilization,
            MonitoringMetric.GpuMemory,
            MonitoringMetric.GpuTemperature,
            MonitoringMetric.GpuPower,
            MonitoringMetric.GpuFan,
        })
        {
            harness.Settings.SetGpuUnreliable(Gpu0Uuid, metric, true);
        }

        await harness.WaitForAppliedSamplesAsync(3);

        var after = harness.ViewModel.Gpus.Select(card => (
            card.IsUtilizationVisible,
            card.IsMemoryVisible,
            card.IsTemperatureVisible,
            card.IsPowerVisible,
            card.IsFanVisible)).ToList();

        Assert.Equal(before, after);

        // All five rows still display real readings on GPU 0, each flagged once.
        var card0 = harness.ViewModel.Gpus[0];
        Assert.Equal(1, CountOccurrences(card0.Utilization, UnreliableSuffix));
        Assert.Equal(1, CountOccurrences(card0.Memory, UnreliableSuffix));
        Assert.Equal(1, CountOccurrences(card0.Temperature, UnreliableSuffix));
        Assert.Equal(1, CountOccurrences(card0.Power, UnreliableSuffix));
        Assert.Equal(1, CountOccurrences(card0.Fan, UnreliableSuffix));
    }

    // ---- Task 9c.2d: profile application refreshes indicators ----

    [Fact]
    public async Task ProfileApplicationRefreshesReliabilityIndicators()
    {
        using var harness = new MonitoringHarness();
        await harness.WaitForAppliedSamplesAsync(2);

        // A profile snapshot carries its own reliability preferences.
        var profile = new InferenceServerSettings();
        profile.Monitoring.SetUnreliable(MonitoringMetric.CpuUtilization, true);
        profile.Monitoring.SetGpuUnreliable(Gpu0Uuid, MonitoringMetric.GpuFan, true);

        // Applying the profile replaces the live preference dictionaries, so
        // the indicators must appear on the very next preference refresh
        // without waiting for a new hardware sample.
        ConfigurationProfileOperations.ApplyToLiveSettings(profile, harness.LiveSettings);

        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.CpuUtilizationValue);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[0].Fan);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[1].Fan);

        // And they persist through subsequent sampling cycles.
        await harness.WaitForAppliedSamplesAsync(3);
        Assert.EndsWith(UnreliableSuffix, harness.ViewModel.Gpus[0].Fan);
        Assert.DoesNotContain(UnreliableSuffix, harness.ViewModel.Gpus[1].Fan);
    }

    // ---- Task 9c.2e: GPU identity change at the same index ----

    [Fact]
    public void ReplacingGpuAtSameIndexRefreshesVisibilityDisabledToDisplayed()
    {
        var settings = new MonitoringSettings();
        // GPU A has its fan row Disabled; GPU B leaves it at the default Displayed.
        settings.SetGpuState(Gpu0Uuid, MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);

        var card = new GpuCardModel(new GpuDisplayInfo
        {
            Index = 0,
            Name = "NVIDIA GeForce RTX 3070",
            Uuid = Gpu0Uuid,
            DeviceId = "0000:01:00.0",
            Sample = new GpuLiveSample { Index = 0, FanSpeedPercent = 30 },
        });
        card.ApplyMonitoringSettings(settings);
        Assert.False(card.IsFanVisible);

        // GPU B replaces GPU A at index 0: the card must adopt B's preferences.
        card.UpdateFrom(new GpuDisplayInfo
        {
            Index = 0,
            Name = "NVIDIA GeForce RTX 4070",
            Uuid = Gpu1Uuid,
            DeviceId = "0000:02:00.0",
            Sample = new GpuLiveSample { Index = 0, FanSpeedPercent = 40 },
        });
        Assert.True(card.IsFanVisible);
    }

    [Fact]
    public void ReplacingGpuAtSameIndexRefreshesVisibilityDisplayedToDisabled()
    {
        var settings = new MonitoringSettings();
        // Here the replacement device (GPU B) is the one with the Disabled row.
        settings.SetGpuState(Gpu1Uuid, MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);

        var card = new GpuCardModel(new GpuDisplayInfo
        {
            Index = 0,
            Name = "NVIDIA GeForce RTX 3070",
            Uuid = Gpu0Uuid,
            DeviceId = "0000:01:00.0",
            Sample = new GpuLiveSample { Index = 0, FanSpeedPercent = 30 },
        });
        card.ApplyMonitoringSettings(settings);
        Assert.True(card.IsFanVisible);

        card.UpdateFrom(new GpuDisplayInfo
        {
            Index = 0,
            Name = "NVIDIA GeForce RTX 4070",
            Uuid = Gpu1Uuid,
            DeviceId = "0000:02:00.0",
            Sample = new GpuLiveSample { Index = 0, FanSpeedPercent = 40 },
        });
        Assert.False(card.IsFanVisible);
    }

    [Fact]
    public void ReliabilityIndicatorFollowsTheCorrectGpuIdentityAcrossSwaps()
    {
        var settings = new MonitoringSettings();
        settings.SetGpuUnreliable(Gpu0Uuid, MonitoringMetric.GpuFan, true);

        var card = new GpuCardModel(new GpuDisplayInfo
        {
            Index = 0,
            Name = "NVIDIA GeForce RTX 3070",
            Uuid = Gpu0Uuid,
            DeviceId = "0000:01:00.0",
            Sample = new GpuLiveSample { Index = 0, FanSpeedPercent = 30 },
        });
        card.ApplyMonitoringSettings(settings);
        Assert.EndsWith(UnreliableSuffix, card.Fan);

        // The unflagged replacement device must render a plain reading, and
        // swapping back to the flagged device restores exactly one warning.
        card.UpdateFrom(new GpuDisplayInfo
        {
            Index = 0,
            Uuid = Gpu1Uuid,
            DeviceId = "0000:02:00.0",
            Sample = new GpuLiveSample { Index = 0, FanSpeedPercent = 40 },
        });
        Assert.DoesNotContain(UnreliableSuffix, card.Fan);

        card.UpdateFrom(new GpuDisplayInfo
        {
            Index = 0,
            Uuid = Gpu0Uuid,
            DeviceId = "0000:01:00.0",
            Sample = new GpuLiveSample { Index = 0, FanSpeedPercent = 50 },
        });
        Assert.Equal("50 %" + UnreliableSuffix, card.Fan);
    }

    [Fact]
    public void UnchangedIdentityUpdatesPreserveVisibilityAndWarningBehaviour()
    {
        var settings = new MonitoringSettings();
        settings.SetGpuUnreliable(Gpu0Uuid, MonitoringMetric.GpuFan, true);

        var card = new GpuCardModel(new GpuDisplayInfo
        {
            Index = 0,
            Name = "NVIDIA GeForce RTX 3070",
            Uuid = Gpu0Uuid,
            DeviceId = "0000:01:00.0",
            Sample = new GpuLiveSample { Index = 0, FanSpeedPercent = 30 },
        });
        card.ApplyMonitoringSettings(settings);

        // Repeated updates for the same physical GPU never alter visibility and
        // never duplicate the warning, while readings track the samples.
        for (var i = 0; i < 4; i++)
        {
            card.UpdateFrom(new GpuDisplayInfo
            {
                Index = 0,
                Uuid = Gpu0Uuid,
                DeviceId = "0000:01:00.0",
                Sample = new GpuLiveSample { Index = 0, FanSpeedPercent = 30 + i },
            });
        }

        Assert.True(card.IsFanVisible);
        Assert.Equal("33 %" + UnreliableSuffix, card.Fan);
        Assert.Equal(1, CountOccurrences(card.Fan, UnreliableSuffix));

        // An identity change still triggers exactly one recalculation.
        card.UpdateFrom(new GpuDisplayInfo
        {
            Index = 0,
            Uuid = Gpu1Uuid,
            DeviceId = "0000:02:00.0",
            Sample = new GpuLiveSample { Index = 0, FanSpeedPercent = 44 },
        });
        Assert.True(card.IsFanVisible);
        Assert.DoesNotContain(UnreliableSuffix, card.Fan);
    }

    [Fact]
    public async Task PreferenceChangesAloneDoNotSatisfyHardwareSampleWaits()
    {
        // A very long sampling interval keeps hardware sampling effectively
        // paused for the duration of this test.
        using var harness = new MonitoringHarness(TimeSpan.FromSeconds(30));

        var baseline = harness.AppliedHardwareSamples;

        // A burst of preference changes must never advance the applied hardware
        // sample counter that backs WaitForAppliedSamplesAsync.
        for (var i = 0; i < 12; i++)
        {
            harness.Settings.SetUnreliable(MonitoringMetric.CpuUtilization, i % 2 == 0);
            harness.Settings.SetUnreliable(MonitoringMetric.SystemMemory, i % 3 == 0);
            harness.Settings.SetGpuUnreliable(Gpu0Uuid, MonitoringMetric.GpuFan, i % 2 == 0);
            harness.Settings.SetGpuUnreliable(Gpu1Uuid, MonitoringMetric.GpuMemory, i % 4 == 0);
        }

        Assert.Equal(baseline, harness.AppliedHardwareSamples);
    }

    // ---- Helpers ----

    private static int CountOccurrences(string haystack, string needle)
    {
        var count = 0;
        var index = haystack.IndexOf(needle, StringComparison.Ordinal);
        while (index >= 0)
        {
            count++;
            index = haystack.IndexOf(needle, index + needle.Length, StringComparison.Ordinal);
        }

        return count;
    }

    /// <summary>
    /// Drives a real <see cref="MonitoringViewModel"/> with a synthetic two-GPU
    /// hardware monitor. Every GPU sample changes its readings, so tests can
    /// prove that displayed values come from the latest measurement. Waits are
    /// driven by the number of samples actually applied to the view model, not
    /// by fixed delays.
    /// </summary>
    private sealed class MonitoringHarness : IDisposable
    {
        private int _appliedHardwareSamples;
        private GpuCardModel? _trackedCard;

        public InferenceServerSettings LiveSettings { get; } = new();

        public MonitoringSettings Settings => LiveSettings.Monitoring;

        public MonitoringViewModel ViewModel { get; }

        private readonly SyntheticSampler _sampler;
        private readonly HardwareMonitorService _monitor;

        public MonitoringHarness(TimeSpan? interval = null)
        {
            _sampler = new SyntheticSampler();
            _monitor = new HardwareMonitorService(
                _sampler, _sampler, _sampler,
                interval: interval ?? TimeSpan.FromMilliseconds(100),
                monitoringSettings: Settings);
            // The posted-action executor simply runs each action inline, so
            // view-model state stays synchronously consistent with the sampler.
            ViewModel = new MonitoringViewModel(_monitor, static action => action(), telemetry: null, monitoringSettings: Settings);
        }

        /// <summary>
        /// Waits until at least <paramref name="samples"/> hardware snapshots
        /// have been applied to the view model. Only real hardware samples
        /// advance the counter: monitoring preference changes never do. The
        /// wait polls the counter with a generous timeout instead of sleeping
        /// a fixed amount.
        /// </summary>
        public async Task WaitForAppliedSamplesAsync(int samples)
        {
            var deadline = Stopwatch.StartNew();
            while (AppliedHardwareSamples < samples && deadline.Elapsed < TimeSpan.FromSeconds(15))
            {
                TrackAppliedHardwareSamples();
                await Task.Delay(10);
            }

            TrackAppliedHardwareSamples();
            Assert.True(
                AppliedHardwareSamples >= samples,
                $"Expected at least {samples} applied hardware samples within the timeout (observed {AppliedHardwareSamples}).");
        }

        /// <summary>
        /// Counts applied hardware samples by observing the first GPU card's
        /// utilisation progress, which changes on every applied sample and is
        /// never touched by preference changes. Re-attaches if the card
        /// instance is ever replaced.
        /// </summary>
        private void TrackAppliedHardwareSamples()
        {
            if (ViewModel.Gpus.Count == 0)
            {
                return;
            }

            var card = ViewModel.Gpus[0];
            if (ReferenceEquals(card, _trackedCard))
            {
                return;
            }

            if (_trackedCard is not null)
            {
                _trackedCard.PropertyChanged -= OnTrackedCardPropertyChanged;
            }

            _trackedCard = card;
            _trackedCard.PropertyChanged += OnTrackedCardPropertyChanged;
        }

        private void OnTrackedCardPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(GpuCardModel.UtilizationProgress))
            {
                Interlocked.Increment(ref _appliedHardwareSamples);
            }
        }

        public int AppliedHardwareSamples => Volatile.Read(ref _appliedHardwareSamples);

        public int GpuReads => _sampler.GpuReads;

        public int CpuReads => _sampler.CpuReads;

        public void Dispose()
        {
            if (_trackedCard is not null)
            {
                _trackedCard.PropertyChanged -= OnTrackedCardPropertyChanged;
                _trackedCard = null;
            }

            _monitor.Dispose();
            _sampler.Dispose();
        }
    }

    /// <summary>
    /// Synthetic two-GPU hardware source with monotonically changing readings.
    /// Only actual GPU sample reads increment the GPU counter; CPU reads use a
    /// separate counter so GPU sampling cycles can be counted precisely.
    /// </summary>
    private sealed class SyntheticSampler : IHardwareInventoryProvider, IGpuMetricsReader, IHostResourceReader, IDisposable
    {
        private int _gpuReads;
        private int _cpuReads;

        public int GpuReads => Volatile.Read(ref _gpuReads);

        public int CpuReads => Volatile.Read(ref _cpuReads);

        public Task<HostInventory> GetInventoryAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new HostInventory
            {
                Hostname = "synthetic-host",
                Gpus =
                [
                    new GpuInventoryInfo { Index = 0, Name = "NVIDIA GeForce RTX 3070", Uuid = Gpu0Uuid, DeviceId = "0000:01:00.0" },
                    new GpuInventoryInfo { Index = 1, Name = "NVIDIA GeForce RTX 4070", Uuid = Gpu1Uuid, DeviceId = "0000:02:00.0" },
                ],
            });

        public Task<IReadOnlyList<GpuLiveSample>> ReadGpuSamplesAsync(CancellationToken cancellationToken)
        {
            var tick = Interlocked.Increment(ref _gpuReads);
            IReadOnlyList<GpuLiveSample> samples = new[]
            {
                new GpuLiveSample
                {
                    Index = 0,
                    UtilizationPercent = 10 + tick,
                    MemoryUsedBytes = 2L * 1024 * 1024 * 1024,
                    MemoryTotalBytes = 8L * 1024 * 1024 * 1024,
                    TemperatureCelsius = 50 + tick,
                    PowerDrawWatts = 100 + tick,
                    FanSpeedPercent = 30 + tick,
                },
                new GpuLiveSample
                {
                    Index = 1,
                    UtilizationPercent = 20 + tick,
                    MemoryUsedBytes = 3L * 1024 * 1024 * 1024,
                    MemoryTotalBytes = 12L * 1024 * 1024 * 1024,
                    TemperatureCelsius = 60 + tick,
                    PowerDrawWatts = 150 + tick,
                    FanSpeedPercent = 45 + tick,
                },
            };
            return Task.FromResult(samples);
        }

        public HostResourceSample Read()
        {
            var tick = Interlocked.Increment(ref _cpuReads);
            return new HostResourceSample(
                new CpuTimeSnapshot(IdleTicks: tick * 50, TotalTicks: tick * 100),
                new MemoryUsage(TotalBytes: 16L * 1024 * 1024 * 1024, UsedBytes: 4L * 1024 * 1024 * 1024));
        }

        public void Dispose()
        {
        }
    }
}