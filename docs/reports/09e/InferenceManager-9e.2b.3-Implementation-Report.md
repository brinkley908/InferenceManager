# Task 9e.2b.3 — Linux Export Overwrite Confirmation Correction — Implementation Report

- **Task:** 9e.2b.3 — fix the duplicate export overwrite confirmation observed during interactive Linux acceptance of Task 9e.2b.2.
- **Branch / baseline:** main at 790a3b5, 530 passing Release tests before this increment.
- **UTC start:** 2026-12-21 18:06 (approx., task start)
- **UTC finish:** 2026-12-21 19:00
- **Estimated duration:** 10–15 minutes. **Actual duration:** ~54 minutes. The overrun was caused by the decompilation investigation (installing ilspycmd and inspecting three platform storage providers) rather than the code change itself, which was small and single-site.

## 1. Defect and root cause

During interactive Linux acceptance (Richard, 9e.2b.2 Linux acceptance report) the export flow asked for overwrite confirmation **twice** over an existing destination: once from the native Linux file picker and once from AIM's dedicated confirmation, despite `ShowOverwritePrompt = false` being set on the save picker.

Root cause established by decompiling the installed Avalonia 12.2.1 assemblies (ilspycmd):

| Provider | Honours `ShowOverwritePrompt`? | Evidence |
|---|---|---|
| `DBusSystemDialog` (Avalonia.FreeDesktop, xdg-desktop-portal) | **No — the flag is ignored entirely.** `SaveFilePickerWithResultAsync` never passes `ShowOverwritePrompt`; the portal `SaveFile` request carries no overwrite semantics and never communicates consent back to the application. | `Avalonia.FreeDesktop` 12.2.1 `DBusSystemDialog.cs` (decompiled) |
| `GtkSystemDialog` (Avalonia.X11) | Yes — forwards `options.ShowOverwritePrompt == true` to `gtk_file_chooser_set_do_overwrite_confirmation`. | `Avalonia.X11` 12.2.1 `GtkNativeFileDialogs.cs` (decompiled) |
| `Win32StorageProvider` (Avalonia.Win32) | Yes — clears `FOS_OVERWRITEPROMPT` when the flag is false. | `Avalonia.Win32` 12.2.1 `Win32StorageProvider.cs` (decompiled) |

On Richard's Linux system the portal-backed provider is in use, so the native dialog performs its own overwrite confirmation independently of the flag, and the portal never tells the application whether the user consented. The provider in use is chosen by the platform environment at runtime and is **not detectable by the application**, so native overwrite consent cannot be reliably requested or established on Linux.

Per the task guidance ("Do not assume that every Linux storage provider presents an overwrite confirmation" / "If reliable native overwrite consent cannot be established, consider a narrowly scoped alternative"), the correction makes **AIM own the export confirmation unambiguously** on non-Windows platforms.

## 2. Chosen strategy and justification

The export save-picker seam in `MainWindow.axaml.cs` (`profiles.ExportSavePrompt`) now branches on `OperatingSystem.IsWindows()`:

- **Windows:** unchanged — `SaveFilePickerAsync` with `ShowOverwritePrompt = false`. Win32 honours the flag (evidence above), so exactly one confirmation remains: AIM's dedicated dialog. Suggested-filename prefill is preserved.
- **Non-Windows:** `OpenFilePickerAsync` (open picker) is used for the export destination. On **every** Avalonia storage provider the open picker never performs an overwrite confirmation (Win32 open dialog has no overwrite prompt; GTK open hardcodes `overwritePrompt: false`; portal `OpenFile` has no overwrite concept). This guarantees the native side is silent and AIM's `ExportOverwriteConfirmationHandler` is unambiguously the single confirmation. Import already uses the open picker and passed Linux acceptance, so this path is proven on the acceptance system.

**Consent is never inferred** from `File.Exists`, the operating system, or a returned destination path. `ProfilesViewModel.ExportProfileAsync` still asks the dedicated handler explicitly whenever the destination exists, and the default handler refuses, so a silent replacement is impossible on every platform.

### File protection guarantees (unchanged and re-verified)

- Core `ExportProfileToFile` rejects protected application-data destinations (settings store and profile store paths plus their `.tmp` siblings) before any write.
- Core refuses an existing destination when `overwriteExisting` is false, covering a destination that appears after selection (race protection) — exercised by the new regression test below.
- Writes remain atomic (temp file + `File.Move`).
- The dedicated export confirmation handler falls back to the shared refusing handler; the default behaviour is always refusal.
- Ordinary saved-profile overwrite confirmation (`OverwriteConfirmationHandler`) is untouched and independent; existing tests assert export never routes through it.

## 3. Limitations

- On non-Windows the export destination picker no longer prefills a suggested filename (Avalonia's `FilePickerOpenOptions` has no equivalent of `SuggestedFileName`; verified by decompilation). The user must name the file in the open dialog. This was accepted as the narrow cost of guaranteeing exactly one confirmation; the alternative (save picker + portal) cannot be controlled.
- Native behaviour on Linux is **not claimed from Windows tests**. The correction must be confirmed interactively on Linux (see §6).
- If a future Linux environment uses the GTK provider instead of the portal, the save picker would also have worked; the open-picker path is provider-agnostic and therefore the robust choice.

## 4. Changed files

| File | Change |
|---|---|
| `InferenceManager.UI/Views/MainWindow.axaml.cs` | Export save-prompt seam branches on `OperatingSystem.IsWindows()`: Windows keeps the save picker with `ShowOverwritePrompt = false`; non-Windows uses the open picker so AIM owns the only overwrite confirmation. Comments record the decompiled evidence. |
| `InferenceManager.Tests/ConfigurationProfileImportExportUiTests.cs` | Two new regression tests (below). |
| `docs/reports/09e/InferenceManager-9e.2b.3-Implementation-Report.md` | This report. |

No other files were changed by this increment; all prior uncommitted work (Tasks 9e.2b, 9e.2b.1, 9e.2b.2) is preserved. AGENTS.md, PROJECT_STATUS.md and SPECIFICATION.md were left untouched.

## 5. Regression coverage

New tests (both exercised through the production view-model export path with synthetic profiles and a temporary directory):

1. `ExportToANewDestinationNeverRequestsOverwriteConfirmation` — exporting to a non-existent destination performs zero overwrite confirmations, writes the file, and the export reimports cleanly.
2. `DestinationAppearingAfterSelectionIsNeverSilentlyReplaced` — the save-prompt callback creates the destination after selection; the default refusing handler leaves the sentinel bytes untouched, then explicit authorisation replaces it and the result reimports cleanly.

Coverage of the task's regression list via existing retained tests: existing destination → exactly one confirmation (`ExportOverwriteUsesTheDedicatedConfirmationExactlyOnce`, also asserting the ordinary handler is never invoked); refused replacement preserves bytes (`DedicatedConfirmationRefusalPreservesExistingDestinationBytes`); picker cancellation (`ExportCancellationLeavesNoFileBehind`); missing/unavailable confirmation (`ExportOverwriteRequiresExplicitConfirmation`, `UnsupportedStorageProviderIsReportedDistinctlyFromCancellation`); protected destination refusal (`ExportToFileRejectsProtectedApplicationDataDestinations`). No existing tests were removed or weakened.

## 6. Verification results (Windows)

- `git diff --check HEAD` — clean (only the pre-existing benign LF→CRLF advisory for the prior PROJECT_STATUS.md modification).
- `dotnet build .\InferenceManager.slnx -c Release` — **Build succeeded, 0 warnings, 0 errors.**
- `dotnet test .\InferenceManager.slnx -c Release --no-build` — **Passed: 532, Failed: 0, Skipped: 0** (530 baseline + 2 new tests).

**Recommended Linux acceptance retest:**

1. Export a saved profile to a **new** destination — no native overwrite prompt should appear at all.
2. Export to an **existing** JSON destination — exactly **one** confirmation (AIM's dialog) should appear.
3. Confirm replacement — the destination content is replaced and reimports successfully.
4. Refuse replacement — the existing file's bytes remain unchanged.
5. Cancel the picker — no file is created or modified.

## 7. Retries

- One test-authoring retry: the first draft of the new tests referenced a non-existent comparer helper; corrected to the established test style before the verification run. No production retries were required; the build and full test run passed first try.