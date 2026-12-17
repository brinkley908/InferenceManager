using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;

namespace InferenceManager.UI.Controls;

/// <summary>
/// Context occupancy card: a prominent occupancy percentage, the supporting
/// occupied-token count against the configured per-slot capacity, a 14-pixel
/// horizontal occupancy indicator whose value and displayed percentage always agree,
/// and restrained warning colours at the 80 %, 90 % and 95 % thresholds. The
/// displayed measurement always describes the most recent completed request;
/// the basis and slot attribution text say so explicitly. Per-slot context
/// occupancy is never presented as total physical KV-cache utilisation.
/// </summary>
public partial class ContextOccupancyCard : UserControl
{
    /// <summary>Height, in device-independent pixels, of the indicator track and its fill.</summary>
    public const double IndicatorHeight = 14;

    // Restrained warning palette: neutral below 80 %, then amber, orange, red.
    private static readonly IBrush NormalBrush = new SolidColorBrush(Color.Parse("#FF3E7C5A"));
    private static readonly IBrush ElevatedBrush = new SolidColorBrush(Color.Parse("#FFB59A3A"));
    private static readonly IBrush HighBrush = new SolidColorBrush(Color.Parse("#FFC97B32"));
    private static readonly IBrush CriticalBrush = new SolidColorBrush(Color.Parse("#FFC94A3E"));

    private Border? _occupancyTrack;
    private Border? _occupancyFill;
    private TextBlock? _occupiedCapacityLine;

    public ContextOccupancyCard()
    {
        InitializeComponent();
        _occupancyTrack = this.FindControl<Border>("occupancyTrack");
        _occupancyFill = this.FindControl<Border>("occupancyFill");
        _occupiedCapacityLine = this.FindControl<TextBlock>("occupiedCapacityLine");

        // Keep the fill width proportional to the current track width. Re-evaluated on
        // resize (track bounds changes) and whenever the occupancy value changes.
        if (_occupancyFill is not null)
        {
            this.PropertyChanged += (_, e) =>
            {
                if (e.Property == ValueProperty)
                {
                    UpdateFillWidth();
                }
            };
            if (_occupancyTrack is not null)
            {
                _occupancyTrack.PropertyChanged += (_, e) =>
                {
                    if (e.Property == BoundsProperty)
                    {
                        UpdateFillWidth();
                    }
                };
            }
        }

        // The occupied/capacity detail line is hidden while no genuine token counts
        // exist, avoiding a placeholder row and stray spacing in the layout.
        this.PropertyChanged += (_, e) =>
        {
            if (e.Property == OccupiedCapacityTextProperty)
            {
                UpdateOccupiedCapacityLineVisibility();
            }
        };
        UpdateOccupiedCapacityLineVisibility();

        InvalidateVisualBrush();
    }

    private void UpdateOccupiedCapacityLineVisibility()
    {
        if (_occupiedCapacityLine is not null)
        {
            _occupiedCapacityLine.IsVisible = !string.IsNullOrEmpty(OccupiedCapacityText);
        }
    }

    /// <summary>
    /// Computes the fill width for an occupancy percentage: the percentage is clamped to
    /// [0, 100] and scaled against the laid-out track width. Returns 0 for unavailable
    /// inputs (NaN), a non-positive percentage or an un-laid-out (zero or negative) track.
    /// </summary>
    public static double CalculateFillWidth(double percent, double trackWidth)
    {
        if (double.IsNaN(percent) || percent <= 0)
        {
            return 0;
        }

        if (double.IsNaN(trackWidth) || trackWidth <= 0 || double.IsInfinity(trackWidth))
        {
            return 0;
        }

        var clamped = Math.Min(percent, 100);
        return trackWidth * clamped / 100.0;
    }

    public static readonly Avalonia.StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<ContextOccupancyCard, string>(nameof(Title), string.Empty);

    public static readonly Avalonia.StyledProperty<string> PercentTextProperty =
        AvaloniaProperty.Register<ContextOccupancyCard, string>(nameof(PercentText), InferenceManager.Core.MetricFormat.NotAvailable);

    public static readonly Avalonia.StyledProperty<string> PercentUnavailableTextProperty =
        AvaloniaProperty.Register<ContextOccupancyCard, string>(nameof(PercentUnavailableText), string.Empty);

    public static readonly Avalonia.StyledProperty<string> OccupiedCapacityTextProperty =
        AvaloniaProperty.Register<ContextOccupancyCard, string>(nameof(OccupiedCapacityText), string.Empty);

    public static readonly Avalonia.StyledProperty<string> BasisSlotTextProperty =
        AvaloniaProperty.Register<ContextOccupancyCard, string>(nameof(BasisSlotText), string.Empty);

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

    /// <summary>Unavailable percentage text with em dash and message.</summary>
    public string PercentUnavailableText
    {
        get => GetValue(PercentUnavailableTextProperty);
        set => SetValue(PercentUnavailableTextProperty, value);
    }

    /// <summary>Occupied tokens and capacity on a separate line; the line is hidden while empty.</summary>
    public string OccupiedCapacityText
    {
        get => GetValue(OccupiedCapacityTextProperty);
        set => SetValue(OccupiedCapacityTextProperty, value);
    }

    /// <summary>Measurement basis ("Last completed request" / "No completed request") with slot attribution only when genuinely available.</summary>
    public string BasisSlotText
    {
        get => GetValue(BasisSlotTextProperty);
        set => SetValue(BasisSlotTextProperty, value);
    }

    /// <summary>Occupancy indicator value (0–100). Identical in meaning to <see cref="PercentText"/>.</summary>
    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>False hides the occupancy indicator and renders the percentage as unavailable.</summary>
    public bool HasValue
    {
        get => GetValue(HasValueProperty);
        set => SetValue(HasValueProperty, value);
    }

    /// <summary>True when occupancy is unavailable.</summary>
    public bool PercentUnavailable => !HasValue;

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
        // The indicator fill is driven by the warning band only.
        if (_occupancyFill is not null)
        {
            _occupancyFill.Background = WarningLevel switch
            {
                3 => CriticalBrush,
                2 => HighBrush,
                1 => ElevatedBrush,
                _ => NormalBrush,
            };
        }
    }

    private void UpdateFillWidth()
    {
        if (_occupancyFill is null)
        {
            return;
        }

        _occupancyFill.Width = CalculateFillWidth(Value, _occupancyTrack?.Bounds.Width ?? 0);
    }
}