using System.Collections.Generic;

namespace InferenceManager.UI.ViewModels;

public sealed class ProfilesViewModel : SectionViewModel
{
    public ProfilesViewModel() : base(
        "Profiles",
        "Saved configuration profiles will be managed here once profile persistence is implemented. No profiles exist yet.",
        new[]
        {
            "Create, rename, duplicate and delete profiles.",
            "Pin a specific backend version to a profile.",
            "Import and export profiles as files.",
        })
    {
    }
}