using System.Globalization;
using Avalonia.Data.Converters;

namespace InferenceManager.UI.Converters;

/// <summary>
/// Formats a stored UTC timestamp (or a timestamp already localised by JSON
/// deserialization) using the user's current local culture, so profile dates
/// display in the user's own locale.
/// </summary>
public sealed class UtcToLocalDateConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateTime dateTime
            ? dateTime.ToLocalTime().ToString(null, CultureInfo.CurrentUICulture)
            : value?.ToString();

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}