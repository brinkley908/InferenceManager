# InferenceManager — Task 9c.2c: Persistent Sensor Reliability Indicators

## Timing

- Agent start: 2026-12-19T18:57:35Z (task dispatch)
- Agent end: 2026-12-19T19:05:49Z
- Elapsed agent time: ~8 minutes
- Independent Atlas review: pending (work stopped for review as instructed)

## Root cause

Confirmed exactly as diagnosed, in `InferenceManager.UI/ViewModels/MonitoringViewModel.cs`:

1. **`RebuildGpuCards()`** — when the GPU count was unchanged it updated existing cards via `GpuCardModel.UpdateFrom()` and returned **without reapplying monitoring preferences** (`RefreshGpuCardVisibility()` was only called on the rebuild path). The steady state on a live system is exactly this unchanged-count path, so every sampling cycle wiped the indicators.
2. **`GpuCardModel.UpdateFrom()`** — unconditionally overwrote `Fan`, `Temperature` and `Power` with freshly formatted plain strings (`MetricFormat.FormatFanSpeed(...)` etc.), discarding any previously appended reliability suffix.
3. **`GpuCardModel.ApplyMonitoringSettings()`** — built the flagged text by appending `" (sensor unreliable)"` to the *previous* display string (`Fan + " (sensor unreliable)"`). This was not idempotent: repeated application would have accumulated duplicate suffixes, and clearing the flag could never remove the suffix once appended (the plain branch reformatted from the stored latest measurement, but only when the flag was already false).

Net effect: marking an RTX 3070 fan unreliable in Configuration showed the warning briefly, then the very next hardware sample (same GPU count → in-place update path) removed it, and the Monitoring page displayed plain 0 %.

## Correction

All changes confined to `GpuCardModel` and `RebuildGpuCards` in `MonitoringViewModel.cs`:

1. **Idempotent sensor formatting (single formatting path).** Added `FormatSensorReadings()`, the one place temperature/power/fan display strings are derived. It always formats from the latest underlying measurement (`LatestTemperatureCelsius`, `LatestPowerWatts`, `LatestFanPercent`) and the current reliability preference via a `SensorText(value, unreliable)` helper that appends the suffix to the *freshly formatted* string — never to an already-suffixed one. Repeated application therefore always yields exactly one suffix, and clearing the flag immediately restores the plain reading.
2. **`ApplyMonitoringSettings()`** now stores the settings reference and delegates all sensor text to `FormatSensorReadings()` (visibility flags were already idempotent assignments and are unchanged).
3. **`UpdateFrom()`** now routes its temperature/power/fan text through `FormatSensorReadings()` instead of plain `MetricFormat` calls, so reliability indicators survive every hardware sampling cycle even on the unchanged-GPU-count in-place path.
4. **`RebuildGpuCards()`** now calls `RefreshGpuCardVisibility()` after the in-place update loop, reapplying preferences after updating existing cards (defence in depth; also keeps row visibility in sync).

Requirements coverage:

- (1) Indicators survive every sampling cycle — yes (tests 2, 6).
- (2) Preferences reapplied after in-place updates — yes (`RebuildGpuCards`).
- (3) Idempotent formatting derived from latest measurement + preference — yes (`FormatSensorReadings`).
- (4) No duplicate warning suffixes — yes (test 4 asserts exactly one occurrence after 5 applications and 3 update cycles).
- (5) Independent GPU identification via existing stable keys — unchanged; per-GPU flags keyed by `MonitoringSettings.StableKey(uuid, deviceId, index)` (UUID preferred).
- (6) Clearing the flag restores the plain reading immediately — yes (tests 3, 4).
- (7) Metric enabled/disabled behaviour — untouched; `SetGpuUnreliable` still preserves the null "inherit global state" semantics.
- (8) Other unreliable-checkbox sensor types — see Additional findings below.
- (9) No new polling, no additional hardware calls, sampling frequency and shared-source behaviour unchanged.

## Changed files

- `InferenceManager.UI/ViewModels/MonitoringViewModel.cs` — the correction (GpuCardModel + RebuildGpuCards only).
- `InferenceManager.Tests/MonitoringSensorReliabilityTests.cs` — new regression test file (6 tests).

All pre-existing Task 9c / 9c.2 working-tree changes preserved untouched; serialization compatibility correction, settings, profiles and AGENTS.md/PROJECT_STATUS.md not modified by this task. No staging, committing, pushing, resetting or stashing performed.

## Additional findings (requirement 8) — reported, not corrected here

The Configuration page offers the "Unreliable sensor" checkbox for **every** hardware sensor metric (`HardwareSensorMetrics`: CpuUtilization, SystemMemory, GpuUtilization, GpuMemory, GpuTemperature, GpuPower, GpuFan) plus per-GPU rows for the five GPU metrics. Review of where these flags have a **visible effect** on the Monitoring page:

- **Per-GPU flags for GpuFan, GpuTemperature, GpuPower** — visible (now reliably, after this fix).
- **Per-GPU flags for GpuUtilization and GpuMemory** — currently have **no visible effect**: `GpuCardModel` only renders reliability indicators for fan/temperature/power; utilisation and memory rows show plain values regardless of the flag.
- **Global (non-per-GPU) hardware-sensor flags** (`IsUnreliable` for CpuUtilization, SystemMemory, GpuUtilization, GpuMemory, GpuTemperature, GpuPower, GpuFan) — currently have **no visible effect anywhere on the Monitoring page**: `MonitoringViewModel` never consults `IsUnreliable`; only the per-GPU API drives display text. The Configuration rows expose the checkbox, so users can set a flag that never changes the monitoring display.
- The global per-metric fan/temperature/power flags are effectively shadowed by the per-GPU keys used for display (per-GPU preference entries are the ones surfaced in Configuration's GPU section), which is consistent with the per-GPU design, but the *global* CpuUtilization/SystemMemory flags are purely persisted with no display consequence.

Correcting these would require extending `GpuCardModel` (utilisation/memory indicators) and deciding how global sensor flags should surface for CPU/memory — a broader interface change, deliberately left for Atlas review to scope.

## Regression tests (6 new, all synthetic hardware)

`InferenceManager.Tests/MonitoringSensorReliabilityTests.cs` drives a real `MonitoringViewModel` + `HardwareMonitorService` with a synthetic two-GPU sampler producing monotonically changing readings (UUID-stable keys, no physical hardware):

1. `OnlyTheFlaggedGpusFanShowsTheReliabilityIndicator` — two GPUs, only one fan flagged.
2. `ReliabilityWarningSurvivesRepeatedSamplingWhileGpuCountUnchanged` — warning survives repeated hardware updates on the in-place path; reading updates while the suffix appears exactly once.
3. `ClearingTheUnreliablePreferenceImmediatelyRestoresThePlainReading` — flag removal restores the plain reading immediately and stays clear across further samples.
4. `RepeatedPreferenceApplicationAndUpdatesNeverDuplicateTheWarning` — direct card-level test: 5 applications + 3 update cycles yield exactly one suffix; clearing removes it.
5. `FlaggingOneGpusSensorLeavesEveryOtherCardMetricPlain` — the other GPU (and other metrics of the same GPU) remain unaffected and keep updating.
6. `TemperatureAndPowerReliabilityIndicatorsPersistAcrossUpdates` — temperature/power reliability behaviour correct across updates, no duplication.

## Verification results

| Check | Result |
|---|---|
| `git diff --check HEAD` | Clean (exit 0; only a pre-existing LF→CRLF warning on MonitoringSettings.cs) |
| `dotnet build .\InferenceManager.slnx -c Release` | **Build succeeded — 0 warnings, 0 errors** |
| `dotnet test .\InferenceManager.slnx -c Release --no-build` | **Passed! Failed: 0, Passed: 387, Skipped: 0, Total: 387** (3 s) |
| New tests targeted run | All 6 `MonitoringSensorReliabilityTests` passed individually |

**Test count:** baseline 381 → **387 passing** (+6, exactly the six new regression tests; no tests removed or altered).

## Status

Stopped for independent Atlas review as instructed.
