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

    // Live (in-flight) measurements.
    private double? _liveGenerationTokensPerSecond;
    private double? _liveGenerationRollingTokensPerSecond;
    private double? _livePromptProcessingTokensPerSecond;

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
            // last completed request statistics, is reset.
            _configuredSlots = null;
            _perSlotContextCapacity = null;
            _kvUnified = null;
            _liveGenerationTokensPerSecond = null;
            _liveGenerationRollingTokensPerSecond = null;
            _livePromptProcessingTokensPerSecond = null;
            _lastRequestGenerationTokensPerSecond = null;
            _lastRequestPromptProcessingTokensPerSecond = null;
            _lastRequestPromptTokens = null;
            _lastRequestGeneratedTokens = null;
            _lastRequestTruncated = null;
            _lastContextTokensOccupied = null;
            _lastPrefixSimilarity = null;
            _lastRequestCompletedUtc = null;
            _slots.Clear();
            _unattributedInFlight = 0;
            _collecting = true;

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
            _liveGenerationTokensPerSecond = null;
            _liveGenerationRollingTokensPerSecond = null;
            _livePromptProcessingTokensPerSecond = null;
            _unattributedInFlight = 0;
            foreach (var state in _slots.Values)
            {
                state.IsProcessing = false;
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
            _liveGenerationTokensPerSecond = null;
            _liveGenerationRollingTokensPerSecond = null;
            _livePromptProcessingTokensPerSecond = null;
            _unattributedInFlight = 0;
            foreach (var state in _slots.Values)
            {
                state.IsProcessing = false;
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
                _livePromptProcessingTokensPerSecond = prompt.TokensPerSecond;
                TouchSlot(observation.SlotId);
                break;

            case GenerationProgressLiveObservation generation:
                _liveGenerationTokensPerSecond = generation.TokensPerSecond;
                _liveGenerationRollingTokensPerSecond = generation.RollingTokensPerSecond;
                TouchSlot(observation.SlotId);
                break;

            case PromptEvalCompletedObservation promptEval:
                _lastRequestPromptProcessingTokensPerSecond = promptEval.TokensPerSecond;
                _lastRequestPromptTokens = promptEval.Tokens;
                // The prompt phase just completed: its live rate is now history.
                _livePromptProcessingTokensPerSecond = null;
                UpdateSlotLastRequest(observation.SlotId, promptEval.Tokens, null, promptEval.TokensPerSecond, null, null);
                break;

            case EvalCompletedObservation eval:
                _lastRequestGenerationTokensPerSecond = eval.TokensPerSecond;
                _lastRequestGeneratedTokens = eval.Tokens;
                _lastRequestCompletedUtc = System.DateTimeOffset.UtcNow;
                // Generation finished: no live generation measurement remains.
                _liveGenerationTokensPerSecond = null;
                _liveGenerationRollingTokensPerSecond = null;
                UpdateSlotLastRequest(observation.SlotId, null, eval.Tokens, null, eval.TokensPerSecond, null);
                break;

            case RequestStoppedObservation stopped:
                _lastContextTokensOccupied = stopped.ContextTokens;
                _lastRequestTruncated = stopped.Truncated;
                ClearInFlight(observation.SlotId);
                UpdateSlotLastRequest(observation.SlotId, null, null, null, null, stopped);
                break;

            case PrefixSimilarityObservation similarity:
                _lastPrefixSimilarity = similarity.BestSimilarity;
                UpdateSlotPrefixSimilarity(observation.SlotId, similarity.BestSimilarity);
                break;

            case TaskProcessingObservation task:
                MarkTaskActive(observation.SlotId);
                break;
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

        var slots = _slots.Values
            .OrderBy(state => state.SlotId)
            .Select(state => new SlotInferenceTelemetry
            {
                SlotId = state.SlotId,
                IsProcessing = state.IsProcessing,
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
            LiveGenerationTokensPerSecond = _liveGenerationTokensPerSecond,
            LiveGenerationRollingTokensPerSecond = _liveGenerationRollingTokensPerSecond,
            LivePromptProcessingTokensPerSecond = _livePromptProcessingTokensPerSecond,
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
    }
}