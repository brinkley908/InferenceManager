# InferenceManager — Task 2g Completion Report: Context Occupancy Historical Label Refresh

## Summary
Fixed the live defect where the context occupancy secondary label remained stuck on "No completed request" after a completed request produced an occupancy measurement (e.g. 24%).

## Root cause
In `InferenceManager.UI\ViewModels\MonitoringViewModel.cs`, the `[NotifyPropertyChangedFor]` attribute on the `_inferenceTelemetry` observable property listed `ContextOccupancyPercentText`, `HasContextOccupancy` and `ContextOccupancyWarningLevel` but omitted the two computed properties rendered on the secondary detail lines of the occupancy card: `ContextOccupancyOccupiedCapacityText` and `ContextOccupancyBasisSlotText`. When a telemetry snapshot arrived carrying the first historical occupancy measurement, the CommunityToolkit MVVM source generator therefore raised change notifications for the percentage/indicator/progress properties but never for the basis label, so the binding for `BasisSlotText` kept rendering the initial "No completed request" value. `DashboardViewModel` already notified both properties correctly; Monitoring was the inconsistent side of the shared presentation pair. The formatting helper `InferenceActivityText.OccupancyBasisSlotText` and the card control were correct — no change was needed there.

## Notification correction
- `InferenceManager.UI\ViewModels\MonitoringViewModel.cs`: added `nameof(ContextOccupancyOccupiedCapacityText)` and `nameof(ContextOccupancyBasisSlotText)` to the `NotifyPropertyChangedFor` list on `_inferenceTelemetry`, matching the existing DashboardViewModel notification chain.

## Modified files
1. `InferenceManager.UI\ViewModels\MonitoringViewModel.cs` — missing property-change notifications added (single attribute list, one-line-pair addition).
2. `InferenceManager.Tests\InferenceActivityMonitoringTests.cs` — `using System.ComponentModel;` added and two focused regression tests appended to `ContextOccupancyPresentationTests`.

## Regression coverage
1. `OccupancyBasisLabelNotifiesWhenHistoricalMeasurementArrives` — drives both DashboardViewModel and MonitoringViewModel from a real `LlamaCppTelemetrySource` through init and stop-processing log lines. Asserts the initial state is "No completed request", subscribes to each view model's `INotifyPropertyChanged`, asserts a `ContextOccupancyBasisSlotText` notification fires and the label transitions to "Last completed request", plus `HasContextOccupancy` transitions and Dashboard/Monitoring consistency of percent and occupied/capacity text. This tests the actual notification chain, not the formatting helper in isolation.
2. `BasisLabelReflectsMeasurementAvailabilityNotRequestCount` — verifies a completed request without an occupancy measurement is never described as measured, the basis stays "No completed request" until a genuine measurement arrives, then refreshes with no em-dash or "No completed request" residue, and genuine slot identifiers remain supported by the shared helper.

Untouched as required: the 14px indicator, threshold colours, width calculation, resize handling, typography, card layout, backend integrations, telemetry calculations and polling. Reset and server lifecycle behaviour is unchanged.

## Build results
- `dotnet build -c Release`: Build succeeded, 0 Warning(s), 0 Error(s).

## Test results
- `dotnet test -c Release --no-build`: Passed! Failed: 0, Passed: 304, Skipped: 0, Total: 304 (expected baseline 302 + 2 new regression tests).

## Timestamps
- Actual start: 2026-12-17 19:26:34 +00:00 (UTC)
- Actual end: 2026-12-17 19:31:00 +00:00
- Execution duration: 4.4 minutes

## Outstanding live visual verification
- Live Linux visual confirmation of the refreshed label after a completed request remains outstanding (requires deployment on the Linux test machine). Expected live behaviour: secondary label transitions from "No completed request" to "Last completed request" (with ", slot N" only when the backend attributes a slot) immediately after the first completed request, without restart.

## Git state
No reset, stash, revert, publish, commit or push was performed; all pre-existing uncommitted changes were preserved.
