using System.Collections.Concurrent;
using InferenceManager.Core;
using InferenceManager.UI;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Regression tests for application shutdown and managed inference process
/// lifecycle: shutdown on close, duplicate-shutdown prevention, failed-state
/// recovery and managed process ownership. Everything runs against simulated
/// processes; nothing is ever launched on the host.
/// </summary>
public sealed class ShutdownLifecycleTests : IDisposable
{
    private readonly List<ServerState> _states = new();
    private readonly List<ServerLogLine> _logs = new();
    private readonly SimulatedProcessRunner _runner = new();
    private readonly ManualReadinessProbe _probe = new();
    private readonly InferenceServerController _controller;

    public ShutdownLifecycleTests()
    {
        _controller = CreateController();
        _controller.StateChanged += state => { lock (_states) { _states.Add(state); } };
        _controller.LogLineReceived += line => { lock (_logs) { _logs.Add(line); } };
    }

    public void Dispose() => _controller.Dispose();

    private InferenceServerController CreateController(
        TimeSpan? readinessTimeout = null,
        IExternalInferenceProcessScanner? externalScanner = null) => new(
        new InferenceServerSettings
        {
            LlamaServerPath = "/opt/llama/llama-server",
            SelectedModelPath = "/models/test-model.gguf",
            ApiHost = "127.0.0.1",
            ApiPort = 18080,
        },
        _runner,
        _probe,
        externalScanner: externalScanner ?? NoExternalProcessScanner.Instance,
        checkPortAvailability: false,
        fileExists: _ => true,
        readinessTimeout: readinessTimeout ?? TimeSpan.FromSeconds(5),
        readinessPollInterval: TimeSpan.FromMilliseconds(5),
        stopGracePeriod: TimeSpan.FromMilliseconds(50));

    private List<ServerLogLine> Logs()
    {
        lock (_logs) { return new List<ServerLogLine>(_logs); }
    }

    [Fact]
    public async Task ShutdownAsync_stops_a_running_managed_server()
    {
        _probe.IsReady = true;
        await _controller.StartAsync();
        var process = _runner.LaunchedProcesses[0];
        Assert.True(_controller.HasManagedProcess);

        await _controller.ShutdownAsync();

        Assert.True(_controller.IsShutdownRequested);
        Assert.Equal(ServerState.Stopped, _controller.State);
        Assert.True(process.HasExited);
        Assert.False(_controller.HasManagedProcess);
        Assert.Contains(Logs(), line => line.Text.Contains("stopped with exit code", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Duplicate_shutdown_operations_are_prevented()
    {
        _probe.IsReady = true;
        await _controller.StartAsync();
        var process = _runner.LaunchedProcesses[0];

        await Task.WhenAll(
            _controller.ShutdownAsync(),
            _controller.ShutdownAsync(),
            _controller.ShutdownAsync());

        Assert.Equal(ServerState.Stopped, _controller.State);
        Assert.True(process.HasExited);
        Assert.Single(Logs(), line => line.Text.Contains("stopped with exit code", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Start_after_shutdown_is_ignored_and_no_process_is_launched()
    {
        _probe.IsReady = true;
        await _controller.StartAsync();

        await _controller.ShutdownAsync();
        await _controller.StartAsync();

        Assert.Single(_runner.LaunchedProcesses);
        Assert.Equal(ServerState.Stopped, _controller.State);
        Assert.Contains(Logs(), line => line.Text.Contains("shutdown has been requested", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Restart_after_shutdown_is_ignored_and_no_process_is_launched()
    {
        _probe.IsReady = true;
        await _controller.StartAsync();

        await _controller.ShutdownAsync();
        await _controller.RestartAsync();

        Assert.Single(_runner.LaunchedProcesses);
        Assert.Contains(Logs(), line => line.Text.Contains("shutdown has been requested", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Shutdown_cleans_up_a_leftover_process_from_a_failed_startup()
    {
        _probe.IsReady = false;

        using var controller = CreateController(readinessTimeout: TimeSpan.FromMilliseconds(200));

        await controller.StartAsync();

        Assert.Equal(ServerState.Failed, controller.State);
        Assert.True(controller.HasManagedProcess);

        await controller.ShutdownAsync();

        Assert.True(_runner.LaunchedProcesses[0].HasExited);
        Assert.Equal(ServerState.Stopped, controller.State);
        Assert.False(controller.HasManagedProcess);
    }

    [Fact]
    public async Task Failed_state_recovers_via_start()
    {
        _probe.IsReady = false;

        using var failing = CreateController(readinessTimeout: TimeSpan.FromMilliseconds(200));
        await failing.StartAsync();
        Assert.Equal(ServerState.Failed, failing.State);
        var leftover = _runner.LaunchedProcesses[0];

        // Normal validation still applies; with a ready backend the recovery
        // start succeeds and replaces the leftover process.
        _probe.IsReady = true;
        await failing.StartAsync();

        Assert.Equal(ServerState.Running, failing.State);
        Assert.Equal(2, _runner.LaunchedProcesses.Count);
        Assert.True(leftover.HasExited);
        Assert.False(_runner.LaunchedProcesses[1].HasExited);
    }

    [Fact]
    public async Task Failed_state_recovers_via_restart()
    {
        _probe.IsReady = false;

        using var failing = CreateController(readinessTimeout: TimeSpan.FromMilliseconds(200));
        await failing.StartAsync();
        Assert.Equal(ServerState.Failed, failing.State);
        var leftover = _runner.LaunchedProcesses[0];

        _probe.IsReady = true;
        await failing.RestartAsync();

        Assert.Equal(ServerState.Running, failing.State);
        Assert.Equal(2, _runner.LaunchedProcesses.Count);
        Assert.True(leftover.HasExited);
        Assert.False(_runner.LaunchedProcesses[1].HasExited);
    }

    [Fact]
    public async Task External_inference_processes_are_reported_without_being_adopted_or_terminated()
    {
        var scanner = new FakeExternalProcessScanner(
            new ExternalInferenceProcessInfo(4242, "llama-server", "llama-server --port 1234"),
            new ExternalInferenceProcessInfo(4343, "llama-server", "llama-server --port 1235"));
        _probe.IsReady = true;

        var controller = CreateController(externalScanner: scanner);
        controller.LogLineReceived += line => { lock (_logs) { _logs.Add(line); } };
        await controller.StartAsync();

        Assert.Equal(ServerState.Running, controller.State);
        Assert.Equal(1, scanner.ScanCount);

        // The managed process this application started is tracked separately;
        // external processes are reported only and remain untouched.
        Assert.Single(_runner.LaunchedProcesses);
        Assert.Contains(
            Logs(),
            line => line.Text.Contains("externally launched", StringComparison.OrdinalIgnoreCase)
                && line.Text.Contains("4242", StringComparison.Ordinal)
                && line.Text.Contains("4343", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ShutdownCoordinator_requires_confirmation_only_while_a_managed_server_is_active()
    {
        var coordinator = new ApplicationShutdownCoordinator(_controller);

        Assert.False(coordinator.RequiresShutdownConfirmation);

        _probe.IsReady = true;
        await _controller.StartAsync();
        Assert.True(coordinator.RequiresShutdownConfirmation);
    }

    [Fact]
    public async Task ShutdownCoordinator_shuts_down_exactly_once_and_disposes_services()
    {
        var service1 = new TrackingDisposable();
        var service2 = new TrackingDisposable();
        var coordinator = new ApplicationShutdownCoordinator(_controller, service1, service2);

        _probe.IsReady = true;
        await _controller.StartAsync();
        var process = _runner.LaunchedProcesses[0];

        await Task.WhenAll(coordinator.ShutdownAsync(), coordinator.ShutdownAsync());

        Assert.True(process.HasExited);
        Assert.Equal(ServerState.Stopped, _controller.State);
        Assert.Equal(1, service1.DisposeCount);
        Assert.Equal(1, service2.DisposeCount);
        Assert.True(coordinator.IsShutdownRequested);
    }

    private sealed class FakeExternalProcessScanner : IExternalInferenceProcessScanner
    {
        private readonly ExternalInferenceProcessInfo[] _processes;

        public FakeExternalProcessScanner(params ExternalInferenceProcessInfo[] processes) => _processes = processes;

        public int ScanCount { get; private set; }

        public IReadOnlyList<ExternalInferenceProcessInfo> ScanRunningInferenceProcesses()
        {
            ScanCount++;
            return _processes;
        }
    }

    private sealed class TrackingDisposable : IDisposable
    {
        public int DisposeCount { get; private set; }

        public void Dispose() => DisposeCount++;
    }
}