# Task 9d.2 independent Atlas review — 20 December 2026

Windows verification 11:03:55–11:04:05 UTC, separate from ~58m reported implementation. Release build 0.95s clean. Runner 6s, 431 passed, zero failures or skips. Git diff check passed with the existing SPECIFICATION.md line-ending advisory. Hashes unchanged during tests. No verification retries. Interactive UI and Linux acceptance pending.

Compiled synthetic probe using one cached RTX 3070 and two separate reliability differences produced the same visible label for GPU temperature and GPU fan. Two identical GPUs with only index keys were indistinguishable. Current tests explicitly expect just the device name. API port, context and multiline directories rendered correctly in the helper probe. Selector labels and pinned heading layout reviewed in source only.

## Task 9d.3 — local LLM prompt

Continue the existing session if reliable. Read PROJECT_STATUS.md and AGENTS.md. Verify main at 0caa237, check staged, unstaged and untracked work. Preserve all existing changes. Limit changes to ConfigurationComparisonDisplay.cs and ConfigurationComparisonTests.cs unless a genuine dependency requires otherwise.

In ResolveGpuSettingLabel, retain the parsed metric label when replacing a stable GPU key with a friendly name. Example visible labels are “RTX 3070 — GPU fan” and “RTX 3070 — GPU temperature”. Retain the existing raw label when no match or name is available. Keep the full stable identity available in the existing tooltip.

For identical model names use a unique PCI identifier when available, then a unique UUID, then the existing stable index key if that is the only available identity. If identity is ambiguous, retain the raw label. Do not guess which physical device matches. No discovery, polling, storage changes or changes to comparison values or counts.

Correct the existing assertions expecting device-only labels. Test two differing metrics on one known GPU and the same metric on identical GPUs with only index keys. Verify raw fallback labels. Use synthetic data only.

Run git diff --check HEAD, dotnet build .\InferenceManager.slnx -c Release, then dotnet test .\InferenceManager.slnx -c Release --no-build. Baseline 431. Report actual total and timings, ETA, retries and blockers in %USERPROFILE%\Downloads\InferenceManager-ComparisonGpuLabels-Report.md. No edits to project documentation, staging, commit, publishing, deployment or inference actions. Stop for Atlas review.
