# Inference Manager — Task 9d.1 Correction Report

Configuration comparison dialog corrections and invalid snapshot handling.

- Date: 19 December 2026 (UTC)
- Repository: ., branch `main`, HEAD `def4041` (unchanged; nothing staged or committed)
- Build: `dotnet build .\InferenceManager.slnx -c Release` — succeeded, 0 warnings, 0 errors (~4 s)
- Tests: `dotnet test .\InferenceManager.slnx -c Release --no-build` — **Passed! Failed: 0, Passed: 425, Skipped: 425 total** (~8 s wall including host start; test execution reported 6 s)

## Timings

- Agent session segment (this correction task, resumed from the 9d session checkpoint): start ≈ 22:05 UTC, finish ≈ 22:25 UTC, total elapsed ≈ 20 minutes of agent time.
- Build duration: ~4 s (final incremental Release build).
- Test duration: ~8 s (test host reported 6 s execution).
- No blockers; one build retry was required (see Retries).

## Test count change

Baseline after Task 9d: 420 passing. Now 425 passing: **+5 new focused regression tests**, 0 failed, 0 skipped. Three existing tests were updated (label assertions only) — no tests removed.

## Fixes delivered

### 1. ConfigurationComparisonWindow.cs (dialog layout and selection)

- Removed the window-private `ComparisonSource` type; sources are now built by the tested `ConfigurationComparisonDisplay.BuildSources` helper: the live current-configuration source first, then every saved profile in list order.
- **Both labelled selectors are now added exactly once**, at grid columns 0 and 1, via a single small `AtColumn<T>` helper. The old bug (only the left selector added, then moved to column 1) is gone.
- `ColumnHeader` and `RowGrid` assign Setting = column 0, Left value = column 1, Right value = column 2 through the same `AtColumn` helper, so every row's three children land in the intended cells.
- Initial selection uses the extracted, unit-tested logic: `SelectInitialLeftIndex` matches the Manage-profiles selection **by profile identity** (`ReferenceEquals`), never by name; `SelectInitialRightIndex` always selects the live source. The live source is a distinct identity even when a saved profile is deliberately named "Current settings (live)" — the label is `Current settings (live)` and profiles use their own names.
- Units added to relevant labels in the comparison engine: "Context length (tokens)", "Per-slot context limit (tokens)", "Hardware sampling interval (ms)", "Hardware inventory refresh interval (ms)", "Telemetry display refresh interval (ms)".
- Scrolling, wrapping, summary, count and "Show differences only" filtering behaviour preserved unchanged.

### 2. MainWindow.axaml.cs (dialog ownership and focus)

- Added `_profileManagementDialog` tracking: `OnManageProfilesRequested` records the Manage profiles window before `ShowDialog` and clears it afterwards.
- `OnCompareRequested` now uses the Manage profiles window as the comparison dialog's owner when it is open (otherwise the main window), and calls `Activate()` on it after the comparison dialog closes so focus returns to it.
- Handler wiring is unchanged and still exactly once per profile view model (detach/reattach in `OnDataContextChanged`), so repeated open/close never duplicates subscriptions or prompts.

### 3. ConfigurationComparison.cs (invalid snapshot handling and default equivalence)

- `Compare` now validates both sides **before dereferencing**: null side → existing `SnapshotUnavailableMessage`; `Monitoring` missing, any null value in `MetricPreferences`, any null per-GPU overrides dictionary (e.g. `"GPU-A": null`), or any null inner per-GPU preference entry → new `ConfigurationComparer.InvalidMonitoringMessage` ("Configuration contains invalid monitoring preference entries.").
- The affected side(s) are marked unavailable through the **existing result model** (`LeftMessage`/`RightMessage`, `IsComplete = false`, empty groups) — the invalid side is never silently treated as identical, no source files are repaired or written, and unrelated exceptions are not swallowed (only these specific null-entry conditions are detected).
- **Global default equivalence**: global monitoring rows now normalise an explicitly stored `Displayed` state to the same non-explicit status as an absent preference (new `IsGlobal` flag on `MonitoringMetricComparison`), so comparing default global GPU fan On against explicitly stored `Displayed` reports **zero** differences, and global rows are never labelled "(inherited)". Per-GPU rows keep the raw explicit/inherited distinction and independent flags (existing `ReliabilityOnlyEntriesInheritTheGlobalPreference` test still passes).
- Credential exclusion, Hidden/Disabled equivalence, read-only behaviour and Linux case-sensitive path semantics unchanged.

## Files modified

- `InferenceManager.Core\Profiles\ConfigurationComparison.cs` (untracked, new in 9d) — validation, normalisation, unit labels.
- `InferenceManager.UI\Views\ConfigurationComparisonDisplay.cs` (untracked, new in 9d) — `CurrentSettingsLabel`, `ConfigurationComparisonSource`, `BuildSources`, `SelectInitialLeftIndex`/`SelectInitialRightIndex`, global inherited-label fix.
- `InferenceManager.UI\Views\ConfigurationComparisonWindow.cs` (untracked, new in 9d) — both selectors at columns 0/1, column assignments via `AtColumn`, identity-based initial selection.
- `InferenceManager.UI\Views\MainWindow.axaml.cs` (modified) — Manage profiles window ownership and focus return for the Compare dialog.
- `InferenceManager.Tests\ConfigurationComparisonTests.cs` (untracked, new in 9d) — 3 label-assertion updates, 5 new tests.
- Untouched: AGENTS.md, PROJECT_STATUS.md (pre-existing modification preserved), SPECIFICATION.md, all other sources.

## New tests (5)

1. `NullGlobalMetricPreferenceEntryMarksAffectedSideUnavailable` — reproduces both Atlas fixtures: `{"Monitoring":{"MetricPreferences":{"GpuFan":null}}}` via `JsonSerializer.Deserialize`, and the same null entry injected in-memory on either side.
2. `NullPerGpuEntriesMarkAffectedSideUnavailable` — `{"Monitoring":{"GpuMetricPreferences":{"GPU-A":null}}}` fixture, a null individual per-GPU preference entry, and both sides invalid simultaneously.
3. `GlobalDefaultEquivalenceWithExplicitDisplayedReportsNoDifferences` — default vs explicitly stored `Displayed` → 0 differences; global row formats as plain "On".
4. `SelectorSourcesDistinguishLiveSettingsFromSameNamedProfile` — a saved profile named exactly like the live source; identity-based initial left selection and right default verified through the extracted selection logic.
5. `InitialLeftSelectionFallsBackToProtectedBaseline` — protected-baseline fallback when nothing is selected; identity selection wins over fallback; graceful default without any baseline.

## Verification evidence

- `git diff --check HEAD` — clean (exit 0).
- Release build — succeeded, 0 warnings, 0 errors.
- Release tests — 425 passed, 0 failed, 0 skipped.
- Final `git status --short --untracked-files=all`: the four expected modifications plus the four untracked 9d/9d.1 files only; PROJECT_STATUS.md pre-existing modification untouched; nothing staged or committed.

## Known limitations

- **No Linux acceptance performed** — claims remain limited to compilation and automated tests on Windows.
- The test project has no Avalonia headless support (no framework added, per task scope). Actual visual column placement of the selectors/rows was therefore verified by source inspection of the single `AtColumn` assignment path plus the unit-tested selection logic; selector-driven grid construction is not exercised at runtime by tests.
- Interactive dialog behaviour (modal ownership, focus return on Linux window managers) awaits Atlas/acceptance testing.

## Retries and blockers

- One build retry: first build failed with 3 × CS1061 (`FindIndex` on `IReadOnlyList`) and 2 × CS8602 null-dereference warnings; fixed by replacing `FindIndex` with a small private `IndexOf` loop and restructuring the `Compare` guard so flow analysis knows both sides are non-null afterwards. Rebuild clean.
- No other blockers.

## Recommended concise Linux acceptance checks

1. Open Configuration → Manage profiles → Compare… with ≥1 saved profile: confirm both labelled selectors render side by side and every row shows Setting / Left value / Right value in three aligned columns.
2. Toggle both selectors and the "Show differences only" box — totals refresh immediately; compare Current settings (live) against itself shows "No differences".
3. Save a profile containing the malformed fixture `{"Monitoring":{"MetricPreferences":{"GpuFan":null}}}` and compare it — the affected side must report the invalid-entries message, never a crash or a false "identical".
4. Compare against the Verified baseline: initial left selection follows the Manage-profiles selection / protected baseline; closing Compare returns focus to Manage profiles.
5. Confirm long model/backend paths wrap and the dialog stays usable at reduced window size.
