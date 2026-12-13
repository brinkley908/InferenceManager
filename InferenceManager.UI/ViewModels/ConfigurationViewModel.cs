using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferenceManager.Core;

namespace InferenceManager.UI.ViewModels;

/// <summary>
/// Editor for the standalone llama-server configuration. Every change is
/// written through to the shared settings object and immediately reflected in
/// the generated launch command preview (secrets redacted).
/// </summary>
public sealed partial class ConfigurationViewModel : ViewModelBase
{
    private readonly AppServices _services;

    /// <summary>Guards against settings feedback loops while properties are being initialised.</summary>
    private bool _isLoading;

    public ConfigurationViewModel(AppServices services)
    {
        _services = services;

        LoadFromSettings();
        RefreshDerivedText();
    }

    [ObservableProperty]
    private string _llamaServerPath = string.Empty;

    [ObservableProperty]
    private string _backendLibraryDirectories = string.Empty;

    [ObservableProperty]
    private string _modelSearchDirectories = string.Empty;

    [ObservableProperty]
    private string _gpuDevices = string.Empty;

    [ObservableProperty]
    private string _splitMode = string.Empty;

    [ObservableProperty]
    private string _apiHost = string.Empty;

    [ObservableProperty]
    private int? _apiPort;

    [ObservableProperty]
    private int? _contextSize;

    [ObservableProperty]
    private int? _parallelSlots;

    [ObservableProperty]
    private bool _autoFit;

    [ObservableProperty]
    private bool _flashAttention;

    [ObservableProperty]
    private bool _kvUnified;

    [ObservableProperty]
    private int? _kvUnifiedPerSlotContext;

    [ObservableProperty]
    private string _kCacheQuantization = string.Empty;

    [ObservableProperty]
    private string _vCacheQuantization = string.Empty;

    /// <summary>Stored locally only; the generated preview never shows it.</summary>
    [ObservableProperty]
    private string _apiKey = string.Empty;

    [ObservableProperty]
    private string _launchCommandPreview = string.Empty;

    [ObservableProperty]
    private string _endpointPreview = string.Empty;

    [ObservableProperty]
    private string _validationSummary = string.Empty;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [RelayCommand]
    private void Save()
    {
        _services.SettingsStore.Save(_services.Settings);
        StatusText = "Settings saved to " + _services.SettingsStore.FilePath;
    }

    partial void OnLlamaServerPathChanged(string value) => SettingChanged();
    partial void OnBackendLibraryDirectoriesChanged(string value) => SettingChanged();
    partial void OnModelSearchDirectoriesChanged(string value) => SettingChanged();
    partial void OnGpuDevicesChanged(string value) => SettingChanged();
    partial void OnSplitModeChanged(string value) => SettingChanged();
    partial void OnApiHostChanged(string value) => SettingChanged();
    partial void OnApiPortChanged(int? value) => SettingChanged();
    partial void OnContextSizeChanged(int? value) => SettingChanged();
    partial void OnParallelSlotsChanged(int? value) => SettingChanged();
    partial void OnAutoFitChanged(bool value) => SettingChanged();
    partial void OnFlashAttentionChanged(bool value) => SettingChanged();
    partial void OnKvUnifiedChanged(bool value) => SettingChanged();
    partial void OnKvUnifiedPerSlotContextChanged(int? value) => SettingChanged();
    partial void OnKCacheQuantizationChanged(string value) => SettingChanged();
    partial void OnVCacheQuantizationChanged(string value) => SettingChanged();
    partial void OnApiKeyChanged(string value) => SettingChanged();

    private void LoadFromSettings()
    {
        var settings = _services.Settings;
        _isLoading = true;
        try
        {
            LlamaServerPath = settings.LlamaServerPath ?? string.Empty;
            BackendLibraryDirectories = string.Join('\n', settings.BackendLibraryDirectories);
            ModelSearchDirectories = string.Join('\n', settings.ModelSearchDirectories);
            GpuDevices = string.Join(",", settings.GpuDevices);
            SplitMode = settings.SplitMode ?? string.Empty;
            ApiHost = settings.ApiHost;
            ApiPort = settings.ApiPort;
            ContextSize = settings.ContextSize;
            ParallelSlots = settings.ParallelSlots;
            AutoFit = settings.AutoFit;
            FlashAttention = settings.FlashAttention;
            KvUnified = settings.KvUnified;
            KvUnifiedPerSlotContext = settings.KvUnifiedPerSlotContext;
            KCacheQuantization = settings.KCacheQuantization ?? string.Empty;
            VCacheQuantization = settings.VCacheQuantization ?? string.Empty;
            ApiKey = settings.ApiKey ?? string.Empty;
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void SettingChanged()
    {
        if (_isLoading)
        {
            return;
        }

        WriteBackToSettings();
        StatusText = "Unsaved changes";
        RefreshDerivedText();
    }

    private void WriteBackToSettings()
    {
        var settings = _services.Settings;
        settings.LlamaServerPath = NullIfEmpty(LlamaServerPath);
        settings.BackendLibraryDirectories = SplitLines(BackendLibraryDirectories);
        settings.ModelSearchDirectories = SplitLines(ModelSearchDirectories);
        settings.GpuDevices = SplitCommaSeparated(GpuDevices);
        settings.SplitMode = NullIfEmpty(SplitMode);
        settings.ApiHost = ApiHost.Trim();
        settings.ApiPort = ApiPort ?? 0;
        settings.ContextSize = ContextSize ?? 0;
        settings.ParallelSlots = ParallelSlots ?? 0;
        settings.AutoFit = AutoFit;
        settings.FlashAttention = FlashAttention;
        settings.KvUnified = KvUnified;
        settings.KvUnifiedPerSlotContext = KvUnifiedPerSlotContext;
        settings.KCacheQuantization = NullIfEmpty(KCacheQuantization);
        settings.VCacheQuantization = NullIfEmpty(VCacheQuantization);
        settings.ApiKey = NullIfEmpty(ApiKey);
    }

    private void RefreshDerivedText()
    {
        LaunchCommandPreview = LaunchCommandBuilder.BuildPreview(_services.Settings);
        EndpointPreview = LaunchCommandBuilder.BuildEndpoint(_services.Settings);

        var issues = _services.Settings.Validate();
        ValidationSummary = issues.Count == 0
            ? "Configuration is valid."
            : string.Join(Environment.NewLine, issues.Select(issue => "• " + issue));
    }

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<string> SplitLines(string value) =>
        value.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList();

    private static List<string> SplitCommaSeparated(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
}