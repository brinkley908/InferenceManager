namespace InferenceManager.UI.ViewModels;

/// <summary>
/// A single entry in the application navigation rail.
/// </summary>
public sealed class NavigationItemViewModel
{
    public NavigationItemViewModel(string title, string glyph, object viewModel)
    {
        Title = title;
        Glyph = glyph;
        ViewModel = viewModel;
    }

    public string Title { get; }

    public string Glyph { get; }

    public object ViewModel { get; }

    public override string ToString() => Title;
}