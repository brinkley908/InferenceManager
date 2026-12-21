# 9e.2b.3 independent review — 21 December 2026

Hold packaging and commit. Windows main 790a3b5. Review 19:06:10–19:06:38 UTC, build and test ~8.8s. Release clean, 532 passed, zero failures/skips. No retries. Git whitespace checks showed only Markdown line-ending advisories. Source hashes unchanged during verification. No Linux UI run.

[Implementation report](InferenceManager-9e.2b.3-Implementation-Report.md) reports ~54m (18:06–19:00 UTC, ETA 10–15m). Cumulative ~24h40m excluding earlier interruption, ~25h55m including it. Independent checks excluded. Agent reported installing ilspycmd to inspect providers. No further installation needed.

## Blocking regression

MainWindow.axaml.cs line 161 uses OpenFilePickerAsync on every non-Windows export. There is no other filename entry. [GTK file chooser documentation](https://docs.gtk.org/gtk3/enum.FileChooserAction.html) restricts Open to existing files. [Avalonia storage provider](https://docs.avaloniaui.net/docs/services/storage/storage-provider) separates Open, Save and folder selection. New-file export cannot be relied on. The exact provider running on the target remains unconfirmed.

ConfigurationProfileImportExportUiTests.cs lines 737–738 inject a nonexistent destination directly. Lines 765–770 create a file before the mock picker returns. Neither exercises Linux destination selection or a file appearing after the existence check.

## Recommended 9e.2b.4

Use a native folder picker for Linux export plus an editable AIM filename prefilled with the current suggestion. Show the chosen folder and accept only a single local JSON filename within it. Preserve spaces, Unicode and literal percent signs. Keep Windows save and import unchanged. Retain the AIM confirmation and atomic no-overwrite protection. Test the production path builder with an empty folder and verify a successful round trip. Check cancellation, invalid names, protected destinations, existing-file refusal and acceptance. Retest first export in an empty folder and exactly one overwrite prompt on Linux.
