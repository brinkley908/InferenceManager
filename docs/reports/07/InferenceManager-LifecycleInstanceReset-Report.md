# InferenceManager — Task 7a: Server Instance Lifecycle Reset

- **Date (UTC):** 2026-12-18
- **Working directory:** `.`
- **Scope:** Fix the post-restart defect where a new server instance inherited the previous instance's completed-request count and last-activity measurement. All existing uncommitted Task 7 changes preserved.

## Timings

| Event | Time (UTC) |
| --- | --- |
| Task started | 2026-12-18T12:26:23Z |
| Release build (test project) succeeded — 0 warnings, 0 errors | 2026-12-18T12:35:26Z |
| Full suite (with fix) — **324 passed / 0 failed** | 2026-12-18T12:35:36Z |
| Negative control: fix temporarily disabled, regression tests failed as expected | 2026-12-18T12:35:5xZ |
| Final Release build + full suite — **324 passed / 0 failed** | 2026-12-18T12:36:13Z |

## Observed defect (Linux acceptance)

After a server restart:

- Server uptime: 21 s — **correct** (uptime already restarted).
- Completed requests: 1 — **incorrect**, carried over from the previous instance.
- Since last activity: 4 m 14 s — **incorrect**, measured from the previous instance's last activity.
- Context occupancy and throughput: correctly reset by the telemetry source.

## Root cause

The defect was in `InferenceManager.Core\Telemetry\InferenceActivityMonitor.cs`, not in the telemetry source or the lifecycle wiring:

1. **Completed requests:** the monitor accumulates `_completedRequests` from telemetry snapshot increases and re-baselines (never decrements) its baseline when the source's `CompletedPhases` decreases. A statistics reset and a new instance both produce a decrease, and the telemetry channel alone cannot distinguish them — so the "never decrement" policy deliberately preserved the previous instance's count. No component ever told the monitor that a *new instance* had begun, so `CompletedRequests` never returned to zero after a restart.
2. **Since last activity:** `_lastActivityUtc` is set whenever telemetry shows an in-flight request and is never cleared. After a restart it still held the previous instance's last-activity timestamp, so the display kept growing from the old instance's moment (the 4 m 14 s reading).
3. **Why the lifecycle path was not the culprit:** the real controller path is correct — both manual Stop → Start and Restart run `StopCoreAsync` (`Stopping → Stopped`) followed by `StartCoreAsync`, which always emits `SetState(ServerState.Starting)` before `Running` (`InferenceServerController.cs`). `ServerTelemetryCoordinator` correctly calls `source.BeginInstance()` on Starting/Running, and `LlamaCppTelemetrySource.BeginInstance()` correctly clears its statistics window. The monitor simply ignored the `Starting` transition for request-scoped state.

### Why existing automated tests passed despite the runtime failure

- `LifecycleCounterIndependenceTests.NewInstanceRestartsUptimeWithoutDecrementingCompletedCounter` drove the real lifecycle sequence (`ObserveState(Starting)` → `ObserveState(Running)`) but **asserted the buggy behavior as the spec**: it expected the completed counter to stay at 2 across a restart ("never decremented"). The test codified the defect.
- `InferenceActivityMonitoringTests.StatisticsResetAndServerRestartRebaselineWithoutDecrementing` simulated a "server restart" through the **telemetry channel only** (`source.BeginInstance()` without a lifecycle transition), where the never-decrement policy is intentional and correct — so it never exercised the actual notification path that carries the new-instance signal.
- No test asserted that `CompletedRequests` returns to 0 or that `SinceLastActivity` becomes null when a new instance begins; the only lifecycle-channel assertion in the suite encoded the wrong expectation.

## Changes

### `InferenceManager.Core\Telemetry\InferenceActivityMonitor.cs` (fix)

- `ObserveState` now captures the previous lifecycle state and, when a new server instance begins, clears all instance-scoped request tracking via `ResetInstanceScopedTrackingLocked()`: completed-request count and baseline, last-activity timestamp, in-flight request start, and the previous instance's stale telemetry snapshot.
- New-instance detection (`IsNewInstanceBegin`): `Starting` is the authoritative signal — the controller emits it for **every** launch (manual Start, Restart, post-failure recovery). A `Running` transition from any non-running state is also treated defensively as a new instance. `Starting → Running` is one instance, so Running after Starting does not double-reset.
- Statistics resets and monitoring-mode changes still never touch these counters (they flow through the telemetry/settings channels, which do not trigger the reset); uptime semantics unchanged; final values are preserved while stopped (reset occurs only when the *next* instance begins).
- Doc comments updated to the corrected semantics (`CompletedRequests`, `SinceLastActivity`, `Observe`).

### `InferenceManager.Tests\LifecycleCounterIndependenceTests.cs`

- Corrected the test that encoded the defect: `NewInstanceRestartsUptimeWithoutDecrementingCompletedCounter` → `NewInstanceResetsUptimeAndInstanceScopedRequestTracking`, now asserting the completed count returns to 0 at `Starting` and counts only the new instance's completions.
- Added three regression tests reproducing the **actual controller notification sequence** through the real `InferenceServerController`, `ServerTelemetryCoordinator` and `LlamaCppTelemetrySource` (coordinator subscribed before the monitor, mirroring app wiring):
  - `ManualStopThenStartResetsInstanceScopedRequestTracking` — full Stop → Start; asserts final values preserved while stopped, then `CompletedRequests == 0`, `SinceLastActivity == null` after the new instance begins, and only new completions counted.
  - `RestartResetsInstanceScopedRequestTracking` — single `RestartAsync`; same reset assertions.
  - `InstanceResetPreservesLifecycleCountersAcrossStatisticsResetAndModeChange` — lifecycle counters survive a statistics reset and Minimal/Standard mode transitions, and a subsequent restart still resets instance-scoped tracking.

### Preserved uncommitted Task 7 changes (untouched)

- Suspension suppression of live elapsed measurements (`RecomputeLocked`) and `StatisticsWindowText` suppression in both viewmodels, plus the rest of the Task 7 test file.

## Test results

- **Before fix (negative control):** with the reset disabled, the lifecycle tests failed exactly as the acceptance described (e.g. `RestartResetsInstanceScopedRequestTracking`: Expected 0, Actual 2), proving the tests reproduce the defect.
- **After fix:** Release build 0 warnings / 0 errors; full suite **324 passed, 0 failed, 0 skipped** (321 existing tests preserved — all still present and passing, one with its incorrect expectation corrected and renamed — plus 3 new regression tests).

## Acceptance criteria

- [x] Root cause identified (monitor ignored the lifecycle new-instance signal; tests encoded the wrong expectation).
- [x] Manual Stop → Start resets completed requests, previous-activity timestamps and request tracking.
- [x] Restart resets the same state (single controller path, verified by test).
- [x] Lifecycle counters preserved across statistics resets and monitoring-mode changes (verified by test).
- [x] Final historical values preserved while stopped (verified by test).
- [x] Focused regression tests reproduce the actual lifecycle notification sequence.
- [x] All 321 existing tests preserved; full Release suite green (324/324).

## Report verification

- Report written directly to `$env:USERPROFILE\Downloads\InferenceManager-LifecycleInstanceReset-Report.md`.
- Not published, not committed; inference server not restarted; Task 8 not started.
