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

    // Presentation-only accent colours for the activity status indicator dot.
    // Restrained, static and derived exclusively from the inferred activity
    // state: green for confirmed active inference, muted teal for an idle but
    // healthy server, blue while a server instance is starting, amber when
    // monitoring is suspended, grey when stopped or unobserved, red on failure.
    // The amber and red values reuse the existing occupancy warning palette.
    private static readonly Avalonia.Media.Color UnknownAccent = Avalonia.Media.Color.Parse("#FF8A8F98");
    private static readonly Avalonia.Media.Color StoppedAccent = Avalonia.Media.Color.Parse("#FF6E7681");
    private static readonly Avalonia.Media.Color StartingAccent = Avalonia.Media.Color.Parse("#FF2E6FDB");
    private static readonly Avalonia.Media.Color IdleAccent = Avalonia.Media.Color.Parse("#FF4E8F86");
    private static readonly Avalonia.Media.Color ActiveAccent = Avalonia.Media.Color.Parse("#FF3E7C5A");
    private static readonly Avalonia.Media.Color SuspendedAccent = Avalonia.Media.Color.Parse("#FFB59A3A");
    private static readonly Avalonia.Media.Color FailedAccent = Avalonia.Media.Color.Parse("#FFC94A3E");

    /// <summary>
    /// Presentation-only accent colour for the activity status indicator,
    /// derived exclusively from the inferred activity state. Every
    /// <see cref="InferenceActivityState"/> member maps to a defined colour.
    /// </summary>
    public static Avalonia.Media.Color StateAccentColor(InferenceActivityState state) => state switch
    {
        InferenceActivityState.Unknown => UnknownAccent,
        InferenceActivityState.ServerStopped => StoppedAccent,
        InferenceActivityState.ServerStarting => StartingAccent,
        InferenceActivityState.AwaitingRequests => IdleAccent,
        InferenceActivityState.ProcessingPrompt => ActiveAccent,
        InferenceActivityState.Generating => ActiveAccent,
        InferenceActivityState.PromptAndGeneration => ActiveAccent,
        InferenceActivityState.AwaitingTelemetry => ActiveAccent,
        InferenceActivityState.Suspended => SuspendedAccent,
        InferenceActivityState.Failed => FailedAccent,
        _ => UnknownAccent,
    };

    private static readonly Avalonia.Media.IBrush[] StateAccentBrushes = CreateAccentBrushes();

    private static Avalonia.Media.IBrush[] CreateAccentBrushes()
    {
        // One brush instance per accent colour: states sharing an accent share
        // the same instance, so presentation comparisons can use reference equality.
        var active = new Avalonia.Media.SolidColorBrush(ActiveAccent);
        return new Avalonia.Media.IBrush[]
        {
            new Avalonia.Media.SolidColorBrush(UnknownAccent),    // Unknown
            new Avalonia.Media.SolidColorBrush(StoppedAccent),     // ServerStopped
            new Avalonia.Media.SolidColorBrush(StartingAccent),    // ServerStarting
            new Avalonia.Media.SolidColorBrush(IdleAccent),         // AwaitingRequests
            active,                                                // ProcessingPrompt
            active,                                                // Generating
            active,                                                // PromptAndGeneration
            active,                                                // AwaitingTelemetry
            new Avalonia.Media.SolidColorBrush(SuspendedAccent),     // Suspended
            new Avalonia.Media.SolidColorBrush(FailedAccent),       // Failed
        };
    }

    /// <summary>
    /// Presentation-only accent brush for the activity status indicator dot.
    /// Brushes are cached per state, so identical states yield the identical
    /// brush instance. States outside the defined enum range fall back to the
    /// neutral Unknown accent.
    /// </summary>
    public static Avalonia.Media.IBrush StateAccentBrush(InferenceActivityState state)
    {
        var index = (int)state;
        return index >= 0 && index < StateAccentBrushes.Length
            ? StateAccentBrushes[index]
            : StateAccentBrushes[(int)InferenceActivityState.Unknown];
    }

    /// <summary>Accent brush for an activity snapshot; a null status is Unknown.</summary>
    public static Avalonia.Media.IBrush StateAccentBrush(InferenceActivityStatus? status) =>
        StateAccentBrush(status?.State ?? InferenceActivityState.Unknown);

    /// <summary>Active versus configured inference slots, or the not-available placeholder.</summary>
    public static string SlotsText(InferenceActivityStatus status) =>
        MetricFormat.FormatSlotPair(status?.ActiveSlots, status?.ConfiguredSlots);

    /// <summary>
    /// Completed inference request count for the current server instance and
    /// statistics window. The counter is re-baselined — never decremented — when
    /// the statistics window resets or a new server instance begins.
    /// </summary>
    public static string CompletedRequestsText(InferenceActivityStatus status) =>
        (status?.CompletedRequests ?? 0).ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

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
    /// represents. The occupancy measurement is always historical: once a
    /// measurement exists the basis reads "Last completed request"; before the
    /// first completed request it reads "No completed request". No placeholder
    /// or trailing separator is produced.
    /// </summary>
    public static string OccupancyBasisText(bool hasMeasurement) =>
        hasMeasurement ? "Last completed request" : "No completed request";

    /// <summary>
    /// Slot attribution of the displayed occupancy measurement. Empty when the
    /// backend has not attributed the measurement to a slot, so callers never
    /// render an unavailable-slot placeholder.
    /// </summary>
    public static string OccupancySlotText(int? slotId) =>
        slotId is >= 0 ? "slot " + slotId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>
    /// First line of the context occupancy detail: occupied tokens against capacity.
    /// Per-slot context occupancy — never presented as physical KV-cache utilisation.
    /// Empty when no genuine token counts are available, so the card hides the line.
    /// </summary>
    public static string OccupancyOccupiedCapacityText(long? occupied, long? capacity)
    {
        if (!occupied.HasValue && !capacity.HasValue)
        {
            return string.Empty;
        }

        // The occupied count is known but the backend capacity is not: state the
        // occupied count explicitly rather than fabricating a capacity or hiding
        // a genuine measurement.
        if (occupied.HasValue && !capacity.HasValue)
        {
            return MetricFormat.FormatTokenPair(occupied, null) + " · Capacity unavailable";
        }

        return MetricFormat.FormatTokenPair(occupied, capacity);
    }

    /// <summary>
    /// Second line of the context occupancy detail: measurement basis and, only
    /// when genuinely available, the slot identifier. Renders "Last completed
    /// request" (optionally with ", slot N") for a completed measurement, or
    /// "No completed request" before the first one — without trailing commas or
    /// em-dash placeholders.
    /// </summary>
    public static string OccupancyBasisSlotText(bool hasMeasurement, int? occupancySlotId)
    {
        var basis = OccupancyBasisText(hasMeasurement);
        var slot = OccupancySlotText(occupancySlotId);

        return slot.Length > 0 ? basis + ", " + slot : basis;
    }

    /// <summary>
    /// Supporting line of the context occupancy card (legacy): occupied tokens against
    /// capacity, the measurement basis and, when the backend attributed it, the
    /// slot. Per-slot context occupancy — never presented as physical KV-cache
    /// utilisation.
    /// </summary>
    [Obsolete("Use OccupancyOccupiedCapacityText and OccupancyBasisSlotText instead.")]
    public static string OccupancyDetailText(long? occupied, long? capacity, int? activeSlots, int? occupancySlotId)
    {
        if (!occupied.HasValue && !capacity.HasValue)
        {
            return MetricFormat.NotAvailable;
        }

        var basis = OccupancyBasisText(true);
        var slot = OccupancySlotText(occupancySlotId);

        var parts = new List<string> { MetricFormat.FormatTokenPair(occupied, capacity) };
        if (!string.IsNullOrEmpty(basis)) parts.Add(basis);
        if (!string.IsNullOrEmpty(slot)) parts.Add(slot);

        return string.Join(" · ", parts);
    }
}