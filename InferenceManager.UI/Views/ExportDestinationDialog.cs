using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using InferenceManager.UI.ViewModels;

namespace InferenceManager.UI.Views;

/// <summary>
/// AIM-controlled export destination dialog used on non-Windows platforms,
/// where no Avalonia storage provider reliably supports the save-picker
/// overwrite semantics AIM requires (see the 9e.2b.3 investigation). The
/// dialog shows the selected saved profile's name, an editable file name
/// prefilled with the standard <c>SuggestExportFileName</c> suggestion and
/// selected on opening, the selected destination folder and a Browse button
/// backed by Avalonia's native folder picker owned by this dialog.
///
/// Cancellation safety (9e.2b.5): all acceptance decisions live in
/// <see cref="ExportDestinationSelection"/> — validation only ever produces
/// a candidate, and <see cref="ExportDestinationSelection.AcceptedDestination"/>
/// stays null unless the user explicitly clicks Export with a valid file
/// name. Cancel, Escape and window closure therefore always yield a null
/// result: no dismissal can create, replace or overwrite any file, and the
/// view model's dedicated overwrite confirmation is never invoked by a
/// cancellation.
/// </summary>
internal sealed class ExportDestinationDialog : Window
{
    private readonly ExportDestinationSelection _selection = new();
    private readonly Window _owner;
    private readonly TextBox _fileNameBox = new();
    private readonly TextBlock _fileNameError = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly TextBlock _folderText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _resolvedNameText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _exportButton = new() { Content = "Export", MinWidth = 110 };

    /// <summary>
    /// The validated absolute destination path when the user explicitly
    /// confirmed the export; always null on every cancellation path.
    /// </summary>
    public string? SelectedDestination => _selection.AcceptedDestination;

    /// <param name="profileName">The selected saved profile's display name.</param>
    /// <param name="suggestedFileName">The standard file-name suggestion (SuggestExportFileName).</param>
    /// <param name="owner">The window that owns this dialog (the Manage profiles window while open).</param>
    public ExportDestinationDialog(string profileName, string suggestedFileName, Window owner)
    {
        _owner = owner;

        Title = "Export profile";
        Width = 560;
        MinWidth = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // Every filename edit is synchronised into the production selection
        // object before validation and presentation are refreshed, so the
        // accepted destination always reflects the current textbox contents —
        // never a stale suggestion.
        _fileNameBox.TextChanged += (_, _) =>
        {
            _selection.SetFileName(_fileNameBox.Text);
            RefreshValidation();
        };

        var browseButton = new Button { Content = "Browse…", MinWidth = 100 };
        browseButton.Click += OnBrowseClicked;

        var root = new StackPanel { Margin = new Thickness(16), Spacing = 8 };

        // The actual selected saved profile name, not the file-name suggestion.
        root.Children.Add(new TextBlock
        {
            Text = "Profile:  " + profileName,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });

        // Folder row: the selected folder is displayed with wrapping so long
        // paths never clip, next to the native folder-picker button.
        var folderRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _folderText.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_folderText, 0);
        Grid.SetColumn(browseButton, 1);
        folderRow.Children.Add(_folderText);
        folderRow.Children.Add(browseButton);
        root.Children.Add(folderRow);

        // File-name row with live inline validation and the resolved final
        // file name always visible to the user.
        root.Children.Add(new TextBlock { Text = "File name", FontWeight = FontWeight.SemiBold });
        root.Children.Add(_fileNameBox);
        root.Children.Add(_fileNameError);
        root.Children.Add(_resolvedNameText);

        var cancelButton = new Button { Content = "Cancel", MinWidth = 110 };
        cancelButton.Click += (_, _) => CancelAndClose();

        _exportButton.Click += (_, _) =>
        {
            // Synchronise the current textbox contents immediately before
            // acceptance, then accept only if the current input validates.
            _selection.SetFileName(_fileNameBox.Text);
            _selection.Accept();
            RefreshValidation();
            if (SelectedDestination is not null)
            {
                Close();
            }
        };

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0),
        };
        footer.Children.Add(cancelButton);
        footer.Children.Add(_exportButton);
        root.Children.Add(footer);

        Content = root;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                CancelAndClose();
            }
        };

        Opened += (_, _) =>
        {
            // Prefill the actual textbox with the suggestion (its TextChanged
            // handler feeds the selection object) and validate; acceptance never
            // happens through validation alone. The explicit SetFileName also
            // covers the empty-suggestion case where no TextChanged fires.
            _selection.SetFolder(ChooseDefaultFolder());
            _fileNameBox.Text = suggestedFileName;
            _selection.SetFileName(suggestedFileName);
            _folderText.Text = _selection.FolderPath ?? string.Empty;
            RefreshValidation();
            _fileNameBox.Focus();
            _fileNameBox.SelectAll();
        };
    }

    /// <summary>
    /// Records a cancellation in the decision logic and closes the dialog so
    /// <see cref="SelectedDestination"/> stays null: Cancel, Escape and the
    /// title-bar close button all take this route.
    /// </summary>
    private void CancelAndClose()
    {
        _selection.Cancel();
        Close();
    }

    /// <summary>
    /// Revalidates the current file name and refreshes the inline error, the
    /// Export button state and the resolved file-name display. No file system
    /// write ever happens here.
    /// </summary>
    private void RefreshValidation()
    {
        _fileNameError.Text = _selection.ValidationIssue ?? string.Empty;
        _fileNameError.IsVisible = _selection.ValidationIssue is not null;
        _exportButton.IsEnabled = _selection.ValidationIssue is null;

        var candidate = _selection.CandidateDestination;
        _resolvedNameText.Text = candidate is null
            ? string.Empty
            : "Destination:  " + Path.Combine(_selection.FolderPath ?? string.Empty, Path.GetFileName(candidate));
    }

    /// <summary>
    /// Opens the native folder picker owned by this dialog and adopts the
    /// chosen local folder, revalidating the file name against it. Cancelling
    /// the picker leaves the previously valid folder and file name untouched
    /// and never accepts the export; an unsupported provider is reported
    /// inline and disables Export so no stale destination can be accepted.
    /// </summary>
    private async void OnBrowseClicked(object? sender, EventArgs e)
    {
        try
        {
            var folders = await this.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select export folder",
                AllowMultiple = false,
            });
            if (folders.Count == 0)
            {
                return; // cancelled: the previous folder and name remain valid
            }

            var localPath = folders[0].TryGetLocalPath();
            if (localPath is null)
            {
                SetBrowseFailure("The storage provider does not expose local folder paths.");
                return;
            }

            _selection.SetFolder(localPath);
            _folderText.Text = _selection.FolderPath ?? string.Empty;
            RefreshValidation();
        }
        catch (OperationCanceledException)
        {
            // Ordinary user cancellation: the previously selected valid folder
            // and file name remain, and no error is shown.
            return;
        }
        catch (NotSupportedException)
        {
            SetBrowseFailure("The folder picker is unavailable on this system.");
            return;
        }
        finally
        {
            // Focus always returns to this dialog after the picker closes.
            _fileNameBox.Focus();
        }
    }

    private void SetBrowseFailure(string message)
    {
        // A failed or unsupported browse must never leave a stale accepted
        // destination behind: acceptance stays gated on valid input only.
        _selection.Cancel();
        _fileNameError.Text = message;
        _fileNameError.IsVisible = true;
        _exportButton.IsEnabled = false;
    }

    /// <summary>
    /// Prefers the user's Downloads directory when it exists, otherwise the
    /// user profile directory, otherwise a sensible fallback. The folder is
    /// only displayed — nothing is created by opening the dialog.
    /// </summary>
    private static string ChooseDefaultFolder()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
        {
            var downloads = Path.Combine(profile, "Downloads");
            if (Directory.Exists(downloads))
            {
                return downloads;
            }

            if (Directory.Exists(profile))
            {
                return profile;
            }
        }

        return ".";
    }
}