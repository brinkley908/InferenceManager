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

    /// <summary>
    /// Process management is not implemented yet, so server control is disabled.
    /// </summary>
    public bool CanManageServer => false;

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
    private void Start()
    {
        // Inference process management will be implemented in a later phase.
    }

    [RelayCommand(CanExecute = nameof(CanManageServerEnabled))]
    private void Stop()
    {
        // Inference process management will be implemented in a later phase.
    }

    [RelayCommand(CanExecute = nameof(CanManageServerEnabled))]
    private void Restart()
    {
        // Inference process management will be implemented in a later phase.
    }

    private bool CanManageServerEnabled() => CanManageServer;

    private static double? RatioPercent(long? used, long? capacity) => RatioPercentInternal(
        used.HasValue ? used.Value : null, capacity.HasValue ? capacity.Value : null);

    private static double? RatioPercent(double? used, double? capacity) => RatioPercentInternal(used, capacity);

    private static double? RatioPercentInternal(double? used, double? capacity) =>
        used.HasValue && capacity.HasValue && capacity.Value > 0
            ? Math.Clamp(used.Value / capacity.Value * 100.0, 0, 100)
            : null;
}