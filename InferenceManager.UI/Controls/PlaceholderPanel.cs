using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace InferenceManager.UI.Controls;

/// <summary>
/// Shared placeholder layout for sections whose functionality is not
/// implemented yet. Binds to a <see cref="ViewModels.SectionViewModel"/>
/// from the inherited DataContext.
/// </summary>
public partial class PlaceholderPanel : UserControl
{
    public PlaceholderPanel()
    {
        InitializeComponent();
    }
}