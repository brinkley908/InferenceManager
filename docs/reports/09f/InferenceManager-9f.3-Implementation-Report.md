# Inference Manager — Task 9f.3 Implementation Report

**Task:** 9f.3 — GGUF Model Block Count Metadata
**Date (UTC start):** 2026-12-21 23:39:51
**Date (UTC finish):** 2026-12-22 00:13:59
**Estimated duration:** 25–40 minutes (given before implementation)
**Actual elapsed time:** 34 minutes 08 seconds
**Retries:** 0 build retries; 3 test-file corrections applied before the first build (see Corrections)
**Baseline:** branch main at 6c33f0f; 589 passing Release tests; pre-existing `PROJECT_STATUS.md` modification preserved untouched.

---

## 1. Changed files

| File | Change |
|---|---|
| `InferenceManager.Core/VisionSupport.cs` | +66 lines: nullable `BlockCount` on `GGUFModelMetadata`; block-count candidate capture in `GGUFMetadataReader.TryRead`; new `ResolveBlockCount` and `ReadBlockCountCandidate` helpers |
| `InferenceManager.Tests/GgufBlockCountMetadataTests.cs` | New file: 21 test methods expanding to 27 test cases (two `[Theory]`s expand to 6 and 2 cases) using synthetic in-memory/temporary GGUF fixtures following the existing `VisionSupportTests` pattern |

`PROJECT_STATUS.md` carries the pre-existing modification from before this task and was not changed by this task.

## 2. Implementation decisions

### 2.1 `GGUFModelMetadata.BlockCount`
- Added `public int? BlockCount { get; init; }` to the existing record. `null` means unavailable/unknown; there is no sentinel value and nothing is ever invented.

### 2.2 Candidate capture (ordering-independent)
- During the metadata key loop, every integer-typed key ending in the exact suffix `.block_count` (GGUF types 2, 3, 4, 5, 10, 11 — u16, i16, u32, i32, u64, i64) is captured as a `(Key, long Value)` candidate.
- Because candidates are collected independently of ordering, the block-count key may appear **before or after** `general.architecture`; resolution happens after the loop once the architecture is known.

### 2.3 Exact architecture matching
- `ResolveBlockCount` accepts candidates only when the key equals `architecture + ".block_count"` using `string.Equals(..., StringComparison.Ordinal)`. Keys of unrelated architectures (`qwen3.block_count`, `other.block_count`) and vision/projector keys (`clip.block_count`, `vision.block_count`, `mmproj.block_count`) can never satisfy a different declared architecture.
- If `general.architecture` is absent or empty, resolution returns `null` — even when a `*.block_count` key exists.

### 2.4 Value validation
- All integer representations are read with sign preservation: i16/i32/i64 stay signed; u64 is widened to `long` via an unchecked cast so values beyond the signed range surface as negative rather than silently wrapping into an acceptable range.
- The value is accepted only when there is exactly **one distinct** value for the exact key and it is `> 0 and <= int.MaxValue`. Therefore zero, negative, overflowing and ambiguous (conflicting duplicates) values are all treated as unavailable (`null`). Identical duplicate keys are accepted; conflicting duplicates are rejected as ambiguous.
- String- and float-typed `*.block_count` keys are not treated as block counts; they fall through to the existing generic value-skipping path.

### 2.5 Protections preserved
- No changes to the magic/version checks, key-value count limit, string reading, vision indicator counting, projector detection, shard handling or malformed-file handling. An invalid block count never erases other captured metadata (covered by regression test).
- No tensor data loading, no additional model scanning, no hardware polling, no new dependencies.
- No settings, profile, schema or launch-command behaviour is touched by metadata discovery (covered by regression test).

## 3. Regression coverage (new file, 27 test cases)

Covered scenarios:
- Valid block count after and before `general.architecture`.
- All six valid integer representations (u16, i16, u32, i32, u64, i64).
- Only the declared architecture's block count is used (multi-architecture file).
- Unrelated vision/projector `*.block_count` keys never satisfy the text architecture.
- Missing architecture; empty architecture; missing block count.
- Zero; negative (i32, i16, i64); negative signed representations do not wrap into valid ranges.
- Overflow (u64 and u32 beyond signed range); `int.MaxValue` accepted.
- Non-integer types (string, float) unavailable.
- Conflicting duplicate keys → ambiguous → unavailable; identical duplicates accepted.
- Truncated and garbage files still return `null` overall.
- Invalid block count does not erase other metadata.
- Vision evidence and projector compatibility preserved alongside a valid block count.
- Projector (mmproj) file metadata unaffected; its architecture never leaks.
- Metadata inspection does not modify settings, validation results or launch arguments.

## 4. Verification

| Check | Result |
|---|---|
| `git diff --check HEAD` | Clean (exit 0) |
| `dotnet build .\InferenceManager.slnx -c Release` | **0 Warning(s), 0 Error(s)** |
| `dotnet test .\InferenceManager.slnx -c Release --no-build` | **Passed: 616, Failed: 0, Skipped: 0** (589 baseline + 27 new) |

Final implementation was confirmed directly from the on-disk source (`VisionSupport.cs`, `GgufBlockCountMetadataTests.cs`), independent of editor success messages.

## 5. Corrections applied during the task

1. Three test entries had been drafted with a malformed conditional-tuple expression; corrected to plain tuple entries before the first build.
2. Three assertions initially called `Assert.True` on the nullable `HasVisionEncoder` (`bool?`); corrected to `== true` comparison before the first build.
- All corrections were made before any build or test run; no build was ever required to be retried.

## 6. Limitations and remaining integration requirements

- `BlockCount` is currently produced but not consumed: it is guidance for the future GPU offload slider maximum only (Task 9f.4+). It is **not** an automatic offload default and **not** an absolute backend limit.
- No UI, slider, numeric input or CPU detection work was performed (out of scope by design).
- No GGUF metadata keys beyond `<architecture>.block_count` were added; no schema changes.
- Linux interactive acceptance remains a later milestone item.

**Status: complete — stopped for independent Atlas review. Task 9f.4 not begun.**