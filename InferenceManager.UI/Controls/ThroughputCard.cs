using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace InferenceManager.UI.Controls;

/// <summary>
/// Throughput card shared by the generation and prompt processing cards on the
/// dashboard and monitoring pages: a heading (carrying the tok/s unit), the
/// current live throughput as the largest and most prominent value, and — for
/// the generation card only — four aligned statistical columns (Min, Max, Avg,
/// Last) since the statistics reset. Both cards keep identical fixed
/// dimensions, typography and spacing. Units are never repeated on individual
/// values; unavailable measurements render as the not-available placeholder,
/// never as a fabricated zero.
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

    public static readonly Avalonia.StyledProperty<string> CurrentTooltipProperty =
        AvaloniaProperty.Register<ThroughputCard, string>(nameof(CurrentTooltip), string.Empty);

    public static readonly Avalonia.StyledProperty<bool> ShowHistoricalStatsProperty =
        AvaloniaProperty.Register<ThroughputCard, bool>(nameof(ShowHistoricalStats), false);

    public static readonly Avalonia.StyledProperty<string> MinTextProperty =
        AvaloniaProperty.Register<ThroughputCard, string>(nameof(MinText), string.Empty);

    public static readonly Avalonia.StyledProperty<string> MaxTextProperty =
        AvaloniaProperty.Register<ThroughputCard, string>(nameof(MaxText), string.Empty);

    public static readonly Avalonia.StyledProperty<string> AvgTextProperty =
        AvaloniaProperty.Register<ThroughputCard, string>(nameof(AvgText), string.Empty);

    public static readonly Avalonia.StyledProperty<string> LastTextProperty =
        AvaloniaProperty.Register<ThroughputCard, string>(nameof(LastText), string.Empty);

    public static readonly Avalonia.StyledProperty<string> StatsTooltipProperty =
        AvaloniaProperty.Register<ThroughputCard, string>(nameof(StatsTooltip), string.Empty);

    /// <summary>
    /// True when the card shows the simplified Last line instead of the four
    /// statistical columns (the prompt processing card). Derived from
    /// <see cref="ShowHistoricalStats"/>, never set by callers.
    /// </summary>
    public static readonly Avalonia.StyledProperty<bool> ShowLastLineProperty =
        AvaloniaProperty.Register<ThroughputCard, bool>(nameof(ShowLastLine), true);

    static ThroughputCard()
    {
        ShowHistoricalStatsProperty.Changed.AddClassHandler<ThroughputCard>((card, _) =>
            card.ShowLastLine = !card.ShowHistoricalStats);
    }

    /// <summary>Card heading, e.g. "Generation (tok/s)".</summary>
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

    /// <summary>Tooltip describing the semantics of the Current value.</summary>
    public string CurrentTooltip
    {
        get => GetValue(CurrentTooltipProperty);
        set => SetValue(CurrentTooltipProperty, value);
    }

    /// <summary>True shows the four aligned Min / Max / Avg / Last columns (generation card).</summary>
    public bool ShowHistoricalStats
    {
        get => GetValue(ShowHistoricalStatsProperty);
        set => SetValue(ShowHistoricalStatsProperty, value);
    }

    /// <summary>Lowest valid throughput since the statistics reset.</summary>
    public string MinText
    {
        get => GetValue(MinTextProperty);
        set => SetValue(MinTextProperty, value);
    }

    /// <summary>Highest valid throughput since the statistics reset.</summary>
    public string MaxText
    {
        get => GetValue(MaxTextProperty);
        set => SetValue(MaxTextProperty, value);
    }

    /// <summary>Token-weighted average throughput since the statistics reset.</summary>
    public string AvgText
    {
        get => GetValue(AvgTextProperty);
        set => SetValue(AvgTextProperty, value);
    }

    /// <summary>Throughput of the most recent completed request.</summary>
    public string LastText
    {
        get => GetValue(LastTextProperty);
        set => SetValue(LastTextProperty, value);
    }

    /// <summary>Tooltip describing the statistical semantics of the columns.</summary>
    public string StatsTooltip
    {
        get => GetValue(StatsTooltipProperty);
        set => SetValue(StatsTooltipProperty, value);
    }

    /// <summary>Derived from <see cref="ShowHistoricalStats"/>; not set by callers.</summary>
    public bool ShowLastLine
    {
        get => GetValue(ShowLastLineProperty);
        private set => SetValue(ShowLastLineProperty, value);
    }
}