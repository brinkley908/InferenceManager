using InferenceManager.Core;

namespace InferenceManager.UI.ViewModels;

/// <summary>
/// Shared formatting for the consolidated throughput cards so the dashboard
/// and monitoring pages render identical typography and units for both phases.
/// </summary>
public static class ThroughputText
{
    /// <summary>
    /// Current live throughput text: the measured rate while the phase is
    /// active, "Idle" when telemetry collection is active but the phase is
    /// inactive, or the not-available placeholder when not collecting. Never
    /// rendered as zero.
    /// </summary>
    public static string Current(double? tokensPerSecond, bool isCollecting) =>
        tokensPerSecond.HasValue && double.IsFinite(tokensPerSecond.Value)
            ? MetricFormat.FormatRate(tokensPerSecond)
            : isCollecting
                ? "Idle"
                : MetricFormat.NotAvailable;

    /// <summary>
    /// One consistent line with the minimum, maximum, token-weighted average and
    /// last completed request throughputs since the statistics reset.
    /// </summary>
    public static string StatisticsLine(ThroughputStatistics statistics) =>
        "Min " + MetricFormat.FormatRate(statistics.MinimumTokensPerSecond)
        + "  ·  Max " + MetricFormat.FormatRate(statistics.MaximumTokensPerSecond)
        + "  ·  Avg " + MetricFormat.FormatRate(statistics.AverageTokensPerSecond)
        + "  ·  Last " + MetricFormat.FormatRate(statistics.LastRequestTokensPerSecond);
}