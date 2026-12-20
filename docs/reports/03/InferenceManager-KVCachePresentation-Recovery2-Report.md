# InferenceManager — Task 3 Recovery (Recovery 2) — KV Cache Presentation

## Timestamps
- Start: 2026-12-16 23:09:44 (local)
- End: 2026-12-16 23:15:58 (local)
- Total execution duration: ~6.2 minutes
- Release build duration: ~1–3 s (incremental; clean-project compile 0 warnings, 0 errors)
- Test run duration: ~3 s (dotnet test); total test invocation ~6 s

## Recovered state (from two interrupted attempts)
All pre-existing uncommitted changes were preserved (no reset/stash/revert/commit/push performed). Recovered, already-complete work included:
- `MetricFormat.FormatPercentWithTrailingZeros` for the ContextOccupancy percentage.
- ContextOccupancyCard split into `OccupiedCapacityText` / `BasisSlotText` properties and XAML layout (plus `PercentUnavailableText` binding).
- `InferenceActivityText` split helpers (`OccupancyOccupiedCapacityText`, `OccupancyBasisSlotText`) with legacy `OccupancyDetailText` marked obsolete.
- Dashboard/Monitoring view-model property splits and view bindings updated to the new split properties.
- New `MonitoringMetric.KvCacheUtilization = 13` enum value and settings-based `IsKvCacheVisible` visibility for the KV cache card (default state is Displayed, so the card renders unless the user disables it).
- Unrelated-in-scope but preserved prior-session tweaks (completed-requests text, always-visible activity card, card font/spacing adjustments) left untouched.
- A prior-session note file `KVCachePresentationChanges.md` (untracked) documented the intended KV-cache plan; build/test verification had not been completed.

## What remained unfinished (completed in this session)
1. **KV cache unavailable presentation** — `MonitoringViewModel.KvCacheText` still returned the single-line `"— (backend does not report it)"`. Changed to:
   - Primary metric (`Value`, large font): em dash `—` (i.e. `MetricFormat.NotAvailable`).
   - Secondary text (`Detail`, smaller muted font): `Not reported by backend`, via new `MonitoringViewModel.KvCacheDetail` property (bound in MonitoringView.axaml, replacing the static `Detail="physical memory"`; valid measurements still show `physical memory`).
2. **Broken binding** — MonitoringView.axaml bound `KvCacheVisible`; the view-model property is `IsKvCacheVisible` (build error AVLN2000). Fixed.
3. **Dead/misleading helper** — removed unused `MetricFormat.FormatUnavailableWithMessage()` (its doc claimed XAML handled two-tier text, which was not the case; the two-tier presentation is now done via Value + Detail).
4. **Obsolete-property test breakage** — tests referencing `ContextOccupancyDetailText` updated to the new split properties (removed CS0618 warnings and a CS1061 error).
5. **New focused regression tests** (`KvCacheUtilizationPresentationTests` in InferenceActivityMonitoringTests.cs):
   - Unavailable KV cache shows `—` primary + `Not reported by backend` secondary.
   - Valid zero measurement preserved as `0 %`.
   - Non-zero measurement preserved (`45.3 %`).

## Scope notes
- Presentation-only: no telemetry calculations, backend integrations, polling or unrelated controls changed.
- Valid zero vs. unavailable remain distinct (zero is never fabricated for null).
- Dashboard view contains no KV-cache card (it shows the per-slot Context occupancy card instead); the KV-cache utilisation card exists only in the Monitoring view, so the em-dash/"Not reported by backend" presentation is applied there. Suspended/inactive monitoring states are unaffected (KV card visibility is settings-driven via the new metric enum; activity-state presentation unchanged).

## Modified files (this session, on top of recovered changes)
- `InferenceManager.UI/ViewModels/MonitoringViewModel.cs` — KvCacheText fallback, new KvCacheDetail property, notify list entry.
- `InferenceManager.UI/Views/MonitoringView.axaml` — Detail binding to KvCacheDetail; fixed IsKvCacheVisible binding.
- `InferenceManager.Core/MetricFormat.cs` — removed dead FormatUnavailableWithMessage.
- `InferenceManager.Tests/InferenceActivityMonitoringTests.cs` — 3 new KV-cache regression tests; obsolete-property references updated.

## Build results
- `dotnet build -c Release`: **succeeded, 0 warnings, 0 errors** (verified twice).

## Test results
- `dotnet test -c Release`: **274 passed, 0 failed, 0 skipped** (previous baseline 271; +3 new KV-cache presentation tests).

## Outstanding visual verification
- Live visual verification is still outstanding: run the app, start the llama.cpp backend (which does not report physical KV-cache utilisation) and confirm the Monitoring KV-cache card shows the large em dash with the smaller "Not reported by backend" secondary text, with no clipping/overlap at default window sizes.
