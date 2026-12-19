using System.ComponentModel;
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
        // No genuine token counts: the detail line is empty (the card hides it),
        // never a standalone em dash.
        Assert.Equal(string.Empty, dashboard.ContextOccupancyOccupiedCapacityText);

        // Before the first completed request the basis reads "No completed request"
        // with no trailing comma or em-dash slot placeholder.
        Assert.Equal("No completed request", dashboard.ContextOccupancyBasisSlotText);
    }

    /// <summary>
    /// Regression test: the measurement basis reflects whether a historical
    /// occupancy measurement exists — "No completed request" before the first
    /// completed request, "Last completed request" once one does — and the slot
    /// identifier is appended only when genuinely available, never as an em-dash
    /// placeholder.
    /// </summary>
    [Theory]
    [InlineData(true, null, "Last completed request")]
    [InlineData(false, null, "No completed request")]
    [InlineData(true, 0, "Last completed request, slot 0")]
    [InlineData(true, 2, "Last completed request, slot 2")]
    [InlineData(false, -1, "No completed request")]
    public void BasisSlotTextOmitsUnavailablePlaceholders(bool hasMeasurement, int? slotId, string expected)
    {
        Assert.Equal(expected, InferenceActivityText.OccupancyBasisSlotText(hasMeasurement, slotId));
    }

    /// <summary>
    /// Regression test: the occupied/capacity detail line is empty exactly while
    /// no genuine token counts exist, and preserves genuine counts otherwise.
    /// </summary>
    [Theory]
    [InlineData(null, null, "")]
    [InlineData(1024L, 98304L, "1,024 / 98,304 tokens")]
    [InlineData(57360L, 98304L, "57,360 / 98,304 tokens")]
    public void OccupiedCapacityDetailLineIsHiddenOnlyWithoutGenuineTokenCounts(long? occupied, long? capacity, string expected)
    {
        Assert.Equal(expected, InferenceActivityText.OccupancyOccupiedCapacityText(occupied, capacity));
    }

    /// <summary>
    /// Regression test: the slot attribution is empty when the backend has not
    /// attributed the measurement to a slot, so callers never render a
    /// placeholder for it.
    /// </summary>
    [Theory]
    [InlineData(null, "")]
    [InlineData(-1, "")]
    [InlineData(0, "slot 0")]
    [InlineData(3, "slot 3")]
    public void SlotTextIsEmptyUnlessGenuinelyAvailable(int? slotId, string expected)
    {
        Assert.Equal(expected, InferenceActivityText.OccupancySlotText(slotId));
    }

    /// <summary>
    /// Regression test (Task 2g): when the first historical occupancy measurement
    /// arrives, both the Dashboard and Monitoring view models must raise a property
    /// change notification for the occupancy basis label and refresh it from
    /// "No completed request" to "Last completed request". This exercises the actual
    /// observable-property notification chain end to end, not just the formatting
    /// helper in isolation.
    /// </summary>
    [Fact]
    public void OccupancyBasisLabelNotifiesWhenHistoricalMeasurementArrives()
    {
        const string InitLine = "initializing, n_slots = 4, n_ctx_slot = 98304, kv_unified = 'true'";
        const string StopProcessingLine = "stop processing: n_tokens = 57360, truncated = 0";

        using var source = new LlamaCppTelemetrySource();

        static void Sync(Action action) => action();
        var dashboard = new DashboardViewModel(new InferenceServerController(
            new InferenceServerSettings
            {
                LlamaServerPath = "/opt/llama/llama-server",
                SelectedModelPath = "/models/test-model.gguf",
                ApiHost = "127.0.0.1",
                ApiPort = 18084,
            },
            new SimulatedProcessRunner(),
            new ManualReadinessProbe(),
            externalScanner: NoExternalProcessScanner.Instance,
            checkPortAvailability: false), Sync, telemetry: source);
        var monitoring = new MonitoringViewModel(null, Sync, source, new MonitoringSettings());

        // Initial state: before any completed request the basis reads
        // "No completed request" in both views.
        Assert.False(dashboard.HasContextOccupancy);
        Assert.False(monitoring.HasContextOccupancy);
        Assert.Equal("No completed request", dashboard.ContextOccupancyBasisSlotText);
        Assert.Equal("No completed request", monitoring.ContextOccupancyBasisSlotText);

        var dashboardNotifications = new List<string?>();
        var monitoringNotifications = new List<string?>();
        ((INotifyPropertyChanged)dashboard).PropertyChanged += (_, e) => dashboardNotifications.Add(e.PropertyName);
        ((INotifyPropertyChanged)monitoring).PropertyChanged += (_, e) => monitoringNotifications.Add(e.PropertyName);

        source.BeginInstance();
        source.ProcessLine(ServerLogStream.StandardOutput, InitLine);
        source.ProcessLine(ServerLogStream.StandardOutput, StopProcessingLine);

        // The basis label notification fires and the label refreshes automatically.
        Assert.Contains(nameof(DashboardViewModel.ContextOccupancyBasisSlotText), dashboardNotifications);
        Assert.Contains(nameof(MonitoringViewModel.ContextOccupancyBasisSlotText), monitoringNotifications);
        Assert.Equal("Last completed request", dashboard.ContextOccupancyBasisSlotText);
        Assert.Equal("Last completed request", monitoring.ContextOccupancyBasisSlotText);

        // The dependent occupancy state is refreshed consistently in both views.
        Assert.True(dashboard.HasContextOccupancy);
        Assert.True(monitoring.HasContextOccupancy);
        Assert.Contains(nameof(DashboardViewModel.HasContextOccupancy), dashboardNotifications);
        Assert.Contains(nameof(MonitoringViewModel.HasContextOccupancy), monitoringNotifications);
        Assert.Equal(dashboard.ContextOccupancyPercentText, monitoring.ContextOccupancyPercentText);
        Assert.Equal(dashboard.ContextOccupancyOccupiedCapacityText, monitoring.ContextOccupancyOccupiedCapacityText);
    }

    /// <summary>
    /// Regression test (Task 2g): a completed request that carries no occupancy
    /// measurement is never described as measured — the basis stays "No completed
    /// request" until a genuine occupancy value arrives, and the genuine slot
    /// identifier is appended only when the backend attributes it.
    /// </summary>
    [Fact]
    public void BasisLabelReflectsMeasurementAvailabilityNotRequestCount()
    {
        const string InitLine = "initializing, n_slots = 4, n_ctx_slot = 98304, kv_unified = 'true'";
        const string StopProcessingLine = "stop processing: n_tokens = 57360, truncated = 0";

        using var source = new LlamaCppTelemetrySource();

        static void Sync(Action action) => action();
        var monitoring = new MonitoringViewModel(null, Sync, source, new MonitoringSettings());

        // No measurement yet: the basis reads "No completed request" regardless of
        // any request accounting.
        Assert.Equal("No completed request", monitoring.ContextOccupancyBasisSlotText);

        source.BeginInstance();
        source.ProcessLine(ServerLogStream.StandardOutput, InitLine);
        source.ProcessLine(ServerLogStream.StandardOutput, StopProcessingLine);

        // A genuine historical measurement arrived: the basis refreshes and any
        // genuine slot attribution is appended, never a placeholder.
        var basis = monitoring.ContextOccupancyBasisSlotText;
        Assert.StartsWith("Last completed request", basis, System.StringComparison.Ordinal);
        Assert.DoesNotContain("—", basis, System.StringComparison.Ordinal);
        Assert.DoesNotContain("No completed request", basis, System.StringComparison.Ordinal);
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
        Assert.Equal("1", dashboard.CompletedRequestsText);
        Assert.Equal("1", monitoring.CompletedRequestsText);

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
        Assert.Equal(dashboard.ContextOccupancyOccupiedCapacityText, monitoring.ContextOccupancyOccupiedCapacityText);
        Assert.Equal(dashboard.ContextOccupancyBasisSlotText, monitoring.ContextOccupancyBasisSlotText);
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

/// <summary>
/// KV cache utilisation presentation: the unavailable measurement shows a large
/// em dash as the primary metric with "Not reported by backend" as smaller
/// secondary text; valid zero and non-zero measurements are preserved.
/// </summary>
public sealed class KvCacheUtilizationPresentationTests
{
    private static MonitoringViewModel CreateViewModel(InferenceTelemetrySnapshot snapshot)
    {
        static void Sync(Action action) => action();
        using var source = new LlamaCppTelemetrySource();
        var settings = new MonitoringSettings();
        using var activityMonitor = new InferenceActivityMonitor(clock: () => DateTimeOffset.UtcNow);
        var monitoring = new MonitoringViewModel(null, Sync, source, settings, activityMonitor);
        monitoring.InferenceTelemetry = snapshot;
        return monitoring;
    }

    [Fact]
    public void UnavailableKvCacheShowsEmDashAndSecondaryMessage()
    {
        var monitoring = CreateViewModel(InferenceTelemetrySnapshot.Empty);

        Assert.Equal(MetricFormat.NotAvailable, monitoring.KvCacheText);
        Assert.Equal("Not reported by backend", monitoring.KvCacheDetail);
    }

    [Fact]
    public void ValidZeroKvCacheMeasurementIsPreserved()
    {
        var monitoring = CreateViewModel(new InferenceTelemetrySnapshot
        {
            KvCacheUtilizationPercent = 0.0,
        });

        Assert.Equal("0 %", monitoring.KvCacheText);
        Assert.Equal("physical memory", monitoring.KvCacheDetail);
    }

    [Fact]
    public void NonZeroKvCacheMeasurementIsPreserved()
    {
        var monitoring = CreateViewModel(new InferenceTelemetrySnapshot
        {
            KvCacheUtilizationPercent = 45.3,
        });

        Assert.Equal("45.3 %", monitoring.KvCacheText);
        Assert.Equal("physical memory", monitoring.KvCacheDetail);
    }
}

/// <summary>
/// Regression tests for the activity status indicator's presentation-only
/// state-to-colour mapping: every inferred activity state has a defined,
/// non-transparent accent; the semantic groups (active, idle, suspended,
/// stopped, error) are distinguishable; a null status is treated as Unknown;
/// and Dashboard and Monitoring share the identical accent brush.
/// </summary>
public sealed class ActivityStatusIndicatorPresentationTests
{
    [Fact]
    public void EveryActivityStateHasADefinedAccentBrush()
    {
        foreach (var state in System.Enum.GetValues<InferenceActivityState>())
        {
            Assert.NotNull(InferenceActivityText.StateAccentBrush(state));
            Assert.NotEqual(default(Avalonia.Media.Color), InferenceActivityText.StateAccentColor(state));

            // Every defined state maps to a fully opaque accent. The cached brush
            // is an immutable (thread-safe) instance; read its colour through the
            // brush interface rather than the thread-bound mutable class.
            var brush = (Avalonia.Media.ISolidColorBrush)InferenceActivityText.StateAccentBrush(state);
            Assert.Equal(255, brush.Color.A);
        }
    }

    [Fact]
    public void CachedAccentBrushesAreImmutableSoTheyAreSafeAcrossThreads()
    {
        // Avalonia binds mutable AvaloniaObjects (such as SolidColorBrush) to the
        // thread that creates them: reading one from a different thread throws
        // "The calling thread cannot access this object because a different
        // thread owns it". xUnit parallelises test classes across threads, so the
        // shared accent brush cache must hold immutable instances, which are
        // safe to read from any thread while keeping reference identity.
        foreach (var state in System.Enum.GetValues<InferenceActivityState>())
        {
            Assert.IsAssignableFrom<Avalonia.Media.IImmutableBrush>(
                InferenceActivityText.StateAccentBrush(state));
        }

        foreach (var status in System.Enum.GetValues<InferenceActivityText.TelemetryCollectionStatus>())
        {
            Assert.IsAssignableFrom<Avalonia.Media.IImmutableBrush>(
                InferenceActivityText.TelemetryCollectionAccentBrush(status));
        }
    }

    [Fact]
    public void SemanticStateGroupsAreDistinguishedByAccent()
    {
        var active = InferenceActivityText.StateAccentColor(InferenceActivityState.Generating);
        Assert.Equal(active, InferenceActivityText.StateAccentColor(InferenceActivityState.ProcessingPrompt));
        Assert.Equal(active, InferenceActivityText.StateAccentColor(InferenceActivityState.PromptAndGeneration));
        Assert.Equal(active, InferenceActivityText.StateAccentColor(InferenceActivityState.AwaitingTelemetry));

        var idle = InferenceActivityText.StateAccentColor(InferenceActivityState.AwaitingRequests);
        var suspended = InferenceActivityText.StateAccentColor(InferenceActivityState.Suspended);
        var stopped = InferenceActivityText.StateAccentColor(InferenceActivityState.ServerStopped);
        var failed = InferenceActivityText.StateAccentColor(InferenceActivityState.Failed);
        var unknown = InferenceActivityText.StateAccentColor(InferenceActivityState.Unknown);

        // The five semantic groups required to be distinguishable are distinct.
        Assert.NotEqual(active, idle);
        Assert.NotEqual(active, suspended);
        Assert.NotEqual(active, stopped);
        Assert.NotEqual(active, failed);
        Assert.NotEqual(idle, suspended);
        Assert.NotEqual(idle, stopped);
        Assert.NotEqual(idle, failed);
        Assert.NotEqual(suspended, stopped);
        Assert.NotEqual(suspended, failed);
        Assert.NotEqual(stopped, failed);
    }

    [Fact]
    public void NullStatusUsesTheUnknownAccentAndBrushesAreCachedPerState()
    {
        Assert.Same(
            InferenceActivityText.StateAccentBrush(InferenceActivityState.Unknown),
            InferenceActivityText.StateAccentBrush(status: null));

        // Cached per state: identical states yield the identical brush instance.
        Assert.Same(
            InferenceActivityText.StateAccentBrush(InferenceActivityState.Generating),
            InferenceActivityText.StateAccentBrush(InferenceActivityState.PromptAndGeneration));
    }

    [Fact]
    public void DashboardAndMonitoringShareTheSameAccentBrush()
    {
        using var controller = new InferenceServerController(
            new InferenceServerSettings
            {
                LlamaServerPath = "/opt/llama/llama-server",
                SelectedModelPath = "/models/test-model.gguf",
                ApiHost = "127.0.0.1",
                ApiPort = 18083,
            },
            new SimulatedProcessRunner(),
            new ManualReadinessProbe(),
            externalScanner: NoExternalProcessScanner.Instance);

        static void Sync(Action action) => action();
        var dashboard = new DashboardViewModel(controller, Sync, telemetry: null, activityMonitor: null);
        var monitoring = new MonitoringViewModel(null, Sync, null, new MonitoringSettings(), null);

        // Empty (Unknown) status: both views render the same neutral accent instance.
        Assert.Same(dashboard.ActivityStateAccentBrush, monitoring.ActivityStateAccentBrush);
    }
}

/// <summary>
/// Regression tests for the colour-coded telemetry collection status indicator on
/// the Monitoring page. The marker follows only verified states: teal while
/// telemetry is collected and the server is idle, blue while telemetry is
/// collected and inference is in flight, amber while collection is suspended
/// (including Minimal mode) and grey when telemetry is unavailable or the server
/// has stopped. There is deliberately no red/failure marker: no reliable
/// telemetry-collection failure state exists in the current telemetry model.
/// The status text always names the state, so meaning never depends on colour.
/// </summary>
public sealed class TelemetryCollectionStatusIndicatorTests
{
    /// <summary>Minimal source so view-model state can be controlled precisely.</summary>
    private sealed class ControllableTelemetrySource : IServerTelemetrySource
    {
        public event Action<InferenceTelemetrySnapshot>? TelemetryUpdated;
        public InferenceTelemetrySnapshot Latest { get; private set; } = InferenceTelemetrySnapshot.Empty;

        public void Publish(InferenceTelemetrySnapshot snapshot)
        {
            Latest = snapshot;
            TelemetryUpdated?.Invoke(snapshot);
        }

        public void ProcessLine(ServerLogStream stream, string text) { }
        public void BeginInstance() { }
        public void ResetStatistics() { }
        public void EndInstance() { }
        public void Dispose() { }
    }

    private static MonitoringViewModel CreateViewModel(ControllableTelemetrySource source, MonitoringSettings settings) =>
        new(null, static action => action(), source, settings, activityMonitor: null);

    private static Avalonia.Media.Color ColorOf(InferenceActivityText.TelemetryCollectionStatus status) =>
        InferenceActivityText.TelemetryCollectionAccentColor(status);

    [Fact]
    public void EveryTelemetryCollectionStatusHasADefinedOpaqueAccent()
    {
        foreach (var status in System.Enum.GetValues<InferenceActivityText.TelemetryCollectionStatus>())
        {
            // Every defined status maps to a fully opaque accent.
            Assert.Equal(255, InferenceActivityText.TelemetryCollectionAccentColor(status).A);
            Assert.NotNull(InferenceActivityText.TelemetryCollectionAccentBrush(status));
        }

        // The four verified states are semantically distinguishable.
        var unavailable = ColorOf(InferenceActivityText.TelemetryCollectionStatus.Unavailable);
        var idle = ColorOf(InferenceActivityText.TelemetryCollectionStatus.CollectingIdle);
        var active = ColorOf(InferenceActivityText.TelemetryCollectionStatus.CollectingActive);
        var suspended = ColorOf(InferenceActivityText.TelemetryCollectionStatus.Suspended);

        Assert.NotEqual(unavailable, idle);
        Assert.NotEqual(unavailable, active);
        Assert.NotEqual(unavailable, suspended);
        Assert.NotEqual(idle, active);
        Assert.NotEqual(idle, suspended);
        Assert.NotEqual(active, suspended);
    }

    [Fact]
    public void TelemetryCollectionAccentsReuseTheExistingActivityPalette()
    {
        // Grey for unavailable matches the stopped-server activity accent; teal
        // for an idle server matches the awaiting-requests accent; blue for
        // in-flight collection matches the starting accent; amber for suspension
        // matches the suspended activity accent.
        Assert.Same(
            InferenceActivityText.TelemetryCollectionAccentBrush(InferenceActivityText.TelemetryCollectionStatus.Unavailable),
            InferenceActivityText.StateAccentBrush(InferenceActivityState.ServerStopped));
        Assert.Same(
            InferenceActivityText.TelemetryCollectionAccentBrush(InferenceActivityText.TelemetryCollectionStatus.CollectingIdle),
            InferenceActivityText.StateAccentBrush(InferenceActivityState.AwaitingRequests));
        Assert.Same(
            InferenceActivityText.TelemetryCollectionAccentBrush(InferenceActivityText.TelemetryCollectionStatus.CollectingActive),
            InferenceActivityText.StateAccentBrush(InferenceActivityState.ServerStarting));
        Assert.Same(
            InferenceActivityText.TelemetryCollectionAccentBrush(InferenceActivityText.TelemetryCollectionStatus.Suspended),
            InferenceActivityText.StateAccentBrush(InferenceActivityState.Suspended));
    }

    [Fact]
    public void MarkerFollowsVerifiedCollectionStatesAndRaisesNotifications()
    {
        var source = new ControllableTelemetrySource();
        var settings = new MonitoringSettings();
        var monitoring = CreateViewModel(source, settings);

        var notifications = new List<string?>();
        ((INotifyPropertyChanged)monitoring).PropertyChanged += (_, e) => notifications.Add(e.PropertyName);

        // Before collection begins: telemetry unavailable — grey.
        Assert.StartsWith("No live inference measurements", monitoring.InferenceTelemetryStatusText);
        Assert.Same(
            InferenceActivityText.TelemetryCollectionAccentBrush(InferenceActivityText.TelemetryCollectionStatus.Unavailable),
            monitoring.InferenceTelemetryStatusAccentBrush);

        // Collecting with no active slots: server idle — teal.
        source.Publish(new InferenceTelemetrySnapshot { IsCollecting = true, ActiveSlots = 0 });
        Assert.Equal("Collecting live telemetry — server idle.", monitoring.InferenceTelemetryStatusText);
        Assert.Same(
            InferenceActivityText.TelemetryCollectionAccentBrush(InferenceActivityText.TelemetryCollectionStatus.CollectingIdle),
            monitoring.InferenceTelemetryStatusAccentBrush);

        // Collecting with an in-flight request: inference active — blue.
        source.Publish(new InferenceTelemetrySnapshot { IsCollecting = true, ActiveSlots = 2 });
        Assert.Equal("Collecting live telemetry — request in flight.", monitoring.InferenceTelemetryStatusText);
        Assert.Same(
            InferenceActivityText.TelemetryCollectionAccentBrush(InferenceActivityText.TelemetryCollectionStatus.CollectingActive),
            monitoring.InferenceTelemetryStatusAccentBrush);

        // Suspension (Minimal mode): amber, whatever the frozen snapshot claims.
        settings.ApplyMode(MonitoringMode.Minimal);
        Assert.Contains("Telemetry monitoring suspended", monitoring.InferenceTelemetryStatusText);
        Assert.Same(
            InferenceActivityText.TelemetryCollectionAccentBrush(InferenceActivityText.TelemetryCollectionStatus.Suspended),
            monitoring.InferenceTelemetryStatusAccentBrush);

        // Returning to Standard restores the live-colour mapping without restart.
        settings.ApplyMode(MonitoringMode.Standard);
        Assert.Same(
            InferenceActivityText.TelemetryCollectionAccentBrush(InferenceActivityText.TelemetryCollectionStatus.CollectingActive),
            monitoring.InferenceTelemetryStatusAccentBrush);

        // The marker updates automatically through the notification chain.
        Assert.Contains(nameof(MonitoringViewModel.InferenceTelemetryStatusAccentBrush), notifications);
        Assert.Contains(nameof(MonitoringViewModel.InferenceTelemetryStatusText), notifications);
    }

    [Fact]
    public void MarkerIsGreyWhenCollectionStopsAfterTheServerStops()
    {
        var source = new ControllableTelemetrySource();
        var monitoring = CreateViewModel(source, new MonitoringSettings());

        source.Publish(new InferenceTelemetrySnapshot { IsCollecting = true, ActiveSlots = 1 });
        Assert.Same(
            InferenceActivityText.TelemetryCollectionAccentBrush(InferenceActivityText.TelemetryCollectionStatus.CollectingActive),
            monitoring.InferenceTelemetryStatusAccentBrush);

        // The managed server instance ends: collection stops — grey.
        source.Publish(new InferenceTelemetrySnapshot { IsCollecting = false, ActiveSlots = null });
        Assert.StartsWith("No live inference measurements", monitoring.InferenceTelemetryStatusText);
        Assert.Same(
            InferenceActivityText.TelemetryCollectionAccentBrush(InferenceActivityText.TelemetryCollectionStatus.Unavailable),
            monitoring.InferenceTelemetryStatusAccentBrush);
    }
}

/// <summary>
/// Regression tests (Task 6a): suspended telemetry presentation. In Minimal mode
/// optional sampling and telemetry parsing are correctly suspended, but the last
/// telemetry snapshot freezes, so presentation must not advertise it as live:
/// the Inference slots section is hidden, stale active/configured slot counts
/// are suppressed (never shown as zero), and the telemetry status no longer
/// claims live collection. Server uptime, lifecycle counters and explicitly
/// labelled historical measurements are preserved, and returning to Standard
/// restores live presentation without restarting inference.
/// </summary>
public sealed class SuspendedTelemetryPresentationTests
{
    private const string InitLine = "initializing, n_slots = 4, n_ctx_slot = 98304, kv_unified = 'true'";
    private const string PromptProcessingLine = "prompt processing, n_tokens = 3478, progress = 1.00, t = 6.41 s / 542.26 tokens per second";
    private const string EvalTimeLineTemplate = "eval time = 3855.20 ms / 192 tokens (20.18 ms per token, 49.54 tokens per second) task {0}";
    private const string PromptEvalLineTemplate = "prompt eval time = 6501.82 ms / 3482 tokens (1.87 ms per token, 535.54 tokens per second) task {0}";
    private const string StopProcessingLine = "stop processing: n_tokens = 57360, truncated = 0";

    // A slot-attributed live generation line: establishes a tracked slot card.
    private const string SlotGenerationLine = "slot print_timing: id 0 | task 8 | n_gen = 150, tg = 49.56 t/s, tg_3s = 49.89 t/s";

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
                ApiPort = 18086,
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

    /// <summary>
    /// Establishes live telemetry evidence: a completed request (lifecycle
    /// counter and explicitly labelled historical measurement) followed by a new
    /// in-flight request (which would otherwise freeze as "Processing").
    /// </summary>
    private static void FeedLiveActivity(LlamaCppTelemetrySource source)
    {
        source.BeginInstance();
        source.ProcessLine(ServerLogStream.StandardOutput, InitLine);
        source.ProcessLine(ServerLogStream.StandardOutput,
            string.Format(System.Globalization.CultureInfo.InvariantCulture, EvalTimeLineTemplate, 7));
        source.ProcessLine(ServerLogStream.StandardOutput,
            string.Format(System.Globalization.CultureInfo.InvariantCulture, PromptEvalLineTemplate, 7));
        source.ProcessLine(ServerLogStream.StandardOutput, StopProcessingLine);
        source.ProcessLine(ServerLogStream.StandardOutput, PromptProcessingLine);
        source.ProcessLine(ServerLogStream.StandardOutput, SlotGenerationLine);
    }

    [Fact]
    public void SuspensionHidesSlotsSectionAndSuppressesStaleCounts()
    {
        using var fixture = new Fixture();
        FeedLiveActivity(fixture.Source);

        // Live baseline: the slots section is shown, the slot pair is presented
        // and the status claims live collection.
        Assert.True(fixture.Monitoring.IsSlotsSectionVisible);
        Assert.True(fixture.Monitoring.Slots.Count > 0);
        Assert.NotEqual(MetricFormat.NotAvailable, fixture.Monitoring.ActivitySlotsText);
        Assert.Equal(fixture.Monitoring.ActivitySlotsText, fixture.Monitoring.ActiveSlotsText);
        Assert.StartsWith("Collecting live telemetry", fixture.Monitoring.InferenceTelemetryStatusText);

        fixture.Settings.ApplyMode(MonitoringMode.Minimal);

        // The frozen slots section is hidden, but the underlying historical data
        // is preserved — not cleared.
        Assert.False(fixture.Monitoring.IsSlotsSectionVisible);
        Assert.True(fixture.Monitoring.Slots.Count > 0);

        // Stale active/configured slot counts are suppressed in both views —
        // never presented as live and never presented as zero.
        Assert.Equal(MetricFormat.NotAvailable, fixture.Monitoring.ActivitySlotsText);
        Assert.Equal(MetricFormat.NotAvailable, fixture.Monitoring.ActiveSlotsText);
        Assert.Equal(MetricFormat.NotAvailable, fixture.Dashboard.ActiveSlotsText);

        // The status no longer claims live collection.
        Assert.DoesNotContain("Collecting live telemetry", fixture.Monitoring.InferenceTelemetryStatusText);
        Assert.Contains("Telemetry monitoring suspended", fixture.Monitoring.InferenceTelemetryStatusText);

        // Essential evidence is preserved: server uptime, the completed-request
        // counter and the shared suspended activity state stay consistent.
        Assert.NotEqual(MetricFormat.NotAvailable, fixture.Monitoring.ServerUptimeText);
        Assert.Equal("1", fixture.Monitoring.CompletedRequestsText);
        Assert.Equal("Monitoring suspended / telemetry unavailable", fixture.Monitoring.ActivityStateText);
        Assert.Equal(fixture.Monitoring.ActivityStateText, fixture.Dashboard.ActivityStateText);

        // Explicitly labelled historical measurements remain available.
        Assert.StartsWith("Last completed request", fixture.Monitoring.ContextOccupancyBasisSlotText, System.StringComparison.Ordinal);
    }

    [Fact]
    public void SuspensionRaisesPropertyChangedForSuspendedPresentation()
    {
        using var fixture = new Fixture();
        FeedLiveActivity(fixture.Source);

        var monitoringNotifications = new List<string?>();
        var dashboardNotifications = new List<string?>();
        ((INotifyPropertyChanged)fixture.Monitoring).PropertyChanged += (_, e) => monitoringNotifications.Add(e.PropertyName);
        ((INotifyPropertyChanged)fixture.Dashboard).PropertyChanged += (_, e) => dashboardNotifications.Add(e.PropertyName);

        fixture.Settings.ApplyMode(MonitoringMode.Minimal);

        Assert.Contains(nameof(MonitoringViewModel.IsSlotsSectionVisible), monitoringNotifications);
        Assert.Contains(nameof(MonitoringViewModel.InferenceTelemetryStatusText), monitoringNotifications);
        Assert.Contains(nameof(MonitoringViewModel.ActivitySlotsText), monitoringNotifications);
        Assert.Contains(nameof(MonitoringViewModel.ActiveSlotsText), monitoringNotifications);
        Assert.Contains(nameof(DashboardViewModel.ActiveSlotsText), dashboardNotifications);

        // The values behind the notifications are the suppressed ones.
        Assert.False(fixture.Monitoring.IsSlotsSectionVisible);
        Assert.Equal(MetricFormat.NotAvailable, fixture.Monitoring.ActivitySlotsText);
    }

    [Fact]
    public void ReturningToStandardRestoresLivePresentationWithoutRestart()
    {
        using var fixture = new Fixture();
        FeedLiveActivity(fixture.Source);
        var lifecycleStateBefore = fixture.Controller.State;

        var monitoringNotifications = new List<string?>();
        ((INotifyPropertyChanged)fixture.Monitoring).PropertyChanged += (_, e) => monitoringNotifications.Add(e.PropertyName);

        fixture.Settings.ApplyMode(MonitoringMode.Minimal);
        Assert.False(fixture.Monitoring.IsSlotsSectionVisible);
        Assert.Equal("Monitoring suspended / telemetry unavailable", fixture.Monitoring.ActivityStateText);

        // Switching back to Standard restores the live presentation on the same
        // objects: no inference restart, no cleared history.
        fixture.Settings.ApplyMode(MonitoringMode.Standard);

        Assert.Equal(lifecycleStateBefore, fixture.Controller.State);
        Assert.True(fixture.Monitoring.IsSlotsSectionVisible);
        Assert.NotEqual(MetricFormat.NotAvailable, fixture.Monitoring.ActivitySlotsText);
        Assert.NotEqual(MetricFormat.NotAvailable, fixture.Dashboard.ActiveSlotsText);
        Assert.StartsWith("Collecting live telemetry", fixture.Monitoring.InferenceTelemetryStatusText);
        Assert.DoesNotContain("suspended", fixture.Monitoring.ActivityStateText, System.StringComparison.OrdinalIgnoreCase);
        Assert.Equal("1", fixture.Monitoring.CompletedRequestsText);

        // The resumption is signalled through the property notification chain.
        Assert.Contains(nameof(MonitoringViewModel.IsSlotsSectionVisible), monitoringNotifications);
        Assert.Contains(nameof(MonitoringViewModel.InferenceTelemetryStatusText), monitoringNotifications);
    }

    [Fact]
    public void OffSlotActivityMetricHidesSlotsSection()
    {
        using var fixture = new Fixture();
        FeedLiveActivity(fixture.Source);

        Assert.True(fixture.Monitoring.IsSlotsSectionVisible);

        var monitoringNotifications = new List<string?>();
        ((INotifyPropertyChanged)fixture.Monitoring).PropertyChanged += (_, e) => monitoringNotifications.Add(e.PropertyName);

        // Switching the SlotActivity metric off (including the legacy Hidden
        // value, which now behaves as off) must also hide the whole slots
        // section: heading and cards share IsSlotsSectionVisible, so frozen
        // cards are never presented.
        fixture.Settings.SetState(MonitoringMetric.SlotActivity, MonitoringMetricState.Hidden);

        Assert.False(fixture.Monitoring.IsSlotsSectionVisible);
        // The historical data is preserved, not cleared.
        Assert.True(fixture.Monitoring.Slots.Count > 0);
        Assert.Contains(nameof(MonitoringViewModel.IsSlotsSectionVisible), monitoringNotifications);

        // Restoring the display preference brings the section back.
        fixture.Settings.SetState(MonitoringMetric.SlotActivity, MonitoringMetricState.Displayed);

        Assert.True(fixture.Monitoring.IsSlotsSectionVisible);
    }
}