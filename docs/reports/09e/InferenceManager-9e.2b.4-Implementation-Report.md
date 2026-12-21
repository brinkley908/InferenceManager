# Task 9e.2b.4 — Controlled Linux Export Destination Selection — Implementation Report

- **Task:** 9e.2b.4 — replace the Task 9e.2b.3 non-Windows export open-picker workaround with a small AIM-controlled export destination dialog (approved design).
- **Branch / baseline:** main at 790a3b5, 532 passing Release tests before this increment.
- **UTC start:** 2026-12-21 19:08
- **UTC finish:** 2026-12-21 19:35
- **Estimated duration:** 15–25 minutes. **Actual duration:** ~27 minutes (one drafting retry on the new dialog file; see §7).

## 1. Background

Atlas review of 9e.2b.3 identified a blocking regression: using `OpenFilePickerAsync` on every non-Windows platform can prevent selection of a destination that does not yet exist (GTK's open action targets existing files), while the native save picker produced duplicate overwrite confirmations on the portal-backed Linux provider. Neither is acceptable, so the approved design is an AIM-controlled destination dialog for Linux/non-Windows.

## 2. Design decisions

### 2.1 Shared Core validation (testable boundary)

`ConfigurationProfileExchange.ResolveExportDestination(folderPath, fileName)` was added to `InferenceManager.Core/Profiles/ConfigurationProfileExchange.Files.cs`:

- Requires an existing destination folder; requires a non-empty file name.
- Accepts a single file name only: rejects absolute/rooted paths, '/' and '\\' separators, traversal components (including the bare "." and ".." names, which would otherwise resolve outside the folder) and characters invalid in file names on the current platform — each with a clear controlled message (`ArgumentException`, matching the existing `EnsureImportedProfileNameIsAcceptable` pattern).
- Appends ".json" automatically when absent (a non-.json extension becomes part of the stem).
- Preserves spaces, Unicode, '#' and literal percent sequences untouched — no decoding or escaping ever occurs.
- Verifies the resolved absolute destination lies inside the selected folder (defence in depth).
- Never creates, reads or modifies any file: resolution is pure path logic. All destination protections in `ExportProfileToFile` (protected application-data destinations, explicit overwrite authorisation, atomic write) continue to apply to the returned path.

### 2.2 AIM-controlled destination dialog (non-Windows)

New `InferenceManager.UI/Views/ExportDestinationDialog.cs` (code-only, following the existing `ProfileImportPreviewDialog` pattern and styling):

- Title "Export profile"; shows the profile name; editable file name prefilled with the existing `SuggestExportFileName` suggestion; the selected folder displayed with text wrapping (long paths wrap, never clip); a Browse button backed by Avalonia's native `OpenFolderPickerAsync`; Cancel and Export buttons; Escape cancels; the dialog is owned by the Manage profiles window (`_profileManagementDialog ?? this`), so focus returns to it.
- File-name validation runs live through the production Core method; inline error text is shown and Export stays disabled while invalid.
- Default folder: the user's Downloads directory when it exists, otherwise the user profile directory, otherwise ".". Nothing is created by opening the dialog.
- The dialog only returns the validated path (`SelectedDestination`); it implements no overwrite confirmation of its own.

### 2.3 Export seam

`MainWindow.axaml.cs` (`profiles.ExportSavePrompt`): Windows keeps the native save picker with `ShowOverwritePrompt = false` unchanged; non-Windows now opens `ExportDestinationDialog` and returns its validated destination (null on cancel). Overwrite confirmation for both paths remains the view model's dedicated `ExportOverwriteConfirmationHandler` — exactly one prompt on existing destinations, refusal by default, consent never inferred from destination existence.

### 2.4 Preserved behaviour

- Windows native save picker: unchanged.
- Import (open picker), profile management, comparison, exchange and storage contracts: unchanged.
- No live settings or inference state touched; no new dependencies.

## 3. Files changed

| File | Change |
|---|---|
| `InferenceManager.Core/Profiles/ConfigurationProfileExchange.Files.cs` | Added `ResolveExportDestination` (validated single file name + exact destination construction inside the selected folder). |
| `InferenceManager.UI/Views/ExportDestinationDialog.cs` | New AIM-controlled export destination dialog (non-Windows export path). |
| `InferenceManager.UI/Views/MainWindow.axaml.cs` | Export seam: non-Windows branch replaced — the open-picker workaround is gone; the new dialog supplies the destination. Windows branch untouched. |
| `InferenceManager.Tests/ConfigurationProfileExchangeFileTests.cs` | Nine new regression tests (below). |
| `docs/reports/09e/InferenceManager-9e.2b.4-Implementation-Report.md` | This report. |

All pre-existing uncommitted work (9e.2b, 9e.2b.1, 9e.2b.2, 9e.2b.3) is preserved. AGENTS.md, PROJECT_STATUS.md and SPECIFICATION.md were left untouched.

## 4. Regression coverage

New tests (synthetic profiles, isolated temporary directories; they exercise the production validation and path construction directly):

1. `ResolveExportDestinationConstructsTheExactDestinationWithoutTouchingDisk` — new filename in an empty folder; exact destination; nothing created.
2. `ResolveExportDestinationAcceptsAnExistingFileNameWithoutModifyingIt` — existing file resolved without any write.
3. `ResolveExportDestinationRejectsEmptyOrWhitespaceFileNames`.
4. `ResolveExportDestinationRequiresOrAppendsTheJsonExtension` — missing extension appended; wrong extension becomes part of the stem.
5. `ResolveExportDestinationRejectsPathsSeparatorsAndTraversal` — absolute paths, both separator kinds, rooted names, "..", "." and embedded separators.
6. `ResolveExportDestinationPreservesSpacesUnicodeHashAndLiteralPercent` — no decoding or mangling.
7. `ResolveExportDestinationRejectsInvalidFileNameCharacters`.
8. `ResolveExportDestinationRejectsAMissingFolder`.
9. `ResolveExportDestinationRoundTripsAnExportThroughTheResolvedPath` — export → import through the resolved destination, plus the existing overwrite refusal still applying.

Existing retained coverage (unchanged): export cancellation without writes, dedicated overwrite confirmation invoked exactly once (ordinary handler never used), refusal preserving destination bytes, destination appearing after selection, protected destination refusal, unsupported-provider handling, Windows filename suggestion safeguards. No existing test was removed or weakened.

## 5. Verification results (Windows)

- `git diff --check HEAD` — clean (only the pre-existing benign LF→CRLF advisory for the prior PROJECT_STATUS.md modification).
- `dotnet build .\InferenceManager.slnx -c Release` — **Build succeeded, 0 warnings, 0 errors.**
- `dotnet test .\InferenceManager.slnx -c Release --no-build` — **Passed: 541, Failed: 0, Skipped: 0** (532 baseline + 9 new).

## 6. Limitations

- The dialog's visual layout and native folder-picker behaviour on Linux cannot be validated from Windows tests; no interactive Linux acceptance is claimed here.
- On non-Windows the destination filename is typed by the user (prefilled with the suggestion); the folder is chosen via the native folder picker. This is the approved design.
- Protected application-data destinations are still refused by the Core layer, but on the dialog path the user could now type a name that resolves to such a path — the export then fails with the controlled protection message (no write occurs).

## 7. Retries

- One drafting retry: the first write of `ExportDestinationDialog.cs` contained a malformed placeholder layout; the file was removed and rewritten cleanly before the build. No test retries; build and full suite passed first run after the rewrite.

## 8. Recommended Linux interactive acceptance checks

1. Export a profile in a folder where the typed filename does not exist — the dialog validates live, Export becomes enabled, the file is created and reimports.
2. Export over an existing filename — exactly one confirmation (AIM's dialog) appears; refusal leaves the file byte-for-byte unchanged; acceptance replaces it atomically.
3. Type an empty filename, an absolute path, a traversal name and a name with invalid characters — clear inline errors, Export disabled.
4. Type names with spaces, Unicode, '#' and "%20" — preserved exactly on disk.
5. Cancel (button and Escape) — no files created or modified.
6. Browse to another folder — the folder display updates and validation re-runs against it.
7. Confirm the Windows native save picker behaviour is unchanged.