namespace InferenceManager.Core;

/// <summary>
/// Immutable view of the cumulative throughput statistics for one inference
/// phase (generation or prompt processing). Null members are measurements that
/// are not available and must never be displayed as zero.
/// </summary>
public sealed record ThroughputStatistics
{
    /// <summary>An empty statistics record: every measurement unavailable.</summary>
    public static readonly ThroughputStatistics Empty = new();

    /// <summary>
    /// Current (live) throughput of the active inference phase, tok/s; null when
    /// the phase is inactive. This is the largest and most prominent displayed value.
    /// </summary>
    public double? CurrentTokensPerSecond { get; init; }

    /// <summary>
    /// Lowest valid throughput observed since the statistics reset: completed
    /// -phase throughputs and live incremental (tokens, duration) measurement
    /// rates. This is a historical extremum: it never increases during continuous
    /// sampling. The average is computed from exactly this measurement
    /// population, so Min ≤ Avg ≤ Max holds for every snapshot. Raw backend
    /// cumulative rate reports are not part of this population; they are reported
    /// as the Current value.
    /// </summary>
    public double? MinimumTokensPerSecond { get; init; }

    /// <summary>
    /// Highest valid throughput observed since the statistics reset, defined
    /// exactly as <see cref="MinimumTokensPerSecond"/> is for the maximum: this
    /// is a historical extremum that never decreases during continuous sampling,
    /// and Min ≤ Avg ≤ Max always holds.
    /// </summary>
    public double? MaximumTokensPerSecond { get; init; }

    /// <summary>
    /// Token-weighted average throughput since the statistics reset: total
    /// processed or generated tokens divided by their accumulated processing
    /// duration, continuously updated as live incremental token and timing
    /// deltas arrive. Never an average of throughput rate samples. Because
    /// Min/Max are taken over this same measurement population, Min ≤ Avg ≤ Max
    /// holds for every snapshot, allowing floating-point tolerance.
    /// </summary>
    public double? AverageTokensPerSecond { get; init; }

    /// <summary>
    /// Throughput of the most recent completed request's phase, tok/s. Unlike
    /// Min/Max/Avg, Last describes the full completed request even when that
    /// request spans a statistics reset boundary: it is the completed-request
    /// throughput by definition and never contributes to Min/Max/Avg.
    /// </summary>
    public double? LastRequestTokensPerSecond { get; init; }

    /// <summary>Total tokens counted into the average since the statistics reset.</summary>
    public long TotalTokens { get; init; }

    /// <summary>Total processing duration (seconds) counted into the average since the reset.</summary>
    public double TotalDurationSeconds { get; init; }

    /// <summary>Number of distinct completed phases counted since the statistics reset.</summary>
    public int CompletedPhases { get; init; }
}

/// <summary>
/// Bounded, constant-memory accumulator for one throughput phase's historical
/// statistics: minimum, maximum, token-weighted average and last completed
/// request. Memory use does not grow with the number of requests — only running
/// counters and extrema are retained, never sample histories. Invalid samples
/// (non-finite or non-positive throughputs, non-positive durations) are excluded
/// from the accumulated statistics. All members are thread-safe.
/// <para>
/// Measurement population: Min and Max are historical running extrema over every
/// valid incremental measurement observed since the statistics reset — each live
/// incremental (tokens, duration) delta contributes its own rate, and each
/// completed-phase throughput contributes its rate. Extrema only ever widen: the
/// minimum never increases and the maximum never decreases during continuous
/// sampling. Because the average is the duration-weighted mean of those same
/// measurements, Min ≤ Avg ≤ Max always holds. Raw backend-reported cumulative
/// rates are not a statistical population and never enter Min/Max/Avg; they are
/// reported separately as the Current value.
/// </para>
/// </summary>
public sealed class ThroughputStatisticsAccumulator
{
    private readonly object _gate = new();

    private bool _hasMinimum;
    private bool _hasMaximum;
    private double _minimum;
    private double _maximum;
    private double _totalTokens;
    private double _totalDurationSeconds;
    private int _completedPhases;
    private bool _hasLast;
    private double _last;

    /// <summary>
    /// Adds one incremental (tokens, duration) delta derived from live cumulative
    /// measurements to the token-weighted average accumulators and to the
    /// historical extrema. Deltas must be genuine incremental differences: the
    /// same cumulative measurement must never contribute twice. Invalid deltas
    /// (non-positive or non-finite) are excluded rather than fabricated into
    /// precision.
    /// <para>
    /// Each valid delta is a genuine incremental throughput measurement and is
    /// ratcheted into the historical Min/Max: the minimum only ever decreases and
    /// the maximum only ever increases. Live extrema are retained permanently —
    /// a later completed-phase reconciliation removes the live (tokens, duration)
    /// contribution from the average totals but never erases the observed
    /// historical extrema, so Min/Max faithfully represent the lowest and highest
    /// valid incremental measurements since the statistics reset.
    /// </para>
    /// </summary>
    /// <param name="tokens">Incremental tokens processed or generated during the interval.</param>
    /// <param name="durationSeconds">Duration of that interval, in seconds.</param>
    public void RecordLiveEstimate(double tokens, double durationSeconds)
    {
        if (tokens <= 0 || !double.IsFinite(tokens) || durationSeconds <= 0 || !double.IsFinite(durationSeconds))
        {
            return;
        }

        lock (_gate)
        {
            _totalTokens += tokens;
            _totalDurationSeconds += durationSeconds;

            // Historical extrema retention: every valid incremental measurement
            // widens the observed range. This is what keeps Max from decreasing
            // and Min from increasing across successive live samples.
            var tokensPerSecond = tokens / durationSeconds;
            if (!_hasMinimum || tokensPerSecond < _minimum)
            {
                _minimum = tokensPerSecond;
                _hasMinimum = true;
            }

            if (!_hasMaximum || tokensPerSecond > _maximum)
            {
                _maximum = tokensPerSecond;
                _hasMaximum = true;
            }
        }
    }

    /// <summary>
    /// Records one completed phase of this throughput measurement. Repeated
    /// cumulative timing entries for the same request are filtered by the caller
    /// (task-identifier attribution), not here: this accumulator counts every
    /// accepted sample exactly once.
    /// </summary>
    /// <param name="tokens">Tokens processed or generated by the completed phase.</param>
    /// <param name="durationSeconds">Duration of the completed phase, in seconds.</param>
    /// <param name="liveEstimateTokens">
    /// Tokens already contributed to the average by live incremental estimates
    /// for this same request. They are removed before the exact completed-phase
    /// measurement is added, so live samples are never double-counted.
    /// </param>
    /// <param name="liveEstimateDurationSeconds">
    /// Processing duration already contributed to the average by live incremental
    /// estimates for this same request; removed alongside
    /// <paramref name="liveEstimateTokens"/>.
    /// </param>
    /// <param name="spansStatisticsReset">
    /// True when this phase's timing describes a request that completed before
    /// the current statistics reset boundary or spans that boundary. Such a
    /// timing must never reintroduce pre-reset tokens or durations into the
    /// post-reset Min/Max/Avg population: the phase contributes nothing to those
    /// statistics and the valid post-reset live estimates are retained as its
    /// only contribution. Only the documented Last value (completed-request
    /// throughput semantics) is updated.
    /// </param>
    public void RecordCompletedPhase(
        long tokens,
        double durationSeconds,
        double liveEstimateTokens = 0,
        double liveEstimateDurationSeconds = 0,
        bool spansStatisticsReset = false)
    {
        // Invalid samples never enter the statistics: a non-positive duration or
        // token count cannot yield a meaningful throughput.
        if (tokens <= 0 || !double.IsFinite(durationSeconds) || durationSeconds <= 0)
        {
            return;
        }

        var tokensPerSecond = tokens / durationSeconds;
        if (!double.IsFinite(tokensPerSecond) || tokensPerSecond <= 0)
        {
            return;
        }

        lock (_gate)
        {
            // Last describes the most recently completed request's phase, whatever
            // the reset boundary says about it (documented Last semantics).
            _last = tokensPerSecond;
            _hasLast = true;

            if (spansStatisticsReset)
            {
                // A phase completed before the reset, or spanning the reset
                // boundary, must not repopulate the post-reset Min/Max/Avg
                // window with its full-request tokens or durations. The valid
                // post-reset live estimates already in the totals remain as
                // this phase's contribution.
                return;
            }

            // Reconcile the live counters: the live incremental estimates for
            // this request are superseded by its exact completed-phase timing.
            // Removing them before adding the exact measurement guarantees the
            // request contributes exactly once to the token-weighted average,
            // and the totals can never become negative.
            if (liveEstimateTokens > 0 && double.IsFinite(liveEstimateTokens))
            {
                _totalTokens = Math.Max(0, _totalTokens - liveEstimateTokens);
            }

            if (liveEstimateDurationSeconds > 0 && double.IsFinite(liveEstimateDurationSeconds))
            {
                _totalDurationSeconds = Math.Max(0, _totalDurationSeconds - liveEstimateDurationSeconds);
            }

            if (!_hasMinimum || tokensPerSecond < _minimum)
            {
                _minimum = tokensPerSecond;
                _hasMinimum = true;
            }

            if (!_hasMaximum || tokensPerSecond > _maximum)
            {
                _maximum = tokensPerSecond;
                _hasMaximum = true;
            }

            _totalTokens += tokens;
            _totalDurationSeconds += durationSeconds;
            _completedPhases++;
        }
    }

    /// <summary>
    /// Clears the accumulated historical statistics (minimum, maximum,
    /// token-weighted average, completed-phase count and last-request value).
    /// This is a pure statistics operation: it never affects live inference.
    /// </summary>
    public void Reset()
    {
        lock (_gate)
        {
            _hasMinimum = false;
            _hasMaximum = false;
            _minimum = 0;
            _maximum = 0;
            _totalTokens = 0;
            _totalDurationSeconds = 0;
            _completedPhases = 0;
            _hasLast = false;
            _last = 0;
        }
    }

    /// <summary>Copies the accumulated state into an immutable record.</summary>
    public ThroughputStatistics ToStatistics(double? currentTokensPerSecond = null)
    {
        lock (_gate)
        {
            return new ThroughputStatistics
            {
                CurrentTokensPerSecond = IsValidSample(currentTokensPerSecond) ? currentTokensPerSecond : null,
                MinimumTokensPerSecond = _hasMinimum ? _minimum : null,
                MaximumTokensPerSecond = _hasMaximum ? _maximum : null,
                // Token-weighted average: total tokens over accumulated duration.
                AverageTokensPerSecond = _totalDurationSeconds > 0 && _totalTokens > 0
                    ? _totalTokens / _totalDurationSeconds
                    : null,
                LastRequestTokensPerSecond = _hasLast ? _last : null,
                TotalTokens = _completedPhases > 0 ? (long)_totalTokens : 0,
                TotalDurationSeconds = _completedPhases > 0 ? _totalDurationSeconds : 0,
                CompletedPhases = _completedPhases,
            };
        }
    }

    internal static bool IsValidSample(double? tokensPerSecond) =>
        tokensPerSecond.HasValue && double.IsFinite(tokensPerSecond.Value) && tokensPerSecond.Value > 0;
}