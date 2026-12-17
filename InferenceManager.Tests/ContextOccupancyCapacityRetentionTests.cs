using System.Diagnostics;
using InferenceManager.Core;
using InferenceManager.Infrastructure.LlamaCpp;
using InferenceManager.UI.ViewModels;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Regression tests for Task 6c: the per-slot context capacity announced by the
/// backend exactly once at start-up must survive monitoring mode transitions and
/// statistics resets within the same server instance, and must never leak into a
/// new server instance. When the occupied count is known but the capacity is
/// not, both views present it explicitly ("—", "N tokens · Capacity
/// unavailable", "Last completed request, slot N") instead of mislabelling the
/// measurement as absent.
/// </summary>
public sealed class ContextOccupancyCapacityRetentionTests
{
    private const string InitLine = "initializing, n_slots = 4, n_ctx_slot = 98304, kv_unified = 'true'";
    private const string StopProcessingLine = "stop processing: n_tokens = 20723, truncated = 0";
    private const string SlotReleaseLine = "slot release: id 0 | task 2196 | stop processing: n_tokens = 20723, truncated = 0";

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = Stopwatch.StartNew();
        while (!condition() && deadline.Elapsed < timeout)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "Condition was not met within the timeout.");
    }

    private static InferenceServerController CreateController(MonitoringSettings settings, ManualReadinessProbe probe, SimulatedProcessRunner runner) =>
        new(
            new InferenceServerSettings
            {
                LlamaServerPath = "/opt/llama/llama-server",
                SelectedModelPath = "/models/test-model.gguf",
                ApiHost = "127.0.0.1",
                ApiPort = 18090,
                Monitoring = settings,
            },
            runner,
            probe,
            externalScanner: NoExternalProcessScanner.Instance,
            checkPortAvailability: false,
            readinessTimeout: TimeSpan.FromSeconds(5),
            readinessPollInterval: TimeSpan.FromMilliseconds(5),
            stopGracePeriod: TimeSpan.FromMilliseconds(50));

    /// <summary>
    /// A statistics reset is a pure measurement-window operation: the verified
    /// per-slot capacity of the running server instance is never discarded by
    /// it, so the occupancy percentage remains available afterwards.
    /// </summary>
    [Fact]
    public void CapacitySurvivesStatisticsResetWithinSameInstance()
    {
        using var source = new LlamaCppTelemetrySource();

        source.BeginInstance();
        source.ProcessLine(ServerLogStream.StandardOutput, InitLine);
        source.ProcessLine(ServerLogStream.StandardOutput, StopProcessingLine);

        Assert.Equal(98304L, source.Latest.PerSlotContextCapacityTokens);
        Assert.NotNull(source.Latest.LastContextUtilizationPercent);

        source.ResetStatistics();

        Assert.Equal(98304L, source.Latest.PerSlotContextCapacityTokens);
        Assert.Equal(20723L, source.Latest.LastContextTokensOccupied);
        Assert.NotNull(source.Latest.LastContextUtilizationPercent);
    }

    /// <summary>
    /// Standard → Minimal → Standard monitoring mode transitions never lose the
    /// verified capacity of the running server instance, even though the mode
    /// change triggers an automatic statistics reset.
    /// </summary>
    [Fact]
    public async Task CapacitySurvivesMonitoringModeTransitions()
    {
        var settings = new MonitoringSettings();
        var runner = new SimulatedProcessRunner();
        var probe = new ManualReadinessProbe();
        using var controller = CreateController(settings, probe, runner);
        using var source = new LlamaCppTelemetrySource();
        using var coordinator = new ServerTelemetryCoordinator(controller, source, settings);

        probe.IsReady = true;
        await controller.StartAsync();
        Assert.Equal(ServerState.Running, controller.State);

        // The one-time capacity line arrives while collection is active.
        runner.LaunchedProcesses[0].WriteOutput(InitLine);
        await WaitUntilAsync(() => source.Latest.PerSlotContextCapacityTokens is not null, TimeSpan.FromSeconds(10));
        Assert.Equal(98304L, source.Latest.PerSlotContextCapacityTokens);

        // Transition to Minimal suspends collection and resets statistics...
        settings.ApplyMode(MonitoringMode.Minimal);
        Assert.Equal(98304L, source.Latest.PerSlotContextCapacityTokens);

        // ...and returning to Standard keeps the verified capacity: a completed
        // request immediately yields a percentage without any restart.
        settings.ApplyMode(MonitoringMode.Standard);
        source.ProcessLine(ServerLogStream.StandardOutput, StopProcessingLine);
        Assert.Equal(98304L, source.Latest.PerSlotContextCapacityTokens);
        Assert.NotNull(source.Latest.LastContextUtilizationPercent);
    }

    /// <summary>
    /// The observed Linux defect: when the application starts in Minimal mode,
    /// the start-up line announcing n_ctx_slot is dropped while suspended and
    /// the capacity is lost for the whole instance lifetime. The source now
    /// retains the one-time server configuration even while suspended, so the
    /// percentage becomes available as soon as collection resumes.
    /// </summary>
    [Fact]
    public async Task CapacityAnnouncedWhileSuspendedIsAvailableAfterReturningToStandard()
    {
        var settings = new MonitoringSettings();
        settings.ApplyMode(MonitoringMode.Minimal);

        var runner = new SimulatedProcessRunner();
        var probe = new ManualReadinessProbe();
        using var controller = CreateController(settings, probe, runner);
        using var source = new LlamaCppTelemetrySource();
        using var coordinator = new ServerTelemetryCoordinator(controller, source, settings);

        probe.IsReady = true;
        await controller.StartAsync();
        Assert.Equal(ServerState.Running, controller.State);

        // The one-time capacity line arrives while every telemetry metric is
        // suspended: it must still be captured, not dropped.
        runner.LaunchedProcesses[0].WriteOutput(InitLine);
        await WaitUntilAsync(() => source.Latest.PerSlotContextCapacityTokens is not null, TimeSpan.FromSeconds(10));
        Assert.Equal(98304L, source.Latest.PerSlotContextCapacityTokens);

        // Returning to Standard: a completed request now yields a percentage.
        settings.ApplyMode(MonitoringMode.Standard);
        source.ProcessLine(ServerLogStream.StandardOutput, StopProcessingLine);
        Assert.NotNull(source.Latest.LastContextUtilizationPercent);
    }

    /// <summary>
    /// Stale capacity never leaks into a new server instance: BeginInstance
    /// clears every measurement from the previous instance, including the
    /// verified per-slot context capacity.
    /// </summary>
    [Fact]
    public void NewServerInstanceNeverCarriesStaleCapacity()
    {
        using var source = new LlamaCppTelemetrySource();

        source.BeginInstance();
        source.ProcessLine(ServerLogStream.StandardOutput, InitLine);
        Assert.Equal(98304L, source.Latest.PerSlotContextCapacityTokens);

        source.BeginInstance();
        Assert.Null(source.Latest.PerSlotContextCapacityTokens);
        Assert.Null(source.Latest.LastContextUtilizationPercent);
    }

    /// <summary>
    /// Occupied tokens without a known capacity are presented explicitly in
    /// both views — never as "No completed request", never as a fabricated
    /// percentage: percentage "—", "20,723 tokens · Capacity unavailable",
    /// "Last completed request, slot 0".
    /// </summary>
    [Fact]
    public void OccupiedWithoutCapacityPresentsExplicitlyInBothViews()
    {
        using var source = new LlamaCppTelemetrySource();

        static void Sync(Action action) => action();
        var dashboard = new DashboardViewModel(CreateController(new MonitoringSettings(), new ManualReadinessProbe(), new SimulatedProcessRunner()), Sync, telemetry: source);
        var monitoring = new MonitoringViewModel(null, Sync, source, new MonitoringSettings());

        // Only a completed-request measurement: the capacity was never announced.
        source.BeginInstance();
        source.ProcessLine(ServerLogStream.StandardOutput, SlotReleaseLine);

        // Percentage is unavailable in both views; the progress bar stays hidden.
        Assert.Equal(MetricFormat.NotAvailable, monitoring.ContextOccupancyPercentText);
        Assert.Equal(MetricFormat.NotAvailable, dashboard.ContextOccupancyPercentText);
        Assert.False(monitoring.HasContextOccupancy);
        Assert.False(dashboard.HasContextOccupancy);

        // The occupied count is stated with an explicit capacity note, identically
        // in both views, and the measurement basis no longer mislabels the
        // genuine completed request as absent.
        Assert.Equal("20,723 tokens · Capacity unavailable", monitoring.ContextOccupancyOccupiedCapacityText);
        Assert.Equal(dashboard.ContextOccupancyOccupiedCapacityText, monitoring.ContextOccupancyOccupiedCapacityText);
        Assert.Equal("Last completed request, slot 0", monitoring.ContextOccupancyBasisSlotText);
        Assert.Equal(dashboard.ContextOccupancyBasisSlotText, monitoring.ContextOccupancyBasisSlotText);
    }
}