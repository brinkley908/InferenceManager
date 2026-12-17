using System.Globalization;
using System.Text.RegularExpressions;

namespace InferenceManager.Infrastructure.LlamaCpp;

/// <summary>One recognised signal found in a llama.cpp output line.</summary>
public abstract record LlamaCppTelemetryObservation
{
    /// <summary>Slot identifier when the line named one, otherwise null.</summary>
    public int? SlotId { get; init; }

    /// <summary>
    /// Request (task) identifier when the line named one, otherwise null. Observed
    /// in lines of the form "slot &lt;function&gt;: id &lt;slot&gt; | task &lt;task&gt; | ...".
    /// Used to attribute measurements to a request and to suppress double counting
    /// of repeated cumulative timing entries from the same request.
    /// </summary>
    public long? TaskId { get; init; }
}

/// <summary>Server initialisation reported the configured slot count and per-slot context capacity.</summary>
public sealed record SlotsConfiguredObservation : LlamaCppTelemetryObservation
{
    public int? SlotCount { get; init; }
    public long? PerSlotContextTokens { get; init; }
    public bool? KvUnified { get; init; }
}

/// <summary>Live prompt processing progress line (in-flight request).</summary>
public sealed record PromptProcessingLiveObservation : LlamaCppTelemetryObservation
{
    /// <summary>Cumulative prompt tokens processed so far, when the line reported one.</summary>
    public long? PromptTokens { get; init; }

    /// <summary>Observed cumulative prompt processing rate, tok/s.</summary>
    public double TokensPerSecond { get; init; }

    /// <summary>
    /// Cumulative prompt processing elapsed time in seconds, as reported by the
    /// "t = N s" field. Zero when the line did not name one. Cumulative timing
    /// measurements are converted into incremental differences by the source.
    /// </summary>
    public double CumulativeSeconds { get; init; }
}

/// <summary>Live generation progress line (in-flight request).</summary>
public sealed record GenerationProgressLiveObservation : LlamaCppTelemetryObservation
{
    public long? GeneratedTokens { get; init; }
    public double TokensPerSecond { get; init; }
    public double? RollingTokensPerSecond { get; init; }
}

/// <summary>A prompt evaluation phase completed (request timing line).</summary>
public sealed record PromptEvalCompletedObservation : LlamaCppTelemetryObservation
{
    public double DurationMilliseconds { get; init; }
    public long Tokens { get; init; }
    public double TokensPerSecond { get; init; }
}

/// <summary>A generation phase completed (request timing line).</summary>
public sealed record EvalCompletedObservation : LlamaCppTelemetryObservation
{
    public double DurationMilliseconds { get; init; }
    public long Tokens { get; init; }
    public double TokensPerSecond { get; init; }
}

/// <summary>A slot finished processing a request: context occupancy and truncation flag.</summary>
public sealed record RequestStoppedObservation : LlamaCppTelemetryObservation
{
    public long ContextTokens { get; init; }
    public bool Truncated { get; init; }
}

/// <summary>A slot was selected by longest-common-prefix similarity.</summary>
public sealed record PrefixSimilarityObservation : LlamaCppTelemetryObservation
{
    public double BestSimilarity { get; init; }
    public double KeepRatio { get; init; }
}

/// <summary>A task became active on a slot.</summary>
public sealed record TaskProcessingObservation : LlamaCppTelemetryObservation
{
    public int? IsChild { get; init; }
}

/// <summary>
/// Parses llama.cpp server output lines into structured telemetry observations.
/// Every pattern is tolerant: unrecognised, partial or malformed lines simply
/// produce no observations and never throw. Observed reference formats (used as
/// regression fixtures in the test suite):
///
///   initializing, n_slots = 4, n_ctx_slot = 98304, kv_unified = 'true'
///   prompt processing, n_tokens = 3478, progress = 1.00, t = 6.41 s / 542.26 tokens per second
///   n_gen = 150, tg = 49.56 t/s, tg_3s = 49.89 t/s
///   prompt eval time = 6501.82 ms / 3482 tokens (1.87 ms per token, 535.54 tokens per second)
///   eval time = 3855.20 ms / 192 tokens (20.18 ms per token, 49.54 tokens per second)
///   stop processing: n_tokens = 57360, truncated = 0
///   selected slot by LCP similarity, f_sim_best = 0.948, f_keep = 1.000
///   processing task, is_child = 0
///   slot print_timing: id 0 | task 2196 | n_gen = 150, tg = 49.56 t/s, tg_3s = 49.89 t/s
///   slot release: id 0 | task 2196 | stop processing: n_tokens = 57360, truncated = 0
///   slot launch_slot_: id 2 | task 34306 | processing task, is_child = 0
/// </summary>
public static class LlamaCppTelemetryParser
{
    private static readonly RegexOptions Options =
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    // "slot 0", "slot: 0", "slot=0", "slot #0"
    private static readonly Regex SlotIdPattern = new(@"\bslot\s*[:=#]?\s*(\d{1,4})\b", Options, MatchTimeout);

    // "slot print_timing: id 0", "slot release: id 0", "slot launch_slot_: id 2":
    // the slot identifier follows the logging function name, not the keyword "slot".
    private static readonly Regex SlotFunctionIdPattern = new(@"\bslot\s+[\w]+\s*:\s*id\s*(\d{1,4})\b", Options, MatchTimeout);

    // "task 2196": the request (task) identifier of the line.
    private static readonly Regex TaskFieldPattern = new(@"\btask\s*[:=]?\s*(\d{1,9})\b", Options, MatchTimeout);

    private static readonly Regex NSlotsPattern = new(@"\bn_slots\s*=\s*(\d+)", Options, MatchTimeout);
    private static readonly Regex NCtxSlotPattern = new(@"\bn_ctx_slot\s*=\s*(\d+)", Options, MatchTimeout);
    private static readonly Regex KvUnifiedPattern = new(@"\bkv_unified\s*=\s*'?(\w+)'?", Options, MatchTimeout);

    private static readonly Regex PromptProcessingPattern = new(
        @"prompt processing.*?(?:n_tokens\s*=\s*(\d+).*?)?\bt\s*=\s*([\d.]+)\s*s\s*/\s*([\d.]+)\s*tokens per second", Options, MatchTimeout);

    private static readonly Regex NGenPattern = new(@"\bn_gen\s*=\s*(\d+)", Options, MatchTimeout);
    private static readonly Regex TgPattern = new(@"\btg\s*=\s*([\d.]+)\s*t/s", Options, MatchTimeout);
    private static readonly Regex Tg3sPattern = new(@"\btg_3s\s*=\s*([\d.]+)\s*t/s", Options, MatchTimeout);

    private static readonly Regex PromptEvalTimePattern = new(
        @"prompt eval time\s*=\s*([\d.]+)\s*ms\s*/\s*(\d+)\s*tokens.*?([\d.]+)\s*tokens per second", Options, MatchTimeout);

    private static readonly Regex EvalTimePattern = new(
        @"(?<!prompt )eval time\s*=\s*([\d.]+)\s*ms\s*/\s*(\d+)\s*tokens.*?([\d.]+)\s*tokens per second", Options, MatchTimeout);

    private static readonly Regex StopProcessingPattern = new(
        @"stop processing.*?\bn_tokens\s*=\s*(\d+).*?\btruncated\s*=\s*(\d+)", Options, MatchTimeout);

    private static readonly Regex FSimBestPattern = new(@"\bf_sim_best\s*=\s*([\d.]+)", Options, MatchTimeout);
    private static readonly Regex FKeepPattern = new(@"\bf_keep\s*=\s*([\d.]+)", Options, MatchTimeout);

    private static readonly Regex ProcessingTaskPattern = new(@"\bprocessing task\b", Options, MatchTimeout);
    private static readonly Regex IsChildPattern = new(@"\bis_child\s*=\s*(\d+)", Options, MatchTimeout);

    /// <summary>
    /// Parses only the one-time server configuration from one output line: the
    /// configured slot count, per-slot context capacity and the KV-cache unified
    /// flag. Unlike <see cref="Parse"/> this extracts no request-level or live
    /// measurements, so it can run cheaply on lines received while telemetry
    /// collection is suspended. Returns null when the line carries none of the
    /// configuration fields; never throws.
    /// </summary>
    public static SlotsConfiguredObservation? ParseSlotsConfiguration(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        var nSlots = SafeMatch(NSlotsPattern, line);
        var nCtxSlot = SafeMatch(NCtxSlotPattern, line);
        var kvUnified = SafeMatch(KvUnifiedPattern, line);
        if (nSlots is null && nCtxSlot is null && kvUnified is null)
        {
            return null;
        }

        return new SlotsConfiguredObservation
        {
            SlotCount = nSlots is null ? null : ParseInt(nSlots.Groups[1].Value),
            PerSlotContextTokens = nCtxSlot is null ? null : ParseLong(nCtxSlot.Groups[1].Value),
            KvUnified = kvUnified is null ? null : ParseBool(kvUnified.Groups[1].Value),
        };
    }

    /// <summary>
    /// Parses one output line into every observation it contains, in a stable
    /// order. Never throws; malformed or empty input yields an empty list.
    /// </summary>
    public static IReadOnlyList<LlamaCppTelemetryObservation> Parse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return Array.Empty<LlamaCppTelemetryObservation>();
        }

        List<LlamaCppTelemetryObservation>? observations = null;

        void Add(LlamaCppTelemetryObservation observation) =>
            (observations ??= new List<LlamaCppTelemetryObservation>()).Add(observation);

        int? slotId = null;
        var slotMatch = SafeMatch(SlotIdPattern, line);
        if (slotMatch is not null)
        {
            slotId = ParseInt(slotMatch.Groups[1].Value);
        }

        // "slot <function>: id N" carries the authoritative slot identifier even
        // when the bare "slot N" shorthand is absent.
        var slotFunctionMatch = SafeMatch(SlotFunctionIdPattern, line);
        if (slotFunctionMatch is not null)
        {
            slotId = ParseInt(slotFunctionMatch.Groups[1].Value);
        }

        var taskMatch = SafeMatch(TaskFieldPattern, line);
        long? taskId = taskMatch is null ? null : ParseLong(taskMatch.Groups[1].Value);

        // Server initialisation: configured slots and per-slot context capacity.
        var nSlots = SafeMatch(NSlotsPattern, line);
        var nCtxSlot = SafeMatch(NCtxSlotPattern, line);
        var kvUnified = SafeMatch(KvUnifiedPattern, line);
        if (nSlots is not null || nCtxSlot is not null || kvUnified is not null)
        {
            Add(new SlotsConfiguredObservation
            {
                SlotId = slotId,
                TaskId = taskId,
                SlotCount = nSlots is null ? null : ParseInt(nSlots.Groups[1].Value),
                PerSlotContextTokens = nCtxSlot is null ? null : ParseLong(nCtxSlot.Groups[1].Value),
                KvUnified = kvUnified is null ? null : ParseBool(kvUnified.Groups[1].Value),
            });
        }

        // Live prompt processing progress.
        var promptProcessing = SafeMatch(PromptProcessingPattern, line);
        if (promptProcessing is not null)
        {
            Add(new PromptProcessingLiveObservation
            {
                SlotId = slotId,
                TaskId = taskId,
                TokensPerSecond = ParseDouble(promptProcessing.Groups[3].Value),
                PromptTokens = promptProcessing.Groups[1].Value.Length > 0
                    ? ParseLong(promptProcessing.Groups[1].Value)
                    : null,
                CumulativeSeconds = ParseDouble(promptProcessing.Groups[2].Value),
            });
        }

        // Live generation progress: "n_gen = 150, tg = 49.56 t/s, tg_3s = 49.89 t/s".
        var tg = SafeMatch(TgPattern, line);
        var tg3s = SafeMatch(Tg3sPattern, line);
        if (tg is not null || tg3s is not null)
        {
            var nGen = SafeMatch(NGenPattern, line);
            Add(new GenerationProgressLiveObservation
            {
                SlotId = slotId,
                TaskId = taskId,
                GeneratedTokens = nGen is null ? null : ParseLong(nGen.Groups[1].Value),
                TokensPerSecond = tg is null ? 0d : ParseDouble(tg.Groups[1].Value),
                RollingTokensPerSecond = tg3s is null ? null : ParseDouble(tg3s.Groups[1].Value),
            });
        }

        // Completed request timing lines. "prompt eval time" must be tested
        // first because it also contains "eval time".
        var promptEval = SafeMatch(PromptEvalTimePattern, line);
        if (promptEval is not null)
        {
            Add(new PromptEvalCompletedObservation
            {
                SlotId = slotId,
                TaskId = taskId,
                DurationMilliseconds = ParseDouble(promptEval.Groups[1].Value),
                Tokens = ParseLong(promptEval.Groups[2].Value),
                TokensPerSecond = ParseDouble(promptEval.Groups[3].Value),
            });
        }
        else
        {
            var eval = SafeMatch(EvalTimePattern, line);
            if (eval is not null)
            {
                Add(new EvalCompletedObservation
                {
                    SlotId = slotId,
                    TaskId = taskId,
                    DurationMilliseconds = ParseDouble(eval.Groups[1].Value),
                    Tokens = ParseLong(eval.Groups[2].Value),
                    TokensPerSecond = ParseDouble(eval.Groups[3].Value),
                });
            }
        }

        // Context occupancy and truncation after a slot finished a request.
        var stopProcessing = SafeMatch(StopProcessingPattern, line);
        if (stopProcessing is not null)
        {
            Add(new RequestStoppedObservation
            {
                SlotId = slotId,
                TaskId = taskId,
                ContextTokens = ParseLong(stopProcessing.Groups[1].Value),
                Truncated = ParseInt(stopProcessing.Groups[2].Value) != 0,
            });
        }

        // Prefix (LCP) cache similarity.
        var fSimBest = SafeMatch(FSimBestPattern, line);
        var fKeep = SafeMatch(FKeepPattern, line);
        if (fSimBest is not null || fKeep is not null)
        {
            Add(new PrefixSimilarityObservation
            {
                SlotId = slotId,
                TaskId = taskId,
                BestSimilarity = fSimBest is null ? 0d : ParseDouble(fSimBest.Groups[1].Value),
                KeepRatio = fKeep is null ? 0d : ParseDouble(fKeep.Groups[1].Value),
            });
        }

        // Task activity.
        if (ProcessingTaskPattern.IsMatch(line))
        {
            var isChild = SafeMatch(IsChildPattern, line);
            Add(new TaskProcessingObservation
            {
                SlotId = slotId,
                TaskId = taskId,
                IsChild = isChild is null ? null : ParseInt(isChild.Groups[1].Value),
            });
        }

        return observations ?? (IReadOnlyList<LlamaCppTelemetryObservation>)Array.Empty<LlamaCppTelemetryObservation>();
    }

    private static Match? SafeMatch(Regex pattern, string text)
    {
        try
        {
            var match = pattern.Match(text);

            // A non-matching Match is a non-null object; callers use null to mean
            // "no measurement present in this line".
            return match.Success ? match : null;
        }
        catch (ArgumentException)
        {
            // Defensive: pathological input must never fault log capture.
            return null;
        }
        catch (InvalidOperationException)
        {
            // Regex match timeout is defensively treated as "no measurement".
            return null;
        }
    }

    private static int? ParseInt(string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result) ? result : null;

    private static long ParseLong(string value) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result) ? result : 0L;

    private static double ParseDouble(string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ? result : 0d;

    private static bool? ParseBool(string value) =>
        value.Equals("true", StringComparison.OrdinalIgnoreCase) ? true
        : value.Equals("false", StringComparison.OrdinalIgnoreCase) ? false
        : null;
}