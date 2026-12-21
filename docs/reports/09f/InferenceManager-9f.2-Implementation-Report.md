# Inference Manager — Task 9f.2 Implementation Report

GPU Offload and CPU Thread Configuration Foundation (Core only)

## Timing

- UTC start: 2026-12-21 22:29:11
- UTC finish: 2026-12-21 23:16:09
- Estimated duration: 30–45 minutes (given at task start)
- Actual elapsed time: ~47 minutes
- Retries/corrections: 1 build failure (missing `using System.Text.Json.Nodes;` in
  ConfigurationProfileExchange.cs), 1 replacement mismatch on an enum block
  (whitespace), 3 xUnit2029 warnings eliminated by switching to predicate
  `Assert.DoesNotContain`.

## Baseline confirmation

- Branch `main`, HEAD `9ee97e8` — confirmed unchanged.
- Baseline 558 passing Release tests — confirmed before changes; 589 passing
  after changes (31 new tests).
- Pre-existing modifications to PROJECT_STATUS.md and SPECIFICATION.md preserved
  untouched; all untracked 9f.1 reports preserved.

## Verification results

- `git diff --check HEAD` — clean (only pre-existing LF/CRLF notices).
- `dotnet build .\InferenceManager.slnx -c Release` — 0 warnings, 0 errors.
- `dotnet test .\InferenceManager.slnx -c Release --no-build` — Passed: 589,
  Failed: 0, Skipped: 0.
- On-disk implementation independently inspected after the final build.

## Changed files

Production:

1. `InferenceManager.Core/InferenceServerSettings.cs`
   - New nullable properties `GpuOffloadLayers` (int?) and `CpuThreads` (int?).
	 Null means automatic engine-managed behaviour.
   - Validation: `GpuOffloadLayers < 0` rejected ("GPU offload layers must not
	 be negative."); `CpuThreads <= 0` rejected ("CPU thread pool size must be a
	 positive whole number when set explicitly."). Zero GPU layers is a valid
	 explicit manual value; zero CPU threads is not.
2. `InferenceManager.Core/LaunchCommandBuilder.cs`
   - `--gpu-layers <n>` emitted only when `GpuOffloadLayers` is set and >= 0;
	 `--threads <n>` only when `CpuThreads` is set and > 0. Invariant
	 formatting, single occurrence, no `--threads-batch`, inserted after
	 `--split-mode`. Omission preserves the verified installed backend
	 automatic defaults (`--gpu-layers auto`, `--threads -1`). AutoFit/`--fit`
	 behaviour untouched. Preview and launch arguments share the same pair
	 builder, so redaction and content stay consistent.
3. `InferenceManager.Core/Profiles/ConfigurationProfileOperations.cs`
   - `ApplyToLiveSettings` copies both new properties, so applying an older
	 (automatic) snapshot clears live manual overrides back to Auto. Create,
	 duplicate, update and clone paths use JSON serialisation and pick the
	 properties up automatically.
4. `InferenceManager.Core/Profiles/ConfigurationComparison.cs`
   - Public label constants `GpuOffloadLayersSettingLabel`
	 ("GPU offload layers") and `CpuThreadsSettingLabel` ("CPU thread pool
	 size"); two new rows in the Inference group. Typed `int?` semantics give
	 exactly the required outcomes: Auto/Auto identical, Auto vs explicit
	 different, explicit 0 GPU layers different from Auto, equal manual values
	 identical.
5. `InferenceManager.Core/Profiles/ConfigurationProfileExchange.cs`
   - `SchemaVersion` raised 1 → 2; private `LegacySchemaVersion = 1`.
   - Export is version-selective: both controls automatic → version 1
	 document without the new properties (legacy shape preserved); either
	 explicit → version 2 document with both properties present (explicit
	 nulls permitted). Implemented via `JsonNode` post-processing of the
	 serialized export shape.
   - Import: envelope validation returns the accepted schema version;
	 configuration validation accepts `GpuOffloadLayers` (null or >= 0) and
	 `CpuThreads` (null or >= 1) only for version >= 2 documents; required
	 property list is version-selective (v2 additionally requires both new
	 properties). Version 1 documents containing the new properties are
	 rejected as unsupported properties; future versions still rejected;
	 duplicate-property, hazard, size and credential scans unchanged; imported
	 `ApiKey` still cleared and `Validate()` still applied.
6. `InferenceManager.UI/Views/ConfigurationComparisonDisplay.cs`
   (presentation-only, required by the "display null as Auto" contract):
   new `AutomaticValueLabel = "Auto"` constant, new
   `ComparisonValueFormat.UnsetAsAutomatic` format, mapping of the two new
   label constants in `FormatForSetting`, and null rendering honouring the
   format. No graphical slider/numeric controls added.

Tests:

7. `InferenceManager.Tests/ConfigurationProfileExchangeTests.cs`
   - One existing assertion updated: the default-settings export now asserts
	 version 1 and absence of the two new properties. This reflects the
	 mandated backward-compatibility decision, not weakened coverage; the
	 version-rejection test using `SchemaVersion + 1` still exercises future
	 version rejection.
8. `InferenceManager.Tests/GpuCpuControlsFoundationTests.cs` (new, 31 tests)

## Compatibility decisions

- Legacy settings files without the new properties load with automatic
  behaviour (null); verified by test.
- Legacy version 1 exchange documents import unchanged; automatic controls
  export as version 1 with no trace of the new properties, so older builds and
  existing fixtures keep working.
- Version 2 requires both new properties to be present, with strict type and
  range validation; explicit null is accepted as automatic.
- `-1` is never persisted as an explicit CPU thread value; the backend default
  remains reachable only through omission.
- No arbitrary maxima were introduced anywhere; above-range values (e.g.
  100000 layers, 4096 threads) round-trip exactly, verified by tests.
- No settings migration, no storage format change, no new dependencies.

## Remaining limitations / next steps

- No graphical controls yet (9f.3): sliders, numeric inputs, dynamic maxima and
  Reset-to-Auto actions remain to be built on this foundation.
- No GGUF `block_count` capture and no physical/logical CPU detection in this
  increment; default resolution stays fully automatic (null).
- Linux interactive acceptance of the end-to-end behaviour (actual backend
  argument handling for `--gpu-layers 0`, `--gpu-layers` above model layer
  count, `--threads` above processor count) remains for the UI milestone.
  The installed backend (`llama-server` 1.1.0-dev, build 1, commit 59b7165)
  help output was the source of the argument names; hardware counts were used
  as reference evidence only and are never hard-coded.
- The pre-existing AutoFit omission-versus-explicit-off issue is untouched by
  design and remains a separate review item.