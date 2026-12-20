# InferenceManager — Task 2f: Context Occupancy Detail Cleanup — Completion Report

## Implementation summary

Simplified the Context Occupancy card's secondary presentation, applied consistently to Dashboard and Monitoring through the existing shared control (`ContextOccupancyCard`) and shared presentation helper (`InferenceActivityText`):

- The occupied/capacity token detail line is now hidden entirely when no genuine token counts exist (the helper returns an empty string instead of the em-dash placeholder, and the card toggles `IsVisible` on the named `occupiedCapacityLine` TextBlock in code-behind).
- The basis text now reads **"Last completed request"** when a historical occupancy measurement exists and **"No completed request"** before the first completed request, driven by the existing `HasContextOccupancy` state (the same state that drives the percentage and indicator). No trailing comma or em-dash slot placeholder is produced.
- The slot identifier ("slot N") is appended only when genuinely available (`slotId >= 0`); `OccupancySlotText` returns an empty string otherwise.
- Genuine occupied/capacity token details are preserved unchanged when available.
- `OccupancyBasisSlotText` signature changed from `(int? activeSlots, int? occupancySlotId)` to `(bool hasMeasurement, int? occupancySlotId)`; both view models updated. Telemetry calculations, backend integrations, polling, measurement semantics, the 14px indicator, fill-width calculation, threshold colours and resize handling were untouched.

Assumption: the existing `HasContextOccupancy` flag (occupancy percentage value is available) is the existing state confirming that at least one completed-request measurement exists; it is the same evidence that drives the prominent percentage and the indicator, so the basis text can never contradict them.

## Modified files

- `InferenceManager.UI/ViewModels/InferenceActivityText.cs` — basis/slot/occupied-capacity presentation logic simplified as above (obsolete legacy `OccupancyDetailText` kept compiling).
- `InferenceManager.UI/ViewModels/DashboardViewModel.cs` — `ContextOccupancyBasisSlotText` now passes `HasContextOccupancy`.
- `InferenceManager.UI/ViewModels/MonitoringViewModel.cs` — same change via `HasContextOccupancy`.
- `InferenceManager.UI/Controls/ContextOccupancyCard.axaml` — token detail line named `occupiedCapacityLine`, initially hidden.
- `InferenceManager.UI/Controls/ContextOccupancyCard.cs` — code-behind toggles the detail line's visibility when `OccupiedCapacityText` changes; doc comments updated.
- `InferenceManager.Tests/InferenceActivityMonitoringTests.cs` — updated the unavailable-state assertions and replaced the basis-text test with focused theories; added occupied/capacity and slot-text regression theories.

## Presentation examples

| State | Percentage | Token detail line | Secondary line |
|---|---|---|---|
| No completed request | "—" | hidden | "No completed request" |
| Valid percentage, no token counts, no slot | e.g. "58.4 %" | hidden | "Last completed request" |
| Valid percentage, genuine token counts, no slot | e.g. "58.4 %" | "57,360 / 98,304 tokens" | "Last completed request" |
| Valid percentage, no token counts, genuine slot | e.g. "58.4 %" | hidden | "Last completed request, slot 2" |
| Fully populated measurement | e.g. "58.4 %" | "57,360 / 98,304 tokens" | "Last completed request, slot 2" |

Other existing unavailable states keep their current descriptions (percentage placeholder, hidden indicator, monitoring banner texts) — unchanged.

## Regression coverage

- `BasisSlotTextOmitsUnavailablePlaceholders` (5 cases): no-measurement, measurement without slot, measurement with slot 0 / slot 2, non-negative-negative slot.
- `OccupiedCapacityDetailLineIsHiddenOnlyWithoutGenuineTokenCounts` (3 cases): hidden only when both counts are null; genuine pairs preserved.
- `SlotTextIsEmptyUnlessGenuinelyAvailable` (4 cases): null / negative slot → empty; 0 / 3 → "slot N".
- Updated `UnavailableOccupancyIsNeverFabricatedAsZero` (view-model level): empty detail line and "No completed request" before the first completed request.
- Existing Dashboard/Monitoring consistency assertions continue to prove both views render identical text.

## Build and test results

- Build (Release, full solution): **succeeded, 0 warnings, 0 errors** (5.25 s).
- Tests (Release): **Passed — 302 total, 302 passed, 0 failed, 0 skipped** (~3 s test execution; ~6.2 s including build). Baseline expectation was 291; net +11 from the new focused theories replacing/extending the prior basis-text test.

## Timestamps

- Actual start: 2026-12-17 19:00:18 (local)
- Actual end: 2026-12-17 19:06:20 (local)
- Total execution duration: 6 minutes
- Build duration: ~5.3 s; test duration: ~3 s (test run ~6.2 s wall including rebuild)

## Outstanding live visual verification

- Live Linux visual acceptance of the cleaned-up card (no completed request state, valid percentage states, fully populated measurement) remains to be performed on the target hardware; automated coverage confirms the presentation logic but not the rendered layout.
