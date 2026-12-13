using System.Collections.Generic;

namespace InferenceManager.UI.ViewModels;

/// <summary>
/// Base class for section view models that currently display placeholder
/// content until the corresponding feature is implemented.
/// </summary>
public abstract class SectionViewModel : ViewModelBase
{
    protected SectionViewModel(string title, string description, IReadOnlyList<string> plannedFeatures)
    {
        Title = title;
        Description = description;
        PlannedFeatures = plannedFeatures;
    }

    public string Title { get; }

    public string Description { get; }

    public IReadOnlyList<string> PlannedFeatures { get; }
}