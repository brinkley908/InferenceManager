# Inference Manager — Task 9e.2b Configuration Profile Import and Export UI

## Timing

- ETA (task brief): 20–30 minutes.
- Actual agent wall time: ~74 minutes (17:36 UTC start → 18:50 UTC 2026-12-20). The overrun came from two build-environment false alarms (see Retries) and one test-fixture correction; the feature implementation itself proceeded without design churn.
- Independent verification: not performed in this session (Atlas review pending).

## Baseline

- Branch `main`, HEAD `790a3b5`, 503 passing Release tests. The pre-existing `PROJECT_STATUS.md` working-tree modification was preserved untouched; `AGENTS.md` and `SPECIFICATION.md` were not modified.

## Changed files

- `InferenceManager.Core/Profiles/ConfigurationProfileExchange.Files.cs` (modified)
  - Added `ConfigurationProfileExchange.SuggestExportFileName(string?)`: filesystem-safe suggested export file name. Characters invalid in file names on the current platform become underscores, surrounding whitespace and trailing dots are trimmed, the result is length-bounded (80 characters), falls back to "profile" and always appends ".json". It is only a default suggestion; the user still chooses the destination through the native save picker.
- `InferenceManager.UI/ViewModels/ProfilesViewModel.cs` (modified)
  - `ProtectedBaselineName` now aliases the single Core constant `ConfigurationProfileOperations.ProtectedBaselineName`, consolidating the duplicate reserved-name constant.
  - New testable seams: `ExportSavePrompt` (suggested file name → destination path or null), `ImportOpenPrompt` (path or null) and `ImportPreviewHandler` (`ProfileImportPreviewRequest` → accepted name or null). Assigning delegate properties (never `+=`) keeps each seam wired exactly once on rewiring. The default preview handler refuses, so nothing can ever persist without an explicitly wired review.
  - New `ImportProfileCommand`: opens the picker through the seam, imports through `ConfigurationProfileExchange.ImportProfileFromFile`, reports controlled validation failures, presents the review request (proposed name, compatibility warnings, validated candidate), persists only after the review returns an accepted name via `ConfigurationProfileOperations.PersistImportedProfile`, then refreshes the list and selects the imported profile without applying it. Cancellation at any stage reports "Profile import cancelled; no profiles were changed."; refusal surfaces the fixed Core messages.
  - New `ExportProfileCommand`: requires a selected saved profile and a wired save picker. Uses `SuggestExportFileName` for the suggested name, requires explicit overwrite confirmation (existing `OverwriteConfirmationHandler`) when the destination exists, then delegates to `ConfigurationProfileExchange.ExportProfileToFile`, which independently re-enforces every destination protection.
  - `ReloadProfiles` gained an optional name-based selection used after a successful import; selection never applies anything. `OnSelectedProfileChanged` refreshes the export command's availability.
- `InferenceManager.UI/ViewModels/ProfileImportPreviewRequest.cs` (new)
  - Record carrying the suggested name, compatibility warnings and the validated imported candidate from the view model to the review dialog.
- `InferenceManager.UI/Views/ProfileImportPreviewDialog.cs` (new)
  - Code-only modal review dialog: editable proposed profile name with live validation against the shared management rules (`EnsureImportedProfileNameIsAcceptable` — non-empty, not the reserved baseline name, no duplicate; Import stays disabled with guidance until acceptable), compatibility warning list, guidance that imported backend executable paths and model locations must be reviewed and that profiles should come from trusted sources, and a comparison of the imported snapshot against the current live settings (including unsaved changes) reusing `ConfigurationComparer` and the existing `ConfigurationComparisonDisplay` formatting helpers, with a "Show differences only" filter and a pinned three-column header. Explicit Import and Cancel actions; Escape cancels. Imported paths are never executed or probed.
- `InferenceManager.UI/Views/MainWindow.axaml.cs` (modified)
  - Wired the three view-model seams to the native Avalonia storage pickers (`SaveFilePickerAsync`/`OpenFilePickerAsync` restricted to JSON) and to `ProfileImportPreviewDialog`, owned by the Manage profiles window while open (otherwise the main window) so focus returns appropriately. Added the shared `PortableProfileFileType` picker filter.
- `InferenceManager.UI/Views/ProfilesView.axaml` (modified)
  - Added "Import…" and "Export…" actions to the Manage profiles action row (existing WrapPanel styling). Import availability is gated only on the picker seam, never on the profile list, so it remains available when no profiles exist. No main toolbar or sidebar entries were added.
- `InferenceManager.Tests/ConfigurationProfileImportExportUiTests.cs` (new, 15 tests)
  - Import availability with an empty profile list; export selection and seam requirements; successful import persistence, selection and "not applied" feedback; edited-name acceptance; cancellation at the picker and at the review dialog persisting nothing; failed (corrupt document) import preserving existing profiles and live credentials; duplicate-name and reserved-name refusal; compatibility warnings reaching the review seam; export cancellation leaving no file; export overwrite requiring explicit confirmation (default refuses, content preserved); `SuggestExportFileName` sanitisation (platform-independent); protected baseline export as an ordinary credential-free portable profile that re-imports; and a combined invariant test proving live settings (including unsaved changes) are untouched and `ServerController.State` remains `Stopped` across import and export.

No existing tests were removed or weakened. Synthetic profiles and isolated per-test temporary directories only; no real settings, profiles or credentials were used.

## Implementation decisions

- All file exchange, validation, naming and persistence logic stays in Core and is reused unchanged (`ImportProfileFromFile`, `ExportProfileToFile`, `PersistImportedProfile`, `EnsureImportedProfileNameIsAcceptable`). The UI adds only picker/confirmation seams and presentation.
- The import review dialog is the explicit confirmation for persistence, so `PersistImportedProfile` is invoked with `confirmPersistence: () => true`; its post-confirmation storage re-read and revalidation still run, so profiles added, renamed or damaged during review are never lost.
- Duplicate/reserved name handling is enforced twice by design: live in the review dialog (Import disabled with guidance) and again at persistence (fixed Core refusal message, never echoing imported content).
- Export overwrite uses the existing `OverwriteConfirmationHandler`; the exchange layer independently re-enforces the `.json` rule and protected destinations, so the VM check is defence in depth, not the only guard.
- Protected baseline export is intentionally an ordinary portable export: only destinations are protected, credentials are never exported (the exchange format carries no key).
- Delegate-property seams (assignment, not event `+=`) avoid duplicate subscriptions when handlers are rewired; the view model never touches platform storage APIs, so all new tests run headless.

## Verification results

- `git diff --check HEAD`: clean (exit 0).
- `dotnet build .\InferenceManager.slnx -c Release`: succeeded, 0 warnings, 0 errors.
- `dotnet test .\InferenceManager.slnx -c Release --no-build`: **518 passed, 0 failed, 0 skipped** (baseline 503 + 15 new).
- Working tree after verification: 4 modified source files, 3 new source files, 1 new test file, plus the pre-existing `PROJECT_STATUS.md` modification. Nothing staged, committed, pushed, reset or stashed.

## Retries

- One test-fixture correction round: the isolated temp directory was not created before writing synthetic documents (fixed with a test constructor), and `CreateProfileCommand` auto-selects the new profile so the export-availability test needed an explicit `SelectedProfile = null`.
- Two build-environment false alarms from the IDE build wrapper reported stale diagnostics (`CS0103` for generated MVVM commands and `CS0176` for `Dispatcher`); the exact verification commands above confirmed the real state (one genuine `CS0176` fixed by qualifying `Avalonia.Threading.Dispatcher`, one genuine `CS8602` warning fixed with a null-forgiving invocation). Final state: 0 warnings, 0 errors.

## Limitations

- The review dialog's live-settings comparison reflects the settings at dialog construction; it is modal, so this cannot change while it is open.
- Import acceptance of a renamed profile relies on the review dialog's validation plus the persistence-layer guard; automated tests cover the view-model seams, not the Avalonia controls themselves.
- Export destination protection remains the exchange layer's default-application-data list; the save picker narrows real usage to user-chosen locations.

## Recommended Linux interactive acceptance checks

1. Manage profiles with an empty list: Import… available, Export… disabled until a profile is selected.
2. Export a saved profile: native save picker suggests "<name>.json", JSON filter active; cancelling writes nothing; exporting over an existing file demands explicit confirmation; refusing leaves the file unchanged.
3. Export the protected baseline: succeeds as an ordinary portable profile; the exported document contains no API key.
4. Import a valid portable profile: review dialog shows the proposed name (editable), compatibility warnings, the differences-only comparison against live settings, and the trusted-source/path guidance; Cancel persists nothing; Import appends the profile, selects it in the list and leaves live settings untouched (verify via the Configuration page before/after).
5. Import duplicate and reserved ("Verified baseline") names: clear refusal guidance; existing profiles unchanged.
6. Import a corrupt file: controlled failure message; profile list unchanged.
7. With the server running, perform import/export: inference keeps serving uninterrupted; no lifecycle action is triggered by either operation.

## Status

Implementation complete and verified on Windows Release (518/518 tests). Stopped for independent Atlas review. No staging, commits, pushes, resets or stashing performed; Task 9f not started.