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

    // Last completed request measurements.
    private double? _lastRequestGenerationTokensPerSecond;
    private double? _lastRequestPromptProcessingTokensPerSecond;
    private long? _lastRequestPromptTokens;
    private long? _lastRequestGeneratedTokens;
    private bool? _lastRequestTruncated;
    private long? _lastContextTokensOccupied;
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
            _lastPrefixSimilarity = null;
            _lastRequestCompletedUtc = null;
            _generationStatistics.Reset();
            _promptProcessingStatistics.Reset();
            _statisticsResetUtc = System.DateTimeOffset.UtcNow;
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
            }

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
                    break;
                }

            case GenerationProgressLiveObservation generation:
                {
                    NoteTask(observation.SlotId, observation.TaskId);
                    var state = TouchSlot(observation.SlotId);
                    state.LiveGenerationTokensPerSecond = IsValidRate(generation.TokensPerSecond) ? generation.TokensPerSecond : null;
                    state.LiveGenerationRollingTokensPerSecond = IsValidRate(generation.RollingTokensPerSecond ?? 0d) ? generation.RollingTokensPerSecond : null;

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

                    // Repeated cumulative timing entries for the same request are
                    // counted exactly once, keyed by the request (task) identifier.
                    if (ShouldCountCompletedPhase(state, observation.TaskId, isGeneration: false))
                    {
                        _promptProcessingStatistics.RecordCompletedPhase(promptEval.Tokens, promptEval.DurationMilliseconds / 1000.0);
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

                    if (ShouldCountCompletedPhase(state, observation.TaskId, isGeneration: true))
                    {
                        _generationStatistics.RecordCompletedPhase(eval.Tokens, eval.DurationMilliseconds / 1000.0);
                        _lastRequestGenerationTokensPerSecond = eval.TokensPerSecond;
                        _lastRequestGeneratedTokens = eval.Tokens;
                        _lastRequestCompletedUtc = System.DateTimeOffset.UtcNow;
                        UpdateSlotLastRequest(observation.SlotId, null, eval.Tokens, null, eval.TokensPerSecond, null);
                    }

                    break;
                }

            case RequestStoppedObservation stopped:
                _lastContextTokensOccupied = stopped.ContextTokens;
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

        // Request attribution: the current task identifier and the last task
        // identifier counted into each phase's cumulative statistics. Bounded:
        // one identifier per slot per purpose, never a sample history.
        public long? CurrentTaskId;
        public long? LastCountedEvalTaskId;
        public long? LastCountedPromptTaskId;
    }
}