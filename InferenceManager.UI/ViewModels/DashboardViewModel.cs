using System;
using System.ComponentModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferenceManager.Core;

namespace InferenceManager.UI.ViewModels;

public sealed partial class DashboardViewModel : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(ServerStatusText),
        nameof(SelectedModelText),
        nameof(SelectedBackendText),
        nameof(ActiveDriverText),
        nameof(ApiEndpointText),
        nameof(IsRunning),
        nameof(GpuUtilizationValue),
        nameof(GpuMemoryValue),
        nameof(GpuMemoryProgress),
        nameof(SystemMemoryValue),
        nameof(SystemMemoryProgress),
        nameof(CpuUtilizationValue),
        nameof(CpuUtilizationProgress),
        nameof(GenerationThroughputText),
        nameof(PromptThroughputText),
        nameof(ContextUtilizationText),
        nameof(ContextUtilizationProgress),
        nameof(ActiveSlotsText),
        nameof(IsRunning),
        nameof(OperationModeText),
        nameof(FailureReasonText))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand), nameof(RestartCommand))]
    private ServerStatusSnapshot _snapshot = ServerStatusSnapshot.Empty;

    private readonly InferenceServerController? _controller;
    private readonly Action<Action> _uiPost;
    private readonly HardwareMonitorService? _hardwareMonitor;
    private readonly InferenceServerSettings? _settings;
    private string? _failureReason;
    private HardwareSnapshot? _hardwareSnapshot;

    /// <summary>Server control is disabled until a controller is supplied.</summary>
    public bool CanManageServer => _controller is not null;

    public DashboardViewModel()
    {
        _uiPost = static action => Avalonia.Threading.Dispatcher.UIThread.Post(action);
    }

    public DashboardViewModel(InferenceServerController controller)
        : this(controller, static action => Avalonia.Threading.Dispatcher.UIThread.Post(action))
    {
    }

    /// <summary>
    /// Creates the dashboard for a controller, using an injectable UI-thread
    /// dispatcher so view-model logic can be exercised without a GUI.
    /// </summary>
    /// <param name="hardwareMonitor">
    /// Optional real hardware monitor. When supplied, the system-wide metric
    /// cards (CPU, system memory, GPU) show live measurements taken from the
    /// host, independent of the inference server lifecycle.
    /// </param>
    /// <param name="settings">
    /// Optional shared settings instance. When supplied, the selected model and
    /// backend cards reflect the shared configuration and update immediately
    /// when any page changes it.
    /// </param>
    public DashboardViewModel(
        InferenceServerController controller,
        Action<Action> uiPost,
        HardwareMonitorService? hardwareMonitor = null,
        InferenceServerSettings? settings = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _uiPost = uiPost ?? throw new ArgumentNullException(nameof(uiPost));
        _hardwareMonitor = hardwareMonitor;
        _settings = settings;
        _hardwareSnapshot = hardwareMonitor?.Latest;
        if (_hardwareMonitor is not null)
        {
            _hardwareMonitor.Sampled += OnHardwareSampled;
        }
        if (_settings is not null)
        {
            _settings.PropertyChanged += OnSettingsPropertyChanged;
        }
        _controller.StateChanged += OnControllerStateChanged;
        _controller.LogLineReceived += OnControllerLogLine;
    }

    public bool IsRunning => Snapshot.State == ServerState.Running;

    /// <summary>
    /// States in which starting the managed server is meaningful: it is not
    /// running and no lifecycle transition is in progress.
    /// </summary>
    public bool CanStart => CanManageServer && Snapshot.State is not (ServerState.Starting or ServerState.Running or ServerState.Stopping);

    /// <summary>Stopping is only meaningful while a transition is in progress.</summary>
    public bool CanStop => CanManageServer && Snapshot.State is ServerState.Starting or ServerState.Running;

    /// <summary>Restart is only meaningful while the server is running.</summary>
    public bool CanRestart => CanManageServer && Snapshot.State == ServerState.Running;

    /// <summary>
    /// Plain-language indication of whether the dashboard reflects real or
    /// simulated operation. Simulated data is never presented as real.
    /// </summary>
    public string OperationModeText =>
        _controller is null
            ? "Not available"
            : _controller.IsSimulated
                ? "SIMULATED - inference operation is simulated; hardware measurements are real"
                : "Live - managed process";

    /// <summary>Most recent error reported by the managed server, if any.</summary>
    public string FailureReasonText => string.IsNullOrWhiteSpace(_failureReason) ? "None" : _failureReason;

    public string ServerStatusText => MetricFormat.FormatState(Snapshot.State);

    public string SelectedModelText => _settings is not null && !string.IsNullOrWhiteSpace(_settings.SelectedModelPath)
        ? System.IO.Path.GetFileName(_settings.SelectedModelPath)
        : MetricFormat.OrNotAvailable(Snapshot.SelectedModelName);

    public string SelectedBackendText => _settings is not null && !string.IsNullOrWhiteSpace(_settings.LlamaServerPath)
        ? _settings.LlamaServerPath
        : MetricFormat.OrNotAvailable(Snapshot.SelectedBackendName);

    public string ActiveDriverText => MetricFormat.OrNotAvailable(Snapshot.ActiveDriverName);

    public string ApiEndpointText => MetricFormat.OrNotAvailable(Snapshot.ApiEndpoint);

    /// <summary>Real host hardware telemetry behind the system-wide cards, or null before the first sample.</summary>
    public HardwareSnapshot? HardwareSnapshot => _hardwareSnapshot;

    /// <summary>
    /// Average live GPU utilisation across all detected NVIDIA GPUs, from real
    /// measurements. Null when no GPU sample is available.
    /// </summary>
    private double? AggregateGpuUtilizationPercent
    {
        get
        {
            var samples = _hardwareSnapshot?.Gpus;
            if (samples is null || samples.Count == 0)
            {
                return null;
            }

            double sum = 0;
            int count = 0;
            foreach (var sample in samples)
            {
                if (sample.UtilizationPercent.HasValue)
                {
                    sum += sample.UtilizationPercent.Value;
                    count++;
                }
            }

            return count > 0 ? sum / count : null;
        }
    }

    private long? AggregateGpuMemory(long? used, long? total, bool useUsed)
    {
        var samples = _hardwareSnapshot?.Gpus;
        if (samples is null || samples.Count == 0)
        {
            return null;
        }

        long sum = 0;
        bool any = false;
        foreach (var sample in samples)
        {
            long? value = useUsed ? sample.MemoryUsedBytes : sample.MemoryTotalBytes;
            if (value.HasValue)
            {
                sum += value.Value;
                any = true;
            }
        }

        return any ? sum : null;
    }

    public string GpuUtilizationValue =>
        MetricFormat.FormatPercent(AggregateGpuUtilizationPercent ?? Snapshot.GpuUtilizationPercent);

    public double? GpuUtilizationProgress =>
        AggregateGpuUtilizationPercent ?? Snapshot.GpuUtilizationPercent;

    public string GpuMemoryValue =>
        MetricFormat.FormatBytesPair(
            AggregateGpuMemory(null, null, true), AggregateGpuMemory(null, null, false));

    public double? GpuMemoryProgress => RatioPercent(
        AggregateGpuMemory(null, null, true), AggregateGpuMemory(null, null, false));

    public string SystemMemoryValue =>
        MetricFormat.FormatBytesPair(
            _hardwareSnapshot?.SystemMemoryUsedBytes, _hardwareSnapshot?.SystemMemoryTotalBytes);

    public double? SystemMemoryProgress => RatioPercent(
        _hardwareSnapshot?.SystemMemoryUsedBytes, _hardwareSnapshot?.SystemMemoryTotalBytes);

    public string CpuUtilizationValue =>
        MetricFormat.FormatPercent(_hardwareSnapshot?.CpuUtilizationPercent ?? Snapshot.CpuUtilizationPercent);

    public double? CpuUtilizationProgress =>
        _hardwareSnapshot?.CpuUtilizationPercent ?? Snapshot.CpuUtilizationPercent;

    public string GenerationThroughputText => MetricFormat.FormatRate(Snapshot.GenerationTokensPerSecond);

    public string PromptThroughputText => MetricFormat.FormatRate(Snapshot.PromptProcessingTokensPerSecond);

    public string ContextUtilizationText =>
        MetricFormat.FormatTokenPair(Snapshot.ContextTokensUsed, Snapshot.ContextTokensCapacity);

    public double? ContextUtilizationProgress => RatioPercent(
        Snapshot.ContextTokensUsed, Snapshot.ContextTokensCapacity);

    public string ActiveSlotsText => MetricFormat.FormatSlotPair(Snapshot.ActiveSlots, Snapshot.TotalSlots);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task Start()
    {
        if (_controller is not null)
        {
            await _controller.StartAsync();
        }
    }

    [RelayCommand(CanExecute = nameof(CanStop))]
    private async Task Stop()
    {
        if (_controller is not null)
        {
            await _controller.StopAsync();
        }
    }

    [RelayCommand(CanExecute = nameof(CanRestart))]
    private async Task Restart()
    {
        if (_controller is not null)
        {
            await _controller.RestartAsync();
        }
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InferenceServerSettings.SelectedModelPath)
            or nameof(InferenceServerSettings.LlamaServerPath))
        {
            _uiPost(() =>
            {
                OnPropertyChanged(nameof(SelectedModelText));
                OnPropertyChanged(nameof(SelectedBackendText));
            });
        }
    }

    private void OnHardwareSampled(HardwareSnapshot snapshot)
    {
        _uiPost(() =>
        {
            _hardwareSnapshot = snapshot;
            OnPropertyChanged(nameof(HardwareSnapshot));
            OnPropertyChanged(nameof(GpuUtilizationValue));
            OnPropertyChanged(nameof(GpuUtilizationProgress));
            OnPropertyChanged(nameof(GpuMemoryValue));
            OnPropertyChanged(nameof(GpuMemoryProgress));
            OnPropertyChanged(nameof(SystemMemoryValue));
            OnPropertyChanged(nameof(SystemMemoryProgress));
            OnPropertyChanged(nameof(CpuUtilizationValue));
            OnPropertyChanged(nameof(CpuUtilizationProgress));
        });
    }

    private void OnControllerStateChanged(ServerState state)
    {
        _uiPost(() =>
        {
            Snapshot = Snapshot with { State = state };
            if (state == ServerState.Running)
            {
                _failureReason = null;
                OnPropertyChanged(nameof(FailureReasonText));
            }
        });
    }

    private void OnControllerLogLine(ServerLogLine line)
    {
        if (line.Stream == ServerLogStream.StandardError)
        {
            _uiPost(() =>
            {
                _failureReason = line.Text;
                OnPropertyChanged(nameof(FailureReasonText));
            });
        }
    }

    private static double? RatioPercent(long? used, long? capacity) => RatioPercentInternal(
        used.HasValue ? used.Value : null, capacity.HasValue ? capacity.Value : null);

    private static double? RatioPercent(double? used, double? capacity) => RatioPercentInternal(used, capacity);

    private static double? RatioPercentInternal(double? used, double? capacity) =>
        used.HasValue && capacity.HasValue && capacity.Value > 0
            ? Math.Clamp(used.Value / capacity.Value * 100.0, 0, 100)
            : null;
}