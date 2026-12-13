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