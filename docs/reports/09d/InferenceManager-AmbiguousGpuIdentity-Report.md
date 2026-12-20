# InferenceManager — Task 9d.4 Ambiguous GPU Identity Handling

- Task: 9d.4 — safe handling of ambiguous GPU stable-key matches and duplicate PCI addresses
- Repository: . (branch main, HEAD 0caa237 as expected)
- Agent start: 2026-12-20 11:22 UTC (local)
- Agent finish: 2026-12-20 11:26 UTC (local)
- Total elapsed agent time: ~4 minutes wall time (within the 3–5 minute target).
  Independent Atlas review time is excluded.

## Corrections applied

File changed: `InferenceManager.UI/Views/ConfigurationComparisonDisplay.cs`
(`FriendlyGpuLabel`). Tests extended in
`InferenceManager.Tests/ConfigurationComparisonTests.cs`. No other files were modified;
comparison semantics, layout, persistence, hardware discovery and monitoring behaviour
are unchanged. Nothing was staged, committed, pushed, reset or stashed; PROJECT_STATUS.md
and SPECIFICATION.md pre-existing modifications were preserved; no untracked files.

### 1. Ambiguous stable-key matching

`FriendlyGpuLabel` previously took the **first** inventory entry matching a stable key.
It now requires **exactly one** matching entry (ordinal `StableKey` comparison retained).
Zero matches, or multiple entries sharing the same stable identity, return null so the
original raw comparison label (containing the full stable identity) is displayed. The
intended physical GPU is never guessed, and position in the inventory never influences
the outcome.

### 2. Duplicate PCI address handling

For identical GPU model names, the discriminator must now **uniquely identify this device
within the identical-model group**, in the required preference order:

1. Unique trimmed PCI bus address (used only when no identical sibling shares it);
2. Unique trimmed GPU UUID (used only when unique within the group);
3. The existing stable index-only key (`index:N`) when no identical sibling has any
   DeviceId or UUID — i.e. the index key is the only available identity;
4. Otherwise the original raw comparison label is retained (ambiguous).

The metric name is preserved in every case (Task 9d.3 behaviour intact). Normal friendly
labels for uniquely identified GPUs are unchanged, as are the tooltip behaviour (full
stable identity tooltip whenever the displayed label differs from the raw one) and the
ordinal matching used for stable-key comparison.

Corrected example labels:

- Normal: `NVIDIA GeForce RTX 4070 — GPU temperature`
- Unique PCI addresses: `NVIDIA GeForce RTX 4070 (0000:01:00.0) — GPU temperature`
- Shared PCI address, distinct UUIDs: `NVIDIA GeForce RTX 4070 (GPU-uuid-aaa) — GPU temperature`
- Index-only identities: `NVIDIA GeForce RTX 4070 (index:0) — GPU temperature`
- Ambiguous stable identity: raw comparison label retained

## Regression tests (3 added; 2 existing expectations unchanged and still passing)

- `DuplicatePciAddressDisambiguatesByUniqueUuid` — two identical models sharing a PCI
  address with distinct UUIDs produce distinct UUID-discriminated labels.
- `AmbiguousStableIdentityRetainsRawLabel` — multiple inventory entries sharing the same
  stable identity retain the original raw comparison label.
- `ReversedAmbiguousInventoryOrderProducesTheSameSafeFallback` — reversing the ambiguous
  inventory order produces the identical safe fallback (no positional preference).
- Existing coverage for normal friendly naming, device-id disambiguation, index-only
  disambiguation, unknown-device / unnamed / null-inventory fallbacks and all comparison
  behaviour (difference counts, filtering, credential exclusion) passes unchanged.

## Verification

- `git diff --check HEAD` — clean (exit 0; only the pre-existing CRLF warning on
  SPECIFICATION.md).
- `dotnet build .\InferenceManager.slnx -c Release` — succeeded, 0 warnings, 0 errors.
  Build duration ≈ 4.4 s.
- `dotnet test .\InferenceManager.slnx -c Release --no-build` — **Passed! Failed: 0,
  Passed: 436, Skipped: 0, Total: 436**, test duration ≈ 6 s (command total ≈ 8 s).
- Test count explanation: previous baseline 433 passing; **+3 new tests** added as listed
  above. 433 + 3 = 436. No tests removed or skipped.

## Retries, blockers and limitations

- Retries: none — the first build and first test run after the change were green.
- Blockers: none.
- Limitations: interactive rendering was not verified (no UI launched, per restrictions);
  all corrections are covered by automated tests against the compiled assembly logic.
  Real multi-GPU disambiguation on Linux is exercised only via the synthetic inventory
  fixtures in tests; Atlas's Linux visual acceptance remains the final authority.

Status: complete and verified; stopped for independent Atlas review.
