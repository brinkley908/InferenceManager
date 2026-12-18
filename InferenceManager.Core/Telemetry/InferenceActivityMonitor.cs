namespace InferenceManager.Core;

/// <summary>
/// The inferred inference activity of the managed server, derived exclusively
/// from real lifecycle and telemetry evidence (server state transitions and
/// observed inference telemetry snapshots). Never inferred from the lifecycle
/// of any external development agent: an idle slot set means the server is
/// awaiting requests, not that any external task has completed.
/// </summary>
public enum InferenceActivityState
{
    /// <summary>No lifecycle evidence observed yet.</summary>
    Unknown = 0,

    /// <summary>The managed server is stopped.</summary>
    ServerStopped = 1,

    /// <summary>A new managed server instance is starting.</summary>
    ServerStarting = 2,

    /// <summary>The server is running and telemetry is live, with no request in flight.</summary>
    AwaitingRequests = 3,

    /// <summary>At least one request is processing its prompt.</summary>
    ProcessingPrompt = 4,

    /// <summary>At least one request is generating tokens.</summary>
    Generating = 5,

    /// <summary>Prompt processing and generation are simultaneously in flight (across slots).</summary>
    PromptAndGeneration = 6,

    /// <summary>A request is active but no throughput telemetry has been observed for it yet.</summary>
    AwaitingTelemetry = 7,

    /// <summary>Monitoring is suspended or telemetry is unavailable.</summary>
    Suspended = 8,

    /// <summary>The managed server has failed.</summary>
    Failed = 9,
}

/// <summary>
/// Immutable snapshot of the inferred inference activity, recomputed from real
/// lifecycle and telemetry evidence. Null members are measurements that are not
/// currently available and must never be rendered as zero or fabricated.
/// </summary>
public sealed record InferenceActivityStatus
{
    public static readonly InferenceActivityStatus Empty = new();

    public InferenceActivityState State { get; init; } = InferenceActivityState.Unknown;

    /// <summary>Number of slots currently processing a request, when known.</summary>
    public int? ActiveSlots { get; init; }

    /// <summary>Configured slot count reported by the server, when known.</summary>
    public int? ConfiguredSlots { get; init; }

    /// <summary>
    /// Completed inference request count for the current server instance and
    /// statistics window. Counts accepted generation completion timings exactly
    /// once per request; repeated completion messages are suppressed by the
    /// telemetry source's task attribution. A new server instance begins the
    /// count at zero; a statistics window reset preserves the count (it is never
    /// decremented by a reset).
    /// </summary>
    public long CompletedRequests { get; init; }

    /// <summary>
    /// Elapsed duration of the current contiguous period of inference activity,
    /// measured from its first observed moment; null when no request is in flight
    /// or while telemetry monitoring is suspended (the accuracy of an in-flight
    /// request cannot be established without telemetry evidence).
    /// </summary>
    public TimeSpan? ActiveRequestDuration { get; init; }

    /// <summary>
    /// Time since the last observed inference activity; null until the first
    /// activity of the current server instance, after a new instance begins and
    /// while telemetry monitoring is suspended (no activity is being observed,
    /// so the value would not be a live measurement). The last-activity moment
    /// never carries over from a previous server instance.
    /// </summary>
    public TimeSpan? SinceLastActivity { get; init; }

    /// <summary>Uptime of the current managed server instance; null when not running.</summary>
    public TimeSpan? ServerUptime { get; init; }
}

/// <summary>
/// Backend-independent inference activity state machine. Consumes the managed
/// server's lifecycle states and backend-neutral telemetry snapshots and derives
/// the single most accurate activity description from both evidence sources.
/// All public members are thread-safe. An optional controllable clock makes the
/// elapsed-time semantics deterministic in automated tests; the optional periodic
/// tick keeps elapsed displays updating during periods without telemetry events.
/// </summary>
public sealed class InferenceActivityMonitor : IDisposable
{
    private readonly object _gate = new();
    private readonly Func<DateTimeOffset> _clock;
    private readonly MonitoringSettings? _settings;
    private readonly System.Threading.Timer? _timer;
    private int _disposed;

    private ServerState _serverState = ServerState.Stopped;
    private InferenceTelemetrySnapshot? _snapshot;
    private long _completedPhasesBaseline;
    private long _completedRequests;
    private DateTimeOffset? _activeRequestStartedUtc;
    private DateTimeOffset? _lastActivityUtc;
    private DateTimeOffset? _serverStartedUtc;
    private InferenceActivityStatus _status = InferenceActivityStatus.Empty;

    /// <param name="clock">Current-time source; defaults to the system clock.</param>
    /// <param name="settings">
    /// Monitoring preferences. When supplied, the monitor reports
    /// <see cref="InferenceActivityState.Suspended"/> while every telemetry-derived
    /// metric is disabled (Minimal mode or all telemetry metrics disabled).
    /// </param>
    /// <param name="elapsedUpdateInterval">
    /// Optional period for the elapsed-display refresh tick. Null or non-positive
    /// disables the timer; automated tests then drive <see cref="RefreshElapsed"/>
    /// from a controllable clock instead of waiting in real time.
    /// </param>
    public InferenceActivityMonitor(
        Func<DateTimeOffset>? clock = null,
        MonitoringSettings? settings = null,
        TimeSpan? elapsedUpdateInterval = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _settings = settings;

        if (elapsedUpdateInterval is TimeSpan interval && interval > TimeSpan.Zero)
        {
            _timer = new System.Threading.Timer(_ => RefreshElapsed(), null, interval, interval);
        }
    }

    /// <summary>Raised after every change to the activity status, including elapsed-time updates.</summary>
    public event Action<InferenceActivityStatus>? ActivityChanged;

    /// <summary>Most recent activity status.</summary>
    public InferenceActivityStatus Status
    {
        get
        {
            lock (_gate)
            {
                return _status;
            }
        }
    }

    /// <summary>
    /// Observes one telemetry snapshot. Completion counting follows the telemetry
    /// source's accepted generation completions: increases are counted and a
    /// decrease (a statistics window reset) re-baselines the source's counter
    /// without decrementing the monitor's completed count. A new server instance
    /// resets the completed count to zero via the lifecycle channel
    /// (<see cref="ObserveState(ServerState)"/>), not via a snapshot decrease.
    /// </summary>
    public void Observe(InferenceTelemetrySnapshot? snapshot)
    {
        var now = _clock();
        Action<InferenceActivityStatus>? raise = null;
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            _snapshot = snapshot;

            var completedPhases = snapshot?.GenerationStatistics.CompletedPhases ?? 0;
            if (completedPhases > _completedPhasesBaseline)
            {
                _completedRequests += completedPhases - _completedPhasesBaseline;
            }

            // A decrease means the statistics window reset or a new server
            // instance began: re-baseline without counting the difference.
            _completedPhasesBaseline = completedPhases;

            if (HasActiveRequest(snapshot))
            {
                _activeRequestStartedUtc ??= now;
                _lastActivityUtc = now;
            }
            else
            {
                _activeRequestStartedUtc = null;
            }

            if (RecomputeLocked(now))
            {
                raise = RaiseStatusChanged;
            }
        }

        raise?.Invoke(_status);
    }

    /// <summary>Observes a managed-server lifecycle transition.</summary>
    public void ObserveState(ServerState state)
    {
        var now = _clock();
        Action<InferenceActivityStatus>? raise = null;
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            var previousState = _serverState;
            _serverState = state;

            // A new managed server instance is beginning. The controller reports
            // Starting before Running for every launch — manual Start, Restart
            // and post-failure recovery alike — so Starting is the authoritative
            // "new instance" signal; a Running transition from any other state
            // is handled defensively the same way. Request tracking is scoped to
            // a single instance and must never carry over from the previous one.
            if (IsNewInstanceBegin(state, previousState))
            {
                ResetInstanceScopedTrackingLocked();
            }

            // Uptime belongs to the current managed process instance: it begins
            // with Running and ends with Stopped, Failed or a new Starting phase.
            _serverStartedUtc = state == ServerState.Running ? _serverStartedUtc ?? now : null;

            if (RecomputeLocked(now))
            {
                raise = RaiseStatusChanged;
            }
        }

        raise?.Invoke(_status);
    }

    /// <summary>
    /// Notifies that monitoring preferences changed; the suspension state is
    /// re-evaluated (e.g. switching to Minimal mode suspends telemetry display).
    /// </summary>
    public void ObserveMonitoringChanged()
    {
        var now = _clock();
        Action<InferenceActivityStatus>? raise = null;
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            if (RecomputeLocked(now))
            {
                raise = RaiseStatusChanged;
            }
        }

        raise?.Invoke(_status);
    }

    /// <summary>
    /// Recomputes the elapsed-time-derived members against the clock and raises
    /// the change event when the status changed. Used by the periodic tick so
    /// elapsed displays keep updating during periods without telemetry events.
    /// </summary>
    public void RefreshElapsed() => ObserveMonitoringChanged();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _timer?.Dispose();
    }

    private void RaiseStatusChanged(InferenceActivityStatus status) => ActivityChanged?.Invoke(status);

    private bool IsTelemetrySuspended() => _settings is not null && !_settings.IsAnyTelemetryCollecting;

    /// <summary>True when the telemetry evidence shows a request in flight.</summary>
    private static bool HasActiveRequest(InferenceTelemetrySnapshot? snapshot)
    {
        if (snapshot is not { IsCollecting: true })
        {
            return false;
        }

        if ((snapshot.ActiveSlots ?? 0) > 0)
        {
            return true;
        }

        foreach (var slot in snapshot.Slots)
        {
            if (slot.IsProcessing
                || IsValidRate(slot.LiveGenerationTokensPerSecond)
                || IsValidRate(slot.LivePromptProcessingTokensPerSecond))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsValidRate(double? tokensPerSecond) =>
        tokensPerSecond.HasValue && double.IsFinite(tokensPerSecond.Value) && tokensPerSecond.Value > 0;

    private static TimeSpan ClampElapsed(TimeSpan elapsed) =>
        elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;

    /// <summary>
    /// True when the observed lifecycle transition marks the beginning of a new
    /// managed server instance: every launch passes through Starting, and a
    /// Running transition from any other state is treated defensively as a new
    /// instance as well.
    /// </summary>
    private static bool IsNewInstanceBegin(ServerState state, ServerState previousState) =>
        state == ServerState.Starting
        || (state == ServerState.Running && previousState is not (ServerState.Starting or ServerState.Running));

    /// <summary>
    /// Clears all request tracking scoped to a single server instance: the
    /// completed-request count and its baseline, the last-activity moment, the
    /// in-flight request start and the previous instance's telemetry evidence.
    /// Lifecycle evidence outside the request scope (lifecycle counters shown
    /// while stopped) is untouched. Must be called under the gate.
    /// </summary>
    private void ResetInstanceScopedTrackingLocked()
    {
        _completedRequests = 0;
        _completedPhasesBaseline = 0;
        _activeRequestStartedUtc = null;
        _lastActivityUtc = null;
        _snapshot = null;
    }

    /// <summary>
    /// Recomputes the status from the current evidence and returns true when it
    /// changed. Must be called under the gate.
    /// </summary>
    private bool RecomputeLocked(DateTimeOffset now)
    {
        // While telemetry monitoring is suspended no inference activity is being
        // observed: an in-flight request may have completed unnoticed, so the
        // elapsed-time measurements derived from activity evidence must not be
        // presented as live values. Lifecycle evidence (server uptime) remains
        // independent of the monitoring mode.
        var suspended = IsTelemetrySuspended();

        var status = new InferenceActivityStatus
        {
            State = ComputeStateLocked(),
            ActiveSlots = _snapshot is { IsCollecting: true } ? _snapshot.ActiveSlots : null,
            ConfiguredSlots = _snapshot?.ConfiguredSlots,
            CompletedRequests = _completedRequests,
            ActiveRequestDuration = !suspended && _activeRequestStartedUtc.HasValue && HasActiveRequest(_snapshot)
                ? ClampElapsed(now - _activeRequestStartedUtc.Value)
                : null,
            SinceLastActivity = !suspended && _lastActivityUtc.HasValue
                ? ClampElapsed(now - _lastActivityUtc.Value)
                : null,
            ServerUptime = _serverStartedUtc.HasValue
                ? ClampElapsed(now - _serverStartedUtc.Value)
                : null,
        };

        if (Equals(_status, status))
        {
            return false;
        }

        _status = status;
        return true;
    }

    private InferenceActivityState ComputeStateLocked()
    {
        switch (_serverState)
        {
            case ServerState.Starting:
                return InferenceActivityState.ServerStarting;
            case ServerState.Failed:
                return InferenceActivityState.Failed;
            case ServerState.Stopping:
                // The instance is terminating: report the lifecycle state, not an
                // activity state. Inference activity ends with the instance.
                return InferenceActivityState.ServerStopped;
            case ServerState.Running:
                return ComputeRunningStateLocked();
            default:
                return InferenceActivityState.ServerStopped;
        }
    }

    private InferenceActivityState ComputeRunningStateLocked()
    {
        // Distinguish suspended monitoring from genuinely idle inference.
        if (IsTelemetrySuspended())
        {
            return InferenceActivityState.Suspended;
        }

        var snapshot = _snapshot;
        if (snapshot is not { IsCollecting: true })
        {
            // The server is running but no telemetry evidence is available.
            return InferenceActivityState.Suspended;
        }

        if (!HasActiveRequest(snapshot))
        {
            return InferenceActivityState.AwaitingRequests;
        }

        var promptActive = false;
        var generationActive = false;
        foreach (var slot in snapshot.Slots)
        {
            promptActive |= IsValidRate(slot.LivePromptProcessingTokensPerSecond);
            generationActive |= IsValidRate(slot.LiveGenerationTokensPerSecond);
        }

        if (!promptActive && !generationActive)
        {
            return InferenceActivityState.AwaitingTelemetry;
        }

        if (promptActive && generationActive)
        {
            return InferenceActivityState.PromptAndGeneration;
        }

        return generationActive
            ? InferenceActivityState.Generating
            : InferenceActivityState.ProcessingPrompt;
    }
}