using InferenceManager.Core;
using InferenceManager.Infrastructure.Linux;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Lifecycle tests for <see cref="InferenceServerController"/> driven entirely by
/// simulated processes; nothing is ever launched on the host.
/// </summary>
public sealed class InferenceServerControllerTests : IDisposable
{
    private readonly List<ServerState> _states = new();
    private readonly List<ServerLogLine> _logs = new();
    private readonly InferenceServerController _controller;
    private readonly SimulatedProcessRunner _runner = new();
    private readonly ManualReadinessProbe _probe = new();

    public InferenceServerControllerTests()
    {
        _controller = CreateController(valid: true);
        _controller.StateChanged += state => { lock (_states) { _states.Add(state); } };
        _controller.LogLineReceived += line => { lock (_logs) { _logs.Add(line); } };
    }

    public void Dispose() => _controller.Dispose();

    private InferenceServerController CreateController(bool valid, IProcessRunner? runner = null) => new(
        CreateSettings(),
        runner ?? _runner,
        _probe,
        externalScanner: NoExternalProcessScanner.Instance,
        checkPortAvailability: false,
        fileExists: path => valid ? true : File.Exists(path),
        readinessTimeout: TimeSpan.FromSeconds(5),
        readinessPollInterval: TimeSpan.FromMilliseconds(5),
        stopGracePeriod: TimeSpan.FromMilliseconds(50));

    private static InferenceServerSettings CreateSettings() => new()
    {
        LlamaServerPath = "/opt/llama/llama-server",
        SelectedModelPath = "/models/test-model.gguf",
        ApiHost = "127.0.0.1",
        ApiPort = 18080,
    };

    private List<ServerState> States()
    {
        lock (_states) { return new List<ServerState>(_states); }
    }

    private List<ServerLogLine> Logs()
    {
        lock (_logs) { return new List<ServerLogLine>(_logs); }
    }

    [Fact]
    public async Task Start_transitions_from_stopped_through_starting_to_running()
    {
        _probe.IsReady = true;

        await _controller.StartAsync();

        Assert.Equal(ServerState.Running, _controller.State);
        Assert.Contains(ServerState.Starting, States());
        Assert.Single(_runner.LaunchedProcesses);
    }

    [Fact]
    public async Task Duplicate_start_is_ignored_and_no_second_process_is_launched()
    {
        _probe.IsReady = true;

        await _controller.StartAsync();
        await _controller.StartAsync();

        Assert.Equal(ServerState.Running, _controller.State);
        Assert.Single(_runner.LaunchedProcesses);
        Assert.Contains(Logs(), line => line.Text.Contains("start request was ignored", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Start_fails_when_validation_rejects_the_configuration()
    {
        _probe.IsReady = true;

        // Validation is deliberately relaxed in simulated mode, so this test
        // exercises real (non-simulated) validation via LinuxProcessRunner.
        // No process is ever launched: validation fails before the launch step.
        using var controller = CreateController(valid: false, runner: new LinuxProcessRunner());
        var states = new List<ServerState>();
        var logs = new List<ServerLogLine>();
        controller.StateChanged += state => { lock (states) { states.Add(state); } };
        controller.LogLineReceived += line => { lock (logs) { logs.Add(line); } };

        await controller.StartAsync();

        Assert.Equal(ServerState.Failed, controller.State);
        Assert.Empty(_runner.LaunchedProcesses);
        Assert.Contains(logs, line => line.Text.Contains("validation failed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Simulated_start_succeeds_with_empty_backend_and_model_configuration()
    {
        _probe.IsReady = true;

        // Intentionally no backend executable, no model file and an unused
        // port: simulated operation must not require real Linux resources.
        var settings = new InferenceServerSettings
        {
            LlamaServerPath = string.Empty,
            SelectedModelPath = string.Empty,
            ApiHost = "127.0.0.1",
            ApiPort = 18080,
        };

        using var controller = new InferenceServerController(
            settings,
            _runner,
            _probe,
            externalScanner: NoExternalProcessScanner.Instance,
            readinessTimeout: TimeSpan.FromSeconds(5),
            readinessPollInterval: TimeSpan.FromMilliseconds(5),
            stopGracePeriod: TimeSpan.FromMilliseconds(50));

        Assert.True(controller.IsSimulated);

        await controller.StartAsync();

        Assert.Equal(ServerState.Running, controller.State);
        Assert.Single(_runner.LaunchedProcesses);
        Assert.DoesNotContain(Logs(), line => line.Text.Contains("validation failed", StringComparison.OrdinalIgnoreCase));

        await controller.StopAsync();
        Assert.Equal(ServerState.Stopped, controller.State);

        await controller.RestartAsync();
        Assert.Equal(ServerState.Running, controller.State);
        Assert.Equal(2, _runner.LaunchedProcesses.Count);
    }

    [Fact]
    public async Task Real_mode_validation_still_rejects_empty_backend_and_model_configuration()
    {
        _probe.IsReady = true;

        var settings = new InferenceServerSettings
        {
            LlamaServerPath = string.Empty,
            SelectedModelPath = string.Empty,
            ApiHost = "127.0.0.1",
            ApiPort = 18080,
        };

        using var controller = new InferenceServerController(
            settings,
            new LinuxProcessRunner(),
            _probe,
            externalScanner: NoExternalProcessScanner.Instance,
            checkPortAvailability: false,
            readinessTimeout: TimeSpan.FromSeconds(5),
            readinessPollInterval: TimeSpan.FromMilliseconds(5),
            stopGracePeriod: TimeSpan.FromMilliseconds(50));

        Assert.False(controller.IsSimulated);

        var logs = new List<ServerLogLine>();
        controller.LogLineReceived += line => { lock (logs) { logs.Add(line); } };

        await controller.StartAsync();

        Assert.Equal(ServerState.Failed, controller.State);
        Assert.Empty(_runner.LaunchedProcesses);

        var text = string.Join(" | ", logs.Select(line => line.Text));
        Assert.Contains("Backend executable is not configured", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("No model file selected", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Simulated_mode_still_validates_basic_settings_sanity()
    {
        var settings = new InferenceServerSettings
        {
            LlamaServerPath = string.Empty,
            SelectedModelPath = string.Empty,
            ApiHost = "127.0.0.1",
            ApiPort = 0,
        };

        var result = new PreLaunchValidator(simulatedOperation: true).Validate(settings);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Contains("API port", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Start_enters_failed_state_when_the_process_exit_during_startup()
    {
        _probe.IsReady = false;

        var startTask = _controller.StartAsync();
        var process = await WaitForLaunchAsync();
        process.SimulateUnexpectedExit(exitCode: 3);

        await startTask;

        Assert.Equal(ServerState.Failed, _controller.State);
    }

    [Fact]
    public async Task Start_enters_failed_state_when_readiness_times_out()
    {
        _probe.IsReady = false;

        using var controller = new InferenceServerController(
            CreateSettings(),
            _runner,
            _probe,
            externalScanner: NoExternalProcessScanner.Instance,
            checkPortAvailability: false,
            fileExists: _ => true,
            readinessTimeout: TimeSpan.FromMilliseconds(200),
            readinessPollInterval: TimeSpan.FromMilliseconds(5),
            stopGracePeriod: TimeSpan.FromMilliseconds(50));

        await controller.StartAsync();

        Assert.Equal(ServerState.Failed, controller.State);
    }

    [Fact]
    public async Task Stop_performs_a_graceful_shutdown()
    {
        _probe.IsReady = true;
        await _controller.StartAsync();
        var process = _runner.LaunchedProcesses[0];

        await _controller.StopAsync();

        Assert.Equal(ServerState.Stopped, _controller.State);
        Assert.True(process.HasExited);
        Assert.Contains(States(), state => state == ServerState.Stopping);
        Assert.Contains(Logs(), line => line.Text.Contains("stopped with exit code", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Restart_stops_and_launches_a_new_process()
    {
        _probe.IsReady = true;
        await _controller.StartAsync();
        var first = _runner.LaunchedProcesses[0];

        await _controller.RestartAsync();

        Assert.Equal(2, _runner.LaunchedProcesses.Count);
        Assert.True(first.HasExited);
        Assert.Equal(ServerState.Running, _controller.State);
        Assert.False(_runner.LaunchedProcesses[1].HasExited);
    }

    [Fact]
    public async Task Unexpected_termination_of_a_running_server_reports_failure()
    {
        _probe.IsReady = true;
        await _controller.StartAsync();
        var process = _runner.LaunchedProcesses[0];
        _states.Clear();

        process.SimulateUnexpectedExit(exitCode: 137);

        await WaitForConditionAsync(() => _controller.State == ServerState.Failed);

        Assert.Equal(ServerState.Failed, _controller.State);
        Assert.Contains(Logs(), line => line.Text.Contains("terminated unexpectedly", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Api_key_is_redacted_from_captured_server_output()
    {
        var secret = "sk-super-secret-value";
        var settings = CreateSettings();
        settings.ApiKey = secret;

        using var controller = new InferenceServerController(
            settings,
            _runner,
            _probe,
            externalScanner: NoExternalProcessScanner.Instance,
            checkPortAvailability: false,
            fileExists: _ => true,
            readinessTimeout: TimeSpan.FromSeconds(5),
            readinessPollInterval: TimeSpan.FromMilliseconds(5),
            stopGracePeriod: TimeSpan.FromMilliseconds(50));

        var logs = new List<ServerLogLine>();
        controller.LogLineReceived += line => { lock (logs) { logs.Add(line); } };

        _probe.IsReady = true;
        await controller.StartAsync();
        var process = _runner.LaunchedProcesses[0];

        process.WriteOutput($"listening with key {secret}");
        process.WriteError($"auth failure for {secret}");

        await WaitForConditionAsync(
            () =>
            {
                lock (logs) { return logs.Count >= 2; }
            });

        lock (logs)
        {
            Assert.All(logs, line => Assert.DoesNotContain(secret, line.Text));
            Assert.Contains(logs, line => line.Text.Contains(LaunchCommandBuilder.RedactedSecret, StringComparison.Ordinal));
        }
    }

    private async Task<SimulatedProcess> WaitForLaunchAsync()
    {
        await WaitForConditionAsync(() => _runner.LaunchedProcesses.Count > 0);
        return _runner.LaunchedProcesses[0];
    }

    private static async Task WaitForConditionAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.True(condition(), "Condition was not met within the timeout.");
    }
}