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

/// <summary>Discovers existing GGUF model files in configurable directories.</summary>
public interface IGGUFModelDiscovery
{
    /// <summary>
    /// Recursively discovers GGUF model files. Missing or unreadable
    /// directories are skipped rather than treated as fatal errors.
    /// </summary>
    IReadOnlyList<GGUFModelInfo> Discover(IReadOnlyList<string> directories);
}

/// <summary>
/// Recursive file-system discovery of *.gguf model files. Files renamed to
/// *.gguf.disabled (for example disabled multimodal projectors) are ignored.
/// </summary>
public sealed class FileSystemGGUFModelDiscovery : IGGUFModelDiscovery
{
    public IReadOnlyList<GGUFModelInfo> Discover(IReadOnlyList<string> directories)
    {
        ArgumentNullException.ThrowIfNull(directories);

        var results = new List<GGUFModelInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var directory in directories)
        {
            if (string.IsNullOrWhiteSpace(directory) || !System.IO.Directory.Exists(directory))
            {
                continue;
            }

            try
            {
                foreach (var file in System.IO.Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                {
                    if (!IsGgufModelFile(file) || !seen.Add(file))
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
                // Unreadable directories are skipped; discovery continues.
            }
        }

        results.Sort(static (a, b) => string.Compare(a.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase));
        return results;
    }

    private static bool IsGgufModelFile(string path) =>
        path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase);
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

    public IReadOnlyList<GGUFModelInfo> Discover(IReadOnlyList<string> directories)
    {
        return Catalogue
            .Select(entry => new GGUFModelInfo
            {
                FilePath = entry.Path,
                SizeBytes = entry.SizeBytes,
                IsMock = true,
                Quantisation = GGUFFileNames.ExtractQuantisation(System.IO.Path.GetFileName(entry.Path)),
            })
            .ToList();
    }
}

/// <summary>Best-effort quantisation label extraction from GGUF file names.</summary>
public static partial class GGUFFileNames
{
    [GeneratedRegex("(?<![A-Za-z0-9])(?:I?Q\\d+[A-Za-z0-9_]*|BF16|F16|F32)", RegexOptions.IgnoreCase)]
    private static partial Regex QuantisationRegex();

    public static string? ExtractQuantisation(string fileName) =>
        QuantisationRegex().Match(fileName) is { Success: true } match ? match.Value : null;
}