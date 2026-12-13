namespace InferenceManager.Core;

/// <summary>
/// Platform-independent settings describing how the standalone llama.cpp
/// inference server should be launched. Reference configuration is the
/// standalone launch documented in section 10 of SPECIFICATION.md.
/// This type must remain free of any UI framework or operating-system
/// specific dependencies.
/// </summary>
public sealed class InferenceServerSettings
{
    /// <summary>Placeholder shown in previews when the executable is not configured.</summary>
    public const string UnsetExecutablePlaceholder = "<llama-server path>";

    /// <summary>Placeholder shown in previews when no model is selected.</summary>
    public const string UnsetModelPlaceholder = "<model file>";

    /// <summary>Path to the existing llama-server executable. Never copied or downloaded.</summary>
    public string? LlamaServerPath { get; set; }

    /// <summary>Directories containing backend vendor libraries (e.g. CUDA), used for LD_LIBRARY_PATH.</summary>
    public List<string> BackendLibraryDirectories { get; set; } = new();

    /// <summary>Directories searched recursively for existing GGUF model files.</summary>
    public List<string> ModelSearchDirectories { get; set; } = new();

    /// <summary>Absolute path of the manually selected GGUF model file.</summary>
    public string? SelectedModelPath { get; set; }

    /// <summary>API listening address.</summary>
    public string ApiHost { get; set; } = "127.0.0.1";

    /// <summary>API listening port.</summary>
    public int ApiPort { get; set; } = 1234;

    /// <summary>Total context capacity in tokens.</summary>
    public int ContextSize { get; set; } = 4096;

    /// <summary>Number of parallel inference slots.</summary>
    public int ParallelSlots { get; set; } = 1;

    /// <summary>Selected GPU devices, e.g. "CUDA0", "CUDA1". Empty means backend default.</summary>
    public List<string> GpuDevices { get; set; } = new();

    /// <summary>Layer/tensor split mode, e.g. "layer". Null means backend default.</summary>
    public string? SplitMode { get; set; }

    /// <summary>Automatic GPU fitting (--fit on).</summary>
    public bool AutoFit { get; set; } = true;

    /// <summary>Flash attention (--flash-attn on).</summary>
    public bool FlashAttention { get; set; } = true;

    /// <summary>Unified KV cache (--kv-unified).</summary>
    public bool KvUnified { get; set; }

    /// <summary>Optional per-slot context limit for a unified cache (--kv-unified-per-slot).</summary>
    public int? KvUnifiedPerSlotContext { get; set; }

    /// <summary>K cache quantisation, e.g. "f16" or "q8_0". Null means backend default.</summary>
    public string? KCacheQuantization { get; set; }

    /// <summary>V cache quantisation, e.g. "f16" or "q8_0". Null means backend default.</summary>
    public string? VCacheQuantization { get; set; }

    /// <summary>
    /// API key used for backend authentication. This is a secret: it must
    /// never appear in the generated command preview, logs or exports.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// When true, the Models page uses the built-in mock model catalogue
    /// instead of scanning the file system. Useful for Windows development.
    /// </summary>
    public bool UseMockModels { get; set; }

    /// <summary>Validates the settings and returns human-readable issues.</summary>
    public IReadOnlyList<string> Validate()
    {
        var issues = new List<string>();

        if (ApiPort is < 1 or > 65535)
        {
            issues.Add("API port must be between 1 and 65535.");
        }

        if (string.IsNullOrWhiteSpace(ApiHost))
        {
            issues.Add("API listening address must not be empty.");
        }

        if (ContextSize <= 0)
        {
            issues.Add("Context size must be greater than zero.");
        }

        if (ParallelSlots <= 0)
        {
            issues.Add("Parallel inference slots must be at least one.");
        }

        if (KvUnified && KvUnifiedPerSlotContext is <= 0)
        {
            issues.Add("Unified KV cache is enabled but the per-slot context limit is not set.");
        }

        return issues;
    }
}