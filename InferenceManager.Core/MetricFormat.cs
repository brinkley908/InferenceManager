using System.Globalization;

namespace InferenceManager.Core;

/// <summary>
/// Culture-invariant formatting helpers for dashboard metrics.
/// Null values represent measurements that are not yet available and are
/// rendered as a placeholder rather than a fabricated number.
/// </summary>
public static class MetricFormat
{
    public const string NotAvailable = "—";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string OrNotAvailable(string? value) =>
        string.IsNullOrWhiteSpace(value) ? NotAvailable : value;

    public static string FormatState(ServerState state) => state switch
    {
        ServerState.Unknown => NotAvailable,
        ServerState.Stopped => "Stopped",
        ServerState.Starting => "Starting…",
        ServerState.Running => "Running",
        ServerState.Stopping => "Stopping…",
        ServerState.Failed => "Failed",
        _ => NotAvailable,
    };

    public static string FormatPercent(double? value) =>
        value.HasValue ? value.Value.ToString("0.#", Invariant) + " %" : NotAvailable;

    /// <summary>
    /// Formats a percentage value with exactly one decimal place including trailing zeros,
    /// e.g. "80.0 %". Used for the ContextOccupancyCard percentage display.
    /// Null or non-finite values render as the not-available placeholder.
    /// </summary>
    public static string FormatPercentWithTrailingZeros(double? value) =>
        value.HasValue && double.IsFinite(value.Value)
            ? value.Value.ToString("0.0", Invariant) + " %"
            : NotAvailable;

    public static string FormatMegabytes(double? megabytes)
    {
        if (!megabytes.HasValue)
        {
            return NotAvailable;
        }

        var mb = megabytes.Value;
        return mb >= 1024.0
            ? (mb / 1024.0).ToString("0.#", Invariant) + " GB"
            : mb.ToString("0", Invariant) + " MB";
    }

    public static string FormatMemoryPair(double? usedMegabytes, double? totalMegabytes)
    {
        if (!usedMegabytes.HasValue && !totalMegabytes.HasValue)
        {
            return NotAvailable;
        }

        if (usedMegabytes.HasValue && totalMegabytes.HasValue)
        {
            return FormatMegabytes(usedMegabytes) + " / " + FormatMegabytes(totalMegabytes);
        }

        return usedMegabytes.HasValue
            ? FormatMegabytes(usedMegabytes) + " / " + NotAvailable
            : NotAvailable + " / " + FormatMegabytes(totalMegabytes);
    }

    public static string FormatBytes(long? bytes) =>
        bytes.HasValue ? FormatMegabytes(bytes.Value / (1024.0 * 1024.0)) : NotAvailable;

    public static string FormatBytesPair(long? usedBytes, long? totalBytes)
    {
        if (!usedBytes.HasValue && !totalBytes.HasValue)
        {
            return NotAvailable;
        }

        if (usedBytes.HasValue && totalBytes.HasValue)
        {
            return FormatBytes(usedBytes) + " / " + FormatBytes(totalBytes);
        }

        return usedBytes.HasValue
            ? FormatBytes(usedBytes) + " / " + NotAvailable
            : NotAvailable + " / " + FormatBytes(totalBytes);
    }

    public static string FormatTemperature(double? celsius) =>
        celsius.HasValue ? celsius.Value.ToString("0.#", Invariant) + " °C" : NotAvailable;

    public static string FormatPower(double? watts) =>
        watts.HasValue ? watts.Value.ToString("0.#", Invariant) + " W" : NotAvailable;

    public static string FormatFanSpeed(double? percent) =>
        percent.HasValue ? percent.Value.ToString("0.#", Invariant) + " %" : NotAvailable;

    public static string FormatRate(double? tokensPerSecond) =>
        tokensPerSecond.HasValue && double.IsFinite(tokensPerSecond.Value)
            ? tokensPerSecond.Value.ToString("0.#", Invariant) + " tok/s"
            : NotAvailable;

    /// <summary>
    /// Formats a throughput value as a plain number with exactly one decimal
    /// place (trailing zeros included), e.g. "12.0". Used inside card layouts
    /// where the unit is carried by the card heading rather than each value.
    /// Null values render as the not-available placeholder, never as zero.
    /// </summary>
    public static string FormatRateValue(double? tokensPerSecond) =>
        tokensPerSecond.HasValue && double.IsFinite(tokensPerSecond.Value)
            ? tokensPerSecond.Value.ToString("0.0", Invariant)
            : NotAvailable;

    /// <summary>Context occupancy warning band, derived from an occupancy percentage.</summary>
    public enum OccupancyWarningLevel
    {
        /// <summary>Occupancy is unavailable.</summary>
        None = 0,
        /// <summary>Occupancy is at or above 80 %.</summary>
        Elevated = 1,
        /// <summary>Occupancy is at or above 90 %.</summary>
        High = 2,
        /// <summary>Occupancy is at or above 95 %.</summary>
        Critical = 3,
    }

    /// <summary>
    /// Classifies a context occupancy percentage (0–100) into a warning band.
    /// Null occupancy yields <see cref="OccupancyWarningLevel.None"/>; the value
    /// is clamped into range before classification.
    /// </summary>
    public static OccupancyWarningLevel GetOccupancyWarningLevel(double? percent)
    {
        if (!percent.HasValue || !double.IsFinite(percent.Value))
        {
            return OccupancyWarningLevel.None;
        }

        var clamped = System.Math.Clamp(percent.Value, 0, 100);
        return clamped >= 95
            ? OccupancyWarningLevel.Critical
            : clamped >= 90
                ? OccupancyWarningLevel.High
                : clamped >= 80
                    ? OccupancyWarningLevel.Elevated
                    : OccupancyWarningLevel.None;
    }

    /// <summary>
    /// Formats a duration for statistics-window display, e.g. "3m 12s". Negative
    /// durations render as the not-available placeholder.
    /// </summary>
    public static string FormatDuration(System.TimeSpan duration) =>
        duration < System.TimeSpan.Zero
            ? NotAvailable
            : duration.TotalHours >= 1
                ? ((int)duration.TotalHours).ToString(Invariant) + "h " + duration.Minutes.ToString("00", Invariant) + "m"
                : duration.TotalMinutes >= 1
                    ? ((int)duration.TotalMinutes).ToString(Invariant) + "m " + duration.Seconds.ToString("00", Invariant) + "s"
                    : duration.Seconds.ToString(Invariant) + "s";

    public static string FormatTokenPair(long? used, long? capacity)
    {
        if (!used.HasValue && !capacity.HasValue)
        {
            return NotAvailable;
        }

        if (used.HasValue && capacity.HasValue && capacity.Value > 0)
        {
            return used.Value.ToString("N0", Invariant) + " / " + capacity.Value.ToString("N0", Invariant) + " tokens";
        }

        return used.HasValue
            ? used.Value.ToString("N0", Invariant) + " tokens"
            : NotAvailable;
    }

    public static string FormatSlotPair(int? active, int? total)
    {
        if (!active.HasValue && !total.HasValue)
        {
            return NotAvailable;
        }

        if (active.HasValue && total.HasValue)
        {
            return active.Value.ToString("N0", Invariant) + " / " + total.Value.ToString("N0", Invariant);
        }

        return active.HasValue
            ? active.Value.ToString("N0", Invariant) + " active"
            : NotAvailable;
    }
}