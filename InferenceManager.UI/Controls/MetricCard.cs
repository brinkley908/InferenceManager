using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace InferenceManager.UI.Controls;

/// <summary>
/// Reusable dark-theme metric card: title, large value, optional detail text
/// and an optional progress bar (hidden when <see cref="Progress"/> is null).
/// </summary>
public partial class MetricCard : UserControl
{
    public MetricCard()
    {
        InitializeComponent();
    }

    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<MetricCard, string>(nameof(Title), string.Empty);

    public static readonly StyledProperty<string> ValueProperty =
        AvaloniaProperty.Register<MetricCard, string>(nameof(Value), InferenceManager.Core.MetricFormat.NotAvailable);

    public static readonly StyledProperty<string> DetailProperty =
        AvaloniaProperty.Register<MetricCard, string>(nameof(Detail), string.Empty);

    public static readonly StyledProperty<double?> ProgressProperty =
        AvaloniaProperty.Register<MetricCard, double?>(nameof(Progress), null);

    public static readonly StyledProperty<bool> HasProgressProperty =
        AvaloniaProperty.Register<MetricCard, bool>(nameof(HasProgress), false);

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string Detail
    {
        get => GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    /// <summary>Progress from 0 to 100, or null to hide the progress bar.</summary>
    public double? Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public bool HasProgress
    {
        get => GetValue(HasProgressProperty);
        set => SetValue(HasProgressProperty, value);
    }

    static MetricCard()
    {
        ProgressProperty.Changed.AddClassHandler<MetricCard>((card, _) =>
            card.HasProgress = card.Progress.HasValue);
    }
}