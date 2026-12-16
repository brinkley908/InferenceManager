using InferenceManager.Core;

namespace InferenceManager.UI.ViewModels;

/// <summary>
/// Shared formatting for the consolidated throughput cards so the dashboard
/// and monitoring pages render identical typography and units for both phases.
/// </summary>
public static class ThroughputText
{
    /// <summary>
    /// Current live throughput text: the measured rate (one decimal place, no
    /// unit — the card heading carries the unit) while the phase is active,
    /// "Idle" when telemetry collection is active but the phase is inactive, or
    /// the not-available placeholder when not collecting. Never rendered as a
    /// fabricated zero.
    /// </summary>
    public static string Current(double? tokensPerSecond, bool isCollecting) =>
        tokensPerSecond.HasValue && double.IsFinite(tokensPerSecond.Value)
            ? MetricFormat.FormatRateValue(tokensPerSecond)
            : isCollecting
                ? "Idle"
                : MetricFormat.NotAvailable;

    /// <summary>
    /// Plain single-decimal text for a statistical value (Min, Max, Avg, Last).
    /// Null renders as the not-available placeholder, never as zero.
    /// </summary>
    public static string Statistic(double? tokensPerSecond) =>
        MetricFormat.FormatRateValue(tokensPerSecond);
}