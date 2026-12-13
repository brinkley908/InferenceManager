using System.Diagnostics;
using InferenceManager.Core;
using InferenceManager.UI.ViewModels;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Verifies that the dashboard's system-wide metric cards reflect real
/// hardware measurements delivered by <see cref="HardwareMonitorService"/>.
/// All hardware sources are faked, so no physical hardware is required.
/// </summary>
public sealed class DashboardHardwareTests : IDisposable
{
    private readonly InferenceServerController _controller;

    public DashboardHardwareTests()
    {
        _controller = new InferenceServerController(
            new InferenceServerSettings
            {
                LlamaServerPath = "/opt/llama/llama-server",
                SelectedModelPath = "/models/test-model.gguf",
                ApiHost = "127.0.0.1",
                ApiPort = 18080,
            },
            new SimulatedProcessRunner(),
            new ManualReadinessProbe(),
            externalScanner: NoExternalProcessScanner.Instance,
            checkPortAvailability: false,
            readinessTimeout: TimeSpan.FromSeconds(5),
            readinessPollInterval: TimeSpan.FromMilliseconds(5),
            stopGracePeriod: TimeSpan.FromMilliseconds(50));
    }

    public void Dispose() => _controller.Dispose();

    [Fact]
    public async Task Dashboard_displays_real_measurements_aggregating_multiple_gpus()
    {
        var failures = 0;
        using var monitor = new HardwareMonitorService(
            new DelegateInventory(_ => Task.FromResult(new HostInventory
            {
                Hostname = "test-host",
                Gpus = new[]
                {
                    new GpuInventoryInfo { Index = 0, Name = "GPU A" },
                    new GpuInventoryInfo { Index = 1, Name = "GPU B" },
                },
            })),
            new DelegateGpuReader(_ => Task.FromResult<IReadOnlyList<GpuLiveSample>>(new[]
            {
                new GpuLiveSample { Index = 0, UtilizationPercent = 40, MemoryUsedBytes = 2L * 1024 * 1024 * 1024, MemoryTotalBytes = 4L * 1024 * 1024 * 1024 },
                // GPU 1 reports utilisation only; unsupported metrics stay null.
                new GpuLiveSample { Index = 1, UtilizationPercent = 60 },
            })),
            new DelegateHost(() =>
            {
                // The first CPU sample establishes the baseline; later samples
                // must advance the counter so a percentage is computed.
                var ticks = Interlocked.Increment(ref failures) * 100;
                return new HostResourceSample(new CpuTimeSnapshot(ticks, ticks * 2), new MemoryUsage(TotalBytes: 8L * 1024 * 1024 * 1024, UsedBytes: 2L * 1024 * 1024 * 1024));
            }),
            interval: TimeSpan.FromMilliseconds(100));

        var dashboard = new DashboardViewModel(_controller, static action => action(), monitor);
        monitor.Start();

        try
        {
            // The first sample only establishes the CPU baseline, so wait for a
            // second real measurement before asserting on CPU utilisation.
            await WaitUntilAsync(() => dashboard.CpuUtilizationValue != "—", TimeSpan.FromSeconds(10));

            // Sampling is independent of the server lifecycle: the managed
            // server has never been started, yet the cards show real data.
            Assert.Equal(ServerState.Stopped, _controller.State);
            Assert.Equal("50 %", dashboard.GpuUtilizationValue);
            Assert.Equal(50.0, dashboard.GpuUtilizationProgress);

            // GPU memory sums only the GPUs that report memory metrics.
            Assert.Equal("2 GB / 4 GB", dashboard.GpuMemoryValue);
            Assert.Equal(50.0, dashboard.GpuMemoryProgress);

            Assert.Equal("2 GB / 8 GB", dashboard.SystemMemoryValue);
            Assert.Equal(25.0, dashboard.SystemMemoryProgress);

            // Utilisation since the previous tick: busy grew by 100 of 200 ticks.
            Assert.Equal("50 %", dashboard.CpuUtilizationValue);
            Assert.NotNull(dashboard.HardwareSnapshot);
        }
        finally
        {
            monitor.Stop();
        }
    }

    [Fact]
    public void Dashboard_system_cards_show_placeholders_without_hardware_monitor()
    {
        var dashboard = new DashboardViewModel(_controller);

        Assert.Equal("—", dashboard.CpuUtilizationValue);
        Assert.Null(dashboard.CpuUtilizationProgress);
        Assert.Equal("—", dashboard.GpuUtilizationValue);
        Assert.Equal("—", dashboard.GpuMemoryValue);
        Assert.Equal("—", dashboard.SystemMemoryValue);
        Assert.Null(dashboard.HardwareSnapshot);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = Stopwatch.StartNew();
        while (!condition() && deadline.Elapsed < timeout)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "Condition was not met within the timeout.");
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