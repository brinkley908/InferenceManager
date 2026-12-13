using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using InferenceManager.Core;

namespace InferenceManager.Infrastructure.Hardware;

/// <summary>
/// Reads cumulative CPU tick counts and memory usage from the Linux procfs.
/// File access goes through an injectable reader so the resource sample logic
/// is testable without a real host.
/// </summary>
public sealed class LinuxHostResourceReader : IHostResourceReader
{
    private readonly Func<string, string?> _readFile;

    public LinuxHostResourceReader()
        : this(LinuxFile.Read)
    {
    }

    public LinuxHostResourceReader(Func<string, string?> readFile)
    {
        _readFile = readFile ?? throw new ArgumentNullException(nameof(readFile));
    }

    public HostResourceSample Read()
    {
        var stat = _readFile("/proc/stat");
        var meminfo = _readFile("/proc/meminfo");

        return new HostResourceSample
        {
            CpuTimes = HardwareParsers.ParseProcStatCpuTimes(stat),
            Memory = HardwareParsers.ParseProcMemInfo(meminfo),
        };
    }
}

/// <summary>
/// Discovers static Linux host information: hostname, OS, CPU model, memory,
/// NVIDIA GPUs and the loaded kernel modules that identify the driver.
/// </summary>
public sealed class LinuxHardwareInventoryProvider : IHardwareInventoryProvider
{
    private readonly Func<string, string?> _readFile;
    private readonly NvidiaSmiGpuReader _gpuReader;

    public LinuxHardwareInventoryProvider()
        : this(LinuxFile.Read)
    {
    }

    public LinuxHardwareInventoryProvider(Func<string, string?> readFile)
    {
        _readFile = readFile ?? throw new ArgumentNullException(nameof(readFile));
        _gpuReader = new NvidiaSmiGpuReader();
    }

    public Task<HostInventory> GetInventoryAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var cpuinfo = _readFile("/proc/cpuinfo");
        var meminfo = _readFile("/proc/meminfo");
        var modules = _readFile("/proc/modules");
        var osRelease = _readFile("/etc/os-release");

        var memory = HardwareParsers.ParseProcMemInfo(meminfo);

        var inventory = new HostInventory
        {
            Hostname = SafeReadHost(),
            OperatingSystem = HardwareParsers.ParseOsReleasePrettyName(osRelease),
            CpuModel = HardwareParsers.ParseCpuModelName(cpuinfo),
            LogicalProcessorCount = HardwareParsers.CountLogicalProcessors(cpuinfo),
            TotalMemoryBytes = memory?.TotalBytes,
            Gpus = _gpuReader.ReadInventory(),
            Driver = BuildDriverInfo(modules, _gpuReader.ReadDriverVersion()),
        };

        return Task.FromResult(inventory);
    }

    private static string? SafeReadHost()
    {
        try
        {
            var name = Environment.MachineName;
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// The driver is classified from loaded kernel modules — the only reliable
    /// evidence, because the nvidia-smi version string does not distinguish the
    /// official driver from NVDRIVER.
    /// </summary>
    internal static NvDriverInfo? BuildDriverInfo(string? modulesText, string? smiVersion)
    {
        // Classification is based purely on loaded kernel modules; the user-space
        // version string is attached for display only and never decides the kind.
        var driver = HardwareParsers.DetectDriverFromModules(
            string.IsNullOrWhiteSpace(modulesText) ? null : modulesText.Split('\n'));

        return driver.Kind == NvDriverKind.Unknown
            ? null
            : driver with { Version = smiVersion };
    }
}

/// <summary>
/// Discovers Windows host information. CPU utilisation uses the Win32
/// GetSystemTimes counters; memory uses GlobalMemoryStatusEx. On Windows, any
/// working nvidia-smi implies the official NVIDIA driver — the NVDRIVER project
/// does not provide a Windows user-space component.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsHostResourceReader : IHostResourceReader
{
    public HostResourceSample Read()
    {
        return new HostResourceSample
        {
            CpuTimes = TryReadCpuTimes(),
            Memory = TryReadMemory(),
        };
    }

    private static CpuTimeSnapshot? TryReadCpuTimes()
    {
        try
        {
            if (!GetSystemTimes(out var idle, out var kernel, out var user))
            {
                return null;
            }

            return new CpuTimeSnapshot(
                TotalTicks: (long)(ToUInt64(kernel) + ToUInt64(user)),
                IdleTicks: (long)ToUInt64(idle));
        }
        catch
        {
            return null;
        }
    }

    private static MemoryUsage? TryReadMemory()
    {
        try
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            return GlobalMemoryStatusEx(ref status)
                ? new MemoryUsage((long)status.ullTotalPhys, (long)(status.ullTotalPhys - status.ullAvailPhys))
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static ulong ToUInt64(FILETIME value) =>
        ((ulong)value.dwHighDateTime << 32) | value.dwLowDateTime;

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}

/// <summary>Windows static host discovery.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsHardwareInventoryProvider : IHardwareInventoryProvider
{
    private readonly NvidiaSmiGpuReader _gpuReader;

    public WindowsHardwareInventoryProvider()
    {
        _gpuReader = new NvidiaSmiGpuReader();
    }

    public Task<HostInventory> GetInventoryAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var gpus = _gpuReader.ReadInventory();
        var smiVersion = _gpuReader.ReadDriverVersion();

        var inventory = new HostInventory
        {
            Hostname = SafeRead(Environment.MachineName),
            OperatingSystem = SafeRead(ReadWindowsProductName()) ?? Environment.OSVersion.ToString(),
            CpuModel = SafeRead(ReadCpuBrand()),
            LogicalProcessorCount = Environment.ProcessorCount,
            TotalMemoryBytes = TryReadTotalMemory(),
            Gpus = gpus,
            Driver = BuildDriver(gpus.Count, smiVersion),
        };

        return Task.FromResult(inventory);
    }

    private static NvDriverInfo? BuildDriver(int gpuCount, string? smiVersion)
    {
        // A responsive nvidia-smi on Windows can only come from the official
        // NVIDIA driver; NVDRIVER has no Windows user-space component.
        if (gpuCount > 0)
        {
            return new NvDriverInfo { Kind = NvDriverKind.OfficialNvidia, Version = smiVersion };
        }

        return smiVersion is null ? null : new NvDriverInfo { Kind = NvDriverKind.Unknown, Version = smiVersion };
    }

    private static long? TryReadTotalMemory()
    {
        try
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            return GlobalMemoryStatusEx(ref status) ? (long)status.ullTotalPhys : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadWindowsProductName()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            return key?.GetValue("ProductName") as string;
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadCpuBrand()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return key?.GetValue("ProcessorNameString") as string;
        }
        catch
        {
            return null;
        }
    }

    private static string? SafeRead(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}

internal static class LinuxFile
{
    public static string? Read(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch
        {
            return null;
        }
    }
}