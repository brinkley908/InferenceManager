namespace InferenceManager.Core;

/// <summary>
/// Severity classification of a captured server output line. Classification is
/// content-based, never stream-based: llama.cpp writes many ordinary
/// informational messages to stderr, so the stream alone must not imply an error.
/// </summary>
public enum ServerLogCategory
{
    Informational = 0,
    Warning = 1,
    Error = 2,
}

/// <summary>
/// Telemetry attributed to one inference slot. Slots are tracked independently;
/// slot id -1 represents measurements the backend did not attribute to a
/// specific slot. Null members are measurements that are not available and must
/// be displayed as placeholders, never as fabricated numbers.
/// </summary>
public sealed record SlotInferenceTelemetry
{
    /// <summary>Slot identifier reported by the backend, or -1 when unattributed.</summary>
    public int SlotId { get; init; } = -1;

    /// <summary>True when the backend reported a concrete slot identifier.</summary>
    public bool IsAttributed => SlotId >= 0;

    /// <summary>True while a task is being processed on this slot.</summary>
    public bool IsProcessing { get; init; }

    /// <summary>Per-slot context capacity in tokens, when reported by the backend.</summary>
    public long? ContextCapacityTokens { get; init; }

    /// <summary>Context occupancy in tokens after the most recent completed request.</summary>
    public long? ContextTokensOccupied { get; init; }

    /// <summary>Occupancy divided by capacity, in percent; null when either side is unknown.</summary>
    public double? ContextUtilizationPercent { get; init; }

    /// <summary>Most recent prefix (LCP) similarity for this slot, 0–1, when reported.</summary>
    public double? PrefixSimilarity { get; init; }

    /// <summary>Prompt tokens of the most recent completed request on this slot.</summary>
    public long? LastRequestPromptTokens { get; init; }

    /// <summary>Generated tokens of the most recent completed request on this slot.</summary>
    public long? LastRequestGeneratedTokens { get; init; }

    /// <summary>Prompt processing throughput of the most recent completed request, tok/s.</summary>
    public double? LastRequestPromptTokensPerSecond { get; init; }

    /// <summary>Generation throughput of the most recent completed request, tok/s.</summary>
    public double? LastRequestGenerationTokensPerSecond { get; init; }

    /// <summary>
    /// Live generation throughput of this slot's in-flight request, tok/s; null
    /// while the slot is not generating. Tracked per slot so that one slot's
    /// completed phase never clears another slot's live measurement.
    /// </summary>
    public double? LiveGenerationTokensPerSecond { get; init; }

    /// <summary>Live prompt processing throughput of this slot's in-flight request, tok/s.</summary>
    public double? LivePromptProcessingTokensPerSecond { get; init; }

    /// <summary>Request (task) identifier of this slot's current request, when the backend named one.</summary>
    public long? CurrentTaskId { get; init; }

    /// <summary>Context truncation flag of the most recent completed request.</summary>
    public bool? LastRequestTruncated { get; init; }

    public System.DateTimeOffset? LastActivityUtc { get; init; }

    public System.DateTimeOffset? LastRequestCompletedUtc { get; init; }
}

/// <summary>
/// Immutable snapshot of live inference telemetry for the current managed server
/// instance. Null members are measurements that are unavailable — for example
/// KV cache memory utilisation, which the observed backend output does not
/// expose — and must never be replaced with fabricated values or zeros.
/// This type is independent of any inference backend and of any UI framework.
/// </summary>
public sealed record InferenceTelemetrySnapshot
{
    public static readonly InferenceTelemetrySnapshot Empty = new();

    /// <summary>True while a managed server instance is running and measurements are being collected.</summary>
    public bool IsCollecting { get; init; }

    /// <summary>Number of inference slots configured for the current server instance, when reported.</summary>
    public int? ConfiguredSlots { get; init; }

    /// <summary>
    /// Number of slots currently processing a request. Null while collection is
    /// stopped; zero while the server is idle.
    /// </summary>
    public int? ActiveSlots { get; init; }

    /// <summary>Per-slot context capacity in tokens, when reported by the backend.</summary>
    public long? PerSlotContextCapacityTokens { get; init; }

    /// <summary>Whether the backend reported a unified KV cache. Null when unknown.</summary>
    public bool? KvCacheUnified { get; init; }

    /// <summary>
    /// Physical KV cache memory utilisation, when the backend reports it
    /// reliably. The currently observed llama.cpp output does not expose it, so
    /// this remains null; it is never derived from context token occupancy.
    /// </summary>
    public double? KvCacheUtilizationPercent { get; init; }

    // ---- Live measurements (current in-flight activity) ----

    /// <summary>Most recent live generation throughput, tok/s; null while idle or unavailable.</summary>
    public double? LiveGenerationTokensPerSecond { get; init; }

    /// <summary>Most recent live rolling (3 s) generation throughput, tok/s; null while idle.</summary>
    public double? LiveGenerationRollingTokensPerSecond { get; init; }

    /// <summary>Most recent live prompt processing throughput, tok/s; null while idle.</summary>
    public double? LivePromptProcessingTokensPerSecond { get; init; }

    // ---- Last completed request measurements ----

    /// <summary>Generation throughput of the most recent completed request, tok/s.</summary>
    public double? LastRequestGenerationTokensPerSecond { get; init; }

    /// <summary>Prompt processing throughput of the most recent completed request, tok/s.</summary>
    public double? LastRequestPromptProcessingTokensPerSecond { get; init; }

    /// <summary>Prompt tokens of the most recent completed request.</summary>
    public long? LastRequestPromptTokens { get; init; }

    /// <summary>Generated tokens of the most recent completed request.</summary>
    public long? LastRequestGeneratedTokens { get; init; }

    /// <summary>Context truncation flag of the most recent completed request.</summary>
    public bool? LastRequestTruncated { get; init; }

    /// <summary>Context occupancy in tokens after the most recent completed request.</summary>
    public long? LastContextTokensOccupied { get; init; }

    /// <summary>
    /// Slot identifier the displayed context occupancy measurement belongs to,
    /// when the backend attributed the completing request to a specific slot.
    /// Null when the measurement is unattributed or unavailable.
    /// </summary>
    public int? LastContextOccupancySlotId { get; init; }

    /// <summary>Occupancy against per-slot capacity, in percent; null when either side is unknown.</summary>
    public double? LastContextUtilizationPercent { get; init; }

    /// <summary>Most recent prefix (LCP) similarity, 0–1, when reported.</summary>
    public double? LastPrefixSimilarity { get; init; }

    /// <summary>When the most recent request completed; null when none has completed.</summary>
    public System.DateTimeOffset? LastRequestCompletedUtc { get; init; }

    // ---- Cumulative throughput statistics (bounded accumulators) ----

    /// <summary>
    /// Cumulative generation throughput statistics (current, minimum, maximum,
    /// token-weighted average, last completed request). When multiple inference
    /// slots are active, measurements from every slot are pooled: the current
    /// value is the sum of the slots' live generation rates and the average is
    /// total generated tokens divided by accumulated generation duration.
    /// </summary>
    public ThroughputStatistics GenerationStatistics { get; init; } = ThroughputStatistics.Empty;

    /// <summary>
    /// Cumulative prompt processing throughput statistics, pooled across slots
    /// exactly as <see cref="GenerationStatistics"/> is for generation.
    /// </summary>
    public ThroughputStatistics PromptProcessingStatistics { get; init; } = ThroughputStatistics.Empty;

    /// <summary>
    /// When the current statistics window began (server instance start, explicit
    /// reset or automatic mode-change reset); null when never established.
    /// </summary>
    public System.DateTimeOffset? StatisticsResetUtc { get; init; }

    /// <summary>Per-slot telemetry, ordered by slot id (unattributed first). Bounded in size.</summary>
    public System.Collections.Generic.IReadOnlyList<SlotInferenceTelemetry> Slots { get; init; }
        = System.Array.Empty<SlotInferenceTelemetry>();
}

/// <summary>
/// Backend-independent live inference telemetry source. Implementations perform
/// backend-specific parsing (for example of llama.cpp output) and expose a
/// backend-neutral snapshot. UI consumers depend only on this interface.
/// </summary>
public interface IServerTelemetrySource : System.IDisposable
{
    /// <summary>Most recent snapshot; <see cref="InferenceTelemetrySnapshot.Empty"/> before collection begins.</summary>
    InferenceTelemetrySnapshot Latest { get; }

    /// <summary>Raised after every state change. Handlers run on whatever thread processed the input.</summary>
    event System.Action<InferenceTelemetrySnapshot>? TelemetryUpdated;

    /// <summary>
    /// Processes one raw output line. Must never throw and must never block;
    /// malformed or unrecognised lines are ignored. Calls after Dispose are safe no-ops.
    /// </summary>
    void ProcessLine(ServerLogStream stream, string text);

    /// <summary>
    /// Processes one raw output line while telemetry collection is suspended
    /// (for example, Minimal monitoring mode). The default implementation drops
    /// the line. Sources whose backend announces server configuration exactly
    /// once at start-up override this to retain only that configuration, so
    /// verified capacity metadata never depends on the monitoring mode that was
    /// active when the server started.
    /// </summary>
    void ProcessSuspendedLine(ServerLogStream stream, string text) { }

    /// <summary>
    /// Begins tracking a new managed server instance: every stale measurement,
    /// including last-request statistics, is reset.
    /// </summary>
    void BeginInstance();

    /// <summary>
    /// Clears the cumulative throughput statistics (minimum, maximum,
    /// token-weighted average and last completed request values) and restarts
    /// the statistics window. This is a pure statistics operation: live
    /// inference, its context and its lifecycle are never touched.
    /// </summary>
    void ResetStatistics();

    /// <summary>
    /// Ends tracking of the current managed server instance (stopped or failed):
    /// live measurements stop, last-request statistics remain clearly identified.
    /// </summary>
    void EndInstance();
}