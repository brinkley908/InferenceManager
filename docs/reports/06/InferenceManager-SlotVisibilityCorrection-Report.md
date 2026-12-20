# InferenceManager — Task 6b: Correct Slot Section Visibility

## Summary
Fixed two remaining slot-section visibility issues found by independent verification.

## Changes

### 1. MonitoringView.axaml (UI binding fix)
- Bound the Inference slots ItemsControl's visibility to the same property already used by the section heading:
  `IsVisible="{Binding IsSlotsSectionVisible}"` added to the `<ItemsControl ItemsSource="{Binding Slots}">` element.
- Previously only the "Inference slots" TextBlock heading honoured IsSlotsSectionVisible, so frozen slot cards remained visible while the heading disappeared.

### 2. MonitoringViewModel.cs (visibility logic fix)
- `IsSlotsSectionVisible` now also respects `IsSlotActivityVisible`:
  `public bool IsSlotsSectionVisible => Slots.Count > 0 && IsSlotActivityVisible && _monitoringSettings.IsAnyTelemetryCollecting;`
- Updated the XML doc comment to describe the added condition.
- Existing suspension logic, notification raising (OnMonitoringMetricsChanged / ApplyTelemetry) and historical-data preservation (slots are hidden, never cleared) unchanged.

### 3. InferenceActivityMonitoringTests.cs (new regression test)
- Added `HiddenSlotActivityMetricHidesSlotsSection`: sets the SlotActivity metric to Hidden (still collected, never displayed) and asserts IsSlotsSectionVisible becomes false, a property-changed notification is raised, historical Slots data is preserved, and restoring the Displayed state brings the section back.

## Results

| Step | Outcome | Duration |
|---|---|---|
| Start (UTC-local wall clock) | 2026-12-17 20:58:25 | — |
| Release build (dotnet build -c Release) | Succeeded, 0 warnings, 0 errors | ~2.8 s |
| Test run (dotnet test -c Release, all tests) | **308 passed, 0 failed, 0 skipped** | ~5.0 s (test harness reports 3 s) |

- Baseline was 307 passing tests; now 308 pass (307 original + 1 new focused regression test). All original tests still pass.

## Verification
- Release build: success (0 warnings / 0 errors).
- Full test suite: 308/308 passed.

## Scope
No unrelated investigation, publishing, commits, inference restarts or Task 7 work performed.
