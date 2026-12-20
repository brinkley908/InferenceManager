# Task 6a Completion Report — Correct Suspended Telemetry Presentation

**Task:** AIM Task 6a — Correct Suspended Telemetry Presentation
**Repository:** InferenceManager (working directory `.`)
**Status:** Complete — all changes presentation-layer only; collection architecture unchanged.

## Root Cause

Task 6 confirmed that Minimal monitoring mode correctly suspends optional sampling and telemetry parsing (`MonitoringSettings.IsAnyTelemetryCollecting` becomes false and `InferenceActivityMonitor` correctly reports the `Suspended` activity state). The defect was confined to view-model presentation, which never consulted the suspension gate:

1. **Frozen slot cards presented as live.** `MonitoringView.axaml` showed the "Inference slots" section whenever `Slots.Count > 0`, with no regard for suspension, so stale slot cards (including frozen "Processing"-style in-flight state) stayed visible in Minimal mode.
2. **`InferenceTelemetryStatusText` claimed live collection.** It derived its text from the last telemetry snapshot's `IsCollecting` flag, which stays true in the frozen snapshot after suspension, so the page kept saying "Collecting live telemetry…".
3. **Stale slot counts presented as live.** `ActiveSlotsText` / `ActivitySlotsText` (Monitoring) and `ActiveSlotsText` (Dashboard) formatted the last known snapshot's active/configured slot pair with no suspension awareness.

Secondary (test-side) finding: `LlamaCppTelemetrySource` only creates per-slot card entries for slot-attributed log lines; unattributed in-flight lines increment an internal counter without producing a slot card. The new regression fixture therefore feeds a slot-attributed generation line and shares one `MonitoringSettings` instance across controller, Dashboard and Monitoring view-models, mirroring the application wiring.

## Fix (smallest appropriate correction, presentation only)

No underlying historical data is cleared. The gate used everywhere is the existing `MonitoringSettings.IsAnyTelemetryCollecting`.

### Modified files

1. **`InferenceManager.UI\ViewModels\MonitoringViewModel.cs`**
   - Added `IsTelemetrySuspended` and `IsSlotsSectionVisible` (visible only when slot cards exist **and** telemetry is collecting).
   - `ActiveSlotsText` and `ActivitySlotsText` return `MetricFormat.NotAvailable` ("—") while suspended — suppressed, not zero.
   - `InferenceTelemetryStatusText` reports "Telemetry monitoring suspended — showing the last completed request's statistics only." (when a completed-request timestamp exists) or "…no live telemetry is being collected." instead of claiming live collection; live/stopped wording restored otherwise.
   - `OnMonitoringMetricsChanged` now raises change notifications for `IsTelemetrySuspended`, `IsSlotsSectionVisible`, `InferenceTelemetryStatusText`, `ActivitySlotsText`, `ActiveSlotsText`; `ApplyTelemetry` raises `IsSlotsSectionVisible` after rebuilding slot cards.

2. **`InferenceManager.UI\Views\MonitoringView.axaml`**
   - "Inference slots" section header now binds `IsVisible="{Binding IsSlotsSectionVisible}"` instead of `Slots.Count`, hiding frozen slot cards while suspended.

3. **`InferenceManager.UI\ViewModels\DashboardViewModel.cs`**
   - `ActiveSlotsText` returns `MetricFormat.NotAvailable` while suspended, keeping Dashboard consistent with Monitoring; `OnMonitoringMetricsChanged` raises its notification.

Preserved as required: server uptime text, lifecycle/completed-request counters, the `Suspended` activity state ("Monitoring suspended / telemetry unavailable"), and explicitly labelled historical measurements (e.g. "Last completed request…" basis text). Returning to Standard flips `IsAnyTelemetryCollecting` back on, which restores the live presentation on the same objects — no inference restart, no data cleared.

## Regression tests added

`InferenceManager.Tests\InferenceActivityMonitoringTests.cs` — new `SuspendedTelemetryPresentationTests` class (shared `Fixture` wires `Settings.MetricsChanged → ActivityMonitor`, `Source.TelemetryUpdated → ActivityMonitor`, and a single shared `MonitoringSettings` across controller/Dashboard/Monitoring):

1. **`SuspensionHidesSlotsSectionAndSuppressesStaleCounts`** — live baseline (slots visible, live status text) → `ApplyMode(Minimal)` → slots section hidden, underlying slot data preserved, stale slot counts suppressed to "—" in both views, status no longer claims live collection, uptime/`CompletedRequestsText`/`Suspended` state preserved, historical "Last completed request" measurement retained.
2. **`SuspensionRaisesPropertyChangedForSuspendedPresentation`** — suspension raises `IsSlotsSectionVisible`, `InferenceTelemetryStatusText`, `ActivitySlotsText`, `ActiveSlotsText` (Monitoring) and `ActiveSlotsText` (Dashboard) notifications, with suppressed values behind them.
3. **`ReturningToStandardRestoresLivePresentationWithoutRestart`** — Minimal→Standard restores visible slots, live status text, live slot counts, non-suspended state text and the completed-request counter on the same objects; controller lifecycle state unchanged (no restart).

## Results

- **Release build:** succeeded — 0 warnings, 0 errors. Build elapsed: **1.1 s** (clean incremental solution build).
- **Full test suite:** **Passed: 307, Failed: 0, Skipped: 0** (304 pre-existing tests preserved + 3 new). Test elapsed: **4.6 s** (`dotnet test -c Release --no-build`); test-framework internal duration 3 s.

## Timing (actual)

- **Start:** 2026-12-17 20:02:46 +00:00
- **End:** 2026-12-17 20:53:39 +00:00
- **Elapsed:** ~50 min 53 s
- **Build duration:** 1.1 s (separate) — **Test duration:** 4.6 s (separate)

## Remaining manual verification steps

1. Run the app against a real llama-server in Standard mode; confirm slot cards, "Collecting live telemetry…" status and slot pair counts appear live.
2. Switch to Minimal monitoring while inference is running; confirm the Inference slots section disappears, Dashboard and Monitoring both show "—" for slot counts, the status reads "Telemetry monitoring suspended…", uptime/lifecycle counters remain, and the activity state shows "Monitoring suspended / telemetry unavailable".
3. Switch back to Standard **without restarting inference**; confirm live presentation returns immediately (slot cards reappear, status reverts, no restart required).
4. Visually confirm Dashboard/Monitoring consistency for the suppressed and resumed states, and that toggling individual telemetry metrics off (all off) produces the same suppression behaviour.

## Constraints honoured

No publish, no commit, no push, no inference restart, Task 7 not begun. Working tree contains only the four modified files listed above (uncommitted).
