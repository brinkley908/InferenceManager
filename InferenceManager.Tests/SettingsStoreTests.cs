using System.ComponentModel;
using InferenceManager.Core;

namespace InferenceManager.Tests;

public class SettingsStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "InferenceManagerSettings-" + Guid.NewGuid().ToString("N"));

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

    [Fact]
    public void LoadWithoutExistingFileReturnsDefaults()
    {
        var store = new SettingsStore(_directory);

        var settings = store.Load();

        Assert.Equal(1234, settings.ApiPort);
        Assert.Null(settings.SelectedModelPath);
    }

    [Fact]
    public void SavedSettingsRoundTrip()
    {
        var store = new SettingsStore(_directory);
        var settings = new InferenceServerSettings
        {
            LlamaServerPath = "/opt/llama.cpp/llama-server",
            BackendLibraryDirectories = ["/opt/vendor"],
            ModelSearchDirectories = ["/mnt/ai/Models"],
            SelectedModelPath = "/mnt/ai/Models/model-Q4_K_M.gguf",
            ApiHost = "192.168.1.149",
            ApiPort = 1234,
            ContextSize = 98304,
            ParallelSlots = 4,
            GpuDevices = ["CUDA0", "CUDA1"],
            SplitMode = "layer",
            KvUnified = true,
            KvUnifiedPerSlotContext = 98304,
            KCacheQuantization = "q8_0",
            ApiKey = "secret",
        };

        store.Save(settings);
        var loaded = new SettingsStore(_directory).Load();

        Assert.Equal(settings.LlamaServerPath, loaded.LlamaServerPath);
        Assert.Equal(settings.BackendLibraryDirectories, loaded.BackendLibraryDirectories);
        Assert.Equal(settings.ModelSearchDirectories, loaded.ModelSearchDirectories);
        Assert.Equal(settings.SelectedModelPath, loaded.SelectedModelPath);
        Assert.Equal(settings.ApiHost, loaded.ApiHost);
        Assert.Equal(settings.ApiPort, loaded.ApiPort);
        Assert.Equal(settings.ContextSize, loaded.ContextSize);
        Assert.Equal(settings.ParallelSlots, loaded.ParallelSlots);
        Assert.Equal(settings.GpuDevices, loaded.GpuDevices);
        Assert.Equal(settings.SplitMode, loaded.SplitMode);
        Assert.Equal(settings.KvUnified, loaded.KvUnified);
        Assert.Equal(settings.KvUnifiedPerSlotContext, loaded.KvUnifiedPerSlotContext);
        Assert.Equal(settings.KCacheQuantization, loaded.KCacheQuantization);
        Assert.Equal(settings.ApiKey, loaded.ApiKey);
    }

    [Fact]
    public void CorruptedSettingsFileFallsBackToDefaults()
    {
        var store = new SettingsStore(_directory);
        Directory.CreateDirectory(_directory);
        File.WriteAllText(store.FilePath, "{ this is not valid json");

        var settings = store.Load();

        Assert.Equal(1234, settings.ApiPort);
    }

    [Fact]
    public void SettingChangeRaisesPropertyChangedWithMemberName()
    {
        var settings = new InferenceServerSettings();
        var changed = new List<string?>();
        ((INotifyPropertyChanged)settings).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        settings.ApiPort = 4321;
        settings.ApiPort = 4321; // No-op: same value must not raise an event.
        settings.GpuDevices = ["CUDA0"];

        Assert.Equal(["ApiPort", "GpuDevices"], changed);
    }

    [Fact]
    public void SaveReplacesPreviousFileAtomically()
    {
        var store = new SettingsStore(_directory);
        store.Save(new InferenceServerSettings { ApiPort = 1111 });
        store.Save(new InferenceServerSettings { ApiPort = 2222 });

        var loaded = store.Load();

        Assert.Equal(2222, loaded.ApiPort);
        Assert.False(File.Exists(store.FilePath + ".tmp"));
    }
}