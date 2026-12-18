using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferenceManager.Core;

namespace InferenceManager.UI.ViewModels;

/// <summary>
/// Manages saved configuration profiles: lists them, creates a named profile
/// (or the protected verified baseline) from the current live settings and
/// explicitly applies the selected profile to the shared settings object.
/// Applying a profile never starts, stops or restarts inference: inference
/// related changes take effect on the next manual start or restart. API keys
/// are never stored in or transferred through profiles.
/// </summary>
public sealed partial class ProfilesViewModel : ViewModelBase
{
    /// <summary>Fixed name of the protected baseline profile.</summary>
    public const string ProtectedBaselineName = "Verified baseline";

    private readonly AppServices _services;
    private readonly ConfigurationProfileStore _profileStore;
    private readonly List<ConfigurationProfile> _profiles = [];

    public ProfilesViewModel(AppServices services)
        : this(services, new ConfigurationProfileStore())
    {
    }

    public ProfilesViewModel(AppServices services, ConfigurationProfileStore profileStore)
    {
        _services = services;
        _profileStore = profileStore;
        ReloadProfiles();
    }

    public ObservableCollection<ConfigurationProfile> Profiles { get; } = [];

    [ObservableProperty]
    private ConfigurationProfile? _selectedProfile;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateProfileCommand))]
    private string _newProfileName = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplySelectedProfileCommand))]
    [NotifyCanExecuteChangedFor(nameof(CreateProtectedBaselineCommand))]
    private bool _hasProtectedBaseline;

    [ObservableProperty]
    private bool _hasNoProfiles;

    [ObservableProperty]
    private string _statusText = "No saved profiles yet. Create one from the current configuration.";

    partial void OnSelectedProfileChanged(ConfigurationProfile? value) =>
        ApplySelectedProfileCommand.NotifyCanExecuteChanged();

    /// <summary>Creates a named profile from the current live settings and persists it.</summary>
    [RelayCommand(CanExecute = nameof(CanCreateProfile))]
    private void CreateProfile()
    {
        var name = NewProfileName.Trim();
        if (name.Length == 0)
        {
            StatusText = "Enter a profile name first.";
            return;
        }

        if (_profiles.Any(profile => string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            StatusText = $"A profile named '{name}' already exists.";
            return;
        }

        _profiles.Add(ConfigurationProfileOperations.CreateProfile(name, _services.Settings));
        Persist($"Profile '{name}' saved to {_profileStore.FilePath}.");
    }

    private bool CanCreateProfile() => !string.IsNullOrWhiteSpace(NewProfileName);

    /// <summary>
    /// Saves the current live settings as the protected verified-baseline
    /// profile required by SPECIFICATION.md. Only one baseline may exist; the
    /// button is disabled once it has been created.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCreateProtectedBaseline))]
    private void CreateProtectedBaseline()
    {
        _profiles.Add(ConfigurationProfileOperations.CreateProfile(
            ProtectedBaselineName, _services.Settings, isProtectedBaseline: true));
        Persist($"Protected baseline '{ProtectedBaselineName}' saved to {_profileStore.FilePath}.");
    }

    private bool CanCreateProtectedBaseline() => !HasProtectedBaseline;

    /// <summary>
    /// Explicitly applies the selected profile to the shared live settings.
    /// Selection alone never applies anything, and applying never touches the
    /// inference lifecycle.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanApplySelectedProfile))]
    private void ApplySelectedProfile()
    {
        if (SelectedProfile is not { Snapshot: { } snapshot })
        {
            StatusText = "The selected profile has no configuration snapshot and cannot be applied.";
            return;
        }

        ConfigurationProfileOperations.ApplyToLiveSettings(snapshot, _services.Settings);
        StatusText = $"Profile '{SelectedProfile.Name}' applied to the current configuration. "
            + "Inference related changes take effect on the next manual start or restart. "
            + "Use Save on the Configuration page to persist the changes.";
    }

    private bool CanApplySelectedProfile() => SelectedProfile is { Snapshot: not null };

    private void ReloadProfiles()
    {
        _profiles.Clear();
        foreach (var profile in _profileStore.Load().OrderBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase))
        {
            _profiles.Add(profile);
        }

        Profiles.Clear();
        foreach (var profile in _profiles)
        {
            Profiles.Add(profile);
        }

        SelectedProfile = null;
        HasProtectedBaseline = _profiles.Any(profile => profile.IsProtectedBaseline);
        HasNoProfiles = _profiles.Count == 0;
        if (_profiles.Count == 0)
        {
            StatusText = "No saved profiles yet. Create one from the current configuration.";
        }
    }

    private void Persist(string createdMessage)
    {
        try
        {
            _profileStore.SaveAll(_profiles);
            ReloadProfiles();
            StatusText = createdMessage;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            StatusText = "Failed to save the profile: " + e.Message;
        }
    }
}