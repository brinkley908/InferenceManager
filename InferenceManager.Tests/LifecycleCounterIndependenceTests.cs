using System.Diagnostics;
using InferenceManager.Core;
using InferenceManager.Infrastructure.LlamaCpp;
using InferenceManager.UI.ViewModels;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Regression tests for Task 7 (Lifecycle Counter Independence): server uptime
/// and the completed-request counter are lifecycle evidence, independent of the
/// monitoring mode; statistics resets and mode transitions never decrement them,
/// while live elapsed measurements and the statistics-collection duration are
/// suppressed whenever monitoring suspension makes them inaccurate. Dashboard
/// and Monitoring presentations stay consistent throughout.
/// </summary>
public sealed class LifecycleCounterIndependenceTests
{
    private const string EvalTimeLineTemplate = "eval time = 3855.20 ms / 192 tokens (20.18 ms per token, 49.54 tokens per second) task {0}";
    private const string InitLine = "initializing, n_slots = 4, n_ctx_slot = 98304, kv_unified = 'true'";
    private const string PromptProcessingLine = "prompt processing, n_tokens = 3478, progress = 1.00, t = 6.41 s / 542.26 tokens per second";
    private const string SlotGenerationLine = "slot print_timing: id 0 | task 8 | n_gen = 150, tg = 49.56 t/s, tg_3s = 49.89 t/s";

    private static string EvalTimeLine(long taskId) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, EvalTimeLineTemplate, taskId);

    private sealed class FakeClock
    {
        public DateTimeOffset UtcNow { get; private set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public void Advance(TimeSpan elapsed) => UtcNow += elapsed;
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

    // ---------------------------------------------------------------------
    // Requirements 1 and 2: lifecycle counters survive statistics resets and
    // monitoring mode transitions.
    // ---------------------------------------------------------------------

    [Fact]
    public void ResetStatisticsPreservesUptimeAndCompletedRequestCounter()
    {
        var clock = new FakeClock();
        using var monitor = new InferenceActivityMonitor(clock: () => clock.UtcNow);
        using var source = new LlamaCppTelemetrySource();
        source.TelemetryUpdated += snapshot => monitor.Observe(snapshot);

        source.BeginInstance();
        monitor.ObserveState(ServerState.Running);
        source.ProcessLine(ServerLogStream.StandardOutput, EvalTimeLine(101));
        Assert.Equal(1, monitor.Status.CompletedRequests);

        clock.Advance(TimeSpan.FromSeconds(30));
        monitor.RefreshElapsed();
        Assert.Equal(TimeSpan.FromSeconds(30), monitor.Status.ServerUptime);

        // An explicit statistics reset re-baselines the throughput window only:
        // the lifecycle evidence is untouched.
        source.ResetStatistics();
        Assert.Equal(0, source.Latest.GenerationStatistics.CompletedPhases);
        Assert.Equal(1, monitor.Status.CompletedRequests);
        Assert.Equal(TimeSpan.FromSeconds(30), monitor.Status.ServerUptime);
    }

    [Fact]
    public void MonitoringModeChangePreservesUptimeAndCompletedRequestCounter()
    {
        var clock = new FakeClock();
        var settings = new MonitoringSettings();
        using var monitor = new InferenceActivityMonitor(() => clock.UtcNow, settings);
        settings.MetricsChanged += monitor.ObserveMonitoringChanged;
        using var source = new LlamaCppTelemetrySource();
        source.TelemetryUpdated += snapshot => monitor.Observe(snapshot);

        source.BeginInstance();
        monitor.ObserveState(ServerState.Running);
        source.ProcessLine(ServerLogStream.StandardOutput, EvalTimeLine(102));
        Assert.Equal(1, monitor.Status.CompletedRequests);

        clock.Advance(TimeSpan.FromSeconds(20));
        monitor.RefreshElapsed();
        Assert.Equal(TimeSpan.FromSeconds(20), monitor.Status.ServerUptime);

        // A mode transition may reset the throughput window, but never the
        // lifecycle counters.
        settings.ApplyMode(MonitoringMode.Minimal);
        Assert.Equal(1, monitor.Status.CompletedRequests);
        Assert.Equal(TimeSpan.FromSeconds(20), monitor.Status.ServerUptime);

        settings.ApplyMode(MonitoringMode.Standard);
        Assert.Equal(1, monitor.Status.CompletedRequests);
        Assert.Equal(TimeSpan.FromSeconds(20), monitor.Status.ServerUptime);
    }

    // ---------------------------------------------------------------------
    // Requirement 3: a new server instance resets the instance-scoped request
    // tracking: uptime restarts, the completed-request count begins at zero and
    // the last-activity measurement no longer reflects the previous instance.
    // ---------------------------------------------------------------------

    [Fact]
    public void NewInstanceResetsUptimeAndInstanceScopedRequestTracking()
    {
        var clock = new FakeClock();
        using var monitor = new InferenceActivityMonitor(clock: () => clock.UtcNow);
        using var source = new LlamaCppTelemetrySource();
        source.TelemetryUpdated += snapshot => monitor.Observe(snapshot);

        source.BeginInstance();
        monitor.ObserveState(ServerState.Running);
        source.ProcessLine(ServerLogStream.StandardOutput, EvalTimeLine(103));
        source.ProcessLine(ServerLogStream.StandardOutput, EvalTimeLine(104));
        Assert.Equal(2, monitor.Status.CompletedRequests);

        clock.Advance(TimeSpan.FromSeconds(15));
        monitor.RefreshElapsed();
        Assert.Equal(TimeSpan.FromSeconds(15), monitor.Status.ServerUptime);

        // A new instance begins (the controller reports Starting before Running
        // for every launch): uptime restarts from zero, the source's statistics
        // window is cleared and the monitor's completed count starts over.
        monitor.ObserveState(ServerState.Starting);
        Assert.Null(monitor.Status.ServerUptime);
        Assert.Equal(0, monitor.Status.CompletedRequests);
        source.BeginInstance();
        Assert.Equal(0, source.Latest.GenerationStatistics.CompletedPhases);

        clock.Advance(TimeSpan.FromSeconds(5));
        monitor.ObserveState(ServerState.Running);
        Assert.Equal(TimeSpan.Zero, monitor.Status.ServerUptime);
        Assert.Equal(0, monitor.Status.CompletedRequests);

        // The new instance counts only its own completions.
        source.ProcessLine(ServerLogStream.StandardOutput, EvalTimeLine(105));
        Assert.Equal(1, monitor.Status.CompletedRequests);
    }

    // ---------------------------------------------------------------------
    // Requirement 4: stopping inference preserves the final lifecycle
    // measurements until a new instance starts.
    // ---------------------------------------------------------------------

    [Fact]
    public void StoppingPreservesFinalLifecycleMeasurementsUntilNewInstance()
    {
        var clock = new FakeClock();
        using var monitor = new InferenceActivityMonitor(clock: () => clock.UtcNow);
        using var source = new LlamaCppTelemetrySource();
        source.TelemetryUpdated += snapshot => monitor.Observe(snapshot);

        source.BeginInstance();
        monitor.ObserveState(ServerState.Running);
        source.ProcessLine(ServerLogStream.StandardOutput, EvalTimeLine(106));
        clock.Advance(TimeSpan.FromSeconds(12));
        monitor.RefreshElapsed();

        // Stopping the server ends uptime (the documented "null when not
        // running" contract) but preserves the final lifecycle measurements.
        monitor.ObserveState(ServerState.Stopped);
        source.EndInstance();
        Assert.Null(monitor.Status.ServerUptime);
        Assert.Equal(1, monitor.Status.CompletedRequests);
        Assert.Equal(1, source.Latest.GenerationStatistics.CompletedPhases);

        clock.Advance(TimeSpan.FromSeconds(45));
        monitor.RefreshElapsed();
        Assert.Equal(1, monitor.Status.CompletedRequests);

        // A new instance resets the source's window; the monitor's
        // completed counter is preserved (never decremented).
        source.BeginInstance();
        Assert.Equal(0, source.Latest.GenerationStatistics.CompletedPhases);
        Assert.Equal(1, monitor.Status.CompletedRequests);
    }

    // ---------------------------------------------------------------------
    // Requirement 5: requests completed entirely during monitoring suspension
    // are not fabricated as counted; resumption counts only real evidence.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task CompletionsDuringSuspensionAreNotFabricatedAsCounted()
    {
        var settings = new MonitoringSettings();
        var runner = new SimulatedProcessRunner { AutoEmit = false };
        var probe = new ManualReadinessProbe();
        using var controller = CreateController(settings, probe, runner);
        using var source = new LlamaCppTelemetrySource();
        using var monitor = new InferenceActivityMonitor(clock: () => DateTimeOffset.UtcNow, settings);
        source.TelemetryUpdated += snapshot => monitor.Observe(snapshot);
        using var coordinator = new ServerTelemetryCoordinator(controller, source, settings);

        // Suspend collection before the server even starts.
        settings.ApplyMode(MonitoringMode.Minimal);

        // Track actual delivery of each eval line through the controller: the
        // assertions below must not depend on the asynchronous output pump.
        // The coordinator subscribed first, so its handler always runs before
        // this observer for any given line.
        var deliveredTexts = new System.Collections.Concurrent.ConcurrentQueue<string>();
        controller.LogLineReceived += line => deliveredTexts.Enqueue(line.Text);

        bool Delivered(string taskMarker) => deliveredTexts.Any(t => t.Contains(taskMarker, System.StringComparison.Ordinal));

        probe.IsReady = true;
        await controller.StartAsync();
        Assert.Equal(ServerState.Running, controller.State);

        // Requests complete entirely while monitoring is suspended: their
        // completions are dropped, never counted or back-filled. Wait until the
        // lines have actually been delivered (and therefore dropped) before
        // resuming.
        runner.LaunchedProcesses[0].WriteOutput(EvalTimeLine(201));
        runner.LaunchedProcesses[0].WriteOutput(EvalTimeLine(202));
        await WaitUntilAsync(() => Delivered("task 201") && Delivered("task 202"), TimeSpan.FromSeconds(10));
        Assert.Equal(0, source.Latest.GenerationStatistics.CompletedPhases);
        Assert.Equal(0, monitor.Status.CompletedRequests);

        // Resuming collection counts only genuinely observed completions.
        settings.ApplyMode(MonitoringMode.Standard);
        runner.LaunchedProcesses[0].WriteOutput(EvalTimeLine(203));
        await WaitUntilAsync(() => Delivered("task 203")
            && source.Latest.GenerationStatistics.CompletedPhases == 1, TimeSpan.FromSeconds(10));
        Assert.Equal(1, monitor.Status.CompletedRequests);
    }

    // ---------------------------------------------------------------------
    // Requirements 6, 7 and 8: suspension must not present live elapsed
    // measurements or an active statistics-collection duration, and both views
    // must stay consistent.
    // ---------------------------------------------------------------------

    private sealed class Fixture : IDisposable
    {
        public MonitoringSettings Settings { get; } = new();
        public LlamaCppTelemetrySource Source { get; } = new();
        public InferenceActivityMonitor ActivityMonitor { get; }
        public InferenceServerController Controller { get; }
        public DashboardViewModel Dashboard { get; }
        public MonitoringViewModel Monitoring { get; }

        public Fixture()
        {
            var serverSettings = new InferenceServerSettings
            {
                LlamaServerPath = "/opt/llama/llama-server",
                SelectedModelPath = "/models/test-model.gguf",
                ApiHost = "127.0.0.1",
                ApiPort = 18091,
            };
            serverSettings.Monitoring = Settings;

            ActivityMonitor = new InferenceActivityMonitor(clock: () => DateTimeOffset.UtcNow, settings: Settings);

            // Mirror the application wiring: a monitoring preference change
            // re-evaluates the suspension state of the shared activity monitor.
            Settings.MetricsChanged += ActivityMonitor.ObserveMonitoringChanged;
            Source.TelemetryUpdated += snapshot => ActivityMonitor.Observe(snapshot);
            ActivityMonitor.ObserveState(ServerState.Running);

            Controller = new InferenceServerController(
                serverSettings,
                new SimulatedProcessRunner(),
                new ManualReadinessProbe(),
                externalScanner: NoExternalProcessScanner.Instance,
                checkPortAvailability: false,
                readinessTimeout: TimeSpan.FromSeconds(5),
                readinessPollInterval: TimeSpan.FromMilliseconds(5),
                stopGracePeriod: TimeSpan.FromMilliseconds(50));

            static void Sync(Action action) => action();
            Dashboard = new DashboardViewModel(Controller, Sync, settings: serverSettings, telemetry: Source, activityMonitor: ActivityMonitor);
            Monitoring = new MonitoringViewModel(null, Sync, Source, Settings, ActivityMonitor);
        }

        public void Dispose()
        {
            Controller.Dispose();
            ActivityMonitor.Dispose();
            Source.Dispose();
        }
    }

    [Fact]
    public void SuspensionSuppressesLiveElapsedMeasurementsInBothViews()
    {
        using var fixture = new Fixture();

        // Establish live evidence: a completed request and an in-flight request.
        fixture.Source.BeginInstance();
        fixture.Source.ProcessLine(ServerLogStream.StandardOutput, InitLine);
        fixture.Source.ProcessLine(ServerLogStream.StandardOutput, EvalTimeLine(301));
        fixture.Source.ProcessLine(ServerLogStream.StandardOutput, PromptProcessingLine);
        fixture.Source.ProcessLine(ServerLogStream.StandardOutput, SlotGenerationLine);

        // While collection is active the elapsed measurements are live values.
        Assert.NotNull(fixture.ActivityMonitor.Status.ActiveRequestDuration);
        Assert.NotNull(fixture.ActivityMonitor.Status.SinceLastActivity);
        Assert.NotEqual(MetricFormat.NotAvailable, fixture.Dashboard.ActiveRequestDurationText);
        Assert.NotEqual(MetricFormat.NotAvailable, fixture.Dashboard.SinceLastActivityText);

        fixture.Settings.ApplyMode(MonitoringMode.Minimal);

        // During suspension no live elapsed measurement can be established:
        // they are suppressed rather than presented as live.
        Assert.Null(fixture.ActivityMonitor.Status.ActiveRequestDuration);
        Assert.Null(fixture.ActivityMonitor.Status.SinceLastActivity);
        Assert.Equal(MetricFormat.NotAvailable, fixture.Dashboard.ActiveRequestDurationText);
        Assert.Equal(MetricFormat.NotAvailable, fixture.Dashboard.SinceLastActivityText);
        Assert.Equal(MetricFormat.NotAvailable, fixture.Monitoring.ActiveRequestDurationText);
        Assert.Equal(MetricFormat.NotAvailable, fixture.Monitoring.SinceLastActivityText);

        // Resumption restores the live presentation without a server restart.
        fixture.Settings.ApplyMode(MonitoringMode.Standard);
        Assert.NotNull(fixture.ActivityMonitor.Status.ActiveRequestDuration);
        Assert.NotNull(fixture.ActivityMonitor.Status.SinceLastActivity);
        Assert.NotEqual(MetricFormat.NotAvailable, fixture.Dashboard.ActiveRequestDurationText);
    }

    [Fact]
    public void StatisticsCollectionDurationIsSuppressedDuringSuspension()
    {
        using var fixture = new Fixture();
        fixture.Source.BeginInstance();

        // While collection is active the window duration is presented.
        Assert.StartsWith("Statistics collected for", fixture.Dashboard.StatisticsWindowText);
        Assert.StartsWith("Statistics collected for", fixture.Monitoring.StatisticsWindowText);

        var dashboardNotifications = new List<string?>();
        ((System.ComponentModel.INotifyPropertyChanged)fixture.Dashboard).PropertyChanged +=
            (_, e) => dashboardNotifications.Add(e.PropertyName);

        fixture.Settings.ApplyMode(MonitoringMode.Minimal);

        // During suspension the duration must not imply active collection.
        Assert.Equal(MetricFormat.NotAvailable, fixture.Dashboard.StatisticsWindowText);
        Assert.Equal(MetricFormat.NotAvailable, fixture.Monitoring.StatisticsWindowText);
        Assert.Contains(nameof(DashboardViewModel.StatisticsWindowText), dashboardNotifications);

        // Resumption restores the presentation.
        fixture.Settings.ApplyMode(MonitoringMode.Standard);
        Assert.StartsWith("Statistics collected for", fixture.Dashboard.StatisticsWindowText);
        Assert.StartsWith("Statistics collected for", fixture.Monitoring.StatisticsWindowText);
    }

    [Fact]
    public void DashboardAndMonitoringRemainConsistentDuringSuspension()
    {
        using var fixture = new Fixture();
        fixture.Source.BeginInstance();
        fixture.Source.ProcessLine(ServerLogStream.StandardOutput, InitLine);
        fixture.Source.ProcessLine(ServerLogStream.StandardOutput, EvalTimeLine(302));
        fixture.Source.ProcessLine(ServerLogStream.StandardOutput, PromptProcessingLine);
        fixture.Source.ProcessLine(ServerLogStream.StandardOutput, SlotGenerationLine);

        void AssertConsistent()
        {
            Assert.Equal(fixture.Dashboard.ActivityStateText, fixture.Monitoring.ActivityStateText);
            Assert.Equal(fixture.Dashboard.CompletedRequestsText, fixture.Monitoring.CompletedRequestsText);
            Assert.Equal(fixture.Dashboard.ActiveRequestDurationText, fixture.Monitoring.ActiveRequestDurationText);
            Assert.Equal(fixture.Dashboard.SinceLastActivityText, fixture.Monitoring.SinceLastActivityText);
            Assert.Equal(fixture.Dashboard.ServerUptimeText, fixture.Monitoring.ServerUptimeText);
            Assert.Equal(fixture.Dashboard.StatisticsWindowText, fixture.Monitoring.StatisticsWindowText);
            Assert.Equal(fixture.Dashboard.ActiveSlotsText, fixture.Monitoring.ActiveSlotsText);
        }

        AssertConsistent();

        fixture.Settings.ApplyMode(MonitoringMode.Minimal);
        AssertConsistent();

        fixture.Settings.ApplyMode(MonitoringMode.Standard);
        AssertConsistent();
    }

    // ---------------------------------------------------------------------
    // Task 7a: server instance lifecycle reset. These tests reproduce the
    // ACTUAL lifecycle notification sequence produced by the real controller
    // (Starting -> Running on every launch, Stopping -> Stopped on stop,
    // forwarded to the monitor through the real ServerTelemetryCoordinator
    // and LlamaCppTelemetrySource): a new server instance must reset the
    // completed-request count, the previous-activity timestamps and the
    // request tracking, while the final historical values are preserved while
    // stopped and lifecycle counters survive statistics resets and mode
    // changes.
    // ---------------------------------------------------------------------

    private sealed class LifecycleFixture : IDisposable
    {
        public FakeClock Clock { get; } = new();
        public MonitoringSettings Settings { get; } = new();
        public LlamaCppTelemetrySource Source { get; } = new();
        public SimulatedProcessRunner Runner { get; } = new() { AutoEmit = false };
        public ManualReadinessProbe Probe { get; } = new() { IsReady = true };
        public InferenceActivityMonitor Monitor { get; }
        public InferenceServerController Controller { get; }
        public ServerTelemetryCoordinator Coordinator { get; }

        public LifecycleFixture()
        {
            var serverSettings = new InferenceServerSettings
            {
                LlamaServerPath = "/opt/llama/llama-server",
                SelectedModelPath = "/models/test-model.gguf",
                ApiHost = "127.0.0.1",
                ApiPort = 18094,
            };
            serverSettings.Monitoring = Settings;

            Monitor = new InferenceActivityMonitor(() => Clock.UtcNow, Settings);
            Settings.MetricsChanged += Monitor.ObserveMonitoringChanged;
            Source.TelemetryUpdated += snapshot => Monitor.Observe(snapshot);

            Controller = new InferenceServerController(
                serverSettings,
                Runner,
                Probe,
                externalScanner: NoExternalProcessScanner.Instance,
                checkPortAvailability: false,
                readinessTimeout: TimeSpan.FromSeconds(5),
                readinessPollInterval: TimeSpan.FromMilliseconds(5),
                stopGracePeriod: TimeSpan.FromMilliseconds(50));

            // Mirror the application wiring: the coordinator resets the source's
            // statistics for each new instance and the monitor observes every
            // lifecycle transition. The coordinator subscribes first, so its
            // handler runs before the monitor's for any given transition.
            Coordinator = new ServerTelemetryCoordinator(Controller, Source, Settings);
            Controller.StateChanged += Monitor.ObserveState;
        }

        public void Dispose()
        {
            Controller.Dispose();
            Coordinator.Dispose();
            Monitor.Dispose();
            Source.Dispose();
        }
    }

    [Fact]
    public async Task ManualStopThenStartResetsInstanceScopedRequestTracking()
    {
        using var fixture = new LifecycleFixture();

        // First instance: one completed request and live activity evidence.
        await fixture.Controller.StartAsync();
        Assert.Equal(ServerState.Running, fixture.Controller.State);
        fixture.Runner.LaunchedProcesses[^1].WriteOutput(EvalTimeLine(401));
        await WaitUntilAsync(() => fixture.Monitor.Status.CompletedRequests == 1, TimeSpan.FromSeconds(10));

        // In-flight activity makes the last-activity measurement live.
        fixture.Runner.LaunchedProcesses[^1].WriteOutput(SlotGenerationLine);
        await WaitUntilAsync(() => fixture.Monitor.Status.SinceLastActivity.HasValue, TimeSpan.FromSeconds(10));
        fixture.Clock.Advance(TimeSpan.FromMinutes(4));
        fixture.Monitor.RefreshElapsed();
        Assert.Equal(TimeSpan.FromMinutes(4), fixture.Monitor.Status.SinceLastActivity);

        // Manual Stop → Start: the controller reports Stopping → Stopped, then
        // Starting → Running for the new instance.
        await fixture.Controller.StopAsync();
        Assert.Equal(ServerState.Stopped, fixture.Controller.State);

        // While stopped, the final historical values are preserved.
        Assert.Equal(1, fixture.Monitor.Status.CompletedRequests);
        Assert.Null(fixture.Monitor.Status.ServerUptime);

        await fixture.Controller.StartAsync();
        Assert.Equal(ServerState.Running, fixture.Controller.State);

        // The new instance begins with clean instance-scoped tracking: no
        // completions carried over, no last-activity measurement from the
        // previous instance, and uptime belongs to the new instance only.
        Assert.Equal(0, fixture.Monitor.Status.CompletedRequests);
        Assert.Null(fixture.Monitor.Status.SinceLastActivity);
        Assert.NotNull(fixture.Monitor.Status.ServerUptime);

        // The new instance counts only its own completions.
        fixture.Runner.LaunchedProcesses[^1].WriteOutput(EvalTimeLine(402));
        await WaitUntilAsync(() => fixture.Monitor.Status.CompletedRequests == 1, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task RestartResetsInstanceScopedRequestTracking()
    {
        using var fixture = new LifecycleFixture();

        await fixture.Controller.StartAsync();
        fixture.Runner.LaunchedProcesses[^1].WriteOutput(EvalTimeLine(501));
        fixture.Runner.LaunchedProcesses[^1].WriteOutput(EvalTimeLine(502));
        await WaitUntilAsync(() => fixture.Monitor.Status.CompletedRequests == 2, TimeSpan.FromSeconds(10));

        fixture.Runner.LaunchedProcesses[^1].WriteOutput(SlotGenerationLine);
        await WaitUntilAsync(() => fixture.Monitor.Status.SinceLastActivity.HasValue, TimeSpan.FromSeconds(10));

        // A single Restart request produces Stopping → Stopped → Starting →
        // Running through the real controller and coordinator.
        await fixture.Controller.RestartAsync();
        Assert.Equal(ServerState.Running, fixture.Controller.State);

        Assert.Equal(0, fixture.Monitor.Status.CompletedRequests);
        Assert.Null(fixture.Monitor.Status.SinceLastActivity);

        fixture.Runner.LaunchedProcesses[^1].WriteOutput(EvalTimeLine(503));
        await WaitUntilAsync(() => fixture.Monitor.Status.CompletedRequests == 1, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task InstanceResetPreservesLifecycleCountersAcrossStatisticsResetAndModeChange()
    {
        using var fixture = new LifecycleFixture();

        await fixture.Controller.StartAsync();
        fixture.Runner.LaunchedProcesses[^1].WriteOutput(EvalTimeLine(601));
        fixture.Runner.LaunchedProcesses[^1].WriteOutput(EvalTimeLine(602));
        await WaitUntilAsync(() => fixture.Monitor.Status.CompletedRequests == 2, TimeSpan.FromSeconds(10));

        fixture.Clock.Advance(TimeSpan.FromSeconds(9));
        fixture.Monitor.RefreshElapsed();
        Assert.Equal(TimeSpan.FromSeconds(9), fixture.Monitor.Status.ServerUptime);

        // A statistics reset and a monitoring mode transition never touch the
        // lifecycle counters of the current instance.
        fixture.Source.ResetStatistics();
        fixture.Settings.ApplyMode(MonitoringMode.Minimal);
        fixture.Settings.ApplyMode(MonitoringMode.Standard);
        Assert.Equal(2, fixture.Monitor.Status.CompletedRequests);
        Assert.Equal(TimeSpan.FromSeconds(9), fixture.Monitor.Status.ServerUptime);

        // A restart still resets the instance-scoped tracking afterwards.
        await fixture.Controller.RestartAsync();
        Assert.Equal(0, fixture.Monitor.Status.CompletedRequests);
    }

    private static InferenceServerController CreateController(MonitoringSettings settings, ManualReadinessProbe probe, SimulatedProcessRunner runner) =>
        new(
            new InferenceServerSettings
            {
                LlamaServerPath = "/opt/llama/llama-server",
                SelectedModelPath = "/models/test-model.gguf",
                ApiHost = "127.0.0.1",
                ApiPort = 18092,
                Monitoring = settings,
            },
            runner,
            probe,
            externalScanner: NoExternalProcessScanner.Instance,
            checkPortAvailability: false,
            readinessTimeout: TimeSpan.FromSeconds(5),
            readinessPollInterval: TimeSpan.FromMilliseconds(5),
            stopGracePeriod: TimeSpan.FromMilliseconds(50));
}