# InferenceManager — Task 9e.2b.2 Implementation Report

**Task:** 9e.2b.2 — Export presentation safeguards
**Date:** 2026-12-21 (UTC)
**Baseline:** branch `main`, HEAD `790a3b5`, 526 passing Release tests (all prior work preserved uncommitted)
**Estimated duration:** 3–5 minutes
**Actual duration:** ~10 minutes (UTC start ≈ 17:29, UTC end ≈ 17:39), including two test corrections
**Status:** Implementation complete and verified; awaiting independent Atlas review

## Scope

Narrow corrective increment following the 9e.2b.1 Atlas review:

1. Filename length — `SuggestExportFileName` must never produce a stem exceeding
   80 UTF-16 code units including the protective underscore for Windows reserved
   device names (Atlas reproduced an 81-character stem using `"CON."` + 76 ASCII
   characters).
2. Overwrite confirmation — suppress the native export save picker's own overwrite
   prompt so exactly one AIM file-specific confirmation appears per overwrite
   attempt.

Files changed (restricted scope, as required):

- `InferenceManager.Core/Profiles/ConfigurationProfileExchange.Files.cs`
- `InferenceManager.UI/Views/MainWindow.axaml.cs`
- `InferenceManager.Tests/ConfigurationProfileImportExportUiTests.cs`

## Root causes

1. **Filename length.** `SuggestExportFileName` truncated the cleaned stem to 80
   characters first, then prepended the protective `"_"` for reserved Windows
   device names, producing an 81-code-unit stem for inputs such as
   `"CON." + 76 ASCII characters`.
2. **Double overwrite prompt.** The native `FilePickerSaveOptions` in
   `MainWindow.axaml.cs` left the platform `ShowOverwritePrompt` at its default,
   so a Windows/Linux file chooser could prompt for overwrite in addition to AIM's
   explicit file-specific confirmation.

## Corrections

### 1. Prefix-aware stem limit (ConfigurationProfileExchange.Files.cs)

Reordered `SuggestExportFileName` so the reserved-device-name decision is made
before truncation:

- The base name (text before the first dot) is compared case-insensitively
  against the reserved Windows device name set.
- When the protective `"_"` prefix is required, the truncation limit becomes 79
  code units so `79 + "_" = 80` — the final stem never exceeds 80 UTF-16 code
  units.
- The surrogate-safe cut (backing off one code unit when the cut would land on a
  high surrogate) is preserved unchanged.
- The empty-fallback (`"profile"`), valid international characters, trailing
  separator trimming and the `.json` extension (outside the stem limit) are
  unchanged.

### 2. Single overwrite confirmation (MainWindow.axaml.cs)

The export `FilePickerSaveOptions` now sets `ShowOverwritePrompt = false`. AIM's
explicit file-specific overwrite confirmation (`ExportOverwriteConfirmationHandler`
with the `"Overwrite export file?"` wording) remains the only prompt, so exactly
one confirmation occurs per overwrite attempt and cancellation leaves existing
destination bytes untouched. The general profile overwrite handler and all Core
destination protections are unaffected.

## Regression tests added (4)

All in `InferenceManager.Tests/ConfigurationProfileImportExportUiTests.cs`;
synthetic data and isolated temporary directories only:

1. `ReservedNamePrefixKeepsTheStemWithinTheLimit` — `"CON."` + 76 ASCII →
   `"_CON."` + 75 ASCII; stem exactly 80 code units.
2. `ReservedNameTruncationStaysSurrogateSafe` — `"CON."` + 74 ASCII + astral
   character + 5 ASCII; the cut backs off the surrogate pair, pair stays intact,
   stem never exceeds 80 code units.
3. `ExportOverwriteUsesTheDedicatedConfirmationExactlyOnce` — dedicated export
   confirmation invoked exactly once, ordinary profile overwrite handler never
   invoked, destination replaced and successfully reimported.
4. `DedicatedConfirmationRefusalPreservesExistingDestinationBytes` — refusal
   leaves existing destination bytes unchanged with "unchanged" status.

No existing tests were removed or weakened.

## Verification results

| Check | Result |
| --- | --- |
| `git diff --check HEAD` | Clean (only the pre-existing PROJECT_STATUS.md LF/CRLF advisory) |
| `dotnet build .\InferenceManager.slnx -c Release` | Build succeeded — **0 warnings, 0 errors** |
| `dotnet test .\InferenceManager.slnx -c Release --no-build` | **Passed: 530, Failed: 0, Skipped: 0** |

Test count progression: 526 (9e.2b.1 baseline) → **530 passing** (4 new tests).

## Retries

Two initial test failures in the new coverage, both test-side:

1. `ReservedNameTruncationStaysSurrogateSafe` asserted an exact 80-unit stem; the
   correct behaviour backs off one code unit to preserve the surrogate pair,
   yielding 79 units. The contract is "never exceeds 80", so the assertion was
   relaxed to `<= 80` with an explanatory comment.
2. `ExportOverwriteUsesTheDedicatedConfirmationExactlyOnce` initially omitted
   the `ExportSavePrompt` wiring, causing a NullReferenceException in the
   production path; the prompt seam was wired as in the sibling tests.

## Limitations

- Native platform overwrite-prompt behaviour (whether the OS file chooser shows
  its own prompt) can only be confirmed interactively; it is deferred to Linux
  acceptance as stated in the task.
- Headless tests exercise the seam boundaries, not the Avalonia storage provider
  itself.

## Recommended Linux interactive acceptance checks

1. Export a profile whose name is `CON.` + 76 characters; confirm the suggested
   filename stem is ≤ 80 characters and starts with the protective underscore.
2. Export over an existing file: confirm exactly one overwrite confirmation
   appears, that declining preserves the existing file, and that accepting
   replaces it.
3. Confirm the file save dialog on Linux does not show a second, platform-level
   overwrite prompt.
4. Confirm cancellation leaves existing files untouched.

## Restrictions honoured

No real user settings, profiles or credentials used; no inference lifecycle
operations; no hardware discovery or backend execution; no publishing or
deployment; no staging, committing, pushing, resetting or stashing;
AGENTS.md, PROJECT_STATUS.md and SPECIFICATION.md untouched (the pre-existing
PROJECT_STATUS.md modification from earlier milestones is preserved); no new
dependencies; Task 9f not begun.