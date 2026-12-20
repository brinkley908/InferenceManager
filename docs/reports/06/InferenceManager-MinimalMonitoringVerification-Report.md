# InferenceManager — Task 6: Minimal Monitoring Verification Report

- **Date:** 2026-12-17 (UTC)
- **Repository:** . (InferenceManager)
- **Scope:** Verification-only. No production code, configuration or tests were modified. No git operations, no server restart, no driver changes.

## Timestamps

| Event | Timestamp (UTC) |
|---|---|
| Actual start | 2026-12-17T19:54:52.230Z |
| Actual end | 2026-12-17T19:57:17.553Z |
| **Total elapsed** | **~2 min 25 s** |
| `dotnet build -c Release` duration | 8.4 s wall (MSBuild reports 8.19 s) |
| `dotnet test -c Release --no-build` duration | 6.4 s wall (VSTest reports 4 s test duration) |

## Exact commands and results

| Command | Result |
|---|---|
| `dotnet build -c Release` | **Build succeeded. 0 Warning(s), 0 Error(s)** (exit 0) |
| `dotnet test -c Release --no-build` | **Passed! Failed: 0, Passed: 304, Skipped: 0, Total: 304** (exit 0) |

Baseline expectation of 304 passing tests is **met exactly**.

## Verification checklist

| # | Requirement | Result | Evidence |
|---|---|---|---|
| 1 | Minimal suspends optional sampling/parsing (not merely hiding) | **PASS** | `MonitoringSettings.ApplyMode(Minimal)` disables all metrics; `IsGpuSourceNeeded` and `IsAnyTelemetryCollecting` return false unconditionally in Minimal. `HardwareMonitorService.SampleOnceAsync` skips inventory/GPU/host reads entirely; `ServerTelemetryCoordinator.OnLogLine` skips `ProcessLine` entirely. Tests: `MonitoringOptimisationTests.MinimalModeSamplingSkipsAllHardwareQueries` (0 inventory reads, 0 GPU reads, 0 host reads), `MinimalModeSuspendsTelemetryParsingWhileSupervisionContinues` (telemetry source ProcessLineCount stays 0 while supervision continues), `MonitoringBehaviourTests.TelemetryParsingIsSuspendedWhenEveryTelemetryMetricIsDisabled`, `MinimalModeDisablesAllOptionalMonitoringWithoutRestart`. |
| 2 | Remaining collection paths identified and justified | **PASS** | See "Collection paths per mode" below. Remaining paths are essential (output draining prevents pipe-block deadlock and enables supervision) or near-zero-cost in-process loops. |
| 3 | Activity card visible and indicates suspended monitoring | **PASS** | `InferenceActivityCard` has no `IsVisible` binding in DashboardView.axaml (line 89) or MonitoringView.axaml (line 105) — always visible. `InferenceActivityText.StateText(Suspended)` = "Monitoring suspended / telemetry unavailable" with a dedicated amber accent (`#FFB59A3A`). Tests: `InferenceActivityMonitoringTests.MinimalModeSuspendsMonitoringAndStandardModeResumes`, `RunningWithoutTelemetryEvidenceIsSuspendedNotIdle`, `EveryActivityStateHasADefinedAccentBrush`, `SemanticStateGroupsAreDistinguishedByAccent`. |
| 4 | Stale slot/request activity not presented as live | **PASS (core) / DEFECT-1 (UI, minor)** | Core: `LlamaCppTelemetrySource.EndInstance` clears live rates/processing flags; snapshot `ActiveSlots` is null while not collecting; `InferenceActivityMonitor.HasActiveRequest` requires `IsCollecting`. However, see Defect 1: while suspended in Minimal the frozen last snapshot still feeds stale values into two UI surfaces. |
| 5 | Server uptime remains meaningful | **PASS** | Uptime is lifecycle-driven in `InferenceActivityMonitor.ObserveState` (`_serverStartedUtc` set only on `ServerState.Running`, cleared on Starting/Stopping), independent of telemetry mode — it keeps counting in Minimal. Tests: `ServerUptimeTracksOnlyTheCurrentInstance`, `ElapsedDisplaysRefreshDuringPeriodsWithoutTelemetryEvents`. |
| 6 | Standard resumes telemetry without restarting inference | **PASS** | Mode switching only mutates `MonitoringSettings` preferences; the coordinator gates per log line and the sampler checks settings per tick — no process, controller or service restart anywhere. Test `MinimalModeDisablesAllOptionalMonitoringWithoutRestart` asserts Standard restores collection on the same objects. `ResetStatisticsOnModeChange` (default true) cleanly re-baselines statistics on mode change; `StatisticsResetAndServerRestartRebaselineWithoutDecrementing` covers the counter semantics. |
| 7 | Dashboard and Monitoring consistent | **PASS** | Both view models consume the single shared `InferenceActivityMonitor` and `InferenceActivityText` (wired once in `AppServices`); tests `DashboardAndMonitoringDisplayIdenticalTelemetryText` and `DashboardAndMonitoringShareTheSameAccentBrush` enforce identical text/brush. |
| 8 | Stopped, idle, unknown and suspended remain distinct | **PASS** | `InferenceActivityState` keeps Unknown / ServerStopped / AwaitingRequests / Suspended as separate members; `ComputeRunningStateLocked` distinguishes suspended (settings off or no collecting snapshot) from idle. Tests: `InitialStateIsUnknownUntilEvidenceArrives`, `AwaitingRequestsIsDistinctFromServerStopped`, `RunningWithoutTelemetryEvidenceIsSuspendedNotIdle`. |

## Collection paths per mode

| Path | Standard | Performance | Minimal | Justification for Minimal |
|---|---|---|---|---|
| Hardware inventory discovery (`IHardwareInventoryProvider`) | On (cached 60 s) | On | **Suspended** (`IsGpuSourceNeeded` false) | No external process reads; verified 0 reads in test |
| GPU metrics (`IGpuMetricsReader`, nvidia-smi) | On | On | **Suspended** | Verified 0 reads |
| Host resources (`IHostResourceReader`) | On | On | **Suspended** | Verified 0 reads |
| Telemetry parsing (`ServerTelemetryCoordinator.OnLogLine` → `LlamaCppTelemetrySource.ProcessLine`) | On | On | **Suspended** | Verified 0 ProcessLine calls; parser never invoked |
| Process output draining + lifecycle supervision (`InferenceServerController`) | On | On | **On (retained)** | Essential: an undrained pipe would block/deadlock llama.cpp; supervision enables stop/failure detection and manual lifecycle |
| `HardwareMonitorService` timer tick | On | On | **On, but queries nothing** — emits empty snapshots | Near-zero in-process cost; keeps UI reactive with no external I/O. Acceptable, noted for awareness |
| `InferenceActivityMonitor` 1 s tick | On | On | **On** | Required to keep uptime/elapsed displays meaningful during suspension; in-process only |

## Defects found

### DEFECT-1 (minor, UI): stale telemetry snapshot is partially presented while suspended in Minimal

**Evidence (source-level, deterministic):**
- Switching to Minimal suspends parsing at the coordinator, but nothing calls `EndInstance` on the source, so `LlamaCppTelemetrySource.Latest` stays frozen with `IsCollecting = true` and its last slot list.
- `InferenceActivityMonitor.RecomputeLocked` computes `ActiveSlots = _snapshot is { IsCollecting: true } ? _snapshot.ActiveSlots : null` — so while the activity card says "Monitoring suspended", its slots row (`SlotsText`) can still show a stale "N/M" active count from the last pre-suspension snapshot.
- `MonitoringViewModel`: the "Inference slots" section header is bound only to `Slots.Count` (MonitoringView.axaml line 158) and the `ItemsControl` (line 159) has no visibility binding, so slot cards frozen mid-request keep rendering `State = "Processing"` (MonitoringViewModel.cs line 648) indefinitely; `InferenceTelemetryStatusText` (line 389) likewise keeps asserting "Collecting live telemetry — request in flight." because the frozen snapshot still has `IsCollecting = true`.

**Impact:** cosmetic/misleading presentation only — no throughput, context or lifecycle values are fabricated, and the activity card state itself is correct ("Monitoring suspended"). Historical context occupancy is still labelled "Last completed request", so no historical/live conflation occurs.

**Smallest suggested correction (for a future task; not applied here):** in `InferenceActivityMonitor.RecomputeLocked`, report `ActiveSlots`/`ConfiguredSlots` as null when `IsTelemetrySuspended()`; in `MonitoringViewModel`, raise notification for `InferenceTelemetryStatusText`/`ActiveSlotsText` on `OnMonitoringMetricsChanged` and gate the "Inference slots" section on `IsSlotActivityVisible` in addition to `Slots.Count`. A one-line alternative: have the coordinator/source treat the suspension as end-of-collection for display purposes.

## Manual Linux verification steps (left to the user)

1. Build/publish for Linux; start the app with a managed llama.cpp server running.
2. **Standard:** confirm throughput, slots and context occupancy update live; activity card shows "Awaiting requests"/"Generating tokens".
3. **Switch to Minimal (Configuration → monitoring mode):**
   - Expected: activity card immediately shows "Monitoring suspended / telemetry unavailable" (amber); GPU/CPU/throughput/context cards disappear; no `nvidia-smi`/host reads occur (observable via absence of spawned `nvidia-smi`/`free`-style probes); the managed server keeps running and never blocks (send a request — the server still responds and can be stopped manually).
   - Known minor artifact to watch: DEFECT-1 (stale "Processing" slot cards / stale slots row on Monitoring page) — confirm whether it bothers you before deciding on the correction above.
4. **Uptime in Minimal:** the card's uptime keeps advancing (lifecycle-driven).
5. **Switch back to Standard:** telemetry resumes on the live output stream without the server restarting (server PID unchanged, statistics re-baselined per `ResetStatisticsOnModeChange`).
6. **Stop the server:** activity card shows "Server stopped"; slots/status text stop claiming live collection.

No claim is made here of measured monitoring-overhead reduction or live verification — the suspension claims above are backed by the automated tests listed, not by runtime profiling.

## Summary

- Build: **succeeded** (0 warnings, 0 errors). Tests: **304/304 passed** — baseline preserved.
- All eight verification points pass at the core level; one minor UI-level defect (DEFECT-1) is documented with evidence and a smallest suggested correction.
- No code was modified; Task 7 not begun.
