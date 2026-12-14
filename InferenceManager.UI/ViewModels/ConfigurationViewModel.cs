using System.Collections.ObjectModel;
using System.ComponentModel;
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

    /// <summary>
    /// True while this view model is writing its own values into the shared
    /// settings instance. Settings change notifications raised by that write-back
    /// must be ignored, otherwise the re-entrant handler would overwrite the view
    /// model's properties (and therefore the shared settings) mid-write with
    /// stale, partially-initialised values.
    /// </summary>
    private bool _writeBackInProgress;

    public ConfigurationViewModel(AppServices services)
    {
        _services = services;

        LoadFromSettings();
        RefreshDerivedText();
        _services.Settings.PropertyChanged += OnSettingsPropertyChanged;

        RebuildMonitoringRows();
        _services.Settings.Monitoring.MetricsChanged += OnMonitoringMetricsChanged;

        // Per-GPU monitoring rows appear as soon as GPUs are discovered; the
        // stable hardware identifier (PCI device id) keys the configuration,
        // never the enumeration index, wherever it is available.
        if (_services.HardwareMonitor is not null)
        {
            _services.HardwareMonitor.Sampled += OnHardwareSampledForMonitoringRows;
            if (_services.HardwareMonitor.Latest is { } latest)
            {
                RegisterDiscoveredGpus(latest);
            }
        }
    }

    /// <summary>Rows for the Monitoring settings section: global metric preferences plus per-GPU overrides.</summary>
    public ObservableCollection<MonitoringMetricRowModel> MonitoringMetricRows { get; } = new();

    /// <summary>All monitoring presets, for the mode selector.</summary>
    public IReadOnlyList<MonitoringMode> MonitoringModes { get; } = new[]
    {
        MonitoringMode.Standard,
        MonitoringMode.Performance,
        MonitoringMode.Minimal,
        MonitoringMode.Custom,
    };

    private readonly HashSet<string> _registeredGpuKeys = new();
    private bool _gpuMigrationAttempted;

    [ObservableProperty]
    private MonitoringMode _monitoringMode;

    [ObservableProperty]
    private int _monitoringHardwareSamplingIntervalMs;

    [ObservableProperty]
    private int _monitoringTelemetryDisplayRefreshIntervalMs;

    [ObservableProperty]
    private bool _enableLiveLogViewer;

    [ObservableProperty]
    private bool _monitoringResetStatisticsOnModeChange;

    partial void OnMonitoringModeChanged(MonitoringMode value)
    {
        if (_isLoading || _writeBackInProgress)
        {
            return;
        }

        _services.Settings.Monitoring.ApplyMode(value);
        StatusText = "Monitoring mode changed — takes effect immediately (save to persist)";
    }

    partial void OnMonitoringHardwareSamplingIntervalMsChanged(int value)
    {
        if (_isLoading || _writeBackInProgress)
        {
            return;
        }

        _services.Settings.Monitoring.HardwareSamplingIntervalMs = value;
        StatusText = "Unsaved changes";
    }

    partial void OnMonitoringTelemetryDisplayRefreshIntervalMsChanged(int value)
    {
        if (_isLoading || _writeBackInProgress)
        {
            return;
        }

        _services.Settings.Monitoring.TelemetryDisplayRefreshIntervalMs = value;
        StatusText = "Unsaved changes";
    }

    partial void OnEnableLiveLogViewerChanged(bool value)
    {
        if (_isLoading || _writeBackInProgress)
        {
            return;
        }

        _services.Settings.Monitoring.EnableLiveLogViewer = value;
        StatusText = "Unsaved changes";
    }

    partial void OnMonitoringResetStatisticsOnModeChangeChanged(bool value)
    {
        if (_isLoading || _writeBackInProgress)
        {
            return;
        }

        _services.Settings.Monitoring.ResetStatisticsOnModeChange = value;
        StatusText = "Unsaved changes";
    }

    [RelayCommand]
    private void ResetMonitoring()
    {
        _services.Settings.Monitoring.ResetToDefaults();
        StatusText = "Monitoring settings reset to defaults (save to persist)";
    }

    private static readonly Action<Action> UiPost = static action => Avalonia.Threading.Dispatcher.UIThread.Post(action);

    private void OnMonitoringMetricsChanged() => UiPost(RebuildMonitoringRows);

    private void OnHardwareSampledForMonitoringRows(HardwareSnapshot snapshot)
    {
        // Hardware sampling runs on a background thread: marshal to the UI thread.
        UiPost(() => RegisterDiscoveredGpus(snapshot));
    }

    private void RegisterDiscoveredGpus(HardwareSnapshot? snapshot)
    {
        if (snapshot?.Inventory is not { } inventory || inventory.Gpus.Count == 0)
        {
            return;
        }

        // Migrate legacy per-GPU preference keys once, against the first
        // discovered inventory. Ambiguous keys are left untouched.
        if (!_gpuMigrationAttempted)
        {
            _gpuMigrationAttempted = true;
            _services.Settings.Monitoring.MigrateGpuPreferences(inventory.Gpus);
        }

        var added = false;
        foreach (var gpu in inventory.Gpus)
        {
            var key = MonitoringSettings.StableKey(gpu.Uuid, gpu.DeviceId, gpu.Index);
            if (_registeredGpuKeys.Add(key))
            {
                _gpuNames[key] = MetricFormat.OrNotAvailable(gpu.Name);
                added = true;
            }
        }

        if (added)
        {
            RebuildMonitoringRows();
        }
    }

    private readonly Dictionary<string, string> _gpuNames = new();

    private void RebuildMonitoringRows()
    {
        var rows = new List<MonitoringMetricRowModel>();
        var monitoring = _services.Settings.Monitoring;

        foreach (var metric in MonitoringSettings.AllMetrics)
        {
            var captured = metric;
            rows.Add(new MonitoringMetricRowModel(
                MonitoringMetricNames.Name(captured),
                MonitoringSettings.HardwareSensorMetrics.Contains(captured),
                () => monitoring.GetState(captured),
                state => monitoring.SetState(captured, state),
                () => monitoring.IsUnreliable(captured),
                unreliable => monitoring.SetUnreliable(captured, unreliable)));
        }

        foreach (var (key, gpuName) in _gpuNames)
        {
            foreach (var metric in MonitoringSettings.GpuMetrics)
            {
                var capturedKey = key;
                var capturedMetric = metric;
                rows.Add(new MonitoringMetricRowModel(
                    gpuName + " — " + MonitoringMetricNames.Name(capturedMetric),
                    showUnreliable: true,
                    () => monitoring.GetGpuState(capturedKey, capturedMetric),
                    state => monitoring.SetGpuState(capturedKey, capturedMetric, state),
                    () => monitoring.IsGpuMetricUnreliable(capturedKey, capturedMetric),
                    unreliable => monitoring.SetGpuUnreliable(capturedKey, capturedMetric, unreliable)));
            }
        }

        MonitoringMetricRows.Clear();
        foreach (var row in rows)
        {
            MonitoringMetricRows.Add(row);
        }
    }

    /// <summary>
    /// Reflects changes made to the shared settings by any other page — for
    /// example a model selected on the Models page — so the generated command
    /// preview and validation summary update immediately.
    /// </summary>
    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_writeBackInProgress)
        {
            return;
        }

        _writeBackInProgress = true;
        _isLoading = true;
        try
        {
            LoadFromSettings();
        }
        finally
        {
            _writeBackInProgress = false;
            _isLoading = false;
        }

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
            MonitoringMode = settings.Monitoring.Mode;
            MonitoringHardwareSamplingIntervalMs = settings.Monitoring.HardwareSamplingIntervalMs;
            MonitoringTelemetryDisplayRefreshIntervalMs = settings.Monitoring.TelemetryDisplayRefreshIntervalMs;
            MonitoringResetStatisticsOnModeChange = settings.Monitoring.ResetStatisticsOnModeChange;
            EnableLiveLogViewer = settings.Monitoring.EnableLiveLogViewer;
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

        // Guard the whole write-back: each settings write raises PropertyChanged
        // synchronously, and the re-entrant handler must not overwrite this view
        // model's properties with stale settings values mid-write.
        _writeBackInProgress = true;
        _isLoading = true;
        try
        {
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
        finally
        {
            _writeBackInProgress = false;
            _isLoading = false;
        }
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