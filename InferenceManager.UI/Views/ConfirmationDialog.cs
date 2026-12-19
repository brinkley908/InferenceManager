using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace InferenceManager.UI.Views;

/// <summary>
/// Generic modal confirmation dialog used for destructive actions such as
/// profile deletion. Avalonia ships no built-in message box, so this is a
/// minimal code-only dialog following the same pattern as
/// <see cref="ShutdownConfirmationWindow"/>.
/// </summary>
internal sealed class ConfirmationDialog : Window
{
    /// <summary>True when the user explicitly confirmed the action.</summary>
    public bool Confirmed { get; private set; }

    public ConfirmationDialog(string title, string message, string confirmLabel = "Confirm", string cancelLabel = "Cancel")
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
            Text = message,
        });

        var cancelButton = new Button { Content = cancelLabel, MinWidth = 120 };
        var confirmButton = new Button { Content = confirmLabel, MinWidth = 120 };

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