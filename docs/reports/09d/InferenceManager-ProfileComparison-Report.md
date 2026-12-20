# Inference Manager — Task 9d: Configuration Profile Comparison

**Date:** 2026-12-19
**Repository:** . (InferenceManager)
**Branch:** main, HEAD def4041 (unchanged — nothing staged, committed or pushed)
**Baseline:** 399 passing Release tests → **420 passing, 0 failed, 0 skipped**

## Timing

| Item | Value |
|---|---|
| Agent start (first git inspection) | ~2026-12-19T20:34Z |
| Agent finish (report written) | ~2026-12-19T21:30Z |
| **Total elapsed agent time** | **~56 minutes** |
| Estimated duration in task brief | 10–15 minutes |
| Release build (final full solution build, measured) | ~6.4 s |
| Full test run (measured, `--no-build`) | ~7.7 s (6 s internal) |

The elapsed time exceeded the estimate primarily because of compile-error iteration
cycles (five distinct error classes on the first UI build, one on the first test
build, and one test-logic failure) and because the comparison coverage matrix
(every supported setting, per-GPU rows, credential-exclusion scans) required a
large focused test file. The final incremental build + test cycle is well within
the estimate.

## Files created

1. `InferenceManager.Core\Profiles\ConfigurationComparison.cs` — platform-independent comparison engine.
2. `InferenceManager.UI\Views\ConfigurationComparisonDisplay.cs` — value formatting and difference filtering (presentation concerns kept in UI).
3. `InferenceManager.UI\Views\ConfigurationComparisonWindow.cs` — code-only Avalonia dialog "Compare configurations".
4. `InferenceManager.Tests\ConfigurationComparisonTests.cs` — 21 focused xUnit tests.

## Files modified

1. `InferenceManager.UI\ViewModels\ProfilesViewModel.cs` — added `CompareRequested` event, `CompareConfigurations` command (CanExecute when at least one profile exists), `LiveSettings` property exposing the working configuration, `NotifyCanExecuteChanged` on reload.
2. `InferenceManager.UI\Views\ProfilesView.axaml` — "Compare…" button in the existing Manage profiles dialog (no new toolbar button, no sidebar entry).
3. `InferenceManager.UI\Views\MainWindow.axaml.cs` — `CompareRequested` wiring with duplicate-subscription protection (`_wiredProfiles` field; previous handler detached on data-context change), modal dialog opening.
4. `PROJECT_STATUS.md` — pre-existing modification preserved untouched (per instructions this task must not modify it).

No other files touched; AGENTS.md untouched; no dependencies added.

## Architecture and implementation summary

- **Core (platform-independent):** `ConfigurationComparer.Compare(InferenceServerSettings?, InferenceServerSettings?)` produces a `ConfigurationComparisonResult` with logically grouped rows (`ConfigurationComparisonGroup`), each row carrying typed `object?` left/right values and an `IsDifferent` flag. No UI, no file system, no reflection, no JSON serialization — an explicit allowlist of comparable properties.
- **UI:** `ConfigurationComparisonWindow` (resizable, dark-theme, code-only to match existing dialog style) with two configuration selectors ("Current settings" plus every saved profile), a "Show differences only" checkbox (checked by default), aligned three-column rows (Setting / Left / Right, 2.2\*/1.7\*/1.7\* star widths), group headers, footer difference count or identical message, and Close button. `ConfigurationComparisonDisplay.FormatValue` renders typed values (booleans → On/Off, integers → invariant "N0" grouping, null/empty → "Not set", lists → joined with order preserved, monitoring states → "On/Off (inherited) · unreliable").
- **Initial selection:** left = profile selected in Manage profiles, else protected baseline, else current settings; right = Current settings. No profile is ever applied and no settings are written.
- **Event hygiene:** opening/closing repeatedly cannot duplicate subscriptions — `MainWindow` detaches the previous `ProfilesViewModel.CompareRequested` handler before wiring; a fresh dialog instance is created per opening.

## Configuration fields covered (non-secret only)

**Backend and paths:** llama-server executable; backend library directories (ordered list); model search directories (ordered list); selected model path; simulation/mock-model mode.
**Network:** API host; API port.
**Inference:** context length; parallel slots; GPU devices; split mode; automatic GPU fitting; flash attention.
**KV cache:** unified KV cache; per-slot context limit; K cache quantisation; V cache quantisation.
**Vision:** enable vision; selected multimodal projector path.
**Monitoring:** mode; hardware sampling interval; hardware inventory refresh interval; telemetry display refresh interval; live log viewer updates; reset-statistics-on-mode-change; every global metric state (union of the known metric enum and any persisted dictionary keys); per-GPU metric states and reliability flags (union of GPU identity keys present on either side × all GPU metrics).

**Excluded by design:** `ApiKey` (never read by the comparer), and all profile metadata (name, ID, creation timestamp, protected-baseline designation).

## Comparison semantics

- Strings compared with `StringComparison.Ordinal` — case-sensitive, preserving Linux path semantics.
- Lists compared element-wise in order (order affects behaviour, e.g. search directories).
- Dictionaries compared by key and value, independent of enumeration order.
- Booleans displayed as On/Off; integers with invariant digit grouping; null and empty-string unset values rendered as "Not set" while null remains distinct from empty in the underlying data.
- Monitoring: legacy `Hidden` normalised to `Disabled` via the existing `GetState`/`GetGpuState`; per-GPU entries with only a reliability flag inherit the effective global state; `StateIsExplicit` distinguishes inherited from explicit preferences; both global and per-GPU reliability flags preserved in the display string.
- GPUs matched by stable identity keys only, never display names.
- Comparing identical configurations (including a configuration with itself, or two profiles with identical settings) reports zero differences; comparing the same configuration on both sides raises no errors.
- A null/unavailable side yields a clear "snapshot unavailable" message with no rows and no exception.

## Credential exclusion safeguards

- The comparer has no reference to `ApiKey`; the property is simply absent from the allowlist — no masked row, no tooltip, no log, no exception path can carry it.
- Tests `ConfigurationsDifferingOnlyInApiKeyCompareAsIdentical` and `ComparisonNeverExposesCredentialValues` enforce this: a credential-only difference yields zero differences, and a credential value planted in each side is scanned for across all rendered row text and never appears.

## Read-only guarantees

The dialog reads settings objects only; no `Save`, no profile store write, no `ApplyProfile`, no hardware discovery or polling is invoked on open, compare or close. `ComparisonNeverMutatesEitherSource` serialises both sources to JSON before and after comparison in both orientations and asserts byte equality.

## Tests added and results

21 new tests in `ConfigurationComparisonTests.cs` (all passing):

1. IdenticalProfilesReportZeroDifferences
2. DifferentProfileMetadataDoesNotCauseDifferences
3. SingleChangedSettingProducesExactlyOneExpectedDifference
4. MultipleDifferencesAreGroupedCorrectly
5. EverySupportedSettingIsCompared (mutates each supported field and asserts exactly one difference)
6. ConfigurationsDifferingOnlyInApiKeyCompareAsIdentical
7. ComparisonNeverExposesCredentialValues
8. ComparisonAgainstUnsavedCurrentWorkingSettings
9. TypedValuesUseReadableDisplayFormatting
10. NullableAndBooleanValuesPreserveUnsetMeaning
11. ListOrderIsSignificant
12. ModelAndBackendPathsAreCaseSensitive
13. DictionaryInsertionOrderDoesNotAffectComparison
14. LegacyHiddenIsEquivalentToDisabled
15. PerGpuPreferencesMatchByIdentityNotDisplayName
16. ReliabilityOnlyEntriesInheritTheGlobalPreference
17. ProtectedBaselineSnapshotComparesNormally
18. ComparisonNeverMutatesEitherSource
19. MissingSnapshotsAreHandledSafely
20. ShowDifferencesOnlyFilteringKeepsOnlyDifferingRowsAndGroups
21. ComparingDifferentSelectionsRefreshesToDifferentTotals

**Verification results:**
- `git diff --check HEAD` — clean (exit 0).
- `dotnet build .\InferenceManager.slnx -c Release` — succeeded, 0 warnings, 0 errors.
- `dotnet test .\InferenceManager.slnx -c Release --no-build` — **Passed: 420, Failed: 0, Skipped: 0** (baseline 399 + 21 new; exactly +21, no baseline tests removed or altered).

## Known limitations

- Interactive Linux acceptance has **not** been performed; this report is based on Windows compilation and automated tests only.
- The comparison dialog is code-only (consistent with the existing ConfirmationDialog/NamePromptDialog pattern); no XAML previewer support.
- Per-GPU comparison relies on stable identity keys already present in persisted settings; if a GPU is absent from one side it shows as inherited/unset rather than an error, by design.
- Long path values wrap within their column; extremely long values rely on the resizable dialog and window scrolling rather than tooltips.

## Retries and blockers

- UI build attempt 1 failed with five error classes (parameter-name mismatch on `MonitoringGroup`, CS0165 unassigned out variable, CS0149 method-group `Zip`, missing `ColumnDefinitions` ctor, cascading CS0103) — all fixed; UI build green.
- Test build attempt 1 failed on a missing `using InferenceManager.UI.ViewModels;` — fixed.
- First full test run: 419/420 — `PerGpuPreferencesMatchByIdentityNotDisplayName` had an incorrect row-count expectation (per-GPU rows exist for every GPU metric, not only the changed one); test corrected, full suite green.
- No blockers remain.

## Recommended Linux acceptance checks (concise)

1. Launch on Linux; open Manage profiles → "Compare…" appears and is enabled with ≥1 saved profile.
2. Compare Current settings vs a saved profile: differences render, checkbox filter toggles instantly.
3. Compare a profile with itself: "identical" message; repeat open/close ×5 — no duplicate prompts or subscriptions.
4. Verify case-sensitive paths compare as different (`/Models/A.gguf` vs `/models/a.gguf`).
5. Confirm no settings file mtime change and no inference start/stop during open/compare/close.
6. Window resize to a small size: selectors, checkbox and Close remain reachable.

## Final Git status

```
 M InferenceManager.UI/ViewModels/ProfilesViewModel.cs
 M InferenceManager.UI/Views/MainWindow.axaml.cs
 M InferenceManager.UI/Views/ProfilesView.axaml
 M PROJECT_STATUS.md            (pre-existing modification, preserved untouched)
?? InferenceManager.Core/Profiles/ConfigurationComparison.cs
?? InferenceManager.Tests/ConfigurationComparisonTests.cs
?? InferenceManager.UI/Views/ConfigurationComparisonDisplay.cs
?? InferenceManager.UI/Views/ConfigurationComparisonWindow.cs
```

HEAD remains def4041; nothing staged, committed, pushed, reset or stashed.
