using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace InferenceManager.UI.Views;

/// <summary>
/// Minimal modal prompt returning a single user-entered name (null when
/// cancelled). Used for profile creation ("Save as…") and renaming, each with
/// its own dedicated, prepopulated field so creation and renaming never share
/// state. Follows the same code-only dialog pattern as
/// <see cref="ConfirmationDialog"/>.
/// </summary>
internal sealed class NamePromptDialog : Window
{
    /// <summary>The trimmed name entered by the user, or null when cancelled.</summary>
    public string? Result { get; private set; }

    public NamePromptDialog(string prompt, string initialValue, string confirmLabel = "Save")
    {
        Title = "Atlas Inference Manager";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var panel = new StackPanel { Margin = new Thickness(24), Spacing = 16 };

        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = prompt,
        });

        var input = new TextBox { Text = initialValue };
        panel.Children.Add(input);

        var cancelButton = new Button { Content = "Cancel", MinWidth = 110 };
        var confirmButton = new Button { Content = confirmLabel, MinWidth = 110 };

        void Confirm()
        {
            var text = input.Text?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                // An empty name is rejected, exactly like every other profile
                // name validation path.
                input.Focus();
                input.SelectAll();
                return;
            }

            Result = text;
            Close();
        }

        cancelButton.Click += (_, _) => Close();
        confirmButton.Click += (_, _) => Confirm();
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Confirm();
            }
            else if (e.Key == Key.Escape)
            {
                Close();
            }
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

        Opened += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
    }
}