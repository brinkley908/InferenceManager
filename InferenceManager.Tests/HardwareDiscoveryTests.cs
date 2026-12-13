using System.Diagnostics;
using InferenceManager.Core;
using InferenceManager.Infrastructure.Hardware;

namespace InferenceManager.Tests;

/// <summary>
/// Fixture-driven tests for hardware discovery parsing and monitoring. No
/// physical hardware or NVIDIA driver is required: raw system text is supplied
/// as in-memory fixtures.
/// </summary>
public class HardwareDiscoveryTests
{
    // ---- nvidia-smi CSV parsing ------------------------------------------

    [Fact]
    public void ParseGpuInventory_reads_multiple_gpus()
    {
        const string csv = "0, NVIDIA GeForce RTX 4070, 0000:01:00.0, 12288\n" +
                           "1, NVIDIA RTX A6000, 0000:02:00.0, 49152\n";

        var gpus = HardwareParsers.ParseGpuInventory(csv);

        Assert.Equal(2, gpus.Count);
        Assert.Equal("NVIDIA GeForce RTX 4070", gpus[0].Name);
        Assert.Equal("0000:01:00.0", gpus[0].DeviceId);
        Assert.Equal(12288L * 1024 * 1024, gpus[0].DedicatedMemoryBytes);
        Assert.Equal("NVIDIA RTX A6000", gpus[1].Name);
        Assert.Equal(49152L * 1024 * 1024, gpus[1].DedicatedMemoryBytes);
    }

    [Fact]
    public void ParseGpuInventory_maps_missing_and_unusable_values_to_null()
    {
        // Missing values arrive as [N/A]; an empty name must not become "".
        const string csv = "0, [N/A], [N/A], [N/A]\n";

        var gpus = HardwareParsers.ParseGpuInventory(csv);

        Assert.Single(gpus);
        Assert.Null(gpus[0].Name);
        Assert.Null(gpus[0].DeviceId);
        Assert.Null(gpus[0].DedicatedMemoryBytes);
    }

    [Fact]
    public void ParseGpuInventory_empty_or_null_output_is_empty_list()
    {
        Assert.Empty(HardwareParsers.ParseGpuInventory(null));
        Assert.Empty(HardwareParsers.ParseGpuInventory(string.Empty));
        Assert.Empty(HardwareParsers.ParseGpuInventory("  \n  \n"));
    }

    [Fact]
    public void ParseGpuSamples_parses_all_metrics()
    {
        const string csv = "0, 42, 3000, 12288, 61, 120.5, 55\n";

        var samples = HardwareParsers.ParseGpuSamples(csv);

        Assert.Single(samples);
        var s = samples[0];
        Assert.Equal(0, s.Index);
        Assert.Equal(42, s.UtilizationPercent);
        Assert.Equal(3000L * 1024 * 1024, s.MemoryUsedBytes);
        Assert.Equal(12288L * 1024 * 1024, s.MemoryTotalBytes);
        Assert.Equal(61, s.TemperatureCelsius);
        Assert.Equal(120.5, s.PowerDrawWatts);
        Assert.Equal(55, s.FanSpeedPercent);
    }

    [Fact]
    public void ParseGpuSamples_maps_unsupported_metrics_to_null()
    {
        // Fan speed and power are unsupported on many consumer GPUs.
        const string csv = "0, 10, [Not Supported], [Not Supported], [N/A], [N/A], [N/A]\n";

        var samples = HardwareParsers.ParseGpuSamples(csv);

        Assert.Single(samples);
        Assert.Equal(10, samples[0].UtilizationPercent);
        Assert.Null(samples[0].MemoryUsedBytes);
        Assert.Null(samples[0].MemoryTotalBytes);
        Assert.Null(samples[0].TemperatureCelsius);
        Assert.Null(samples[0].PowerDrawWatts);
        Assert.Null(samples[0].FanSpeedPercent);
    }

    [Fact]
    public void ParseGpuSamples_missing_nvidia_output_is_empty()
    {
        // nvidia-smi missing or failing collapses to null before parsing.
        Assert.Empty(HardwareParsers.ParseGpuSamples(null));
        Assert.Empty(HardwareParsers.ParseGpuSamples(string.Empty));
    }

    [Fact]
    public void ParseDriverVersion_extracts_version_or_null()
    {
        Assert.Equal("550.54.14", HardwareParsers.ParseDriverVersion("550.54.14\n"));
        Assert.Null(HardwareParsers.ParseDriverVersion(null));
        Assert.Null(HardwareParsers.ParseDriverVersion("[N/A]\n"));
    }

    [Fact]
    public void ParseCsvRows_handles_quoted_names_with_commas()
    {
        const string csv = "0, \"NVIDIA, Inc. Device\", 0000:01:00.0, 1024\n";

        var rows = HardwareParsers.ParseCsvRows(csv);

        Assert.Single(rows);
        Assert.Equal("NVIDIA, Inc. Device", rows[0][1]);
        Assert.Equal("0000:01:00.0", rows[0][2]);
    }

    // ---- /proc parsing ----------------------------------------------------

    [Fact]
    public void ParseProcStatCpuTimes_sums_all_columns_and_treats_idle_iowait_as_idle()
    {
        const string stat =
            "cpu  100 5 50 800 40 0 0 0 0 0\n" +
            "cpu0 100 5 50 800 40 0 0 0 0 0\n" +
            "intr 12345\n";

        var times = HardwareParsers.ParseProcStatCpuTimes(stat);

        Assert.NotNull(times);
        Assert.Equal(995, times!.Value.TotalTicks);
        Assert.Equal(840, times.Value.IdleTicks); // idle + iowait
    }

    [Fact]
    public void ParseProcStatCpuTimes_malformed_input_is_null()
    {
        Assert.Null(HardwareParsers.ParseProcStatCpuTimes(null));
        Assert.Null(HardwareParsers.ParseProcStatCpuTimes("garbage line\n"));
        Assert.Null(HardwareParsers.ParseProcStatCpuTimes("cpu \n"));
    }

    [Fact]
    public void ParseProcMemInfo_computes_used_from_available()
    {
        const string meminfo =
            "MemTotal:       16384000 kB\n" +
            "MemFree:         1024000 kB\n" +
            "MemAvailable:    4096000 kB\n" +
            "Buffers:          512000 kB\n";

        var memory = HardwareParsers.ParseProcMemInfo(meminfo);

        Assert.NotNull(memory);
        Assert.Equal(16384000L * 1024, memory!.Value.TotalBytes);
        Assert.Equal((16384000 - 4096000) * 1024L, memory.Value.UsedBytes);
    }

    [Fact]
    public void ParseProcMemInfo_falls_back_to_mem_free_on_old_kernels()
    {
        const string meminfo = "MemTotal:       8192000 kB\nMemFree:        2048000 kB\n";

        var memory = HardwareParsers.ParseProcMemInfo(meminfo);

        Assert.NotNull(memory);
        Assert.Equal(8192000L * 1024, memory!.Value.TotalBytes);
        Assert.Equal((8192000 - 2048000) * 1024L, memory.Value.UsedBytes);
    }

    [Fact]
    public void ParseProcMemInfo_missing_totals_is_null()
    {
        Assert.Null(HardwareParsers.ParseProcMemInfo(null));
        Assert.Null(HardwareParsers.ParseProcMemInfo("SomeOtherKey: 100 kB\n"));
    }

    [Fact]
    public void ParseCpuModelName_and_processor_count_from_cpuinfo_fixture()
    {
        const string cpuinfo =
            "processor\t: 0\n" +
            "model name\t: Intel(R) Core(TM) i7-12700K\n" +
            "processor\t: 1\n" +
            "model name\t: Intel(R) Core(TM) i7-12700K\n";

        Assert.Equal("Intel(R) Core(TM) i7-12700K", HardwareParsers.ParseCpuModelName(cpuinfo));
        Assert.Equal(2, HardwareParsers.CountLogicalProcessors(cpuinfo));
        Assert.Null(HardwareParsers.ParseCpuModelName(null));
        Assert.Null(HardwareParsers.CountLogicalProcessors("no processors here\n"));
    }

    [Fact]
    public void DetectDriverFromModules_distinguishes_official_nvidia_from_nvdriver()
    {
        var official = HardwareParsers.DetectDriverFromModules(new[]
        {
            "nvidia 33554432 12",
            "nvidia_uvm 123 0",
        });
        Assert.Equal(NvDriverKind.OfficialNvidia, official.Kind);
        Assert.Equal("nvidia", official.ModuleName);

        var nvdriver = HardwareParsers.DetectDriverFromModules(new[]
        {
            "nvidia_rs 33554432 12",
        });
        Assert.Equal(NvDriverKind.NvDriver, nvdriver.Kind);
        Assert.Equal("nvidia_rs", nvdriver.ModuleName);

        // nvidia_rs takes precedence when both somehow appear.
        var both = HardwareParsers.DetectDriverFromModules(new[] { "nvidia 1 0", "nvidia_rs 2 0" });
        Assert.Equal(NvDriverKind.NvDriver, both.Kind);

        Assert.Equal(NvDriverKind.Unknown, HardwareParsers.DetectDriverFromModules(null).Kind);
        Assert.Equal(NvDriverKind.Unknown, HardwareParsers.DetectDriverFromModules(Array.Empty<string>()).Kind);
        Assert.Equal(NvDriverKind.Unknown, HardwareParsers.DetectDriverFromModules(new[] { "e1000e 1 0" }).Kind);
    }

    [Fact]
    public void ParseOsReleasePrettyName_extracts_quoted_name()
    {
        const string osRelease = "NAME=\"Fedora Linux\"\nPRETTY_NAME=\"Fedora Linux 40 (Workstation Edition)\"\n";

        Assert.Equal("Fedora Linux 40 (Workstation Edition)", HardwareParsers.ParseOsReleasePrettyName(osRelease));
        Assert.Null(HardwareParsers.ParseOsReleasePrettyName(null));
    }

    // ---- monitoring logic --------------------------------------------------

    [Fact]
    public void CpuUtilizationTracker_first_sample_is_null_then_derives_percent()
    {
        var tracker = new CpuUtilizationTracker();

        Assert.Null(tracker.Update(new CpuTimeSnapshot(0, 0)));
        Assert.Null(tracker.Update(new CpuTimeSnapshot(100, 200))); // first usable sample
        Assert.Equal(50.0, tracker.Update(new CpuTimeSnapshot(150, 300))!.Value, precision: 3);
        Assert.Null(tracker.Update(null)); // failed read yields null, never fabricated
    }

    [Fact]
    public void CpuUtilizationTracker_non_advancing_counter_yields_null()
    {
        var tracker = new CpuUtilizationTracker();
        tracker.Update(new CpuTimeSnapshot(0, 100));
        Assert.Null(tracker.Update(new CpuTimeSnapshot(0, 100)));
    }

    [Fact]
    public void GpuStatusMerger_keeps_samples_without_inventory_identity()
    {
        var inventory = new HostInventory
        {
            Gpus = new[]
            {
                new GpuInventoryInfo { Index = 0, Name = "GPU A", DeviceId = "0000:01:00.0", DedicatedMemoryBytes = 1024 },
                new GpuInventoryInfo { Index = 1, Name = "GPU B", DeviceId = "0000:02:00.0", DedicatedMemoryBytes = 2048 },
            },
        };

        var merged = GpuStatusMerger.Merge(inventory, new[]
        {
            new GpuLiveSample { Index = 1, UtilizationPercent = 10 },
            new GpuLiveSample { Index = 5, UtilizationPercent = 20 },
        });

        Assert.Equal(2, merged.Count);
        Assert.Equal("GPU B", merged[0].Name);
        Assert.Equal(2048L, merged[0].DedicatedMemoryBytes);
        Assert.Null(merged[1].Name); // measurement never silently dropped
        Assert.Equal(20, merged[1].Sample!.UtilizationPercent);
    }

    [Fact]
    public void LinuxHostResourceReader_reads_injected_proc_files()
    {
        var reader = new LinuxHostResourceReader(path => path switch
        {
            "/proc/stat" => "cpu  10 0 10 180 0 0 0 0 0 0\n",
            "/proc/meminfo" => "MemTotal: 4096000 kB\nMemAvailable: 1024000 kB\n",
            _ => null,
        });

        var sample = reader.Read();

        Assert.NotNull(sample.CpuTimes);
        Assert.Equal(200L, sample.CpuTimes!.Value.TotalTicks);
        Assert.Equal(4096000L * 1024, sample.Memory!.Value.TotalBytes);
    }

    [Fact]
    public void LinuxHostResourceReader_missing_proc_files_yield_nulls()
    {
        var reader = new LinuxHostResourceReader(_ => null);

        var sample = reader.Read();

        Assert.Null(sample.CpuTimes);
        Assert.Null(sample.Memory);
    }

    [Fact]
    public void HardwareMonitorService_rejects_intervals_below_minimum()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BuildMonitor(interval: TimeSpan.FromMilliseconds(1)));
    }

    [Fact]
    public async Task HardwareMonitorService_collects_snapshots_and_survives_failures()
    {
        var failures = 0;
        var (service, snapshots) = BuildMonitor(
            interval: TimeSpan.FromMilliseconds(100),
            inventory: _ => Task.FromResult(new HostInventory
            {
                Hostname = "test-host",
                Gpus = new[] { new GpuInventoryInfo { Index = 0, Name = "Fake GPU" } },
            }),
            gpus: _ => Task.FromResult<IReadOnlyList<GpuLiveSample>>(new[]
            {
                new GpuLiveSample { Index = 0, UtilizationPercent = 33 },
            }),
            host: () =>
            {
                failures++;
                // Alternate between a valid read and a hard failure.
                return failures % 2 == 1
                    ? new HostResourceSample(new CpuTimeSnapshot(0, 100), new MemoryUsage(1024, 512))
                    : throw new InvalidOperationException("simulated permission failure");
            });

        using (service)
        {
            service.Start();
            service.Start(); // idempotent

            var first = await WaitForSnapshotAsync(snapshots, count: 4, timeout: TimeSpan.FromSeconds(10));
            service.Stop();

            Assert.NotNull(first.Inventory);
            Assert.Equal("test-host", first.Inventory!.Hostname);
            Assert.Single(first.Gpus);
            Assert.Equal(0, first.Gpus[0].Index);

            // Some ticks captured the injected host-resource failure; the snapshot
            // reports it instead of fabricating measurements.
            Assert.Contains(snapshots, s => s.LastError is { Length: > 0 });

            var countAfterStop = snapshots.Count;
            await Task.Delay(300);
            Assert.Equal(countAfterStop, snapshots.Count);
        }
    }

    private static (HardwareMonitorService service, System.Collections.Concurrent.BlockingCollection<HardwareSnapshot> snapshots) BuildMonitor(
        TimeSpan? interval = null,
        Func<CancellationToken, Task<HostInventory>>? inventory = null,
        Func<CancellationToken, Task<IReadOnlyList<GpuLiveSample>>>? gpus = null,
        Func<HostResourceSample>? host = null)
    {
        var snapshots = new System.Collections.Concurrent.BlockingCollection<HardwareSnapshot>();
        var service = new HardwareMonitorService(
            new DelegateInventory(inventory ?? (_ => Task.FromResult(HostInventory.Empty))),
            new DelegateGpuReader(gpus ?? (_ => Task.FromResult<IReadOnlyList<GpuLiveSample>>(Array.Empty<GpuLiveSample>()))),
            new DelegateHost(host ?? (() => default)),
            interval);

        service.Sampled += s => snapshots.Add(s);
        return (service, snapshots);
    }

    private static Task<HardwareSnapshot> WaitForSnapshotAsync(
        System.Collections.Concurrent.BlockingCollection<HardwareSnapshot> snapshots,
        int count,
        TimeSpan timeout)
    {
        var deadline = Stopwatch.StartNew();
        while (snapshots.Count < count && deadline.Elapsed < timeout)
        {
            Thread.Sleep(10);
        }

        return Task.FromResult(snapshots.LastOrDefault() ?? throw new TimeoutException("No snapshot was produced."));
    }

    private sealed class DelegateInventory : IHardwareInventoryProvider
    {
        private readonly Func<CancellationToken, Task<HostInventory>> _read;
        public DelegateInventory(Func<CancellationToken, Task<HostInventory>> read) => _read = read;
        public Task<HostInventory> GetInventoryAsync(CancellationToken cancellationToken) => _read(cancellationToken);
    }

    private sealed class DelegateGpuReader : IGpuMetricsReader
    {
        private readonly Func<CancellationToken, Task<IReadOnlyList<GpuLiveSample>>> _read;
        public DelegateGpuReader(Func<CancellationToken, Task<IReadOnlyList<GpuLiveSample>>> read) => _read = read;
        public Task<IReadOnlyList<GpuLiveSample>> ReadGpuSamplesAsync(CancellationToken cancellationToken) => _read(cancellationToken);
    }

    private sealed class DelegateHost : IHostResourceReader
    {
        private readonly Func<HostResourceSample> _read;
        public DelegateHost(Func<HostResourceSample> read) => _read = read;
        public HostResourceSample Read() => _read();
    }
}