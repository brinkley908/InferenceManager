namespace InferenceManager.Core;

/// <summary>
/// Caches static hardware discovery (hostname, operating system, CPU model,
/// memory totals, GPU identity and driver information) so live sampling never
/// repeats inventory discovery on every tick. The cached inventory is refreshed
/// lazily when it expires — every 60 seconds by default, configurable through
/// <see cref="RefreshInterval"/> — and can be refreshed on demand through
/// <see cref="RefreshAsync"/> or invalidated through <see cref="Invalidate"/>.
/// Only dynamic measurements (GPU live samples, CPU ticks, memory usage) are
/// read per sampling cycle; this class never caches a live measurement.
/// </summary>
public sealed class CachingHardwareInventoryProvider : IHardwareInventoryProvider, IDisposable
{
    /// <summary>Default inventory refresh interval: 60 seconds.</summary>
    public static readonly TimeSpan DefaultRefreshInterval = TimeSpan.FromSeconds(60);

    /// <summary>Smallest permitted refresh interval.</summary>
    public static readonly TimeSpan MinimumRefreshInterval = TimeSpan.FromMilliseconds(100);

    private readonly IHardwareInventoryProvider _inner;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private long _refreshIntervalTicks;

    // Monotonic (Environment.TickCount64) expiry stamp: the cached inventory
    // is stale once the clock reaches this value. 0 means "never discovered".
    private long _expiresAtTick;
    private HostInventory? _cached;
    private long _discoveryCount;

    public CachingHardwareInventoryProvider(IHardwareInventoryProvider inner, TimeSpan? refreshInterval = null)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));

        var resolved = refreshInterval ?? DefaultRefreshInterval;
        if (resolved < MinimumRefreshInterval)
        {
            throw new ArgumentOutOfRangeException(nameof(refreshInterval), $"Inventory refresh interval must be at least {MinimumRefreshInterval.TotalMilliseconds:N0} ms.");
        }

        _refreshIntervalTicks = resolved.Ticks;
    }

    /// <summary>
    /// How long a discovered inventory stays valid. Changing it takes effect on
    /// the next refresh; it never restarts any monitoring loop.
    /// </summary>
    public TimeSpan RefreshInterval
    {
        get => TimeSpan.FromTicks(Volatile.Read(ref _refreshIntervalTicks));
        set
        {
            if (value < MinimumRefreshInterval)
            {
                throw new ArgumentOutOfRangeException(nameof(value), $"Inventory refresh interval must be at least {MinimumRefreshInterval.TotalMilliseconds:N0} ms.");
            }

            Volatile.Write(ref _refreshIntervalTicks, value.Ticks);
        }
    }

    /// <summary>Number of real hardware inventory discoveries performed so far.</summary>
    public long DiscoveryCount => Interlocked.Read(ref _discoveryCount);

    /// <summary>
    /// The most recently discovered inventory without triggering a discovery:
    /// null before the first successful one.
    /// </summary>
    public HostInventory? CachedInventory
    {
        get
        {
            _refreshGate.Wait();
            try
            {
                return _cached;
            }
            finally
            {
                _refreshGate.Release();
            }
        }
    }

    /// <summary>
    /// Returns the cached inventory while it is fresh, otherwise performs (at
    /// most one) discovery. Concurrent callers coalesce into a single refresh.
    /// </summary>
    public async Task<HostInventory> GetInventoryAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        _refreshGate.Wait();
        try
        {
            if (!IsStale())
            {
                return _cached ?? HostInventory.Empty;
            }
        }
        finally
        {
            _refreshGate.Release();
        }

        return await RefreshCoreAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Manual refresh option: forces a fresh discovery regardless of expiry.</summary>
    public Task<HostInventory> RefreshAsync(CancellationToken cancellationToken = default)
        => RefreshCoreAsync(cancellationToken, force: true);

    /// <summary>Discards the cached inventory so the next access redisovers it.</summary>
    public void Invalidate()
    {
        _refreshGate.Wait();
        try
        {
            _cached = null;
            _expiresAtTick = 0;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task<HostInventory> RefreshCoreAsync(CancellationToken cancellationToken, bool force = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Another caller may have completed the discovery while we waited.
            // A manual refresh (force) always performs a real discovery.
            if (!force && !IsStale())
            {
                return _cached ?? HostInventory.Empty;
            }

            var inventory = await _inner.GetInventoryAsync(cancellationToken).ConfigureAwait(false);

            _cached = inventory;
            _expiresAtTick = Environment.TickCount64 + Volatile.Read(ref _refreshIntervalTicks) / TimeSpan.TicksPerMillisecond;
            Interlocked.Increment(ref _discoveryCount);
            return inventory;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private bool IsStale() =>
        _cached is null || Environment.TickCount64 >= _expiresAtTick;

    public void Dispose() => _refreshGate.Dispose();
}