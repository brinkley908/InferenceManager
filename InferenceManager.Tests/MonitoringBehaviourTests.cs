using System.Diagnostics;
using InferenceManager.Core;
using InferenceManager.UI.ViewModels;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Regression tests for monitoring behaviour: sampling interval changes applied
/// without restart, suspension and resumption of optional data sources, shared
/// data source rules, telemetry parsing suspension, the live log viewer toggle
/// and preservation of essential process supervision. All hardware and process
/// sources are faked; nothing is launched on the host.
/// </summary>
public sealed class MonitoringBehaviourTests
{
    // ---- Sampling interval changes ----

    [Fact]
    public async Task SamplingIntervalChangesTakeEffectWithoutRestart()
    {
        using var sampler = new CountingSampler();
        using var monitor = new HardwareMonitorService(
            sampler, sampler, sampler,
            interval: TimeSpan.FromMilliseconds(100));

        Assert.Equal(TimeSpan.FromMilliseconds(100), monitor.Interval);
        Assert.Throws<ArgumentOutOfRangeException>(() => monitor.Interval = TimeSpan.FromMilliseconds(10));

        monitor.Start();
        try
        {
            await WaitUntilAsync(() => sampler.InventoryReads >= 2, TimeSpan.FromSeconds(10));

            // The change applies from the next tick; the service is never restarted.
            monitor.Interval = TimeSpan.FromSeconds(30);
            Assert.Equal(TimeSpan.FromSeconds(30), monitor.Interval);

            Assert.True(sampler.InventoryReads >= 2);
            Assert.True(sampler.GpuReads >= 2);
            Assert.True(sampler.HostReads >= 2);
        }
        finally
        {
            monitor.Stop();
        }
    }

    // ---- Suspension and resumption of optional sources ----

    [Fact]
    public async Task DisablingAllGpuMetricsStopsTheSharedSourceAndResumesWhenNeeded()
    {
        var settings = new MonitoringSettings();
        using var sampler = new CountingSampler();
        using var monitor = new HardwareMonitorService(
            sampler, sampler, sampler,
            interval: TimeSpan.FromMilliseconds(100),
            monitoringSettings: settings);

        Assert.True(settings.IsGpuSourceNeeded);
        monitor.Start();
        try
        {
            await WaitUntilAsync(() => sampler.GpuReads >= 2, TimeSpan.FromSeconds(10));
            var gpuReadsBefore = sampler.GpuReads;
            var inventoryReadsBefore = sampler.InventoryReads;

            // Disable every GPU metric: the shared GPU source stops.
            foreach (var metric in MonitoringSettings.GpuMetrics)
            {
                settings.SetState(metric, MonitoringMetricState.Disabled);
            }

            Assert.False(settings.IsGpuSourceNeeded);
            await WaitUntilAsync(() => sampler.HostReads >= 2, TimeSpan.FromSeconds(10));
            await Task.Delay(TimeSpan.FromMilliseconds(500));

            // No further GPU or discovery queries occur, while host reads
            // (needed for the still-enabled CPU/memory metrics) continue.
            Assert.Equal(gpuReadsBefore, sampler.GpuReads);
            Assert.Equal(inventoryReadsBefore, sampler.InventoryReads);
            Assert.True(sampler.HostReads >= 2);

            // Re-enabling one metric resumes the shared source immediately.
            settings.SetState(MonitoringMetric.GpuUtilization, MonitoringMetricState.Displayed);
            await WaitUntilAsync(() => sampler.GpuReads > gpuReadsBefore, TimeSpan.FromSeconds(10));
            Assert.True(settings.IsGpuSourceNeeded);
        }
        finally
        {
            monitor.Stop();
        }
    }

    [Fact]
    public void LegacyHiddenGpuMetricsStopTheSharedSource()
    {
        // Legacy Hidden settings (written by older versions) behave as off:
        // they never keep the shared GPU source alive on their own, and
        // switching one metric back on resumes it.
        var settings = new MonitoringSettings();
        foreach (var metric in MonitoringSettings.GpuMetrics)
        {
            settings.SetState(metric, MonitoringMetricState.Hidden);
        }

        Assert.False(settings.IsGpuSourceNeeded);

        settings.SetState(MonitoringMetric.GpuFan, MonitoringMetricState.Displayed);
        Assert.True(settings.IsGpuSourceNeeded);

        settings.SetState(MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);
        Assert.False(settings.IsGpuSourceNeeded);
    }

    [Fact]
    public async Task DisablingAllHostMetricsStopsHostReadsAndResumesWhenNeeded()
    {
        var settings = new MonitoringSettings();
        using var sampler = new CountingSampler();
        using var monitor = new HardwareMonitorService(
            sampler, sampler, sampler,
            interval: TimeSpan.FromMilliseconds(100),
            monitoringSettings: settings);

        monitor.Start();
        try
        {
            await WaitUntilAsync(() => sampler.HostReads >= 2, TimeSpan.FromSeconds(10));
            var hostReadsBefore = sampler.HostReads;

            settings.SetState(MonitoringMetric.CpuUtilization, MonitoringMetricState.Disabled);
            settings.SetState(MonitoringMetric.SystemMemory, MonitoringMetricState.Disabled);

            await Task.Delay(TimeSpan.FromMilliseconds(500));
            Assert.Equal(hostReadsBefore, sampler.HostReads);

            // One enabled metric is enough to resume the shared host reader,
            // which is never queried twice per tick.
            settings.SetState(MonitoringMetric.SystemMemory, MonitoringMetricState.Displayed);
            await WaitUntilAsync(() => sampler.HostReads > hostReadsBefore, TimeSpan.FromSeconds(10));
        }
        finally
        {
            monitor.Stop();
        }
    }

    [Fact]
    public async Task SharedGpuSourceStopsOnlyWhenNoMetricNeedsIt()
    {
        var settings = new MonitoringSettings();
        using var sampler = new CountingSampler();
        using var monitor = new HardwareMonitorService(
            sampler, sampler, sampler,
            interval: TimeSpan.FromMilliseconds(100),
            monitoringSettings: settings);

        // A per-GPU override alone can keep the shared source alive even when
        // every globally configured GPU metric is disabled.
        foreach (var metric in MonitoringSettings.GpuMetrics)
        {
            settings.SetState(metric, MonitoringMetricState.Disabled);
        }

        Assert.False(settings.IsGpuSourceNeeded);
        settings.SetGpuState("10de:2484", MonitoringMetric.GpuUtilization, MonitoringMetricState.Displayed);
        Assert.True(settings.IsGpuSourceNeeded);

        monitor.Start();
        try
        {
            await WaitUntilAsync(() => sampler.GpuReads >= 2, TimeSpan.FromSeconds(10));
        }
        finally
        {
            monitor.Stop();
        }
    }

    // ---- Telemetry gating and essential supervision ----

    [Fact]
    public async Task TelemetryParsingIsSuspendedWhenEveryTelemetryMetricIsDisabled()
    {
        var settings = new MonitoringSettings();
        foreach (var metric in MonitoringSettings.TelemetryMetrics)
        {
            settings.SetState(metric, MonitoringMetricState.Disabled);
        }

        Assert.False(settings.IsAnyTelemetryCollecting);

        var runner = new SimulatedProcessRunner();
        var probe = new ManualReadinessProbe();
        using var controller = CreateController(new InferenceServerSettings { Monitoring = settings }, runner, probe);
        using var countingSource = new CountingTelemetrySource();
        using var coordinator = new ServerTelemetryCoordinator(controller, countingSource, settings);

        var logs = new List<ServerLogLine>();
        controller.LogLineReceived += line => { lock (logs) { logs.Add(line); } };

        probe.IsReady = true;
        await controller.StartAsync();
        Assert.Equal(ServerState.Running, controller.State);

        // No telemetry metric is enabled: parsing is skipped entirely...
        Assert.Equal(0, countingSource.ProcessLineCount);

        // ...but the controller still drains the output streams: log lines keep
        // flowing to controller-level subscribers.
        var process = runner.LaunchedProcesses[0];
        process.WriteOutput("some server output line");
        await WaitUntilAsync(() => Count(logs) > 0, TimeSpan.FromSeconds(10));
        Assert.True(Count(logs) > 0);

        // Re-enabling one telemetry metric resumes parsing on the next line.
        settings.SetState(MonitoringMetric.GenerationThroughput, MonitoringMetricState.Displayed);
        process.WriteOutput("another server output line");
        await WaitUntilAsync(() => countingSource.ProcessLineCount > 0, TimeSpan.FromSeconds(10));
        Assert.True(countingSource.ProcessLineCount > 0);

        await controller.StopAsync();
        Assert.Equal(ServerState.Stopped, controller.State);
    }

    [Fact]
    public async Task LiveLogViewerToggleControlsLogCollection()
    {
        var settings = new MonitoringSettings();
        var runner = new SimulatedProcessRunner();
        var probe = new ManualReadinessProbe();
        using var controller = CreateController(new InferenceServerSettings(), runner, probe);
        var logsViewModel = new LogsViewModel(controller, static action => action(), settings);

        settings.EnableLiveLogViewer = false;
        probe.IsReady = true;
        await controller.StartAsync();

        var process = runner.LaunchedProcesses[0];
        process.WriteOutput("hidden line");
        await Task.Delay(150);
        Assert.Empty(logsViewModel.Lines);

        settings.EnableLiveLogViewer = true;
        process.WriteOutput("visible line");
        await WaitUntilAsync(() => logsViewModel.Lines.Count > 0, TimeSpan.FromSeconds(10));
        Assert.Contains(logsViewModel.Lines, line => line.Text.Contains("visible line", StringComparison.Ordinal));

        await controller.StopAsync();
    }

    [Fact]
    public async Task EssentialProcessSupervisionIsUnaffectedWhenMonitoringIsDisabled()
    {
        var settings = new MonitoringSettings();
        settings.ApplyMode(MonitoringMode.Performance);

        var runner = new SimulatedProcessRunner();
        var probe = new ManualReadinessProbe();
        using var controller = CreateController(new InferenceServerSettings { Monitoring = settings }, runner, probe);
        var states = new List<ServerState>();
        controller.StateChanged += state => { lock (states) { states.Add(state); } };

        probe.IsReady = true;
        await controller.StartAsync();
        Assert.Equal(ServerState.Running, controller.State);
        Assert.True(controller.HasManagedProcess);

        await controller.StopAsync();
        Assert.Equal(ServerState.Stopped, controller.State);
        Assert.False(controller.HasManagedProcess);

        // Lifecycle supervision still works even though optional monitoring is
        // suspended: state changes were raised and the process exited.
        Assert.Contains(ServerState.Running, states);
        Assert.Contains(ServerState.Stopped, states);
        Assert.True(runner.LaunchedProcesses[0].HasExited);
    }

    // ---- Helpers and fakes ----

    private static InferenceServerController CreateController(
        InferenceServerSettings settings,
        SimulatedProcessRunner runner,
        ManualReadinessProbe probe) => new(
        settings,
        runner,
        probe,
        externalScanner: NoExternalProcessScanner.Instance,
        checkPortAvailability: false,
        fileExists: _ => true,
        readinessTimeout: TimeSpan.FromSeconds(5),
        readinessPollInterval: TimeSpan.FromMilliseconds(5),
        stopGracePeriod: TimeSpan.FromMilliseconds(50));

    private static int Count<T>(List<T> list)
    {
        lock (list)
        {
            return list.Count;
        }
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

    /// <summary>Counts every query against each of the three hardware sources.</summary>
    private sealed class CountingSampler : IHardwareInventoryProvider, IGpuMetricsReader, IHostResourceReader, IDisposable
    {
        private int _inventoryReads;
        private int _gpuReads;
        private int _hostReads;
        private int _cpuTicks;

        public int InventoryReads => Volatile.Read(ref _inventoryReads);
        public int GpuReads => Volatile.Read(ref _gpuReads);
        public int HostReads => Volatile.Read(ref _hostReads);

        public Task<HostInventory> GetInventoryAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _inventoryReads);
            return Task.FromResult(new HostInventory
            {
                Hostname = "fake-host",
                Gpus = Array.Empty<GpuInventoryInfo>(),
            });
        }

        public Task<IReadOnlyList<GpuLiveSample>> ReadGpuSamplesAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _gpuReads);
            return Task.FromResult<IReadOnlyList<GpuLiveSample>>(Array.Empty<GpuLiveSample>());
        }

        public HostResourceSample Read()
        {
            Interlocked.Increment(ref _hostReads);
            var ticks = Interlocked.Increment(ref _cpuTicks) * 100;
            return new HostResourceSample(
                new CpuTimeSnapshot(ticks, ticks * 2),
                new MemoryUsage(TotalBytes: 8L * 1024 * 1024 * 1024, UsedBytes: 2L * 1024 * 1024 * 1024));
        }

        public void Dispose()
        {
        }
    }

    private sealed class CountingTelemetrySource : IServerTelemetrySource
    {
        private int _processLineCount;

        public int ProcessLineCount => Volatile.Read(ref _processLineCount);

        public InferenceTelemetrySnapshot Latest => InferenceTelemetrySnapshot.Empty;

        public event Action<InferenceTelemetrySnapshot>? TelemetryUpdated
        {
            add { }
            remove { }
        }

        public void ProcessLine(ServerLogStream stream, string text) => Interlocked.Increment(ref _processLineCount);

        public void BeginInstance()
        {
        }

        public void EndInstance()
        {
        }

        public void ResetStatistics()
        {
        }

        public void Dispose()
        {
        }
    }
}