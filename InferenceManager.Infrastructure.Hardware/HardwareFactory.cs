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
    {
        if (OperatingSystem.IsLinux())
        {
            return new LinuxHardwareInventoryProvider();
        }

        if (OperatingSystem.IsWindows())
        {
            return new WindowsHardwareInventoryProvider();
        }

        throw new PlatformNotSupportedException("Hardware discovery is not supported on this platform.");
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
        return new HardwareMonitorService(
            CreateInventoryProvider(),
            CreateGpuMetricsReader(),
            CreateHostResourceReader(),
            interval,
            monitoringSettings);
    }
}