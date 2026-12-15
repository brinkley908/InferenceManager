using System.Text.RegularExpressions;

namespace InferenceManager.Core;

/// <summary>
/// Describes an existing GGUF model file discovered on disk. Models are
/// discovered, never downloaded or duplicated.
/// </summary>
public sealed record GGUFModelInfo
{
    public required string FilePath { get; init; }

    public long SizeBytes { get; init; }

    /// <summary>True when the entry comes from the mock catalogue used for development.</summary>
    public bool IsMock { get; init; }

    public string FileName => System.IO.Path.GetFileName(FilePath);

    public string? ContainingDirectory => System.IO.Path.GetDirectoryName(FilePath);

    /// <summary>Quantisation label parsed from the file name, when recognisable.</summary>
    public string? Quantisation { get; init; }

    public string SizeText
    {
        get
        {
            const double megabyte = 1024.0 * 1024.0;
            return SizeBytes >= 1024.0 * megabyte
                ? (SizeBytes / (1024.0 * megabyte)).ToString("0.0#") + " GB"
                : (SizeBytes / megabyte).ToString("0.#") + " MB";
        }
    }
}

/// <summary>Outcome of a discovery operation: the discovered models plus the
/// search directories that could not be read (missing or inaccessible).</summary>
public sealed record ModelDiscoveryResult
{
    public required IReadOnlyList<GGUFModelInfo> Models { get; init; }

    /// <summary>Directories that were skipped because they do not exist or cannot be read.</summary>
    public required IReadOnlyList<string> InaccessibleDirectories { get; init; }
}

/// <summary>Discovers existing GGUF model files in configurable directories.</summary>
public interface IGGUFModelDiscovery
{
    /// <summary>
    /// Recursively discovers GGUF model files. Missing or unreadable
    /// directories are skipped rather than treated as fatal errors.
    /// </summary>
    IReadOnlyList<GGUFModelInfo> Discover(IReadOnlyList<string> directories);

    /// <summary>
    /// Discovers GGUF model files and reports which search directories could
    /// not be read, so callers can give accurate feedback.
    /// </summary>
    ModelDiscoveryResult DiscoverDetailed(IReadOnlyList<string> directories);
}

/// <summary>
/// Recursive file-system discovery of *.gguf model files. Files renamed to
/// *.gguf.disabled (for example disabled multimodal projectors) are ignored,
/// as are multimodal projector files and secondary split-GGUF shards: only
/// the primary shard of a split model is offered, because llama.cpp loads
/// the remaining shards from it automatically.
/// </summary>
public sealed class FileSystemGGUFModelDiscovery : IGGUFModelDiscovery
{
    public IReadOnlyList<GGUFModelInfo> Discover(IReadOnlyList<string> directories) =>
        DiscoverDetailed(directories).Models;

    public ModelDiscoveryResult DiscoverDetailed(IReadOnlyList<string> directories)
    {
        ArgumentNullException.ThrowIfNull(directories);

        var results = new List<GGUFModelInfo>();
        var inaccessible = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var directory in directories)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            if (!System.IO.Directory.Exists(directory))
            {
                inaccessible.Add(directory);
                continue;
            }

            try
            {
                foreach (var file in System.IO.Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                {
                    if (!IsSelectableMainModelFile(file) || !seen.Add(file))
                    {
                        continue;
                    }

                    long size;
                    try
                    {
                        size = new System.IO.FileInfo(file).Length;
                    }
                    catch (IOException)
                    {
                        size = 0;
                    }

                    results.Add(new GGUFModelInfo
                    {
                        FilePath = file,
                        SizeBytes = size,
                        IsMock = false,
                        Quantisation = GGUFFileNames.ExtractQuantisation(System.IO.Path.GetFileName(file)),
                    });
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Unreadable directories are reported as inaccessible; discovery continues.
                inaccessible.Add(directory);
            }
        }

        results.Sort(static (a, b) => string.Compare(a.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase));
        inaccessible.Sort(StringComparer.OrdinalIgnoreCase);
        return new ModelDiscoveryResult
        {
            Models = results,
            InaccessibleDirectories = inaccessible,
        };
    }

    /// <summary>
    /// True for files that may be offered as the selectable main inference model:
    /// plain *.gguf files that are not multimodal projectors and not secondary
    /// split shards of a multi-part model.
    /// </summary>
    internal static bool IsSelectableMainModelFile(string path)
    {
        if (!path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var fileName = System.IO.Path.GetFileName(path);
        return !MultimodalProjectorDiscovery.IsProjectorFileName(fileName)
            && !GGUFFileNames.IsSecondarySplitShard(fileName);
    }
}

/// <summary>
/// Mock model catalogue for Windows development, where no GGUF files exist.
/// Entries are clearly marked as mock and are never written to disk.
/// </summary>
public sealed class MockGGUFModelDiscovery : IGGUFModelDiscovery
{
    private static readonly (string Path, long SizeBytes)[] Catalogue =
    [
        ("/mnt/ai/Models/LM Studio/lmstudio-community/Qwen4-35B-A3B-GGUF/Qwen4-35B-A3B-Q4_K_M.gguf", 20_000_000_000),
        ("/mnt/ai/Models/LM Studio/lmstudio-community/Qwen3.8-27B/Qwen3.8-27B-Q4_K_M.gguf", 16_500_000_000),
        ("/mnt/ai/Models/LM Studio/lmstudio-community/Qwen3.5-9B/Qwen3.5-9B-Q4_K_M.gguf", 5_500_000_000),
        ("/mnt/ai/Models/LM Studio/lmstudio-community/Qwen2.5-Coder-3B/Qwen2.5-Coder-3B-Instruct-Q4_K_M.gguf", 1_900_000_000),
        ("/mnt/ai/Models/embeddings/bge-m3-Q8_0.gguf", 1_200_000_000),
    ];

    public IReadOnlyList<GGUFModelInfo> Discover(IReadOnlyList<string> directories) =>
        DiscoverDetailed(directories).Models;

    public ModelDiscoveryResult DiscoverDetailed(IReadOnlyList<string> directories)
    {
        return new ModelDiscoveryResult
        {
            Models = Catalogue
                .Select(entry => new GGUFModelInfo
                {
                    FilePath = entry.Path,
                    SizeBytes = entry.SizeBytes,
                    IsMock = true,
                    Quantisation = GGUFFileNames.ExtractQuantisation(System.IO.Path.GetFileName(entry.Path)),
                })
                .ToList(),
            InaccessibleDirectories = [],
        };
    }
}

/// <summary>
/// Selects the model discovery implementation for the current platform. Native
/// Linux operation must always use real file-system discovery; the simulated
/// mock catalogue is intentionally limited to Windows development.
/// </summary>
public static class ModelDiscoveryFactory
{
    /// <summary>
    /// True when the simulated mock catalogue may be used as a discovery source.
    /// Always false on Linux so native deployment never shows simulated inventory.
    /// </summary>
    public static bool SimulatedDiscoveryAllowed => !OperatingSystem.IsLinux();

    /// <summary>
    /// Creates the discovery implementation. The mock catalogue is returned only
    /// when it is both preferred and allowed on the current platform.
    /// </summary>
    public static IGGUFModelDiscovery Create(bool preferSimulated, bool allowSimulated) =>
        preferSimulated && allowSimulated
            ? new MockGGUFModelDiscovery()
            : new FileSystemGGUFModelDiscovery();
}

/// <summary>Best-effort quantisation label extraction from GGUF file names.</summary>
public static partial class GGUFFileNames
{
    [GeneratedRegex("(?<![A-Za-z0-9])(?:I?Q\\d+[A-Za-z0-9_]*|BF16|F16|F32)", RegexOptions.IgnoreCase)]
    private static partial Regex QuantisationRegex();

    /// <summary>Matches split-model shard suffixes such as "-00002-of-00002.gguf".</summary>
    private static readonly System.Text.RegularExpressions.Regex SplitShardPattern =
        new("-(\\d+)-of-\\d+\\.gguf$", System.Text.RegularExpressions.RegexOptions.IgnoreCase
            | System.Text.RegularExpressions.RegexOptions.Compiled);

    public static string? ExtractQuantisation(string fileName) =>
        QuantisationRegex().Match(fileName) is { Success: true } match ? match.Value : null;

    /// <summary>
    /// True for secondary split-model shards (for example model-00002-of-00003.gguf).
    /// The primary shard (index 1) is a loadable entry point: llama.cpp loads the
    /// remaining shards from it automatically, so secondary shards must never be
    /// offered as independently loadable models.
    /// </summary>
    public static bool IsSecondarySplitShard(string fileName) =>
        SplitShardPattern.Match(fileName) is { Success: true } match
        && long.TryParse(match.Groups[1].Value, out var index)
        && index > 1;
}