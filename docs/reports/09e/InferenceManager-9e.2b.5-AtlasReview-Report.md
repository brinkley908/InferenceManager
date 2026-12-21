# 9e.2b.5 independent review — 21 December 2026

Hold packaging and commit. Windows main 790a3b5. Independent verification 20:20:35–20:21:05 UTC, build and test ~8.7s. Zero Release warnings or errors, 552 passed, none failed or skipped. No retries. Source hashes unchanged during verification. Whitespace checks showed Markdown line-ending notices only. No interactive UI run.

## Blocker for 9e.2b.6

ExportDestinationDialog.cs line 134 sets the suggested name only on the selection object. The text box receives no initial text. Line 59 only refreshes display on TextChanged. Nothing reads the edited text into the selection. Line 100 accepts the original suggestion even after an edit. Existing tests call SetFileName directly and bypass the UI.

Populate the editor on opening. Synchronise its current text into the selection on edits and immediately before accepting. Preserve the displayed profile identity separately. Verify the real UI boundary with existing infrastructure where possible. Linux acceptance must show the suggestion, a disabled Export for bad.txt, the updated preview and an export to a different typed name with the suggested target untouched.

Secondary defensive issue. In the compiled selection class, accepting first.json, then setting bad.txt and calling Accept again returns first.json despite a validation error. The normal dialog closes after success, so this requires reuse. Clear acceptance on changes and on invalid acceptance. Add a regression. Treat OperationCanceledException from Browse as cancellation like the empty result.

Cancel and Escape clear acceptance. The title-bar close relies on the initial null value. It does not explicitly call Cancel. The folder picker now belongs to the dialog. Temporary-directory probes passed for normal, trailing-separator and root paths with spaces, Unicode, # and literal percent sequences. No files written.

[Implementation report](InferenceManager-9e.2b.5-Implementation-Report.md) records 19:22:36–20:09:13 UTC (46m37s, ETA 10–15m). Previous estimated 19:08 start and verified report modification at 19:16:39 support ~8m39s for 9e.2b.4. Count each once. Cumulative ~25h35m excluding the previous interruption, ~26h50m including it. Independent checks excluded.
