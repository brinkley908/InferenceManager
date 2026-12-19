using InferenceManager.Core;
using InferenceManager.UI;
using InferenceManager.UI.ViewModels;

namespace InferenceManager.Tests;

/// <summary>
/// Focused regression tests for the recovered Task 9c.1 functionality:
/// profile management access through the integrated Configuration toolbar,
/// Save-as selection semantics, overwrite confirmation, monitoring-only
/// profile application refreshing the configuration controls, exact model
/// restoration after discovery and the persistent unavailable-model warning.
/// </summary>
public sealed class ConfigurationRecoveryRegressionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "InferenceManagerRecovery-" + Guid.NewGuid().ToString("N"));

    public ConfigurationRecoveryRegressionTests() => Directory.CreateDirectory(_directory);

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

    private static ProfilesViewModel CreateProfilesViewModel(string directory, out AppServices services)
    {
        services = new AppServices(new SettingsStore(directory));
        return new ProfilesViewModel(services, new ConfigurationProfileStore(directory));
    }

    // ------------------------------------------------------------------
    // Integrated profile toolbar: Save as, overwrite confirmation.
    // ------------------------------------------------------------------

    [Fact]
    public void SaveAsSelectsTheNewSnapshotWithoutApplyingIt()
    {
        var profiles = CreateProfilesViewModel(_directory, out var services);
        using (services)
        {
            profiles.NewProfileName = "Original";
            profiles.CreateProfileCommand.Execute(null);
            Assert.Single(profiles.Profiles);

            // Change the live configuration after the first profile exists: the
            // "Save as…" snapshot must capture the new value, but selecting the
            // new profile must never apply it to the live settings.
            services.Settings.ApiPort = 4321;

            profiles.NewProfileNamePrompt = () => Task.FromResult<string?>("Saved as snapshot");
            Assert.True(profiles.SaveAsProfileCommand.CanExecute(null));
            profiles.SaveAsProfileCommand.Execute(null);

            Assert.Equal(2, profiles.Profiles.Count);
            Assert.Equal("Saved as snapshot", profiles.SelectedProfile?.Name);

            // The live configuration is untouched by selection: nothing applied.
            Assert.Equal(4321, services.Settings.ApiPort);

            // The new snapshot is independent of the live object.
            var snapshot = profiles.SelectedProfile!.Snapshot;
            Assert.NotNull(snapshot);
            Assert.Null(snapshot.ApiKey);
            Assert.Equal(4321, snapshot.ApiPort);
            Assert.NotSame(services.Settings, snapshot);
        }
    }

    [Fact]
    public void SaveAsCommandIsUnavailableWithoutAPromptAndCancelCreatesNothing()
    {
        var profiles = CreateProfilesViewModel(_directory, out var services);
        using (services)
        {
            // Without a wired prompt the command cannot execute at all.
            Assert.False(profiles.SaveAsProfileCommand.CanExecute(null));

            profiles.NewProfileNamePrompt = () => Task.FromResult<string?>(null);
            Assert.True(profiles.SaveAsProfileCommand.CanExecute(null));

            // Cancelling the name prompt creates no profile.
            profiles.SaveAsProfileCommand.Execute(null);
            Assert.Empty(profiles.Profiles);
            Assert.Empty(new ConfigurationProfileStore(_directory).Load());
        }
    }

    [Fact]
    public async Task UpdateProfileOverwriteRequiresExplicitConfirmation()
    {
        var profiles = CreateProfilesViewModel(_directory, out var services);
        using (services)
        {
            profiles.NewProfileName = "First";
            profiles.CreateProfileCommand.Execute(null);
            var profile = profiles.Profiles[0];
            profiles.SelectedProfile = profile;

            // Change the live configuration; the stored snapshot still holds
            // the value captured at creation time.
            var portBeforeOverwrite = profile.Snapshot!.ApiPort;
            services.Settings.ApiPort = portBeforeOverwrite + 1;

            // The default handler refuses: the snapshot is unchanged.
            await profiles.UpdateSelectedProfileCommand.ExecuteAsync(null);
            Assert.Equal("Profile update cancelled.", profiles.StatusText);
            Assert.Equal(portBeforeOverwrite, profile.Snapshot!.ApiPort);

            // Explicit confirmation overwrites the snapshot.
            profiles.OverwriteConfirmationHandler = (_, _) => Task.FromResult(true);
            await profiles.UpdateSelectedProfileCommand.ExecuteAsync(null);
            Assert.Equal(portBeforeOverwrite + 1, profile.Snapshot!.ApiPort);

            // The overwrite never transfers the live credential.
            Assert.Null(profile.Snapshot.ApiKey);
        }
    }

    // ------------------------------------------------------------------
    // Monitoring-only profile application refreshes the configuration page.
    // ------------------------------------------------------------------

    [Fact]
    public void ApplyingProfileRefreshesMonitoringControlsWithoutTouchingLiveSettingsIndirectly()
    {
        var services = new AppServices(new SettingsStore(_directory));
        using (services)
        {
            var configuration = new ConfigurationViewModel(services);

            // Capture a profile whose monitoring settings differ from the defaults.
            services.Settings.Monitoring.HardwareSamplingIntervalMs = 5000;
            services.Settings.Monitoring.EnableLiveLogViewer = false;
            configuration.ProfileManagement.NewProfileName = "Monitoring profile";
            configuration.ProfileManagement.CreateProfileCommand.Execute(null);

            // Change the live monitoring settings afterwards.
            services.Settings.Monitoring.HardwareSamplingIntervalMs = 900;
            services.Settings.Monitoring.EnableLiveLogViewer = true;

            // Applying the profile must refresh this page's monitoring controls
            // even though the root settings object raises no change of its own.
            configuration.ProfileManagement.SelectedProfile =
                configuration.ProfileManagement.Profiles.Single();
            configuration.ProfileManagement.ApplySelectedProfileCommand.Execute(null);

            Assert.Equal(5000, configuration.MonitoringHardwareSamplingIntervalMs);
            Assert.False(configuration.EnableLiveLogViewer);
            Assert.Equal(5000, services.Settings.Monitoring.HardwareSamplingIntervalMs);
        }
    }

    [Fact]
    public void MonitoringSettingsChangesRaiseTheConfigurationControls()
    {
        var services = new AppServices(new SettingsStore(_directory));
        using (services)
        {
            var configuration = new ConfigurationViewModel(services);

            // A monitoring-only change (for example made on another page) must
            // be reflected in the configuration page controls.
            services.Settings.Monitoring.HardwareSamplingIntervalMs = 3333;
            Assert.Equal(3333, configuration.MonitoringHardwareSamplingIntervalMs);

            services.Settings.Monitoring.TelemetryDisplayRefreshIntervalMs = 250;
            Assert.Equal(250, configuration.MonitoringTelemetryDisplayRefreshIntervalMs);

            services.Settings.Monitoring.EnableLiveLogViewer = false;
            Assert.False(configuration.EnableLiveLogViewer);
        }
    }

    // ------------------------------------------------------------------
    // Model restoration by exact saved path.
    // ------------------------------------------------------------------

    [Fact]
    public void DiscoveryRestoresTheExactSavedModelAndNeverSubstitutes()
    {
        var services = new AppServices(new SettingsStore(_directory));
        using (services)
        {
            var modelsDirectory = Path.Combine(_directory, "models");
            Directory.CreateDirectory(modelsDirectory);
            var modelA = Path.Combine(modelsDirectory, "model-a.gguf");
            var modelB = Path.Combine(modelsDirectory, "model-b.gguf");
            File.WriteAllBytes(modelA, new byte[64]);
            File.WriteAllBytes(modelB, new byte[64]);

            var models = new ModelsViewModel(services);
            models.SearchDirectoriesText = modelsDirectory;
            models.DiscoverModelsCommand.Execute(null);
            Assert.Equal(2, models.DiscoveredModels.Count);

            // Selecting model B explicitly pins the exact saved path.
            models.SelectedModel = models.DiscoveredModels.First(model => model.FilePath == modelB);
            models.UseSelectedModelCommand.Execute(null);
            Assert.Equal(modelB, services.Settings.SelectedModelPath);

            // Re-discovery restores exactly the saved path, never a substitute.
            models.DiscoverModelsCommand.Execute(null);
            Assert.Equal(modelB, models.SelectedModel?.FilePath);
            Assert.Contains(modelB, models.SelectionStatusText, StringComparison.Ordinal);

            // An unavailable configured path is retained, never replaced by an
            // existing model, and reported as a warning.
            var missing = Path.Combine(modelsDirectory, "missing.gguf");
            services.Settings.SelectedModelPath = missing;
            models.DiscoverModelsCommand.Execute(null);

            Assert.Equal(missing, services.Settings.SelectedModelPath);
            Assert.Null(models.SelectedModel);
            Assert.Contains(missing, models.SelectionStatusText, StringComparison.Ordinal);
            Assert.Contains("unavailable", models.SelectionStatusText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ConfigurationPageShowsPersistentWarningForUnavailableModelPath()
    {
        var services = new AppServices(new SettingsStore(_directory));
        using (services)
        {
            var missing = Path.Combine(_directory, "absent-model.gguf");
            services.Settings.SelectedModelPath = missing;

            var configuration = new ConfigurationViewModel(services);
            Assert.True(configuration.HasModelPathWarning);
            Assert.Contains(missing, configuration.ModelPathWarningText, StringComparison.Ordinal);

            // The configured path is retained exactly: never cleared, never
            // substituted with an existing model.
            Assert.Equal(missing, services.Settings.SelectedModelPath);

            // Pointing at an existing file clears the warning.
            var existing = Path.Combine(_directory, "present-model.gguf");
            File.WriteAllBytes(existing, new byte[8]);
            services.Settings.SelectedModelPath = existing;
            Assert.False(configuration.HasModelPathWarning);
            Assert.Equal(existing, services.Settings.SelectedModelPath);
        }
    }

    // ------------------------------------------------------------------
    // Collapsible sections.
    // ------------------------------------------------------------------

    [Fact]
    public void ExpandAllAndCollapseAllControlEverySectionFlag()
    {
        var services = new AppServices(new SettingsStore(_directory));
        using (services)
        {
            var configuration = new ConfigurationViewModel(services);

            configuration.CollapseAllSectionsCommand.Execute(null);
            Assert.False(configuration.PathsSectionExpanded);
            Assert.False(configuration.NetworkSectionExpanded);
            Assert.False(configuration.InferenceSectionExpanded);
            Assert.False(configuration.VisionSectionExpanded);
            Assert.False(configuration.MonitoringSectionExpanded);
            Assert.False(configuration.LaunchCommandSectionExpanded);

            configuration.ExpandAllSectionsCommand.Execute(null);
            Assert.True(configuration.PathsSectionExpanded);
            Assert.True(configuration.NetworkSectionExpanded);
            Assert.True(configuration.InferenceSectionExpanded);
            Assert.True(configuration.VisionSectionExpanded);
            Assert.True(configuration.MonitoringSectionExpanded);
            Assert.True(configuration.LaunchCommandSectionExpanded);
        }
    }
}