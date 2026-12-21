# InferenceManager 9e.2b.6 — Export Dialog Integration and Final Correction

## Timing

- Task start (system clock): 2026-12-21 20:24:33 UTC
- Verification complete (system clock): 2026-12-21 20:26:27 UTC (build+test pass)
- Estimated duration: 10–15 minutes
- Actual elapsed time: ~2–10 minutes (report completion shortly after the last
  verification reading; each increment counted once)
- Retries: none — all three corrections applied cleanly on first attempt.

## Root causes and corrections

### Correction 1 — Filename textbox integration (ExportDestinationDialog.cs)

Root cause: the suggested filename was assigned only to the selection object
(`_selection.SetFileName`); `_fileNameBox.Text` was never populated, and the
`TextChanged` handler only refreshed presentation without feeding the edited
text back into the selection. Export therefore accepted the original suggestion
regardless of what the user typed.

Correction:
- `Opened` now assigns `_fileNameBox.Text = suggestedFileName`, populating the
  actual textbox; the explicit `_selection.SetFileName` call remains as a
  belt-and-braces sync covering the empty-suggestion case where no
  TextChanged event fires. Focus and SelectAll are unchanged.
- The `TextChanged` handler now synchronises `_selection.SetFileName(_fileNameBox.Text)`
  before `RefreshValidation()`, so every edit updates the production selection
  object, the inline error, the Export button state and the destination preview.
- The Export click handler synchronises `_selection.SetFileName(_fileNameBox.Text)`
  immediately before `Accept()`, so acceptance always revalidates the current
  textbox contents — never a stale suggestion — and Export is only closed on a
  non-null accepted destination.

### Correction 2 — Stale accepted destination (ExportDestinationSelection.cs)

Root cause: `Accept()` returned `AcceptedDestination` unconditionally, and
`Revalidate()` never cleared it, so accepting `first.json` then entering
`bad.txt` and accepting again returned the stale `first.json` path.

Correction:
- `Revalidate()` clears `AcceptedDestination` first: any filename or folder
  change invalidates a previous acceptance.
- `Accept()` sets `AcceptedDestination = null` when revalidation fails, so a
  failed acceptance always returns null and failed validation can never retain
  an accepted destination.
- The candidate/accepted distinction is preserved: `CandidateDestination`
  remains validation-derived; only successful explicit acceptance populates
  `AcceptedDestination`; `Cancel()` still clears it.

### Correction 3 — Browse cancellation (ExportDestinationDialog.cs)

Root cause: `OperationCanceledException` was caught together with
`NotSupportedException` and reported as an unavailable-provider error.

Correction: `OperationCanceledException` is now caught separately and treated
as ordinary user cancellation — the previously selected valid folder and file
name are preserved, no error is shown, and the export is never implicitly
accepted. `NotSupportedException` still produces the inline unavailable-provider
message and disables Export. The `finally` block still restores focus to the
dialog.

## Mandatory production-flow verification table

Traced through the final on-disk sources (source inspection), with automated
test evidence noted where it exists. "Accepted" = `_selection.AcceptedDestination`.

| # | Scenario | Handler executed | State updated | Accepted destination | File write possible |
|---|----------|------------------|---------------|--------------------|--------------------|
| A | Dialog opens with suggestion | `Opened` → SetFolder, textbox prefill (TextChanged sync) + explicit SetFileName, RefreshValidation | candidate + validation; textbox text | null | No |
| B | User types a different valid filename | `TextChanged` → SetFileName → Revalidate | candidate; acceptance cleared by Revalidate | null until Export | No |
| C | User enters an invalid extension | `TextChanged` → SetFileName throws caught → ValidationIssue | ValidationIssue set; Export disabled | null | No |
| D | User corrects the invalid extension | `TextChanged` → SetFileName → Revalidate | ValidationIssue cleared; Export re-enabled | null until Export | No |
| E | User changes the destination folder | Browse → SetFolder → Revalidate | folder; filename revalidated; acceptance cleared | null until Export | No |
| F | User cancels folder browsing | empty result `return`, or `OperationCanceledException` catch → `return`; `finally` restores focus | none (previous folder/name retained) | null | No |
| G | Cancel button with valid input | `CancelAndClose` → `Cancel()` → `Close()` | acceptance cleared | null | No |
| H | Escape with valid input | KeyDown → `CancelAndClose` → `Cancel()` → `Close()` | acceptance cleared | null | No |
| I | Window X close with valid input | `Close()`; acceptance is null because only the Export click sets it and that click closes the dialog immediately | none | null (initial value never promoted) | No |
| J | Export to a new filename | Export click → sync textbox → `Accept()` (valid → accepted) → Close → seam returns path → view model: `File.Exists` false → exchange writes atomically | acceptance set once, deliberately | set, user-explicit | Yes — intended, no overwrite prompt |
| K | Export to an existing filename | same, then view model `File.Exists` true → dedicated `ExportOverwriteConfirmationHandler` exactly once → on consent, atomic replacement | acceptance set; file replaced atomically | set, user-explicit | Yes — intended, one confirmation |
| L | Refuses overwrite confirmation | dedicated handler returns false → StatusText "cancelled", handler returns before exchange | none | irrelevant (dialog closed; export aborted) | No — existing bytes unchanged |

Note on scenario I: the title-bar close relies on acceptance being null while
the dialog is open — a state guaranteed because the only code path that sets
acceptance (the Export click) closes the dialog immediately afterwards. A
`Closing`-hook cancel was deliberately not added, since it would wipe the
deliberate acceptance on scenario J's close.

## Changed files

- `InferenceManager.UI/Views/ExportDestinationDialog.cs` — textbox prefill and
  edit synchronisation (Correction 1); Browse cancellation separated (Correction 3).
- `InferenceManager.UI/ViewModels/ExportDestinationSelection.cs` — acceptance
  cleared on every revalidation and on failed acceptance (Correction 2).
- `InferenceManager.Tests/ExportDestinationSelectionTests.cs` — 6 new tests.

No other files were modified; all pre-existing uncommitted work preserved.

## Regression coverage (6 new tests; 558 total passing)

- `EditingTheSuggestedFileNameChangesTheResolvedPathAndAcceptanceUsesIt` —
  acceptance uses the edited filename, not the suggestion.
- `InvalidInputFollowingPreviousAcceptanceClearsTheResult` — editing to an
  invalid name clears a prior acceptance.
- `FolderChangeFollowingAcceptanceClearsTheResult` — folder change clears it.
- `FailedAcceptanceNeverReturnsAStaleDestination` — the exact Atlas-reproduced
  sequence (accept, invalid edit, accept again) returns null; corrected input
  then accepts cleanly.
- `CancellationPreservesExistingFilesByteForByte` — cancellation with a fully
  valid candidate targeting an existing file leaves it unchanged.
- `CorrectedValidInputFollowingInvalidInputCanBeAccepted` — invalid → valid
  recovery is acceptable.

All exercise the production `ExportDestinationSelection` logic. These tests do
not and cannot verify the Avalonia textbox event wiring itself; that boundary
remains for interactive Linux acceptance (see below).

## Build and test results

- `git diff --check HEAD`: clean (only the pre-existing benign
  PROJECT_STATUS.md LF→CRLF advisory).
- `dotnet build .\InferenceManager.slnx -c Release`: **0 warnings, 0 errors**.
- `dotnet test .\InferenceManager.slnx -c Release --no-build`:
  **558 passed, 0 failed, 0 skipped** (552 baseline + 6 new).
- Untracked files inspected; final on-disk implementation re-read and traced.

## Evidence distinction

- Source inspection: full production flow A–L traced against the final
  on-disk sources (table above).
- Automated testing: 558 passing Release tests, including 6 new tests of the
  production decision logic.
- Outstanding interactive Linux verification: not performed from this Windows
  session; not claimed here.

## Unresolved limitations

- The Avalonia textbox ↔ selection wiring is verified by source trace only;
  automated tests cover the selection class, not control events.
- Native folder-picker appearance and Escape/X-close behaviour under the Linux
  portal remain for interactive acceptance.

## Recommended Linux interactive acceptance checks

1. Open Export: the suggestion is visible in the textbox and selected; profile
   name displayed separately; Export enabled.
2. Replace the filename with a valid different name: the Destination preview
   updates live; export writes only to the typed name and the suggested target
   is untouched.
3. Enter `bad.txt`: inline error appears and Export disables; correct it and
   Export re-enables.
4. Cancel via Cancel, Escape and X: no file created in every case.
5. Browse then cancel the native picker: previous folder/name retained, no
   error, focus returns to the dialog.
6. Export over an existing file: exactly one AIM overwrite confirmation;
   refusal leaves bytes unchanged.

Stop for independent Atlas review.