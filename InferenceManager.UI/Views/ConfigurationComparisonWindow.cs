using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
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
    /// <summary>
    /// Light, high-contrast accent used to highlight differing values against
    /// the dark application background, derived from the theme accent in
    /// Styles.axaml. Differences are signalled by colour *and* semibold weight
    /// *and* a subtle row background, never by colour alone.
    /// </summary>
    private static readonly IBrush DifferenceBrush = new SolidColorBrush(Color.Parse("#FF8FB8FF"));

    /// <summary>Very subtle row wash behind differing values.</summary>
    private static readonly IBrush DifferenceRowBackground = new SolidColorBrush(Color.FromArgb(0x1F, 0x8F, 0xB8, 0xFF));

    private readonly ComboBox _leftSelector = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _rightSelector = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _differencesOnly = new() { Content = "Show differences only", IsChecked = true };
    private readonly StackPanel _rowsPanel = new() { Spacing = 2 };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };

    /// <summary>Pinned column heading showing the selected left configuration.</summary>
    private readonly TextBlock _leftColumnHeader = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 12, 0) };

    /// <summary>Pinned column heading showing the selected right configuration.</summary>
    private readonly TextBlock _rightColumnHeader = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 12, 0) };

    /// <summary>Pinned heading row kept aligned with the scrollable rows below.</summary>
    private readonly Grid _columnHeader;

    private readonly ScrollViewer _scroll;

    /// <summary>
    /// Snapshot of the most recently discovered hardware inventory, captured
    /// once when the dialog opens. Reading it never triggers a discovery, query
    /// or poll; per-GPU rows fall back to their raw stable identity when no
    /// inventory is cached yet.
    /// </summary>
    private readonly HostInventory? _inventory;

    public ConfigurationComparisonWindow(ProfilesViewModel profiles)
    {
        _inventory = profiles.CachedHardwareInventory;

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

        // Pinned column heading row: names both selected configurations
        // instead of generic "left/right value" headings and stays visible
        // while the comparison rows scroll beneath it. Its right margin
        // tracks the vertical scrollbar width so headings remain aligned
        // with the value columns below.
        _columnHeader = Columns();
        _columnHeader.Margin = new Thickness(0, 4, 0, 4);
        _columnHeader.Children.Add(AtColumn(HeaderCell("Setting"), 0));
        _columnHeader.Children.Add(AtColumn(_leftColumnHeader, 1));
        _columnHeader.Children.Add(AtColumn(_rightColumnHeader, 2));

        _scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = _rowsPanel,
        };
        _scroll.GetObservable(ScrollViewer.ViewportProperty).Subscribe(new ViewportObserver(this));

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(selectorGrid, Dock.Top);
        root.Children.Add(selectorGrid);
        DockPanel.SetDock(_differencesOnly, Dock.Top);
        root.Children.Add(_differencesOnly);
        DockPanel.SetDock(_columnHeader, Dock.Top);
        root.Children.Add(_columnHeader);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(_scroll);

        Content = root;

        // One-shot safety net in case the viewport change does not fire while
        // the dialog is opening (for example when no scrollbar is needed yet).
        Opened += (_, _) => Dispatcher.UIThread.Post(SyncHeaderAlignment);

        Refresh();
    }

    /// <summary>
    /// Keeps the pinned heading row aligned with the scrollable rows by
    /// reserving the vertical scrollbar width on the heading's right margin.
    /// </summary>
    private void SyncHeaderAlignment()
    {
        if (_scroll.Viewport.Width <= 0)
        {
            return;
        }

        var reserved = Math.Max(0, _scroll.Bounds.Width - _scroll.Viewport.Width);
        if (Math.Abs(_columnHeader.Margin.Right - reserved) > 0.5)
        {
            _columnHeader.Margin = new Thickness(0, 4, reserved, 4);
        }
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

        // Column headings always name the selected configurations and refresh
        // immediately when either selection changes.
        _leftColumnHeader.Text = (_leftSelector.SelectedItem as ConfigurationComparisonDisplay.ConfigurationComparisonSource)?.Label
            ?? ConfigurationComparisonDisplay.UnsetValueLabel;
        _rightColumnHeader.Text = (_rightSelector.SelectedItem as ConfigurationComparisonDisplay.ConfigurationComparisonSource)?.Label
            ?? ConfigurationComparisonDisplay.UnsetValueLabel;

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

    private static TextBlock HeaderCell(string text) => new()
    {
        Text = text,
        FontWeight = FontWeight.SemiBold,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 12, 0),
    };

    private Grid RowGrid(ConfigurationComparisonRow row)
    {
        var grid = Columns();

        // Differences are signalled by colour *and* semibold weight *and* a
        // subtle row background — never by colour alone.
        if (row.IsDifferent)
        {
            grid.Background = DifferenceRowBackground;
        }

        var settingText = ConfigurationComparisonDisplay.ResolveGpuSettingLabel(row.Setting, _inventory);
        var settingCell = new TextBlock { Text = settingText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 4) };

        // When a friendly GPU name replaces the raw stable identity in the
        // label, keep the full stable identifier available as a tooltip.
        if (settingText != row.Setting)
        {
            ToolTip.SetTip(settingCell, row.Setting);
        }

        grid.Children.Add(AtColumn(settingCell, 0));

        var format = ConfigurationComparisonDisplay.FormatForSetting(row.Setting);
        grid.Children.Add(AtColumn(ValueCell(row.LeftValue, row.IsDifferent, format), 1));
        grid.Children.Add(AtColumn(ValueCell(row.RightValue, row.IsDifferent, format), 2));
        return grid;
    }

    private static TextBlock ValueCell(object? value, bool isDifferent, ConfigurationComparisonDisplay.ComparisonValueFormat format)
    {
        var cell = new TextBlock
        {
            Text = ConfigurationComparisonDisplay.FormatValue(value, format),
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
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.7, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.7, GridUnitType.Star) });
        return grid;
    }

    /// <summary>
    /// Minimal observer that re-syncs the pinned heading row's alignment
    /// whenever the scroll viewport changes (for example when the vertical
    /// scrollbar appears). Written by hand to avoid adding a reactive
    /// dependency to the UI project.
    /// </summary>
    private sealed class ViewportObserver : IObserver<Size>
    {
        private readonly ConfigurationComparisonWindow _owner;

        public ViewportObserver(ConfigurationComparisonWindow owner) => _owner = owner;

        public void OnCompleted() { }

        public void OnError(Exception error) { }

        public void OnNext(Size value) => _owner.SyncHeaderAlignment();
    }
}