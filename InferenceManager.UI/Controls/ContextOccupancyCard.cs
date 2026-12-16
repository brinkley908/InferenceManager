using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;

namespace InferenceManager.UI.Controls;

/// <summary>
/// Context occupancy card: a prominent occupancy percentage, the supporting
/// occupied-token count against the configured per-slot capacity, a thick
/// horizontal progress bar whose value and displayed percentage always agree,
/// and restrained warning colours at the 80 %, 90 % and 95 % thresholds. The
/// displayed measurement always describes the most recent completed request;
/// the basis and slot attribution text say so explicitly. Per-slot context
/// occupancy is never presented as total physical KV-cache utilisation.
/// </summary>
public partial class ContextOccupancyCard : UserControl
{
    // Restrained warning palette: neutral below 80 %, then amber, orange, red.
    private static readonly IBrush NormalBrush = CreateFrozenBrush("#FF3E7C5A");
    private static readonly IBrush ElevatedBrush = CreateFrozenBrush("#FFB59A3A");
    private static readonly IBrush HighBrush = CreateFrozenBrush("#FFC97B32");
    private static readonly IBrush CriticalBrush = CreateFrozenBrush("#FFC94A3E");

    private static IBrush CreateFrozenBrush(string hex) => new SolidColorBrush(Color.Parse(hex));

    public ContextOccupancyCard()
    {
        InitializeComponent();
        InvalidateVisualBrush();
    }

    public static readonly Avalonia.StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<ContextOccupancyCard, string>(nameof(Title), string.Empty);

    public static readonly Avalonia.StyledProperty<string> PercentTextProperty =
        AvaloniaProperty.Register<ContextOccupancyCard, string>(nameof(PercentText), InferenceManager.Core.MetricFormat.NotAvailable);

    public static readonly Avalonia.StyledProperty<string> DetailTextProperty =
        AvaloniaProperty.Register<ContextOccupancyCard, string>(nameof(DetailText), string.Empty);

    public static readonly Avalonia.StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<ContextOccupancyCard, double>(nameof(Value), 0);

    public static readonly Avalonia.StyledProperty<bool> HasValueProperty =
        AvaloniaProperty.Register<ContextOccupancyCard, bool>(nameof(HasValue), false);

    public static readonly Avalonia.StyledProperty<int> WarningLevelProperty =
        AvaloniaProperty.Register<ContextOccupancyCard, int>(nameof(WarningLevel), 0);

    /// <summary>Card heading, e.g. "Context occupancy".</summary>
    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>Prominent occupancy percentage text; the progress bar always agrees with it.</summary>
    public string PercentText
    {
        get => GetValue(PercentTextProperty);
        set => SetValue(PercentTextProperty, value);
    }

    /// <summary>Supporting occupied-token count, capacity, basis and slot attribution.</summary>
    public string DetailText
    {
        get => GetValue(DetailTextProperty);
        set => SetValue(DetailTextProperty, value);
    }

    /// <summary>Progress bar value (0–100). Identical in meaning to <see cref="PercentText"/>.</summary>
    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>False hides the progress bar and renders the percentage as unavailable.</summary>
    public bool HasValue
    {
        get => GetValue(HasValueProperty);
        set => SetValue(HasValueProperty, value);
    }

    /// <summary>Occupancy warning band: 0 normal, 1 ≥ 80 %, 2 ≥ 90 %, 3 ≥ 95 %.</summary>
    public int WarningLevel
    {
        get => GetValue(WarningLevelProperty);
        set => SetValue(WarningLevelProperty, value);
    }

    static ContextOccupancyCard()
    {
        WarningLevelProperty.Changed.AddClassHandler<ContextOccupancyCard>((card, _) =>
            card.InvalidateVisualBrush());
    }

    private void InvalidateVisualBrush()
    {
        // The progress bar foreground is driven by the warning band only.
        var bar = this.FindControl<ProgressBar>("occupancyBar");
        if (bar is not null)
        {
            bar.Foreground = WarningLevel switch
            {
                3 => CriticalBrush,
                2 => HighBrush,
                1 => ElevatedBrush,
                _ => NormalBrush,
            };
        }
    }
}