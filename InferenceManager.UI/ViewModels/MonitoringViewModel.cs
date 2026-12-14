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
    private readonly IServerTelemetrySource? _telemetry;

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

    /// <summary>One card per tracked inference slot; rebuilt on every telemetry snapshot.</summary>
    public ObservableCollection<SlotTelemetryCardModel> Slots { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(LiveGenerationText),
        nameof(LivePromptText),
        nameof(GenerationLastRequestText),
        nameof(PromptLastRequestText),
        nameof(ActiveSlotsText),
        nameof(ContextUtilizationText),
        nameof(ContextUtilizationProgress),
        nameof(PrefixSimilarityText),
        nameof(TruncationText),
        nameof(KvCacheText),
        nameof(InferenceTelemetryStatusText))]
    private InferenceTelemetrySnapshot _inferenceTelemetry = InferenceTelemetrySnapshot.Empty;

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
        : this(monitor, uiPost, null)
    {
    }

    /// <summary>
    /// Creates the monitoring section with an optional backend-independent
    /// inference telemetry source. Null means inference telemetry is unavailable.
    /// </summary>
    public MonitoringViewModel(HardwareMonitorService? monitor, Action<Action> uiPost, IServerTelemetrySource? telemetry)
    {
        _monitor = monitor;
        _uiPost = uiPost ?? throw new ArgumentNullException(nameof(uiPost));
        _telemetry = telemetry;

        if (_monitor is not null)
        {
            _monitor.Sampled += OnSampled;
            ApplySnapshot(_monitor.Latest);
            _monitor.Start();
        }

        if (_telemetry is not null)
        {
            _telemetry.TelemetryUpdated += OnTelemetryUpdated;
            ApplyTelemetry(_telemetry.Latest);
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
        "Inference figures below are parsed from the managed server's real output; em dash means the measurement is not available. " +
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

    // ---- Live inference telemetry (parsed from managed server output) ----

    /// <summary>Live generation throughput while a request is generating; em dash when idle or unavailable.</summary>
    public string LiveGenerationText => MetricFormat.FormatRate(Telemetry.LiveGenerationTokensPerSecond);

    /// <summary>Live prompt processing throughput while a prompt is being processed.</summary>
    public string LivePromptText => MetricFormat.FormatRate(Telemetry.LivePromptProcessingTokensPerSecond);

    /// <summary>Generation throughput of the most recent completed request.</summary>
    public string GenerationLastRequestText => MetricFormat.FormatRate(Telemetry.LastRequestGenerationTokensPerSecond);

    /// <summary>Prompt processing throughput of the most recent completed request.</summary>
    public string PromptLastRequestText => MetricFormat.FormatRate(Telemetry.LastRequestPromptProcessingTokensPerSecond);

    /// <summary>Active versus configured inference slots for the current server instance.</summary>
    public string ActiveSlotsText => MetricFormat.FormatSlotPair(Telemetry.ActiveSlots, Telemetry.ConfiguredSlots);

    /// <summary>Context occupancy against per-slot capacity after the most recent completed request.</summary>
    public string ContextUtilizationText => Telemetry.LastContextTokensOccupied.HasValue || Telemetry.PerSlotContextCapacityTokens.HasValue
        ? MetricFormat.FormatTokenPair(Telemetry.LastContextTokensOccupied, Telemetry.PerSlotContextCapacityTokens)
            + (Telemetry.LastContextUtilizationPercent.HasValue
                ? " (" + MetricFormat.FormatPercent(Telemetry.LastContextUtilizationPercent) + ")"
                : string.Empty)
        : MetricFormat.NotAvailable;

    public double? ContextUtilizationProgress => Telemetry.LastContextUtilizationPercent;

    /// <summary>Most recent prefix (LCP) similarity, when the backend reported one.</summary>
    public string PrefixSimilarityText => Telemetry.LastPrefixSimilarity.HasValue
        ? Telemetry.LastPrefixSimilarity.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
        : MetricFormat.NotAvailable;

    /// <summary>Context truncation flag of the most recent completed request.</summary>
    public string TruncationText => Telemetry.LastRequestTruncated switch
    {
        true => "Context was truncated",
        false => "No truncation",
        null => MetricFormat.NotAvailable,
    };

    /// <summary>KV cache utilisation: unavailable unless the backend reports it reliably.</summary>
    public string KvCacheText => Telemetry.KvCacheUtilizationPercent.HasValue
        ? MetricFormat.FormatPercent(Telemetry.KvCacheUtilizationPercent)
        : MetricFormat.NotAvailable + " (backend does not report it)";

    public string InferenceTelemetryStatusText => !Telemetry.IsCollecting
        ? Telemetry.LastRequestCompletedUtc.HasValue
            ? "Server stopped — showing the last completed request's statistics only."
            : "No live inference measurements yet."
        : Telemetry.ActiveSlots is > 0
            ? "Collecting live telemetry — request in flight."
            : "Collecting live telemetry — server idle.";

    private InferenceTelemetrySnapshot Telemetry => InferenceTelemetry;

    private void OnTelemetryUpdated(InferenceTelemetrySnapshot snapshot) => _uiPost(() => ApplyTelemetry(snapshot));

    private void ApplyTelemetry(InferenceTelemetrySnapshot snapshot)
    {
        InferenceTelemetry = snapshot ?? InferenceTelemetrySnapshot.Empty;
        RebuildSlotCards(InferenceTelemetry.Slots);
    }

    private void RebuildSlotCards(System.Collections.Generic.IReadOnlyList<SlotInferenceTelemetry> slots)
    {
        // Update in place when the card count is unchanged to keep the ItemsControl stable.
        if (Slots.Count == slots.Count)
        {
            for (var i = 0; i < slots.Count; i++)
            {
                Slots[i].UpdateFrom(slots[i]);
            }

            return;
        }

        Slots.Clear();
        foreach (var slot in slots)
        {
            Slots.Add(new SlotTelemetryCardModel(slot));
        }
    }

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

/// <summary>
/// Display model for a single inference slot on the Monitoring page. Every row
/// distinguishes live measurements from the last completed request, and shows an
/// em dash for anything the backend did not report.
/// </summary>
public sealed partial class SlotTelemetryCardModel : ViewModelBase
{
    [ObservableProperty]
    private string _title = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _state = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _contextOccupancy = MetricFormat.NotAvailable;

    [ObservableProperty]
    private double? _contextProgress;

    [ObservableProperty]
    private string _prefixSimilarity = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _lastRequest = MetricFormat.NotAvailable;

    [ObservableProperty]
    private string _truncation = MetricFormat.NotAvailable;

    public SlotTelemetryCardModel()
    {
    }

    public SlotTelemetryCardModel(SlotInferenceTelemetry slot) => UpdateFrom(slot);

    public void UpdateFrom(SlotInferenceTelemetry slot)
    {
        Title = slot.IsAttributed ? "Slot " + slot.SlotId.ToString() : "Unattributed slot";
        State = slot.IsProcessing ? "Processing" : "Idle";

        ContextOccupancy = MetricFormat.FormatTokenPair(slot.ContextTokensOccupied, slot.ContextCapacityTokens);
        ContextProgress = slot.ContextUtilizationPercent;
        PrefixSimilarity = slot.PrefixSimilarity.HasValue
            ? slot.PrefixSimilarity.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
            : MetricFormat.NotAvailable;

        var prompt = slot.LastRequestPromptTokens.HasValue
            ? slot.LastRequestPromptTokens.Value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)
            : MetricFormat.NotAvailable;
        var generated = slot.LastRequestGeneratedTokens.HasValue
            ? slot.LastRequestGeneratedTokens.Value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)
            : MetricFormat.NotAvailable;
        var promptRate = MetricFormat.FormatRate(slot.LastRequestPromptTokensPerSecond);
        var generationRate = MetricFormat.FormatRate(slot.LastRequestGenerationTokensPerSecond);
        LastRequest = "Last request: " + prompt + " prompt tokens (" + promptRate + "), "
            + generated + " generated tokens (" + generationRate + ")";

        Truncation = slot.LastRequestTruncated switch
        {
            true => "Context was truncated",
            false => "No truncation",
            null => MetricFormat.NotAvailable,
        };
    }
}