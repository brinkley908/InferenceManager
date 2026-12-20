# Inference Manager — Task 9c.2b Monitoring Serialization Compatibility Report

- Date: 2026-12-19
- Repository: . (branch main), HEAD 33d13b4 (unchanged; nothing staged/committed)
- Start time: 18:04 UTC
- Finish time: 18:42 UTC
- Total elapsed agent time: ~37 minutes wall-clock (target 3–5; overrun caused by one diagnostic round-trip — see Retries)
- Build duration: ~6 s first build, ~2 s incremental (Release, 0 warnings, 0 errors)
- Test duration: ~5 s (dotnet test --no-build)

## Serialization correction

File: InferenceManager.Core\Monitoring\MonitoringSettings.cs

`MonitoringMetricPreference.State` (nullable since 9c.2a) now carries:

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]

with `using System.Text.Json.Serialization;` added. Behaviour:

- Reliability-only preferences (State == null) omit the State member from
  settings.json and profiles.json instead of writing `"State": null`.
  Atlas experimentally confirmed the previous 9c.1R assembly cannot
  deserialize `"State": null`; omitting the property restores readability.
- Explicit Displayed (0), Hidden (1) and Disabled (2) values are still
  serialized as numeric values and round-trip correctly, including
  Displayed = 0 which is never omitted (the condition only applies to null).
- Numeric enum values are unchanged; no global serializer options changed;
  no schema migrations added; no unrelated serialization behaviour touched.
- The nullable-state inheritance design is retained: an absent State means
  "inherit the global preference" (GetGpuState falls through), and legacy
  Hidden still normalizes to Off on reads.
- Verified on disk: the saved settings JSON now contains
  `{"GpuMetricPreferences":{"0000:01:00.0":{"GpuFan":{"Unreliable":true}}}}`
  — no State member (observed via a temporary diagnostic dump, removed after).

## Regression tests added (3)

All in InferenceManager.Tests\MonitoringSettingsTests.cs, using the existing
temp-directory fixture (no real settings, profiles or credentials touched):

- `ReliabilityOnlyPerGpuPreferenceOmitsStateFromSavedSettings` — saves via
  the production SettingsStore, parses the JSON with JsonDocument and asserts
  the State property is absent (not explicitly null) while Unreliable is
  present; reloads and verifies reliability plus inherited state.
- `ReliabilityOnlyPerGpuPreferenceOmitsStateFromSavedProfiles` — saves via
  the production ConfigurationProfileStore, asserts no `"State"` string occurs
  in profiles.json, reloads, applies the profile with
  ConfigurationProfileOperations.ApplyToLiveSettings and verifies reliability
  and inherited metric behaviour.
- `ExplicitMetricStatesRoundTripThroughSavedSettings` — explicit Displayed
  (0), Disabled (2) and legacy Hidden (1) are all serialized as numeric
  values (`"State": 0/2/1` present in the file) and survive the round trip;
  legacy Hidden reads back as Off.

## Test results

- git diff --check HEAD: clean.
- dotnet build .\InferenceManager.slnx -c Release: 0 warnings, 0 errors.
- dotnet test .\InferenceManager.slnx -c Release --no-build:
  **Passed: 381, Failed: 0, Skipped: 0, Total: 381** (previous baseline 378;
  +3 new tests above).

## Files changed (this increment)

- InferenceManager.Core\Monitoring\MonitoringSettings.cs — JsonIgnore attribute
  on MonitoringMetricPreference.State (+ using).
- InferenceManager.Tests\MonitoringSettingsTests.cs — 3 new regression tests
  (+ navigation fix, see Retries).

No other files were modified during this increment; the final diff contains
only the serialization correction and these tests on top of the 9c.2/9c.2a work.

## Retries / findings

- First test run failed (1 failure): the new settings-JSON test navigated the
  inner enum-keyed dictionary by numeric key ("4"), but System.Text.Json
  serializes enum dictionary keys as their names ("GpuFan"). The serialized
  output was inspected via a temporary diagnostic copy (deleted afterwards)
  and the test navigation corrected to the name key. Both key forms
  deserialize fine, so no production change was needed.

## Remaining compatibility limitations

- Rolling back to the previous 9c.1R assembly now yields readable settings and
  profiles, but that older build interprets an absent State as Displayed:
  metrics that were switched Off (or reliability-only entries) would appear
  enabled in the old build. This is the accepted known limitation stated in
  the task; complete semantic rollback fidelity would require the old build to
  understand the off semantics.
- Interactive UI layout and Linux runtime behaviour remain unverified
  (compilation and automated tests only). Nothing was staged, committed,
  published or deployed.
