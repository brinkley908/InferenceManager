# Inference Manager — Task 9f.3a Implementation Report

**Task:** 9f.3a — GGUF Block Count Resolution Corrections
**Date (UTC start):** 2026-12-22 00:37:33
**Date (UTC finish):** 2026-12-22 00:41:15
**Estimated duration:** 20–30 minutes (given before implementation)
**Actual elapsed time:** 3 minutes 42 seconds
**Retries:** 0 build retries, 0 test retries; all four Atlas findings were addressed in a single edit pass.
**Baseline:** branch main at 6c33f0f; 616 passing Release tests from 9f.3; all existing uncommitted work preserved (including the pre-existing `PROJECT_STATUS.md` modification and the 9f.3 reports).

---

## 1. Changed files

| File | Change |
|---|---|
| `InferenceManager.Core/VisionSupport.cs` | Corrections for all four Atlas findings (production changes restricted to this file) |
| `InferenceManager.Tests/GgufBlockCountMetadataTests.cs` | 6 new test methods plus 2 new `[Theory]` cases (8 new test cases) |

No other files were touched. `AGENTS.md`, `PROJECT_STATUS.md`, `SPECIFICATION.md` and all existing reports are unchanged.

## 2. Corrections applied

### Finding 1 — Ambiguous architecture
- `TryRead` now tracks an `ambiguousArchitecture` flag. The first `general.architecture` declaration wins; any later declaration that differs (ordinal comparison) marks the architecture ambiguous. Identical repeated declarations remain valid.
- When ambiguous, `BlockCount` is unconditionally `null` regardless of metadata ordering. Other metadata (names, types, vision evidence) is unaffected.
- The public `Architecture` property keeps its existing last-declaration-wins behaviour; no existing observable behaviour was weakened.

### Finding 2 — Mixed-type duplicates
- The candidate capture no longer filters by type before capture: every key ending in `.block_count` is captured, with non-integer-typed values recorded as invalid evidence (`Valid = false`) and their values skipped via the existing `SkipValue`.
- Resolution rejects the count when any exactly-matching candidate is invalid, so `a.block_count = 32` combined with `a.block_count = "bad"` is ambiguous and unavailable in both orderings.
- Invalid candidates under unrelated architecture keys never invalidate a valid matching architecture (candidate filtering by exact ordinal key match is unchanged).

### Finding 3 — Complete integer support
- `ReadBlockCountCandidate` now reads type 0 (uint8 via `ReadByte`) and type 1 (int8 via `ReadSByte`) in addition to u16, i16, u32, i32, u64 and i64 — all eight GGUF integer representations are supported with signedness preserved.
- Positive representable values are accepted; zero, negative and overflowing values remain unavailable.

### Finding 4 — Projector exclusion
- `ResolveBlockCount` now returns `null` when `general.type` is `mmproj` (ordinal case-insensitive). A confirmed projector never provides text-model offload guidance.
- Projector identity, vision evidence (`clip.has_vision_encoder`), projector type and projection dimension are preserved on the metadata record.
- Genuine multimodal language models (non-`mmproj` `general.type`, e.g. `qwen2vl` with type `model`) keep their block count; they are not excluded because of vision metadata.

## 3. New regression coverage (8 cases)

- `EveryIntegerRepresentationIsSupported` theory extended to types 0 (u8) and 1 (i8) — all eight integer widths now covered.
- `SignedByteNegativeIsUnavailable` — negative `int8` block count stays unavailable (folded into `NegativeSignedRepresentationsAreUnavailable`).
- `MixedTypeBlockCountDuplicatesAreAmbiguousInBothOrderings` — int + string under the identical key in both orderings → null.
- `UnrelatedInvalidBlockCountDoesNotInvalidateValidArchitecture` — invalid `b.block_count` values do not suppress a valid `a.block_count`.
- `ConflictingArchitectureDeclarationsYieldNoBlockCountInBothOrderings` — both a,b and b,a orderings → null, unrelated metadata preserved.
- `IdenticalRepeatedArchitectureDeclarationsRemainValid` — repeated identical declaration still resolves.
- `ConfirmedProjectorWithBlockCountKeyIsSuppressedButIdentityIsPreserved` — mmproj with a matching `clip.block_count` → BlockCount null; type, architecture, projector type, vision encoder flag and projection dimension preserved.
- `GenuineMultimodalLanguageModelKeepsBlockCount` — a type `model` multimodal language model with vision metadata keeps its block count.

All 9f.3 tests were retained without weakening any assertion.

## 4. Verification

| Check | Result |
|---|---|
| `git diff --check HEAD` | Clean (exit 0) |
| `dotnet build .\InferenceManager.slnx -c Release` | **0 Warning(s), 0 Error(s)** |
| `dotnet test .\InferenceManager.slnx -c Release --no-build` | **Passed: 624, Failed: 0, Skipped: 0** (616 previous + 8 new) |

Final implementation confirmed directly from the on-disk source (`VisionSupport.cs` lines 165, 200–209, 222–229, 265–267, 296–333, 337–345 and the extended test file).

## 5. Limitations and remaining integration requirements

- `BlockCount` remains slider-maximum guidance only; it does not influence `GpuOffloadLayers`, `CpuThreads`, profiles or launch commands.
- No UI, slider, numeric input, CPU detection, configuration or launch changes were made (out of scope by restriction).
- No hardware probing, real model loading or inference lifecycle operations.
- Linux interactive acceptance remains a later milestone item (9f.5).

**Status: complete — stopped for independent Atlas review. Task 9f.4 not begun.**