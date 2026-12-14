using System.Reflection;
using InferenceManager.Core;
using InferenceManager.Infrastructure.LlamaCpp;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Regression tests for the consolidated throughput statistics: bounded
/// constant-memory accumulators, token-weighted averages, cumulative-sample
/// double-count suppression, explicit slot/task attribution using the observed
/// "slot &lt;function&gt;: id N | task T" log format, phase transitions, reset
/// behaviour and monitoring-mode transitions.
/// </summary>
public sealed class ThroughputStatisticsAccumulatorTests
{
    [Fact]
    public void MinimumAndMaximumTrackTheExtremaOfCompletedPhases()
    {
        var accumulator = new ThroughputStatisticsAccumulator();
        accumulator.RecordCompletedPhase(tokens: 100, durationSeconds: 10);   // 10 tok/s
        accumulator.RecordCompletedPhase(tokens: 900, durationSeconds: 30);  // 30 tok/s
        accumulator.RecordCompletedPhase(tokens: 200, durationSeconds: 40);  // 5 tok/s

        var statistics = accumulator.ToStatistics();
        Assert.Equal(5d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(30d, statistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(3, statistics.CompletedPhases);
    }


    [Fact]
    public void AverageIsTokenWeightedAndNeverAnAverageOfRateSamples()
    {
        var accumulator = new ThroughputStatisticsAccumulator();
        accumulator.RecordCompletedPhase(tokens: 100, durationSeconds: 10);   // 10 tok/s
        accumulator.RecordCompletedPhase(tokens: 900, durationSeconds: 30);  // 30 tok/s

        var statistics = accumulator.ToStatistics();

        // Token-weighted: (100 + 900) / (10 + 30) = 25 tok/s. A naive average
        // of the two rate samples would be 20 tok/s.
        Assert.Equal(25d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(1000, statistics.TotalTokens);
        Assert.Equal(40d, statistics.TotalDurationSeconds, 3);
    }

    [Fact]
    public void InvalidSamplesAreExcludedFromTheStatistics()
    {
        var accumulator = new ThroughputStatisticsAccumulator();
        accumulator.RecordCompletedPhase(tokens: 0, durationSeconds: 10);
        accumulator.RecordCompletedPhase(tokens: 100, durationSeconds: 0);
        accumulator.RecordCompletedPhase(tokens: 100, durationSeconds: double.NaN);
        accumulator.RecordCompletedPhase(tokens: 100, durationSeconds: double.PositiveInfinity);
        accumulator.RecordCompletedPhase(tokens: 500, durationSeconds: 10);   // 50 tok/s, the only valid sample

        var statistics = accumulator.ToStatistics();
        Assert.Equal(1, statistics.CompletedPhases);
        Assert.Equal(50d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(50d, statistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(50d, statistics.AverageTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void LastRequestReflectsTheMostRecentCompletedPhase()
    {
        var accumulator = new ThroughputStatisticsAccumulator();
        accumulator.RecordCompletedPhase(tokens: 100, durationSeconds: 10);  // 10 tok/s
        accumulator.RecordCompletedPhase(tokens: 800, durationSeconds: 10);  // 80 tok/s

        var statistics = accumulator.ToStatistics();
        Assert.Equal(80d, statistics.LastRequestTokensPerSecond!.Value, 3);
        Assert.Equal(10d, statistics.MinimumTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void ResetClearsHistoricalStatisticsAndEmptyStateIsUnavailableNotZero()
    {
        var accumulator = new ThroughputStatisticsAccumulator();
        accumulator.RecordCompletedPhase(tokens: 100, durationSeconds: 10);
        accumulator.Reset();

        var statistics = accumulator.ToStatistics(currentTokensPerSecond: 42);
        Assert.Null(statistics.MinimumTokensPerSecond);
        Assert.Null(statistics.MaximumTokensPerSecond);
        Assert.Null(statistics.AverageTokensPerSecond);
        Assert.Null(statistics.LastRequestTokensPerSecond);
        Assert.Equal(0, statistics.CompletedPhases);
        Assert.Equal(42d, statistics.CurrentTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void StatisticalAccumulationUsesConstantMemoryRegardlessOfSampleCount()
    {
        // No unbounded sample histories may exist: the accumulator must retain
        // only fixed-size running state, never a growing collection field.
        var fields = typeof(ThroughputStatisticsAccumulator)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        foreach (var field in fields)
        {
            var type = field.FieldType;
            Assert.False(
                typeof(System.Collections.IList).IsAssignableFrom(type)
                || typeof(System.Collections.ICollection).IsAssignableFrom(type),
                $"Accumulator field '{field.Name}' of type '{type}' would grow with the sample count.");
        }

        // Behavioural guard: recording many phases keeps the retained statistics
        // small and well-formed.
        var accumulator = new ThroughputStatisticsAccumulator();
        for (var i = 1; i <= 10_000; i++)
        {
            accumulator.RecordCompletedPhase(tokens: i, durationSeconds: 1);
        }

        var statistics = accumulator.ToStatistics();
        Assert.Equal(10_000, statistics.CompletedPhases);
        Assert.Equal(1d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(10_000d, statistics.MaximumTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void LiveSamplesPopulateExtremaAndAverageBeforeCompletionAndReconcileWithExactTiming()
    {
        var accumulator = new ThroughputStatisticsAccumulator();

        // Corrected methodology: Min/Max are historical running extrema over
        // every valid incremental measurement since the reset — each live
        // incremental delta contributes its own rate, so Min never increases and
        // Max never decreases during continuous sampling.
        accumulator.RecordLiveEstimate(tokens: 200, durationSeconds: 5);   // 40 tok/s
        accumulator.RecordLiveEstimate(tokens: 300, durationSeconds: 5);   // 60 tok/s

        var live = accumulator.ToStatistics();
        // Historical extrema are retained: Min = 40, Max = 60.
        Assert.Equal(40d, live.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(60d, live.MaximumTokensPerSecond!.Value, 3);
        // Token-weighted from incremental deltas: (200 + 300) / (5 + 5) = 50 tok/s.
        Assert.Equal(50d, live.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(0, live.CompletedPhases);
        Assert.Null(live.LastRequestTokensPerSecond);

        // Invalid live estimates are excluded rather than fabricated.
        accumulator.RecordLiveEstimate(tokens: 0, durationSeconds: 5);
        accumulator.RecordLiveEstimate(tokens: 100, durationSeconds: 0);
        accumulator.RecordLiveEstimate(tokens: double.NaN, durationSeconds: 5);

        // The exact completed-phase timing supersedes this request's live
        // estimates: (500 + 600 - 500) / (10 + 20 - 10) = 600 / 20 = 30 tok/s.
        // The completed rate joins the extrema population but the historical live
        // extrema are retained: Max stays at 60, Min becomes 30.
        accumulator.RecordCompletedPhase(
            tokens: 600,
            durationSeconds: 20,
            liveEstimateTokens: 500,
            liveEstimateDurationSeconds: 10);

        var completed = accumulator.ToStatistics();
        Assert.Equal(30d, completed.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(30d, completed.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(60d, completed.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(600, completed.TotalTokens);
        Assert.Equal(20d, completed.TotalDurationSeconds, 3);
        Assert.Equal(1, completed.CompletedPhases);
        Assert.Equal(30d, completed.LastRequestTokensPerSecond!.Value, 3);

        // A reset clears the live-populated extrema and average as well.
        accumulator.Reset();
        var reset = accumulator.ToStatistics();
        Assert.Null(reset.MinimumTokensPerSecond);
        Assert.Null(reset.MaximumTokensPerSecond);
        Assert.Null(reset.AverageTokensPerSecond);
        Assert.Null(reset.LastRequestTokensPerSecond);
    }
}

/// <summary>
/// End-to-end regression tests through the llama.cpp telemetry source: slot and
/// task attribution, phase transitions, statistics resets and idle behaviour.
/// </summary>
public sealed class LlamaCppThroughputStatisticsTests
{
    // Observed reference lines (regression fixtures), including the observed
    // "slot <function>: id N | task T" shape that previously defeated the slot
    // parser and stranded every measurement under Unattributed.
    private const string SlotPrintTimingLine = "slot print_timing: id 0 | task 2196 | n_gen = 150, tg = 49.56 t/s, tg_3s = 49.89 t/s";
    private const string SlotLaunchLine = "slot launch_slot_: id 2 | task 34306 | processing task, is_child = 0";
    private const string SlotReleaseLine = "slot release: id 0 | task 2196 | stop processing: n_tokens = 57360, truncated = 0";
    private const string PromptProcessingLine = "prompt processing, n_tokens = 3478, progress = 1.00, t = 6.41 s / 542.26 tokens per second";
    private const string PromptEvalLine = "prompt eval time = 6501.82 ms / 3482 tokens (1.87 ms per token, 535.54 tokens per second)";
    private const string EvalTimeLine = "eval time = 3855.20 ms / 192 tokens (20.18 ms per token, 49.54 tokens per second)";

    private static void Feed(LlamaCppTelemetrySource source, params string[] lines)
    {
        foreach (var line in lines)
        {
            source.ProcessLine(ServerLogStream.StandardOutput, line);
        }
    }

    [Fact]
    public void GenerationStatisticsTrackMinimumMaximumAverageAndLast()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        Feed(source,
            "eval time = 10000.00 ms / 100 tokens (100.00 ms per token, 10.0 tokens per second), task 1",
            "eval time = 30000.00 ms / 900 tokens (33.33 ms per token, 30.0 tokens per second), task 2",
            "eval time = 40000.00 ms / 200 tokens (200.00 ms per token, 5.0 tokens per second), task 3");

        var statistics = source.Latest.GenerationStatistics;
        Assert.Equal(5d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(30d, statistics.MaximumTokensPerSecond!.Value, 3);
        // Token-weighted: (100 + 900 + 200) / (10 + 30 + 40) = 15 tok/s.
        Assert.Equal(15d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(3, statistics.CompletedPhases);
        Assert.Equal(5d, statistics.LastRequestTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void RepeatedCumulativeSamplesFromTheSameRequestAreCountedExactlyOnce()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // The same request (task 2196) reporting cumulative timing repeatedly.
        Feed(source,
            "eval time = 3855.20 ms / 192 tokens (20.18 ms per token, 49.54 tokens per second), task 2196",
            "eval time = 3855.20 ms / 192 tokens (20.18 ms per token, 49.54 tokens per second), task 2196",
            "eval time = 3855.20 ms / 192 tokens (20.18 ms per token, 49.54 tokens per second), task 2196");

        var statistics = source.Latest.GenerationStatistics;
        Assert.Equal(1, statistics.CompletedPhases);
        Assert.Equal(192, statistics.TotalTokens);
        // The statistics methodology computes tokens / duration: 192 / 3.8552 s.
        Assert.Equal(49.80d, statistics.LastRequestTokensPerSecond!.Value, 2);

        // A later request (different task id) is counted as new.
        source.ProcessLine(ServerLogStream.StandardOutput,
            "eval time = 10000.00 ms / 500 tokens (20.00 ms per token, 50.0 tokens per second), task 2197");
        Assert.Equal(2, source.Latest.GenerationStatistics.CompletedPhases);
    }

    [Fact]
    public void ExplicitSlotAndTaskIdsAreAttributedFromTheObservedSlotLines()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        Feed(source,
            "slot launch_slot_: id 0 | task 2196 | processing task, is_child = 0",
            SlotLaunchLine,
            SlotPrintTimingLine);

        // The live measurement must be attributed to slot 0 and task 2196, not
        // to the Unattributed bucket.
        var slot = Assert.Single(source.Latest.Slots, s => s.SlotId == 0);
        Assert.Equal(49.56d, slot.LiveGenerationTokensPerSecond!.Value, 2);
        Assert.Equal(2196L, slot.CurrentTaskId!.Value);
        Assert.Equal(49.56d, source.Latest.GenerationStatistics.CurrentTokensPerSecond!.Value, 2);

        // The task-processing line attributes activity to slot 2 / task 34306.
        var slot2 = Assert.Single(source.Latest.Slots, s => s.SlotId == 2);
        Assert.Equal(34306L, slot2.CurrentTaskId!.Value);
        Assert.True(slot2.IsProcessing);

        // Nothing was stranded under Unattributed.
        Assert.DoesNotContain(source.Latest.Slots, s => s.SlotId == LlamaCppTelemetrySource.UnattributedSlotId);
        Assert.Equal(2, source.Latest.ActiveSlots);
    }

    [Fact]
    public void ConcurrentSlotsKeepIndependentLiveMeasurementsAndPoolStatistics()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        Feed(source,
            "slot print_timing: id 0 | task 10 | n_gen = 150, tg = 50.0 t/s, tg_3s = 50.0 t/s",
            "slot print_timing: id 2 | task 20 | n_gen = 150, tg = 30.0 t/s, tg_3s = 30.0 t/s");

        // The documented multi-slot aggregation: Current is the sum of the
        // active slots' live rates for that phase.
        Assert.Equal(80d, source.Latest.GenerationStatistics.CurrentTokensPerSecond!.Value, 3);

        var slot0 = Assert.Single(source.Latest.Slots, s => s.SlotId == 0);
        var slot2 = Assert.Single(source.Latest.Slots, s => s.SlotId == 2);
        Assert.Equal(50d, slot0.LiveGenerationTokensPerSecond!.Value, 3);
        Assert.Equal(30d, slot2.LiveGenerationTokensPerSecond!.Value, 3);

        // Completing one request must not clear the other slot's live value.
        source.ProcessLine(ServerLogStream.StandardOutput,
            "slot release: id 0 | task 10 | stop processing: n_tokens = 100, truncated = 0");
        Assert.Null(source.Latest.Slots.First(s => s.SlotId == 0).LiveGenerationTokensPerSecond);
        Assert.Equal(30d, source.Latest.Slots.First(s => s.SlotId == 2).LiveGenerationTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void PromptToGenerationTransitionDeactivatesPromptCurrentAndRetainsHistory()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        Feed(source, PromptProcessingLine);
        Assert.Equal(542.26d, source.Latest.PromptProcessingStatistics.CurrentTokensPerSecond!.Value, 2);
        Assert.Null(source.Latest.GenerationStatistics.CurrentTokensPerSecond);

        // Generation begins on the same slot: the prompt current becomes
        // inactive while prompt history is retained once the phase completes.
        Feed(source,
            "n_gen = 150, tg = 49.56 t/s, tg_3s = 49.89 t/s, task 7",
            "eval time = 3855.20 ms / 192 tokens (20.18 ms per token, 49.54 tokens per second), task 7",
            PromptEvalLine);

        Assert.Null(source.Latest.PromptProcessingStatistics.CurrentTokensPerSecond);
        Assert.Null(source.Latest.GenerationStatistics.CurrentTokensPerSecond);
        Assert.Equal(1, source.Latest.PromptProcessingStatistics.CompletedPhases);
        Assert.Equal(1, source.Latest.GenerationStatistics.CompletedPhases);
        // Computed as tokens / duration: 192 / 3.8552 s.
        Assert.Equal(49.80d, source.Latest.GenerationStatistics.LastRequestTokensPerSecond!.Value, 2);
    }

    [Fact]
    public void ResetStatisticsClearsHistoryButNeverTouchesLiveMeasurements()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();
        var firstReset = source.Latest.StatisticsResetUtc;

        Feed(source,
            "eval time = 10000.00 ms / 100 tokens (10.0 tokens per second), task 1",
            "slot print_timing: id 0 | task 2 | n_gen = 150, tg = 49.56 t/s, tg_3s = 49.89 t/s");
        Assert.Equal(1, source.Latest.GenerationStatistics.CompletedPhases);

        source.ResetStatistics();

        var statistics = source.Latest.GenerationStatistics;
        Assert.Equal(0, statistics.CompletedPhases);
        Assert.Null(statistics.LastRequestTokensPerSecond);
        Assert.Null(source.Latest.LastRequestGenerationTokensPerSecond);

        // The live in-flight measurement is real activity and must survive a
        // pure statistics reset; collection also stays active.
        Assert.True(source.Latest.IsCollecting);
        Assert.Equal(49.56d, statistics.CurrentTokensPerSecond!.Value, 2);
        Assert.True(source.Latest.StatisticsResetUtc >= firstReset);
    }

    [Fact]
    public void ServerRestartResetsStatisticsAndStartsANewWindow()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();
        Feed(source, "eval time = 10000.00 ms / 100 tokens (10.0 tokens per second), task 1");
        Assert.Equal(1, source.Latest.GenerationStatistics.CompletedPhases);

        source.BeginInstance(); // A new managed server instance started.

        Assert.Equal(0, source.Latest.GenerationStatistics.CompletedPhases);
        Assert.Null(source.Latest.LastRequestGenerationTokensPerSecond);
        Assert.NotNull(source.Latest.StatisticsResetUtc);
        Assert.True(source.Latest.IsCollecting);
    }

    [Fact]
    public void IdleRetainsHistoricalStatisticsAndDeactivatesCurrent()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();
        Feed(source, "eval time = 10000.00 ms / 100 tokens (10.0 tokens per second), task 1");

        source.EndInstance();

        // Idle: no current measurement, historical statistics retained.
        Assert.False(source.Latest.IsCollecting);
        Assert.Null(source.Latest.GenerationStatistics.CurrentTokensPerSecond);
        Assert.Equal(1, source.Latest.GenerationStatistics.CompletedPhases);
        Assert.Null(source.Latest.ActiveSlots);
    }

    [Fact]
    public void MalformedAndZeroMeasurementsNeverEnterTheStatistics()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        Feed(source,
            "not a telemetry line at all",
            "",
            "n_gen = 0, tg = 0.0 t/s, tg_3s = 0.0 t/s, task 1",       // zero rate: no live current
            "eval time = 0.00 ms / 0 tokens (0.00 ms per token, 0.0 tokens per second), task 2");

        Assert.Null(source.Latest.GenerationStatistics.CurrentTokensPerSecond);
        Assert.Equal(0, source.Latest.GenerationStatistics.CompletedPhases);
        Assert.True(source.Latest.IsCollecting);
    }

    [Fact]
    public void ModeChangeResetsStatisticsOnlyWhenRetentionIsNotConfigured()
    {
        var settings = new InferenceServerSettings();
        Assert.True(settings.Monitoring.ResetStatisticsOnModeChange);

        var runner = new SimulatedProcessRunner();
        var probe = new ManualReadinessProbe();
        using var controller = new InferenceServerController(
            settings,
            runner,
            probe,
            externalScanner: NoExternalProcessScanner.Instance,
            checkPortAvailability: false,
            fileExists: _ => true,
            readinessTimeout: TimeSpan.FromSeconds(5),
            readinessPollInterval: TimeSpan.FromMilliseconds(5),
            stopGracePeriod: TimeSpan.FromMilliseconds(50));

        var countingSource = new ResetCountingSource();
        using var coordinator = new ServerTelemetryCoordinator(controller, countingSource, settings.Monitoring);

        settings.Monitoring.ApplyMode(MonitoringMode.Performance);
        Assert.Equal(1, Volatile.Read(ref countingSource.ResetCount));

        // Retain-statistics option: mode changes no longer reset the statistics.
        settings.Monitoring.ResetStatisticsOnModeChange = false;
        settings.Monitoring.ApplyMode(MonitoringMode.Minimal);
        Assert.Equal(1, Volatile.Read(ref countingSource.ResetCount));

        settings.Monitoring.ResetStatisticsOnModeChange = true;
        settings.Monitoring.ApplyMode(MonitoringMode.Custom);
        Assert.Equal(2, Volatile.Read(ref countingSource.ResetCount));
    }

    private sealed class ResetCountingSource : IServerTelemetrySource
    {
        public int ResetCount;

        public InferenceTelemetrySnapshot Latest => InferenceTelemetrySnapshot.Empty;

        public event System.Action<InferenceTelemetrySnapshot>? TelemetryUpdated
        {
            add { }
            remove { }
        }

        public void ProcessLine(ServerLogStream stream, string text)
        {
        }

        public void BeginInstance()
        {
        }

        public void EndInstance()
        {
        }

        public void ResetStatistics() => System.Threading.Interlocked.Increment(ref ResetCount);

        public void Dispose()
        {
        }
    }
}

/// <summary>
/// Regression tests for live throughput statistics: Min, Max and Avg must
/// populate while a request is still running, the average must be computed from
/// incremental token and timing differences, final timings must not
/// double-count live samples, Last must only change on completion, and resets
/// during active generation must establish a new measurement baseline.
/// </summary>
public sealed class LiveThroughputStatisticsTests
{
    private static void Feed(LlamaCppTelemetrySource source, params string[] lines)
    {
        foreach (var line in lines)
        {
            source.ProcessLine(ServerLogStream.StandardOutput, line);
        }
    }

    [Fact]
    public void MinMaxAndAvgPopulateBeforeRequestCompletionWhileLastWaitsForIt()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // A request in flight: cumulative generation measurements
        // (n_gen, tg) arrive repeatedly. tg is the request's cumulative average
        // rate, so the implied cumulative duration is n_gen / tg.
        Feed(source,
            "n_gen = 100, tg = 10.0 t/s, tg_3s = 10.0 t/s, task 5",
            "n_gen = 300, tg = 20.0 t/s, tg_3s = 20.0 t/s, task 5",
            "n_gen = 600, tg = 30.0 t/s, tg_3s = 30.0 t/s, task 5");

        var statistics = source.Latest.GenerationStatistics;

        // Requirement 1: Min, Max and Avg are populated before completion and
        // describe the historical extrema of the incremental measurement
        // population: the incremental deltas are 200 tok / 5 s (40 tok/s) and
        // 300 tok / 5 s (60 tok/s), so Min = 40 and Max = 60 are retained while
        // the request is still running. The old behaviour reported a single
        // fluctuating live member rate, letting the displayed Max decrease.
        Assert.Equal(40d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(60d, statistics.MaximumTokensPerSecond!.Value, 3);
        // Requirement 3: incremental differences of the cumulative
        // measurements (implied duration = n_gen / tg): the deltas are
        // 200 tok / 5 s and 300 tok / 5 s → 500 tokens / 10 s = 50 tok/s.
        Assert.Equal(50d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(30d, statistics.CurrentTokensPerSecond!.Value, 3);
        Assert.True(statistics.MinimumTokensPerSecond!.Value <= statistics.AverageTokensPerSecond!.Value);
        Assert.True(statistics.AverageTokensPerSecond!.Value <= statistics.MaximumTokensPerSecond!.Value);

        // Requirement 5: Last remains unchanged until request completion.
        Assert.Null(statistics.LastRequestTokensPerSecond);
        Assert.Equal(0, statistics.CompletedPhases);

        // Requirement 4: the final timing supersedes the live estimates rather
        // than adding to them: (600 - 500 + 600) / (10 - 10 + 20) = 30 tok/s.
        Feed(source, "eval time = 20000.00 ms / 600 tokens (33.33 ms per token, 30.0 tokens per second), task 5");

        statistics = source.Latest.GenerationStatistics;
        Assert.Equal(30d, statistics.AverageTokensPerSecond!.Value, 3);
        // After completion the completed rate joins the extrema population, but
        // the historical live extrema are retained: Max stays at 60, Min becomes
        // the completed rate (30).
        Assert.Equal(30d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(60d, statistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(600, statistics.TotalTokens);
        Assert.Equal(20d, statistics.TotalDurationSeconds, 3);
        Assert.Equal(1, statistics.CompletedPhases);
        Assert.Equal(30d, statistics.LastRequestTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void MinAndMaxTrackFluctuatingLiveThroughput()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // The first cumulative measurement only establishes the per-slot
        // baseline: there is no incremental measurement yet, so the extrema
        // are unavailable rather than fabricated.
        Feed(source, "n_gen = 100, tg = 50.0 t/s, tg_3s = 50.0 t/s, task 6");
        Assert.Null(source.Latest.GenerationStatistics.MinimumTokensPerSecond);
        Assert.Null(source.Latest.GenerationStatistics.MaximumTokensPerSecond);
        Assert.Equal(50d, source.Latest.GenerationStatistics.CurrentTokensPerSecond!.Value, 3);

        // The incremental rate of this interval is 100 tokens over 3 implied
        // seconds (100/50 = 2 s → 200/40 = 5 s implied): delta 100 tok / 3 s
        // = 33.333 tok/s, retained as both the current Min and Max.
        Feed(source, "n_gen = 200, tg = 40.0 t/s, tg_3s = 40.0 t/s, task 6");
        Assert.Equal(33.333d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 2);
        Assert.Equal(33.333d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 2);
        Assert.Equal(33.333d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 2);

        // A slower interval adds a lower incremental measurement: 350/30 ≈
        // 11.667 s implied → delta 150 tok / 6.667 s = 22.5 tok/s. The
        // historical maximum is retained at 33.333 — Max must never decrease —
        // while the average falls to 250 tok / 9.667 s ≈ 25.862 tok/s.
        Feed(source, "n_gen = 350, tg = 30.0 t/s, tg_3s = 30.0 t/s, task 6");
        Assert.Equal(22.5d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 2);
        Assert.Equal(33.333d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 2);
        Assert.Equal(25.862d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 2);

        // A non-monotonic cumulative measurement (600 tokens at 60 t/s implies
        // only 10 s, less than the previous 11.667 s) re-establishes the
        // baseline instead of producing a fabricated negative delta; the
        // statistics are retained unchanged.
        Feed(source, "n_gen = 600, tg = 60.0 t/s, tg_3s = 60.0 t/s, task 6");
        Assert.Equal(22.5d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 2);
        Assert.Equal(33.333d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 2);

        // A still slower interval adds 100 tok / 10 s = 10 tok/s: the historical
        // minimum ratchets down to 10 while the historical maximum stays at
        // 33.333; the average is 350 tok / 19.667 s ≈ 17.797 tok/s.
        Feed(source, "n_gen = 700, tg = 35.0 t/s, tg_3s = 35.0 t/s, task 6");
        Assert.Equal(10d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 2);
        Assert.Equal(33.333d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 2);
        Assert.Equal(17.797d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 2);
        Assert.True(source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value
            <= source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value);
        Assert.True(source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value
            <= source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value);
    }

    [Fact]
    public void PromptProcessingAverageUsesIncrementalTokenAndTimingDataWhileRunning()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // The live prompt line reports cumulative tokens and cumulative elapsed
        // time ("t = N s"): incremental differences feed the average.
        Feed(source,
            "prompt processing, n_tokens = 100, progress = 0.50, t = 1.00 s / 100.0 tokens per second",
            "prompt processing, n_tokens = 300, progress = 1.00, t = 3.00 s / 100.0 tokens per second");

        var statistics = source.Latest.PromptProcessingStatistics;
        Assert.Equal(100d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Null(statistics.LastRequestTokensPerSecond);
        Assert.Equal(0, statistics.CompletedPhases);

        // The completed prompt timing supersedes the live estimate:
        // (200 - 200 + 3482) / (2 - 2 + 6.50182) = 535.54 tok/s.
        Feed(source, "prompt eval time = 6501.82 ms / 3482 tokens (1.87 ms per token, 535.54 tokens per second)");
        Assert.Equal(535.54d, source.Latest.PromptProcessingStatistics.AverageTokensPerSecond!.Value, 1);
        Assert.Equal(1, source.Latest.PromptProcessingStatistics.CompletedPhases);
    }

    [Fact]
    public void StatisticsSurviveIdleTransitionsAfterLiveMeasurements()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        Feed(source,
            "n_gen = 100, tg = 10.0 t/s, tg_3s = 10.0 t/s, task 7",
            "n_gen = 500, tg = 25.0 t/s, tg_3s = 25.0 t/s, task 7");
        var live = source.Latest.GenerationStatistics;
        // Min and Max operate on the same population as Avg: the incremental
        // measurement deltas (implied durations 10 s then 20 s → 400 tok / 10 s
        // = 40 tok/s). The raw cumulative backend rates (10 and 25 t/s) are no
        // longer used for Min/Max — that mixed population caused Avg to escape
        // [Min, Max].
        Assert.Equal(40d, live.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(40d, live.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(40d, live.AverageTokensPerSecond!.Value, 3);

        source.EndInstance();

        // Requirement 6: all historical statistics survive the idle transition;
        // only the Current value becomes unavailable.
        var idle = source.Latest.GenerationStatistics;
        Assert.Null(idle.CurrentTokensPerSecond);
        Assert.Equal(40d, idle.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(40d, idle.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(40d, idle.AverageTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void ResetDuringActiveGenerationEstablishesANewMeasurementBaseline()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // A request is already generating: the first live sample would count
        // 100 tokens / 10 s from the request start if the baseline were not
        // re-established by the reset.
        Feed(source, "n_gen = 100, tg = 10.0 t/s, tg_3s = 10.0 t/s, task 8");
        source.ResetStatistics();

        // Requirement 7: after the reset, only post-reset measurements count.
        Feed(source,
            "n_gen = 400, tg = 20.0 t/s, tg_3s = 20.0 t/s, task 8",
            "n_gen = 700, tg = 23.333333 t/s, tg_3s = 23.333333 t/s, task 8");

        var statistics = source.Latest.GenerationStatistics;
        Assert.Equal(0, statistics.CompletedPhases);
        Assert.Null(statistics.LastRequestTokensPerSecond);

        // Implied durations after the reset baseline (100 tok / 10 s):
        // 400/20 = 20 s → delta 300 tok / 10 s; 700/23.333333 ≈ 30 s → delta
        // 300 tok / 10 s. Average = 600 / 20 = 30 tok/s. Counting the pre-reset
        // tokens would instead yield 700 / 30 ≈ 23.33 tok/s. Min and Max share
        // the same population as Avg: the single live member rate is 30 tok/s.
        Assert.Equal(30d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(30d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(30d, statistics.MaximumTokensPerSecond!.Value, 3);

        // The final timing names the request that spanned the reset boundary.
        // Its full-request throughput (700 tok / 30 s ≈ 23.33 tok/s) must NOT
        // repopulate the post-reset Min/Max/Avg window: Avg stays at the valid
        // post-reset estimate (30 tok/s), no completed phase is counted, and
        // only Last reports the completed request's throughput.
        Feed(source, "eval time = 30000.00 ms / 700 tokens (42.86 ms per token, 23.33 tokens per second), task 8");
        var afterFinal = source.Latest.GenerationStatistics;
        Assert.Equal(30d, afterFinal.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(30d, afterFinal.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(30d, afterFinal.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(0, afterFinal.CompletedPhases);
        Assert.Equal(23.333333d, afterFinal.LastRequestTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void ConcurrentSlotsKeepIndependentLiveAccountingAndReconcilePerRequest()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        Feed(source,
            "slot print_timing: id 0 | task 11 | n_gen = 100, tg = 10.0 t/s, tg_3s = 10.0 t/s",
            "slot print_timing: id 2 | task 22 | n_gen = 1000, tg = 100.0 t/s, tg_3s = 100.0 t/s",
            "slot print_timing: id 0 | task 11 | n_gen = 300, tg = 20.0 t/s, tg_3s = 20.0 t/s",
            "slot print_timing: id 2 | task 22 | n_gen = 1500, tg = 50.0 t/s, tg_3s = 50.0 t/s");

        // Each slot's cumulative measurement produces its own incremental delta
        // against its own baseline: slot 0: 200 tok / 5 s (10 → 15 implied s);
        // slot 2: 500 tok / 20 s (10 → 30 implied s) → 700 tok / 25 s = 28 tok/s.
        Assert.Equal(28d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(70d, source.Latest.GenerationStatistics.CurrentTokensPerSecond!.Value, 3);

        // Completing one slot's request reconciles only that request's live
        // estimates; the other slot's live accounting is untouched.
        Feed(source, "slot release: id 0 | task 11 | stop processing: n_tokens = 100, truncated = 0");
        Feed(source, "eval time = 10000.00 ms / 200 tokens (50.00 ms per token, 20.0 tokens per second), task 11");

        var statistics = source.Latest.GenerationStatistics;
        // (700 - 200 + 200) / (25 - 5 + 10) = 700 / 30 ≈ 23.333 tok/s.
        Assert.Equal(23.333333d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(1, statistics.CompletedPhases);
        Assert.Equal(20d, statistics.LastRequestTokensPerSecond!.Value, 3);

        // Slot 2 is still live and independent: its baseline continues to accrue
        // (2000 tok at 50 t/s implies 40 s → a 500 tok / 10 s delta).
        Feed(source, "slot print_timing: id 2 | task 22 | n_gen = 2000, tg = 50.0 t/s, tg_3s = 50.0 t/s");
        // (700 + 500) / (30 + 10) = 1200 / 40 = 30 tok/s.
        Assert.Equal(30d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(50d, source.Latest.Slots.First(s => s.SlotId == 2).LiveGenerationTokensPerSecond!.Value, 3);
        Assert.Null(source.Latest.Slots.First(s => s.SlotId == 0).LiveGenerationTokensPerSecond);
    }
}