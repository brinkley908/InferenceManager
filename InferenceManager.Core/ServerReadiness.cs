using System.Net;
using System.Net.Sockets;

namespace InferenceManager.Core;

/// <summary>Determines whether the managed server's API has become ready to serve requests.</summary>
public interface IServerReadinessProbe
{
    /// <summary>Returns true when the server API is ready. Must not throw.</summary>
    System.Threading.Tasks.Task<bool> IsReadyAsync(System.Threading.CancellationToken cancellationToken);
}

/// <summary>
/// Probes a real HTTP endpoint (typically the llama.cpp /health route). Any
/// HTTP response counts as readiness; connection failures do not.
/// </summary>
public sealed class HttpServerReadinessProbe : IServerReadinessProbe
{
    private readonly InferenceServerSettings _settings;
    private readonly System.Net.Http.HttpClient _httpClient;

    public HttpServerReadinessProbe(InferenceServerSettings settings, System.Net.Http.HttpClient? httpClient = null)
    {
        _settings = settings;
        _httpClient = httpClient ?? new System.Net.Http.HttpClient { Timeout = System.TimeSpan.FromSeconds(2) };
    }

    public async System.Threading.Tasks.Task<bool> IsReadyAsync(System.Threading.CancellationToken cancellationToken)
    {
        try
        {
            var uri = new System.Uri(LaunchCommandBuilder.BuildHealthEndpoint(_settings));
            using var response = await _httpClient.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or System.OperationCanceledException)
        {
            return false;
        }
    }
}

/// <summary>
/// Readiness probe used for simulated operation: reports ready once the
/// configured startup delay has elapsed since the first check.
/// </summary>
public sealed class DelayedReadinessProbe : IServerReadinessProbe
{
    private readonly System.TimeSpan _delay;
    private System.DateTime _startTimeUtc;

    public DelayedReadinessProbe(System.TimeSpan delay) => _delay = delay;

    public System.Threading.Tasks.Task<bool> IsReadyAsync(System.Threading.CancellationToken cancellationToken)
    {
        if (_startTimeUtc == default)
        {
            _startTimeUtc = System.DateTime.UtcNow;
        }

        return System.Threading.Tasks.Task.FromResult(System.DateTime.UtcNow - _startTimeUtc >= _delay);
    }
}

/// <summary>
/// Readiness probe controlled explicitly by the caller. Used by automated
/// tests to deterministically drive startup timing.
/// </summary>
public sealed class ManualReadinessProbe : IServerReadinessProbe
{
    public volatile bool IsReady;

    public System.Threading.Tasks.Task<bool> IsReadyAsync(System.Threading.CancellationToken cancellationToken) =>
        System.Threading.Tasks.Task.FromResult(IsReady);
}

/// <summary>Checks whether a local TCP port can be bound.</summary>
public interface IPortAvailabilityChecker
{
    /// <summary>True when the configured API port is free for use.</summary>
    bool IsPortAvailable(string host, int port);
}

/// <summary>
/// Port availability check based on a short TCP bind test. Works on any
/// platform without privileges for ports above 1024.
/// </summary>
public sealed class TcpPortAvailabilityChecker : IPortAvailabilityChecker
{
    public static readonly TcpPortAvailabilityChecker Instance = new();

    public bool IsPortAvailable(string host, int port)
    {
        if (port is < 1 or > 65535)
        {
            return false;
        }

        var address = IPAddress.Any;
        if (IPAddress.TryParse(host, out var parsed))
        {
            address = parsed;
        }

        try
        {
            var listener = new TcpListener(address, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
    }
}