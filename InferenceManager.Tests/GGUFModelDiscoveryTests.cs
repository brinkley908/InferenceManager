using InferenceManager.Core;

namespace InferenceManager.Tests;

public class GGUFModelDiscoveryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "InferenceManagerTests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    [Fact]
    public void DiscoversGgufFilesRecursivelyAndIgnoresOthers()
    {
        var modelDirectory = Path.Combine(_root, "Models", "community", "Qwen4-GGUF");
        Directory.CreateDirectory(modelDirectory);
        WriteFile(Path.Combine(modelDirectory, "Qwen4-35B-A3B-Q4_K_M.gguf"), 1024);
        WriteFile(Path.Combine(_root, "Models", "embeddings", "bge-m3-Q8_0.gguf"), 512);
        WriteFile(Path.Combine(_root, "Models", "notes.txt"), 10);
        WriteFile(Path.Combine(_root, "Models", "mmproj.gguf.disabled"), 10);

        var models = new FileSystemGGUFModelDiscovery().Discover([_root]);

        Assert.Equal(2, models.Count);
        Assert.All(models, model => Assert.EndsWith(".gguf", model.FilePath, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(models, model => model.Quantisation == "Q4_K_M");
        Assert.Contains(models, model => model.Quantisation == "Q8_0");
        Assert.DoesNotContain(models, model => model.FilePath.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(models, model => model.FilePath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MissingDirectoriesAreSkippedWithoutError()
    {
        var existing = Path.Combine(_root, "models");
        Directory.CreateDirectory(existing);
        WriteFile(Path.Combine(existing, "model-Q4_K_M.gguf"), 128);

        var models = new FileSystemGGUFModelDiscovery().Discover(
            [Path.Combine(_root, "does-not-exist"), existing, ""]);

        Assert.Single(models);
    }

    [Fact]
    public void MockDiscoveryReturnsMarkedCatalogueEntries()
    {
        var models = new MockGGUFModelDiscovery().Discover([]);

        Assert.NotEmpty(models);
        Assert.All(models, model => Assert.True(model.IsMock));
        Assert.All(models, model => Assert.EndsWith(".gguf", model.FilePath, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("Qwen4-35B-A3B-Q4_K_M.gguf", "Q4_K_M")]
    [InlineData("model-BF16.gguf", "BF16")]
    [InlineData("model-f16.gguf", "f16")]
    [InlineData("plain-model.gguf", null)]
    public void QuantisationIsExtractedFromFileNames(string fileName, string? expected)
    {
        Assert.Equal(expected, GGUFFileNames.ExtractQuantisation(fileName));
    }

    private void WriteFile(string path, long size)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[Math.Min(size, 4096)]);
    }
}