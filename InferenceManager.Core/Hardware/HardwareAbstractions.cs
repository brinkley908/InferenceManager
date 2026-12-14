namespace InferenceManager.Core;

/// <summary>
/// Discovers static host information: hostname, operating system, CPU, memory,
/// NVIDIA GPUs and the active NVIDIA kernel driver. Platform implementations
/// live outside the GUI project; all parsing they rely on lives in
/// <see cref="HardwareParsers"/> so it can be tested without hardware.
/// </summary>
public interface IHardwareInventoryProvider
{
    Task<HostInventory> GetInventoryAsync(CancellationToken cancellationToken);
}

/// <summary>Reads one live measurement per available NVIDIA GPU.</summary>
public interface IGpuMetricsReader
{
    Task<IReadOnlyList<GpuLiveSample>> ReadGpuSamplesAsync(CancellationToken cancellationToken);
}

/// <summary>Reads system-wide CPU tick counts and memory usage.</summary>
public interface IHostResourceReader
{
    HostResourceSample Read();
}

/// <summary>One synchronous read of host CPU and memory counters.</summary>
public readonly record struct HostResourceSample(CpuTimeSnapshot? CpuTimes, MemoryUsage? Memory);

/// <summary>
/// Derives CPU utilisation percentage from consecutive cumulative tick samples.
/// The first sample always yields null because there is no previous sample to
/// diff against; a non-advancing counter (reset, hotplug) also yields null.
/// </summary>
public sealed class CpuUtilizationTracker
{
    private CpuTimeSnapshot? _previous;

    /// <summary>Records a new sample and returns utilisation since the previous one, if computable.</summary>
    public double? Update(CpuTimeSnapshot? current)
    {
        if (!current.HasValue || current.Value.TotalTicks <= 0)
        {
            return null;
        }

        var previous = _previous;
        _previous = current;

        if (!previous.HasValue)
        {
            return null;
        }

        var totalDelta = current.Value.TotalTicks - previous.Value.TotalTicks;
        if (totalDelta <= 0)
        {
            return null;
        }

        var idleDelta = Math.Clamp(current.Value.IdleTicks - previous.Value.IdleTicks, 0, totalDelta);
        return Math.Clamp((totalDelta - idleDelta) / (double)totalDelta * 100.0, 0, 100);
    }
}

/// <summary>
/// Merges discovered GPUs with their latest live samples for display. GPUs are
/// matched by index; live samples without a matching inventory entry are still
/// displayed (with unknown identity) so measurements are never silently dropped.
/// </summary>
public static class GpuStatusMerger
{
    public static IReadOnlyList<GpuDisplayInfo> Merge(HostInventory? inventory, IReadOnlyList<GpuLiveSample> samples)
    {
        samples ??= Array.Empty<GpuLiveSample>();

        var byIndex = new Dictionary<int, GpuInventoryInfo>();
        if (inventory is not null)
        {
            foreach (var gpu in inventory.Gpus)
            {
                byIndex[gpu.Index] = gpu;
            }
        }

        var result = new List<GpuDisplayInfo>(samples.Count);
        foreach (var sample in samples)
        {
            byIndex.TryGetValue(sample.Index, out var gpu);
            result.Add(new GpuDisplayInfo
            {
                Index = sample.Index,
                Name = gpu?.Name,
                Uuid = gpu?.Uuid,
                DeviceId = gpu?.DeviceId,
                DedicatedMemoryBytes = gpu?.DedicatedMemoryBytes,
                Sample = sample,
            });
        }

        return result;
    }
}