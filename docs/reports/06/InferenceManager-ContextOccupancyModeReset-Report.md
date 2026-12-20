# InferenceManager — Task 6c Report: Context Occupancy After Monitoring Mode Changes

## Timing
- Start timestamp (actual): 2026-12-17 21:12:17 UTC
- End timestamp (actual): 2026-12-17 21:54:59 UTC
- Elapsed: approximately 42 minutes 42 seconds
- Build duration (Release, full build of InferenceManager.slnx): 6.9 seconds
- Test duration (full suite, Release, no-build run): 4.9 seconds (xUnit run itself: 3 s)

## Git checkpoint
- HEAD at start and end: 3fd02a8 "Correct suspended telemetry presentation and inference slot visibility"
- Working tree was clean at start; all prior work preserved. Nothing committed, published, or pushed by this task.

## Verified root cause
Observed after Standard -> Minimal -> Standard on Linux: occupied tokens shown (20,723) but percentage "unavailable", occupancy percentage permanently lost, and the label wrongly read "No completed request, slot 0".

Two distinct defects, both verified by code reading:

1. Capacity loss (primary). The per-slot context capacity (n_ctx_slot) is announced by llama.cpp exactly once, in the server start-up line "initializing, n_slots = 4, n_ctx_slot = N, kv_unified = ...", and is never repeated. ServerTelemetryCoordinator.OnLogLine dropped every output line entirely while telemetry was suspended (Minimal mode, or any state where no telemetry metric was collecting). If the start-up line arrived during a suspension window (server started/restarted while Minimal, or the app opened in Minimal), the capacity was lost for the entire lifetime of the server instance: returning to Standard could never restore it.
   - Clarification: statistics reset was NOT the discarding mechanism. LlamaCppTelemetrySource.ResetStatistics never cleared _perSlotContextCapacity (verified); only BeginInstance (a new server instance) clears it, which is the intended behavior.
2. Presentation conflation. Both MonitoringViewModel and DashboardViewModel derived the measurement-basis label from HasContextOccupancy, which is capacity-dependent (LastContextUtilizationPercent requires capacity). With occupied tokens known but capacity null, the label incorrectly claimed "No completed request", conflating completed-request detection with percentage availability.

## Fix
- IServerTelemetrySource (InferenceManager.Core/Telemetry/InferenceTelemetryModels.cs): added default interface method ProcessSuspendedLine(stream, text) (no-op default, so existing test doubles are unaffected). Sources may retain configuration announced while collection is suspended.
- ServerTelemetryCoordinator (InferenceManager.Core/Telemetry/ServerTelemetryCoordinator.cs): while telemetry is suspended, lines are now offered to the source via ProcessSuspendedLine instead of being dropped. No additional polling; live collection is unchanged.
- LlamaCppTelemetryParser (InferenceManager.Infrastructure.LlamaCpp): added lightweight static ParseSlotsConfiguration(line) that extracts only the one-time server configuration (n_slots, n_ctx_slot, kv_unified) at negligible cost.
- LlamaCppTelemetrySource: implemented ProcessSuspendedLine: parses only the server configuration, applies it to the running instance (guarded by the disposed/_collecting checks) and rebuilds/raises the snapshot. Per-slot capacity therefore survives any monitoring mode transition within the same server instance, and is never carried into a new instance (BeginInstance still clears it).
- InferenceActivityText.OccupancyOccupiedCapacityText (InferenceManager.UI/ViewModels): when occupied tokens are known but capacity is unavailable, renders "20,723 tokens · Capacity unavailable" instead of hiding the measurement.
- MonitoringViewModel.ContextOccupancyBasisSlotText and DashboardViewModel.ContextOccupancyBasisSlotText: completed-request detection now derives from the occupied-token measurement (LastContextTokensOccupied), separated from percentage availability (HasContextOccupancy). The label now correctly reads "Last completed request, slot 0" when a measurement exists; the percentage still shows "—" and the progress bar stays hidden while capacity is unknown, and the full percentage/bar/threshold presentation is retained whenever both measurements exist.
- Dashboard/Monitoring parity preserved: both views consume the identical shared helpers (InferenceActivityText/MetricFormat).

## Modified files
1. InferenceManager.Core/Telemetry/InferenceTelemetryModels.cs
2. InferenceManager.Core/Telemetry/ServerTelemetryCoordinator.cs
3. InferenceManager.Infrastructure.LlamaCpp/LlamaCppTelemetryParser.cs
4. InferenceManager.Infrastructure.LlamaCpp/LlamaCppTelemetrySource.cs
5. InferenceManager.UI/ViewModels/InferenceActivityText.cs
6. InferenceManager.UI/ViewModels/MonitoringViewModel.cs
7. InferenceManager.UI/ViewModels/DashboardViewModel.cs
8. InferenceManager.Tests/ContextOccupancyCapacityRetentionTests.cs (new)

## New regression tests (5)
File: InferenceManager.Tests/ContextOccupancyCapacityRetentionTests.cs
- CapacitySurvivesStatisticsResetWithinSameInstance — statistics reset never discards verified capacity or the derived percentage.
- CapacitySurvivesMonitoringModeTransitions — capacity survives Standard -> Minimal -> Standard (with the automatic statistics reset on mode change).
- CapacityAnnouncedWhileSuspendedIsAvailableAfterReturningToStandard — reproduces the Linux defect (app starts in Minimal; start-up capacity line arrives while suspended) and verifies the percentage becomes available after returning to Standard, without restart.
- NewServerInstanceNeverCarriesStaleCapacity — BeginInstance always clears stale capacity; nothing leaks across server instances.
- OccupiedWithoutCapacityPresentsExplicitlyInBothViews — occupied-without-capacity presents identically in Dashboard and Monitoring: percentage "—", "20,723 tokens · Capacity unavailable", "Last completed request, slot 0".

## Test results
- Full suite (Release): Passed: 313, Failed: 0, Skipped: 0, Total: 313 (308 pre-existing tests preserved and passing; 5 new).
- Build: succeeded, 0 warnings, 0 errors (Release).

## Constraints honored
- No assumption that configured context equals actual backend capacity; only backend-announced capacity is used.
- No additional polling; live context collection unchanged.
- Not published, not committed, no inference restart, Task 7 not started.
