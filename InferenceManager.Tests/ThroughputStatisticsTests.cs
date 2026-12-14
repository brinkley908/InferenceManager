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