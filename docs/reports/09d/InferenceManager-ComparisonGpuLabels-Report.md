# InferenceManager — Task 9d.3 GPU Comparison Label Correction

- Task: 9d.3 — correct per-GPU comparison labels so the metric name is always retained
- Repository: . (branch main, HEAD 0caa237 as expected)
- Agent start: 2026-12-20 11:00 UTC (local)
- Agent finish: 2026-12-20 11:11 UTC (local)
- Total elapsed agent time: ~11 minutes wall time (target was 3–5 minutes; the extra
  time covered reading PROJECT_STATUS.md / AGENTS.md context, the precise defect
  confirmation and writing this report). Independent Atlas review time is excluded.

## Defect confirmed and corrected

`ConfigurationComparisonDisplay.ResolveGpuSettingLabel()` previously returned only the
friendly GPU name, discarding the metric label, so every per-GPU metric row for the same
card displayed an identical label (Atlas reproduced: `RTX 3070`, `RTX 3070`).

Corrected behaviour — the friendly name replaces only the stable identity portion of the
label and the metric label is always appended with the row separator (` — `, mirroring
Core's `BuildGpuRowSetting` contract via a documented private constant):

- `NVIDIA GeForce RTX 4070 — GPU utilisation`
- `NVIDIA GeForce RTX 4070 — GPU memory`
- `NVIDIA GeForce RTX 3070 — GPU temperature`
- `NVIDIA GeForce RTX 3070 — GPU power`
- `NVIDIA GeForce RTX 3070 — GPU fan`

Identical GPU models remain disambiguated with an identifier in the required preference
order — PCI device id, then GPU UUID, then the existing stable index key
(`index:N`) when that is the only available identity — and the metric name is retained
in every case: e.g. `NVIDIA GeForce RTX 4070 (0000:01:00.0) — GPU temperature`.

Fallbacks unchanged: when the inventory is unavailable, the GPU cannot be matched or the
name is missing, the original full comparison label (containing the stable identity) is
returned unchanged. The full stable identity tooltip behaviour in the window is
unchanged (it triggers whenever the resolved label differs from the raw row label).
No hardware discovery, polling or queries were introduced; comparison semantics,
difference counts, filtering and credential exclusion are untouched.

## Files changed (scope respected)

1. `InferenceManager.UI/Views/ConfigurationComparisonDisplay.cs`
   - `ResolveGpuSettingLabel` now returns `friendly + separator + metricLabel`.
   - `FriendlyGpuLabel` discriminator fallback chain: DeviceId → Uuid → stable index key.
   - Added documented private `GpuLabelSeparator = " — "` constant.
2. `InferenceManager.Tests/ConfigurationComparisonTests.cs`
   - Updated `FriendlyGpuNamesReplaceStableKeysWithFallbacks` and
	 `IdenticalGpuModelsAreDisambiguatedByDeviceIdentifier` which had incorrectly
	 expected device-only labels; they now expect the metric name retained.
   - Added `DifferentMetricsOnTheSameGpuRemainDistinguishable` (two different metrics
	 on one GPU produce distinct labels; metric name never dropped).
   - Added `IndexOnlyIdentitiesAreDisambiguatedAndKeepTheMetricName` (two identical
	 models with only index identities → `(index:0)` / `(index:1)` discriminators,
	 metric name retained).
   - Unknown-device / unnamed-GPU / null-inventory fallback coverage retained unchanged.

No other files were modified. Pre-existing unstaged modifications to PROJECT_STATUS.md
and SPECIFICATION.md were preserved; nothing staged, committed, pushed, reset or stashed;
no untracked files introduced.

## Verification

- `git diff --check HEAD` — clean (exit 0; only the pre-existing CRLF warning on
  SPECIFICATION.md).
- `dotnet build .\InferenceManager.slnx -c Release` — succeeded, 0 warnings, 0 errors.
  Build duration ≈ 5 s.
- `dotnet test .\InferenceManager.slnx -c Release --no-build` — **Passed! Failed: 0,
  Passed: 433, Skipped: 0, Total: 433**, test duration ≈ 6 s (command total ≈ 8 s).
- Test count explanation: previous baseline 431 passing; **+2 new tests** added
  (multi-metric distinguishability; index-only disambiguation). Two existing tests were
  updated (not added/removed) to expect the corrected metric-retaining labels.
  431 + 2 = 433.
- Corrected implementation verified present on disk
  (`ConfigurationComparisonDisplay.cs` lines 261 and 296).

## Retries and blockers

- None. First build and first test run after the correction were green.

Status: complete and verified; stopped for independent Atlas review.
