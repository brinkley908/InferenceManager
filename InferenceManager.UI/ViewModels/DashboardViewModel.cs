using System;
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
    private string? _failureReason;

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
    public DashboardViewModel(InferenceServerController controller, Action<Action> uiPost)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _uiPost = uiPost ?? throw new ArgumentNullException(nameof(uiPost));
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
                ? "SIMULATED - no real inference server is running; all metrics are placeholders"
                : "Live - managed process";

    /// <summary>Most recent error reported by the managed server, if any.</summary>
    public string FailureReasonText => string.IsNullOrWhiteSpace(_failureReason) ? "None" : _failureReason;

    public string ServerStatusText => MetricFormat.FormatState(Snapshot.State);

    public string SelectedModelText => MetricFormat.OrNotAvailable(Snapshot.SelectedModelName);

    public string SelectedBackendText => MetricFormat.OrNotAvailable(Snapshot.SelectedBackendName);

    public string ActiveDriverText => MetricFormat.OrNotAvailable(Snapshot.ActiveDriverName);

    public string ApiEndpointText => MetricFormat.OrNotAvailable(Snapshot.ApiEndpoint);

    public string GpuUtilizationValue => MetricFormat.FormatPercent(Snapshot.GpuUtilizationPercent);

    public double? GpuUtilizationProgress => Snapshot.GpuUtilizationPercent;

    public string GpuMemoryValue =>
        MetricFormat.FormatMemoryPair(Snapshot.GpuMemoryUsedMegabytes, Snapshot.GpuMemoryTotalMegabytes);

    public double? GpuMemoryProgress => RatioPercent(
        Snapshot.GpuMemoryUsedMegabytes, Snapshot.GpuMemoryTotalMegabytes);

    public string SystemMemoryValue =>
        MetricFormat.FormatMemoryPair(Snapshot.SystemMemoryUsedMegabytes, Snapshot.SystemMemoryTotalMegabytes);

    public double? SystemMemoryProgress => RatioPercent(
        Snapshot.SystemMemoryUsedMegabytes, Snapshot.SystemMemoryTotalMegabytes);

    public string CpuUtilizationValue => MetricFormat.FormatPercent(Snapshot.CpuUtilizationPercent);

    public double? CpuUtilizationProgress => Snapshot.CpuUtilizationPercent;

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