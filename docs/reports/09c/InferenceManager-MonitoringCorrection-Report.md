# Inference Manager — Task 9c.2a Monitoring Corrective Increment Report

- Date: 2026-12-19
- Repository: . (branch main), HEAD 33d13b4 (unchanged; no commits/staging)
- Start time: 17:17 UTC
- Finish time: 17:23 UTC
- Total elapsed agent time: ~6 minutes (target 3–5; minor overrun for the nullable-state design decision)
- Build duration: ~5 s (first attempt failed on a wrong namespace using — corrected — then 1.6 s incremental)
- Test duration: ~5 s (dotnet test --no-build)

## Findings addressed

### 1. Per-GPU unreliable sensor no longer enables an Off metric (MonitoringSettings.cs)

Root cause: `SetGpuUnreliable` created the preference entry with
`State = MonitoringMetricState.Displayed` when no per-GPU override existed,
so marking a sensor unreliable on an Off metric inadvertently enabled it and
could reactivate the suspended GPU source.

Fix: `MonitoringMetricPreference.State` is now `MonitoringMetricState?`.
- `null` means "no explicit state override — inherit the global preference".
- `SetGpuUnreliable` (and the global `SetUnreliable`) no longer invent a
  state: reliability changes never enable or disable a metric on their own.
- `GetGpuState` falls through to the effective global preference (legacy
  Hidden normalised to Off) when the override's state is null.
- `IsGpuSourceNeeded` only counts explicit Displayed overrides; a null
  (inherited) state never keeps or reactivates the GPU source.
- Explicit per-GPU state overrides (`SetGpuState`) are preserved unchanged,
  remain independent per GPU, and are never overwritten by reliability changes.
- Because reliability-only entries no longer pin the state, subsequent global
  metric changes still take effect (no unintended permanent override).
- Serialized compatibility: existing settings files with numeric State values
  deserialize as before; new reliability-only entries persist `"State": null`,
  which loads as inherit. Enum values remain unrenumbered.

### 2. Tooltip wording (ConfigurationView.axaml)

Both "fabricated-looking" tooltips replaced with the consistent wording:
"Marks this sensor as unreliable. Readings will be flagged accordingly."
(0 occurrences of the old wording remain; 2 new occurrences verified.)

### 3. Monitoring explanation overflow (ConfigurationView.axaml)

The footer horizontal StackPanel (Reset button + mode explanation) was
replaced with a constrained Grid (`ColumnDefinitions="Auto,*"`): the button
takes an auto column and the explanation wraps within the remaining width,
so it wraps correctly at reduced window widths. Grouped switch layout untouched.

### 4. Regression tests added (3)

- `GpuUnreliableFlagNeverEnablesAnOffMetric` — all GPU metrics Off (one via
  legacy Hidden), flipping the unreliable flag keeps the metric Off and does
  NOT reactivate the shared GPU source; later global changes still take effect.
- `RowModelEnabledReadsAndWritesUnderlyingSettings` — MonitoringMetricRowModel
  .Enabled reads/writes the shared MonitoringSettings; reliability changes do
  not re-enable the metric.
- `ApplyingMonitoringProfileRefreshesConfigurationSwitchRows` — applying a
  monitoring profile via ConfigurationProfileOperations.ApplyToLiveSettings
  refreshes the Configuration view-model's switch rows immediately, and toggles
  write back to the shared settings.

"Explicit per-GPU overrides remain independent" is already covered by the
existing `PerGpuPreferenceDoesNotAffectOtherGpusOrOtherMetrics` test, which
now also passes through the corrected code path — no duplicate test added.

## Files changed (this increment)

- InferenceManager.Core\Monitoring\MonitoringSettings.cs (nullable State fix)
- InferenceManager.UI\Views\ConfigurationView.axaml (tooltips + footer layout)
- InferenceManager.Tests\MonitoringSettingsTests.cs (3 new tests + usings)

## Verification

- git diff --check HEAD: clean.
- dotnet build .\InferenceManager.slnx -c Release: 0 warnings, 0 errors.
- dotnet test .\InferenceManager.slnx -c Release --no-build:
  **Passed: 378, Failed: 0, Skipped: 0** (previous 375; +3 new tests above).
- Corrections verified on disk via final diff review (not just build success).

## Tool problems

- One build failure (CS0234) from an incorrect `InferenceManager.Core.Profiles`
  using — ConfigurationProfileOperations actually lives in namespace
  `InferenceManager.Core`; fixed immediately.
- Git emitted an informational LF→CRLF warning for MonitoringSettings.cs;
  diff --check itself is clean.

## Remaining limitations

- Interactive UI layout (footer wrapping at narrow widths, ToggleSwitch
  appearance) and Linux runtime behaviour remain unverified — compilation and
  automated tests only. Nothing staged, committed, deployed or run.
