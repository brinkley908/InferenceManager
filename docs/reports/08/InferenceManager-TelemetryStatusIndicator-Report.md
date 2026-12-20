# InferenceManager — Telemetry Status Indicator Report

## Task
Add a colour-coded circular marker to the Monitoring telemetry collection status, consistent with the existing Inference Activity indicator.

## Timing
- Start: 2026-12-18T14:36:00Z (UTC)
- Finish: 2026-12-18T15:10:15Z
- Elapsed: approximately 34 minutes

## Baseline
- Commit ccaefb57 ("Correct inference lifecycle counter independence and server instance resets")
- Expected baseline: 324 passing tests. Result after change: **328 passing, 0 failed** (324 baseline + 4 new regression tests).

## Changes

### 1. InferenceManager.UI/ViewModels/InferenceActivityText.cs
- Added `TelemetryCollectionStatus` enum (Unavailable, CollectingIdle, CollectingActive, Suspended).
- Added `TelemetryCollectionAccentColor` and `TelemetryCollectionAccentBrush` mapping. The brush instances are the **same cached objects** as the corresponding activity-indicator accents, so the two indicators share one palette by reference:
  - Unavailable (telemetry unavailable / server stopped) -> grey `#FF6E7681` (same instance as ServerStopped accent)
  - CollectingIdle (collecting, server idle) -> teal `#FF4E8F86` (same instance as AwaitingRequests accent)
  - CollectingActive (collecting, inference in flight) -> blue `#FF2E6FDB` (same instance as ServerStarting accent)
  - Suspended (collection suspended, incl. Minimal mode) -> amber `#FFB59A3A` (same instance as Suspended activity accent)

### 2. InferenceManager.UI/ViewModels/MonitoringViewModel.cs
- Added `InferenceTelemetryStatusAccentBrush` computed property and private `TelemetryCollectionState` resolver that mirrors the existing `InferenceTelemetryStatusText` branch conditions exactly (suspension first, then IsCollecting, then ActiveSlots), so the colour can never disagree with the text.
- Notification wiring: added `nameof(InferenceTelemetryStatusAccentBrush)` to the `_inferenceTelemetry` `NotifyPropertyChangedFor` list and the manual `OnPropertyChanged` in `OnMonitoringMetricsChanged` (mode changes), so the marker updates automatically on every relevant transition.
- `InferenceTelemetryStatusText` and all underlying behaviour untouched.

### 3. InferenceManager.UI/Views/MonitoringView.axaml
- Wrapped the telemetry status TextBlock in a horizontal StackPanel with a 10x10, CornerRadius 5, 8px-gap circular Border marker — identical dimensions and spacing conventions to the Inference Activity indicator dot. The text remains visible, so meaning never depends on colour alone.

### 4. InferenceManager.Tests/InferenceActivityMonitoringTests.cs
New focused test class `TelemetryCollectionStatusIndicatorTests` (4 tests):
- `EveryTelemetryCollectionStatusHasADefinedOpaqueAccent` — every status maps to a fully opaque colour; the four states are pairwise distinguishable.
- `TelemetryCollectionAccentsReuseTheExistingActivityPalette` — reference-equality: each telemetry accent is the identical brush instance as the corresponding activity accent (palette reuse verified).
- `MarkerFollowsVerifiedCollectionStatesAndRaisesNotifications` — grey -> teal -> blue -> amber (Minimal) -> blue (back to Standard), with PropertyChanged verification.
- `MarkerIsGreyWhenCollectionStopsAfterTheServerStops` — blue -> grey on collection stop.

## Verified state-to-colour mappings
| State | Colour | Evidence |
|---|---|---|
| Collecting, server idle | Teal #FF4E8F86 | `IsCollecting && ActiveSlots == 0` |
| Collecting, inference active | Blue #FF2E6FDB | `IsCollecting && ActiveSlots > 0` |
| Collection suspended (incl. Minimal) | Amber #FFB59A3A | `!IsAnyTelemetryCollecting` |
| Telemetry unavailable / server stopped | Grey #FF6E7681 | `!IsCollecting` |
| Collection failure | **Not mapped (unsupported)** | No reliable telemetry-collection failure state exists |

## Unsupported state reported (not invented)
- **Red / confirmed collection failure:** `InferenceTelemetrySnapshot` exposes only a boolean `IsCollecting`; a stopped and a failed server instance are indistinguishable at the telemetry-snapshot level (both clear `IsCollecting` via `EndInstance`). No existing reliable error state distinguishes collection failure, so per the task rules no red mapping was introduced. The lifecycle-level `InferenceActivityState.Failed` state exists, but it describes server lifecycle failure, not telemetry collection failure, and is already colour-coded red on the Inference Activity indicator itself.

## Dashboard note
The Dashboard view has no equivalent telemetry collection status text indicator (its server status and inference activity indicators already carry the activity dot). There was therefore no equivalent Dashboard telemetry status marker to style; the shared palette in `InferenceActivityText` guarantees consistency if one is added later.

## Validation
- Release build: succeeded, 0 warnings, 0 errors.
- Full test suite (Release): 328 passed, 0 failed, 0 skipped.
- No publish, no commit performed.
