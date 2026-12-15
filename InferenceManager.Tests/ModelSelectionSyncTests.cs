using InferenceManager.Core;
using InferenceManager.UI;
using InferenceManager.UI.ViewModels;

namespace InferenceManager.Tests;

/// <summary>
/// Regression tests for model selection and configuration synchronisation
/// across the shared settings instance used by every page.
/// </summary>
public sealed class ModelSelectionSyncTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "InferenceManagerModelSelection-" + Guid.NewGuid().ToString("N"));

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

    private AppServices CreateServices() => new(new SettingsStore(_directory));

    [Fact]
    public void ModelSelectionUpdatesSharedSettingsAndLaunchArguments()
    {
        var services = CreateServices();
        var models = new ModelsViewModel(services);

        models.SelectedModel = new GGUFModelInfo { FilePath = "/mnt/ai/Models/Qwen4-35B-A3B-Q4_K_M.gguf" };
        models.UseSelectedModelCommand.Execute(null);

        Assert.Equal("/mnt/ai/Models/Qwen4-35B-A3B-Q4_K_M.gguf", services.Settings.SelectedModelPath);

        var arguments = LaunchCommandBuilder.BuildArguments(services.Settings);
        var index = arguments.ToList().IndexOf("--model");
        Assert.True(index >= 0, "The generated argument list must contain --model.");
        Assert.Equal("/mnt/ai/Models/Qwen4-35B-A3B-Q4_K_M.gguf", arguments[index + 1]);
    }

    [Fact]
    public void ModelSelectionUpdatesGeneratedCommandPreviewImmediately()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);
        Assert.DoesNotContain("--model", configuration.LaunchCommandPreview);

        var models = new ModelsViewModel(services);
        models.SelectedModel = new GGUFModelInfo { FilePath = "/mnt/models/Qwen4-35B.gguf" };
        models.UseSelectedModelCommand.Execute(null);

        Assert.Contains("--model /mnt/models/Qwen4-35B.gguf", configuration.LaunchCommandPreview);
    }

    [Fact]
    public void ModelPathsWithSpacesAreQuotedInPreviewAndPreservedAsSingleArguments()
    {
        var services = CreateServices();
        services.Settings.SelectedModelPath = "/mnt/ai/Models/LM Studio/model.gguf";

        var configuration = new ConfigurationViewModel(services);

        Assert.Contains("--model \"/mnt/ai/Models/LM Studio/model.gguf\"", configuration.LaunchCommandPreview);

        var arguments = LaunchCommandBuilder.BuildArguments(services.Settings);
        var index = arguments.ToList().IndexOf("--model");
        Assert.True(index >= 0);
        Assert.Equal("/mnt/ai/Models/LM Studio/model.gguf", arguments[index + 1]);
    }

    [Fact]
    public void ModelSearchDirectoriesStaySynchronisedBetweenPages()
    {
        var services = CreateServices();
        var models = new ModelsViewModel(services);
        var configuration = new ConfigurationViewModel(services);

        // Configuration page edit is reflected on the Models page.
        configuration.ModelSearchDirectories = "/mnt/models\n/opt/models";
        Assert.Equal("/mnt/models\n/opt/models", models.SearchDirectoriesText);
        Assert.Equal<string>(["/mnt/models", "/opt/models"], services.Settings.ModelSearchDirectories);

        // Discovery on the Models page is reflected back on the Configuration page.
        models.DiscoverModelsCommand.Execute(null);
        Assert.Equal("/mnt/models\n/opt/models", configuration.ModelSearchDirectories);
    }

    [Fact]
    public void DashboardDisplaysSelectedModelAndBackendFromSharedSettings()
    {
        var services = CreateServices();
        services.Settings.SelectedModelPath = "/mnt/models/Qwen4-35B.gguf";
        services.Settings.LlamaServerPath = "/opt/llama.cpp/llama-server";

        var dashboard = new DashboardViewModel(
            services.ServerController,
            static action => action(),
            hardwareMonitor: null,
            settings: services.Settings);

        Assert.Equal("Qwen4-35B.gguf", dashboard.SelectedModelText);
        Assert.Equal("/opt/llama.cpp/llama-server", dashboard.SelectedBackendText);
    }

    [Fact]
    public void RefreshingDiscoveryReplacesStaleInventoryWithActualFiles()
    {
        var services = CreateServices();
        var models = new ModelsViewModel(services);

        var directory = Path.Combine(_directory, "AI Models", "lmstudio-community");
        Directory.CreateDirectory(directory);
        var modelPath = Path.Combine(directory, "Qwen4-35B-A3B-Q4_K_M.gguf");
        File.WriteAllBytes(modelPath, new byte[64]);

        models.SearchDirectoriesText = directory;
        models.DiscoverModelsCommand.Execute(null);
        Assert.Single(models.DiscoveredModels);
        Assert.Equal(modelPath, models.DiscoveredModels[0].FilePath);

        // The file disappears on disk: a refresh must replace the stale result.
        File.Delete(modelPath);
        models.DiscoverModelsCommand.Execute(null);
        Assert.Empty(models.DiscoveredModels);
        Assert.Contains("No GGUF model files found", models.SelectionStatusText);
    }

    [Fact]
    public void SearchDirectoriesEnteredOnModelsPagePersistThroughSettingsStore()
    {
        var services = CreateServices();
        var models = new ModelsViewModel(services);

        var directory = Path.Combine(_directory, "model library");
        Directory.CreateDirectory(directory);
        models.SearchDirectoriesText = directory + Environment.NewLine + Path.Combine(_directory, "absent");
        models.DiscoverModelsCommand.Execute(null);

        Assert.Contains(directory, services.Settings.ModelSearchDirectories);
        // Inaccessible directories are reported but never corrupt the search list.
        Assert.Contains(Path.Combine(_directory, "absent"), models.SelectionStatusText, StringComparison.Ordinal);

        services.SettingsStore.Save(services.Settings);
        var reloaded = new SettingsStore(_directory).Load();
        Assert.Equal<string>(services.Settings.ModelSearchDirectories, reloaded.ModelSearchDirectories);
    }

    [Fact]
    public void DiscoveredPathWithSpacesPropagatesExactlyToSelectionAndLaunchArguments()
    {
        var services = CreateServices();
        var models = new ModelsViewModel(services);

        var directory = Path.Combine(_directory, "AI Models", "LM Studio");
        Directory.CreateDirectory(directory);
        var modelPath = Path.Combine(directory, "Qwen4-35B-A3B-Q4_K_M.gguf");
        File.WriteAllBytes(modelPath, new byte[64]);

        models.SearchDirectoriesText = directory;
        models.DiscoverModelsCommand.Execute(null);
        models.SelectedModel = models.DiscoveredModels.Single();
        models.UseSelectedModelCommand.Execute(null);

        Assert.Equal(modelPath, services.Settings.SelectedModelPath);

        var arguments = LaunchCommandBuilder.BuildArguments(services.Settings).ToList();
        var index = arguments.IndexOf("--model");
        Assert.True(index >= 0);
        Assert.Equal(modelPath, arguments[index + 1]);
    }

    [Fact]
    public void ApiKeyRedactionIsPreservedInPairedCommandPreview()
    {
        var services = CreateServices();
        services.Settings.ApiKey = "super-secret-key";

        var preview = LaunchCommandBuilder.BuildPreview(services.Settings);
        var apiKeyLine = preview
            .Split('\n')
            .Single(line => line.Contains("--api-key", StringComparison.Ordinal));

        Assert.Contains(LaunchCommandBuilder.RedactedSecret, apiKeyLine);
        Assert.DoesNotContain("super-secret-key", preview);

        // Redaction is exclusive to previews: the structured process arguments
        // must carry the original configured key so the backend can authenticate.
        var arguments = LaunchCommandBuilder.BuildArguments(services.Settings);
        var index = arguments.ToList().IndexOf("--api-key");
        Assert.True(index >= 0);
        Assert.Equal("super-secret-key", arguments[index + 1]);
    }
}