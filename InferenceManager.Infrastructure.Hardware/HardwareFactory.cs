using System.Runtime.InteropServices;
using InferenceManager.Core;

namespace InferenceManager.Infrastructure.Hardware;

/// <summary>
/// Creates real hardware monitoring components for the current platform,
/// mirroring <see cref="InferenceRuntimeFactory"/>. Monitoring is entirely
/// independent of the inference server lifecycle, so no factory method here
/// depends on simulation or server configuration.
/// </summary>
public static class HardwareFactory
{
    /// <summary>
    /// True when the current platform provides real hardware telemetry
    /// (Linux procfs or Windows kernel counters). Currently both; unknown
    /// platforms report false so the UI can degrade honestly.
    /// </summary>
    public static bool IsSupported =>
        OperatingSystem.IsLinux() || OperatingSystem.IsWindows();

    public static IHardwareInventoryProvider CreateInventoryProvider()
        => CreateInventoryProvider(refreshInterval: null);

    /// <summary>
    /// Creates the caching inventory provider with a configurable refresh
    /// interval. Static hardware discovery (host identity, GPU information,
    /// driver information) is cached and only repeated when the cache expires
    /// or a manual refresh is requested — live sampling never repeats it.
    /// </summary>
    public static IHardwareInventoryProvider CreateInventoryProvider(TimeSpan? refreshInterval)
    {
        IHardwareInventoryProvider platform;
        if (OperatingSystem.IsLinux())
        {
            platform = new LinuxHardwareInventoryProvider();
        }
        else if (OperatingSystem.IsWindows())
        {
            platform = new WindowsHardwareInventoryProvider();
        }
        else
        {
            throw new PlatformNotSupportedException("Hardware discovery is not supported on this platform.");
        }

        return new CachingHardwareInventoryProvider(platform, refreshInterval);
    }

    public static IGpuMetricsReader CreateGpuMetricsReader()
    {
        // nvidia-smi exists on both supported platforms.
        return new NvidiaSmiGpuReader();
    }

    public static IHostResourceReader CreateHostResourceReader()
    {
        if (OperatingSystem.IsLinux())
        {
            return new LinuxHostResourceReader();
        }

        if (OperatingSystem.IsWindows())
        {
            return new WindowsHostResourceReader();
        }

        throw new PlatformNotSupportedException("Host resource reading is not supported on this platform.");
    }

    public static HardwareMonitorService CreateMonitor(TimeSpan? interval = null, MonitoringSettings? monitoringSettings = null)
    {
        var inventoryRefresh = monitoringSettings is null
            ? (TimeSpan?)null
            : TimeSpan.FromMilliseconds(monitoringSettings.HardwareInventoryRefreshIntervalMs);

        return new HardwareMonitorService(
            CreateInventoryProvider(inventoryRefresh),
            CreateGpuMetricsReader(),
            CreateHostResourceReader(),
            interval,
            monitoringSettings);
    }
}