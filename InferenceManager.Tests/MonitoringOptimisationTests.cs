using System.Diagnostics;
using InferenceManager.Core;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Regression tests for hardware monitoring optimisation: static inventory
/// caching with expiration, manual refresh and configurable intervals; unique
/// GPU identification for physically identical cards; safe migration of legacy
/// per-GPU preferences; and the Minimal monitoring mode, which suspends every
/// optional source while essential process supervision continues.
/// </summary>
public sealed class MonitoringOptimisationTests
{
    // ---- Hardware inventory caching ----

    [Fact]
    public async Task InventoryIsServedFromCacheWithinTheRefreshInterval()
    {
        var inner = new CountingInventoryProvider();
        using var cache = new CachingHardwareInventoryProvider(inner, TimeSpan.FromMinutes(10));

        for (var i = 0; i < 5; i++)
        {
            var inventory = await cache.GetInventoryAsync(CancellationToken.None);
            Assert.Equal("fake-host", inventory.Hostname);
        }

        Assert.Equal(1, inner.Reads);
        Assert.Equal(1, cache.DiscoveryCount);
        Assert.NotNull(cache.CachedInventory);
    }

    [Fact]
    public async Task InventoryCacheExpiresAfterTheRefreshInterval()
    {
        var inner = new CountingInventoryProvider();
        using var cache = new CachingHardwareInventoryProvider(inner, TimeSpan.FromMilliseconds(200));

        await cache.GetInventoryAsync(CancellationToken.None);
        Assert.Equal(1, inner.Reads);

        // Still cached inside the interval.
        await cache.GetInventoryAsync(CancellationToken.None);
        Assert.Equal(1, inner.Reads);

        await Task.Delay(TimeSpan.FromMilliseconds(400));
        await cache.GetInventoryAsync(CancellationToken.None);
        Assert.Equal(2, inner.Reads);
    }

    [Fact]
    public async Task ManualRefreshForcesRediscoveryRegardlessOfExpiry()
    {
        var inner = new CountingInventoryProvider();
        using var cache = new CachingHardwareInventoryProvider(inner, TimeSpan.FromMinutes(10));

        await cache.GetInventoryAsync(CancellationToken.None);
        await cache.GetInventoryAsync(CancellationToken.None);
        Assert.Equal(1, inner.Reads);

        // Manual refresh option: an explicit refresh always rediscovers.
        await cache.RefreshAsync(CancellationToken.None);
        Assert.Equal(2, inner.Reads);

        // Invalidating the cache also forces the next access to rediscover.
        cache.Invalidate();
        Assert.Null(cache.CachedInventory);
        await cache.GetInventoryAsync(CancellationToken.None);
        Assert.Equal(3, inner.Reads);
    }

    [Fact]
    public void InventoryRefreshIntervalIsConfigurableAndClamped()
    {
        var inner = new CountingInventoryProvider();
        using var cache = new CachingHardwareInventoryProvider(inner);

        Assert.Equal(CachingHardwareInventoryProvider.DefaultRefreshInterval, cache.RefreshInterval);
        Assert.Equal(TimeSpan.FromSeconds(60), cache.RefreshInterval);

        cache.RefreshInterval = TimeSpan.FromSeconds(5);
        Assert.Equal(TimeSpan.FromSeconds(5), cache.RefreshInterval);

        cache.RefreshInterval = TimeSpan.FromSeconds(60);
        Assert.Throws<ArgumentOutOfRangeException>(() => cache.RefreshInterval = CachingHardwareInventoryProvider.MinimumRefreshInterval - TimeSpan.FromTicks(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CachingHardwareInventoryProvider(inner, TimeSpan.Zero));
    }

    [Fact]
    public async Task LiveSamplingDoesNotRepeatHardwareInventoryDiscoveryEveryTick()
    {
        var settings = new MonitoringSettings();
        var inventory = new CountingInventoryProvider();
        using var gpuReader = new CountingGpuReader();
        using var hostReader = new CountingHostReader();

        // The caching provider sits between the sampler and real discovery:
        // discovery happens once, live GPU telemetry keeps being sampled.
        using var cache = new CachingHardwareInventoryProvider(inventory, CachingHardwareInventoryProvider.DefaultRefreshInterval);
        using var monitor = new HardwareMonitorService(
            cache, gpuReader, hostReader,
            interval: TimeSpan.FromMilliseconds(100),
            monitoringSettings: settings);

        monitor.Start();
        try
        {
            await WaitUntilAsync(() => gpuReader.Reads >= 3, TimeSpan.FromSeconds(10));
            await Task.Delay(TimeSpan.FromMilliseconds(300));

            // Dynamic GPU telemetry is queried once per sampling cycle...
            Assert.True(gpuReader.Reads >= 3);
            // ...but static hardware inventory discovery never repeats.
            Assert.Equal(1, inventory.Reads);
        }
        finally
        {
            monitor.Stop();
        }
    }

    [Fact]
    public async Task MinimalModeSamplingSkipsAllHardwareQueries()
    {
        var settings = new MonitoringSettings();
        settings.ApplyMode(MonitoringMode.Minimal);

        var inventory = new CountingInventoryProvider();
        using var gpuReader = new CountingGpuReader();
        using var hostReader = new CountingHostReader();

        using var monitor = new HardwareMonitorService(
            inventory, gpuReader, hostReader,
            interval: TimeSpan.FromMilliseconds(100),
            monitoringSettings: settings);

        var snapshots = 0;
        monitor.Sampled += _ => Interlocked.Increment(ref snapshots);

        monitor.Start();
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        monitor.Stop();

        // Minimal mode suspends every hardware data source: no inventory
        // discovery, no GPU telemetry query and no host resource read.
        Assert.Equal(0, inventory.Reads);
        Assert.Equal(0, gpuReader.Reads);
        Assert.Equal(0, hostReader.Reads);
        Assert.True(Volatile.Read(ref snapshots) > 0, "the sampling loop still runs without querying any source");
    }

    // ---- GPU identification of identical cards ----

    [Fact]
    public void TwoIdenticalGpuModelsReceiveIndependentPreferencesViaUuids()
    {
        // nvidia-smi inventory layout: index,uuid,name,pci.bus_id,memory.total
        const string csv =
            "0, GPU-1111aaaa-0000-0000-0000-000000000001, NVIDIA GeForce RTX 4070, 0000:01:00.0, 12288\n" +
            "1, GPU-2222bbbb-0000-0000-0000-000000000002, NVIDIA GeForce RTX 4070, 0000:02:00.0, 12288\n";

        var gpus = HardwareParsers.ParseGpuInventory(csv);

        Assert.Equal(2, gpus.Count);
        Assert.Equal(gpus[0].Name, gpus[1].Name); // identical marketing names...
        Assert.NotEqual(gpus[0].Uuid, gpus[1].Uuid); // ...but unique UUIDs.

        var key0 = MonitoringSettings.StableKey(gpus[0].Uuid, gpus[0].DeviceId, gpus[0].Index);
        var key1 = MonitoringSettings.StableKey(gpus[1].Uuid, gpus[1].DeviceId, gpus[1].Index);
        Assert.NotEqual(key0, key1);
        Assert.Equal("GPU-1111aaaa-0000-0000-0000-000000000001", key0);

        // The UUID is the preferred identifier and falls back correctly.
        Assert.Equal("GPU-x", MonitoringSettings.StableKey("GPU-x", "0000:01:00.0", 0));
        Assert.Equal("0000:01:00.0", MonitoringSettings.StableKey(null, "0000:01:00.0", 0));
        Assert.Equal("index:2", MonitoringSettings.StableKey((string?)null, (string?)null, 2));

        var settings = new MonitoringSettings();
        settings.SetGpuState(key0, MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);

        // Each identical card keeps its own preference.
        Assert.Equal(MonitoringMetricState.Disabled, settings.GetGpuState(key0, MonitoringMetric.GpuFan));
        Assert.Equal(MonitoringMetricState.Displayed, settings.GetGpuState(key1, MonitoringMetric.GpuFan));
    }

    [Fact]
    public void ParseGpuInventoryAcceptsLegacyFourColumnLayout()
    {
        // Rows written before the UUID column existed still parse positionally.
        const string csv = "0, NVIDIA GeForce RTX 4070, 0000:01:00.0, 12288\n";

        var gpus = HardwareParsers.ParseGpuInventory(csv);

        Assert.Single(gpus);
        Assert.Null(gpus[0].Uuid);
        Assert.Equal("0000:01:00.0", gpus[0].DeviceId);
        Assert.Equal(12288L * 1024 * 1024, gpus[0].DedicatedMemoryBytes);
    }

    // ---- Safe migration of existing GPU preferences ----

    [Fact]
    public void MigrationMovesUnambiguousLegacyKeysAndPreservesAmbiguousOnes()
    {
        var discovered = HardwareParsers.ParseGpuInventory(
            "0, GPU-unique-0, NVIDIA GeForce RTX 4070, 0000:01:00.0, 12288\n" +
            "1, GPU-unique-1, NVIDIA GeForce RTX 4070, 0000:02:00.0, 12288\n");

        var settings = new MonitoringSettings();
        settings.SetGpuState("index:0", MonitoringMetric.GpuFan, MonitoringMetricState.Disabled);
        settings.SetGpuState("0000:01:00.0", MonitoringMetric.GpuPower, MonitoringMetricState.Hidden);
        // A device-type style key could belong to either identical card: never guess.
        settings.SetGpuState("10de:2786", MonitoringMetric.GpuTemperature, MonitoringMetricState.Hidden);

        var migrated = settings.MigrateGpuPreferences(discovered);

        // The index key and the PCI bus key resolved to exactly one card each.
        Assert.Equal(2, migrated);
        Assert.False(settings.GpuMetricPreferences.ContainsKey("index:0"));
        Assert.False(settings.GpuMetricPreferences.ContainsKey("0000:01:00.0"));
        Assert.Equal(MonitoringMetricState.Disabled, settings.GetGpuState("GPU-unique-0", MonitoringMetric.GpuFan));
        // Legacy Hidden states read as off; migration preserves the entry.
        Assert.Equal(MonitoringMetricState.Disabled, settings.GetGpuState("GPU-unique-0", MonitoringMetric.GpuPower));

        // The ambiguous device-type key is preserved untouched, never assigned
        // to the wrong card.
        Assert.Equal(MonitoringMetricState.Disabled, settings.GetGpuState("10de:2786", MonitoringMetric.GpuTemperature));
        Assert.True(settings.GpuMetricPreferences.ContainsKey("10de:2786"));

        // Migration is idempotent.
        Assert.Equal(0, settings.MigrateGpuPreferences(discovered));
    }

    // ---- Minimal monitoring mode ----

    [Fact]
    public void MinimalModeDisablesAllOptionalMonitoringWithoutRestart()
    {
        var settings = new MonitoringSettings();

        settings.ApplyMode(MonitoringMode.Minimal);

        Assert.Equal(MonitoringMode.Minimal, settings.Mode);
        Assert.False(settings.EnableLiveLogViewer);
        Assert.False(settings.IsGpuSourceNeeded);
        Assert.False(settings.IsAnyTelemetryCollecting);
        foreach (var metric in MonitoringSettings.AllMetrics)
        {
            Assert.Equal(MonitoringMetricState.Disabled, settings.GetState(metric));
            Assert.False(settings.IsCollecting(metric));
        }

        // Changing modes never restarts anything: switching back to Standard
        // restores full monitoring immediately on the same objects.
        settings.ApplyMode(MonitoringMode.Standard);

        Assert.Equal(MonitoringMode.Standard, settings.Mode);
        Assert.True(settings.EnableLiveLogViewer);
        Assert.True(settings.IsGpuSourceNeeded);
        Assert.True(settings.IsAnyTelemetryCollecting);
        foreach (var metric in MonitoringSettings.AllMetrics)
        {
            Assert.True(settings.IsCollecting(metric));
        }
    }

    [Fact]
    public async Task MinimalModeSuspendsTelemetryParsingWhileSupervisionContinues()
    {
        var settings = new MonitoringSettings();
        settings.ApplyMode(MonitoringMode.Minimal);

        var runner = new SimulatedProcessRunner();
        var probe = new ManualReadinessProbe();
        using var controller = new InferenceServerController(
            new InferenceServerSettings { Monitoring = settings },
            runner,
            probe,
            externalScanner: NoExternalProcessScanner.Instance,
            checkPortAvailability: false,
            fileExists: _ => true,
            readinessTimeout: TimeSpan.FromSeconds(5),
            readinessPollInterval: TimeSpan.FromMilliseconds(5),
            stopGracePeriod: TimeSpan.FromMilliseconds(50));

        var countingSource = new CountingTelemetrySource();
        using var coordinator = new ServerTelemetryCoordinator(controller, countingSource, settings);

        var logs = new List<ServerLogLine>();
        controller.LogLineReceived += line => { lock (logs) { logs.Add(line); } };

        probe.IsReady = true;
        await controller.StartAsync();
        Assert.Equal(ServerState.Running, controller.State);
        Assert.True(controller.HasManagedProcess);

        // Optional inference telemetry parsing is suspended...
        var process = runner.LaunchedProcesses[0];
        process.WriteOutput("server output while minimal");
        await Task.Delay(200);
        Assert.Equal(0, countingSource.ProcessLineCount);

        // ...but output stream draining and supervision continue: controller
        // subscribers still receive the lines and the process still exits.
        await WaitUntilAsync(() => { lock (logs) { return logs.Count > 0; } }, TimeSpan.FromSeconds(10));
        await controller.StopAsync();
        Assert.Equal(ServerState.Stopped, controller.State);
        Assert.True(process.HasExited);
    }

    // ---- Helpers and fakes ----

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = Stopwatch.StartNew();
        while (!condition() && deadline.Elapsed < timeout)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "Condition was not met within the timeout.");
    }

    private sealed class CountingInventoryProvider : IHardwareInventoryProvider, IDisposable
    {
        private int _reads;

        public int Reads => Volatile.Read(ref _reads);

        public Task<HostInventory> GetInventoryAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _reads);
            return Task.FromResult(new HostInventory
            {
                Hostname = "fake-host",
                Gpus = Array.Empty<GpuInventoryInfo>(),
            });
        }

        public void Dispose()
        {
        }
    }

    private sealed class CountingGpuReader : IGpuMetricsReader, IDisposable
    {
        private int _reads;

        public int Reads => Volatile.Read(ref _reads);

        public Task<IReadOnlyList<GpuLiveSample>> ReadGpuSamplesAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _reads);
            return Task.FromResult<IReadOnlyList<GpuLiveSample>>(Array.Empty<GpuLiveSample>());
        }

        public void Dispose()
        {
        }
    }

    private sealed class CountingHostReader : IHostResourceReader, IDisposable
    {
        private int _reads;
        private long _ticks;

        public int Reads => Volatile.Read(ref _reads);

        public HostResourceSample Read()
        {
            Interlocked.Increment(ref _reads);
            var ticks = Interlocked.Increment(ref _ticks) * 100;
            return new HostResourceSample(new CpuTimeSnapshot(ticks, ticks * 2), new MemoryUsage(8L << 30, 2L << 30));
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