namespace InferenceManager.Core;

/// <summary>
/// Periodically samples real host hardware (CPU utilisation, system memory and
/// per-GPU metrics) on a configurable interval, defaulting to two seconds.
/// Sampling runs entirely on background threads and is completely independent
/// of the inference server lifecycle: monitoring continues whether no server,
/// a simulated server or a real server is running. Failed reads never fabricate
/// measurements — they are reported through <see cref="HardwareSnapshot.LastError"/>
/// and the affected metrics stay null.
/// </summary>
public sealed class HardwareMonitorService : IDisposable
{
    /// <summary>Default polling interval, per the specification's initial requirement.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan MinimumInterval = TimeSpan.FromMilliseconds(100);

    private readonly IHardwareInventoryProvider _inventoryProvider;
    private readonly IGpuMetricsReader _gpuMetricsReader;
    private readonly IHostResourceReader _hostResourceReader;
    private readonly CpuUtilizationTracker _cpuTracker = new();
    private readonly object _gate = new();

    private CancellationTokenSource? _loopCts;
    private HostInventory? _lastInventory;
    private HardwareSnapshot? _latest;
    private int _disposed;
    private long _intervalTicks;

    public HardwareMonitorService(
        IHardwareInventoryProvider inventoryProvider,
        IGpuMetricsReader gpuMetricsReader,
        IHostResourceReader hostResourceReader,
        TimeSpan? interval = null,
        MonitoringSettings? monitoringSettings = null)
    {
        _inventoryProvider = inventoryProvider ?? throw new ArgumentNullException(nameof(inventoryProvider));
        _gpuMetricsReader = gpuMetricsReader ?? throw new ArgumentNullException(nameof(gpuMetricsReader));
        _hostResourceReader = hostResourceReader ?? throw new ArgumentNullException(nameof(hostResourceReader));
        _monitoringSettings = monitoringSettings;

        var resolved = interval ?? DefaultInterval;
        if (resolved < MinimumInterval)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), $"Monitoring interval must be at least {MinimumInterval.TotalMilliseconds:N0} ms.");
        }

        _intervalTicks = resolved.Ticks;
    }

    /// <summary>
    /// Polling interval between samples. Changing it takes effect from the next
    /// sampling tick without restarting the service.
    /// </summary>
    public TimeSpan Interval
    {
        get => TimeSpan.FromTicks(Volatile.Read(ref _intervalTicks));
        set
        {
            if (value < MinimumInterval)
            {
                throw new ArgumentOutOfRangeException(nameof(value), $"Monitoring interval must be at least {MinimumInterval.TotalMilliseconds:N0} ms.");
            }

            Volatile.Write(ref _intervalTicks, value.Ticks);
        }
    }

    /// <summary>User monitoring preferences controlling which sources are sampled.</summary>
    private readonly MonitoringSettings? _monitoringSettings;

    /// <summary>The most recent snapshot, or null before the first successful tick.</summary>
    public HardwareSnapshot? Latest
    {
        get
        {
            lock (_gate)
            {
                return _latest;
            }
        }
    }

    /// <summary>Raised after every completed sample. Handlers run on a background thread.</summary>
    public event Action<HardwareSnapshot>? Sampled;

    /// <summary>Begins sampling. Calling this more than once has no effect.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        lock (_gate)
        {
            if (_loopCts is not null)
            {
                return;
            }

            var cts = new CancellationTokenSource();
            _loopCts = cts;
            _ = Task.Run(() => RunLoopAsync(cts.Token), CancellationToken.None);
        }
    }

    /// <summary>Stops sampling. The most recent snapshot remains available.</summary>
    public void Stop()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _loopCts;
            _loopCts = null;
        }

        cts?.Cancel();
        cts?.Dispose();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Stop();
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            HardwareSnapshot snapshot;
            try
            {
                snapshot = await SampleOnceAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception e)
            {
                // Defensive: SampleOnceAsync already isolates per-source failures.
                snapshot = BuildSnapshot(error: e.Message);
            }

            lock (_gate)
            {
                _latest = snapshot;
            }

            try
            {
                Sampled?.Invoke(snapshot);
            }
            catch
            {
                // A faulty UI handler must never stop hardware monitoring.
            }

            try
            {
                await Task.Delay(Interval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task<HardwareSnapshot> SampleOnceAsync(CancellationToken cancellationToken)
    {
        var errors = new List<string>();

        // Only query sources that at least one enabled metric needs; a source is
        // never queried twice per tick and never queried when all of its metrics
        // are disabled. Null monitoring settings mean "collect everything".
        var needsInventory = _monitoringSettings is null || _monitoringSettings.IsGpuSourceNeeded;
        var needsHostResources = _monitoringSettings is null
            || _monitoringSettings.IsCollecting(MonitoringMetric.CpuUtilization)
            || _monitoringSettings.IsCollecting(MonitoringMetric.SystemMemory);

        // Discovery is cheap relative to the interval and keeps GPU identity fresh
        // even if devices change; failures keep the last known inventory.
        if (needsInventory)
        {
            try
            {
                var inventory = await _inventoryProvider.GetInventoryAsync(cancellationToken).ConfigureAwait(false);
                lock (_gate)
                {
                    _lastInventory = inventory;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                errors.Add($"hardware discovery: {e.Message}");
            }
        }

        IReadOnlyList<GpuLiveSample> samples = Array.Empty<GpuLiveSample>();
        if (needsInventory)
        {
            try
            {
                samples = await _gpuMetricsReader.ReadGpuSamplesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                errors.Add($"GPU metrics: {e.Message}");
            }
        }

        CpuTimeSnapshot? cpuTimes = null;
        MemoryUsage? memory = null;
        if (needsHostResources)
        {
            try
            {
                var host = _hostResourceReader.Read();
                cpuTimes = host.CpuTimes;
                memory = host.Memory;
            }
            catch (Exception e)
            {
                errors.Add($"host resources: {e.Message}");
            }
        }

        return BuildSnapshot(
            samples: samples,
            cpuUtilizationPercent: _cpuTracker.Update(cpuTimes),
            memory: memory,
            error: errors.Count > 0 ? string.Join("; ", errors) : null);
    }

    private HardwareSnapshot BuildSnapshot(
        IReadOnlyList<GpuLiveSample>? samples = null,
        double? cpuUtilizationPercent = null,
        MemoryUsage? memory = null,
        string? error = null)
    {
        HostInventory? inventory;
        lock (_gate)
        {
            inventory = _lastInventory;
        }

        return new HardwareSnapshot
        {
            Inventory = inventory,
            Gpus = samples ?? Array.Empty<GpuLiveSample>(),
            CpuUtilizationPercent = cpuUtilizationPercent,
            SystemMemoryTotalBytes = memory?.TotalBytes,
            SystemMemoryUsedBytes = memory?.UsedBytes,
            LastError = error,
        };
    }
}