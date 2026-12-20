# InferenceManager — Task 9c.2e GPU Identity Correction and Test Accuracy

## Timing

- Task dispatch: 2026-12-19T20:11:38Z
- Verification finish: 2026-12-19T20:19:11Z
- Total elapsed agent time: ~7.5 minutes
- Build duration (Release): 4.9 s (incremental)
- Test duration: 7.9 s wall (VSTest reported 6 s for the 399-test run)

## Git state

- Branch main, HEAD 33d13b4 — unchanged. Nothing staged, committed, pushed,
  reset or stashed.
- `git diff --check HEAD`: clean (only the pre-existing informational LF/CRLF
  note on MonitoringSettings.cs).
- Modified files (all pre-existing from Tasks 9c/9c.2b/9c.2c/9c.2d, preserved):
  MonitoringSettings.cs, InferenceActivityMonitoringTests.cs,
  MonitoringBehaviourTests.cs, MonitoringOptimisationTests.cs,
  MonitoringSettingsTests.cs, ConfigurationViewModel.cs,
  MonitoringMetricRowModel.cs, MonitoringViewModel.cs,
  ConfigurationView.axaml, PROJECT_STATUS.md.
- Untracked: InferenceManager.Tests/MonitoringSensorReliabilityTests.cs.

## 1. GPU identity correction

File: InferenceManager.UI/ViewModels/MonitoringViewModel.cs (`GpuCardModel`)

- `UpdateFrom()` now captures the previous stable GPU key before assigning the
  new one and detects identity changes.
- New private helper `ApplyMetricVisibility()` recalculates all five metric row
  visibility flags (utilisation, memory, temperature, power, fan) from the
  current preferences for the card's stable key. It is a safe no-op until
  monitoring settings have been applied, which handles initial card construction
  correctly (the toolkit-generated default card starts with a placeholder key).
- `UpdateFrom()` calls the helper only when the identity actually changed, so
  unchanged-identity updates avoid any visibility recalculation.
- `ApplyMonitoringSettings()` reuses the same helper — no duplicated visibility
  logic, and the single idempotent sensor-formatting pass
  (`FormatSensorReadings()`) is untouched.
- No polling, hardware queries, interface redesign, or monitoring-mode changes
  were introduced.

Effect: when GPU B replaces GPU A at index 0, the card immediately adopts GPU
B's Disabled/Displayed preferences (previously the fan row stayed hidden until
preferences were reapplied), and reliability indicators now follow the correct
physical GPU identity via the stable key.

## 2. Regression test harness synchronisation correction

File: InferenceManager.Tests/MonitoringSensorReliabilityTests.cs

- The harness no longer counts every dispatched UI action. The applied-sample
  counter is now driven exclusively by actual applied hardware snapshots: the
  harness observes `GpuCardModel.UtilizationProgress` property changes on the
  first GPU card, which change on every applied sample (each synthetic sample
  carries a unique utilisation value) and are never touched by preference
  changes. The subscription re-attaches if the card instance is ever replaced
  and is detached on dispose.
- Preference changes therefore cannot satisfy an outstanding hardware sample
  wait — verified by a dedicated test (see below).
- CPU reads remain on their own independent counter (`_cpuReads`), separate
  from GPU reads (`_gpuReads`).
- Waits remain deterministic: they poll the hardware counter with a 15 s
  ceiling; the previous trailing fixed 50 ms delay was removed.
- No production instrumentation was added solely for the tests.

## 3. New focused regression coverage (5 tests)

- ReplacingGpuAtSameIndexRefreshesVisibilityDisabledToDisplayed — GPU A fan
  Disabled → GPU B Displayed at index 0; the fan row becomes visible.
- ReplacingGpuAtSameIndexRefreshesVisibilityDisplayedToDisabled — the reverse
  direction at the same index.
- ReliabilityIndicatorFollowsTheCorrectGpuIdentityAcrossSwaps — warning follows
  the A identity, disappears for unflagged B, returns exactly once for A.
- UnchangedIdentityUpdatesPreserveVisibilityAndWarningBehaviour — repeated
  same-identity updates never alter visibility or duplicate the warning, while
  readings track the samples; one identity change triggers one recalculation.
- PreferenceChangesAloneDoNotSatisfyHardwareSampleWaits — with a 30 s sampling
  interval, a burst of 48 preference changes leaves the applied hardware sample
  counter unchanged.

All use synthetic devices and measurements only.

## 4. Verification results

- `git diff --check HEAD`: clean
- `dotnet build .\InferenceManager.slnx -c Release`: succeeded, 0 warnings, 0 errors
- `dotnet test .\InferenceManager.slnx -c Release --no-build`:
  **Passed: 399, Failed: 0, Skipped: 0, Total: 399**
- Filtered run of MonitoringSensorReliabilityTests alone: 18/18 passed.

Test count explanation: baseline was 394 after Task 9c.2d; this task added 5
focused regression tests → 399. No tests were removed.

## 5. Retries and blockers

- No build retries or test failures were required; the solution built clean and
  all 399 tests passed on the first post-change run.
- No blockers. Linux runtime acceptance was not performed and is not claimed.
