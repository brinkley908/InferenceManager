# 9e.2b.4 independent review — 21 December 2026

Hold packaging and commit. Windows main 790a3b5. Independent review 19:18:19–19:18:47 UTC. Release build and suite ~8.6s, zero build warnings/errors, 541 passed with no failures or skips. No retries. Git whitespace checks showed Markdown line-ending notices only. Source hashes unchanged during verification. No native Linux interaction.

## 9e.2b.5 corrections

1. ExportDestinationDialog.cs line 137 sets SelectedDestination during validation. Cancel, Escape and the title-bar close leave it populated. MainWindow.axaml.cs line 179 returns it after any close. ProfilesViewModel.cs lines 588–610 proceed to export for a non-null result. With a valid new name this can write on cancellation. Separate the validated candidate from acceptance. Only an explicit Export click after successful revalidation may return a path. Default every other close to null, including after a folder change or failed browse. Test the actual production decision logic with a valid name on each dismissal, asserting zero prompts and writes. A mock picker returning null alone misses this bug.
2. The filename box never receives the suggestion. Line 64 displays the file suggestion as the profile name. Pass the selected saved name separately and prefill the editable box. Fix consent first, since prefilling would otherwise widen the cancellation bug.
3. Release probes in a temporary directory confirmed correct special-character handling and traversal refusal. Adding a trailing separator or using a filesystem root rejected valid filenames because the containment check adds another separator. Compare normalised parent directories with root-aware logic. Verify explicit extension handling with the user-visible final filename, especially notes.txt becoming notes.txt.json. No files created by validation.
4. Use the export dialog as the folder picker owner. Handle unsupported providers and cancellation without accidentally returning a stale path. Preserve the existing single overwrite gate.

[Implementation report](InferenceManager-9e.2b.4-Implementation-Report.md) gives ETA 15–25m, one drafting retry, 19:08–19:35 UTC (~27m). Report file timestamp 19:16:39 UTC and independent review preceded the stated finish. Timing is unreconciled. Keep the prior cumulative estimate until resolved. Do not double-count independent review.
