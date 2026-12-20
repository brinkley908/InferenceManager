# Task 9e.1 — Credential-free Profile Import/Export Foundation — Report

Project: Atlas — Inference Manager (AIM)
Repository: . (branch main, HEAD 478b474 — unchanged, nothing staged or committed)

## Timing

| Item | Value |
|---|---|
| Agent start | 2026-12-20 ~11:43 UTC |
| Agent finish | 2026-12-20 12:50 UTC |
| Total elapsed agent time | ~67 minutes (estimate; includes context summarisation, diagnostics and rework — see Retries) |
| Final full Release build | ~2 s incremental (clean build during development) |
| Final full Release test run | 6 s (460 tests) |

## Files created / modified

Created (untracked, unstaged):

- `InferenceManager.Core\Profiles\ConfigurationProfileExchange.cs` (~30 KB) — export/import exchange foundation.
- `InferenceManager.Tests\ConfigurationProfileExchangeTests.cs` (~29 KB) — 24 regression tests.

Modified: none beyond the pre-existing 2-line `PROJECT_STATUS.md` edit that was already present at task start (preserved, untouched).

## Export schema and supported fields

Envelope:

```json
{
  "Format": "AIM.ConfigurationProfile",
  "SchemaVersion": 1,
  "Name": "<profile name>",
  "Configuration": { ... }
}
```

Written with indented JSON (`WriteIndented = true`). Exactly one profile per document. The portable format is separate from the internal `profiles.json` storage format; no profile identifier, protection flag, ApiKey, telemetry or diagnostic/computed properties are emitted.

Configuration allowlist (18 fields):
`LlamaServerPath`, `BackendLibraryDirectories`, `ModelSearchDirectories`, `SelectedModelPath`, `ApiHost`, `ApiPort`, `ContextSize`, `ParallelSlots`, `GpuDevices`, `SplitMode`, `AutoFit`, `FlashAttention`, `KvUnified`, `KvUnifiedPerSlotContext`, `KCacheQuantization`, `VCacheQuantization`, `UseMockModels`, `EnableVision`, `SelectedProjectorPath`, `Monitoring`.

Monitoring allowlist (8 fields):
`Mode`, `HardwareSamplingIntervalMs`, `HardwareInventoryRefreshIntervalMs`, `TelemetryDisplayRefreshIntervalMs`, `EnableLiveLogViewer`, `ResetStatisticsOnModeChange`, `MetricPreferences`, `GpuMetricPreferences`.

Protected baselines export as ordinary portable snapshots. Export never mutates its source profile (verified by test).

## Credential protection

- `ApiKey` is excluded structurally: export builds a dedicated allowlist DTO, never serialising the settings object itself.
- Import rejects any document containing a credential-like property anywhere (recursive scan of every JSON object; name matched case-insensitively against apikey/secret/password/token/credential/authorization/bearer), including alternate casing and nested locations. No masked values are ever substituted.
- Import forces `ApiKey = null` on the deserialised candidate before validation.
- Errors never echo raw imported content; credential-bearing documents are rejected with a generic credential-rejection message.
- Tests use only the synthetic value `synthetic-credential-value-9f3a`; no real credentials were used.

## Import validation and rejection behaviour

Ordered checks: UTF-8 document size (≤ 256 KB) → JSON parse → structural hazard scan (depth ≤ 16, duplicate properties case-insensitive, credential-name scan) → envelope validation (4 required properties, exact `Format` string, integer `SchemaVersion`; versions newer than 1 rejected with a clear "newer than supported" explanation) → configuration allowlist/range validation (ApiPort 1–65535, ContextSize ≥ 1, ParallelSlots ≥ 1, KvUnifiedPerSlotContext null-or-≥ 1, monitoring intervals ≥ 100 ms / ≥ 0 ms, enum values within defined ranges) → deserialisation → existing `InferenceServerSettings.Validate()` → new profile construction.

Rejected safely without producing a partial profile: malformed JSON, wrong format identifier, unknown/unsupported schema versions, missing Configuration, unknown or unexpected properties, invalid enums/numeric ranges, invalid nested monitoring preference entries (including GPU-keyed and metric-keyed objects), duplicate properties, oversized or overly deep documents.

Non-blocking compatibility warnings (distinct from errors): POSIX-style paths imported on Windows, non-empty GpuDevices, non-empty GpuMetricPreferences. No file system, model, device or backend access occurs; a Linux path imports unchanged on Windows (verified by test). Nothing is persisted or applied — import returns a validated candidate only.

## Imported profile safeguards

Every successful import yields a fresh `Guid` profile id, `IsProtectedBaseline = false`, independent mutable collections, independent monitoring data, preserved per-GPU stable identities and reliability flags, and legacy Hidden-as-Off normalisation. Imported identity/protection metadata in the document is ignored. Existing storage is never touched (verified byte-for-byte in a temp directory).

## Regression coverage and results

- New tests: 24, all passing. Total: **460 passed, 0 failed, 0 skipped** (baseline 436 passed; increase of exactly 24 accounts for the difference).
- `git diff --check HEAD`: clean (exit 0). Release build: 0 warnings, 0 errors.
- Coverage includes: full round trip of every supported field (also verified via the existing `ConfigurationComparer`), credential exclusion (property and value), credential-bearing import rejection, protected-baseline export → ordinary candidate, fresh identities, collection independence, storage immutability, schema-version rejection, format-identifier rejection, malformed JSON, missing configuration, invalid numeric/enum values, invalid nested monitoring preferences, duplicate properties, unexpected properties, size/nesting safeguards, cross-platform path preservation, per-GPU preferences/reliability/legacy Hidden, nullable monitoring inheritance, and compatibility warnings.

## Retries and blockers

- Multiple test-file compilation iterations (JSON null semantics via `JsonNode`, enum deserialisation, nullable warnings) — test-authoring rework, not implementation defects.
- Discovered System.Text.Json serialises enum dictionary keys as enum names and nests GpuMetricPreferences values; exchange validation was adjusted accordingly (names or numeric strings accepted for metric keys).
- Final two failures were test-expectation bugs (one asserted on a metric already preset to Disabled; one assumed `null` fails the existing `KvUnifiedPerSlotContext is <= 0` rule — `null` does not match that pattern). Both corrected; full suite green.
- No blockers. No inference, credentials, real settings or deployments touched.

## Remaining work for Task 9e.2

- UI integration: export/import file pickers and destination handling.
- Name-conflict resolution and user confirmation flow.
- Surfacing validation errors and compatibility warnings to the user.
- Optional: clipboard/stream transport if desired.
