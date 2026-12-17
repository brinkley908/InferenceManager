using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace InferenceManager.UI.Controls;

/// <summary>
/// Inference activity indicator card: the current inferred inference activity
/// as the largest value, with supporting rows for active/configured slots,
/// completed request count, active request duration, time since the last
/// inference activity and managed server uptime. All values come from real
/// lifecycle and telemetry evidence; unavailable measurements render as the
/// not-available placeholder, never as zero.
/// </summary>
public partial class InferenceActivityCard : UserControl
{
    public InferenceActivityCard()
    {
        InitializeComponent();
    }

    public static readonly Avalonia.StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<InferenceActivityCard, string>(nameof(Title), string.Empty);

    public static readonly Avalonia.StyledProperty<string> StateTextProperty =
        AvaloniaProperty.Register<InferenceActivityCard, string>(nameof(StateText), InferenceManager.Core.MetricFormat.NotAvailable);

    public static readonly Avalonia.StyledProperty<Avalonia.Media.IBrush?> StateAccentBrushProperty =
        AvaloniaProperty.Register<InferenceActivityCard, Avalonia.Media.IBrush?>(
            nameof(StateAccentBrush),
            InferenceManager.UI.ViewModels.InferenceActivityText.StateAccentBrush(InferenceManager.Core.InferenceActivityState.Unknown));

    public static readonly Avalonia.StyledProperty<string> SlotsTextProperty =
        AvaloniaProperty.Register<InferenceActivityCard, string>(nameof(SlotsText), InferenceManager.Core.MetricFormat.NotAvailable);

    public static readonly Avalonia.StyledProperty<string> CompletedTextProperty =
        AvaloniaProperty.Register<InferenceActivityCard, string>(nameof(CompletedText), string.Empty);

    public static readonly Avalonia.StyledProperty<string> DurationTextProperty =
        AvaloniaProperty.Register<InferenceActivityCard, string>(nameof(DurationText), InferenceManager.Core.MetricFormat.NotAvailable);

    public static readonly Avalonia.StyledProperty<string> SinceLastTextProperty =
        AvaloniaProperty.Register<InferenceActivityCard, string>(nameof(SinceLastText), InferenceManager.Core.MetricFormat.NotAvailable);

    public static readonly Avalonia.StyledProperty<string> UptimeTextProperty =
        AvaloniaProperty.Register<InferenceActivityCard, string>(nameof(UptimeText), InferenceManager.Core.MetricFormat.NotAvailable);

    /// <summary>Card heading, e.g. "Inference activity".</summary>
    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>Current inferred inference activity — the most prominent value.</summary>
    public string StateText
    {
        get => GetValue(StateTextProperty);
        set => SetValue(StateTextProperty, value);
    }

    /// <summary>
    /// Presentation-only accent for the static status indicator dot beside the
    /// activity state text. Derived exclusively from the inferred activity state
    /// via <see cref="InferenceManager.UI.ViewModels.InferenceActivityText"/>.
    /// </summary>
    public Avalonia.Media.IBrush? StateAccentBrush
    {
        get => GetValue(StateAccentBrushProperty);
        set => SetValue(StateAccentBrushProperty, value);
    }

    /// <summary>Active / configured inference slots.</summary>
    public string SlotsText
    {
        get => GetValue(SlotsTextProperty);
        set => SetValue(SlotsTextProperty, value);
    }

    /// <summary>Completed inference request count for the current window.</summary>
    public string CompletedText
    {
        get => GetValue(CompletedTextProperty);
        set => SetValue(CompletedTextProperty, value);
    }

    /// <summary>Elapsed duration of the current contiguous activity burst.</summary>
    public string DurationText
    {
        get => GetValue(DurationTextProperty);
        set => SetValue(DurationTextProperty, value);
    }

    /// <summary>Time since the last observed inference activity.</summary>
    public string SinceLastText
    {
        get => GetValue(SinceLastTextProperty);
        set => SetValue(SinceLastTextProperty, value);
    }

    /// <summary>Uptime of the current managed server instance.</summary>
    public string UptimeText
    {
        get => GetValue(UptimeTextProperty);
        set => SetValue(UptimeTextProperty, value);
    }
}