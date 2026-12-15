using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace InferenceManager.UI.Views;

/// <summary>
/// Modal confirmation shown when the application is closed while the managed
/// inference server is running or starting: "Stop inference and exit" or
/// "Cancel". Avalonia 12 ships no built-in message box, so this is a minimal
/// code-only dialog.
/// </summary>
internal sealed class ShutdownConfirmationWindow : Window
{
    /// <summary>True when the user chose to stop inference and exit.</summary>
    public bool Confirmed { get; private set; }

    public ShutdownConfirmationWindow()
    {
        Title = "Atlas Inference Manager";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var panel = new StackPanel { Margin = new Thickness(24), Spacing = 20 };

        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = "The managed inference server is running or starting.\n\n" +
                   "Stopping inference and exiting will shut the managed server down gracefully before the application closes.\n\n" +
                   "Stop inference and exit?",
        });

        var cancelButton = new Button { Content = "Cancel", MinWidth = 120 };
        var confirmButton = new Button { Content = "Stop inference and exit", MinWidth = 180 };

        cancelButton.Click += (_, _) =>
        {
            Confirmed = false;
            Close();
        };

        confirmButton.Click += (_, _) =>
        {
            Confirmed = true;
            Close();
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
        };
        buttons.Children.Add(cancelButton);
        buttons.Children.Add(confirmButton);
        panel.Children.Add(buttons);

        Content = panel;

        Opened += (_, _) => confirmButton.Focus();
    }
}