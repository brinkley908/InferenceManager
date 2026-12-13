using System;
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
        nameof(ActiveSlotsText))]
    private ServerStatusSnapshot _snapshot = ServerStatusSnapshot.Empty;

    private readonly InferenceServerController? _controller;

    /// <summary>Server control is disabled until a controller is supplied.</summary>
    public bool CanManageServer => _controller is not null;

    public DashboardViewModel()
    {
    }

    public DashboardViewModel(InferenceServerController controller)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _controller.StateChanged += OnControllerStateChanged;
    }

    public bool IsRunning => Snapshot.State == ServerState.Running;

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

    [RelayCommand(CanExecute = nameof(CanManageServerEnabled))]
    private async Task Start()
    {
        if (_controller is not null)
        {
            await _controller.StartAsync();
        }
    }

    [RelayCommand(CanExecute = nameof(CanManageServerEnabled))]
    private async Task Stop()
    {
        if (_controller is not null)
        {
            await _controller.StopAsync();
        }
    }

    [RelayCommand(CanExecute = nameof(CanManageServerEnabled))]
    private async Task Restart()
    {
        if (_controller is not null)
        {
            await _controller.RestartAsync();
        }
    }

    private bool CanManageServerEnabled() => CanManageServer;

    private void OnControllerStateChanged(ServerState state)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            Snapshot = Snapshot with { State = state });
    }

    private static double? RatioPercent(long? used, long? capacity) => RatioPercentInternal(
        used.HasValue ? used.Value : null, capacity.HasValue ? capacity.Value : null);

    private static double? RatioPercent(double? used, double? capacity) => RatioPercentInternal(used, capacity);

    private static double? RatioPercentInternal(double? used, double? capacity) =>
        used.HasValue && capacity.HasValue && capacity.Value > 0
            ? Math.Clamp(used.Value / capacity.Value * 100.0, 0, 100)
            : null;
}