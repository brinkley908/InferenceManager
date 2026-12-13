using System;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using InferenceManager.Core;

namespace InferenceManager.UI.ViewModels;

/// <summary>
/// Live hardware monitoring section. All values shown here are real
/// system-wide measurements or explicit placeholders — nothing is simulated.
/// Sampling runs on background threads owned by <see cref="HardwareMonitorService"/>;
/// this view model only marshals snapshots to the UI thread.
/// </summary>
public sealed partial class MonitoringViewModel : ViewModelBase
{
    private readonly HardwareMonitorService? _monitor;
    private readonly Action<Action> _uiPost;

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(HostnameText),
        nameof(OperatingSystemText),
        nameof(CpuModelText),
        nameof(ProcessorCountText),
        nameof(InventoryMemoryText),
        nameof(DriverText),
        nameof(GpuCountText),
        nameof(MonitoringStatusText),
        nameof(CpuUtilizationValue),
        nameof(CpuUtilizationProgress),
        nameof(SystemMemoryValue),
        nameof(SystemMemoryProgress))]
    private HardwareSnapshot? _snapshot;

    /// <summary>One card per detected NVIDIA GPU; rebuilt on every snapshot.</summary>
    public ObservableCollection<GpuCardModel> Gpus { get; } = new();

    public MonitoringViewModel()
        : this(null)
    {
    }

    public MonitoringViewModel(HardwareMonitorService? monitor)
        : this(monitor, static action => Avalonia.Threading.Dispatcher.UIThread.Post(action))
    {
    }

    /// <summary>
    /// Creates the monitoring section with an injectable UI-thread dispatcher so
    /// view-model logic can be exercised without a GUI or real hardware.
    /// </summary>
    public MonitoringViewModel(HardwareMonitorService? monitor, Action<Action> uiPost)
    {
        _monitor = monitor;
        _uiPost = uiPost ?? throw new ArgumentNullException(nameof(uiPost));

        if (_monitor is not null)
        {
            _monitor.Sampled += OnSampled;
            ApplySnapshot(_monitor.Latest);
            _monitor.Start();
        }
    }

    /// <summary>True when a background hardware sampler is attached.</summary>
    public bool IsMonitoring => _monitor is not null;

    public string MonitoringStatusText => _monitor is null
        ? "Hardware monitoring is not available on this platform."
        : Snapshot?.LastError is { Length: > 0 } error
            ? "Sampling degraded: " + error
            : "Live hardware sampling active (real measurements).";

    /// <summary>
    /// Platform-aware note about the managed inference process lifecycle. The
    /// Windows simulated-operation wording is never shown on Linux.
    /// </summary>
    public string ProcessAttributionText =>
        "Metrics attributable specifically to the managed inference process remain placeholders until inference instrumentation is implemented. " +
        (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "On this platform the Windows inference process lifecycle is simulated; all hardware figures above are real."
            : "On this platform the managed inference process lifecycle is real (Linux process supervision); all hardware figures above are real.");

    public string HostnameText => MetricFormat.OrNotAvailable(Snapshot?.Inventory?.Hostname);

    public string OperatingSystemText => MetricFormat.OrNotAvailable(Snapshot?.Inventory?.OperatingSystem);

    public string CpuModelText => MetricFormat.OrNotAvailable(Snapshot?.Inventory?.CpuModel);

    public string ProcessorCountText => Snapshot?.Inventory?.LogicalProcessorCount is int count
        ? count.ToString()
        : MetricFormat.NotAvailable;

    public string InventoryMemoryText => MetricFormat.FormatBytes(Snapshot?.Inventory?.TotalMemoryBytes);

    public string DriverText => MetricFormat.OrNotAvailable(Snapshot?.Inventory?.Driver?.Description);

    public string GpuCountText => Snapshot?.Inventory?.Gpus.Count > 0
        ? Snapshot.Inventory.Gpus.Count.ToString()
        : Snapshot is null ? MetricFormat.NotAvailable : "0";

    public string CpuUtilizationValue => MetricFormat.FormatPercent(Snapshot?.CpuUtilizationPercent);

    public double? CpuUtilizationProgress => Snapshot?.CpuUtilizationPercent;

    public string SystemMemoryValue => MetricFormat.FormatBytesPair(
        Snapshot?.SystemMemoryUsedBytes, Snapshot?.SystemMemoryTotalBytes);

    public double? SystemMemoryProgress => RatioPercent(
        Snapshot?.SystemMemoryUsedBytes, Snapshot?.SystemMemoryTotalBytes);

    private void OnSampled(HardwareSnapshot snapshot) => _uiPost(() => ApplySnapshot(snapshot));

    private void ApplySnapshot(HardwareSnapshot? snapshot)
    {
        Snapshot = snapshot;
        RebuildGpuCards(snapshot);
    }

    private void RebuildGpuCards(HardwareSnapshot? snapshot)
    {
        var merged = GpuStatusMerger.Merge(snapshot?.Inventory, snapshot?.Gpus ?? Array.Empty<GpuLiveSample>());

        // Update in place when the card count is unchanged to keep the ItemsControl stable.
        if (Gpus.Count == merged.Count)
        {
            for (var i = 0; i < merged.Count; i++)
            {
                Gpus[i].UpdateFrom(merged[i]);
            }

            return;
        }

        Gpus.Clear();
        foreach (var gpu in merged)
        {
            Gpus.Add(new GpuCardModel(gpu));
        }
    }

    private static double? RatioPercent(long? used, long? total) =>
        used.HasValue && total.HasValue && total.Value > 0
            ? Math.Clamp(used.Value / (double)total.Value * 100.0, 0, 100)
            : null;
}

/// <summary>
/// Display model for a single GPU card on the Monitoring page. Formatted text
/// is computed once per snapshot so the view stays free of logic.
/// </summary>
public sealed partial class GpuCardModel : ViewModelBase
{
    [ObservableProperty]
    private string _title = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _identity = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _utilization = MetricFormat.NotAvailable;

    [ObservableProperty]
    private double? _utilizationProgress;

    [ObservableProperty]
    private string _memory = MetricFormat.NotAvailable;

    [ObservableProperty]
    private double? _memoryProgress;

    [ObservableProperty]
    private string _temperature = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _power = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _fan = MetricFormat.NotAvailable;

    [ObservableProperty]
    private bool _hasUtilization;

    [ObservableProperty]
    private bool _hasMemory;

    public GpuCardModel()
    {
    }

    public GpuCardModel(GpuDisplayInfo gpu) => UpdateFrom(gpu);

    public void UpdateFrom(GpuDisplayInfo gpu)
    {
        var name = MetricFormat.OrNotAvailable(gpu.Name);
        Title = "GPU " + gpu.Index + " — " + name;

        var identity = MetricFormat.OrNotAvailable(gpu.DeviceId);
        if (gpu.DedicatedMemoryBytes.HasValue)
        {
            identity += "  ·  " + MetricFormat.FormatBytes(gpu.DedicatedMemoryBytes.Value) + " dedicated";
        }

        Identity = identity;

        var sample = gpu.Sample;
        Utilization = MetricFormat.FormatPercent(sample?.UtilizationPercent);
        UtilizationProgress = sample?.UtilizationPercent;
        HasUtilization = sample?.UtilizationPercent.HasValue == true;
        Memory = MetricFormat.FormatBytesPair(sample?.MemoryUsedBytes, sample?.MemoryTotalBytes);
        MemoryProgress = sample is { MemoryUsedBytes: { } used, MemoryTotalBytes: { } total } && total > 0
            ? Math.Clamp(used / (double)total * 100.0, 0, 100)
            : null;
        HasMemory = MemoryProgress.HasValue;
        Temperature = MetricFormat.FormatTemperature(sample?.TemperatureCelsius);
        Power = MetricFormat.FormatPower(sample?.PowerDrawWatts);
        Fan = MetricFormat.FormatFanSpeed(sample?.FanSpeedPercent);
    }
}