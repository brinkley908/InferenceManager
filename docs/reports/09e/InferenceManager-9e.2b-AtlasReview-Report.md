# Task 9e.2b independent review — 20 December 2026

Hold Linux packaging and commit for 9e.2b.1. Windows main 790a3b5. [Implementation report](InferenceManager-9e.2b-Implementation-Report.md) records ~74m, 17:36–18:50 UTC, ETA 20–30m. Cumulative ~23h06m. No time inferred from the later gap.

Independent checks 19:58:02–19:59:03 UTC. Release build and tests ~9.3s, no build retries, 0 warnings/errors, 518 passed, 0 failed/skipped. Working tree hashes unchanged during build/test. Tracked and new files checked for whitespace. Git gave a line-ending notice for PROJECT_STATUS.md. Reviewed source and tests. No interactive picker, UI or Linux run.

## Required corrections

1. MainWindow.axaml.cs lines 132 and 143 pass Uri.AbsolutePath from both native pickers. For a synthetic file URI the selected basename Verified baseline #1 é.json becomes Verified%20baseline%20%231%20%C3%A9.json. With those basenames in a temporary directory, Core successfully exported to the wrong name. With only the intended file present, import failed for the escaped name and succeeded for the local name. Two earlier Windows path probe setups were inconclusive. Use Avalonia TryGetLocalPath or an equivalent local-file-only conversion. Refuse unsupported results safely. Never decode twice. Test spaces, Unicode, # and literal %20, including exact overwrite target. Existing tests bypass conversion by passing plain paths.
2. Use the active Manage profiles owner for native storage providers and export overwrite dialog. Current code uses MainWindow. Use a file-appropriate cancel label and avoid duplicate overwrite prompts. Verify focus on Linux. Preview already uses the correct owner.
3. ProfilesViewModel.cs lines 158–175 and 488. RefuseImportPreview is installed only on setter assignment. If only the picker is wired, a valid import calls a null delegate. Initialise the refusal path or guard the invocation. Test that no write occurs.
4. SuggestExportFileName returned CON.json on Windows and split a surrogate pair after 79 ASCII characters followed by a rocket. Avoid reserved Windows device names and truncate at Unicode scalar boundaries. Exercise both.

The dialog awaits user decisions asynchronously. File reads and writes remain synchronous. Keep the one-writer workflow. Review acceptance on Linux after corrections, including overwrite cancellation and preview with unsaved changes. No implementation edits by Atlas.
