using System.ComponentModel;
using InferenceManager.Core;
using InferenceManager.Infrastructure.Linux;

namespace InferenceManager.Tests;

/// <summary>
/// Focused tests for the configuration profile foundation: persistence and
/// reload, configuration round-trip fidelity, snapshot independence, missing
/// and corrupted storage, credential exclusion, credential preservation when
/// applying, explicit application semantics and protected-baseline behaviour.
/// </summary>
public sealed class ConfigurationProfileTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "InferenceManagerProfiles-" + Guid.NewGuid().ToString("N"));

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

    /// <summary>Settings exercising every configuration field a profile must capture.</summary>
    private static InferenceServerSettings CreateRichSettings()
    {
        var settings = new InferenceServerSettings
        {
            LlamaServerPath = "/opt/llama.cpp/llama-server",
            BackendLibraryDirectories = ["/opt/vendor/cuda"],
            ModelSearchDirectories = ["/mnt/ai/Models", "/mnt/ai/Other"],
            SelectedModelPath = "/mnt/ai/Models/model-Q4_K_M.gguf",
            ApiHost = "192.168.1.149",
            ApiPort = 1234,
            ContextSize = 98304,
            ParallelSlots = 4,
            GpuDevices = ["CUDA0", "CUDA1"],
            SplitMode = "layer",
            AutoFit = false,
            FlashAttention = true,
            KvUnified = true,
            KvUnifiedPerSlotContext = 24576,
            KCacheQuantization = "q8_0",
            VCacheQuantization = "f16",
            ApiKey = "profile-secret-key",
            UseMockModels = false,
            EnableVision = true,
            SelectedProjectorPath = "/mnt/ai/Models/projector-mmproj.gguf",
        };

        settings.Monitoring.Mode = MonitoringMode.Performance;
        settings.Monitoring.HardwareSamplingIntervalMs = 500;
        settings.Monitoring.TelemetryDisplayRefreshIntervalMs = 250;
        settings.Monitoring.EnableLiveLogViewer = false;
        settings.Monitoring.ResetStatisticsOnModeChange = true;
        settings.Monitoring.SetState(MonitoringMetric.GenerationThroughput, MonitoringMetricState.Disabled);
        settings.Monitoring.SetGpuState("gpu-key-1", MonitoringMetric.GpuUtilization, MonitoringMetricState.Disabled);

        return settings;
    }

    [Fact]
    public void ProfileRoundTripPersistsEverySupportedConfigurationField()
    {
        var store = new ConfigurationProfileStore(_directory);
        var source = CreateRichSettings();
        var profile = ConfigurationProfileOperations.CreateProfile("Rich", source);

        store.SaveAll([profile]);
        var loaded = new ConfigurationProfileStore(_directory).Load();

        var restored = Assert.Single(loaded);
        Assert.Equal("Rich", restored.Name);
        Assert.Equal(profile.Id, restored.Id);
        Assert.False(restored.IsProtectedBaseline);

        var snapshot = restored.Snapshot;
        Assert.NotNull(snapshot);
        Assert.Equal(source.LlamaServerPath, snapshot.LlamaServerPath);
        Assert.Equal(source.BackendLibraryDirectories, snapshot.BackendLibraryDirectories);
        Assert.Equal(source.ModelSearchDirectories, snapshot.ModelSearchDirectories);
        Assert.Equal(source.SelectedModelPath, snapshot.SelectedModelPath);
        Assert.Equal(source.ApiHost, snapshot.ApiHost);
        Assert.Equal(source.ApiPort, snapshot.ApiPort);
        Assert.Equal(source.ContextSize, snapshot.ContextSize);
        Assert.Equal(source.ParallelSlots, snapshot.ParallelSlots);
        Assert.Equal(source.GpuDevices, snapshot.GpuDevices);
        Assert.Equal(source.SplitMode, snapshot.SplitMode);
        Assert.Equal(source.AutoFit, snapshot.AutoFit);
        Assert.Equal(source.FlashAttention, snapshot.FlashAttention);
        Assert.Equal(source.KvUnified, snapshot.KvUnified);
        Assert.Equal(source.KvUnifiedPerSlotContext, snapshot.KvUnifiedPerSlotContext);
        Assert.Equal(source.KCacheQuantization, snapshot.KCacheQuantization);
        Assert.Equal(source.VCacheQuantization, snapshot.VCacheQuantization);
        Assert.Equal(source.UseMockModels, snapshot.UseMockModels);
        Assert.Equal(source.EnableVision, snapshot.EnableVision);
        Assert.Equal(source.SelectedProjectorPath, snapshot.SelectedProjectorPath);

        Assert.Equal(source.Monitoring.Mode, snapshot.Monitoring.Mode);
        Assert.Equal(source.Monitoring.HardwareSamplingIntervalMs, snapshot.Monitoring.HardwareSamplingIntervalMs);
        Assert.Equal(source.Monitoring.TelemetryDisplayRefreshIntervalMs, snapshot.Monitoring.TelemetryDisplayRefreshIntervalMs);
        Assert.Equal(source.Monitoring.EnableLiveLogViewer, snapshot.Monitoring.EnableLiveLogViewer);
        Assert.Equal(source.Monitoring.ResetStatisticsOnModeChange, snapshot.Monitoring.ResetStatisticsOnModeChange);
        Assert.Equal(
            source.Monitoring.GetState(MonitoringMetric.GenerationThroughput),
            snapshot.Monitoring.GetState(MonitoringMetric.GenerationThroughput));
        Assert.Equal(
            source.Monitoring.GetGpuState("gpu-key-1", MonitoringMetric.GpuUtilization),
            snapshot.Monitoring.GetGpuState("gpu-key-1", MonitoringMetric.GpuUtilization));
    }

    [Fact]
    public void MissingProfileStorageLoadsEmptyList()
    {
        var store = new ConfigurationProfileStore(_directory);

        Assert.Empty(store.Load());
    }

    [Fact]
    public void CorruptedProfileStorageLoadsEmptyListAndLeavesFileUntouched()
    {
        Directory.CreateDirectory(_directory);
        var store = new ConfigurationProfileStore(_directory);
        var corrupted = "{ this is not valid json";
        File.WriteAllText(store.FilePath, corrupted);

        Assert.Empty(store.Load());

        // Recovery must not destroy the damaged file; a later fix can recover it.
        Assert.Equal(corrupted, File.ReadAllText(store.FilePath));
        Assert.False(File.Exists(store.FilePath + ".tmp"));
    }

    [Fact]
    public void ApiKeyIsNeverPersistedInProfileStorage()
    {
        var store = new ConfigurationProfileStore(_directory);
        store.SaveAll([ConfigurationProfileOperations.CreateProfile("WithSecret", CreateRichSettings())]);

        var fileText = File.ReadAllText(store.FilePath);
        Assert.DoesNotContain("profile-secret-key", fileText);

        var restored = Assert.Single(store.Load());
        Assert.NotNull(restored.Snapshot);
        Assert.Null(restored.Snapshot.ApiKey);
    }

    [Fact]
    public void ProfileSnapshotsAreIndependentOfLiveSettingsAndEachOther()
    {
        var live = new InferenceServerSettings();
        var first = ConfigurationProfileOperations.CreateProfile("First", live);
        var second = ConfigurationProfileOperations.CreateProfile("Second", live);

        Assert.NotNull(first.Snapshot);
        Assert.NotNull(second.Snapshot);
        Assert.NotSame(first.Snapshot, second.Snapshot);

        // Mutating a snapshot's collections must never leak into live settings
        // or into another profile.
        first.Snapshot.GpuDevices.Add("CUDA9");
        first.Snapshot.Monitoring.SetState(MonitoringMetric.GenerationThroughput, MonitoringMetricState.Disabled);

        Assert.Empty(live.GpuDevices);
        Assert.Equal(MonitoringMetricState.Displayed, live.Monitoring.GetState(MonitoringMetric.GenerationThroughput));
        Assert.Empty(second.Snapshot!.GpuDevices);
        Assert.Equal(MonitoringMetricState.Displayed, second.Snapshot.Monitoring.GetState(MonitoringMetric.GenerationThroughput));
    }

    [Fact]
    public void ApplyingProfileUpdatesLiveSettingsAndPreservesTheCurrentApiKey()
    {
        var live = new InferenceServerSettings { ApiKey = "current-key" };
        var profile = ConfigurationProfileOperations.CreateProfile("Target", CreateRichSettings());
        var source = profile.Snapshot!;

        ConfigurationProfileOperations.ApplyToLiveSettings(source, live);

        // The credential is preserved: applying never replaces the live key.
        Assert.Equal("current-key", live.ApiKey);

        // Every supported field is restored through the shared live instance.
        Assert.Equal(source.LlamaServerPath, live.LlamaServerPath);
        Assert.Equal(source.SelectedModelPath, live.SelectedModelPath);
        Assert.Equal(source.ContextSize, live.ContextSize);
        Assert.Equal(source.ParallelSlots, live.ParallelSlots);
        Assert.Equal(source.GpuDevices, live.GpuDevices);
        Assert.Equal(source.KvUnified, live.KvUnified);
        Assert.Equal(source.KvUnifiedPerSlotContext, live.KvUnifiedPerSlotContext);
        Assert.Equal(source.EnableVision, live.EnableVision);
        Assert.Equal(source.SelectedProjectorPath, live.SelectedProjectorPath);
        Assert.Equal(source.Monitoring.Mode, live.Monitoring.Mode);

        // Applied monitoring collections are live-owned copies, not shared state.
        live.Monitoring.SetState(MonitoringMetric.GenerationThroughput, MonitoringMetricState.Displayed);
        Assert.Equal(MonitoringMetricState.Disabled, source.Monitoring.GetState(MonitoringMetric.GenerationThroughput));
    }

    [Fact]
    public void ApplyingProfileRaisesSettingsChangeNotifications()
    {
        var live = new InferenceServerSettings();
        var profile = ConfigurationProfileOperations.CreateProfile("Target", CreateRichSettings());
        var changed = new List<string?>();
        ((INotifyPropertyChanged)live).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        ConfigurationProfileOperations.ApplyToLiveSettings(profile.Snapshot!, live);

        // The live settings object fans out to every page; no extra ApiKey
        // notification may occur because the credential is preserved.
        Assert.Contains(nameof(InferenceServerSettings.ContextSize), changed);
        Assert.Contains(nameof(InferenceServerSettings.GpuDevices), changed);
        Assert.Contains(nameof(InferenceServerSettings.EnableVision), changed);
        Assert.DoesNotContain(nameof(InferenceServerSettings.ApiKey), changed);
    }

    [Fact]
    public void ApplyingProfileNeverTouchesTheInferenceLifecycle()
    {
        var live = CreateRichSettings();
        var runner = new SimulatedProcessRunner();
        using var controller = new InferenceServerController(
            live,
            runner,
            new ManualReadinessProbe(),
            externalScanner: NoExternalProcessScanner.Instance,
            checkPortAvailability: false);

        var stateChanges = new List<ServerState>();
        controller.StateChanged += state => stateChanges.Add(state);

        var profile = ConfigurationProfileOperations.CreateProfile("Target", CreateRichSettings());
        ConfigurationProfileOperations.ApplyToLiveSettings(profile.Snapshot!, live);

        Assert.Equal(ServerState.Stopped, controller.State);
        Assert.Empty(stateChanges);
        Assert.Empty(runner.LaunchedProcesses);
    }

    [Fact]
    public void ProtectedBaselineFlagRoundTripsAndIsVisibleAfterReload()
    {
        var store = new ConfigurationProfileStore(_directory);
        store.SaveAll([
            ConfigurationProfileOperations.CreateProfile("Verified baseline", CreateRichSettings(), isProtectedBaseline: true),
            ConfigurationProfileOperations.CreateProfile("Experiment", CreateRichSettings()),
        ]);

        var loaded = new ConfigurationProfileStore(_directory).Load();

        var baseline = Assert.Single(loaded, profile => profile.IsProtectedBaseline);
        Assert.Equal("Verified baseline", baseline.Name);
        Assert.Equal(2, loaded.Count);
    }

    [Fact]
    public void SavingProfilesDoesNotTouchTheSettingsFile()
    {
        var settingsStore = new SettingsStore(_directory);
        settingsStore.Save(new InferenceServerSettings { ApiPort = 4321 });
        var settingsBefore = File.ReadAllText(settingsStore.FilePath);

        var profileStore = new ConfigurationProfileStore(_directory);
        profileStore.SaveAll([ConfigurationProfileOperations.CreateProfile("Only", new InferenceServerSettings())]);

        Assert.Equal(settingsBefore, File.ReadAllText(settingsStore.FilePath));
        Assert.False(File.Exists(profileStore.FilePath + ".tmp"));
    }
}