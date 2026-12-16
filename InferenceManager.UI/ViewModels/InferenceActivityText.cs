using InferenceManager.Core;

namespace InferenceManager.UI.ViewModels;

/// <summary>
/// Shared presentation logic for the inference activity indicator and context
/// occupancy card, so the dashboard and monitoring pages render identical text,
/// formatting and activity states from the same evidence. Null members are
/// measurements that are not available; they render as the not-available
/// placeholder and are never fabricated as zero.
/// </summary>
public static class InferenceActivityText
{
    /// <summary>
    /// Plain-language description of the inferred inference activity. An idle
    /// slot set is reported as awaiting requests — never as a completed
    /// development task.
    /// </summary>
    public static string StateText(InferenceActivityState state) => state switch
    {
        InferenceActivityState.Unknown => MetricFormat.NotAvailable,
        InferenceActivityState.ServerStopped => "Server stopped",
        InferenceActivityState.ServerStarting => "Server starting…",
        InferenceActivityState.AwaitingRequests => "Awaiting requests",
        InferenceActivityState.ProcessingPrompt => "Processing prompt",
        InferenceActivityState.Generating => "Generating tokens",
        InferenceActivityState.PromptAndGeneration => "Prompt processing + generating",
        InferenceActivityState.AwaitingTelemetry => "Active request awaiting telemetry",
        InferenceActivityState.Suspended => "Monitoring suspended / telemetry unavailable",
        InferenceActivityState.Failed => "Server failed",
        _ => MetricFormat.NotAvailable,
    };

    public static string StateText(InferenceActivityStatus status) =>
        StateText(status?.State ?? InferenceActivityState.Unknown);

    /// <summary>Active versus configured inference slots, or the not-available placeholder.</summary>
    public static string SlotsText(InferenceActivityStatus status) =>
        MetricFormat.FormatSlotPair(status?.ActiveSlots, status?.ConfiguredSlots);

    /// <summary>
    /// Completed inference request count for the current server instance and
    /// statistics window. The counter is re-baselined — never decremented — when
    /// the statistics window resets or a new server instance begins.
    /// </summary>
    public static string CompletedRequestsText(InferenceActivityStatus status) =>
        (status?.CompletedRequests ?? 0).ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " completed requests";

    public static string DurationText(System.TimeSpan? duration) =>
        duration.HasValue ? MetricFormat.FormatDuration(duration.Value) : MetricFormat.NotAvailable;

    public static string ActiveRequestDurationText(InferenceActivityStatus status) =>
        DurationText(status?.ActiveRequestDuration);

    public static string SinceLastActivityText(InferenceActivityStatus status) =>
        DurationText(status?.SinceLastActivity);

    public static string ServerUptimeText(InferenceActivityStatus status) =>
        DurationText(status?.ServerUptime);

    /// <summary>
    /// Concise indication of what the displayed context occupancy measurement
    /// represents: it always describes the most recent completed request; while
    /// requests are in flight the text says so explicitly, so a stale-looking
    /// measurement is never mistaken for a live one.
    /// </summary>
    public static string OccupancyBasisText(int? activeSlots) =>
        activeSlots is > 0
            ? "last completed request — request in flight"
            : "last completed request";

    /// <summary>Slot attribution of the displayed occupancy measurement, when known.</summary>
    public static string OccupancySlotText(int? slotId) =>
        slotId is >= 0 ? "slot " + slotId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : MetricFormat.NotAvailable;

    /// <summary>
    /// Supporting line of the context occupancy card: occupied tokens against
    /// capacity, the measurement basis and, when the backend attributed it, the
    /// slot. Per-slot context occupancy — never presented as physical KV-cache
    /// utilisation.
    /// </summary>
    public static string OccupancyDetailText(long? occupied, long? capacity, int? activeSlots, int? occupancySlotId)
    {
        if (!occupied.HasValue && !capacity.HasValue)
        {
            return MetricFormat.NotAvailable;
        }

        return MetricFormat.FormatTokenPair(occupied, capacity)
            + " · " + OccupancyBasisText(activeSlots)
            + " · " + OccupancySlotText(occupancySlotId);
    }
}