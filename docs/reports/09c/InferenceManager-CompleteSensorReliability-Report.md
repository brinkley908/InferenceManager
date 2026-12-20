# InferenceManager — Task 9c.2d Complete Sensor Reliability Support

## Timing

- Original task dispatch: 2026-12-19T19:10:47Z (implementation performed in that session; resumed after interruption)
- Resumed session start: 2026-12-19T19:55:35Z
- Verification finish: 2026-12-19T20:01:54Z
- Elapsed resumed agent time: ~6.5 minutes
- Build duration (Release, incremental): 3.4 s final clean rebuild (first build of this session: 5.8 s, surfaced one nullable warning, since fixed)
- Test duration: 5.9 s wall (VSTest reported 4 s for the run)

## Git state

- Branch: main, HEAD 33d13b4 (unchanged — nothing staged, committed, pushed, reset or stashed)
- `git diff --check HEAD`: clean (only a pre-existing LF/CRLF informational warning on MonitoringSettings.cs)
- Modified (pre-existing from Tasks 9c/9c.2b/9c.2c, preserved untouched this task except MonitoringViewModel.cs): MonitoringSettings.cs, InferenceActivityMonitoringTests.cs, MonitoringBehaviourTests.cs, MonitoringOptimisationTests.cs, MonitoringSettingsTests.cs, ConfigurationViewModel.cs, MonitoringMetricRowModel.cs, ConfigurationView.axaml, PROJECT_STATUS.md
- Untracked: InferenceManager.Tests/MonitoringSensorReliabilityTests.cs (rewritten this task)

## Root cause / gaps addressed

1. **CPU utilisation and system memory reliability had no visible effect.**
   `CpuUtilizationValue` and `SystemMemoryValue` on the Monitoring page returned
   raw formatted strings and were never refreshed when the reliability
   preference changed.
2. **Per-GPU GPU-metric flags were only consulted for fan/temperature/power.**
   GPU utilisation and GPU memory rows never checked any reliability flag, so a
   user marking them unreliable saw no change.
3. **Duplicate formatting path.** Normal sampling formatted sensor readings in
   `UpdateFrom()` and again via `ApplyMonitoringSettings()`; the in-place GPU
   update path also called `RefreshGpuCardVisibility()` redundantly.
4. **Synthetic test sampler bug.** `Read()` (host CPU/memory) incremented the
   GPU read counter, so GPU-cycle-count assertions did not measure GPU sampling.

## Correction implemented (InferenceManager.UI/ViewModels/MonitoringViewModel.cs)

- New internal static `SensorReliabilityText` — single source of the warning
  wording ` (sensor unreliable)`; `Apply(value, unreliable)` appends to a
  freshly formatted reading only, so it is idempotent and can never accumulate
  duplicate suffixes.
- `CpuUtilizationValue` and `SystemMemoryValue` now apply the reliability
  suffix from the global preference, and `OnMonitoringMetricsChanged` raises
  notifications for both, so preference changes render immediately.
- `GpuCardModel.FormatSensorReadings()` is the single formatting path for all
  five GPU sensor readings (utilisation, memory, temperature, power, fan).
  Effective reliability = **global flag OR individual per-GPU flag**
  (`IsSensorFlagged`). Measurements and units are always the real ones; nothing
  is replaced with estimates.
- `GpuCardModel.UpdateFrom()` now stores the latest raw measurements in fields
  and routes all text through `FormatSensorReadings()` — formatting happens
  exactly once per snapshot (duplicate formatting removed).
- The redundant `RefreshGpuCardVisibility()` call in the in-place branch of
  `RebuildGpuCards()` was removed; `UpdateFrom` now formats once via the stored
  `_settings` reference.
- Reliability changes never touch metric enabled state, monitoring mode,
  sampling frequency, collection, or historical statistics (enforced by tests).
- Clearing a global flag never overwrites stored per-GPU flags; clearing the
  last applicable flag immediately restores the plain reading.
- No new polling, timers, hardware queries or background services were added;
  existing sampling frequency and shared-source behaviour are unchanged.

## Synthetic sampler correction (MonitoringSensorReliabilityTests.cs)

- `Read()` now increments a dedicated `_cpuReads` counter; only
  `ReadGpuSamplesAsync()` increments `_gpuReads`. CPU samples are
  deterministic (`CpuTimeSnapshot(idle = tick*50, total = tick*100)` → 50 %
  utilisation once the tracker has two samples).
- The harness now waits on the number of updates actually applied to the view
  model (`WaitForAppliedSamplesAsync`, polling the applied-sample counter with
  a 15 s ceiling) instead of a fixed 150 ms delay, so tests genuinely verify
  sampling cycles and UI model updates without fragile sleeps.
- The harness disposes the `HardwareMonitorService` as well as the sampler.

## Regression tests

File rewritten with 13 tests (6 retained from 9c.2c + 7 new for 9c.2d):

Retained (9c.2c): OnlyTheFlaggedGpusFanShowsTheReliabilityIndicator,
ReliabilityWarningSurvivesRepeatedSamplingWhileGpuCountUnchanged,
ClearingTheUnreliablePreferenceImmediatelyRestoresThePlainReading,
RepeatedPreferenceApplicationAndUpdatesNeverDuplicateTheWarning,
FlaggingOneGpusSensorLeavesEveryOtherCardMetricPlain,
TemperatureAndPowerReliabilityIndicatorsPersistAcrossUpdates.

New (9c.2d):
- CpuUtilizationReliabilityPreferenceFlagsTheMonitoringReading — plain reading,
  flag adds the suffix once, survives sampling, clearing restores plain.
- SystemMemoryReliabilityPreferenceFlagsTheMonitoringReading — same for system
  memory; asserts the real measurement and units ("GB") are preserved.
- PerGpuUtilizationAndMemoryFlagsFlagOnlyTheirOwnGpusReadings — individual GPU
  utilisation/memory flags affect only their own card; other metrics stay plain.
- GlobalGpuFlagFlagsEverySyntheticGpu — global GpuFan / GpuUtilization flags
  flag both GPUs at once.
- ClearingGlobalFlagPreservesIndividualGpuFlags — clearing the global flag
  leaves the stored per-GPU flag intact; clearing the last flag restores plain.
- ReliabilityChangesNeverAlterEnabledStatesOrVisibility — toggling all five
  GPU reliability flags never changes row visibility/enabled states; each
  flagged reading carries exactly one suffix.
- ProfileApplicationRefreshesReliabilityIndicators —
  `ConfigurationProfileOperations.ApplyToLiveSettings` with a profile carrying
  reliability preferences refreshes the indicators immediately and they persist
  through subsequent samples.

## Verification results

- `git diff --check HEAD`: clean
- `dotnet build .\InferenceManager.slnx -c Release`: **succeeded, 0 warnings, 0 errors**
- `dotnet test .\InferenceManager.slnx -c Release --no-build`:
  **Passed: 394, Failed: 0, Skipped: 0, Total: 394**

Test count explanation: baseline was 387 after Task 9c.2c; this task added 7
new focused tests → 394. No tests were removed; the 6 existing 9c.2c tests were
retained (upgraded to the deterministic applied-sample wait).

## Remaining limitations, retries, blockers

- One build warning (CS8604 nullable) appeared on the first build after the
  test rewrite; root cause was the `IsSensorFlagged` parameter being declared
  non-nullable. Fixed by declaring it `MonitoringSettings?`; final build is
  warning-free. No test retries were required — all 394 tests passed on the
  first post-fix run.
- Interactive Linux acceptance testing was NOT performed by this agent and is
  not claimed.

## Recommended concise Linux acceptance checks

1. Open Configuration; mark GPU fan unreliable for one GPU only → Monitoring
   shows "(sensor unreliable)" on that GPU's fan row, the other GPU stays plain.
2. Toggle the global CPU utilisation and system memory unreliable checkboxes →
   the corresponding Monitoring readings are flagged immediately and persist
   across sampling cycles without duplicating the suffix.
3. With the global GPU fan flag on, clear it → per-GPU individual flags that
   were set remain flagged; readings never lose their warning mid-cycle.
4. Apply a saved profile that carries reliability preferences → indicators
   refresh immediately and stay attached to the correct physical GPU (by stable
   key/UUID) across restarts of the Monitoring page.
5. Confirm sampling frequency, monitoring mode and metric enable/disable
   behaviour are unchanged, and no additional hardware queries occur.
