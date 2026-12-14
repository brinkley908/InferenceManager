using InferenceManager.Core;
using InferenceManager.Infrastructure.LlamaCpp;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Regression tests for the historical extrema retention defect observed during
/// real Linux inference: Min, Max and Avg appeared to represent a single running
/// measurement instead of the historical incremental observations, so the
/// displayed maximum decreased (50.7 → 50.2) during continuous sampling of one
/// active request, and the entire live measurement history collapsed into the
/// single completed-request average at completion.
/// <para>
/// Corrected methodology: every valid incremental throughput measurement observed
/// since the statistics reset is ratcheted into the historical extrema — the
/// minimum never increases and the maximum never decreases during continuous
/// sampling — while the average remains total valid incremental tokens divided by
/// total valid incremental duration over exactly the same population.
/// Each test verifies retention numerically after every observation.
/// </para>
/// </summary>
public sealed class HistoricalExtremaRetentionTests
{
    private static void Feed(LlamaCppTelemetrySource source, params string[] lines)
    {
        foreach (var line in lines)
        {
            source.ProcessLine(ServerLogStream.StandardOutput, line);
        }
    }

    /// <summary>
    /// Deliberately varying incremental generation throughput across several
    /// successive observations within ONE request: the first cumulative sample
    /// only establishes the baseline, then each subsequent sample's incremental
    /// rate is retained as a historical extremum.
    /// </summary>
    [Fact]
    public void GenerationHistoricalExtremaRetainAcrossSuccessiveVaryingSamples()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // Implied cumulative durations (n_gen / tg): 10 s baseline, 20 s, 40 s,
        // 50 s, 75 s → incremental rates 60, 35, 80 and 16 tok/s.
        Feed(source, "n_gen = 500, tg = 50.0 t/s, tg_3s = 50.0 t/s, task 70");
        Assert.Null(source.Latest.GenerationStatistics.MinimumTokensPerSecond);
        Assert.Null(source.Latest.GenerationStatistics.MaximumTokensPerSecond);
        Assert.Null(source.Latest.GenerationStatistics.AverageTokensPerSecond);

        // Delta: 600 tok / 10 s = 60 tok/s.
        Feed(source, "n_gen = 1100, tg = 55.0 t/s, tg_3s = 55.0 t/s, task 70");
        Assert.Equal(60d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(60d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(60d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);

        // A slower interval (35 tok/s) lowers the minimum but must NOT reduce
        // the retained maximum.
        Feed(source, "n_gen = 1800, tg = 45.0 t/s, tg_3s = 45.0 t/s, task 70");
        Assert.Equal(35d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(60d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 3);
        // Token-weighted: (600 + 700) / (10 + 20) = 43.333 tok/s.
        Assert.Equal(1300d / 30d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);
        Assert.True(source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value
            <= source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value);
        Assert.True(source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value
            <= source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value);

        // A faster interval (80 tok/s) raises the maximum but must NOT increase
        // the retained minimum.
        Feed(source, "n_gen = 2600, tg = 52.0 t/s, tg_3s = 52.0 t/s, task 70");
        Assert.Equal(35d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(80d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(2100d / 40d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);

        // An even slower interval (16 tok/s) lowers the minimum; the maximum is
        // still retained unchanged.
        Feed(source, "n_gen = 3000, tg = 40.0 t/s, tg_3s = 40.0 t/s, task 70");
        Assert.Equal(16d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(80d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(2500d / 65d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);
        Assert.True(source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value
            <= source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value);
        Assert.True(source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value
            <= source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value);
    }

    /// <summary>
    /// The same retention requirement for prompt processing: the backend reports
    /// genuine cumulative timing ("t = N s"), so the incremental deltas are exact
    /// backend timings.
    /// </summary>
    [Fact]
    public void PromptProcessingHistoricalExtremaRetainAcrossSuccessiveVaryingSamples()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // Cumulative (tokens, seconds): (200, 1.0) baseline, (600, 2.0),
        // (1000, 4.0), (1500, 4.5), (1900, 8.5) → incremental rates 400, 200,
        // 1000 and 100 tok/s.
        Feed(source, "prompt processing, n_tokens = 200, progress = 0.10, t = 1.00 s / 200.0 tokens per second");
        Assert.Null(source.Latest.PromptProcessingStatistics.MinimumTokensPerSecond);
        Assert.Null(source.Latest.PromptProcessingStatistics.MaximumTokensPerSecond);
        Assert.Null(source.Latest.PromptProcessingStatistics.AverageTokensPerSecond);

        Feed(source, "prompt processing, n_tokens = 600, progress = 0.30, t = 2.00 s / 400.0 tokens per second");
        Assert.Equal(400d, source.Latest.PromptProcessingStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(400d, source.Latest.PromptProcessingStatistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(400d, source.Latest.PromptProcessingStatistics.AverageTokensPerSecond!.Value, 3);

        // Slower interval (200 tok/s): minimum drops, maximum is retained.
        Feed(source, "prompt processing, n_tokens = 1000, progress = 0.50, t = 4.00 s / 250.0 tokens per second");
        Assert.Equal(200d, source.Latest.PromptProcessingStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(400d, source.Latest.PromptProcessingStatistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(800d / 3d, source.Latest.PromptProcessingStatistics.AverageTokensPerSecond!.Value, 3);

        // Much faster interval (1000 tok/s): maximum rises, minimum is retained.
        Feed(source, "prompt processing, n_tokens = 1500, progress = 0.75, t = 4.50 s / 1100.0 tokens per second");
        Assert.Equal(200d, source.Latest.PromptProcessingStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(1000d, source.Latest.PromptProcessingStatistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(1300d / 3.5d, source.Latest.PromptProcessingStatistics.AverageTokensPerSecond!.Value, 3);
        Assert.True(source.Latest.PromptProcessingStatistics.MinimumTokensPerSecond!.Value
            <= source.Latest.PromptProcessingStatistics.AverageTokensPerSecond!.Value);
        Assert.True(source.Latest.PromptProcessingStatistics.AverageTokensPerSecond!.Value
            <= source.Latest.PromptProcessingStatistics.MaximumTokensPerSecond!.Value);

        // Slowest interval (100 tok/s): minimum ratchets down, maximum retained.
        Feed(source, "prompt processing, n_tokens = 1900, progress = 0.95, t = 8.50 s / 118.0 tokens per second");
        Assert.Equal(100d, source.Latest.PromptProcessingStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(1000d, source.Latest.PromptProcessingStatistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(1700d / 7.5d, source.Latest.PromptProcessingStatistics.AverageTokensPerSecond!.Value, 3);

        // The exact completed prompt timing (1900 tok / 8.5 s = 223.53 tok/s)
        // reconciles the average; the historical extrema are retained.
        Feed(source, "prompt eval time = 8500.00 ms / 1900 tokens (4.47 ms per token, 223.53 tokens per second)");
        var statistics = source.Latest.PromptProcessingStatistics;
        Assert.Equal(1900d / 8.5d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(100d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(1000d, statistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(1, statistics.CompletedPhases);
        Assert.Equal(1900d / 8.5d, statistics.LastRequestTokensPerSecond!.Value, 3);
    }

    /// <summary>
    /// Mid-request reset: the extrema restart from the post-reset measurement
    /// population, and historical retention then applies within the new window.
    /// </summary>
    [Fact]
    public void MidRequestResetRestartsExtremaAndRetentionAppliesToTheNewWindow()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // Baseline only: 500 tok / 10 s implied.
        Feed(source, "n_gen = 500, tg = 50.0 t/s, tg_3s = 50.0 t/s, task 72");
        source.ResetStatistics();

        // Post-reset deltas: 400 tok / 10 s (40), 500 tok / 20 s (25) and
        // 500 tok / 7.5 s (66.667). Implied durations: 20 s, 40 s, 47.5 s.
        Feed(source, "n_gen = 900, tg = 45.0 t/s, tg_3s = 45.0 t/s, task 72");
        Assert.Equal(40d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(40d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 3);

        Feed(source, "n_gen = 1400, tg = 35.0 t/s, tg_3s = 35.0 t/s, task 72");
        Assert.Equal(25d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(40d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(900d / 30d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);

        Feed(source, "n_gen = 1900, tg = 40.0 t/s, tg_3s = 40.0 t/s, task 72");
        Assert.Equal(25d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(200d / 3d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(1400d / 37.5d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);
        Assert.True(source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value
            <= source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value);
        Assert.True(source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value
            <= source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value);

        // The request spans the reset boundary at completion: its full-request
        // timing does not repopulate the post-reset window; only Last reports it.
        Feed(source, "eval time = 47500.00 ms / 1900 tokens (25.00 ms per token, 40.0 tokens per second), task 72");
        var statistics = source.Latest.GenerationStatistics;
        Assert.Equal(25d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(200d / 3d, statistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(1400d / 37.5d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(0, statistics.CompletedPhases);
        Assert.Equal(40d, statistics.LastRequestTokensPerSecond!.Value, 3);
    }

    /// <summary>
    /// Final completion must not collapse the live measurement history into the
    /// single completed-request average: the historical extrema are retained, and
    /// the completed-request average and Last describe the exact full-request
    /// timing.
    /// </summary>
    [Fact]
    public void FinalCompletionRetainsHistoricalExtremaAndExposesExactRateViaLast()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // Implied durations 10 s (baseline), 20 s, 40 s → deltas 600 tok / 10 s
        // (60) and 700 tok / 20 s (35).
        Feed(source,
            "n_gen = 500, tg = 50.0 t/s, tg_3s = 50.0 t/s, task 71",
            "n_gen = 1100, tg = 55.0 t/s, tg_3s = 55.0 t/s, task 71",
            "n_gen = 1800, tg = 45.0 t/s, tg_3s = 45.0 t/s, task 71");
        Assert.Equal(35d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(60d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(1300d / 30d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);

        // The exact completed-phase timing (1800 tok / 40 s = 45 tok/s)
        // reconciles the average, but the historical extrema are retained.
        Feed(source, "eval time = 40000.00 ms / 1800 tokens (22.22 ms per token, 45.0 tokens per second), task 71");
        var statistics = source.Latest.GenerationStatistics;
        Assert.Equal(45d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(35d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(60d, statistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(45d, statistics.LastRequestTokensPerSecond!.Value, 3);
        Assert.Equal(1, statistics.CompletedPhases);
        Assert.Equal(1800, statistics.TotalTokens);
        Assert.Equal(40d, statistics.TotalDurationSeconds, 3);
    }

    /// <summary>
    /// Concurrent slots: each slot's incremental measurements join the pooled
    /// historical extrema; retention holds across pooled successive observations.
    /// </summary>
    [Fact]
    public void ConcurrentSlotsPoolHistoricalExtremaWithRetention()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // Slot 0 baseline: 500/50 = 10 s implied. Slot 2 baseline: 200/20 =
        // 10 s implied.
        Feed(source,
            "slot print_timing: id 0 | task 80 | n_gen = 500, tg = 50.0 t/s, tg_3s = 50.0 t/s",
            "slot print_timing: id 2 | task 90 | n_gen = 200, tg = 20.0 t/s, tg_3s = 20.0 t/s");

        // Slot 0: 1100/55 = 20 s → delta 600 tok / 10 s = 60 tok/s.
        // Slot 2: 400/25 = 16 s → delta 200 tok / 6 s = 33.333 tok/s.
        Feed(source,
            "slot print_timing: id 0 | task 80 | n_gen = 1100, tg = 55.0 t/s, tg_3s = 55.0 t/s",
            "slot print_timing: id 2 | task 90 | n_gen = 400, tg = 25.0 t/s, tg_3s = 25.0 t/s");
        Assert.Equal(200d / 6d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(60d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(800d / 16d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);

        // Slot 0 slows: 1700/42.5 = 40 s → delta 600 tok / 20 s = 30 tok/s.
        // The pooled maximum (60) is retained despite the slower slot-0 sample.
        Feed(source, "slot print_timing: id 0 | task 80 | n_gen = 1700, tg = 42.5 t/s, tg_3s = 42.5 t/s");
        Assert.Equal(30d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(60d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(1400d / 36d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);

        // Slot 2 speeds up: 600/30 = 20 s → delta 200 tok / 4 s = 50 tok/s.
        // The pooled extrema retain the historical range.
        Feed(source, "slot print_timing: id 2 | task 90 | n_gen = 600, tg = 30.0 t/s, tg_3s = 30.0 t/s");
        Assert.Equal(30d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(60d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(1600d / 40d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);
    }

    /// <summary>
    /// Regression fixture reproducing the observed live defect: consecutive
    /// generation measurements of 51.5, 51.2 and 50.7 t/s within one active
    /// request after a single statistics reset. Under the old methodology the
    /// displayed maximum decreased (50.7 → 50.2) as the single live member rate
    /// drifted; the historical extrema must now be retained instead.
    /// </summary>
    [Fact]
    public void ObservedLiveDefectFixture_MaximumNeverDecreasesDuringSampling()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // Observed sequence of cumulative generation measurements. Implied
        // durations: 515/51.5 = 10 s (baseline), 1024/51.2 = 20 s, 1521/50.7 =
        // 30 s → incremental rates 50.9 and 49.7 tok/s.
        Feed(source, "n_gen = 515, tg = 51.5 t/s, tg_3s = 51.5 t/s, task 90");
        Assert.Null(source.Latest.GenerationStatistics.MaximumTokensPerSecond);

        Feed(source, "n_gen = 1024, tg = 51.2 t/s, tg_3s = 51.2 t/s, task 90");
        Assert.Equal(509d / 10d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(509d / 10d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 3);

        // The observed defect: under the old methodology the displayed Max
        // decreased here (the live member rate drifted to 50.2). The historical
        // maximum must be retained.
        Feed(source, "n_gen = 1521, tg = 50.7 t/s, tg_3s = 50.7 t/s, task 90");
        Assert.Equal(497d / 10d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(509d / 10d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(1006d / 20d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);

        // A faster interval (2000/62.5 = 32 s → 479 tok / 2 s = 239.5 tok/s)
        // widens the range upward without touching the retained minimum, and a
        // slower interval (2400/40 = 60 s → 400 tok / 28 s ≈ 14.286 tok/s)
        // widens it downward without reducing the retained maximum.
        Feed(source, "n_gen = 2000, tg = 62.5 t/s, tg_3s = 62.5 t/s, task 90");
        Assert.Equal(497d / 10d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(479d / 2d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 3);

        Feed(source, "n_gen = 2400, tg = 40.0 t/s, tg_3s = 40.0 t/s, task 90");
        Assert.Equal(400d / 28d, source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(479d / 2d, source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value, 3);
        // Deltas so far: 509/10 s, 497/10 s, 479/2 s, 400/28 s.
        Assert.Equal(1885d / 50d, source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value, 3);
        Assert.True(source.Latest.GenerationStatistics.MinimumTokensPerSecond!.Value
            <= source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value);
        Assert.True(source.Latest.GenerationStatistics.AverageTokensPerSecond!.Value
            <= source.Latest.GenerationStatistics.MaximumTokensPerSecond!.Value);

        // Completion: the exact full-request timing (2400 tok / 60 s = 40 tok/s)
        // reconciles the average; the historical extrema are retained, and Last
        // exposes the exact completed-request rate.
        Feed(source, "eval time = 60000.00 ms / 2400 tokens (25.00 ms per token, 40.0 tokens per second), task 90");
        var statistics = source.Latest.GenerationStatistics;
        Assert.Equal(40d, statistics.AverageTokensPerSecond!.Value, 3);
        Assert.Equal(400d / 28d, statistics.MinimumTokensPerSecond!.Value, 3);
        Assert.Equal(479d / 2d, statistics.MaximumTokensPerSecond!.Value, 3);
        Assert.Equal(40d, statistics.LastRequestTokensPerSecond!.Value, 3);
        Assert.Equal(1, statistics.CompletedPhases);
    }
}