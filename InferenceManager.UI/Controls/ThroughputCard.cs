using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace InferenceManager.UI.Controls;

/// <summary>
/// Consolidated throughput card: a title, the current live throughput as the
/// largest and most prominent value, and one line with the minimum, maximum,
/// token-weighted average and last completed request throughputs since the
/// statistics reset. Used identically on the dashboard and monitoring pages so
/// both phases share consistent sizing, alignment, typography and units.
/// </summary>
public partial class ThroughputCard : UserControl
{
    public ThroughputCard()
    {
        InitializeComponent();
    }

    public static readonly Avalonia.StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<ThroughputCard, string>(nameof(Title), string.Empty);

    public static readonly Avalonia.StyledProperty<string> CurrentTextProperty =
        AvaloniaProperty.Register<ThroughputCard, string>(nameof(CurrentText), InferenceManager.Core.MetricFormat.NotAvailable);

    public static readonly Avalonia.StyledProperty<string> StatisticsTextProperty =
        AvaloniaProperty.Register<ThroughputCard, string>(nameof(StatisticsText), string.Empty);

    public static readonly Avalonia.StyledProperty<string> DetailProperty =
        AvaloniaProperty.Register<ThroughputCard, string>(nameof(Detail), string.Empty);

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>Current live throughput — the largest and most prominent value.</summary>
    public string CurrentText
    {
        get => GetValue(CurrentTextProperty);
        set => SetValue(CurrentTextProperty, value);
    }

    /// <summary>Min / Max / token-weighted average / last completed request line.</summary>
    public string StatisticsText
    {
        get => GetValue(StatisticsTextProperty);
        set => SetValue(StatisticsTextProperty, value);
    }

    public string Detail
    {
        get => GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }
}