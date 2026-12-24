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

    /// <summary>Establishes vision capability from GGUF metadata and file evidence.</summary>
    private readonly VisionCapabilityEvaluator _visionEvaluator = new();

    /// <summary>Guards re-entrant vision evaluation triggered by settings write-back.</summary>
    private bool _visionEvaluationInProgress;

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
        : this(services, profileManagement: null)
    {
    }

    public ConfigurationViewModel(AppServices services, ProfilesViewModel? profileManagement)
    {
        _services = services;

        // Profile management for the integrated toolbar and the Manage dialog.
        // The supplied instance is shared with the dialog so both show one list.
        ProfileManagement = profileManagement ?? new ProfilesViewModel(services);

        LoadFromSettings();
        RefreshDerivedText();
        EvaluateVisionState();
        // Establish a coherent disabled CPU slider range and source text before
        // any hardware snapshot arrives, so the control never shows an empty
        // source text or a maximum below its minimum of 1.
        RefreshCpuThreadsRange(null);
        _services.Settings.PropertyChanged += OnSettingsPropertyChanged;

        // Vision status messaging reflects whether inference is currently
        // running: model-loading changes then require a manual restart.
        _services.ServerController.StateChanged += OnServerStateChangedForVision;

        RebuildMonitoringRows();
        _services.Settings.Monitoring.MetricsChanged += OnMonitoringMetricsChanged;

        // Monitoring-only changes made elsewhere (for example applying a profile,
        // which never raises a change on the root settings object) are reflected
        // in this page's monitoring controls through the shared object itself.
        _services.Settings.Monitoring.PropertyChanged += OnMonitoringSettingsPropertyChanged;

        // Per-GPU monitoring rows appear as soon as GPUs are discovered; the
        // stable hardware identifier (PCI device id) keys the configuration,
        // never the enumeration index, wherever it is available.
        if (_services.HardwareMonitor is not null)
        {
            _services.HardwareMonitor.Sampled += OnHardwareSampledForMonitoringRows;
            if (_services.HardwareMonitor.Latest is { } latest)
            {
                RegisterDiscoveredHardware(latest);
            }
        }
    }

    /// <summary>
    /// Profile management backing the integrated Configuration toolbar: saved
    /// profile dropdown, Apply, Save profile, Save as… and the Manage dialog.
    /// Selecting a profile never applies it; only the explicit Apply command
    /// restores a profile into the shared working configuration.
    /// </summary>
    public ProfilesViewModel ProfileManagement { get; }

    /// <summary>
    /// Raised when the user requests the Manage Profiles dialog from the
    /// Configuration toolbar. The application window owns the dialog.
    /// </summary>
    public event Action? ManageProfilesRequested;

    [RelayCommand]
    private void ManageProfiles() => ManageProfilesRequested?.Invoke();

    // ---- Collapsible configuration sections ----
    // Expansion state lives on the view model, so it survives page navigation
    // for the application session. Collapsing never resets values, removes
    // bindings or affects validation: only the visibility of the section body
    // changes. Inference settings start expanded; the less frequently used
    // sections start collapsed.

    [ObservableProperty]
    private bool _pathsSectionExpanded;

    [ObservableProperty]
    private bool _networkSectionExpanded;

    [ObservableProperty]
    private bool _inferenceSectionExpanded = true;

    [ObservableProperty]
    private bool _visionSectionExpanded;

    [ObservableProperty]
    private bool _monitoringSectionExpanded;

    [ObservableProperty]
    private bool _launchCommandSectionExpanded;

    [RelayCommand]
    private void ExpandAllSections()
    {
        PathsSectionExpanded = true;
        NetworkSectionExpanded = true;
        InferenceSectionExpanded = true;
        VisionSectionExpanded = true;
        MonitoringSectionExpanded = true;
        LaunchCommandSectionExpanded = true;
    }

    [RelayCommand]
    private void CollapseAllSections()
    {
        PathsSectionExpanded = false;
        NetworkSectionExpanded = false;
        InferenceSectionExpanded = false;
        VisionSectionExpanded = false;
        MonitoringSectionExpanded = false;
        LaunchCommandSectionExpanded = false;
    }

    // Monitoring metric rows are grouped for the Configuration layout so that
    // the on/off switches stay aligned in one column: shared hardware sensors,
    // telemetry derived from the server output, and the per-GPU overrides that
    // appear once GPUs have been discovered.
    public ObservableCollection<MonitoringMetricRowModel> MonitoringHardwareRows { get; } = new();
    public ObservableCollection<MonitoringMetricRowModel> MonitoringTelemetryRows { get; } = new();
    public ObservableCollection<MonitoringMetricRowModel> MonitoringGpuRows { get; } = new();

    /// <summary>True when at least one per-GPU row exists, so that group heading is shown.</summary>
    [ObservableProperty]
    private bool _hasGpuMonitoringRows;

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

    /// <summary>
    /// Reflects monitoring-only changes made on the shared monitoring object —
    /// for example by applying a configuration profile, which mutates the
    /// monitoring settings in place without raising a change on the root
    /// settings object. The local controls are updated without writing back,
    /// so no feedback loop and no inference lifecycle effect occurs.
    /// </summary>
    private void OnMonitoringSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isLoading || _writeBackInProgress)
        {
            return;
        }

        _isLoading = true;
        try
        {
            var monitoring = _services.Settings.Monitoring;
            switch (e.PropertyName)
            {
                case nameof(MonitoringSettings.Mode):
                    MonitoringMode = monitoring.Mode;
                    break;
                case nameof(MonitoringSettings.HardwareSamplingIntervalMs):
                    MonitoringHardwareSamplingIntervalMs = monitoring.HardwareSamplingIntervalMs;
                    break;
                case nameof(MonitoringSettings.TelemetryDisplayRefreshIntervalMs):
                    MonitoringTelemetryDisplayRefreshIntervalMs = monitoring.TelemetryDisplayRefreshIntervalMs;
                    break;
                case nameof(MonitoringSettings.EnableLiveLogViewer):
                    EnableLiveLogViewer = monitoring.EnableLiveLogViewer;
                    break;
                case nameof(MonitoringSettings.ResetStatisticsOnModeChange):
                    MonitoringResetStatisticsOnModeChange = monitoring.ResetStatisticsOnModeChange;
                    break;
            }
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void OnHardwareSampledForMonitoringRows(HardwareSnapshot snapshot)
    {
        // Hardware sampling runs on a background thread: marshal to the UI thread.
        UiPost(() => RegisterDiscoveredHardware(snapshot));
    }

    internal void RegisterDiscoveredHardware(HardwareSnapshot? snapshot)
    {
        // CPU thread availability is processed independently of GPU discovery so
        // machines with no discovered GPUs still get a correct thread range.
        RefreshCpuThreadsRange(snapshot?.Inventory?.LogicalProcessorCount);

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

    // ---- GPU offload layers / CPU thread pool size (Task 9f.4) ----
    // The authoritative value is the nullable setting: null means engine-
    // managed automatic selection and the launch argument is omitted. The
    // slider is a bounded visual representation only; programmatic range and
    // value updates are guarded so they can never clamp an above-range manual
    // value, replace Auto with a manual value, or re-enter SettingChanged.

    private const int GpuOffloadSliderMinimum = 0;
    private const int CpuThreadsSliderMinimum = 1;

    /// <summary>
    /// Refreshes the GPU offload slider range from the verified GGUF block
    /// count of the currently selected model. The block count is slider
    /// guidance only: it is neither a recommended offload value nor a hard
    /// backend limit, and manual values outside the range are preserved
    /// exactly. When no block count is available the slider is disabled and
    /// numeric entry remains available.
    /// </summary>
    internal void RefreshGpuOffloadRange(int? modelBlockCount)
    {
        _syncingSliderDisplay = true;
        try
        {
            IsGpuOffloadSliderEnabled = modelBlockCount is > 0;
            GpuOffloadSliderMaximum = modelBlockCount ?? 0;
        }
        finally
        {
            _syncingSliderDisplay = false;
        }

        SyncGpuOffloadSliderDisplay();
        UpdateGpuOffloadSourceText();
    }

    /// <summary>
    /// Refreshes the CPU thread slider range from the detected logical
    /// processor count. Unchanged counts produce no further UI updates.
    /// </summary>
    internal void RefreshCpuThreadsRange(int? logicalProcessorCount)
    {
        _syncingSliderDisplay = true;
        try
        {
            IsCpuThreadsSliderEnabled = logicalProcessorCount is > 0;
            // Keep the range coherent even while unknown: the CPU slider
            // minimum is 1, so the maximum must never fall below it.
            CpuThreadsSliderMaximum = logicalProcessorCount is > 0 ? logicalProcessorCount.Value : CpuThreadsSliderMinimum;
        }
        finally
        {
            _syncingSliderDisplay = false;
        }

        SyncCpuThreadsSliderDisplay();
        UpdateCpuThreadsSourceText();
    }

    private void SyncGpuOffloadSliderDisplay()
    {
        _syncingSliderDisplay = true;
        try
        {
            // An above-range manual value is preserved exactly in the setting;
            // the slider itself only shows the bounded representation.
            GpuOffloadSliderValue = ClampForSlider(GpuOffloadLayers, GpuOffloadSliderMinimum, GpuOffloadSliderMaximum);
        }
        finally
        {
            _syncingSliderDisplay = false;
        }
    }

    private void SyncCpuThreadsSliderDisplay()
    {
        _syncingSliderDisplay = true;
        try
        {
            CpuThreadsSliderValue = ClampForSlider(CpuThreads, CpuThreadsSliderMinimum, CpuThreadsSliderMaximum);
        }
        finally
        {
            _syncingSliderDisplay = false;
        }
    }

    /// <summary>
    /// Maps an authoritative value onto the bounded slider range. Null (Auto)
    /// is shown at the range minimum as a visual placeholder only; it is never
    /// written back as a manual value.
    /// </summary>
    private static double ClampForSlider(int? value, double minimum, double maximum)
    {
        if (value is null)
        {
            return minimum;
        }

        return Math.Clamp(value.Value, minimum, Math.Max(minimum, maximum));
    }

    partial void OnGpuOffloadSliderValueChanged(double value) => OnSliderValueChangedForGpu(value);

    partial void OnCpuThreadsSliderValueChanged(double value) => OnSliderValueChangedForCpu(value);

    private void OnSliderValueChangedForGpu(double value)
    {
        if (_syncingSliderDisplay || _isLoading || _writeBackInProgress)
        {
            return;
        }

        // A slider movement explicitly establishes a new manual whole number.
        var manual = (int)Math.Round(value);
        if (GpuOffloadLayers == manual)
        {
            // Successive fractional slider positions can round to the same
            // integer as the authoritative value. Re-synchronise the display
            // anyway so the thumb always rests on an exact whole-number
            // position; the guard prevents re-entrant handling.
            SyncGpuOffloadSliderDisplay();
            return;
        }

        GpuOffloadLayers = manual;
    }

    private void OnSliderValueChangedForCpu(double value)
    {
        if (_syncingSliderDisplay || _isLoading || _writeBackInProgress)
        {
            return;
        }

        var manual = (int)Math.Round(value);
        if (CpuThreads == manual)
        {
            // Successive fractional slider positions can round to the same
            // integer as the authoritative value. Re-synchronise the display
            // anyway so the thumb always rests on an exact whole-number
            // position; the guard prevents re-entrant handling.
            SyncCpuThreadsSliderDisplay();
            return;
        }

        CpuThreads = manual;
    }

    private void UpdateGpuOffloadSourceText()
    {
        var builder = new System.Text.StringBuilder();
        if (GpuOffloadLayers is { } value)
        {
            builder.Append("Manual override — --gpu-layers ").Append(value.ToString()).Append(" is passed on start.");
            if (!IsGpuOffloadSliderEnabled)
            {
                builder.Append(" The model layer range is unavailable; numeric entry remains available.");
            }
            else if (value > GpuOffloadSliderMaximum)
            {
                builder.Append(" The value exceeds the displayed model range and is preserved exactly.");
            }
        }
        else
        {
            builder.Append("Auto — engine-managed automatic offloading; no --gpu-layers argument is passed.");
            if (!IsGpuOffloadSliderEnabled)
            {
                builder.Append(" The model layer range is unavailable; numeric entry remains available.");
            }
        }

        GpuOffloadSourceText = builder.ToString();
    }

    private void UpdateCpuThreadsSourceText()
    {
        var builder = new System.Text.StringBuilder();
        if (CpuThreads is { } value)
        {
            builder.Append("Manual override — --threads ").Append(value.ToString()).Append(" is passed on start.");
            if (!IsCpuThreadsSliderEnabled)
            {
                builder.Append(" The processor count is unavailable; numeric entry remains available.");
            }
            else if (value > CpuThreadsSliderMaximum)
            {
                builder.Append(" The value exceeds the detected logical processor count and is preserved exactly.");
            }
        }
        else
        {
            builder.Append("Auto — engine-managed thread selection; no --threads argument is passed.");
            if (!IsCpuThreadsSliderEnabled)
            {
                builder.Append(" The processor count is unavailable; numeric entry remains available.");
            }
        }

        CpuThreadsSourceText = builder.ToString();
    }

    /// <summary>
    /// Resets GPU offload layers to engine-managed automatic selection only.
    /// CPU thread configuration is never modified. Reset participates in the
    /// normal unsaved-change flow; nothing is saved automatically.
    /// </summary>
    [RelayCommand]
    private void ResetGpuOffloadToAuto() => GpuOffloadLayers = null;

    /// <summary>
    /// Resets CPU thread pool size to engine-managed automatic selection only.
    /// GPU offload configuration is never modified.
    /// </summary>
    [RelayCommand]
    private void ResetCpuThreadsToAuto() => CpuThreads = null;

    private void RebuildMonitoringRows()
    {
        var hardwareRows = new List<MonitoringMetricRowModel>();
        var telemetryRows = new List<MonitoringMetricRowModel>();
        var gpuRows = new List<MonitoringMetricRowModel>();
        var monitoring = _services.Settings.Monitoring;

        foreach (var metric in MonitoringSettings.AllMetrics)
        {
            var captured = metric;
            var row = new MonitoringMetricRowModel(
                MonitoringMetricNames.Name(captured),
                MonitoringSettings.HardwareSensorMetrics.Contains(captured),
                () => monitoring.GetState(captured),
                state => monitoring.SetState(captured, state),
                () => monitoring.IsUnreliable(captured),
                unreliable => monitoring.SetUnreliable(captured, unreliable));

            if (MonitoringSettings.HardwareSensorMetrics.Contains(captured))
            {
                hardwareRows.Add(row);
            }
            else
            {
                telemetryRows.Add(row);
            }
        }

        foreach (var (key, gpuName) in _gpuNames)
        {
            foreach (var metric in MonitoringSettings.GpuMetrics)
            {
                var capturedKey = key;
                var capturedMetric = metric;
                gpuRows.Add(new MonitoringMetricRowModel(
                    gpuName + " — " + MonitoringMetricNames.Name(capturedMetric),
                    showUnreliable: true,
                    () => monitoring.GetGpuState(capturedKey, capturedMetric),
                    state => monitoring.SetGpuState(capturedKey, capturedMetric, state),
                    () => monitoring.IsGpuMetricUnreliable(capturedKey, capturedMetric),
                    unreliable => monitoring.SetGpuUnreliable(capturedKey, capturedMetric, unreliable)));
            }
        }

        ReplaceRows(MonitoringHardwareRows, hardwareRows);
        ReplaceRows(MonitoringTelemetryRows, telemetryRows);
        ReplaceRows(MonitoringGpuRows, gpuRows);
        HasGpuMonitoringRows = gpuRows.Count > 0;
    }

    private static void ReplaceRows(ObservableCollection<MonitoringMetricRowModel> target, List<MonitoringMetricRowModel> rows)
    {
        target.Clear();
        foreach (var row in rows)
        {
            target.Add(row);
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
        EvaluateVisionState();
    }

    private void OnServerStateChangedForVision(ServerState state) => UiPost(EvaluateVisionState);

    // ---- Vision support ----

    /// <summary>The Enable Vision preference. Editable only when vision is supported.</summary>
    [ObservableProperty]
    private bool _enableVision;

    /// <summary>Whether the vision toggle is currently editable.</summary>
    [ObservableProperty]
    private bool _isVisionToggleEnabled;

    /// <summary>Human-readable vision capability status.</summary>
    [ObservableProperty]
    private string _visionStatusText = string.Empty;

    /// <summary>Concise manual restart notice, separate from the capability status.</summary>
    [ObservableProperty]
    private string _restartNoticeText = string.Empty;

    /// <summary>Selected multimodal projector file path.</summary>
    [ObservableProperty]
    private string _projectorPathText = string.Empty;

    /// <summary>Projector settings are hidden for confirmed text-only models.</summary>
    [ObservableProperty]
    private bool _areProjectorSettingsVisible = true;

    /// <summary>Projector compatibility explanation for the selected model.</summary>
    [ObservableProperty]
    private string _projectorCompatibilityText = string.Empty;

    partial void OnEnableVisionChanged(bool value)
    {
        if (_isLoading || _writeBackInProgress || _visionEvaluationInProgress)
        {
            return;
        }

        SettingChanged();
        EvaluateVisionState();
    }

    partial void OnProjectorPathTextChanged(string value)
    {
        if (_isLoading || _writeBackInProgress || _visionEvaluationInProgress)
        {
            return;
        }

        SettingChanged();
        EvaluateVisionState();
    }

    /// <summary>
    /// Evaluates vision capability for the current model/backend/projector
    /// combination and keeps the view model and shared settings consistent.
    /// Where the toggle is unavailable the preference is forced off so the
    /// generated launch command never claims vision support that is not
    /// available. This never starts, stops or restarts inference.
    /// </summary>
    private void EvaluateVisionState()
    {
        if (_visionEvaluationInProgress)
        {
            return;
        }

        _visionEvaluationInProgress = true;
        try
        {
            var settings = _services.Settings;
            var assessment = _visionEvaluator.Assess(
                NullIfEmpty(settings.SelectedModelPath),
                NullIfEmpty(settings.LlamaServerPath),
                NullIfEmpty(settings.SelectedProjectorPath),
                DiscoverCapabilityEvidenceCandidates(settings));

            if (settings.EnableVision && !assessment.IsVisionToggleEnabled)
            {
                _writeBackInProgress = true;
                try
                {
                    settings.EnableVision = false;
                }
                finally
                {
                    _writeBackInProgress = false;
                }
            }

            EnableVision = settings.EnableVision;
            IsVisionToggleEnabled = assessment.IsVisionToggleEnabled;

            // The verified GGUF block count from the same single metadata read
            // that backs the vision assessment only guides the slider range.
            RefreshGpuOffloadRange(assessment.ModelBlockCount);
            AreProjectorSettingsVisible = assessment.ModelCapability != ModelVisionCapability.TextOnlyConfirmed;
            ProjectorPathText = settings.SelectedProjectorPath ?? string.Empty;
            VisionStatusText = assessment.StatusText;
            RestartNoticeText = _services.ServerController is { } controller && controller.State is not ServerState.Stopped
                ? "Inference is running — a manual restart is required for vision changes to take effect."
                : "Vision changes take effect on the next manual start or restart.";
            ProjectorCompatibilityText = DescribeProjectorCompatibility(assessment);
        }
        finally
        {
            _visionEvaluationInProgress = false;
        }
    }

    /// <summary>
    /// Collects candidate projector paths (including ".gguf.disabled" files)
    /// used solely as capability evidence. Disabled files are never returned as
    /// selectable candidates; discovery stays read-only.
    /// </summary>
    private static List<string> DiscoverCapabilityEvidenceCandidates(InferenceServerSettings settings)
    {
        var candidates = new List<string>();

        try
        {
            foreach (var entry in new MultimodalProjectorDiscovery()
                .Discover(settings.ModelSearchDirectories, includeDisabled: true))
            {
                candidates.Add(entry.FilePath);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Capability evidence is best-effort; evaluation continues without it.
        }

        if (!string.IsNullOrWhiteSpace(settings.SelectedProjectorPath))
        {
            candidates.Add(settings.SelectedProjectorPath!);
        }

        return candidates;
    }

    private static string DescribeProjectorCompatibility(VisionAssessment assessment)
    {
        if (assessment.ModelCapability == ModelVisionCapability.TextOnlyConfirmed)
        {
            return "Not applicable — the selected model is confirmed text-only.";
        }

        return assessment.ProjectorCompatibility switch
        {
            ProjectorCompatibility.NotSelected => "No multimodal projector selected.",
            ProjectorCompatibility.Missing => "The configured projector file does not exist.",
            ProjectorCompatibility.Incompatible =>
                "Incompatible projector" + (assessment.CompatibilityEvidence is null ? "." : " (" + assessment.CompatibilityEvidence + "."),
            ProjectorCompatibility.Unverified =>
                "Compatibility not established from available evidence — verify the projector belongs to the selected model.",
            ProjectorCompatibility.Compatible =>
                "Compatible" + (assessment.CompatibilityEvidence is null ? "." : " (" + assessment.CompatibilityEvidence + "."),
            _ => assessment.CompatibilityEvidence ?? string.Empty,
        };
    }

    /// <summary>
    /// Discovers existing multimodal projector files in the configured model
    /// search directories and selects one only when compatibility with the
    /// selected model is established. Vision is never enabled automatically.
    /// </summary>
    [RelayCommand]
    private void DiscoverProjectors()
    {
        var discovery = new MultimodalProjectorDiscovery();
        var candidates = discovery.Discover(_services.Settings.ModelSearchDirectories);

        if (candidates.Count == 0)
        {
            StatusText = "No multimodal projector files found in the configured model search directories.";
            return;
        }

        var modelPath = NullIfEmpty(_services.Settings.SelectedModelPath);
        var compatible = candidates
            .Where(candidate => _visionEvaluator.AssessProjectorCompatibility(modelPath, candidate.FilePath)
                == ProjectorCompatibility.Compatible)
            .ToList();

        var currentCompatibility = string.IsNullOrWhiteSpace(_services.Settings.SelectedProjectorPath)
            ? ProjectorCompatibility.NotSelected
            : _visionEvaluator.AssessProjectorCompatibility(modelPath, _services.Settings.SelectedProjectorPath);

        if (compatible.Count > 0 && currentCompatibility != ProjectorCompatibility.Compatible)
        {
            // Selecting a candidate never changes the Enable Vision preference.
            ProjectorPathText = compatible[0].FilePath;
            StatusText = $"Discovered {candidates.Count} projector file(s); {compatible.Count} compatible with the selected model. Selected {System.IO.Path.GetFileName(compatible[0].FilePath)}.";
        }
        else if (compatible.Count > 0)
        {
            StatusText = $"Discovered {candidates.Count} projector file(s); the current selection is already compatible and was kept.";
        }
        else
        {
            StatusText = $"Discovered {candidates.Count} projector file(s); none is confirmed compatible with the selected model.";
        }
    }

    /// <summary>
    /// Opens the platform file picker for manual projector selection. Where no
    /// picker is available the status message explains the limitation; the
    /// projector path field can always be edited manually.
    /// </summary>
    [RelayCommand]
    private async Task BrowseProjectorAsync()
    {
        try
        {
            var owner = Avalonia.Application.Current?.ApplicationLifetime
                is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
                    ? desktop.MainWindow
                    : null;

            if (owner is null)
            {
                StatusText = "File selection is unavailable in this context; enter the projector path manually.";
                return;
            }

            var files = await owner.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "Select multimodal projector file",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new Avalonia.Platform.Storage.FilePickerFileType("GGUF files")
                    {
                        Patterns = ["*.gguf"],
                    },
                ],
            });

            if (files.Count > 0)
            {
                ProjectorPathText = files[0].Path.LocalPath;
                StatusText = "Projector selected — compatibility is revalidated automatically.";
            }
        }
        catch (Exception e) when (e is OperationCanceledException or NotSupportedException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            StatusText = "File selection was cancelled or unavailable; enter the projector path manually.";
        }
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

    // ---- GPU offload layers / CPU thread pool size (Task 9f.4) ----
    // The nullable settings are the authoritative values: null means engine-
    // managed automatic selection, so the launch argument is omitted entirely.
    // The slider display fields are bounded visual representations only; they
    // never overwrite the authoritative value when out of range.

    [ObservableProperty]
    private int? _gpuOffloadLayers;

    [ObservableProperty]
    private int? _cpuThreads;

    [ObservableProperty]
    private double _gpuOffloadSliderValue;

    [ObservableProperty]
    private double _gpuOffloadSliderMaximum;

    [ObservableProperty]
    private bool _isGpuOffloadSliderEnabled;

    [ObservableProperty]
    private string _gpuOffloadSourceText = string.Empty;

    [ObservableProperty]
    private double _cpuThreadsSliderValue;

    [ObservableProperty]
    private double _cpuThreadsSliderMaximum;

    [ObservableProperty]
    private bool _isCpuThreadsSliderEnabled;

    [ObservableProperty]
    private string _cpuThreadsSourceText = string.Empty;

    // Suppresses re-entrant handling while the view model itself moves the
    // sliders, so Avalonia range coercion on programmatic updates can never be
    // mistaken for a user gesture and cannot clamp an above-range value.
    private bool _syncingSliderDisplay;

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

    /// <summary>
    /// Persistent warning shown whenever the configured model path is set but
    /// the file is unavailable. The configured path is retained exactly — it is
    /// never cleared and never silently replaced with another model.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModelPathWarning))]
    private string _modelPathWarningText = string.Empty;

    /// <summary>Whether the configured model file is currently unavailable.</summary>
    public bool HasModelPathWarning => !string.IsNullOrEmpty(ModelPathWarningText);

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
    partial void OnGpuOffloadLayersChanged(int? value)
    {
        if (!_isLoading && !_writeBackInProgress)
        {
            SettingChanged();
        }

        // Display synchronisation always runs, including during load: the
        // programmatic update is guarded against re-entrance separately.
        SyncGpuOffloadSliderDisplay();
        UpdateGpuOffloadSourceText();
    }

    partial void OnCpuThreadsChanged(int? value)
    {
        if (!_isLoading && !_writeBackInProgress)
        {
            SettingChanged();
        }

        SyncCpuThreadsSliderDisplay();
        UpdateCpuThreadsSourceText();
    }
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
            GpuOffloadLayers = settings.GpuOffloadLayers;
            CpuThreads = settings.CpuThreads;
            AutoFit = settings.AutoFit;
            FlashAttention = settings.FlashAttention;
            KvUnified = settings.KvUnified;
            KvUnifiedPerSlotContext = settings.KvUnifiedPerSlotContext;
            KCacheQuantization = settings.KCacheQuantization ?? string.Empty;
            VCacheQuantization = settings.VCacheQuantization ?? string.Empty;
            ApiKey = settings.ApiKey ?? string.Empty;
            EnableVision = settings.EnableVision;
            ProjectorPathText = settings.SelectedProjectorPath ?? string.Empty;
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
            settings.GpuOffloadLayers = GpuOffloadLayers;
            settings.CpuThreads = CpuThreads;
            settings.AutoFit = AutoFit;
            settings.FlashAttention = FlashAttention;
            settings.KvUnified = KvUnified;
            settings.KvUnifiedPerSlotContext = KvUnifiedPerSlotContext;
            settings.KCacheQuantization = NullIfEmpty(KCacheQuantization);
            settings.VCacheQuantization = NullIfEmpty(VCacheQuantization);
            settings.ApiKey = NullIfEmpty(ApiKey);
            settings.EnableVision = EnableVision;
            settings.SelectedProjectorPath = NullIfEmpty(ProjectorPathText);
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

        var issues = _services.Settings.Validate().ToList();

        // A configured-but-unavailable model file is reported persistently. The
        // configured path itself is never modified and no substitute model is
        // ever chosen silently.
        var modelPath = _services.Settings.SelectedModelPath;
        ModelPathWarningText = !string.IsNullOrWhiteSpace(modelPath) && !File.Exists(modelPath)
            ? "Configured model file is unavailable: " + modelPath
                + " — the configured path is retained and never substituted. Select a valid model on the Models page or restore the file; inference cannot start until then."
            : string.Empty;

        ValidationSummary = issues.Count == 0
            ? "Configuration is valid."
            : string.Join(Environment.NewLine, issues.Select(issue => "• " + issue));
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<string> SplitLines(string value) =>
        value.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList();

    private static List<string> SplitCommaSeparated(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
}