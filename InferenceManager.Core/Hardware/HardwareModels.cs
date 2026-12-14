namespace InferenceManager.Core;

/// <summary>
/// Identifies which NVIDIA kernel driver is active on the host. The kind is
/// determined from reliable kernel-side evidence (loaded kernel modules or PCI
/// driver binding), never from the user-space driver version reported by
/// nvidia-smi, which does not reliably distinguish the official NVIDIA driver
/// from the experimental NVDRIVER project.
/// </summary>
public enum NvDriverKind
{
    Unknown = 0,
    OfficialNvidia = 1,
    NvDriver = 2,
}

/// <summary>A single NVIDIA GPU discovered on the host.</summary>
public sealed record GpuInventoryInfo
{
    public int Index { get; init; }

    /// <summary>Marketing name, e.g. "NVIDIA GeForce RTX 4070".</summary>
    public string? Name { get; init; }

    /// <summary>
    /// Globally unique GPU UUID reported by the driver (e.g.
    /// "GPU-3fb5..."), when available. This is the preferred basis for stable
    /// per-GPU configuration keys: unlike the marketing name or the device
    /// type, it uniquely identifies one physical card even when two identical
    /// GPUs are installed.
    /// </summary>
    public string? Uuid { get; init; }

    /// <summary>Device identifier, e.g. the PCI bus id "0000:01:00.0".</summary>
    public string? DeviceId { get; init; }

    /// <summary>Total dedicated (physical) GPU memory in bytes.</summary>
    public long? DedicatedMemoryBytes { get; init; }
}

/// <summary>Describes the active NVIDIA kernel driver, detected from kernel evidence.</summary>
public sealed record NvDriverInfo
{
    public NvDriverKind Kind { get; init; }

    /// <summary>Loaded kernel module name on Linux (e.g. "nvidia" or "nvidia_rs"); null elsewhere.</summary>
    public string? ModuleName { get; init; }

    /// <summary>User-space driver version reported by nvidia-smi, if available. Never used to classify the driver.</summary>
    public string? Version { get; init; }

    public string Description => Kind switch
    {
        NvDriverKind.OfficialNvidia => "Official NVIDIA driver",
        NvDriverKind.NvDriver => "NVDRIVER (experimental compute driver)",
        _ => MetricFormat.NotAvailable,
    };
}

/// <summary>
/// Static description of the host discovered at startup. Null or zero members
/// mean the information could not be determined; consumers must display them
/// as placeholders rather than fabricating values.
/// </summary>
public sealed record HostInventory
{
    public static readonly HostInventory Empty = new();

    public string? Hostname { get; init; }

    public string? OperatingSystem { get; init; }

    public string? CpuModel { get; init; }

    public int? LogicalProcessorCount { get; init; }

    public long? TotalMemoryBytes { get; init; }

    public IReadOnlyList<GpuInventoryInfo> Gpus { get; init; } = Array.Empty<GpuInventoryInfo>();

    public NvDriverInfo? Driver { get; init; }
}

/// <summary>
/// A single live GPU measurement. Null members are metrics that are unsupported,
/// unavailable or not permitted; they must be shown as placeholders, never
/// replaced with fabricated numbers.
/// </summary>
public sealed record GpuLiveSample
{
    public int Index { get; init; }

    public double? UtilizationPercent { get; init; }

    public long? MemoryUsedBytes { get; init; }

    public long? MemoryTotalBytes { get; init; }

    public double? TemperatureCelsius { get; init; }

    public double? PowerDrawWatts { get; init; }

    public double? FanSpeedPercent { get; init; }
}

/// <summary>
/// Combines a discovered GPU with its latest live sample for display. Kept as
/// an explicit type so the merge logic can be unit tested without hardware.
/// </summary>
public sealed record GpuDisplayInfo
{
    public int Index { get; init; }

    public string? Name { get; init; }

    /// <summary>Driver-reported GPU UUID, when available; the preferred stable key basis.</summary>
    public string? Uuid { get; init; }

    public string? DeviceId { get; init; }

    public long? DedicatedMemoryBytes { get; init; }

    public GpuLiveSample? Sample { get; init; }
}

/// <summary>
/// One monitoring tick of system-wide hardware telemetry. Hardware readings are
/// always real measurements taken from the operating system; nothing here is
/// simulated. Inference-specific metrics are deliberately not part of this type
/// so system-wide and process-attributable resources stay clearly separated.
/// </summary>
public sealed record HardwareSnapshot
{
    /// <summary>Most recent successful hardware discovery, or null if discovery has not succeeded yet.</summary>
    public HostInventory? Inventory { get; init; }

    /// <summary>Latest live measurement per detected NVIDIA GPU.</summary>
    public IReadOnlyList<GpuLiveSample> Gpus { get; init; } = Array.Empty<GpuLiveSample>();

    /// <summary>System-wide CPU utilisation in percent, or null when unavailable.</summary>
    public double? CpuUtilizationPercent { get; init; }

    /// <summary>Total system memory in bytes, or null when unavailable.</summary>
    public long? SystemMemoryTotalBytes { get; init; }

    /// <summary>System memory in use in bytes, or null when unavailable.</summary>
    public long? SystemMemoryUsedBytes { get; init; }

    /// <summary>Description of the most recent collection failure, if any. Null when everything succeeded.</summary>
    public string? LastError { get; init; }

    /// <summary>
    /// Always true: every field of a hardware snapshot is a real measurement or
    /// null. No hardware value is ever fabricated by this application.
    /// </summary>
    public bool AreMeasurementsReal => true;
}