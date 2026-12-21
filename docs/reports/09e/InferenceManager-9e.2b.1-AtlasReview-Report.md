# Task 9e.2b.1 independent review — 21 December 2026

Windows main 790a3b5. Independent verification 17:28:01–17:28:43 UTC, Release build and suite ~8.7s, no retries. Build clean, 526 passed, zero failures or skips. Tracked and untracked whitespace checks showed only Git line-ending advisories. Source hashes unchanged during verification. No interactive UI, publication or Linux run.

[Implementation report](InferenceManager-9e.2b.1-Implementation-Report.md) gives ETA 10–15m, estimated 15:40–17:25 UTC (~105m elapsed), ~30m active, remaining ~75m uncertain. Count elapsed once (~24h51m cumulative including interruption, ~23h36m excluding that estimated gap). Independent checks excluded.

Both pickers use TryGetLocalPath and the active owner. Missing preview handler now defaults to refusal. File-specific confirmation and cancellation are wired. Tests exercise conversion via proxy and separate export/reimport. Direct Release probes confirmed reserved-name handling and preservation of valid UTF-16 at the surrogate boundary.

## Follow-up 9e.2b.2 before packaging

- Confirmed in SuggestExportFileName. CON. followed by 76 ASCII a characters yields 81 characters before .json because the protective underscore follows truncation. Include the prefix in the budget and test a reserved stem with a long extension and a surrogate pair near the cut.
- MainWindow leaves ShowOverwritePrompt unset. Reflection on installed Avalonia 12.2.1 confirmed a null default. AIM separately asks for confirmation. No actual duplicate observed in this review. Request ShowOverwritePrompt = false where supported, retain AIM confirmation and Core overwrite guards. Verify the actual dialog count on Linux with an existing disposable file. Declining must preserve bytes, accepting must replace only the selected target. Test the dedicated export handler once per attempt, with no shared profile prompt.
