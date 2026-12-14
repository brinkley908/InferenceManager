using System.Reflection;
using InferenceManager.Core;
using InferenceManager.Infrastructure.LlamaCpp;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Regression tests for live inference telemetry. Every fixture line below is an
/// observed llama.cpp output format captured from the real deployment; the
/// parsers must handle exactly these shapes and reject malformed variants
/// without throwing or fabricating measurements.
/// </summary>
public sealed class LlamaCppTelemetryParserTests
{
    // Observed reference lines (regression fixtures).
    private const string InitLine = "initializing, n_slots = 4, n_ctx_slot = 98304, kv_unified = 'true'";
    private const string PromptProcessingLine = "prompt processing, n_tokens = 3478, progress = 1.00, t = 6.41 s / 542.26 tokens per second";
    private const string GenerationLine = "n_gen = 150, tg = 49.56 t/s, tg_3s = 49.89 t/s";
    private const string PromptEvalLine = "prompt eval time = 6501.82 ms / 3482 tokens (1.87 ms per token, 535.54 tokens per second)";
    private const string EvalTimeLine = "eval time = 3855.20 ms / 192 tokens (20.18 ms per token, 49.54 tokens per second)";
    private const string StopProcessingLine = "stop processing: n_tokens = 57360, truncated = 0";
    private const string PrefixSimilarityLine = "selected slot by LCP similarity, f_sim_best = 0.948, f_keep = 1.000";
    private const string TaskProcessingLine = "processing task, is_child = 0";

    [Fact]
    public void LiveGenerationThroughputLineIsParsed()
    {
        var observations = LlamaCppTelemetryParser.Parse(GenerationLine);
        var generation = Assert.Single(observations, o => o is GenerationProgressLiveObservation)
            as GenerationProgressLiveObservation;

        Assert.NotNull(generation);
        Assert.Equal(49.56, generation.TokensPerSecond, 3);
        Assert.Equal(49.89, generation.RollingTokensPerSecond!.Value, 3);
        Assert.Equal(150L, generation.GeneratedTokens);
    }

    [Fact]
    public void LivePromptProcessingThroughputLineIsParsed()
    {
        var observations = LlamaCppTelemetryParser.Parse(PromptProcessingLine);
        var prompt = Assert.Single(observations, o => o is PromptProcessingLiveObservation)
            as PromptProcessingLiveObservation;

        Assert.NotNull(prompt);
        Assert.Equal(542.26, prompt.TokensPerSecond, 3);
        Assert.Equal(3478L, prompt.PromptTokens);
    }

    [Fact]
    public void PromptEvalLineIsNeverMistakenForGenerationEvalLine()
    {
        // "prompt eval time" contains "eval time"; only the prompt observation
        // may be produced for the prompt line.
        var promptObservations = LlamaCppTelemetryParser.Parse(PromptEvalLine);
        var promptEval = Assert.Single(promptObservations, o => o is PromptEvalCompletedObservation)
            as PromptEvalCompletedObservation;
        Assert.DoesNotContain(promptObservations, o => o is EvalCompletedObservation);

        Assert.NotNull(promptEval);
        Assert.Equal(535.54, promptEval.TokensPerSecond, 3);
        Assert.Equal(3482L, promptEval.Tokens);

        var evalObservations = LlamaCppTelemetryParser.Parse(EvalTimeLine);
        var eval = Assert.Single(evalObservations, o => o is EvalCompletedObservation)
            as EvalCompletedObservation;

        Assert.NotNull(eval);
        Assert.Equal(49.54, eval.TokensPerSecond, 3);
        Assert.Equal(192L, eval.Tokens);
    }

    [Fact]
    public void InitializationLineReportsConfiguredSlotsAndContextCapacity()
    {
        var observations = LlamaCppTelemetryParser.Parse(InitLine);
        var configured = Assert.Single(observations, o => o is SlotsConfiguredObservation)
            as SlotsConfiguredObservation;

        Assert.NotNull(configured);
        Assert.Equal(4, configured.SlotCount);
        Assert.Equal(98304L, configured.PerSlotContextTokens);
        Assert.True(configured.KvUnified);
    }

    [Fact]
    public void StopProcessingLineReportsContextOccupancyAndTruncation()
    {
        var notTruncated = LlamaCppTelemetryParser.Parse(StopProcessingLine);
        var stopped = Assert.Single(notTruncated, o => o is RequestStoppedObservation)
            as RequestStoppedObservation;

        Assert.NotNull(stopped);
        Assert.Equal(57360L, stopped.ContextTokens);
        Assert.False(stopped.Truncated);

        var truncated = LlamaCppTelemetryParser.Parse("stop processing: n_tokens = 100000, truncated = 1");
        var stoppedTruncated = Assert.Single(truncated, o => o is RequestStoppedObservation)
            as RequestStoppedObservation;

        Assert.NotNull(stoppedTruncated);
        Assert.True(stoppedTruncated.Truncated);
    }

    [Fact]
    public void PrefixSimilarityLineIsParsedWithoutInventingASlotIdentifier()
    {
        var observations = LlamaCppTelemetryParser.Parse(PrefixSimilarityLine);
        var similarity = Assert.Single(observations, o => o is PrefixSimilarityObservation)
            as PrefixSimilarityObservation;

        Assert.NotNull(similarity);
        Assert.Equal(0.948, similarity.BestSimilarity, 3);
        Assert.Equal(1.0, similarity.KeepRatio, 3);

        // "selected slot by LCP similarity" must not be misparsed as "slot 0"-style attribution.
        Assert.All(observations, o => Assert.Null(o.SlotId));
    }

    [Fact]
    public void TaskProcessingLineMarksTaskActivity()
    {
        var observations = LlamaCppTelemetryParser.Parse(TaskProcessingLine);
        Assert.Contains(observations, o => o is TaskProcessingObservation);
    }

    [Fact]
    public void MalformedAndPartialLinesNeverThrowAndProduceNoGarbage()
    {
        string[] malformed =
        {
            "",
            "   ",
            "n_slots = ",
            "n_slots = abc",
            "tg = t/s",
            "tg =",
            "eval time = ms / tokens tokens ( ms per token, tokens per second)",
            "prompt processing, t = s / tokens per second",
            "stop processing: n_tokens = , truncated = x",
            "slot = -5",
            "\u0000\u0001\u0002",
            new string('9', 5000),
            "n_gen = 99999999999999999999999 tg = 1.7976931348623157e308 t/s",
        };

        foreach (var line in malformed)
        {
            // The contract: parsing must never fault, and must never fabricate a
            // throughput measurement out of a line that does not carry one.
            var observations = LlamaCppTelemetryParser.Parse(line);
            foreach (var observation in observations)
            {
                switch (observation)
                {
                    case GenerationProgressLiveObservation generation when !line.Contains("tg", StringComparison.Ordinal):
                        throw new Xunit.Sdk.XunitException("A generation throughput was fabricated from a line without 'tg'.");
                    case PromptEvalCompletedObservation promptEval when !line.Contains("tokens per second", StringComparison.Ordinal):
                        throw new Xunit.Sdk.XunitException("Prompt throughput was fabricated without a rate in the line.");
                    default:
                        continue;
                }
            }
        }
    }
}

/// <summary>
/// Aggregation-level regression tests: the llama.cpp telemetry source must keep
/// slots independent, clear live measurements at the right lifecycle points,
/// reset on restart and stay bounded under adversarial input.
/// </summary>
public sealed class LlamaCppTelemetrySourceTests
{
    private const string InitLine = "initializing, n_slots = 4, n_ctx_slot = 98304, kv_unified = 'true'";
    private const string GenerationLine = "n_gen = 150, tg = 49.56 t/s, tg_3s = 49.89 t/s";
    private const string PromptEvalLine = "prompt eval time = 6501.82 ms / 3482 tokens (1.87 ms per token, 535.54 tokens per second)";
    private const string EvalTimeLine = "eval time = 3855.20 ms / 192 tokens (20.18 ms per token, 49.54 tokens per second)";
    private const string StopProcessingLine = "stop processing: n_tokens = 57360, truncated = 0";
    private const string PrefixSimilarityLine = "selected slot by LCP similarity, f_sim_best = 0.948, f_keep = 1.000";
    private const string TaskProcessingLine = "processing task, is_child = 0";

    [Fact]
    public void LinesAreIgnoredUntilCollectionBegins()
    {
        using var source = new LlamaCppTelemetrySource();

        source.ProcessLine(ServerLogStream.StandardOutput, GenerationLine);

        Assert.False(source.Latest.IsCollecting);
        Assert.Null(source.Latest.LiveGenerationTokensPerSecond);
        Assert.Null(source.Latest.ActiveSlots);
        Assert.Empty(source.Latest.Slots);
    }

    [Fact]
    public void LiveThroughputIsClearedWhenItsPhaseCompletes()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        source.ProcessLine(ServerLogStream.StandardOutput, GenerationLine);
        Assert.Equal(49.56, source.Latest.LiveGenerationTokensPerSecond!.Value, 3);
        Assert.Equal(49.89, source.Latest.LiveGenerationRollingTokensPerSecond!.Value, 3);

        // The generation phase completing turns the live measurement into history.
        source.ProcessLine(ServerLogStream.StandardOutput, EvalTimeLine);
        Assert.Null(source.Latest.LiveGenerationTokensPerSecond);
        Assert.Null(source.Latest.LiveGenerationRollingTokensPerSecond);
        Assert.Equal(49.54, source.Latest.LastRequestGenerationTokensPerSecond!.Value, 3);
        Assert.Equal(192L, source.Latest.LastRequestGeneratedTokens);
    }

    [Fact]
    public void LastRequestStatisticsArePreservedAfterTheInstanceEnds()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();
        source.ProcessLine(ServerLogStream.StandardOutput, EvalTimeLine);

        source.EndInstance();

        Assert.False(source.Latest.IsCollecting);
        Assert.Null(source.Latest.ActiveSlots);
        Assert.Null(source.Latest.LiveGenerationTokensPerSecond);
        Assert.Equal(49.54, source.Latest.LastRequestGenerationTokensPerSecond!.Value, 3);
        Assert.NotNull(source.Latest.LastRequestCompletedUtc);
    }

    [Fact]
    public void RestartResetsEveryStaleMeasurement()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();
        source.ProcessLine(ServerLogStream.StandardOutput, InitLine);
        source.ProcessLine(ServerLogStream.StandardOutput, EvalTimeLine);
        source.ProcessLine(ServerLogStream.StandardOutput, StopProcessingLine);

        source.BeginInstance();

        // A new server instance: nothing from the previous instance may survive.
        Assert.Null(source.Latest.LastRequestGenerationTokensPerSecond);
        Assert.Null(source.Latest.LastRequestCompletedUtc);
        Assert.Null(source.Latest.LastContextTokensOccupied);
        Assert.Null(source.Latest.ConfiguredSlots);
        Assert.Empty(source.Latest.Slots);
        Assert.True(source.Latest.IsCollecting);
    }

    [Fact]
    public void ContextOccupancyUsesPerSlotCapacityAsTheDenominator()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();
        source.ProcessLine(ServerLogStream.StandardOutput, InitLine);
        source.ProcessLine(ServerLogStream.StandardOutput, StopProcessingLine);

        Assert.Equal(98304L, source.Latest.PerSlotContextCapacityTokens);
        Assert.Equal(57360L, source.Latest.LastContextTokensOccupied);

        var expected = 57360d / 98304d * 100d;
        Assert.Equal(expected, source.Latest.LastContextUtilizationPercent!.Value, 3);
    }

    [Fact]
    public void OccupancyIsNeverReportedAsKVCacheMemoryUtilisation()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();
        source.ProcessLine(ServerLogStream.StandardOutput, InitLine);
        source.ProcessLine(ServerLogStream.StandardOutput, StopProcessingLine);

        // Token occupancy is known, but physical KV cache memory utilisation is
        // not exposed by the observed backend and must stay unavailable.
        Assert.NotNull(source.Latest.LastContextTokensOccupied);
        Assert.Null(source.Latest.KvCacheUtilizationPercent);
        Assert.True(source.Latest.KvCacheUnified);
    }

    [Fact]
    public void SlotAttributedMeasurementsAreTrackedIndependently()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        source.ProcessLine(ServerLogStream.StandardOutput, "slot 0: n_gen = 150, tg = 49.56 t/s, tg_3s = 49.89 t/s");
        source.ProcessLine(ServerLogStream.StandardOutput, "slot 1: n_gen = 60, tg = 12.5 t/s, tg_3s = 12.4 t/s");
        source.ProcessLine(ServerLogStream.StandardOutput, "slot 0: eval time = 3855.20 ms / 192 tokens (20.18 ms per token, 49.54 tokens per second)");
        source.ProcessLine(ServerLogStream.StandardOutput, "slot 1: stop processing: n_tokens = 1024, truncated = 1");

        var slots = source.Latest.Slots;
        var slot0 = Assert.Single(slots, s => s.SlotId == 0);
        var slot1 = Assert.Single(slots, s => s.SlotId == 1);

        // Slot 0 completed a generation phase; slot 1 stopped with truncation.
        Assert.Equal(49.54, slot0.LastRequestGenerationTokensPerSecond!.Value, 3);
        Assert.Equal(192L, slot0.LastRequestGeneratedTokens);
        Assert.Null(slot0.LastRequestTruncated);

        Assert.True(slot1.LastRequestTruncated);
        Assert.Equal(1024L, slot1.ContextTokensOccupied);
        Assert.Null(slot1.LastRequestGenerationTokensPerSecond);
    }

    [Fact]
    public void ActiveSlotCountReflectsTaskLifecycle()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        Assert.Equal(0, source.Latest.ActiveSlots);

        source.ProcessLine(ServerLogStream.StandardOutput, TaskProcessingLine);
        Assert.Equal(1, source.Latest.ActiveSlots);

        source.ProcessLine(ServerLogStream.StandardOutput, StopProcessingLine);
        Assert.Equal(0, source.Latest.ActiveSlots);
    }

    [Fact]
    public void PrefixSimilarityReachesTheSnapshot()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();
        source.ProcessLine(ServerLogStream.StandardOutput, PrefixSimilarityLine);

        Assert.Equal(0.948, source.Latest.LastPrefixSimilarity!.Value, 3);
    }

    [Fact]
    public void TrackedSlotMemoryStaysBounded()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        for (var id = 0; id < 200; id++)
        {
            source.ProcessLine(ServerLogStream.StandardOutput, $"slot {id}: n_gen = 1, tg = 10 t/s");
        }

        // The source caps individually tracked slots; nothing grows without bound.
        Assert.InRange(source.Latest.Slots.Count, 1, LlamaCppTelemetrySource.MaxTrackedSlots + 1);
    }

    [Fact]
    public void ConcurrentLineProcessingIsSafe()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        var lines = new[]
        {
            InitLine,
            GenerationLine,
            PromptEvalLine,
            EvalTimeLine,
            StopProcessingLine,
            PrefixSimilarityLine,
            TaskProcessingLine,
            "slot 0: " + GenerationLine,
            "slot 1: " + EvalTimeLine,
            "not a telemetry line at all",
        };

        System.Threading.Tasks.Parallel.ForEach(
            System.Linq.Enumerable.Range(0, 8),
            _ =>
            {
                foreach (var line in lines)
                {
                    source.ProcessLine(ServerLogStream.StandardOutput, line);
                }
            });

        // No exception escaped and the snapshot remains internally consistent.
        Assert.True(source.Latest.IsCollecting);
        Assert.NotNull(source.Latest.Slots);
    }

    [Fact]
    public void FaultyEventHandlerCannotStopCollection()
    {
        using var source = new LlamaCppTelemetrySource();
        var count = 0;
        // Delegate invocation order matters: the healthy consumer is registered
        // first so a faulty consumer later in the chain cannot prevent its run.
        source.TelemetryUpdated += _ => count++;
        source.TelemetryUpdated += _ => throw new InvalidOperationException("faulty consumer");

        source.BeginInstance();
        source.ProcessLine(ServerLogStream.StandardOutput, GenerationLine);

        Assert.True(count > 0);
        Assert.True(source.Latest.IsCollecting);
    }

    [Fact]
    public void ProcessingAfterDisposeIsASafeNoOp()
    {
        var source = new LlamaCppTelemetrySource();
        source.BeginInstance();
        source.Dispose();
        source.Dispose();

        source.ProcessLine(ServerLogStream.StandardOutput, GenerationLine);
        source.BeginInstance();
        source.EndInstance();

        Assert.False(source.Latest.IsCollecting);
    }

    [Fact]
    public void TelemetrySnapshotNeverRetainsRawLineText()
    {
        // The snapshot contract is numeric telemetry only: raw output lines (which
        // may contain credentials) are parsed and discarded, never retained.
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();
        source.ProcessLine(ServerLogStream.StandardOutput, "slot 0: n_gen = 150, tg = 49.56 t/s, tg_3s = 49.89 t/s api-key=sk-fictitious-test-key-000000");

        var snapshot = source.Latest;
        foreach (var property in typeof(InferenceTelemetrySnapshot).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.PropertyType == typeof(string) && property.CanRead)
            {
                var value = property.GetValue(snapshot) as string;
                Assert.True(value is null || !value.Contains("sk-fictitious-test-key-000000", StringComparison.Ordinal));
            }
        }
    }
}

/// <summary>
/// Regression tests for content-based classification of server output: llama.cpp
/// writes ordinary informational messages to stderr, so the stream alone must
/// never imply an error.
/// </summary>
public sealed class ServerLogClassifierTests
{
    [Theory]
    [InlineData("initializing, n_slots = 4, n_ctx_slot = 98304, kv_unified = 'true'", ServerLogCategory.Informational)]
    [InlineData("slot 0: n_gen = 150, tg = 49.56 t/s, tg_3s = 49.89 t/s", ServerLogCategory.Informational)]
    [InlineData("selected slot by LCP similarity, f_sim_best = 0.948, f_keep = 1.000", ServerLogCategory.Informational)]
    [InlineData("warning: unknown argument --foo ignored", ServerLogCategory.Warning)]
    [InlineData("llama_model_loader: missing tensor", ServerLogCategory.Warning)]
    [InlineData("HTTP connection refused", ServerLogCategory.Error)]
    [InlineData("server failed to start", ServerLogCategory.Error)]
    [InlineData("", ServerLogCategory.Informational)]
    public void ClassificationIsContentBasedNotStreamBased(string text, ServerLogCategory expected)
    {
        Assert.Equal(expected, ServerLogClassifier.Classify(ServerLogStream.StandardError, text));
    }
}