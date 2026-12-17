using InferenceManager.Core;

namespace InferenceManager.Infrastructure.LlamaCpp;

/// <summary>
/// Aggregates llama.cpp output lines into a backend-neutral
/// <see cref="InferenceTelemetrySnapshot"/>. Measurements are tracked per slot
/// when the backend names one and in an explicitly unattributed bucket
/// otherwise; measurements from different slots are never mixed. Memory use is
/// bounded: at most <see cref="MaxTrackedSlots"/> distinct slot identifiers are
/// tracked and no history beyond current values is retained. All public members
/// are thread-safe; events are raised outside the internal lock so a slow
/// consumer can never deadlock line processing.
/// </summary>
public sealed class LlamaCppTelemetrySource : IServerTelemetrySource
{
    /// <summary>Key used for measurements the backend did not attribute to a slot.</summary>
    public const int UnattributedSlotId = -1;

    /// <summary>Upper bound on tracked distinct slot identifiers, keeping memory bounded.</summary>
    public const int MaxTrackedSlots = 64;

    private readonly object _gate = new();
    private int _disposed;
    private volatile bool _collecting;

    // Server configuration observed from startup lines.
    private int? _configuredSlots;
    private long? _perSlotContextCapacity;
    private bool? _kvUnified;

    // Cumulative throughput statistics: bounded, constant-memory accumulators,
    // one per inference phase. Live (in-flight) measurements are tracked per
    // slot inside SlotState so one slot's completed phase can never clear
    // another slot's live measurement.
    private readonly ThroughputStatisticsAccumulator _generationStatistics = new();
    private readonly ThroughputStatisticsAccumulator _promptProcessingStatistics = new();
    private System.DateTimeOffset? _statisticsResetUtc;

    // Reset boundary: the highest request (task) identifier seen at the most
    // recent statistics reset. Backend task identifiers increase monotonically
    // within one server instance, so any completion timing naming a task at or
    // below this boundary describes a phase that completed before the reset (or
    // spans the boundary) and must not repopulate the post-reset Min/Max/Avg
    // window. Null until the first reset; cleared with a new server instance.
    private long? _resetBoundaryTaskId;

    // Last completed request measurements.
    private double? _lastRequestGenerationTokensPerSecond;
    private double? _lastRequestPromptProcessingTokensPerSecond;
    private long? _lastRequestPromptTokens;
    private long? _lastRequestGeneratedTokens;
    private bool? _lastRequestTruncated;
    private long? _lastContextTokensOccupied;
    private int? _lastContextOccupancySlotId;
    private double? _lastPrefixSimilarity;
    private System.DateTimeOffset? _lastRequestCompletedUtc;

    private readonly Dictionary<int, SlotState> _slots = new();
    private int _unattributedInFlight;

    private InferenceTelemetrySnapshot _latest = InferenceTelemetrySnapshot.Empty;

    /// <summary>Raised after every state change; handlers run on the calling thread.</summary>
    public event System.Action<InferenceTelemetrySnapshot>? TelemetryUpdated;

    /// <summary>Most recent snapshot.</summary>
    public InferenceTelemetrySnapshot Latest
    {
        get
        {
            lock (_gate)
            {
                return _latest;
            }
        }
    }

    /// <summary>True while a managed server instance is being tracked.</summary>
    public bool IsCollecting
    {
        get
        {
            lock (_gate)
            {
                return _collecting;
            }
        }
    }

    /// <inheritdoc/>
    public void ProcessLine(ServerLogStream stream, string text)
    {
        if (Volatile.Read(ref _disposed) != 0 || !_collecting)
        {
            return;
        }

        IReadOnlyList<LlamaCppTelemetryObservation> observations;
        try
        {
            observations = LlamaCppTelemetryParser.Parse(text);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or OverflowException or FormatException)
        {
            // Defensive: a malformed line must never fault the pipeline.
            return;
        }

        if (observations.Count == 0)
        {
            return;
        }

        InferenceTelemetrySnapshot snapshot;
        lock (_gate)
        {
            foreach (var observation in observations)
            {
                Apply(observation);
            }

            _latest = BuildSnapshotLocked();
            snapshot = _latest;
        }

        Raise(snapshot);
    }

    /// <inheritdoc/>
    public void ProcessSuspendedLine(ServerLogStream stream, string text)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        LlamaCppTelemetryObservation? observation = null;
        try
        {
            observation = LlamaCppTelemetryParser.ParseSlotsConfiguration(text);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or OverflowException or FormatException)
        {
            // Defensive: a malformed line must never fault the pipeline.
            return;
        }

        if (observation is null)
        {
            return;
        }

        InferenceTelemetrySnapshot snapshot;
        lock (_gate)
        {
            if (!_collecting)
            {
                return;
            }

            // Only the one-time server configuration is retained while
            // collection is suspended: the backend announces the per-slot
            // context capacity exactly once at start-up and never repeats it,
            // so verified capacity must never depend on the monitoring mode
            // that was active when the server started.
            Apply(observation);

            _latest = BuildSnapshotLocked();
            snapshot = _latest;
        }

        Raise(snapshot);
    }

    /// <inheritdoc/>
    public void BeginInstance()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        InferenceTelemetrySnapshot snapshot;
        lock (_gate)
        {
            // A new managed server instance: every stale measurement, including
            // last completed request statistics, is reset and a fresh statistics
            // window begins.
            _configuredSlots = null;
            _perSlotContextCapacity = null;
            _kvUnified = null;
            _lastRequestGenerationTokensPerSecond = null;
            _lastRequestPromptProcessingTokensPerSecond = null;
            _lastRequestPromptTokens = null;
            _lastRequestGeneratedTokens = null;
            _lastRequestTruncated = null;
            _lastContextTokensOccupied = null;
            _lastContextOccupancySlotId = null;
            _lastPrefixSimilarity = null;
            _lastRequestCompletedUtc = null;
            _generationStatistics.Reset();
            _promptProcessingStatistics.Reset();
            _statisticsResetUtc = System.DateTimeOffset.UtcNow;
            _resetBoundaryTaskId = null;
            _slots.Clear();
            _unattributedInFlight = 0;
            _collecting = true;

            _latest = BuildSnapshotLocked();
            snapshot = _latest;
        }

        Raise(snapshot);
    }

    /// <inheritdoc/>
    public void ResetStatistics()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        InferenceTelemetrySnapshot snapshot;
        lock (_gate)
        {
            // A pure statistics operation: live inference, its context and its
            // lifecycle are never touched. Live current measurements remain
            // visible because they describe real in-flight activity.
            _generationStatistics.Reset();
            _promptProcessingStatistics.Reset();
            _lastRequestGenerationTokensPerSecond = null;
            _lastRequestPromptProcessingTokensPerSecond = null;
            foreach (var state in _slots.Values)
            {
                state.LastRequestGenerationTokensPerSecond = null;
                state.LastRequestPromptTokensPerSecond = null;
                state.LastCountedEvalTaskId = null;
                state.LastCountedPromptTaskId = null;

                // A statistics reset establishes a new measurement baseline for
                // any in-flight request: the live-estimated contributions are
                // discarded and the cumulative baselines are kept, so subsequent
                // live measurements count only the tokens and duration produced
                // after the reset — never tokens generated before it.
                state.LivePromptEstimateTokens = 0;
                state.LivePromptEstimateDurationSeconds = 0;
                state.LiveEvalEstimateTokens = 0;
                state.LiveEvalEstimateDurationSeconds = 0;

                // The task being processed (or last seen) at the reset defines
                // the statistical collection boundary: delayed or duplicated
                // completion timings naming that task must never repopulate the
                // post-reset window with pre-reset tokens or durations.
                if (state.CurrentTaskId is long taskId
                    && (_resetBoundaryTaskId is not long boundary || taskId > boundary))
                {
                    _resetBoundaryTaskId = taskId;
                }
            }

            // A reset performed while no task id has been observed still
            // establishes a boundary: it filters delayed or duplicated
            // final-timing lines that carry no task attribution (they would
            // otherwise be counted as belonging to the post-reset window),
            // while any newly attributed task id (always greater than this
            // sentinel) continues to be counted.
            _resetBoundaryTaskId ??= long.MinValue;

            _statisticsResetUtc = System.DateTimeOffset.UtcNow;

            _latest = BuildSnapshotLocked();
            snapshot = _latest;
        }

        Raise(snapshot);
    }

    /// <inheritdoc/>
    public void EndInstance()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        InferenceTelemetrySnapshot snapshot;
        lock (_gate)
        {
            if (!_collecting)
            {
                return;
            }

            _collecting = false;

            // Live measurements stop with the instance; last completed request
            // statistics remain, clearly identified as last-request values.
            _unattributedInFlight = 0;
            foreach (var state in _slots.Values)
            {
                state.IsProcessing = false;
                state.LiveGenerationTokensPerSecond = null;
                state.LiveGenerationRollingTokensPerSecond = null;
                state.LivePromptProcessingTokensPerSecond = null;
            }

            _latest = BuildSnapshotLocked();
            snapshot = _latest;
        }

        Raise(snapshot);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        lock (_gate)
        {
            _collecting = false;

            // The last snapshot must not advertise an active collection after
            // disposal: live measurements stop and the active-slot count is unknown.
            _unattributedInFlight = 0;
            foreach (var state in _slots.Values)
            {
                state.IsProcessing = false;
                state.LiveGenerationTokensPerSecond = null;
                state.LiveGenerationRollingTokensPerSecond = null;
                state.LivePromptProcessingTokensPerSecond = null;
            }

            _latest = BuildSnapshotLocked();
        }
    }

    private void Apply(LlamaCppTelemetryObservation observation)
    {
        switch (observation)
        {
            case SlotsConfiguredObservation configured:
                if (configured.SlotCount is int slotCount && slotCount > 0)
                {
                    _configuredSlots = slotCount;
                }

                if (configured.PerSlotContextTokens is long capacity && capacity > 0)
                {
                    _perSlotContextCapacity = capacity;
                }

                if (configured.KvUnified is bool kvUnified)
                {
                    _kvUnified = kvUnified;
                }

                break;

            case PromptProcessingLiveObservation prompt:
                {
                    NoteTask(observation.SlotId, observation.TaskId);
                    var state = TouchSlot(observation.SlotId);
                    state.LivePromptProcessingTokensPerSecond = IsValidRate(prompt.TokensPerSecond) ? prompt.TokensPerSecond : null;

                    // The backend-reported cumulative rate is the Current value
                    // only; the statistical population (Min/Max/Avg) is fed by
                    // genuine incremental token and timing differences, which
                    // NoteLivePromptSample converts and records.
                    NoteLivePromptSample(state, prompt.PromptTokens, prompt.TokensPerSecond, prompt.CumulativeSeconds);
                    break;
                }

            case GenerationProgressLiveObservation generation:
                {
                    NoteTask(observation.SlotId, observation.TaskId);
                    var state = TouchSlot(observation.SlotId);
                    state.LiveGenerationTokensPerSecond = IsValidRate(generation.TokensPerSecond) ? generation.TokensPerSecond : null;
                    state.LiveGenerationRollingTokensPerSecond = IsValidRate(generation.RollingTokensPerSecond ?? 0d) ? generation.RollingTokensPerSecond : null;

                    // The backend-reported cumulative rate is the Current value
                    // only; the statistical population (Min/Max/Avg) is fed by
                    // genuine incremental token and timing differences, which
                    // NoteLiveGenerationSample converts and records.
                    NoteLiveGenerationSample(state, generation.GeneratedTokens, generation.TokensPerSecond);

                    // Generation has begun on this slot: its prompt-processing
                    // phase is over, so the prompt current measurement becomes
                    // inactive while the slot's prompt history is retained. Only
                    // this slot is affected; other slots' live measurements remain.
                    state.LivePromptProcessingTokensPerSecond = null;
                    break;
                }

            case PromptEvalCompletedObservation promptEval:
                {
                    NoteTask(observation.SlotId, observation.TaskId);
                    var state = TouchSlot(observation.SlotId);

                    // The prompt phase just completed: its live rate is now history.
                    state.LivePromptProcessingTokensPerSecond = null;

                    if (IsBoundaryTask(observation.TaskId, state.CurrentTaskId))
                    {
                        // This phase completed before the statistics reset (or
                        // spans the reset boundary). Its full-request timing must
                        // never repopulate the post-reset Min/Max/Avg window with
                        // pre-reset tokens or durations; the valid post-reset live
                        // estimates remain as this phase's only contribution.
                        // Last still reports the completed request's throughput
                        // (documented completed-request semantics).
                        state.LastPromptCumulativeTokens = null;
                        state.LastPromptCumulativeSeconds = null;
                        _promptProcessingStatistics.RecordCompletedPhase(
                            promptEval.Tokens,
                            promptEval.DurationMilliseconds / 1000.0,
                            spansStatisticsReset: true);
                        _lastRequestPromptProcessingTokensPerSecond = promptEval.TokensPerSecond;
                        UpdateSlotLastRequest(observation.SlotId, promptEval.Tokens, null, promptEval.TokensPerSecond, null, null);

                        break;
                    }

                    // Repeated cumulative timing entries for the same request are
                    // counted exactly once, keyed by the request (task) identifier.
                    if (ShouldCountCompletedPhase(state, observation.TaskId, isGeneration: false))
                    {
                        // Reconcile the live counters: the live incremental
                        // estimates for this request are removed before the exact
                        // completed-phase timing is added, so live samples are
                        // never double-counted. The estimates may live in another
                        // slot's state when this completion line omits slot
                        // attribution, so the owner is resolved by task id.
                        var estimateState = ResolveLiveEstimateOwner(observation, isGeneration: false);
                        _promptProcessingStatistics.RecordCompletedPhase(
                            promptEval.Tokens,
                            promptEval.DurationMilliseconds / 1000.0,
                            liveEstimateTokens: estimateState.LivePromptEstimateTokens,
                            liveEstimateDurationSeconds: estimateState.LivePromptEstimateDurationSeconds);
                        estimateState.LivePromptEstimateTokens = 0;
                        estimateState.LivePromptEstimateDurationSeconds = 0;
                        estimateState.LastPromptCumulativeTokens = null;
                        estimateState.LastPromptCumulativeSeconds = null;
                        _lastRequestPromptProcessingTokensPerSecond = promptEval.TokensPerSecond;
                        _lastRequestPromptTokens = promptEval.Tokens;
                        UpdateSlotLastRequest(observation.SlotId, promptEval.Tokens, null, promptEval.TokensPerSecond, null, null);
                    }

                    break;
                }

            case EvalCompletedObservation eval:
                {
                    NoteTask(observation.SlotId, observation.TaskId);
                    var state = TouchSlot(observation.SlotId);

                    // Generation finished: no live generation measurement remains.
                    state.LiveGenerationTokensPerSecond = null;
                    state.LiveGenerationRollingTokensPerSecond = null;

                    if (IsBoundaryTask(observation.TaskId, state.CurrentTaskId))
                    {
                        // This request spans (or completed before) the statistics
                        // reset boundary: its full-request timing would reintroduce
                        // pre-reset tokens and durations into the post-reset
                        // Min/Max/Avg window, so it is not counted there. The valid
                        // post-reset live estimates remain as this request's
                        // contribution. Last still reports the completed request's
                        // overall throughput (documented completed-request
                        // semantics).
                        state.LastEvalCumulativeTokens = null;
                        state.LastEvalImpliedDurationSeconds = null;
                        _generationStatistics.RecordCompletedPhase(
                            eval.Tokens,
                            eval.DurationMilliseconds / 1000.0,
                            spansStatisticsReset: true);
                        _lastRequestGenerationTokensPerSecond = eval.TokensPerSecond;
                        _lastRequestGeneratedTokens = eval.Tokens;
                        _lastRequestCompletedUtc = System.DateTimeOffset.UtcNow;
                        UpdateSlotLastRequest(observation.SlotId, null, eval.Tokens, null, eval.TokensPerSecond, null);
                        break;
                    }

                    if (ShouldCountCompletedPhase(state, observation.TaskId, isGeneration: true))
                    {
                        // Reconcile the live counters: the live incremental
                        // estimates for this request are removed before the exact
                        // completed-phase timing is added, so live samples are
                        // never double-counted. The estimates may live in another
                        // slot's state when this completion line omits slot
                        // attribution, so the owner is resolved by task id.
                        var estimateState = ResolveLiveEstimateOwner(observation, isGeneration: true);
                        _generationStatistics.RecordCompletedPhase(
                            eval.Tokens,
                            eval.DurationMilliseconds / 1000.0,
                            liveEstimateTokens: estimateState.LiveEvalEstimateTokens,
                            liveEstimateDurationSeconds: estimateState.LiveEvalEstimateDurationSeconds);
                        estimateState.LiveEvalEstimateTokens = 0;
                        estimateState.LiveEvalEstimateDurationSeconds = 0;
                        estimateState.LastEvalCumulativeTokens = null;
                        estimateState.LastEvalImpliedDurationSeconds = null;
                        _lastRequestGenerationTokensPerSecond = eval.TokensPerSecond;
                        _lastRequestGeneratedTokens = eval.Tokens;
                        _lastRequestCompletedUtc = System.DateTimeOffset.UtcNow;
                        UpdateSlotLastRequest(observation.SlotId, null, eval.Tokens, null, eval.TokensPerSecond, null);
                    }

                    break;
                }

            case RequestStoppedObservation stopped:
                _lastContextTokensOccupied = stopped.ContextTokens;
                _lastContextOccupancySlotId = stopped.SlotId;
                _lastRequestTruncated = stopped.Truncated;
                ClearInFlight(observation.SlotId);
                ClearLiveMeasurements(observation.SlotId);
                UpdateSlotLastRequest(observation.SlotId, null, null, null, null, stopped);
                break;

            case PrefixSimilarityObservation similarity:
                _lastPrefixSimilarity = similarity.BestSimilarity;
                UpdateSlotPrefixSimilarity(observation.SlotId, similarity.BestSimilarity);
                break;

            case TaskProcessingObservation task:
                NoteTask(observation.SlotId, observation.TaskId);
                MarkTaskActive(observation.SlotId);
                break;
        }
    }

    private static bool IsValidRate(double? tokensPerSecond) =>
        tokensPerSecond.HasValue && double.IsFinite(tokensPerSecond.Value) && tokensPerSecond.Value > 0;

    /// <summary>
    /// True when a completion timing describes a request that is at or behind the
    /// current statistics reset boundary. Backend task identifiers increase
    /// monotonically within one server instance, so a task at or below the
    /// boundary completed before the reset (or spans it) and must not
    /// repopulate the post-reset Min/Max/Avg window. When the line omits its
    /// task identifier, the slot's current task identifier is used instead. A
    /// completion line that names no request at all cannot be proven to belong
    /// to a post-reset request, so once a reset has occurred it is treated as
    /// boundary history (documented limitation: such delayed or duplicate
    /// final timings never repopulate the post-reset Min/Max/Avg window; the
    /// valid post-reset live estimates remain as the contribution).
    /// </summary>
    private bool IsBoundaryTask(long? observedTaskId, long? slotCurrentTaskId)
    {
        if (_resetBoundaryTaskId is not long boundary)
        {
            return false;
        }

        var effectiveTaskId = observedTaskId ?? slotCurrentTaskId;
        if (effectiveTaskId is not long taskId)
        {
            return true;
        }

        return taskId <= boundary;
    }

    /// <summary>
    /// True when a completed-phase timing entry must be counted into the
    /// cumulative statistics. Repeated cumulative timing entries from the same
    /// request carry the same task identifier and are counted exactly once.
    /// When the backend genuinely omits identifying information, the sample is
    /// counted (no attribution can be invented).
    /// </summary>
    private static bool ShouldCountCompletedPhase(SlotState state, long? observedTaskId, bool isGeneration)
    {
        var effectiveTaskId = observedTaskId ?? state.CurrentTaskId;
        if (effectiveTaskId.HasValue)
        {
            var lastCounted = isGeneration ? state.LastCountedEvalTaskId : state.LastCountedPromptTaskId;
            if (lastCounted == effectiveTaskId)
            {
                return false; // Repeated cumulative entry from the same request.
            }

            if (isGeneration)
            {
                state.LastCountedEvalTaskId = effectiveTaskId;
            }
            else
            {
                state.LastCountedPromptTaskId = effectiveTaskId;
            }
        }

        return true;
    }

    /// <summary>
    /// Converts one live prompt processing observation — a cumulative token count
    /// and cumulative elapsed time — into an incremental (tokens, duration) delta
    /// against the slot's previous live measurement, feeding the phase's
    /// token-weighted average. The first observation of a measurement series
    /// only establishes the baseline: tokens generated before the baseline (for
    /// example before a statistics reset) are never counted. A decreasing or
    /// non-finite cumulative measurement also re-establishes the baseline instead
    /// of producing negative or fabricated deltas.
    /// </summary>
    private void NoteLivePromptSample(SlotState state, long? cumulativeTokens, double? rate, double? cumulativeSeconds)
    {
        if (cumulativeTokens is not long tokens || tokens <= 0
            || cumulativeSeconds is not double seconds || seconds <= 0 || !double.IsFinite(seconds)
            || !IsValidRate(rate))
        {
            return;
        }

        if (state.LastPromptCumulativeTokens is long lastTokens && state.LastPromptCumulativeSeconds is double lastSeconds
            && tokens >= lastTokens && seconds >= lastSeconds)
        {
            var deltaTokens = tokens - lastTokens;
            var deltaDuration = seconds - lastSeconds;
            if (deltaTokens > 0 && deltaDuration > 0)
            {
                _promptProcessingStatistics.RecordLiveEstimate(deltaTokens, deltaDuration);
                state.LivePromptEstimateTokens += deltaTokens;
                state.LivePromptEstimateDurationSeconds += deltaDuration;
            }
        }

        state.LastPromptCumulativeTokens = tokens;
        state.LastPromptCumulativeSeconds = seconds;
    }

    /// <summary>
    /// Converts one live generation observation — a cumulative generated-token
    /// count and its cumulative rate — into an incremental (tokens, duration)
    /// delta against the slot's previous live measurement. The cumulative
    /// duration is derived from the reported cumulative measurements themselves
    /// (duration = tokens / rate); when the backend does not report enough
    /// information to derive it, the average is left to the measurements that do
    /// exist rather than fabricating precision. Baseline semantics match
    /// <see cref="NoteLivePromptSample"/>.
    /// </summary>
    private void NoteLiveGenerationSample(SlotState state, long? cumulativeTokens, double? rate)
    {
        if (cumulativeTokens is not long tokens || tokens <= 0 || !IsValidRate(rate))
        {
            return;
        }

        var impliedDuration = tokens / rate!.Value;
        if (!double.IsFinite(impliedDuration) || impliedDuration < 0)
        {
            return;
        }

        if (state.LastEvalCumulativeTokens is long lastTokens && state.LastEvalImpliedDurationSeconds is double lastDuration
            && tokens >= lastTokens && impliedDuration >= lastDuration)
        {
            var deltaTokens = tokens - lastTokens;
            var deltaDuration = impliedDuration - lastDuration;
            if (deltaTokens > 0 && deltaDuration > 0)
            {
                _generationStatistics.RecordLiveEstimate(deltaTokens, deltaDuration);
                state.LiveEvalEstimateTokens += deltaTokens;
                state.LiveEvalEstimateDurationSeconds += deltaDuration;
            }
        }

        state.LastEvalCumulativeTokens = tokens;
        state.LastEvalImpliedDurationSeconds = impliedDuration;
    }

    /// <summary>
    /// Resolves the slot state that owns the live incremental estimates for the
    /// request an observation describes. Completion lines sometimes omit the
    /// slot attribution that the live lines carried; when the request's task
    /// identifier is known, the owning slot is located by task identifier so
    /// the live estimates are reconciled exactly once regardless of which
    /// bucket the completion line landed in.
    /// </summary>
    private SlotState ResolveLiveEstimateOwner(LlamaCppTelemetryObservation observation, bool isGeneration)
    {
        if (observation.TaskId is long taskId)
        {
            foreach (var state in _slots.Values)
            {
                if (state.CurrentTaskId != taskId)
                {
                    continue;
                }

                var hasPendingEstimate = isGeneration
                    ? state.LiveEvalEstimateTokens > 0
                    : state.LivePromptEstimateTokens > 0;
                if (hasPendingEstimate)
                {
                    return state;
                }
            }
        }

        return TouchSlot(observation.SlotId);
    }

    /// <summary>Remembers the current request (task) identifier of a slot when the backend names one.</summary>
    private void NoteTask(int? slotId, long? taskId)
    {
        if (taskId.HasValue)
        {
            TouchSlot(slotId).CurrentTaskId = taskId;
        }
    }

    /// <summary>Clears a slot's live measurements when its request has fully completed.</summary>
    private void ClearLiveMeasurements(int? slotId)
    {
        if (slotId is int id && _slots.TryGetValue(id, out var state))
        {
            state.LiveGenerationTokensPerSecond = null;
            state.LiveGenerationRollingTokensPerSecond = null;
            state.LivePromptProcessingTokensPerSecond = null;
        }
    }

    private SlotState TouchSlot(int? slotId)
    {
        var key = ResolveSlotKey(slotId);
        if (!_slots.TryGetValue(key, out var state))
        {
            state = new SlotState(key);
            _slots[key] = state;
        }

        state.LastActivityUtc = System.DateTimeOffset.UtcNow;
        return state;
    }

    private void MarkTaskActive(int? slotId)
    {
        if (slotId is int id)
        {
            TouchSlot(id).IsProcessing = true;
            return;
        }

        _unattributedInFlight++;
    }

    private void ClearInFlight(int? slotId)
    {
        if (slotId is int id)
        {
            if (_slots.TryGetValue(id, out var state))
            {
                state.IsProcessing = false;
            }

            return;
        }

        if (_unattributedInFlight > 0)
        {
            _unattributedInFlight--;
        }
    }

    private int ResolveSlotKey(int? slotId)
    {
        if (slotId is not int id)
        {
            return UnattributedSlotId;
        }

        // Bounded memory: only the first MaxTrackedSlots distinct identifiers
        // are tracked individually; further identifiers fall into the
        // unattributed bucket rather than growing without limit.
        if (id >= 0 && !_slots.ContainsKey(id) && _slots.Count >= MaxTrackedSlots)
        {
            return UnattributedSlotId;
        }

        return id;
    }

    private void UpdateSlotLastRequest(
        int? slotId,
        long? promptTokens,
        long? generatedTokens,
        double? promptTokensPerSecond,
        double? generationTokensPerSecond,
        RequestStoppedObservation? stopped)
    {
        var state = TouchSlot(slotId);
        if (promptTokens.HasValue)
        {
            state.LastRequestPromptTokens = promptTokens;
        }

        if (generatedTokens.HasValue)
        {
            state.LastRequestGeneratedTokens = generatedTokens;
        }

        if (promptTokensPerSecond.HasValue)
        {
            state.LastRequestPromptTokensPerSecond = promptTokensPerSecond;
        }

        if (generationTokensPerSecond.HasValue)
        {
            state.LastRequestGenerationTokensPerSecond = generationTokensPerSecond;
        }

        if (stopped is not null)
        {
            state.LastRequestTruncated = stopped.Truncated;
            state.ContextTokensOccupied = stopped.ContextTokens;
            state.LastRequestCompletedUtc = System.DateTimeOffset.UtcNow;
        }
    }

    private void UpdateSlotPrefixSimilarity(int? slotId, double similarity)
    {
        TouchSlot(slotId).PrefixSimilarity = similarity;
    }

    private InferenceTelemetrySnapshot BuildSnapshotLocked()
    {
        var capacity = _perSlotContextCapacity;

        // Aggregate live throughput across slots: the sum of every slot's live
        // rate for the corresponding phase. This is the defined behaviour when
        // multiple inference slots are active; a slot without a live measurement
        // for a phase contributes nothing to it.
        double? aggregateGeneration = null;
        double? aggregateGenerationRolling = null;
        double? aggregatePrompt = null;

        // Extrema are retained inside each phase's accumulator as historical
        // running minima/maxima over every valid incremental measurement since
        // the statistics reset: the minimum never increases and the maximum never
        // decreases during continuous sampling. No display-time overlay is needed
        // or applied — the accumulator extrema describe exactly the measurement
        // population the token-weighted average is computed from, so Min ≤ Avg ≤
        // Max holds for every snapshot.
        foreach (var state in _slots.Values)
        {
            aggregateGeneration = AddToAggregate(aggregateGeneration, state.LiveGenerationTokensPerSecond);
            aggregateGenerationRolling = AddToAggregate(aggregateGenerationRolling, state.LiveGenerationRollingTokensPerSecond);
            aggregatePrompt = AddToAggregate(aggregatePrompt, state.LivePromptProcessingTokensPerSecond);
        }

        var slots = _slots.Values
            .OrderBy(state => state.SlotId)
            .Select(state => new SlotInferenceTelemetry
            {
                SlotId = state.SlotId,
                IsProcessing = state.IsProcessing,
                CurrentTaskId = state.CurrentTaskId,
                LiveGenerationTokensPerSecond = state.LiveGenerationTokensPerSecond,
                LivePromptProcessingTokensPerSecond = state.LivePromptProcessingTokensPerSecond,
                ContextCapacityTokens = capacity,
                ContextTokensOccupied = state.ContextTokensOccupied,
                ContextUtilizationPercent = state.ContextTokensOccupied.HasValue && capacity is > 0
                    ? System.Math.Clamp(state.ContextTokensOccupied.Value / (double)capacity.Value * 100.0, 0, 100)
                    : null,
                PrefixSimilarity = state.PrefixSimilarity,
                LastRequestPromptTokens = state.LastRequestPromptTokens,
                LastRequestGeneratedTokens = state.LastRequestGeneratedTokens,
                LastRequestPromptTokensPerSecond = state.LastRequestPromptTokensPerSecond,
                LastRequestGenerationTokensPerSecond = state.LastRequestGenerationTokensPerSecond,
                LastRequestTruncated = state.LastRequestTruncated,
                LastActivityUtc = state.LastActivityUtc,
                LastRequestCompletedUtc = state.LastRequestCompletedUtc,
            })
            .ToArray();

        int activeSlots = _unattributedInFlight;
        foreach (var state in _slots.Values)
        {
            if (state.IsProcessing)
            {
                activeSlots++;
            }
        }

        return new InferenceTelemetrySnapshot
        {
            IsCollecting = _collecting,
            ConfiguredSlots = _configuredSlots,
            ActiveSlots = _collecting ? activeSlots : null,
            PerSlotContextCapacityTokens = capacity,
            KvCacheUnified = _kvUnified,
            KvCacheUtilizationPercent = null,
            LiveGenerationTokensPerSecond = _collecting ? aggregateGeneration : null,
            LiveGenerationRollingTokensPerSecond = _collecting ? aggregateGenerationRolling : null,
            LivePromptProcessingTokensPerSecond = _collecting ? aggregatePrompt : null,
            GenerationStatistics = _generationStatistics.ToStatistics(aggregateGeneration),
            PromptProcessingStatistics = _promptProcessingStatistics.ToStatistics(aggregatePrompt),
            StatisticsResetUtc = _statisticsResetUtc,
            LastRequestGenerationTokensPerSecond = _lastRequestGenerationTokensPerSecond,
            LastRequestPromptProcessingTokensPerSecond = _lastRequestPromptProcessingTokensPerSecond,
            LastRequestPromptTokens = _lastRequestPromptTokens,
            LastRequestGeneratedTokens = _lastRequestGeneratedTokens,
            LastRequestTruncated = _lastRequestTruncated,
            LastContextTokensOccupied = _lastContextTokensOccupied,
            LastContextOccupancySlotId = _lastContextOccupancySlotId,
            LastContextUtilizationPercent = _lastContextTokensOccupied.HasValue && capacity is > 0
                ? System.Math.Clamp(_lastContextTokensOccupied.Value / (double)capacity.Value * 100.0, 0, 100)
                : null,
            LastPrefixSimilarity = _lastPrefixSimilarity,
            LastRequestCompletedUtc = _lastRequestCompletedUtc,
            Slots = slots,
        };
    }

    /// <summary>Adds one slot's live rate into the phase-wide aggregate.</summary>
    private static double? AddToAggregate(double? aggregate, double? value)
    {
        if (!IsValidRate(value))
        {
            return aggregate;
        }

        return aggregate.HasValue ? aggregate.Value + value!.Value : value;
    }

    private void Raise(InferenceTelemetrySnapshot snapshot)
    {
        try
        {
            TelemetryUpdated?.Invoke(snapshot);
        }
        catch
        {
            // A faulty UI handler must never stop telemetry collection.
        }
    }

    /// <summary>Mutable per-slot aggregation state, rebuilt into immutable telemetry on every snapshot.</summary>
    private sealed class SlotState
    {
        public SlotState(int slotId) => SlotId = slotId;

        public int SlotId { get; }

        public bool IsProcessing;
        public long? ContextTokensOccupied;
        public double? PrefixSimilarity;
        public long? LastRequestPromptTokens;
        public long? LastRequestGeneratedTokens;
        public double? LastRequestPromptTokensPerSecond;
        public double? LastRequestGenerationTokensPerSecond;
        public bool? LastRequestTruncated;
        public System.DateTimeOffset? LastActivityUtc;
        public System.DateTimeOffset? LastRequestCompletedUtc;

        // Live (in-flight) measurements of this slot's current request; null
        // while the corresponding phase is inactive.
        public double? LiveGenerationTokensPerSecond;
        public double? LiveGenerationRollingTokensPerSecond;
        public double? LivePromptProcessingTokensPerSecond;

        // Live incremental accounting for the token-weighted average: the last
        // cumulative (tokens, duration) measurement of each phase, used to derive
        // incremental differences, and the total live-estimated contribution of
        // the current request, removed when its exact completed-phase timing
        // arrives. Constant memory: a handful of scalars per slot, never a
        // sample history.
        public long? LastPromptCumulativeTokens;
        public double? LastPromptCumulativeSeconds;
        public double LivePromptEstimateTokens;
        public double LivePromptEstimateDurationSeconds;
        public long? LastEvalCumulativeTokens;
        public double? LastEvalImpliedDurationSeconds;
        public double LiveEvalEstimateTokens;
        public double LiveEvalEstimateDurationSeconds;

        // Request attribution: the current task identifier and the last task
        // identifier counted into each phase's cumulative statistics. Bounded:
        // one identifier per slot per purpose, never a sample history.
        public long? CurrentTaskId;
        public long? LastCountedEvalTaskId;
        public long? LastCountedPromptTaskId;
    }
}