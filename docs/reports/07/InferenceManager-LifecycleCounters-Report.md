# InferenceManager — Task 7: Lifecycle Counter Independence — Completion Report

- Repository: `InferenceManager` (working directory `.`)
- Baseline before task: 313 passing tests (confirmed) — working tree clean at `bcbdc3d`

## Timestamps

| Item | Value (UTC) |
|---|---|
| Task start | 2026-12-17 22:04:26 +00:00 |
| Task end | 2026-12-17 23:36:59 +00:00 |
| Elapsed | ~1 h 32 m 33 s |
| Build duration (final Release solution build, incremental) | ~1.1 s (cold test-project build ~2.8 s) |
| Test duration (full Release suite, 321 tests) | 4.4 s wall clock (runner-reported 3 s) |

## Verified findings per requirement

1. **Reset Statistics must not reset server uptime or completed request counters** — ALREADY CORRECT.
   `LlamaCppTelemetrySource.ResetStatistics` only re-baselines statistics reset time; lifecycle counters
   (`_serverStartedUtc`, `_completedRequests`) are untouched. Pinned by existing tests.
2. **Monitoring mode changes must not reset lifecycle counters** — ALREADY CORRECT.
   `ServerTelemetryCoordinator.OnMonitoringPropertyChanged` resets source *statistics* only when
   `ResetStatisticsOnModeChange` is enabled; lifecycle counters are independent of mode. Pinned by existing tests.
3. **A new server instance must reset lifecycle counters appropriately** — ALREADY CORRECT.
   `BeginInstance` sets `_statisticsResetUtc`/start time; completed counter re-baselines on decrease detection,
   never decrements spuriously. Pinned by existing tests.
4. **Stopping inference must preserve final lifecycle measurements until a new instance starts** — ALREADY CORRECT.
   `EndInstance` preserves last-request statistics; monitor's `ServerUptime` becomes null when stopped (documented
   contract), last completed-request total is retained until the next `BeginInstance`.
5. **Requests completed entirely during monitoring suspension must not be fabricated or presented as accurately counted** — ALREADY CORRECT.
   Suspended-mode lines are routed to `ProcessSuspendedLine`, which retains only the one-time slot configuration;
   completions are dropped, not counted. Now additionally pinned by a new end-to-end regression test (R5).
6. **Active request duration and since-last-activity must not be presented as live measurements during suspension** — **DEFECT — FIXED.**
   `InferenceActivityMonitor.RecomputeLocked` previously computed `ActiveRequestDuration` and `SinceLastActivity`
   from cached evidence even while telemetry was suspended. Fix: both values are suppressed (null) while
   `IsTelemetrySuspended()` is true.
7. **Statistics collection duration must not misleadingly imply active collection during suspension** — **DEFECT — FIXED.**
   `DashboardViewModel.StatisticsWindowText` and `MonitoringViewModel.StatisticsWindowText` previously kept ticking
   from `StatisticsResetUtc` regardless of monitoring state. Fix: both return the not-available placeholder when
   `!_monitoringSettings.IsAnyTelemetryCollecting`.
8. **Dashboard and Monitoring must remain consistent** — VERIFIED CONSISTENT.
   Both view models bind to the shared `InferenceActivityStatus` and now apply the identical `StatisticsWindowText`
   guard and raise the same property-change notification. Pinned by a new regression test.

Preserved as required: throughput reset preferences (`ResetStatisticsOnModeChange`), context capacity retention,
historical occupancy semantics, Minimal monitoring optimisation. No additional polling, no automatic restarts, no
unrelated UI changes.

## Modifications

- `InferenceManager.Core/Telemetry/InferenceActivityMonitor.cs`
  - `RecomputeLocked`: suppresses `ActiveRequestDuration` and `SinceLastActivity` while telemetry monitoring is
	suspended; XML documentation for `InferenceActivityStatus` updated accordingly.
- `InferenceManager.UI/ViewModels/DashboardViewModel.cs`
  - `StatisticsWindowText` returns `MetricFormat.NotAvailable` when no telemetry is being collected;
	`OnMonitoringMetricsChanged` now also raises `OnPropertyChanged(nameof(StatisticsWindowText))`.
- `InferenceManager.UI/ViewModels/MonitoringViewModel.cs`
  - Identical guard and notification change (keeps Dashboard/Monitoring consistent).
- `InferenceManager.Tests/LifecycleCounterIndependenceTests.cs` (new, 8 tests)

## Regression coverage (new tests)

| Test | Requirement |
|---|---|
| `ResetStatisticsPreservesUptimeAndCompletedRequestCounter` | R1 |
| `MonitoringModeChangePreservesUptimeAndCompletedRequestCounter` | R2 |
| `NewInstanceRestartsUptimeWithoutDecrementingCompletedCounter` | R3 |
| `StoppingPreservesFinalLifecycleMeasurementsUntilNewInstance` | R4 |
| `CompletionsDuringSuspensionAreNotFabricatedAsCounted` | R5 (end-to-end) |
| `SuspensionSuppressesLiveElapsedMeasurementsInBothViews` | R6 |
| `StatisticsCollectionDurationIsSuppressedDuringSuspension` | R7 |
| `DashboardAndMonitoringRemainConsistentDuringSuspension` | R8 |

Notes: the end-to-end test disables `SimulatedProcessRunner.AutoEmit` and waits on actual delivery of specific log
lines (rather than counts) because line delivery is asynchronous — a line *written* during suspension may be
*delivered* after monitoring resumes; only deliveries observed after resumption may legitimately be counted.

## Build / test results

- `dotnet build InferenceManager.slnx -c Release` — **succeeded, 0 warnings, 0 errors**.
- `dotnet test -c Release` (full suite) — **321/321 passed** (313 existing preserved + 8 new), 0 failed, 0 skipped.

## Manual Linux acceptance steps

1. Build and launch: `dotnet run -c Release --project InferenceManager.UI` (or the published app on Linux).
2. Start a managed server instance; note Server Uptime and the completed-request counter begin advancing.
3. Switch monitoring to a suspended (Minimal/off) mode; confirm:
   - Active request duration and "since last activity" show the not-available placeholder, not live values.
   - "Statistics collected for …" shows the placeholder.
   - Server Uptime and completed requests are unaffected.
4. With monitoring still suspended, issue requests that complete; confirm they are not fabricated into the
   completed counter when monitoring resumes (counter reflects only deliveries after resumption).
5. Resume Standard monitoring; confirm live elapsed measurements and statistics duration resume normally.
6. Click "Reset Statistics"; confirm uptime and completed-request count are preserved.
7. Stop the server; confirm final lifecycle measurements persist (uptime clears per stopped-state contract);
   start a new instance; confirm uptime restarts and the completed counter is not decremented.
8. Compare Dashboard and Monitoring pages side by side throughout — values must be consistent at all times.
