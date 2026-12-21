using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferenceManager.Core;

namespace InferenceManager.UI.ViewModels;

/// <summary>
/// Manages saved configuration profiles: lists them, creates a named profile
/// (or the protected verified baseline) from the current live settings and
/// explicitly applies the selected profile to the shared settings object. It
/// also supports renaming, duplicating and deleting profiles; every mutation
/// is validated by the shared management logic in
/// <see cref="ConfigurationProfileOperations"/>, so the protected baseline can
/// never be renamed or deleted by any caller. No operation ever starts, stops
/// or restarts inference, and API keys are never stored in or transferred
/// through profiles.
/// </summary>
public sealed partial class ProfilesViewModel : ViewModelBase
{
    /// <summary>
    /// Fixed name of the protected baseline profile. Aliased to the single
    /// Core constant so the reserved name exists in exactly one place.
    /// </summary>
    public const string ProtectedBaselineName = ConfigurationProfileOperations.ProtectedBaselineName;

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

    /// <summary>
    /// The shared live configuration used as the "Current settings" comparison
    /// source. The comparison dialog reads it live on every refresh, so unsaved
    /// changes are always reflected without this view model ever being written.
    /// </summary>
    public InferenceServerSettings LiveSettings => _services.Settings;

    /// <summary>
    /// The most recently discovered host hardware inventory, or null before
    /// the first successful discovery. The read-only comparison dialog uses
    /// this cache to show friendly GPU names; reading it never triggers a new
    /// hardware discovery, query or poll.
    /// </summary>
    public HostInventory? CachedHardwareInventory => _services.HardwareMonitor?.Latest?.Inventory;

    /// <summary>
    /// Raised when the user requests the read-only configuration comparison
    /// dialog from the Manage Profiles dialog. The application window owns the
    /// dialog; profile management never opens or configures it itself.
    /// </summary>
    public event Action? CompareRequested;

    /// <summary>
    /// Requests the read-only "Compare configurations" dialog. Available only
    /// while at least one saved profile exists; never mutates profiles or
    /// settings and never touches the inference lifecycle.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCompareConfigurations))]
    private void CompareConfigurations() => CompareRequested?.Invoke();

    private bool CanCompareConfigurations() => Profiles.Count > 0;

    /// <summary>
    /// Asks the user to explicitly confirm a destructive profile deletion.
    /// The default refuses deletion; the application wires a modal confirmation
    /// dialog so a deletion can never happen without explicit confirmation.
    /// </summary>
    public Func<string, string, Task<bool>> DeletionConfirmationHandler { get; set; } =
        static (_, _) => Task.FromResult(false);

    /// <summary>
    /// Asks the user to explicitly confirm overwriting a saved profile with the
    /// current working configuration. The default refuses; the application wires
    /// a modal confirmation dialog so an overwrite can never happen silently.
    /// </summary>
    public Func<string, string, Task<bool>> OverwriteConfirmationHandler { get; set; } =
        static (_, _) => Task.FromResult(false);

    private Func<string, string, Task<bool>>? _exportOverwriteConfirmationHandler;

    /// <summary>
    /// Asks the user to explicitly confirm replacing an existing export file.
    /// The application wires this to file-specific wording ("Keep file") and
    /// the active Manage profiles owner; while unset it falls back to the
    /// shared <see cref="OverwriteConfirmationHandler"/>. The default still
    /// refuses, so an export can never silently replace a file.
    /// </summary>
    public Func<string, string, Task<bool>>? ExportOverwriteConfirmationHandler
    {
        get => _exportOverwriteConfirmationHandler;
        set => SetProperty(ref _exportOverwriteConfirmationHandler, value);
    }

    /// <summary>
    /// Optional dedicated prompt for renaming a profile: receives the current
    /// name and returns the new name, or null when cancelled. When null, the
    /// shared <see cref="NewProfileName"/> field is used instead. The
    /// application wires this to a dedicated prepopulated dialog so creation
    /// and renaming never share a name field.
    /// </summary>
    public Func<string, Task<string?>>? RenameNamePrompt { get; set; }

    private Func<Task<string?>>? _newProfileNamePrompt;

    /// <summary>
    /// Optional dedicated prompt for "Save as…": returns the new profile name,
    /// or null when cancelled. While unset, the Save as command is unavailable;
    /// the application wires this to a dedicated empty-name dialog.
    /// </summary>
    public Func<Task<string?>>? NewProfileNamePrompt
    {
        get => _newProfileNamePrompt;
        set
        {
            SetProperty(ref _newProfileNamePrompt, value);
            SaveAsProfileCommand.NotifyCanExecuteChanged();
        }
    }

    private Func<string, Task<string?>>? _exportSavePrompt;

    /// <summary>
    /// Testable boundary for the export destination: receives the suggested
    /// filesystem-safe file name and returns the absolute destination path,
    /// or null when the user cancels. While unset, the Export command is
    /// unavailable; the application wires this to the native storage save
    /// picker. The view model never touches platform storage APIs itself.
    /// </summary>
    public Func<string, Task<string?>>? ExportSavePrompt
    {
        get => _exportSavePrompt;
        set
        {
            SetProperty(ref _exportSavePrompt, value);
            ExportProfileCommand.NotifyCanExecuteChanged();
        }
    }

    private Func<Task<string?>>? _importOpenPrompt;

    /// <summary>
    /// Testable boundary for the import source: returns the absolute path of
    /// the selected portable profile document, or null when the user cancels.
    /// While unset, the Import command is unavailable — but it is never gated
    /// on the saved-profile list, so importing remains available when no
    /// profiles exist. The application wires this to the native storage open
    /// picker.
    /// </summary>
    public Func<Task<string?>>? ImportOpenPrompt
    {
        get => _importOpenPrompt;
        set
        {
            SetProperty(ref _importOpenPrompt, value);
            ImportProfileCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>
    /// Testable boundary for the import review dialog: receives the proposed
    /// profile name, compatibility warnings and the validated candidate,
    /// and returns the user-confirmed profile name, or null when the user
    /// cancels. The field is initialised with the refusal path, so even if the
    /// handler is never wired — or is explicitly reset to null — an import
    /// safely refuses instead of throwing or persisting anything.
    /// </summary>
    public Func<ProfileImportPreviewRequest, Task<string?>>? ImportPreviewHandler
    {
        get => _importPreviewHandler;
        set => SetProperty(ref _importPreviewHandler, value ?? RefuseImportPreview);
    }

    // Initialised to the refusal path so an unwired handler can never be
    // invoked as null: imports safely refuse without throwing or persisting.
    private Func<ProfileImportPreviewRequest, Task<string?>> _importPreviewHandler = RefuseImportPreview;

    private static Task<string?> RefuseImportPreview(ProfileImportPreviewRequest _) =>
        Task.FromResult<string?>(null);

    [ObservableProperty]
    private ConfigurationProfile? _selectedProfile;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateProfileCommand))]
    [NotifyCanExecuteChangedFor(nameof(RenameSelectedProfileCommand))]
    private string _newProfileName = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplySelectedProfileCommand))]
    [NotifyCanExecuteChangedFor(nameof(CreateProtectedBaselineCommand))]
    private bool _hasProtectedBaseline;

    [ObservableProperty]
    private bool _hasNoProfiles;

    [ObservableProperty]
    private string _statusText = string.Empty;

    partial void OnSelectedProfileChanged(ConfigurationProfile? value)
    {
        ApplySelectedProfileCommand.NotifyCanExecuteChanged();
        RenameSelectedProfileCommand.NotifyCanExecuteChanged();
        DuplicateSelectedProfileCommand.NotifyCanExecuteChanged();
        DeleteSelectedProfileCommand.NotifyCanExecuteChanged();
        UpdateSelectedProfileCommand.NotifyCanExecuteChanged();
        ExportProfileCommand.NotifyCanExecuteChanged();
    }

    partial void OnNewProfileNameChanged(string value)
    {
        CreateProfileCommand.NotifyCanExecuteChanged();
        RenameSelectedProfileCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Creates a named profile from the current live settings and persists it.</summary>
    [RelayCommand(CanExecute = nameof(CanCreateProfile))]
    private void CreateProfile() => TryCreateProfileWithName(NewProfileName);

    private bool CanCreateProfile() => !string.IsNullOrWhiteSpace(NewProfileName);

    /// <summary>
    /// "Save as…": prompts through the dedicated name prompt (never sharing the
    /// creation field's state) and creates a new independent snapshot from the
    /// current working configuration.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSaveAsProfile))]
    private async Task SaveAsProfileAsync()
    {
        var prompted = await NewProfileNamePrompt!();
        if (prompted is null)
        {
            StatusText = "Profile creation cancelled.";
            return;
        }

        TryCreateProfileWithName(prompted);
    }

    private bool CanSaveAsProfile() => NewProfileNamePrompt is not null;

    /// <summary>Shared creation path for both the inline name field and prompts.</summary>
    private void TryCreateProfileWithName(string? rawName)
    {
        string name;
        try
        {
            name = ConfigurationProfileOperations.NormalizeProfileName(rawName);
            ConfigurationProfileOperations.EnsureNameIsUnique(name, _profiles);
        }
        catch (ArgumentException e)
        {
            StatusText = e.Message;
            return;
        }

        var profile = ConfigurationProfileOperations.CreateProfile(name, _services.Settings);
        _profiles.Add(profile);
        // Select the newly created snapshot without applying it: creation only
        // takes a snapshot of the current live settings, it never writes back.
        Persist($"Profile '{name}' saved to {_profileStore.FilePath}.", selectProfileId: profile.Id);
    }

    /// <summary>
    /// Renames the selected profile, preserving the profile's identity and
    /// configuration snapshot. When a dedicated rename prompt is wired, it
    /// supplies the new name (prepopulated with the existing name); otherwise
    /// the shared name field is used. Disabled for the protected verified
    /// baseline.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRenameSelectedProfile))]
    private async Task RenameSelectedProfileAsync()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        var previousName = SelectedProfile.Name;

        string desiredName;
        if (RenameNamePrompt is not null)
        {
            var prompted = await RenameNamePrompt(previousName);
            if (prompted is null)
            {
                StatusText = "Profile rename cancelled.";
                return;
            }

            desiredName = prompted;
        }
        else
        {
            desiredName = NewProfileName;
        }

        try
        {
            ConfigurationProfileOperations.RenameProfile(SelectedProfile, desiredName, _profiles);
        }
        catch (ArgumentException e)
        {
            StatusText = e.Message;
            return;
        }

        Persist(previousName == SelectedProfile.Name
            ? "Profile name is unchanged."
            : $"Profile '{previousName}' renamed to '{SelectedProfile.Name}'.",
            selectProfileId: SelectedProfile.Id);
    }

    /// <summary>
    /// Explicitly overwrites the selected ordinary profile with the current
    /// working configuration, after explicit user confirmation. The profile's
    /// ID, name and creation date are preserved, and the protected verified
    /// baseline can never be overwritten.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUpdateSelectedProfile))]
    private async Task UpdateSelectedProfileAsync()
    {
        if (SelectedProfile is not { } profile)
        {
            return;
        }

        if (!await OverwriteConfirmationHandler(
                "Overwrite profile?",
                $"Overwrite profile '{profile.Name}' with the current working configuration?"))
        {
            StatusText = "Profile update cancelled.";
            return;
        }

        try
        {
            ConfigurationProfileOperations.UpdateProfileSnapshot(profile, _services.Settings);
        }
        catch (InvalidOperationException e)
        {
            StatusText = e.Message;
            return;
        }

        Persist($"Profile '{profile.Name}' updated from the current working configuration.",
            selectProfileId: profile.Id);
    }

    private bool CanUpdateSelectedProfile() =>
        SelectedProfile is { IsProtectedBaseline: false };

    private bool CanRenameSelectedProfile() =>
        SelectedProfile is { IsProtectedBaseline: false } &&
        (RenameNamePrompt is not null || !string.IsNullOrWhiteSpace(NewProfileName));

    /// <summary>
    /// Creates a new, independent profile with a new identity from the selected
    /// profile's stored configuration snapshot. The duplicate is never protected,
    /// even when the source is the protected verified baseline.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDuplicateSelectedProfile))]
    private void DuplicateSelectedProfile()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        ConfigurationProfile duplicate;
        try
        {
            duplicate = ConfigurationProfileOperations.DuplicateProfile(SelectedProfile, _profiles);
        }
        catch (ArgumentException e)
        {
            StatusText = e.Message;
            return;
        }

        _profiles.Add(duplicate);
        Persist($"Profile '{SelectedProfile.Name}' duplicated as '{duplicate.Name}'.", selectProfileId: duplicate.Id);
    }

    private bool CanDuplicateSelectedProfile() => SelectedProfile is not null;

    /// <summary>
    /// Deletes the selected profile after explicit user confirmation.
    /// Cancellation leaves every profile unchanged, and the protected
    /// verified baseline can never be deleted. Live settings.json is never
    /// touched by profile management.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDeleteSelectedProfile))]
    private async Task DeleteSelectedProfileAsync()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        try
        {
            ConfigurationProfileOperations.EnsureDeletable(SelectedProfile);
        }
        catch (InvalidOperationException e)
        {
            StatusText = e.Message;
            return;
        }

        var name = SelectedProfile.Name;
        if (!await DeletionConfirmationHandler(
                "Delete profile?",
                $"Permanently delete profile '{name}'? This cannot be undone."))
        {
            StatusText = "Profile deletion cancelled.";
            return;
        }

        _profiles.Remove(SelectedProfile);
        Persist($"Profile '{name}' deleted.", selectProfileId: SelectedProfile.Id);
    }

    private bool CanDeleteSelectedProfile() =>
        SelectedProfile is { IsProtectedBaseline: false };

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

    /// <summary>
    /// "Import…": reads a portable profile document through the wired open
    /// picker, validates it with the shared credential-free exchange logic,
    /// presents the review dialog (proposed name, compatibility warnings and
    /// a comparison against the live settings) and persists the imported
    /// profile only after explicit confirmation. Imported backend paths and
    /// model locations are never executed or probed; imported names can never
    /// claim the reserved baseline name or duplicate an existing profile;
    /// live settings are never modified by an import.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanImportProfile))]
    private async Task ImportProfileAsync()
    {
        string? path;
        try
        {
            path = await ImportOpenPrompt!();
        }
        catch (Exception e) when (e is NotSupportedException or OperationCanceledException)
        {
            // An unsupported storage provider is reported distinctly from a
            // user cancellation; nothing is imported in either case.
            StatusText = e is NotSupportedException
                ? "File selection is unavailable; the storage provider does not expose local file paths."
                : "Profile import cancelled; no profiles were changed.";
            return;
        }

        if (path is null)
        {
            StatusText = "Profile import cancelled; no profiles were changed.";
            return;
        }

        var result = ConfigurationProfileExchange.ImportProfileFromFile(path);
        if (!result.Success || result.Profile is null)
        {
            StatusText = "Profile import failed: " + string.Join(" ", result.Errors);
            return;
        }

        var imported = result.Profile;
        var accepted = await ImportPreviewHandler!(new ProfileImportPreviewRequest(
            imported.Name, result.Warnings, imported));
        if (accepted is null)
        {
            StatusText = "Profile import cancelled; no profiles were changed.";
            return;
        }

        imported.Name = accepted;

        // The review dialog is the explicit confirmation; persistence still
        // re-reads and revalidates storage after that confirmation, so
        // profiles added, renamed or damaged meanwhile are never lost.
        var persistence = ConfigurationProfileOperations.PersistImportedProfile(
            imported, _profileStore, confirmPersistence: () => true);

        if (persistence.Success)
        {
            // Select the newly imported profile without applying it: importing
            // never writes back into the live settings.
            ReloadProfiles(selectProfileName: imported.Name);
            StatusText = $"Profile '{imported.Name}' imported to {_profileStore.FilePath}. "
                + "It was not applied; use Apply selected profile to update the current configuration explicitly.";
        }
        else if (persistence.Cancelled)
        {
            StatusText = "Profile import cancelled; no profiles were changed.";
        }
        else
        {
            StatusText = "Profile import refused: " + string.Join(" ", persistence.Errors);
        }
    }

    private bool CanImportProfile() => ImportOpenPrompt is not null;

    /// <summary>
    /// "Export…": writes the selected saved snapshot to a portable JSON
    /// document through the wired save picker. The protected verified baseline
    /// exports as an ordinary portable profile; credentials are never exported.
    /// An existing destination is only replaced after explicit overwrite
    /// confirmation, and every destination protection in the exchange layer
    /// still applies. Export requires a selected saved profile.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanExportProfile))]
    private async Task ExportProfileAsync()
    {
        if (SelectedProfile is not { } profile)
        {
            return;
        }

        var suggested = ConfigurationProfileExchange.SuggestExportFileName(profile.Name);

        string? destination;
        try
        {
            destination = await ExportSavePrompt!(suggested);
        }
        catch (Exception e) when (e is NotSupportedException or OperationCanceledException)
        {
            // An unsupported storage provider is reported distinctly from a
            // user cancellation; no file is written in either case.
            StatusText = e is NotSupportedException
                ? "File selection is unavailable; the storage provider does not expose local file paths."
                : "Profile export cancelled; no file was written.";
            return;
        }

        if (destination is null)
        {
            StatusText = "Profile export cancelled; no file was written.";
            return;
        }

        // An existing destination is only replaced with explicit authorisation;
        // the exchange layer independently re-enforces every protection.
        var overwrite = false;
        if (File.Exists(destination))
        {
            if (!await (ExportOverwriteConfirmationHandler ?? OverwriteConfirmationHandler)(
                    "Overwrite export file?",
                    "A file already exists at the chosen destination. Overwrite it with the exported profile?"))
            {
                StatusText = "Profile export cancelled; the existing file was left unchanged.";
                return;
            }

            overwrite = true;
        }

        var result = ConfigurationProfileExchange.ExportProfileToFile(profile, destination, overwrite);
        StatusText = result.Success
            ? $"Profile '{profile.Name}' exported to {result.DestinationPath}."
            : "Profile export failed: " + string.Join(" ", result.Errors);
    }

    private bool CanExportProfile() => ExportSavePrompt is not null && SelectedProfile is not null;

    private void ReloadProfiles(string? selectProfileId = null, string? selectProfileName = null)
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

        SelectedProfile = selectProfileId is not null
            ? Profiles.FirstOrDefault(profile => profile.Id == selectProfileId)
            : selectProfileName is not null
                ? Profiles.FirstOrDefault(profile => string.Equals(profile.Name, selectProfileName, StringComparison.Ordinal))
                : null;
        HasProtectedBaseline = _profiles.Any(profile => profile.IsProtectedBaseline);
        HasNoProfiles = _profiles.Count == 0;
        CompareConfigurationsCommand.NotifyCanExecuteChanged();
        if (_profiles.Count == 0)
        {
            // The saved-profiles panel shows the empty-list message itself;
            // avoid duplicating it in the status line.
            StatusText = string.Empty;
        }
    }

    private void Persist(string message, string? selectProfileId = null)
    {
        try
        {
            _profileStore.SaveAll(_profiles);
            ReloadProfiles(selectProfileId);
            StatusText = message;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Report the failure honestly: roll the in-memory list back to the
            // on-disk state so nothing falsely indicates success.
            ReloadProfiles();
            StatusText = "Failed to save the profile: " + e.Message;
        }
    }
}