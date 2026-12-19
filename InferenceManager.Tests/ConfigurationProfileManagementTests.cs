using InferenceManager.Core;
using InferenceManager.UI;
using InferenceManager.UI.ViewModels;

namespace InferenceManager.Tests;

/// <summary>
/// Focused tests for profile management operations: rename, duplicate and
/// delete with persistence, shared name validation, credential exclusion,
/// protected-baseline enforcement in the management logic and preservation
/// of the live configuration.
/// </summary>
public sealed class ConfigurationProfileManagementTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "InferenceManagerProfileMgmt-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    private static InferenceServerSettings CreateSettings() => new()
    {
        SelectedModelPath = "/mnt/ai/Models/model.gguf",
        ApiPort = 1234,
        ContextSize = 8192,
        GpuDevices = ["CUDA0"],
        ApiKey = "never-persisted-key",
    };

    // ------------------------------------------------------------------
    // Name validation shared by every profile naming operation.
    // ------------------------------------------------------------------

    [Fact]
    public void NormalizeProfileNameTrimsAndRejectsEmptyNames()
    {
        Assert.Equal("My Profile", ConfigurationProfileOperations.NormalizeProfileName("  My Profile  "));
        Assert.Throws<ArgumentException>(() => ConfigurationProfileOperations.NormalizeProfileName(null));
        Assert.Throws<ArgumentException>(() => ConfigurationProfileOperations.NormalizeProfileName(string.Empty));
        Assert.Throws<ArgumentException>(() => ConfigurationProfileOperations.NormalizeProfileName("   "));
    }

    [Fact]
    public void EnsureNameIsUniqueRejectsConflictingNamesCaseInsensitively()
    {
        var existing = new List<ConfigurationProfile>
        {
            ConfigurationProfileOperations.CreateProfile("Experiment", CreateSettings()),
        };

        // Conflicts are detected case-insensitively.
        Assert.Throws<ArgumentException>(() => ConfigurationProfileOperations.EnsureNameIsUnique("experiment", existing));
        Assert.Throws<ArgumentException>(() => ConfigurationProfileOperations.EnsureNameIsUnique("Experiment", existing));
        Assert.Throws<ArgumentException>(() => ConfigurationProfileOperations.EnsureNameIsUnique("EXPERIMENT", existing));

        // A different name never conflicts.
        ConfigurationProfileOperations.EnsureNameIsUnique("Other", existing);
    }

    // ------------------------------------------------------------------
    // Rename.
    // ------------------------------------------------------------------

    [Fact]
    public void RenameProfileChangesNameAndPersistsWhilePreservingIdentityAndSnapshot()
    {
        var store = new ConfigurationProfileStore(_directory);
        var original = ConfigurationProfileOperations.CreateProfile("Original", CreateSettings());
        var other = ConfigurationProfileOperations.CreateProfile("Other", CreateSettings());

        store.SaveAll([original, other]);
        var loaded = new List<ConfigurationProfile>(new ConfigurationProfileStore(_directory).Load());

        var target = loaded.Single(profile => profile.Name == "Original");
        var snapshotBefore = target.Snapshot;
        ConfigurationProfileOperations.RenameProfile(target, "  Renamed  ", loaded);

        Assert.Equal("Renamed", target.Name);
        Assert.Equal(original.Id, target.Id);
        Assert.Same(snapshotBefore, target.Snapshot); // identity and snapshot preserved

        store.SaveAll(loaded);
        var reloaded = new ConfigurationProfileStore(_directory).Load();
        Assert.Contains(reloaded, profile => profile.Name == "Renamed" && profile.Id == original.Id);
        Assert.DoesNotContain(reloaded, profile => profile.Name == "Original");
    }

    [Fact]
    public void RenameProfileRejectsEmptyAndConflictingNames()
    {
        var store = new ConfigurationProfileStore(_directory);
        store.SaveAll([
            ConfigurationProfileOperations.CreateProfile("First", CreateSettings()),
            ConfigurationProfileOperations.CreateProfile("Second", CreateSettings()),
        ]);
        var loaded = new List<ConfigurationProfile>(new ConfigurationProfileStore(_directory).Load());
        var first = loaded.Single(profile => profile.Name == "First");
        var second = loaded.Single(profile => profile.Name == "Second");

        Assert.Throws<ArgumentException>(() => ConfigurationProfileOperations.RenameProfile(first, "  ", loaded));
        Assert.Throws<ArgumentException>(() => ConfigurationProfileOperations.RenameProfile(first, "second", loaded));

        // Renaming a profile to its own current name is never a conflict.
        ConfigurationProfileOperations.RenameProfile(first, "First", loaded);
        Assert.Equal("First", first.Name);
        Assert.Equal(2, store.Load().Count); // nothing persisted by the failed attempts
    }

    [Fact]
    public void RenameProfileOfProtectedBaselineThrows()
    {
        var baseline = ConfigurationProfileOperations.CreateProfile("Verified baseline", CreateSettings(), isProtectedBaseline: true);
        var existing = new List<ConfigurationProfile> { baseline };

        Assert.Throws<InvalidOperationException>(() => ConfigurationProfileOperations.RenameProfile(baseline, "Anything", existing));
        Assert.Equal("Verified baseline", baseline.Name);
    }

    // ------------------------------------------------------------------
    // Duplicate.
    // ------------------------------------------------------------------

    [Fact]
    public void DuplicateProfileCreatesNewIdentityWithIndependentSnapshot()
    {
        var source = ConfigurationProfileOperations.CreateProfile("Source", CreateSettings());
        var existing = new List<ConfigurationProfile> { source };

        var duplicate = ConfigurationProfileOperations.DuplicateProfile(source, existing);

        Assert.NotEqual(source.Id, duplicate.Id);
        Assert.NotSame(source, duplicate);
        Assert.NotSame(source.Snapshot, duplicate.Snapshot);
        Assert.Equal(source.Name + " (copy)", duplicate.Name);
        Assert.False(duplicate.IsProtectedBaseline);

        // The duplicated snapshot is fully independent: mutating its mutable
        // collections never leaks back into the source profile.
        duplicate.Snapshot!.GpuDevices.Add("CUDA9");
        Assert.DoesNotContain("CUDA9", source.Snapshot!.GpuDevices);
        Assert.Equal("/mnt/ai/Models/model.gguf", duplicate.Snapshot.SelectedModelPath);
    }

    [Fact]
    public void DuplicateProfileExcludesCredentials()
    {
        var source = ConfigurationProfileOperations.CreateProfile("Source", CreateSettings());
        var existing = new List<ConfigurationProfile> { source };

        var duplicate = ConfigurationProfileOperations.DuplicateProfile(source, existing);

        Assert.Null(duplicate.Snapshot!.ApiKey);
    }

    [Fact]
    public void DuplicateProfileOfProtectedBaselineYieldsOrdinaryProfile()
    {
        var baseline = ConfigurationProfileOperations.CreateProfile(
            "Verified baseline", CreateSettings(), isProtectedBaseline: true);
        var existing = new List<ConfigurationProfile> { baseline };

        var duplicate = ConfigurationProfileOperations.DuplicateProfile(baseline, existing);

        Assert.False(duplicate.IsProtectedBaseline);
        Assert.NotEqual(baseline.Id, duplicate.Id);
        Assert.Equal("/mnt/ai/Models/model.gguf", duplicate.Snapshot!.SelectedModelPath);
        // The baseline itself remains protected and unchanged.
        Assert.True(baseline.IsProtectedBaseline);
    }

    [Fact]
    public void DuplicateProfileGeneratesUniqueNamesAndRejectsConflictingExplicitNames()
    {
        var first = ConfigurationProfileOperations.CreateProfile("Experiment", CreateSettings());
        var second = ConfigurationProfileOperations.CreateProfile("Experiment (copy)", CreateSettings());
        var existing = new List<ConfigurationProfile> { first, second };

        Assert.Equal("Experiment (copy 2)", ConfigurationProfileOperations.DuplicateProfile(first, existing).Name);

        // An explicit name that conflicts with an existing profile is rejected.
        Assert.Throws<ArgumentException>(() => ConfigurationProfileOperations.DuplicateProfile(first, existing, desiredName: "Experiment (copy)"));
        Assert.Throws<ArgumentException>(() => ConfigurationProfileOperations.DuplicateProfile(first, existing, desiredName: "  "));

        // A unique explicit name is accepted as given.
        Assert.Equal("Chosen name", ConfigurationProfileOperations.DuplicateProfile(first, existing, desiredName: "  Chosen name  ").Name);
    }

    // ------------------------------------------------------------------
    // Delete.
    // ------------------------------------------------------------------

    [Fact]
    public void DeletedProfileIsRemovedFromPersistedStorage()
    {
        var store = new ConfigurationProfileStore(_directory);
        store.SaveAll([
            ConfigurationProfileOperations.CreateProfile("Keep", CreateSettings()),
            ConfigurationProfileOperations.CreateProfile("Delete", CreateSettings()),
        ]);
        var loaded = new List<ConfigurationProfile>(new ConfigurationProfileStore(_directory).Load());
        var doomed = loaded.Single(profile => profile.Name == "Delete");

        ConfigurationProfileOperations.EnsureDeletable(doomed);
        loaded.Remove(doomed);
        store.SaveAll(loaded);

        var reloaded = new ConfigurationProfileStore(_directory).Load();
        Assert.Equal("Keep", Assert.Single(reloaded).Name);
    }

    [Fact]
    public void EnsureDeletableRejectsProtectedBaseline()
    {
        var baseline = ConfigurationProfileOperations.CreateProfile("Verified baseline", CreateSettings(), isProtectedBaseline: true);

        Assert.Throws<InvalidOperationException>(() => ConfigurationProfileOperations.EnsureDeletable(baseline));
        Assert.True(baseline.IsProtectedBaseline);
    }

    // ------------------------------------------------------------------
    // View-model behaviour: commands, confirmation and safety.
    // ------------------------------------------------------------------

    private static ProfilesViewModel CreateViewModel(string directory, out AppServices services)
    {
        services = new AppServices(new SettingsStore(directory));
        return new ProfilesViewModel(services, new ConfigurationProfileStore(directory));
    }

    [Fact]
    public void RenameCommandRenamesSelectedProfileAndPersistsIt()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.NewProfileName = "First";
            viewModel.CreateProfileCommand.Execute(null);
            Assert.Single(viewModel.Profiles);

            viewModel.SelectedProfile = viewModel.Profiles[0];
            var idBefore = viewModel.SelectedProfile.Id;
            viewModel.NewProfileName = "  Renamed  ";
            viewModel.RenameSelectedProfileCommand.Execute(null);

            Assert.Single(viewModel.Profiles);
            Assert.Equal("Renamed", viewModel.Profiles[0].Name);
            Assert.Equal(idBefore, viewModel.Profiles[0].Id);
            Assert.Equal("Renamed", Assert.Single(new ConfigurationProfileStore(_directory).Load()).Name);
        }
    }

    [Fact]
    public void RenameCommandRejectsConflictingNameWithoutPersisting()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.NewProfileName = "First";
            viewModel.CreateProfileCommand.Execute(null);
            viewModel.NewProfileName = "Second";
            viewModel.CreateProfileCommand.Execute(null);
            Assert.Equal(2, viewModel.Profiles.Count);

            viewModel.SelectedProfile = viewModel.Profiles.First(profile => profile.Name == "First");
            viewModel.NewProfileName = "second";
            viewModel.RenameSelectedProfileCommand.Execute(null);

            Assert.Contains("already exists", viewModel.StatusText);
            Assert.Equal(2, new ConfigurationProfileStore(_directory).Load().Count);
            Assert.Contains(viewModel.Profiles, profile => profile.Name == "First");
            Assert.Contains(viewModel.Profiles, profile => profile.Name == "Second");
        }
    }

    [Fact]
    public void RenameCommandIsUnavailableForTheProtectedBaseline()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.CreateProtectedBaselineCommand.Execute(null);
            viewModel.SelectedProfile = viewModel.Profiles[0];
            viewModel.NewProfileName = "Anything";

            Assert.False(viewModel.RenameSelectedProfileCommand.CanExecute(null));
            Assert.True(viewModel.DuplicateSelectedProfileCommand.CanExecute(null));
            Assert.False(viewModel.DeleteSelectedProfileCommand.CanExecute(null));
        }
    }

    [Fact]
    public void DuplicateCommandCreatesAnIndependentOrdinaryProfileAndPersistsIt()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.NewProfileName = "Source";
            viewModel.CreateProfileCommand.Execute(null);
            viewModel.SelectedProfile = viewModel.Profiles[0];

            viewModel.DuplicateSelectedProfileCommand.Execute(null);

            Assert.Equal(2, viewModel.Profiles.Count);
            var duplicate = viewModel.Profiles.Single(profile => profile.Name != "Source");
            Assert.Equal("Source (copy)", duplicate.Name);
            Assert.False(duplicate.IsProtectedBaseline);
            Assert.NotEqual(viewModel.Profiles.Single(profile => profile.Name == "Source").Id, duplicate.Id);

            var persisted = new ConfigurationProfileStore(_directory).Load();
            Assert.Equal(2, persisted.Count);
            Assert.All(persisted, profile => Assert.Null(profile.Snapshot?.ApiKey));
        }
    }

    [Fact]
    public void DuplicateOfProtectedBaselineProducesAnOrdinaryProfile()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.CreateProtectedBaselineCommand.Execute(null);
            viewModel.SelectedProfile = viewModel.Profiles[0];

            viewModel.DuplicateSelectedProfileCommand.Execute(null);

            Assert.Equal(2, viewModel.Profiles.Count);
            var duplicate = viewModel.Profiles.Single(profile => !profile.IsProtectedBaseline);
            Assert.True(viewModel.Profiles[0].IsProtectedBaseline); // baseline unchanged

            var persisted = new ConfigurationProfileStore(_directory).Load();
            Assert.Single(persisted, profile => profile.IsProtectedBaseline);
        }
    }

    [Fact]
    public async Task DeleteCommandRequiresExplicitConfirmation()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.NewProfileName = "Doomed";
            viewModel.CreateProfileCommand.Execute(null);
            viewModel.NewProfileName = "Keeper";
            viewModel.CreateProfileCommand.Execute(null);
            viewModel.SelectedProfile = viewModel.Profiles.First(profile => profile.Name == "Doomed");

            // Default handler refuses: cancellation leaves every profile unchanged.
            await viewModel.DeleteSelectedProfileCommand.ExecuteAsync(null);
            Assert.Equal(2, viewModel.Profiles.Count);
            Assert.Equal(2, new ConfigurationProfileStore(_directory).Load().Count);
            Assert.Equal("Profile deletion cancelled.", viewModel.StatusText);

            // Explicit confirmation deletes and persists.
            viewModel.DeletionConfirmationHandler = (_, _) => Task.FromResult(true);
            await viewModel.DeleteSelectedProfileCommand.ExecuteAsync(null);
            Assert.Single(viewModel.Profiles);
            Assert.Equal("Keeper", Assert.Single(viewModel.Profiles).Name);
            Assert.Equal("Keeper", Assert.Single(new ConfigurationProfileStore(_directory).Load()).Name);
        }
    }

    [Fact]
    public async Task ProfileManagementNeverTouchesLiveSettingsOrCredentials()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            services.Settings.ApiKey = "live-key";
            var portBefore = services.Settings.ApiPort;
            var modelBefore = services.Settings.SelectedModelPath;

            viewModel.NewProfileName = "Source";
            viewModel.CreateProfileCommand.Execute(null);
            viewModel.SelectedProfile = viewModel.Profiles[0];

            viewModel.NewProfileName = "Renamed";
            viewModel.RenameSelectedProfileCommand.Execute(null);
            viewModel.DuplicateSelectedProfileCommand.Execute(null);

            viewModel.DeletionConfirmationHandler = (_, _) => Task.FromResult(true);
            viewModel.SelectedProfile = viewModel.Profiles.First(profile => profile.Name == "Renamed");
            await viewModel.DeleteSelectedProfileCommand.ExecuteAsync(null);

            // The live configuration is exactly as it was: no apply, no
            // overwrite, no credential change.
            Assert.Equal("live-key", services.Settings.ApiKey);
            Assert.Equal(portBefore, services.Settings.ApiPort);
            Assert.Equal(modelBefore, services.Settings.SelectedModelPath);
        }
    }
}