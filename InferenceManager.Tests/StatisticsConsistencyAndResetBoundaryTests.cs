using InferenceManager.Core;
using InferenceManager.Infrastructure.LlamaCpp;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Regression tests for the two live-acceptance defects:
/// (1) statistical inconsistency — Min/Max previously tracked the raw cumulative
/// backend-reported rates while Avg tracked incremental token/time deltas, so
/// Avg could fall below Min or exceed Max; and
/// (2) final timing reconciliation violating the reset boundary — delayed or
/// duplicate completion lines for pre-reset requests repopulated the post-reset
/// Min/Max/Avg window.
/// All assertions verify numerical correctness (exact expected rates and the
/// Min ≤ Avg ≤ Max invariant), not merely that fields are populated.
/// </summary>
public sealed class StatisticsConsistencyAndResetBoundaryTests
{
    private static void Feed(LlamaCppTelemetrySource source, params string[] lines)
    {
        foreach (var line in lines)
        {
            source.ProcessLine(ServerLogStream.StandardOutput, line);
        }
    }

    private static void AssertConsistent(InferenceManager.Core.ThroughputStatistics statistics)
    {
        Assert.NotNull(statistics.MinimumTokensPerSecond);
        Assert.NotNull(statistics.MaximumTokensPerSecond);
        Assert.NotNull(statistics.AverageTokensPerSecond);
        Assert.True(statistics.MinimumTokensPerSecond!.Value <= statistics.AverageTokensPerSecond!.Value + 1e-9,
            $"Min {statistics.MinimumTokensPerSecond} must not exceed Avg {statistics.AverageTokensPerSecond}.");
        Assert.True(statistics.AverageTokensPerSecond!.Value <= statistics.MaximumTokensPerSecond!.Value + 1e-9,
            $"Avg {statistics.AverageTokensPerSecond} must not exceed Max {statistics.MaximumTokensPerSecond}.");
    }

    [Fact]
    public void AveragePreviouslyBelowMinimumIsNowConsistent()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // A sharply decelerating request. The old methodology reported Min from
        // the raw cumulative backend rates while Avg tracked the incremental
        // deltas, so Avg could fall below Min. Now every statistic describes the
        // single incremental measurement population.
        Feed(source,
            "n_gen = 100, tg = 50.0 t/s, tg_3s = 50.0 t/s, task 30",
            "n_gen = 200, tg = 10.0 t/s, tg_3s = 10.0 t/s, task 30",
            "n_gen = 300, tg = 5.0 t/s, tg_3s = 5.0 t/s, task 30");

        var statistics = source.Latest.GenerationStatistics;
        // Implied durations: 2 s, 20 s, 60 s → deltas 100 tok / 18 s (5.556
        // tok/s) and 100 tok / 40 s (2.5 tok/s) → average 200 tok / 58 s =
        // 3.448 tok/s. The historical extrema retain both incremental
        // measurements: Min = 2.5 and Max = 5.556.
        Assert.Equal(200d / 58d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(2.5d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(100d / 18d, statistics.MaximumTokensPerSecond!.Value, 3);
        AssertConsistent(statistics);

        // Current retains its documented latest backend-reported semantics: the
        // raw 5.0 t/s report is a live value, not a statistical population member.
        Assert.Equal(5.0d, statistics.CurrentTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void AveragePreviouslyAboveMaximumIsNowConsistent()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // A steadily accelerating request. The old methodology reported Max from
        // the raw cumulative backend rates (20.0) while Avg tracked the
        // incremental deltas, so Avg exceeded Max. Now Min, Max and Avg share one
        // population.
        Feed(source,
            "n_gen = 100, tg = 10.0 t/s, tg_3s = 10.0 t/s, task 31",
            "n_gen = 240, tg = 12.0 t/s, tg_3s = 12.0 t/s, task 31",
            "n_gen = 450, tg = 15.0 t/s, tg_3s = 15.0 t/s, task 31",
            "n_gen = 800, tg = 20.0 t/s, tg_3s = 20.0 t/s, task 31");

        var statistics = source.Latest.GenerationStatistics;
        // Implied durations: 10 s, 20 s, 30 s, 40 s → deltas 140 tok / 10 s
        // (14), 210 tok / 10 s (21) and 350 tok / 10 s (35). The historical
        // extrema retain the extremes of the incremental population.
        Assert.Equal(700d / 30d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(14d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(35d, statistics.MaximumTokensPerSecond!.Value, 3);
        AssertConsistent(statistics);
        Assert.Equal(20.0d, statistics.CurrentTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void VaryingIncrementalPromptProcessingRatesRemainConsistent()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // Prompt processing progress lines carry the genuine cumulative timing
        // ("t = N s"), so the incremental deltas are exact backend timings.
        Feed(source,
            "prompt processing, n_tokens = 100, progress = 0.10, t = 0.50 s / 200.0 tokens per second",
            "prompt processing, n_tokens = 500, progress = 0.50, t = 2.00 s / 250.0 tokens per second",
            "prompt processing, n_tokens = 900, progress = 0.90, t = 5.00 s / 180.0 tokens per second");

        var statistics = source.Latest.PromptProcessingStatistics;
        // Deltas: 400 tok / 1.5 s (266.67) and 400 tok / 3 s (133.33) →
        // average 800 tok / 4.5 s = 177.78, with both incremental extremes
        // retained as historical extrema.
        Assert.Equal(800d / 4.5d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(400d / 3d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(400d / 1.5d, statistics.MaximumTokensPerSecond!.Value, 3);
        AssertConsistent(statistics);
        Assert.Equal(0, statistics.CompletedPhases);

        // The completed phase's exact timing supersedes the live estimate in the
        // average, while the historical incremental extrema are retained.
        Feed(source, "prompt eval time = 5500.00 ms / 1000 tokens (5.50 ms per token, 181.82 tokens per second)");
        statistics = source.Latest.PromptProcessingStatistics;
        Assert.Equal(1000d / 5.5d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(400d / 3d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(400d / 1.5d, statistics.MaximumTokensPerSecond!.Value, 3);
        AssertConsistent(statistics);
        Assert.Equal(1, statistics.CompletedPhases);
        Assert.Equal(1000d / 5.5d, statistics.LastRequestTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void ResetDuringActiveGenerationThenFinalCompletionKeepsPostResetWindow()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // A request is mid-generation when Reset Statistics is selected.
        Feed(source, "n_gen = 1000, tg = 50.0 t/s, tg_3s = 50.0 t/s, task 40");
        source.ResetStatistics();

        // Only post-reset incremental measurements may count.
        Feed(source,
            "n_gen = 1400, tg = 40.0 t/s, tg_3s = 40.0 t/s, task 40",
            "n_gen = 1900, tg = 50.0 t/s, tg_3s = 50.0 t/s, task 40");

        var statistics = source.Latest.GenerationStatistics;
        // Implied durations: 20 s, 35 s, 38 s → deltas 400 tok / 15 s (26.667)
        // and 500 tok / 3 s (166.667) → average 900 tok / 18 s = 50 tok/s,
        // with both post-reset incremental extremes retained.
        Assert.Equal(50d, statistics.AverageTokensPerSecond!.Value, 3);
        AssertConsistent(statistics);
        Assert.Equal(400d / 15d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(500d / 3d, statistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(0, statistics.CompletedPhases);
        Assert.Null(statistics.LastRequestTokensPerSecond);

        // The request completes after the reset, but its final timing describes
        // the full request (including pre-reset tokens). It must not repopulate
        // the post-reset window: Avg stays at the valid post-reset estimate and
        // only Last reports the completed-request throughput.
        Feed(source, "eval time = 25000.00 ms / 1900 tokens (13.16 ms per token, 76.0 tokens per second), task 40");

        statistics = source.Latest.GenerationStatistics;
        Assert.Equal(50d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(400d / 15d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(500d / 3d, statistics.MaximumTokensPerSecond!.Value, 3);
        AssertConsistent(statistics);
        Assert.Equal(0, statistics.CompletedPhases);
        Assert.Equal(76.0d, statistics.LastRequestTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void DelayedPromptCompletionForAPhaseCompletedBeforeResetIsNotCounted()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        Feed(source,
            "prompt processing, n_tokens = 200, progress = 0.25, t = 1.00 s / 200.0 tokens per second",
            "prompt processing, n_tokens = 800, progress = 0.90, t = 3.00 s / 266.67 tokens per second");
        Assert.Equal(600d / 2d, source.Latest.PromptProcessingStatistics.AverageTokensPerSecond!.Value, 3);

        // The prompt phase completes with an exact backend timing and is counted.
        Feed(source, "prompt eval time = 3000.00 ms / 900 tokens (3.33 ms per token, 300.0 tokens per second)");
        Assert.Equal(300d, source.Latest.PromptProcessingStatistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(1, source.Latest.PromptProcessingStatistics.CompletedPhases);

        // Reset while generation (a different phase) is still active. The
        // completed prompt phase must never repopulate its statistics.
        source.ResetStatistics();
        Assert.Null(source.Latest.PromptProcessingStatistics.AverageTokensPerSecond);
        Assert.Equal(0, source.Latest.PromptProcessingStatistics.CompletedPhases);

        // A delayed duplicate of the pre-reset prompt timing arrives after the
        // reset: it updates only Last (documented completed-request semantics)
        // and never Min/Max/Avg.
        Feed(source, "prompt eval time = 3000.00 ms / 900 tokens (3.33 ms per token, 300.0 tokens per second)");
        var statistics = source.Latest.PromptProcessingStatistics;
        Assert.Null(statistics.AverageTokensPerSecond);
        Assert.Null(statistics.MinimumTokensPerSecond);
        Assert.Null(statistics.MaximumTokensPerSecond);
        Assert.Equal(0, statistics.CompletedPhases);
        Assert.Equal(300d, statistics.LastRequestTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void MultipleResetsDuringOneRequestKeepOnlyPostResetMeasurements()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        Feed(source, "n_gen = 500, tg = 25.0 t/s, tg_3s = 25.0 t/s, task 44");
        source.ResetStatistics();

        // After reset #1 the cumulative baseline is retained: 700 tok at 28 t/s
        // implies 25 s → a 200 tok / 5 s delta.
        Feed(source, "n_gen = 700, tg = 28.0 t/s, tg_3s = 28.0 t/s, task 44");
        source.ResetStatistics();

        // After reset #2: 900 tok at 30 t/s implies 30 s → a 200 tok / 5 s delta.
        Feed(source, "n_gen = 900, tg = 30.0 t/s, tg_3s = 30.0 t/s, task 44");

        var statistics = source.Latest.GenerationStatistics;
        // Only the two post-reset deltas count: 400 tok / 10 s = 40 tok/s.
        Assert.Equal(40d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(40d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(40d, statistics.MaximumTokensPerSecond!.Value, 3);
        AssertConsistent(statistics);

        // The request completes after both resets: its full-request timing must
        // not repopulate the window; only Last reports it.
        Feed(source, "eval time = 30000.00 ms / 900 tokens (33.33 ms per token, 30.0 tokens per second), task 44");

        statistics = source.Latest.GenerationStatistics;
        Assert.Equal(40d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(40d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(40d, statistics.MaximumTokensPerSecond!.Value, 3);
        AssertConsistent(statistics);
        Assert.Equal(0, statistics.CompletedPhases);
        Assert.Equal(30.0d, statistics.LastRequestTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void ConcurrentSlotsSpanningDifferentResetBoundaries()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // Slot 0's request is in flight when the reset happens; slot 1's request
        // starts afterwards and therefore lies beyond the reset boundary.
        Feed(source, "slot print_timing: id 0 | task 50 | n_gen = 100, tg = 10.0 t/s, tg_3s = 10.0 t/s");
        source.ResetStatistics();

        // Slot 0 continues post-reset: implied durations 10 s → 20 s, so its
        // live member rate is 200 tok / 10 s = 20 tok/s.
        Feed(source, "slot print_timing: id 0 | task 50 | n_gen = 300, tg = 15.0 t/s, tg_3s = 15.0 t/s");

        // Slot 1 begins after the reset: 50 tok / 10 t/s implies 5 s, then
        // 400 tok / 20 t/s implies 20 s → member rate 350 tok / 15 s = 23.333.
        Feed(source,
            "slot print_timing: id 1 | task 60 | n_gen = 50, tg = 10.0 t/s, tg_3s = 10.0 t/s",
            "slot print_timing: id 1 | task 60 | n_gen = 400, tg = 20.0 t/s, tg_3s = 20.0 t/s");

        var statistics = source.Latest.GenerationStatistics;
        // Avg = (200 + 350) tok / (10 + 15) s = 22 tok/s; the per-slot live
        // member rates give distinct Min (20) and Max (23.333) — pooled across
        // slots, with Avg strictly between them.
        Assert.Equal(22d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(20d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(23.333333d, statistics.MaximumTokensPerSecond!.Value, 3);
        AssertConsistent(statistics);
        Assert.Equal(35d, statistics.CurrentTokensPerSecond!.Value, 3);
        Assert.Equal(0, statistics.CompletedPhases);

        // Slot 0's task completed before the reset (task 50 ≤ boundary 50): its
        // final timing must not repopulate the post-reset window.
        Feed(source, "eval time = 10000.00 ms / 300 tokens (33.33 ms per token, 30.0 tokens per second), task 50");
        statistics = source.Latest.GenerationStatistics;
        Assert.Equal(22d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(0, statistics.CompletedPhases);

        // Slot 1's task started after the reset (60 > boundary 50): its final
        // timing is counted and reconciles that request's live estimates only.
        Feed(source, "eval time = 20000.00 ms / 400 tokens (50.00 ms per token, 20.0 tokens per second), task 60");
        statistics = source.Latest.GenerationStatistics;
        // Slot 0 still live: 200 tok / 10 s; slot 1 completed: 400 tok / 20 s
        // → 600 tok / 30 s = 20 tok/s average. Min converges to the completed
        // rate (20) while the historical maximum (slot 1's 23.333 incremental
        // measurement) is retained — Max never decreases.
        Assert.Equal(20d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(20d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(23.333333d, statistics.MaximumTokensPerSecond!.Value, 3);
        AssertConsistent(statistics);
        Assert.Equal(1, statistics.CompletedPhases);
        Assert.Equal(20.0d, statistics.LastRequestTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void DuplicateCompletionMessagesAreCountedOnceAndStayFilteredAfterReset()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        Feed(source, "n_gen = 200, tg = 20.0 t/s, tg_3s = 20.0 t/s, task 51");
        Feed(source, "eval time = 20000.00 ms / 500 tokens (40.00 ms per token, 25.0 tokens per second), task 51");
        Assert.Equal(1, source.Latest.GenerationStatistics.CompletedPhases);
        Assert.Equal(25d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);

        // A duplicate of the same completion line is suppressed by task-id
        // attribution — counted exactly once.
        Feed(source, "eval time = 20000.00 ms / 500 tokens (40.00 ms per token, 25.0 tokens per second), task 51");
        Assert.Equal(1, source.Latest.GenerationStatistics.CompletedPhases);
        Assert.Equal(25d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);

        // After a reset, the same duplicated line must never repopulate the
        // post-reset window; only Last retains the completed-request value.
        source.ResetStatistics();
        Feed(source, "eval time = 20000.00 ms / 500 tokens (40.00 ms per token, 25.0 tokens per second), task 51");
        var statistics = source.Latest.GenerationStatistics;
        Assert.Equal(0, statistics.CompletedPhases);
        Assert.Null(statistics.AverageTokensPerSecond);
        Assert.Null(statistics.MinimumTokensPerSecond);
        Assert.Null(statistics.MaximumTokensPerSecond);
        Assert.Equal(25d, statistics.LastRequestTokensPerSecond!.Value, 3);
    }

    [Fact]
    public void IdleRetentionAndLastSemanticsArePreserved()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        Feed(source, "eval time = 10000.00 ms / 100 tokens (100.00 ms per token, 10.0 tokens per second), task 52");
        Assert.Equal(10d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);

        source.EndInstance();

        // Historical statistics and Last survive the idle transition; only the
        // live Current value becomes unavailable.
        var idle = source.Latest.GenerationStatistics;
        Assert.Null(idle.CurrentTokensPerSecond);
        Assert.Equal(10d, idle.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(10d, idle.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(10d, idle.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(10d, idle.LastRequestTokensPerSecond!.Value, 3);
        Assert.Equal(1, idle.CompletedPhases);

        // A new statistics window begins: Last is cleared with the rest of the
        // history and is only repopulated by a completed request.
        source.BeginInstance();
        Assert.Null(source.Latest.GenerationStatistics.LastRequestTokensPerSecond);
        Assert.Null(source.Latest.GenerationStatistics.AverageTokensPerSecond);
    }
}