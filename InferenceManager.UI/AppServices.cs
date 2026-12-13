using InferenceManager.Core;

namespace InferenceManager.UI;

/// <summary>
/// Composition root for the shared services used by the section view models.
/// Keeps business logic out of GUI event handlers.
/// </summary>
public sealed class AppServices
{
    public AppServices()
        : this(new SettingsStore())
    {
    }

    public AppServices(SettingsStore settingsStore)
    {
        SettingsStore = settingsStore;
        Settings = settingsStore.Load();
        ServerController = InferenceRuntimeFactory.CreateController(Settings);
    }

    public SettingsStore SettingsStore { get; }

    public InferenceServerSettings Settings { get; }

    /// <summary>Owns the managed inference server lifecycle for this platform.</summary>
    public InferenceServerController ServerController { get; }
}