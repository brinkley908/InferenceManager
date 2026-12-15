using InferenceManager.Core;

namespace InferenceManager.Tests;

public class LaunchCommandBuilderTests
{
    private static InferenceServerSettings BaselineSettings() => new()
    {
        LlamaServerPath = "/opt/llama.cpp/llama-server",
        BackendLibraryDirectories = ["/opt/nvdriver/580/lib", "/opt/cuda-vendor"],
        SelectedModelPath = "/mnt/ai/Models/Qwen4-35B-A3B-Q4_K_M.gguf",
        ApiHost = "192.168.1.149",
        ApiPort = 1234,
        ContextSize = 98304,
        ParallelSlots = 4,
        GpuDevices = ["CUDA0", "CUDA1"],
        SplitMode = "layer",
        AutoFit = true,
        FlashAttention = true,
        KvUnified = true,
        KvUnifiedPerSlotContext = 98304,
        ApiKey = "super-secret-key",
    };

    [Fact]
    public void ApiKeyIsRedactedInPreviewButProcessArgumentsCarryTheOriginalKey()
    {
        var settings = BaselineSettings();

        var preview = LaunchCommandBuilder.BuildPreview(settings);
        var arguments = LaunchCommandBuilder.BuildArguments(settings);

        Assert.Contains("********", preview);
        Assert.DoesNotContain("super-secret-key", preview);

        // The real process must receive the actual configured API key.
        var index = arguments.ToList().IndexOf("--api-key");
        Assert.True(index >= 0, "The generated argument list must contain --api-key.");
        Assert.Equal("super-secret-key", arguments[index + 1]);
    }

    [Fact]
    public void GeneratesBaselineStyleArguments()
    {
        var arguments = LaunchCommandBuilder.BuildArguments(BaselineSettings());

        Assert.Equal(
            "--model /mnt/ai/Models/Qwen4-35B-A3B-Q4_K_M.gguf " +
            "--no-mmproj " +
            "--device CUDA0,CUDA1 " +
            "--split-mode layer " +
            "--ctx-size 98304 " +
            "--parallel 4 " +
            "--kv-unified --kv-unified-per-slot 98304 " +
            "--fit on --flash-attn on " +
            "--host 192.168.1.149 --port 1234 --api-key super-secret-key",
            string.Join(' ', arguments));
    }

    [Fact]
    public void OptionalFlagsAreOmittedWhenDisabled()
    {
        var settings = new InferenceServerSettings
        {
            SelectedModelPath = "/models/model.gguf",
            AutoFit = false,
            FlashAttention = false,
            KvUnified = false,
            KvUnifiedPerSlotContext = 1024,
            GpuDevices = [],
            SplitMode = null,
            KCacheQuantization = null,
            VCacheQuantization = null,
            ApiKey = null,
        };

        var arguments = LaunchCommandBuilder.BuildArguments(settings);
        var joined = string.Join(' ', arguments);

        Assert.DoesNotContain("--fit", joined);
        Assert.DoesNotContain("--flash-attn", joined);
        Assert.DoesNotContain("--kv-unified", joined);
        Assert.DoesNotContain("--device", joined);
        Assert.DoesNotContain("--split-mode", joined);
        Assert.DoesNotContain("--cache-type", joined);
        Assert.DoesNotContain("--api-key", joined);
    }

    [Fact]
    public void CacheQuantisationFlagsAreIncludedWhenSet()
    {
        var settings = BaselineSettings();
        settings.KCacheQuantization = "q8_0";
        settings.VCacheQuantization = "q4_0";

        var arguments = LaunchCommandBuilder.BuildArguments(settings);

        Assert.Contains("--cache-type-k", arguments);
        Assert.Contains("q8_0", arguments);
        Assert.Contains("--cache-type-v", arguments);
        Assert.Contains("q4_0", arguments);
    }

    [Fact]
    public void PathsContainingSpacesAreQuotedInPreview()
    {
        var settings = BaselineSettings();
        settings.SelectedModelPath = "/mnt/ai/Models/LM Studio/model.gguf";

        var preview = LaunchCommandBuilder.BuildPreview(settings);

        Assert.Contains("\"/mnt/ai/Models/LM Studio/model.gguf\"", preview);
    }

    [Fact]
    public void PreviewIncludesBackendLibraryPathAndExecutable()
    {
        var preview = LaunchCommandBuilder.BuildPreview(BaselineSettings());

        Assert.Contains("LD_LIBRARY_PATH=\"/opt/nvdriver/580/lib:/opt/cuda-vendor\"", preview);
        Assert.Contains("/opt/llama.cpp/llama-server", preview);
    }

    [Fact]
    public void PreviewUsesPlaceholdersForUnconfiguredValues()
    {
        var preview = LaunchCommandBuilder.BuildPreview(new InferenceServerSettings());

        Assert.Contains(InferenceManager.Core.InferenceServerSettings.UnsetExecutablePlaceholder, preview);
        Assert.DoesNotContain("--model", preview);
    }

    [Fact]
    public void EndpointUrlReflectsConfiguredAddressAndPort()
    {
        var settings = BaselineSettings();
        Assert.Equal("http://192.168.1.149:1234/v1", LaunchCommandBuilder.BuildEndpoint(settings));

        settings.ApiHost = "127.0.0.1";
        settings.ApiPort = 8080;
        Assert.Equal("http://127.0.0.1:8080/v1", LaunchCommandBuilder.BuildEndpoint(settings));
    }

    [Fact]
    public void ValidationReportsInvalidSettings()
    {
        var settings = new InferenceServerSettings
        {
            ApiPort = 0,
            ApiHost = "  ",
            ContextSize = 0,
            ParallelSlots = 0,
        };

        var issues = settings.Validate();

        Assert.Contains(issues, issue => issue.Contains("port", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(issues, issue => issue.Contains("address", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(issues, issue => issue.Contains("Context size", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(issues, issue => issue.Contains("slots", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ValidBaselineSettingsProduceNoIssues()
    {
        Assert.Empty(BaselineSettings().Validate());
    }
}