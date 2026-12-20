# Task 9e.1a — Profile Import Validation Corrections — Report

Project: Atlas — Inference Manager (AIM)
Repository: . (branch main, HEAD 478b474 — unchanged; nothing staged, committed or pushed)

## Timing

| Item | Value |
|---|---|
| Agent start | 2026-12-20 14:54 UTC |
| Agent finish | 2026-12-20 15:54 UTC |
| Total elapsed agent time | ~60 minutes (estimate; includes analysis of the three defects, implementation and one diagnosis cycle) |
| Final Release build | ~2 s incremental (0 warnings, 0 errors) |
| Final Release test run | 7.8 s wall (6 s test host duration) |

## Corrections implemented

All changes confined to the two files in scope:
- `InferenceManager.Core\Profiles\ConfigurationProfileExchange.cs`
- `InferenceManager.Tests\ConfigurationProfileExchangeTests.cs`

### 1. Incomplete configuration snapshots now rejected

- `RequiredConfigurationProperties` (all 20 exported configuration properties) and `RequiredMonitoringProperties` (all 8 monitoring properties) are enforced: absent properties produce per-property validation errors ("Configuration/Monitoring is missing the required property 'X'.").
- An empty `Configuration` object is rejected; removing the whole `Monitoring` section is rejected; each individual missing property is rejected.
- Absence is distinguished from explicit null: `KvUnifiedPerSlotContext` and the six nullable string fields must still be *present*, and explicit `null` values remain accepted. Legitimate empty collections are preserved, never replaced with defaults.
- Omitted `State` in reliability-only preference entries remains valid; legacy `Hidden` (=1), per-GPU stable identities and nullable inheritance semantics are unchanged.

### 2. Monitoring metric key validation corrected

- The lenient `Enum.TryParse` check (which accepted combined names such as `"GpuFan, SystemMemory"`) was replaced with `TryResolveMetricKey`: only exact canonical identifiers are accepted — a single defined enum name (ordinal match) or a canonical numeric string (no leading zeros, signs, padding or whitespace) whose value is defined.
- Duplicate equivalent metric identities are detected **before deserialization**: resolved underlying values are tracked per preference object, so `"GpuFan"` and `"6"` together (same metric) are rejected rather than silently overwriting.
- Per-GPU preference dictionaries now accept only the five GPU metrics (`MonitoringSettings.GpuMetrics`); non-GPU metrics such as CpuUtilization or GenerationThroughput are rejected inside per-GPU entries.
- Empty and whitespace-only GPU keys are rejected; valid named keys, numeric keys, legacy Hidden states and stable GPU identities continue to work. The rules apply consistently to global and per-GPU preferences.

### 3. Malformed Unicode handled safely

Root cause found during verification: `JsonDocument.Parse` accepts lone surrogate escapes, but `JsonElement.GetString()` throws `InvalidOperationException` lazily on read ("Cannot read incomplete UTF-16 JSON text as string with missing low surrogate"). A new `TryReadWellFormedString` helper contains that exception at every string boundary (format identifier, profile name, configuration strings, nullable strings, array entries) and at JSON property-name access in the hazard scan, converting it into the controlled error "Document contains a malformed Unicode string." A narrow `catch (InvalidOperationException)` around `JsonDocument.Parse` covers any reader-level decode failure. No other exception types are caught, so unrelated programming errors are not suppressed; raw imported content is never echoed and no partial candidate is returned. Valid international characters and complete surrogate pairs (e.g. 🚀) round-trip unchanged.

## Regression test results

- New tests: 9. Total: **469 passed, 0 failed, 0 skipped** (previous baseline 460 passed; increase of exactly 9 accounts for the difference).
- New coverage (all built from complete synthetic exporter output, mutating only the property under test): empty configuration; every one of the 20 configuration properties individually removed; missing Monitoring section and each of the 8 monitoring properties; explicitly permitted nulls and preserved empty collections; combined/non-canonical metric keys ("GpuFan, SystemMemory", "GpuFan,SystemMemory", "gpubfan", "GpuFan ", "06", "+6", " 6", "14", "NotAMetric"); duplicate equivalent metric identities (global and per-GPU); non-GPU metrics and blank GPU keys in per-GPU dictionaries (with a valid-key acceptance control); malformed Unicode in Name, Format and a property name (asserting no exception escapes and no raw content in errors); valid international name round trip.
- No existing tests were removed or weakened; all 460 baseline tests still pass.

## Reproduction and resolution of Atlas's findings

1. Empty `Configuration {}` imported with defaults → now rejected (missing-property enforcement).
2. Removed `Monitoring` section imported → now rejected.
3. `"GpuFan, SystemMemory"` accepted as GenerationThroughput → now rejected (exact canonical name matching).
4. `"GpuFan"` and `"6"` silently resolving to one metric → now rejected (pre-deserialization duplicate detection).
5. `InvalidOperationException` on unpaired `\uD800` in Name / Format / property name → now a controlled validation failure with a null candidate.

## Remaining limitations

- Duplicate JSON property detection is case-insensitive by design; metric keys are matched case-sensitively, which is stricter than the internal storage reader — intentional per the schema requirement.
- The reader-level `InvalidOperationException` catch is scoped to the single `JsonDocument.Parse` call; all other string-boundary failures are contained by `TryReadWellFormedString`.
- Name-conflict resolution and UI integration remain Task 9e.2 scope.

## Retries and blockers

- One diagnosis cycle: the first Unicode fix (string-content scanning) failed because the exception is thrown by `JsonElement.GetString()` itself, not by parsing; resolved by guarding every string read.
- No blockers. No real settings, profiles or credentials accessed; no inference started; nothing published.
