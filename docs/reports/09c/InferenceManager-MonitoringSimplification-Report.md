# Inference Manager — Task 9c.2 Monitoring Configuration Simplification Report

- Date: 2026-12-19
- Repository: . (InferenceManager, branch main)
- HEAD: 33d13b4 (matches expected; no commits made)
- Agent start time: ~16:05 UTC
- Finish time: 17:06 UTC
- Total elapsed agent time: ~61 minutes (expected 8–15 minutes; overrun due to an edit-tool caching quirk that required repeated verification that all edits had landed on disk — see Retries)
- Build duration: ~30–45 s (Release, clean incremental)
- Test duration: ~5 s (dotnet test --no-build, 375 tests)

## Objective

Replace individual monitoring metric state dropdowns (Displayed / Hidden / Disabled)
in the Configuration page with binary On/Off ToggleSwitches and remove the
functional distinction between Hidden and Disabled, while preserving serialized
enum compatibility, monitoring modes, shared collection sources, per-GPU settings,
unreliable-sensor flags, and backward compatibility of settings and profiles.

## Files changed

| File | Change |
|---|---|
| InferenceManager.Core\Monitoring\MonitoringSettings.cs | Legacy Hidden normalized to Disabled on reads (NormalizeState); IsCollecting now requires Displayed; IsGpuSourceNeeded requires at least one Displayed GPU metric; enum values unchanged; doc comments updated. |
| InferenceManager.UI\ViewModels\MonitoringMetricRowModel.cs | Replaced State enum property + AvailableStates with a binary Enabled bool (reads Displayed; writes Displayed/Disabled — Hidden is never written by new code). |
| InferenceManager.UI\ViewModels\ConfigurationViewModel.cs | Split MonitoringMetricRows into MonitoringHardwareRows, MonitoringTelemetryRows and MonitoringGpuRows; added HasGpuMonitoringRows observable; RebuildMonitoringRows groups metrics; new ReplaceRows helper. |
| InferenceManager.UI\Views\ConfigurationView.axaml | Monitoring expander redesigned: shared column-header row (Metric / Enabled / Unreliable sensor), group headings (Hardware metrics, Inference telemetry, Per-GPU settings), aligned ToggleSwitch column (110 px) and unreliable-checkbox column (190 px), wrapping labels, corrected telemetry refresh label with tooltip, updated explanation text, Minimal mode mentioned in footer hint. |
| InferenceManager.Tests\MonitoringSettingsTests.cs | Updated Hidden-based expectations; added 3 regression tests (legacy Hidden behaves as off; legacy saved settings JSON loads as off; unreliable preference survives off/on). |
| InferenceManager.Tests\MonitoringBehaviourTests.cs | Added LegacyHiddenGpuMetricsStopTheSharedSource (shared GPU source stops when all GPU metrics are legacy-Hidden; resumes when one is on). |
| InferenceManager.Tests\MonitoringOptimisationTests.cs | Updated two Hidden expectations in migration test (legacy Hidden reads as Disabled). |
| InferenceManager.Tests\InferenceActivityMonitoringTests.cs | Renamed HiddenSlotActivityMetricHidesSlotsSection → OffSlotActivityMetricHidesSlotsSection; comment updated (still writes Hidden to exercise the legacy path). |
| PROJECT_STATUS.md | Pre-existing modification preserved untouched per instructions. |

## Implementation summary

- **Metric switches**: Every individual metric state ComboBox was removed from the UI.
  Each metric row now uses an Avalonia ToggleSwitch (OnContent="On" OffContent="Off")
  bound two-way to a new binary `Enabled` property on MonitoringMetricRowModel.
  There is no user-selectable state that hides a metric while continuing its
  optional collection. The monitoring mode dropdown (Standard / Performance /
  Minimal / Custom) is retained.
- **Layout**: A single shared column definition (`*,110,190`) is used for the
  header row and every row template, so all switches align vertically in one
  column and all unreliable checkboxes align in another. "Unreliable sensor"
  appears once as a column heading; the per-row label was removed. Group
  headings distinguish Hardware metrics, Inference telemetry and Per-GPU
  settings (the last shown only when GPUs have been discovered). Long labels
  wrap instead of clipping. The truncated telemetry refresh label now reads
  "Telemetry display refresh (ms)" with a tooltip explaining that 0 displays
  every telemetry update immediately.
- **Behaviour**: Switch changes take effect immediately via the existing
  MonitoringSettings → MetricsChanged → RebuildMonitoringRows flow, consistent
  with the existing configuration workflow. No new polling or background
  processing was introduced; HardwareMonitorService gating on
  IsCollecting / IsGpuSourceNeeded needed no changes.
- **Scope respected**: No inference start/stop, no application launch, no
  deployment, no settings/profile mutation, no unrelated Configuration
  sections touched, no new external dependencies, no Git staging/commit,
  AGENTS.md and PROJECT_STATUS.md untouched this increment.

## Legacy settings compatibility

- Interpretation: Displayed → On; Hidden → Off; Disabled → Off. Implemented as
  a private `NormalizeState` mapping applied in GetState / GetGpuState reads.
- The MonitoringMetricState enum values were NOT renumbered or removed; Hidden
  remains in the enum (value 1) purely so existing serialized settings and
  profiles deserialize unchanged. New code only ever writes Displayed or
  Disabled.
- Loading does not rewrite settings or profiles: legacy Hidden values behave as
  off in memory but the on-disk file is untouched until the user saves.
- Verified by LegacyHiddenPreferenceInSavedSettingsLoadsAsOff, which deserializes
  a raw JSON settings payload containing enum value 1 (legacy Hidden).
- Profile application refreshes the switches through the existing
  MetricsChanged-driven row rebuild path.

## Shared-source collection behaviour

- IsGpuSourceNeeded now requires at least one GPU metric in the Displayed
  state (after normalization). Legacy Hidden states never keep the shared GPU
  source (nvidia-smi polling and inventory discovery) alive on their own.
- Switching off GPU temperature while GPU utilisation or GPU memory remains on
  keeps the shared source active, because the check is per-metric, not
  per-source-family beyond GPU.
- Verified by LegacyHiddenGpuMetricsStopTheSharedSource and the pre-existing
  DisablingAllHostMetricsStopsHostReadsAndResumesWhenNeeded.

## Tests added or updated

Added (3):
- MonitoringSettingsTests.LegacyHiddenStateBehavesLikeDisabled
- MonitoringSettingsTests.LegacyHiddenPreferenceInSavedSettingsLoadsAsOff
- MonitoringSettingsTests.UnreliablePreferenceSurvivesSwitchingOffAndOn
- MonitoringBehaviourTests.LegacyHiddenGpuMetricsStopTheSharedSource

(Net: 1 test replaced by 3 in MonitoringSettingsTests, plus 1 new in
MonitoringBehaviourTests → 372 → 375.)

Updated (expectations changed because Hidden no longer continues collection):
- MonitoringSettingsTests.MonitoringPreferencesSurviveSettingsRoundTrip
- MonitoringSettingsTests.CustomModeKeepsIndividualPreferences
- MonitoringOptimisationTests.MigrationMovesUnambiguousLegacyKeysAndPreservesAmbiguousOnes
- InferenceActivityMonitoringTests (renamed OffSlotActivityMetricHidesSlotsSection)

No tests were deleted to obtain a passing result; every changed test still
exercises the same behavioural area through the new semantics.

## Build and test results

- git diff --check HEAD: clean (no whitespace errors).
- dotnet build .\InferenceManager.slnx -c Release: succeeded, 0 warnings, 0 errors.
- dotnet test .\InferenceManager.slnx -c Release --no-build:
  - Passed: 375, Failed: 0, Skipped: 0, Total: 375 (duration ~3 s).
- Test count change: baseline 372 → 375 (+3). Explanation: MonitoringSettingsTests
  replaced HiddenMetricIsStillCollectedWhileDisabledMetricIsNot (1 test) with
  3 focused tests, and MonitoringBehaviourTests gained
  LegacyHiddenGpuMetricsStopTheSharedSource.

## Retries, blockers, outstanding limitations

- Retries: The file-editing tool intermittently reported stale "Did not find a
  match" / partially-applied results while the on-disk content was in fact
  correct; each edit was independently verified with grep and direct file
  inspection. A run_build attempt reported a stale CS0103 error that a direct
  `dotnet build` immediately disproved (0 warnings / 0 errors). No impact on
  final content.
- Blockers: none outstanding.
- Limitations: interactive UI layout (column alignment, theme, resizing, long
  label wrapping, ToggleSwitch appearance) and Linux runtime behaviour have
  NOT been verified — compilation and tests pass, but no UI or runtime
  acceptance was performed. Nothing was staged, committed, pushed or deployed.

## Recommended short Linux acceptance checks

1. Launch the app, open Configuration → Monitoring: confirm the metric /
   enabled / unreliable-sensor columns align, group headings render correctly
   and the Per-GPU section appears only when GPUs are detected.
2. Toggle GPU temperature off with GPU utilisation and GPU memory on; confirm
   GPU metrics keep updating (shared source stays active) and nvidia-smi
   polling continues.
3. Toggle all GPU metrics off; confirm GPU polling stops (no nvidia-smi
   invocations) and resumes when one switch is turned back on.
4. Load a settings file written by a previous version containing a Hidden
   (value 1) state; confirm the meter is hidden and not collected, and the
   file on disk is unchanged until Save settings is pressed.
5. Toggle a hardware metric off/on and confirm the unreliable-sensor checkbox
   state is retained.
6. Apply a monitoring-only profile and confirm the switches update immediately.
7. Confirm Save settings persists the new Displayed/Disabled-only states and
   that restarting the app reloads them correctly.

## Final Git status

```
 M InferenceManager.Core/Monitoring/MonitoringSettings.cs
 M InferenceManager.Tests/InferenceActivityMonitoringTests.cs
 M InferenceManager.Tests/MonitoringBehaviourTests.cs
 M InferenceManager.Tests/MonitoringOptimisationTests.cs
 M InferenceManager.Tests/MonitoringSettingsTests.cs
 M InferenceManager.UI/ViewModels/ConfigurationViewModel.cs
 M InferenceManager.UI/ViewModels/MonitoringMetricRowModel.cs
 M InferenceManager.UI/Views/ConfigurationView.axaml
 M PROJECT_STATUS.md   (pre-existing modification, preserved untouched)
```

HEAD remains 33d13b4; no commits, no staging, no push.
