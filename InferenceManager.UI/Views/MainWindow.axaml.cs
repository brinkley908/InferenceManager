using System.ComponentModel;
using Avalonia.Controls;
using InferenceManager.UI.ViewModels;

namespace InferenceManager.UI.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Closing += OnWindowClosing;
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