using InferenceManager.Core;
using InferenceManager.Infrastructure.LlamaCpp;
using InferenceManager.UI.ViewModels;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Regression tests for the backend-independent inference activity state machine
/// (<see cref="InferenceActivityMonitor"/>), the context occupancy warning bands
/// and the Dashboard/Monitoring presentation consistency. All timing tests use a
/// controllable clock, so no real-time delays are required.
/// </summary>
public sealed class InferenceActivityMonitorTests
{
    // Observed reference lines (regression fixtures shared with the parser tests).
    private const string InitLine = "initializing, n_slots = 4, n_ctx_slot = 98304, kv_unified = 'true'";
    private const string PromptProcessingLine = "prompt processing, n_tokens = 3478, progress = 1.00, t = 6.41 s / 542.26 tokens per second";
    private const string EvalTimeLineTemplate = "eval time = 3855.20 ms / 192 tokens (20.18 ms per token, 49.54 tokens per second) task {0}";
    private const string PromptEvalLineTemplate = "prompt eval time = 6501.82 ms / 3482 tokens (1.87 ms per token, 535.54 tokens per second) task {0}";
    private const string StopProcessingLine = "stop processing: n_tokens = 57360, truncated = 0";

    private static SlotInferenceTelemetry Slot(int id, double? generation = null, double? prompt = null) =>
        new() { SlotId = id, LiveGenerationTokensPerSecond = generation, LivePromptProcessingTokensPerSecond = prompt };

    private static InferenceTelemetrySnapshot Collecting(
        int? activeSlots,
        int? configuredSlots = 4,
        params SlotInferenceTelemetry[] slots) =>
        new()
        {
            IsCollecting = true,
            ActiveSlots = activeSlots,
            ConfiguredSlots = configuredSlots,
            Slots = slots,
        };

    private static InferenceTelemetrySnapshot WithCompletedPhases(int phases) =>
        new() { IsCollecting = true, ActiveSlots = 0, GenerationStatistics = new ThroughputStatistics { CompletedPhases = phases } };

    [Fact]
    public void InitialStateIsUnknownUntilEvidenceArrives()
    {
        using var monitor = new InferenceActivityMonitor(clock: () => DateTimeOffset.UtcNow);

        // No lifecycle or telemetry evidence has been observed yet.
        Assert.Equal(InferenceActivityState.Unknown, monitor.Status.State);
        Assert.Null(monitor.Status.ServerUptime);
        Assert.Null(monitor.Status.SinceLastActivity);
        Assert.Null(monitor.Status.ActiveRequestDuration);
    }

    [Fact]
    public void LifecycleTransitionsDriveServerStates()
    {
        using var monitor = new InferenceActivityMonitor(clock: () => DateTimeOffset.UtcNow);

        monitor.ObserveState(ServerState.Starting);
        Assert.Equal(InferenceActivityState.ServerStarting, monitor.Status.State);

        monitor.ObserveState(ServerState.Stopping);
        Assert.Equal(InferenceActivityState.ServerStopped, monitor.Status.State);

        monitor.ObserveState(ServerState.Failed);
        Assert.Equal(InferenceActivityState.Failed, monitor.Status.State);

        monitor.ObserveState(ServerState.Starting);
        Assert.Equal(InferenceActivityState.ServerStarting, monitor.Status.State);
    }

    [Fact]
    public void AwaitingRequestsIsDistinctFromServerStopped()
    {
        using var monitor = new InferenceActivityMonitor(clock: () => DateTimeOffset.UtcNow);

        // Server stopped: no inference activity can occur.
        monitor.ObserveState(ServerState.Stopped);
        Assert.Equal(InferenceActivityState.ServerStopped, monitor.Status.State);

        // Server running with live telemetry but no request in flight: the
        // server is awaiting requests — this must never imply that an external
        // development task has completed.
        monitor.ObserveState(ServerState.Running);
        monitor.Observe(Collecting(activeSlots: 0));
        Assert.Equal(InferenceActivityState.AwaitingRequests, monitor.Status.State);
    }

    [Fact]
    public void RunningWithoutTelemetryEvidenceIsSuspendedNotIdle()
    {
        using var monitor = new InferenceActivityMonitor(clock: () => DateTimeOffset.UtcNow);

        // The server is running but no telemetry snapshot has been observed:
        // unavailable telemetry must be distinguished from genuinely idle work.
        monitor.ObserveState(ServerState.Running);
        Assert.Equal(InferenceActivityState.Suspended, monitor.Status.State);

        // Telemetry arrives and shows an idle server: idle, not suspended.
        monitor.Observe(Collecting(activeSlots: 0));
        Assert.Equal(InferenceActivityState.AwaitingRequests, monitor.Status.State);
    }

    [Fact]
    public void PromptProcessingGenerationAndSimultaneousStatesAreDistinguished()
    {
        using var monitor = new InferenceActivityMonitor(clock: () => DateTimeOffset.UtcNow);
        monitor.ObserveState(ServerState.Running);

        // A single slot processing its prompt.
        monitor.Observe(Collecting(activeSlots: 1, slots: Slot(0, prompt: 542.26)));
        Assert.Equal(InferenceActivityState.ProcessingPrompt, monitor.Status.State);

        // A single slot generating tokens.
        monitor.Observe(Collecting(activeSlots: 1, slots: Slot(0, generation: 49.56)));
        Assert.Equal(InferenceActivityState.Generating, monitor.Status.State);

        // Simultaneous prompt processing and generation across two slots.
        monitor.Observe(Collecting(
            2, 4, Slot(0, prompt: 542.26), Slot(1, generation: 49.56)));
        Assert.Equal(InferenceActivityState.PromptAndGeneration, monitor.Status.State);
    }

    [Fact]
    public void MultipleActiveSlotsAreReportedAgainstTheConfiguredCount()
    {
        using var monitor = new InferenceActivityMonitor(clock: () => DateTimeOffset.UtcNow);
        monitor.ObserveState(ServerState.Running);

        monitor.Observe(Collecting(
            3, 4, Slot(0, generation: 49.56), Slot(1, generation: 12.5), Slot(2, generation: 11.0)));

        Assert.Equal(InferenceActivityState.Generating, monitor.Status.State);
        Assert.Equal(3, monitor.Status.ActiveSlots);
        Assert.Equal(4, monitor.Status.ConfiguredSlots);
    }

    [Fact]
    public void ActiveRequestWithUnavailableThroughputIsAwaitingTelemetryAndTimesIt()
    {
        var clock = new FakeClock();
        using var monitor = new InferenceActivityMonitor(clock: () => clock.UtcNow);
        monitor.ObserveState(ServerState.Running);

        // A request is active (one slot claimed) but no throughput has been
        // observed for it yet: this is not idle and must not be fabricated.
        monitor.Observe(Collecting(activeSlots: 1));
        Assert.Equal(InferenceActivityState.AwaitingTelemetry, monitor.Status.State);
        Assert.Equal(TimeSpan.Zero, monitor.Status.ActiveRequestDuration);

        // The elapsed duration advances with the clock even without new
        // telemetry events.
        clock.Advance(TimeSpan.FromSeconds(2));
        monitor.RefreshElapsed();
        Assert.Equal(TimeSpan.FromSeconds(2), monitor.Status.ActiveRequestDuration);

        // The request completes: timing stops and the activity gap begins.
        monitor.Observe(Collecting(activeSlots: 0));
        Assert.Null(monitor.Status.ActiveRequestDuration);
        Assert.NotNull(monitor.Status.SinceLastActivity);
    }

    [Fact]
    public void MinimalModeSuspendsMonitoringAndStandardModeResumes()
    {
        var settings = new MonitoringSettings();
        Assert.True(settings.IsAnyTelemetryCollecting);

        using var monitor = new InferenceActivityMonitor(() => DateTimeOffset.UtcNow, settings);
        monitor.ObserveState(ServerState.Running);
        monitor.Observe(Collecting(activeSlots: 0));
        Assert.Equal(InferenceActivityState.AwaitingRequests, monitor.Status.State);

        settings.ApplyMode(MonitoringMode.Minimal);
        monitor.ObserveMonitoringChanged();
        Assert.Equal(InferenceActivityState.Suspended, monitor.Status.State);

        settings.ApplyMode(MonitoringMode.Standard);
        monitor.ObserveMonitoringChanged();
        Assert.Equal(InferenceActivityState.AwaitingRequests, monitor.Status.State);
    }

    [Fact]
    public void ElapsedDisplaysRefreshDuringPeriodsWithoutTelemetryEvents()
    {
        var clock = new FakeClock();
        using var monitor = new InferenceActivityMonitor(clock: () => clock.UtcNow);

        var changes = 0;
        monitor.ActivityChanged += _ => changes++;

        monitor.ObserveState(ServerState.Running);
        var afterStart = changes;
        Assert.True(afterStart > 0);

        // Advance time with no lifecycle or telemetry events at all: the
        // elapsed-refresh tick must still update the displays.
        clock.Advance(TimeSpan.FromSeconds(5));
        monitor.RefreshElapsed();
        Assert.Equal(TimeSpan.FromSeconds(5), monitor.Status.ServerUptime);
        Assert.True(changes > afterStart);

        // An active request starts at the current clock instant and its
        // duration grows independently of new telemetry.
        monitor.Observe(Collecting(activeSlots: 1, slots: Slot(0, generation: 49.56)));
        Assert.Equal(TimeSpan.Zero, monitor.Status.ActiveRequestDuration);

        clock.Advance(TimeSpan.FromSeconds(3));
        monitor.RefreshElapsed();
        Assert.Equal(TimeSpan.FromSeconds(3), monitor.Status.ActiveRequestDuration);
        Assert.Equal(TimeSpan.FromSeconds(3), monitor.Status.SinceLastActivity);
    }

    [Fact]
    public void ServerUptimeTracksOnlyTheCurrentInstance()
    {
        var clock = new FakeClock();
        using var monitor = new InferenceActivityMonitor(clock: () => clock.UtcNow);

        monitor.ObserveState(ServerState.Running);
        Assert.Equal(TimeSpan.Zero, monitor.Status.ServerUptime);

        clock.Advance(TimeSpan.FromSeconds(10));
        monitor.RefreshElapsed();
        Assert.Equal(TimeSpan.FromSeconds(10), monitor.Status.ServerUptime);

        // A new server instance begins: uptime restarts from the new start.
        monitor.ObserveState(ServerState.Starting);
        Assert.Null(monitor.Status.ServerUptime);

        clock.Advance(TimeSpan.FromSeconds(4));
        monitor.ObserveState(ServerState.Running);
        Assert.Equal(TimeSpan.Zero, monitor.Status.ServerUptime);

        clock.Advance(TimeSpan.FromSeconds(2));
        monitor.RefreshElapsed();
        Assert.Equal(TimeSpan.FromSeconds(2), monitor.Status.ServerUptime);
    }

    [Fact]
    public void CompletedRequestCountingIgnoresDuplicateObservations()
    {
        using var monitor = new InferenceActivityMonitor(clock: () => DateTimeOffset.UtcNow);

        // The same snapshot observed repeatedly must not double-count.
        var first = WithCompletedPhases(1);
        monitor.Observe(first);
        monitor.Observe(first);
        monitor.Observe(first);
        Assert.Equal(1, monitor.Status.CompletedRequests);

        monitor.Observe(WithCompletedPhases(2));
        monitor.Observe(WithCompletedPhases(2));
        Assert.Equal(2, monitor.Status.CompletedRequests);
    }

    [Fact]
    public void DuplicateCompletionMessagesAreSuppressedByTaskAttribution()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // The backend repeats the cumulative timing entry for the same request.
        var line = string.Format(System.Globalization.CultureInfo.InvariantCulture, EvalTimeLineTemplate, 42);
        source.ProcessLine(ServerLogStream.StandardOutput, line);
        source.ProcessLine(ServerLogStream.StandardOutput, line);
        Assert.Equal(1, source.Latest.GenerationStatistics.CompletedPhases);

        // A genuinely different request counts again.
        source.ProcessLine(ServerLogStream.StandardOutput,
            string.Format(System.Globalization.CultureInfo.InvariantCulture, EvalTimeLineTemplate, 43));
        Assert.Equal(2, source.Latest.GenerationStatistics.CompletedPhases);
    }

    [Fact]
    public void StatisticsResetAndServerRestartRebaselineWithoutDecrementing()
    {
        var clock = new FakeClock();
        using var monitor = new InferenceActivityMonitor(clock: () => clock.UtcNow);
        using var source = new LlamaCppTelemetrySource();
        source.TelemetryUpdated += snapshot => monitor.Observe(snapshot);

        source.BeginInstance();
        monitor.ObserveState(ServerState.Running);
        source.ProcessLine(ServerLogStream.StandardOutput,
            string.Format(System.Globalization.CultureInfo.InvariantCulture, EvalTimeLineTemplate, 44));
        Assert.Equal(1, monitor.Status.CompletedRequests);

        // An explicit statistics reset re-baselines the window: the monitor's
        // completed count is never decremented.
        source.ResetStatistics();
        Assert.Equal(0, source.Latest.GenerationStatistics.CompletedPhases);
        Assert.Equal(1, monitor.Status.CompletedRequests);

        source.ProcessLine(ServerLogStream.StandardOutput,
            string.Format(System.Globalization.CultureInfo.InvariantCulture, EvalTimeLineTemplate, 45));
        Assert.Equal(2, monitor.Status.CompletedRequests);

        // A new server instance resets the source's counter; the monitor
        // re-baselines again without decrementing.
        source.BeginInstance();
        Assert.Equal(0, source.Latest.GenerationStatistics.CompletedPhases);
        Assert.Equal(2, monitor.Status.CompletedRequests);

        source.ProcessLine(ServerLogStream.StandardOutput,
            string.Format(System.Globalization.CultureInfo.InvariantCulture, EvalTimeLineTemplate, 46));
        Assert.Equal(3, monitor.Status.CompletedRequests);
    }

    internal sealed class FakeClock
    {
        public DateTimeOffset UtcNow { get; private set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public void Advance(TimeSpan elapsed) => UtcNow += elapsed;
    }
}

/// <summary>
/// Context occupancy presentation: warning bands and safe handling of
/// unavailable or out-of-range measurements.
/// </summary>
public sealed class ContextOccupancyPresentationTests
{
    [Theory]
    [InlineData(null, MetricFormat.OccupancyWarningLevel.None)]
    [InlineData(0.0, MetricFormat.OccupancyWarningLevel.None)]
    [InlineData(79.9, MetricFormat.OccupancyWarningLevel.None)]
    [InlineData(80.0, MetricFormat.OccupancyWarningLevel.Elevated)]
    [InlineData(89.9, MetricFormat.OccupancyWarningLevel.Elevated)]
    [InlineData(90.0, MetricFormat.OccupancyWarningLevel.High)]
    [InlineData(94.9, MetricFormat.OccupancyWarningLevel.High)]
    [InlineData(95.0, MetricFormat.OccupancyWarningLevel.Critical)]
    [InlineData(100.0, MetricFormat.OccupancyWarningLevel.Critical)]
    [InlineData(150.0, MetricFormat.OccupancyWarningLevel.Critical)] // clamped into range
    public void OccupancyWarningThresholdsMatchTheSpecification(double? percent, MetricFormat.OccupancyWarningLevel expected)
    {
        Assert.Equal(expected, MetricFormat.GetOccupancyWarningLevel(percent));
    }

    [Fact]
    public void UnavailableOccupancyIsNeverFabricatedAsZero()
    {
        var dashboard = new DashboardViewModel(new InferenceServerController(
            new InferenceServerSettings
            {
                LlamaServerPath = "/opt/llama/llama-server",
                SelectedModelPath = "/models/test-model.gguf",
                ApiHost = "127.0.0.1",
                ApiPort = 18081,
            },
            new SimulatedProcessRunner(),
            new ManualReadinessProbe(),
            externalScanner: NoExternalProcessScanner.Instance,
            checkPortAvailability: false));

        Assert.False(dashboard.HasContextOccupancy);
        Assert.Equal(MetricFormat.NotAvailable, dashboard.ContextOccupancyPercentText);
        Assert.Equal(MetricFormat.OccupancyWarningLevel.None,
            (MetricFormat.OccupancyWarningLevel)dashboard.ContextOccupancyWarningLevel);
        Assert.Equal(MetricFormat.NotAvailable, dashboard.ContextOccupancyDetailText);
    }
}

/// <summary>
/// Dashboard and Monitoring must display identical telemetry values, formatting
/// and activity states, because both views share the same presentation helpers.
/// </summary>
public sealed class DashboardMonitoringConsistencyTests
{
    private const string InitLine = "initializing, n_slots = 4, n_ctx_slot = 98304, kv_unified = 'true'";
    private const string PromptProcessingLine = "prompt processing, n_tokens = 3478, progress = 1.00, t = 6.41 s / 542.26 tokens per second";
    private const string GenerationLine = "n_gen = 150, tg = 49.56 t/s, tg_3s = 49.89 t/s";
    private const string EvalTimeLineTemplate = "eval time = 3855.20 ms / 192 tokens (20.18 ms per token, 49.54 tokens per second) task {0}";
    private const string PromptEvalLineTemplate = "prompt eval time = 6501.82 ms / 3482 tokens (1.87 ms per token, 535.54 tokens per second) task {0}";
    private const string StopProcessingLine = "stop processing: n_tokens = 57360, truncated = 0";

    private static InferenceServerController CreateController() =>
        new(
            new InferenceServerSettings
            {
                LlamaServerPath = "/opt/llama/llama-server",
                SelectedModelPath = "/models/test-model.gguf",
                ApiHost = "127.0.0.1",
                ApiPort = 18082,
            },
            new SimulatedProcessRunner(),
            new ManualReadinessProbe(),
            externalScanner: NoExternalProcessScanner.Instance,
            checkPortAvailability: false,
            readinessTimeout: TimeSpan.FromSeconds(5),
            readinessPollInterval: TimeSpan.FromMilliseconds(5),
            stopGracePeriod: TimeSpan.FromMilliseconds(50));

    [Fact]
    public void DashboardAndMonitoringDisplayIdenticalTelemetryText()
    {
        using var controller = CreateController();
        using var source = new LlamaCppTelemetrySource();
        var settings = new MonitoringSettings();
        using var activityMonitor = new InferenceActivityMonitor(clock: () => DateTimeOffset.UtcNow);
        source.TelemetryUpdated += snapshot => activityMonitor.Observe(snapshot);
        activityMonitor.ObserveState(ServerState.Running);

        static void Sync(Action action) => action();
        var dashboard = new DashboardViewModel(controller, Sync, telemetry: source, activityMonitor: activityMonitor);
        var monitoring = new MonitoringViewModel(null, Sync, source, settings, activityMonitor);

        source.BeginInstance();
        source.ProcessLine(ServerLogStream.StandardOutput, InitLine);
        source.ProcessLine(ServerLogStream.StandardOutput, PromptProcessingLine);
        source.ProcessLine(ServerLogStream.StandardOutput, GenerationLine);
        source.ProcessLine(ServerLogStream.StandardOutput,
            string.Format(System.Globalization.CultureInfo.InvariantCulture, EvalTimeLineTemplate, 7));
        source.ProcessLine(ServerLogStream.StandardOutput,
            string.Format(System.Globalization.CultureInfo.InvariantCulture, PromptEvalLineTemplate, 7));
        source.ProcessLine(ServerLogStream.StandardOutput, StopProcessingLine);

        // Activity presentation matches exactly.
        Assert.Equal(dashboard.ActivityStateText, monitoring.ActivityStateText);
        Assert.Equal(dashboard.ActivitySlotsText, monitoring.ActivitySlotsText);
        Assert.Equal(dashboard.CompletedRequestsText, monitoring.CompletedRequestsText);
        Assert.Equal(dashboard.ActiveRequestDurationText, monitoring.ActiveRequestDurationText);
        Assert.Equal(dashboard.SinceLastActivityText, monitoring.SinceLastActivityText);
        Assert.Equal(dashboard.ServerUptimeText, monitoring.ServerUptimeText);

        // A completed generation request was counted exactly once in both views.
        Assert.Contains("1 completed request", dashboard.CompletedRequestsText);
        Assert.Equal(dashboard.CompletedRequestsText, monitoring.CompletedRequestsText);

        // Throughput presentation matches; the generation card retains
        // Min/Max/Avg/Last, the prompt card keeps Current and Last only.
        Assert.Equal(dashboard.GenerationMinText, monitoring.GenerationMinText);
        Assert.Equal(dashboard.GenerationMaxText, monitoring.GenerationMaxText);
        Assert.Equal(dashboard.GenerationAvgText, monitoring.GenerationAvgText);
        Assert.Equal(dashboard.GenerationLastText, monitoring.GenerationLastText);
        Assert.Equal(dashboard.PromptCurrentText, monitoring.PromptCurrentText);
        Assert.Equal(dashboard.PromptLastText, monitoring.PromptLastText);
        Assert.NotEqual(MetricFormat.NotAvailable, dashboard.GenerationLastText);
        Assert.NotEqual(MetricFormat.NotAvailable, dashboard.PromptLastText);

        // Context occupancy presentation matches, including the warning band.
        Assert.Equal(dashboard.ContextOccupancyPercentText, monitoring.ContextOccupancyPercentText);
        Assert.Equal(dashboard.ContextOccupancyDetailText, monitoring.ContextOccupancyDetailText);
        Assert.Equal(dashboard.HasContextOccupancy, monitoring.HasContextOccupancy);
        Assert.Equal(dashboard.ContextOccupancyWarningLevel, monitoring.ContextOccupancyWarningLevel);
        Assert.True(dashboard.HasContextOccupancy);

        // 57360 of 98304 tokens is below every warning threshold.
        Assert.Equal(MetricFormat.OccupancyWarningLevel.None,
            (MetricFormat.OccupancyWarningLevel)dashboard.ContextOccupancyWarningLevel);
    }

    [Fact]
    public void PromptProcessingPresentationContainsCurrentAndLastOnly()
    {
        using var source = new LlamaCppTelemetrySource();
        source.BeginInstance();

        // A completed prompt evaluation establishes the Last value while the
        // live phase is idle, so Current is unavailable — never zero.
        source.ProcessLine(ServerLogStream.StandardOutput,
            string.Format(System.Globalization.CultureInfo.InvariantCulture, PromptEvalLineTemplate, 9));

        static void Sync(Action action) => action();
        var dashboard = new DashboardViewModel(new InferenceServerController(
            new InferenceServerSettings
            {
                LlamaServerPath = "/opt/llama/llama-server",
                SelectedModelPath = "/models/test-model.gguf",
                ApiHost = "127.0.0.1",
                ApiPort = 18083,
            },
            new SimulatedProcessRunner(),
            new ManualReadinessProbe(),
            externalScanner: NoExternalProcessScanner.Instance,
            checkPortAvailability: false), Sync, telemetry: source);

        Assert.NotEqual(MetricFormat.NotAvailable, dashboard.PromptLastText);

        // A live prompt processing line makes the Current value available;
        // while the phase is idle Current never fabricates a number.
        Assert.Equal("Idle", dashboard.PromptCurrentText);
        source.ProcessLine(ServerLogStream.StandardOutput, PromptProcessingLine);
        Assert.NotEqual("Idle", dashboard.PromptCurrentText);
    }
}