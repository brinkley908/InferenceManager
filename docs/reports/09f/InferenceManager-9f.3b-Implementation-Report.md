# 9f.3b implementation report — preserve existing vision architecture behaviour

## Scope

Corrected the 9f.3a first-declaration-wins regression without touching any other
behaviour. Changes restricted to:

- `InferenceManager.Core/VisionSupport.cs`
- `InferenceManager.Tests/GgufBlockCountMetadataTests.cs`

## Changes

### InferenceManager.Core/VisionSupport.cs

- `GGUFMetadataReader.TryRead`, `general.architecture` case: restored the
  original last-string assignment. Every encountered string declaration is
  assigned to the `architecture` variable (and therefore
  `GGUFModelMetadata.Architecture`), matching the pre-9f.3a reader and all
  existing consumers, including vision classification.
- Architecture ambiguity is now tracked independently for `BlockCount` only,
  via the existing sticky `ambiguousArchitecture` flag: it is set once a
  declaration differs from the currently held value and is never cleared, so
  `BlockCount` remains null regardless of subsequent declarations, including
  repeated identical ones. `BlockCount = ambiguousArchitecture ? null : ...`
  is unchanged.
- Comments and the `GGUFModelMetadata.Architecture` doc comment updated to
  document the restored last-string behaviour and the block-count-only
  ambiguity. No vision classification policy, evaluator, discovery or UI code
  was modified.

### InferenceManager.Tests/GgufBlockCountMetadataTests.cs

Three regression tests added (all existing tests preserved):

1. `LlamaFollowedByQwen2VlPreservesTheLastArchitectureAndVisionClassification`
   — llama then qwen2vl: `Architecture` is `qwen2vl`, classification
   `VisionCapable`, `BlockCount` null.
2. `Qwen2VlFollowedByLlamaPreservesTheLastArchitectureAndVisionClassification`
   — qwen2vl then llama: `Architecture` is `llama`, classification
   `TextOnlyConfirmed`, `BlockCount` null.
3. `RepeatedDeclarationCannotClearAnExistingArchitectureAmbiguity` —
   llama→qwen2vl→llama and qwen2vl→llama→qwen2vl: the retained last
   architecture is correct in both, `BlockCount` stays null.

Requirement 3 (both conflicting sequences return null `BlockCount`) is asserted
in tests 1 and 2 above and by the pre-existing
`ConflictingArchitectureDeclarationsYieldNoBlockCountInBothOrderings`.
Requirement 5 (identical repeated declarations remain valid) is covered by the
pre-existing `IdenticalRepeatedArchitectureDeclarationsRemainValid`, unchanged.

## Verification

- `git diff --check HEAD` — exit 0; only the pre-existing LF→CRLF advisory on
  `PROJECT_STATUS.md`, same as recorded by the Atlas 9f.3a review.
- `dotnet build .\InferenceManager.slnx -c Release` — succeeded, 0 warnings,
  0 errors, 09:13:00–09:13:07 UTC (7s).
- `dotnet test .\InferenceManager.slnx -c Release --no-build` — Passed,
  627/627 (624 baseline plus the 3 new regression tests), 0 failed, 0 skipped,
  09:13:11–09:13:20 UTC.
- No retries, no blockers. Synthetic headers only; no inference, model reads,
  publishing, deployment, staging or commits. All prior uncommitted work and
  documentation preserved.

## Timing

UTC start approximately 09:09 on 22 Dec 2026; verification completed 09:13:20;
report recorded shortly after. ETA was 25–40m; actual implementation and
verification approximately 6–8m measured to test completion. Independent Atlas
review time excluded.

Stopped for independent Atlas review. Task 9f.4 not begun.