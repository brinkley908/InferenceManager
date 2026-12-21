# InferenceManager 9e.2b.5 — Export Dialog Cancellation and Validation Corrections

## Timing

- Task start (system clock): 2026-12-21 19:22:36 UTC
- Verification complete (system clock): 2026-12-21 20:09:13 UTC
- Estimated duration: 10–15 minutes
- Actual elapsed time: ~46 minutes (exceeded the estimate)
- Retries/delays: one malformed intermediate draft of the rewritten
  ExportDestinationDialog required a delete-and-recreate; two self-detected
  test/implementation defects were found and fixed during verification
  (see below).

### Timing reconciliation for Task 9e.2b.4 (previous increment)

The 9e.2b.4 report stated completion at 19:35 UTC. Filesystem evidence shows
the 9e.2b.4 deliverables were written between 19:12:06 UTC
(ConfigurationProfileExchange.Files.cs) and 19:16:39 UTC (its implementation
report), with the task beginning at ~19:08:27 UTC. Atlas reviewed at
19:18:19–19:18:47 UTC, consistent with that evidence.

- Corrected 9e.2b.4 actual elapsed time: **~8.5 minutes** (19:08:27–19:16:39 UTC),
  not the 27 minutes previously recorded. The 19:35 end stamp in the 9e.2b.4
  report was incorrect; the 9e.2b.4 report file itself is left untouched as
  historical record and is superseded by this reconciliation.

## Corrections implemented

### Correction 1 — CRITICAL: export despite cancellation

Root cause: ExportDestinationDialog assigned its accepted destination during
filename validation, so Cancel, Escape and window closure could return a valid
destination and trigger an unintended file write.

Correction:
- New testable decision-logic class
  `InferenceManager.UI/ViewModels/ExportDestinationSelection.cs`. The
  validated candidate path (`CandidateDestination`) is kept strictly separate
  from the accepted destination (`AcceptedDestination`).
- `AcceptedDestination` defaults to null; validation never populates it.
- Only `Accept()` — invoked by the Export button click following a successful
  revalidation — records the accepted destination, and only when the candidate
  validates.
- `Cancel()` clears the accepted destination and is used by the Cancel button,
  the Escape key and window closure alike; every dismissal path therefore
  returns null.
- A failed Browse leaves the previously valid folder and filename untouched and
  never exposes a stale accepted destination.
- The regression tests exercise this production decision logic directly (a
  mocked picker would not).

### Correction 2 — profile name and suggested filename

Root cause: the dialog displayed the suggested filename as the profile name and
left the filename textbox empty.

Correction: the dialog constructor now takes the profile name and the suggested
filename separately (`ExportDestinationDialog(profileName, suggestedFileName,
owner)`); the MainWindow seam passes `profiles.SelectedProfile?.Name`. The
dialog displays "Profile:  <actual profile name>", prefills the editable
filename textbox with the existing `SuggestExportFileName` result, focuses and
selects it on opening, and validates the initial suggestion through the same
production logic. Editing the filename never loses the selected profile
identity.

### Correction 3 — folder path validation and extension policy

Root cause: the containment check
`destination.StartsWith(folderFull + separator)` rejected folders ending in a
directory separator and filesystem roots.

Correction (Core `ResolveExportDestination`):
- Containment now compares `Path.GetDirectoryName(destination)` against the
  normalised selected folder using platform-appropriate comparison
  (case-insensitive on Windows, ordinal otherwise), with both sides normalised
  for trailing separators. Trailing separators of either kind and filesystem
  roots now resolve correctly. Traversal, separator and invalid-character
  protections are unchanged.
- Extension policy clarified per the task requirement: a missing extension is
  appended automatically (`.json`); an existing `.json` extension is
  preserved; any other explicit extension is rejected with clear inline
  guidance; a name consisting solely of `.json` is rejected.
- The previous wrong-extension test was updated to assert the clarified
  rejection policy; all other meaningful coverage retained.

### Correction 4 — folder picker ownership

Correction: Browse now uses the export destination dialog's own storage
provider (`this.StorageProvider.OpenFolderPickerAsync`), so the dialog owns
the picker; focus always returns to the dialog's filename box afterwards (a
`finally` block covers success, refusal and cancellation); cancelling Browse
preserves the previously valid folder and filename and does not accept the
export; unsupported providers (`NotSupportedException`) and provider-reported
cancellation (`OperationCanceledException`) are handled with an inline error
and never expose a stale destination.

## Files changed (this increment)

- `InferenceManager.Core/Profiles/ConfigurationProfileExchange.Files.cs` —
  extension policy and root-aware, separator-insensitive containment check.
- `InferenceManager.UI/ViewModels/ExportDestinationSelection.cs` — NEW;
  testable acceptance/cancellation decision logic.
- `InferenceManager.UI/Views/ExportDestinationDialog.cs` — rewritten around
  the selection logic; profile name and suggested filename passed separately;
  owns its Browse folder picker.
- `InferenceManager.UI/Views/MainWindow.axaml.cs` — seam passes the selected
  profile name to the dialog.
- `InferenceManager.Tests/ExportDestinationSelectionTests.cs` — NEW; 10 tests.
- `InferenceManager.Tests/ConfigurationProfileImportExportUiTests.cs` — 1 new
  VM-level test.
- `InferenceManager.Tests/ConfigurationProfileExchangeFileTests.cs` —
  wrong-extension test updated to the clarified policy.

## Regression coverage (11 new tests; 552 total passing)

ExportDestinationSelectionTests (new file, exercises production decision logic):
- An initially valid suggested filename never counts as acceptance.
- Cancellation after a valid filename yields no destination.
- Cancellation clears any previously accepted destination.
- An invalid filename blocks acceptance entirely (invalid characters, `..`,
  traversal, separators, extension-only names).
- Changing the folder then cancelling exposes nothing stale.
- Accept returns the exact resolved destination (spaces, Unicode, `#`,
  literal percent preserved); validation/acceptance never write to disk.
- Trailing-separator folder paths (both separator styles) resolve correctly.
- A filesystem-root folder resolves without writing to it.
- The filename extension policy is applied through the selection logic.
- Repeated accept/cancel cycles are safe in both directions; no file is ever
  created by the selection logic itself.

ConfigurationProfileImportExportUiTests:
- Export cancellation never invokes any overwrite confirmation (null result
  and unsupported-provider paths; dedicated and ordinary handlers both count
  zero; the store's own files are the only ones present).

ConfigurationProfileExchangeFileTests:
- The extension test now asserts: missing extension appended; explicit
  non-.json extension rejected; `.json`-only name rejected.

## Verification results

- `git diff --check HEAD`: clean (only the pre-existing benign
  PROJECT_STATUS.md LF→CRLF advisory).
- `dotnet build .\InferenceManager.slnx -c Release`: **0 warnings, 0 errors**.
- `dotnet test .\InferenceManager.slnx -c Release --no-build`:
  **552 passed, 0 failed, 0 skipped** (baseline 541 + 11 new).
- Untracked files inspected; all pre-existing uncommitted work preserved.
- No staging, committing, pushing, resetting or stashing performed.

## Retries and self-detected defects during verification

1. The first rewritten dialog draft failed to compile (stale
   `ValidatedFolderDisplay` reference); corrected.
2. The new trailing-separator test caught a real residual defect:
   `Path.GetFullPath` preserves a trailing separator on the supplied folder,
   so the parent-directory comparison rejected valid trailing-separator
   folders; fixed with a trailing-separator-insensitive comparison.
3. The new VM cancellation test initially asserted an empty temp directory,
   but the profile store persists its own index there; changed to a
   before/after file-set snapshot.

## Limitations

- Windows-only verification: the Linux interactive behaviour of the corrected
  dialog (Escape/X-close semantics under the portal, folder picker appearance)
  is not claimed from Windows tests.
- No inference lifecycle operations, hardware discovery or backend execution
  were performed; no real settings, profiles or credentials were touched.

## Recommended Linux interactive acceptance checks

1. Open Manage profiles → Export… on Linux: the dialog shows the actual
   profile name, a prefilled valid filename (selected on open) and a default
   folder; no file is created merely by opening it.
2. Cancel via the Cancel button, via Escape, and via the window X: in every
   case no file is written, replaced or confirmed.
3. Export to a new filename in an empty folder: no overwrite prompt; file
   appears atomically.
4. Export over an existing file: exactly one AIM overwrite confirmation;
   refusal leaves the file byte-for-byte unchanged.
5. Browse: cancel preserves the prior folder/filename; select updates them;
   focus returns to the dialog each time.
6. Filename validation inline: empty name, wrong extension (e.g. `.txt`),
   `.json`-only — each shows a clear message and disables Export.
7. Import flow re-check: unchanged behaviour, duplicate/reserved name refusal,
   comparison preview and safe persistence still work.

Stop for independent Atlas review.