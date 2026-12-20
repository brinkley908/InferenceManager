using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using InferenceManager.UI.ViewModels;

namespace InferenceManager.UI.Views;

public partial class MainWindow : Window
{
    private ProfilesViewModel? _profileManagement;

    /// <summary>The configuration view model whose profile handlers are currently wired.</summary>
    private ConfigurationViewModel? _wiredConfiguration;

    /// <summary>The profile view model whose comparison request is currently wired.</summary>
    private ProfilesViewModel? _wiredProfiles;

    /// <summary>The open "Manage profiles" window, if any, so the comparison dialog is owned by it.</summary>
    private Window? _profileManagementDialog;

    public MainWindow()
    {
        InitializeComponent();
        Closing += OnWindowClosing;

        // The application assigns DataContext after the constructor returns (the
        // object initializer in App), so calling WireProfileHandlers here would
        // always find an empty context. Instead observe the DataContext property
        // changes on this control: handlers are wired as soon as the view model
        // becomes available and detached cleanly if the context is ever
        // replaced, so no handler is ever subscribed twice.
        this.PropertyChanged += OnAvaloniaPropertyChanged;
    }

    private void OnAvaloniaPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == DataContextProperty)
        {
            OnDataContextChanged(e.NewValue);
        }
    }

    /// <summary>
    /// Detaches any handlers wired for a previous DataContext before wiring the
    /// current one, keeping profile management reachable exactly once.
    /// </summary>
    private void OnDataContextChanged(object? newDataContext)
    {
        if (_wiredConfiguration is { } previous)
        {
            previous.ManageProfilesRequested -= OnManageProfilesRequested;
        }

        if (_wiredProfiles is { } previousProfiles)
        {
            previousProfiles.CompareRequested -= OnCompareRequested;
        }

        _wiredConfiguration = null;
        _wiredProfiles = null;
        _profileManagement = null;
        WireProfileHandlers();
    }

    /// <summary>
    /// Wires every profile-management interaction on the integrated
    /// Configuration toolbar to a modal dialog owned by this window: deletion
    /// and overwrite always require explicit confirmation, and renaming and
    /// "Save as…" each use their own dedicated name prompt (renaming is
    /// prepopulated with the existing name), so creation and renaming never
    /// share a name field.
    /// </summary>
    private void WireProfileHandlers()
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        if (viewModel.Sections.FirstOrDefault(section => section.Title == "Configuration")?.ViewModel
                is not ConfigurationViewModel configuration)
        {
            return;
        }

        var profiles = configuration.ProfileManagement;
        _profileManagement = profiles;
        _wiredConfiguration = configuration;

        profiles.DeletionConfirmationHandler = async (title, message) =>
        {
            var dialog = new ConfirmationDialog(title, message, confirmLabel: "Delete", cancelLabel: "Keep profile");
            await dialog.ShowDialog(this);
            return dialog.Confirmed;
        };

        profiles.OverwriteConfirmationHandler = async (title, message) =>
        {
            var dialog = new ConfirmationDialog(title, message, confirmLabel: "Overwrite", cancelLabel: "Keep profile");
            await dialog.ShowDialog(this);
            return dialog.Confirmed;
        };

        profiles.RenameNamePrompt = async currentName =>
        {
            var dialog = new NamePromptDialog($"Rename profile '{currentName}' to:", currentName, confirmLabel: "Rename");
            await dialog.ShowDialog(this);
            return dialog.Result;
        };

        profiles.NewProfileNamePrompt = async () =>
        {
            var dialog = new NamePromptDialog("Enter a name for the new profile:", string.Empty, confirmLabel: "Save");
            await dialog.ShowDialog(this);
            return dialog.Result;
        };

        configuration.ManageProfilesRequested += OnManageProfilesRequested;

        // The comparison request is wired exactly once per profile view model,
        // so opening the comparison dialog repeatedly never duplicates handlers.
        profiles.CompareRequested += OnCompareRequested;
        _wiredProfiles = profiles;
    }

    /// <summary>
    /// Opens the compact Manage Profiles dialog, reusing the existing
    /// <see cref="ProfilesView"/> and the same shared profile view model as the
    /// Configuration toolbar, so both always display one list.
    /// </summary>
    private async void OnManageProfilesRequested()
    {
        if (_profileManagement is null)
        {
            return;
        }

        var dialog = new Window
        {
            Title = "Manage profiles",
            Width = 560,
            Height = 640,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ProfilesView { DataContext = _profileManagement },
        };

        // Track the dialog so the comparison window is owned by it while open
        // and focus returns to it when the comparison closes.
        _profileManagementDialog = dialog;
        await dialog.ShowDialog(this);
        _profileManagementDialog = null;
    }

    /// <summary>
    /// Opens the read-only "Compare configurations" dialog, owned by the
    /// Manage profiles window while it is open (otherwise by the main
    /// window). The dialog is rebuilt on every opening, so no event
    /// subscription or comparison state ever survives a close, and focus
    /// returns to the Manage profiles window when it closes.
    /// </summary>
    private async void OnCompareRequested()
    {
        if (_profileManagement is null)
        {
            return;
        }

        var owner = _profileManagementDialog ?? this;
        var dialog = new ConfigurationComparisonWindow(_profileManagement);
        await dialog.ShowDialog(owner);

        if (_profileManagementDialog is { } manageDialog)
        {
            // Return focus to the Manage profiles window that owns the request.
            manageDialog.Activate();
        }
    }

    /// <summary>
    /// When the managed inference server is running or starting, closing the
    /// window is intercepted until the user confirms: the server is then
    /// stopped gracefully and its resources released before the application
    /// exits. Cancelling returns to the application with the server untouched.
    /// </summary>
    private async void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel || !viewModel.Shutdown.RequiresShutdownConfirmation)
        {
            return;
        }

        // Keep the window open until the managed server has been stopped.
        e.Cancel = true;

        var confirmation = new ShutdownConfirmationWindow();
        await confirmation.ShowDialog(this);

        if (!confirmation.Confirmed)
        {
            // Cancelled: return to the application with the server untouched.
            return;
        }

        try
        {
            await viewModel.Shutdown.ShutdownAsync();
        }
        finally
        {
            // Re-trigger closing: no managed process remains, so the window
            // closes normally and the application exits.
            Close();
        }
    }
}