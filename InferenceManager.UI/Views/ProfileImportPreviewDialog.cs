using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using InferenceManager.Core;
using InferenceManager.UI.ViewModels;

namespace InferenceManager.UI.Views;

/// <summary>
/// Review dialog shown before an imported profile is persisted: it offers an
/// editable proposed profile name (duplicate and reserved names are rejected
/// with clear guidance while typing), lists the compatibility warnings, and
/// presents a read-only comparison of the imported configuration against the
/// current live settings (including unsaved changes) using the same
/// comparison engine and value formatting as the "Compare configurations"
/// dialog. Nothing is persisted until the user explicitly presses Import with
/// a valid name; Cancel — or closing the window — changes nothing. Imported
/// backend executable paths and model locations are never executed or
/// probed.
/// </summary>
internal sealed class ProfileImportPreviewDialog : Window
{
    /// <summary>
    /// Light, high-contrast accent used to highlight differing values,
    /// identical to the "Compare configurations" dialog.
    /// </summary>
    private static readonly IBrush DifferenceBrush = new SolidColorBrush(Color.Parse("#FF8FB8FF"));

    /// <summary>Very subtle row wash behind differing values.</summary>
    private static readonly IBrush DifferenceRowBackground = new SolidColorBrush(Color.FromArgb(0x1F, 0x8F, 0xB8, 0xFF));

    /// <summary>
    /// The trimmed, validated profile name when the user explicitly confirmed
    /// the import; null when cancelled or the window was closed.
    /// </summary>
    public string? AcceptedName { get; private set; }

    private readonly TextBox _nameBox = new();
    private readonly TextBlock _nameError = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly Button _importButton = new() { Content = "Import", MinWidth = 110 };
    private readonly CheckBox _differencesOnly = new() { Content = "Show differences only", IsChecked = true };
    private readonly StackPanel _rowsPanel = new() { Spacing = 2 };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ScrollViewer _scroll;
    private readonly Grid _columnHeader;
    private readonly TextBlock _leftColumnHeader;
    private readonly TextBlock _rightColumnHeader;

    private readonly IReadOnlyList<ConfigurationProfile> _existingProfiles;
    private readonly InferenceServerSettings? _importedSettings;
    private readonly InferenceServerSettings _liveSettings;
    private readonly HostInventory? _inventory;

    public ProfileImportPreviewDialog(
        ProfileImportPreviewRequest request,
        InferenceServerSettings liveSettings,
        IReadOnlyList<ConfigurationProfile> existingProfiles,
        HostInventory? inventory)
    {
        _existingProfiles = existingProfiles;
        _importedSettings = request.ImportedProfile.Snapshot;
        _liveSettings = liveSettings;
        _inventory = inventory;

        Title = "Import profile";
        Width = 820;
        Height = 680;
        MinWidth = 480;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // ---- Name row with live duplicate/reserved-name validation ----
        _nameBox.Text = request.SuggestedName;
        _nameBox.TextChanged += (_, _) => ValidateName();

        var namePanel = new StackPanel { Margin = new Thickness(0, 8, 0, 0), Spacing = 4 };
        namePanel.Children.Add(new TextBlock { Text = "Profile name", FontWeight = FontWeight.SemiBold });
        namePanel.Children.Add(_nameBox);
        namePanel.Children.Add(_nameError);

        // ---- Compatibility warnings (before confirmation) ----
        var warningPanel = new StackPanel { Margin = new Thickness(0, 8, 0, 0), Spacing = 4 };
        if (request.CompatibilityWarnings.Count > 0)
        {
            warningPanel.Children.Add(new TextBlock { Text = "Compatibility warnings", FontWeight = FontWeight.SemiBold });
            foreach (var warning in request.CompatibilityWarnings)
            {
                warningPanel.Children.Add(new TextBlock { Text = "• " + warning, TextWrapping = TextWrapping.Wrap });
            }
        }

        var guidance = new TextBlock
        {
            Text = "Imported backend executable paths, model locations and other machine-specific values are "
                 + "never executed or probed — review them before relying on this profile. "
                 + "Only import profiles from trusted sources.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
        };

        var header = new StackPanel { Spacing = 0 };
        header.Children.Add(guidance);
        header.Children.Add(namePanel);
        header.Children.Add(warningPanel);

        // ---- Comparison against the live settings ----
        _differencesOnly.IsCheckedChanged += (_, _) => RefreshComparison();

        _leftColumnHeader = HeaderCell("Imported profile");
        _rightColumnHeader = HeaderCell(ConfigurationComparisonDisplay.CurrentSettingsLabel);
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

        // ---- Footer ----
        var cancelButton = new Button { Content = "Cancel", MinWidth = 110 };
        cancelButton.Click += (_, _) => Close();

        _importButton.Click += (_, _) =>
        {
            ValidateName();
            if (_importButton.IsEnabled)
            {
                AcceptedName = _nameBox.Text?.Trim();
                Close();
            }
        };

        var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
        };
        buttons.Children.Add(cancelButton);
        buttons.Children.Add(_importButton);
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(_summary);

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        DockPanel.SetDock(_differencesOnly, Dock.Top);
        root.Children.Add(_differencesOnly);
        DockPanel.SetDock(_columnHeader, Dock.Top);
        root.Children.Add(_columnHeader);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(_scroll);

        Content = root;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        };

        Opened += (_, _) =>
        {
            ValidateName();
            _nameBox.Focus();
            _nameBox.SelectAll();
            Avalonia.Threading.Dispatcher.UIThread.Post(SyncHeaderAlignment);
        };

        RefreshComparison();
    }

    /// <summary>
    /// Validates the proposed name against the shared management rules: it
    /// must be non-empty, must not claim the reserved protected-baseline name
    /// and must not duplicate an existing profile. Import stays disabled
    /// until the name is acceptable.
    /// </summary>
    private void ValidateName()
    {
        try
        {
            ConfigurationProfileOperations.EnsureImportedProfileNameIsAcceptable(_nameBox.Text, _existingProfiles);
            _nameError.IsVisible = false;
            _nameError.Text = string.Empty;
            _importButton.IsEnabled = true;
        }
        catch (ArgumentException e)
        {
            _nameError.Text = e.Message;
            _nameError.IsVisible = true;
            _importButton.IsEnabled = false;
        }
    }

    /// <summary>
    /// Recomputes the comparison of the imported snapshot against the live
    /// settings (read live, so unsaved changes are always reflected) and
    /// rebuilds the row panel. Nothing is cached that could go stale.
    /// </summary>
    private void RefreshComparison()
    {
        var result = ConfigurationComparer.Compare(_importedSettings, _liveSettings);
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
            _summary.Text = "Comparison unavailable for the imported configuration.";
            return;
        }

        _summary.Text = result.TotalDifferences == 0
            ? "No differences — the imported configuration matches the current settings."
            : result.TotalDifferences == 1
                ? "1 difference against the current settings"
                : $"{result.TotalDifferences:N0} differences against the current settings";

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

    /// <summary>
    /// Keeps the pinned heading row aligned with the scrollable rows, exactly
    /// like the "Compare configurations" dialog.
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

    private Grid RowGrid(ConfigurationComparisonRow row)
    {
        var grid = Columns();

        if (row.IsDifferent)
        {
            grid.Background = DifferenceRowBackground;
        }

        var settingText = ConfigurationComparisonDisplay.ResolveGpuSettingLabel(row.Setting, _inventory);
        var settingCell = new TextBlock { Text = settingText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 4) };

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
            cell.Foreground = DifferenceBrush;
            cell.FontWeight = FontWeight.SemiBold;
        }

        return cell;
    }

    private static TextBlock HeaderCell(string text) => new()
    {
        Text = text,
        FontWeight = FontWeight.SemiBold,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 12, 0),
    };

    private static Grid Columns()
    {
        var grid = new Grid { Margin = new Thickness(0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.7, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.7, GridUnitType.Star) });
        return grid;
    }

    private static T AtColumn<T>(T child, int column) where T : Control
    {
        Grid.SetColumn(child, column);
        return child;
    }

    /// <summary>
    /// Minimal observer that re-syncs the pinned heading row's alignment
    /// whenever the scroll viewport changes, mirroring the comparison window.
    /// </summary>
    private sealed class ViewportObserver : IObserver<Size>
    {
        private readonly ProfileImportPreviewDialog _owner;

        public ViewportObserver(ProfileImportPreviewDialog owner) => _owner = owner;

        public void OnCompleted() { }

        public void OnError(Exception error) { }

        public void OnNext(Size value) => _owner.SyncHeaderAlignment();
    }
}