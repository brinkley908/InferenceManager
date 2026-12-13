using InferenceManager.Core;
using InferenceManager.Infrastructure.Linux;
using InferenceManager.UI;
using InferenceManager.UI.ViewModels;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// End-to-end regression tests for the API key pipeline: configuration edit,
/// settings synchronisation, persistence, structured process launch arguments
/// and diagnostic logging. All credentials used here are fictitious.
/// </summary>
public sealed class ApiKeyPipelineTests : IDisposable
{
    private const string FictitiousApiKey = "sk-fictitious-test-key-000000";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "InferenceManagerApiKey-" + Guid.NewGuid().ToString("N"));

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

    private static AppServices CreateServices(SettingsStore store) => new(store);

    [Fact]
    public void ActualLaunchArgumentsContainTheOriginalApiKey()
    {
        var settings = new InferenceServerSettings { ApiKey = FictitiousApiKey };

        var arguments = LaunchCommandBuilder.BuildArguments(settings);
        var index = arguments.ToList().IndexOf("--api-key");

        Assert.True(index >= 0, "The process argument list must contain --api-key.");
        Assert.Equal(FictitiousApiKey, arguments[index + 1]);
    }

    [Fact]
    public void CommandPreviewContainsOnlyTheRedactedApiKey()
    {
        var settings = new InferenceServerSettings { ApiKey = FictitiousApiKey };

        var preview = LaunchCommandBuilder.BuildPreview(settings);

        Assert.Contains(LaunchCommandBuilder.RedactedSecret, preview);
        Assert.DoesNotContain(FictitiousApiKey, preview);
    }

    [Fact]
    public void ConfigurationSynchronisationPreservesTheApiKey()
    {
        var services = CreateServices(new SettingsStore(_directory));

        // Page-level edit is written through to the shared settings.
        var configuration = new ConfigurationViewModel(services);
        configuration.ApiKey = FictitiousApiKey;
        Assert.Equal(FictitiousApiKey, services.Settings.ApiKey);

        // A change made directly on the shared settings flows back to the page.
        services.Settings.ApiKey = FictitiousApiKey + "-rotated";
        Assert.Equal(FictitiousApiKey + "-rotated", configuration.ApiKey);
    }

    [Fact]
    public void SavingAndReloadingConfigurationDoesNotSubstituteTheRedactedPlaceholder()
    {
        var store = new SettingsStore(_directory);
        var settings = new SettingsStore(_directory).Load();
        settings.ApiKey = FictitiousApiKey;
        store.Save(settings);

        var reloaded = new SettingsStore(_directory).Load();

        Assert.Equal(FictitiousApiKey, reloaded.ApiKey);
        Assert.DoesNotContain(LaunchCommandBuilder.RedactedSecret, reloaded.ApiKey ?? string.Empty);
    }

    [Fact]
    public void StructuredProcessArgumentsPreserveTheCredentialValue()
    {
        var arguments = LaunchCommandBuilder.BuildArguments(
            new InferenceServerSettings { ApiKey = FictitiousApiKey });

        var startInfo = LinuxProcessRunner.BuildStartInfo(
            "/opt/llama/llama-server",
            arguments,
            new Dictionary<string, string?>());

        // The credential reaches the process as one unquoted structured argument.
        Assert.Contains(FictitiousApiKey, startInfo.ArgumentList);
        Assert.DoesNotContain("\"" + FictitiousApiKey + "\"", startInfo.ArgumentList);
        var index = startInfo.ArgumentList.ToList().IndexOf("--api-key");
        Assert.True(index >= 0);
        Assert.Equal(FictitiousApiKey, startInfo.ArgumentList[index + 1]);
    }

    [Fact]
    public async Task DiagnosticLoggingNeverExposesTheCredential()
    {
        var settings = new InferenceServerSettings
        {
            LlamaServerPath = "/opt/llama/llama-server",
            ApiHost = "127.0.0.1",
            ApiPort = 18080,
            ApiKey = FictitiousApiKey,
        };

        var runner = new SimulatedProcessRunner();
        using var controller = new InferenceServerController(
            settings,
            runner,
            new ReadyReadinessProbe(),
            externalScanner: NoExternalProcessScanner.Instance,
            checkPortAvailability: false,
            fileExists: _ => true,
            readinessTimeout: TimeSpan.FromSeconds(5),
            readinessPollInterval: TimeSpan.FromMilliseconds(5),
            stopGracePeriod: TimeSpan.FromMilliseconds(50));

        var logs = new List<ServerLogLine>();
        controller.LogLineReceived += line => { lock (logs) { logs.Add(line); } };

        await controller.StartAsync();

        // The launch-command diagnostic must show the placeholder, never the key.
        Assert.Contains(logs, line => line.Text.Contains("Launch command:", StringComparison.Ordinal));
        Assert.Contains(logs, line => line.Text.Contains(LaunchCommandBuilder.RedactedSecret, StringComparison.Ordinal));
        lock (logs)
        {
            Assert.All(logs, line => Assert.DoesNotContain(FictitiousApiKey, line.Text));
        }

        await controller.StopAsync();
    }

    private sealed class ReadyReadinessProbe : IServerReadinessProbe
    {
        public Task<bool> IsReadyAsync(CancellationToken cancellationToken) => Task.FromResult(true);
    }
}