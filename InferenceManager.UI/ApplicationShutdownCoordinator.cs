using System;
using System.Threading.Tasks;
using InferenceManager.Core;

namespace InferenceManager.UI;

/// <summary>
/// Orchestrates application shutdown so the managed inference process is never
/// orphaned. The first <see cref="ShutdownAsync"/> call performs the graceful
/// asynchronous stop (including the timeout and forced-termination fallback of
/// the process termination mechanism) and then disposes the lifecycle-bound
/// services; every subsequent call is a no-op that returns the same task.
/// Contains no GUI types so the behaviour is fully testable.
/// </summary>
public sealed class ApplicationShutdownCoordinator
{
    private readonly InferenceServerController _controller;
    private readonly IDisposable[] _services;
    private Task? _shutdownTask;

    public ApplicationShutdownCoordinator(InferenceServerController controller, params IDisposable[] services)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _services = services ?? Array.Empty<IDisposable>();
    }

    /// <summary>True once a shutdown operation has begun.</summary>
    public bool IsShutdownRequested => _controller.IsShutdownRequested;

    /// <summary>
    /// True when closing the application while a managed inference server is
    /// running or starting would orphan the process, so the user must first
    /// confirm.
    /// </summary>
    public bool RequiresShutdownConfirmation =>
        _controller.State is ServerState.Starting or ServerState.Running || _controller.HasManagedProcess;

    /// <summary>
    /// Performs the shutdown exactly once: stops the managed process gracefully,
    /// then releases telemetry subscriptions, monitoring services and all other
    /// cancellation resources.
    /// </summary>
    public Task ShutdownAsync() => _shutdownTask ??= ShutdownCoreAsync();

    private async Task ShutdownCoreAsync()
    {
        try
        {
            await _controller.ShutdownAsync().ConfigureAwait(false);
        }
        finally
        {
            foreach (var service in _services)
            {
                try
                {
                    service.Dispose();
                }
                catch
                {
                    // A faulty service disposer must never block application exit.
                }
            }
        }
    }
}