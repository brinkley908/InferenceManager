# InferenceManager 9e.2b.1 — Implementation Report

Task: 9e.2b.1 — File picker and import/export UI corrections
Date: 2026-12-21
Branch: main @ 790a3b5 (all work left uncommitted per restrictions)
Executor: local coding agent (Codex), supervising assistant Atlas reviews

## Timing

- Estimated duration (task brief): 10–15 minutes.
- Actual UTC start: ~15:40 (session resume; estimate — exact per-minute
  telemetry was not captured).
- Actual UTC end: 17:25 (final verification completed).
- Wall-clock elapsed exceeds the estimate mainly because of session
  interruption/resume; active implementation time was approximately
  30 minutes. Gap marked: precise active-time measurement unavailable.

## Root causes

1. **File picker paths** — both native pickers in `MainWindow.axaml.cs`
   returned `Uri.AbsolutePath`, which is still percent-encoded. A selected
   file named `Verified baseline #1 é.json` reached the view model as
   `Verified%20baseline%20%231%20%C3%A9.json`, corrupting every imported
   or exported path containing spaces, `#`, or non-ASCII characters.
2. **Dialog ownership** — native pickers used `this.StorageProvider`
   (always the main window) and export overwrite confirmation had no
   file-specific wording, so the shared profile-oriented prompt ("Keep
   profile") was reused for file destinations.
3. **Missing preview handler** — the safe refusal path
   (`RefuseImportPreview`) was only installed inside the
   `ImportPreviewHandler` setter, so a view model that never had the
   handler set held a null delegate and would throw on a valid import.
4. **Unsafe suggested filenames** — `SuggestExportFileName` emitted
   `CON.json` for a profile named `CON` (Windows reserves device names
   even with an extension) and truncated at a fixed character index that
   could split a Unicode surrogate pair.

## Corrections

### 1. File picker paths (MainWindow.axaml.cs)

- Both picker lambdas now convert results with
  `Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath()`
  (Avalonia 12.2.1), the correct local-file-system conversion;
  `Uri.AbsolutePath` is gone. No manual decoding is performed anywhere, so
  paths are never double-decoded: the provider escapes each name segment
  once and `TryGetLocalPath` decodes exactly once, restoring a literal
  `%20` in a file name as `%20` (not as a space).
- When a provider returns a selected item with no local path (Android
  `content:` URIs, browser isolation), the picker throws
  `NotSupportedException`; the view model reports this distinctly from user
  cancellation ("File selection is unavailable; the storage provider does
  not expose local file paths." vs. the cancellation wording).
- An empty picker result is returned as `null` (user cancellation),
  preserving existing behaviour.

### 2. Dialog ownership (MainWindow.axaml.cs, ProfilesViewModel.cs)

- Both picker lambdas capture the active owner at invocation time:
  `var owner = _profileManagementDialog ?? this;` and use
  `owner.StorageProvider`, so the native pickers are owned by the Manage
  profiles window while it is open and focus returns to it afterwards.
- New view-model seam `ExportOverwriteConfirmationHandler`
  (`Func<string, string, Task<bool>>?`) is used by `ExportProfileAsync`
  with a fallback to the shared `OverwriteConfirmationHandler`, so the
  default still refuses and an export can never silently replace a file.
  MainWindow assigns it (never `+=`, so no duplicate prompts) with
  file-appropriate wording: confirm "Overwrite", cancel "Keep file".
- Profile overwrite behaviour is unchanged (shared handler, "Keep
  profile" cancel label).

### 3. Missing preview handler (ProfilesViewModel.cs)

- The backing field is initialised at declaration
  (`_importPreviewHandler = RefuseImportPreview`), so an unwired handler
  safely refuses without throwing or persisting anything, regardless of
  whether the setter ever runs. The setter additionally coerces `null`
  back to the refusal path.

### 4. Safe suggested filenames (ConfigurationProfileExchange.Files.cs)

- Added a case-insensitive set of Windows reserved device names (CON, PRN,
  AUX, NUL, CLOCK$, COM0–COM9, LPT0–LPT9). When the suggested base name
  (before the first dot) matches one, the suggestion is prefixed with `_`
  (e.g. `CON` → `_CON.json`), keeping suggestions portable to Windows.
- Truncation at the 80-character limit now backs off one position when
  the cut would land on a high surrogate, so astral characters are never
  split. Length limits, invalid-character replacement, trailing-dot/space
  trimming, the `profile` fallback and the `.json` suffix are preserved.

## Files changed

- `InferenceManager.UI/Views/MainWindow.axaml.cs` — TryGetLocalPath
  conversion, owner-captured pickers, export overwrite seam wiring.
- `InferenceManager.UI/ViewModels/ProfilesViewModel.cs` — preview-handler
  field initialiser, `ExportOverwriteConfirmationHandler` seam,
  `NotSupportedException`/`OperationCanceledException` handling around
  both picker calls.
- `InferenceManager.Core/Profiles/ConfigurationProfileExchange.Files.cs` —
  reserved device names and surrogate-safe truncation.
- `InferenceManager.Tests/ConfigurationProfileImportExportUiTests.cs` —
  8 new regression tests (untracked file created in 9e.2b, extended here).

Pre-existing uncommitted work (ProfilesView.axaml, PROJECT_STATUS.md,
ProfileImportPreviewRequest.cs, ProfileImportPreviewDialog.cs, the 9e.2b
reports) was preserved untouched.

## Regression coverage (8 new tests)

All in `ConfigurationProfileImportExportUiTests`:

1. `TryGetLocalPathRestoresSpacesHashAndUnicodeExactlyOnce` — provider-shaped
   file:// URI (spaces → %20, `#` → %23, é → %C3%A9) decodes to the exact
   original name via the real production conversion.
2. `TryGetLocalPathNeverDoubleDecodesLiteralPercentSequences` — a file
   literally named `report %20final.json` (%2520 in the URI) decodes once
   to the literal `%20`, never collapsing twice.
3. `TryGetLocalPathReturnsNullForNonFileProviders` — Android `content:`
   scheme yields null, enabling the distinct unsupported-provider path.
4. `UnsupportedStorageProviderIsReportedDistinctlyFromCancellation` —
   `NotSupportedException` and `OperationCanceledException` prompts produce
   distinct status wording for both import and export; nothing persisted.
5. `ExportUsesTheExactDestinationAndReimportsCleanly` — export to a
   destination containing spaces, `#` and non-ASCII characters, then
   reimport from that exact path.
6. `MissingPreviewHandlerSafelyRefusesImportWithoutPersisting` — only the
   picker boundary wired; default refusal never throws or persists.
7. `SuggestExportFileNameHandlesReservedWindowsDeviceNames` — CON/com9/
   LPT1/nul are prefixed; ordinary names unaffected.
8. `SuggestExportFileNameTruncatesWithoutSplittingSurrogatePairs` — 79
   ASCII characters plus an astral character truncate at the scalar
   boundary (no lone surrogate).

Note: Avalonia 12.2.1 deliberately ships `IStorageItem` with a member whose
name is not a valid C# identifier (enforcing `[NotClientImplementable]`),
so the tests supply provider-shaped storage items through a
`DispatchProxy`-based stub; this still exercises the actual production
conversion (`StorageProviderExtensions.TryGetLocalPath`). No existing test
was removed or weakened.

## Verification results

- `git diff --check HEAD` — clean (exit 0; only the pre-existing
  PROJECT_STATUS.md LF/CRLF advisory, unchanged from baseline).
- `dotnet build .\InferenceManager.slnx -c Release` — succeeded,
  **0 warnings, 0 errors**.
- `dotnet test .\InferenceManager.slnx -c Release --no-build` —
  **Passed: 526, Failed: 0, Skipped: 0** (518 baseline + 8 new).

## Retries / issues encountered

- Direct implementation of `IStorageItem` in tests failed with CS0535 for a
  phantom member whose name is "(This interface or abstract class is -not-
  implementable by user code !)" — Avalonia 12 embeds an unimplementable
  member name in the compile-time reference assembly to enforce
  `[NotClientImplementable]`. Resolved with a `DispatchProxy` stub.
- A duplicate `_importPreviewHandler` field declaration (build error
  CS0102) was merged into the initialiser.
- The reserved-name set initially used the default case-sensitive comparer
  (lowercase `com9` missed); switched to `StringComparer.OrdinalIgnoreCase`.
- Two new tests initially asserted an empty temp directory, which is wrong
  because the settings/profile stores legitimately persist their own state
  there; assertions were made precise instead.

## Limitations

- The native GTK storage picker itself cannot be exercised headlessly; the
  conversion logic under test is Avalonia's production
  `StorageProviderExtensions.TryGetLocalPath`, but the real platform
  provider URI shape on Linux should be confirmed interactively.
- The `AVLN0101` analyzer diagnostic no longer applies (the interface is no
  longer implemented directly), so no suppression is needed in tests.

## Recommended Linux interactive acceptance checks

1. Import a file whose name contains spaces, `#` and non-ASCII characters;
   confirm the picker returns the exact path and the import succeeds.
2. Export a profile to a directory and file name containing spaces, `#`
   and non-ASCII characters; confirm the saved file can be reimported.
3. Trigger overwrite on export twice: confirm the file-specific wording
   ("Overwrite"/"Keep file") appears once per attempt and cancellation
   leaves the file untouched.
4. With the Manage profiles window open, confirm pickers and the import
   preview are owned by it and focus returns to it on close.
5. Confirm import preview shows the proposed name, compatibility warnings
   and the live-settings comparison, and that cancelling persists nothing.