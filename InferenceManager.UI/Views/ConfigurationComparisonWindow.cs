using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using InferenceManager.Core;
using InferenceManager.UI.ViewModels;

namespace InferenceManager.UI.Views;

/// <summary>
/// Read-only "Compare configurations" dialog. Both selectors offer every
/// saved profile plus the current working configuration (including unsaved
/// changes); changing either selector or the "Show differences only" checkbox
/// refreshes the displayed comparison immediately. The dialog is built once
/// per opening, is fully read-only — it never applies a profile, saves
/// anything, mutates settings or profiles, or touches the inference lifecycle
/// — and API keys are never part of the comparison data because
/// <see cref="ConfigurationComparer"/> never reads them.
/// </summary>
internal sealed class ConfigurationComparisonWindow : Window
{
    /// <summary>Restrained accent used to highlight differing values, matching Styles.axaml.</summary>
    private static readonly IBrush DifferenceBrush = new SolidColorBrush(Color.Parse("#FF2E6FDB"));

    private readonly ComboBox _leftSelector = new() { MinWidth = 200 };
    private readonly ComboBox _rightSelector = new() { MinWidth = 200 };
    private readonly CheckBox _differencesOnly = new() { Content = "Show differences only", IsChecked = true };
    private readonly StackPanel _rowsPanel = new() { Spacing = 2 };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };

    public ConfigurationComparisonWindow(ProfilesViewModel profiles)
    {
        Title = "Compare configurations";
        Width = 820;
        Height = 640;
        MinWidth = 480;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // Every saved profile is selectable on both sides, plus the current
        // working configuration (read live on every refresh so unsaved changes
        // are reflected immediately). The live source is always distinct from
        // any saved profile, even one named "Current settings".
        var sources = ConfigurationComparisonDisplay.BuildSources(profiles.Profiles, profiles.LiveSettings);

        _leftSelector.ItemsSource = sources;
        _rightSelector.ItemsSource = sources;

        // Initial left configuration: the profile selected in Manage profiles
        // (matched by identity, not name), otherwise the protected baseline,
        // otherwise the first entry. The right configuration defaults to the
        // live current settings.
        _leftSelector.SelectedIndex = ConfigurationComparisonDisplay.SelectInitialLeftIndex(sources, profiles.SelectedProfile);
        _rightSelector.SelectedIndex = ConfigurationComparisonDisplay.SelectInitialRightIndex(sources);

        _leftSelector.SelectionChanged += (_, _) => Refresh();
        _rightSelector.SelectionChanged += (_, _) => Refresh();
        _differencesOnly.IsCheckedChanged += (_, _) => Refresh();

        var closeButton = new Button { Content = "Close", MinWidth = 100, HorizontalAlignment = HorizontalAlignment.Right };
        closeButton.Click += (_, _) => Close();

        var selectorGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        selectorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        selectorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        selectorGrid.Children.Add(AtColumn(LabeledSelector("Left configuration", _leftSelector), 0));
        selectorGrid.Children.Add(AtColumn(LabeledSelector("Right configuration", _rightSelector), 1));

        var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
        DockPanel.SetDock(closeButton, Dock.Right);
        footer.Children.Add(closeButton);
        footer.Children.Add(_summary);

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(selectorGrid, Dock.Top);
        root.Children.Add(selectorGrid);
        DockPanel.SetDock(_differencesOnly, Dock.Top);
        root.Children.Add(_differencesOnly);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = _rowsPanel,
        };
        root.Children.Add(scroll);

        Content = root;

        Refresh();
    }

    private static StackPanel LabeledSelector(string label, Control selector)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 16, 0), Spacing = 4 };
        panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeight.SemiBold });
        panel.Children.Add(selector);
        return panel;
    }

    /// <summary>
    /// Re-reads both selected sources (the current settings are read live),
    /// recomputes the comparison and rebuilds the row panel. Safe to call any
    /// number of times; nothing is cached that could go stale.
    /// </summary>
    private void Refresh()
    {
        var left = (_leftSelector.SelectedItem as ConfigurationComparisonDisplay.ConfigurationComparisonSource)?.Settings;
        var right = (_rightSelector.SelectedItem as ConfigurationComparisonDisplay.ConfigurationComparisonSource)?.Settings;

        var result = ConfigurationComparer.Compare(left, right);
        var groups = ConfigurationComparisonDisplay.Filter(result.Groups, _differencesOnly.IsChecked == true);

        _rowsPanel.Children.Clear();

        if (!result.IsComplete)
        {
            _rowsPanel.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = string.Join(Environment.NewLine,
                    new[] { result.LeftMessage, result.RightMessage }.Where(message => message is not null).Distinct()),
            });
            _summary.Text = result.IsComplete
                ? "0 differences"
                : "Comparison unavailable for the selected configuration.";
            return;
        }

        _summary.Text = result.TotalDifferences == 0
            ? "No differences — the two configurations are identical."
            : result.TotalDifferences == 1
                ? "1 difference"
                : $"{result.TotalDifferences:N0} differences";

        _rowsPanel.Children.Add(ColumnHeader());

        foreach (var group in groups)
        {
            _rowsPanel.Children.Add(new TextBlock
            {
                Text = group.Title,
                FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(0, 8, 0, 2),
            });

            foreach (var row in group.Rows)
            {
                _rowsPanel.Children.Add(RowGrid(row));
            }
        }
    }

    /// <summary>Assigns an explicit grid column so every child lands in the intended cell.</summary>
    private static T AtColumn<T>(T child, int column) where T : Control
    {
        Grid.SetColumn(child, column);
        return child;
    }

    private static Grid ColumnHeader()
    {
        var grid = Columns();
        grid.Children.Add(AtColumn(HeaderCell("Setting"), 0));
        grid.Children.Add(AtColumn(HeaderCell("Left value"), 1));
        grid.Children.Add(AtColumn(HeaderCell("Right value"), 2));
        return grid;
    }

    private static TextBlock HeaderCell(string text) => new()
    {
        Text = text,
        Classes = { "muted" },
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 12, 0),
    };

    private static Grid RowGrid(ConfigurationComparisonRow row)
    {
        var grid = Columns();
        grid.Children.Add(AtColumn(new TextBlock { Text = row.Setting, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 4) }, 0));
        grid.Children.Add(AtColumn(ValueCell(row.LeftValue, row.IsDifferent), 1));
        grid.Children.Add(AtColumn(ValueCell(row.RightValue, row.IsDifferent), 2));
        return grid;
    }

    private static TextBlock ValueCell(object? value, bool isDifferent)
    {
        var cell = new TextBlock
        {
            Text = ConfigurationComparisonDisplay.FormatValue(value),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 12, 4),
        };

        if (isDifferent)
        {
            // Differences are signalled by both colour and weight so the
            // highlight never relies on colour alone.
            cell.Foreground = DifferenceBrush;
            cell.FontWeight = FontWeight.SemiBold;
        }

        return cell;
    }

    private static Grid Columns()
    {
        var grid = new Grid { Margin = new Thickness(0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.2, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.7, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.7, GridUnitType.Star) });
        return grid;
    }
}