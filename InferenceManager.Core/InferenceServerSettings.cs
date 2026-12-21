using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace InferenceManager.Core;

/// <summary>
/// Platform-independent settings describing how the standalone llama.cpp
/// inference server should be launched. Reference configuration is the
/// standalone launch documented in section 10 of SPECIFICATION.md.
/// This type must remain free of any UI framework or operating-system
/// specific dependencies.
///
/// It is the single authoritative settings instance shared by every page:
/// property changes raise <see cref="INotifyPropertyChanged.PropertyChanged"/>
/// so all pages synchronise immediately regardless of navigation order.
/// </summary>
public sealed class InferenceServerSettings : INotifyPropertyChanged
{
    /// <summary>Placeholder shown in previews when the executable is not configured.</summary>
    public const string UnsetExecutablePlaceholder = "<llama-server path>";

    /// <summary>Placeholder shown in previews when no model is selected.</summary>
    public const string UnsetModelPlaceholder = "<model file>";

    /// <summary>Raised whenever any setting changes, including changes made by another page.</summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Path to the existing llama-server executable. Never copied or downloaded.</summary>
    public string? LlamaServerPath
    {
        get => _llamaServerPath;
        set => Set(ref _llamaServerPath, value);
    }

    /// <summary>Directories containing backend vendor libraries (e.g. CUDA), used for LD_LIBRARY_PATH.</summary>
    public List<string> BackendLibraryDirectories
    {
        get => _backendLibraryDirectories;
        set => Set(ref _backendLibraryDirectories, value);
    }

    /// <summary>Directories searched recursively for existing GGUF model files.</summary>
    public List<string> ModelSearchDirectories
    {
        get => _modelSearchDirectories;
        set => Set(ref _modelSearchDirectories, value);
    }

    /// <summary>Absolute path of the manually selected GGUF model file.</summary>
    public string? SelectedModelPath
    {
        get => _selectedModelPath;
        set => Set(ref _selectedModelPath, value);
    }

    /// <summary>API listening address.</summary>
    public string ApiHost
    {
        get => _apiHost;
        set => Set(ref _apiHost, value);
    }

    /// <summary>API listening port.</summary>
    public int ApiPort
    {
        get => _apiPort;
        set => Set(ref _apiPort, value);
    }

    /// <summary>Total context capacity in tokens.</summary>
    public int ContextSize
    {
        get => _contextSize;
        set => Set(ref _contextSize, value);
    }

    /// <summary>Number of parallel inference slots.</summary>
    public int ParallelSlots
    {
        get => _parallelSlots;
        set => Set(ref _parallelSlots, value);
    }

    /// <summary>Selected GPU devices, e.g. "CUDA0", "CUDA1". Empty means backend default.</summary>
    public List<string> GpuDevices
    {
        get => _gpuDevices;
        set => Set(ref _gpuDevices, value);
    }

    /// <summary>Layer/tensor split mode, e.g. "layer". Null means backend default.</summary>
    public string? SplitMode
    {
        get => _splitMode;
        set => Set(ref _splitMode, value);
    }

    /// <summary>
    /// Explicit GPU offload layer count (--gpu-layers). Null means automatic:
    /// no argument is generated and the backend decides (its verified default
    /// is auto). Zero is a deliberate explicit zero-layer offload. Negative
    /// values are rejected by <see cref="Validate"/>.
    /// </summary>
    public int? GpuOffloadLayers
    {
        get => _gpuOffloadLayers;
        set => Set(ref _gpuOffloadLayers, value);
    }

    /// <summary>
    /// Explicit generation CPU thread pool size (--threads). Null means
    /// automatic: no argument is generated and the backend decides (its
    /// verified default is -1). Zero and negative values are rejected by
    /// <see cref="Validate"/>; the backend's -1 sentinel is never persisted
    /// as an explicit manual override.
    /// </summary>
    public int? CpuThreads
    {
        get => _cpuThreads;
        set => Set(ref _cpuThreads, value);
    }

    /// <summary>Automatic GPU fitting (--fit on).</summary>
    public bool AutoFit
    {
        get => _autoFit;
        set => Set(ref _autoFit, value);
    }

    /// <summary>Flash attention (--flash-attn on).</summary>
    public bool FlashAttention
    {
        get => _flashAttention;
        set => Set(ref _flashAttention, value);
    }

    /// <summary>Unified KV cache (--kv-unified).</summary>
    public bool KvUnified
    {
        get => _kvUnified;
        set => Set(ref _kvUnified, value);
    }

    /// <summary>Optional per-slot context limit for a unified cache (--kv-unified-per-slot).</summary>
    public int? KvUnifiedPerSlotContext
    {
        get => _kvUnifiedPerSlotContext;
        set => Set(ref _kvUnifiedPerSlotContext, value);
    }

    /// <summary>K cache quantisation, e.g. "f16" or "q8_0". Null means backend default.</summary>
    public string? KCacheQuantization
    {
        get => _kCacheQuantization;
        set => Set(ref _kCacheQuantization, value);
    }

    /// <summary>V cache quantisation, e.g. "f16" or "q8_0". Null means backend default.</summary>
    public string? VCacheQuantization
    {
        get => _vCacheQuantization;
        set => Set(ref _vCacheQuantization, value);
    }

    /// <summary>
    /// API key used for backend authentication. This is a secret: it must
    /// never appear in the generated command preview, logs or exports.
    /// </summary>
    public string? ApiKey
    {
        get => _apiKey;
        set => Set(ref _apiKey, value);
    }

    /// <summary>
    /// When true, the Models page uses the built-in mock model catalogue
    /// instead of scanning the file system. Useful for Windows development.
    /// </summary>
    public bool UseMockModels
    {
        get => _useMockModels;
        set => Set(ref _useMockModels, value);
    }

    /// <summary>
    /// User preference for enabling multimodal vision. Defaults to false so
    /// configuration files saved by older versions keep their (text-only)
    /// behaviour. Enabling vision never starts, stops or restarts inference;
    /// the change takes effect only on the next manual start/restart.
    /// </summary>
    public bool EnableVision
    {
        get => _enableVision;
        set => Set(ref _enableVision, value);
    }

    /// <summary>
    /// Absolute path of the selected multimodal projector file, used with
    /// vision support. Null when no projector is selected. Projector files
    /// are referenced in place and are never moved, renamed or modified.
    /// </summary>
    public string? SelectedProjectorPath
    {
        get => _selectedProjectorPath;
        set => Set(ref _selectedProjectorPath, value);
    }

    /// <summary>
    /// User-controlled monitoring configuration. Defaults reproduce the
    /// historical fixed monitoring behaviour exactly, so settings saved by an
    /// older version (without a monitoring section) keep their behaviour.
    /// </summary>
    public MonitoringSettings Monitoring
    {
        get => _monitoring;
        set => Set(ref _monitoring, value ?? new MonitoringSettings());
    }

    private string? _llamaServerPath;
    private List<string> _backendLibraryDirectories = new();
    private List<string> _modelSearchDirectories = new();
    private string? _selectedModelPath;
    private string _apiHost = "127.0.0.1";
    private int _apiPort = 1234;
    private int _contextSize = 4096;
    private int _parallelSlots = 1;
    private List<string> _gpuDevices = new();
    private string? _splitMode;
    private int? _gpuOffloadLayers;
    private int? _cpuThreads;
    private bool _autoFit = true;
    private bool _flashAttention = true;
    private bool _kvUnified;
    private int? _kvUnifiedPerSlotContext;
    private string? _kCacheQuantization;
    private string? _vCacheQuantization;
    private string? _apiKey;
    private bool _useMockModels;
    private bool _enableVision;
    private string? _selectedProjectorPath;
    private MonitoringSettings _monitoring = new();

    private void Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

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

        if (GpuOffloadLayers is < 0)
        {
            issues.Add("GPU offload layers must not be negative.");
        }

        if (CpuThreads is <= 0)
        {
            issues.Add("CPU thread pool size must be a positive whole number when set explicitly.");
        }

        if (EnableVision && string.IsNullOrWhiteSpace(SelectedProjectorPath))
        {
            issues.Add("Vision is enabled but no multimodal projector is selected. Select a compatible projector on the Configuration page.");
        }

        issues.AddRange(Monitoring.Validate());

        return issues;
    }
}