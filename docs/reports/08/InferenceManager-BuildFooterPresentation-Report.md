# InferenceManager - Build Footer Presentation Fix Report

**Date:** 2026-12-18 17:03:39 +00:00
**Elapsed time:** 8m 2s (task start 16:55:37 -> now 17:03:39)

## Defect
Linux visual verification showed the sidebar footer as a single line ("v<version> + SDK-generated Git-hash suffix + short SHA") truncated with a CharacterEllipsis, hiding the build identifier.

## Changes (presentation only; generation mechanism unchanged)

### InferenceManager.UI\BuildInfo.cs
- Footer is now composed as one labelled line per identification value:
  - `Version: <semantic version>` - the SDK-generated `+source-revision` (Git hash) suffix is stripped from the informational version at presentation time; legitimate prerelease labels (e.g. `1.2.3-beta.1`) are preserved.
  - `Build: <id>` - the complete embedded build identifier; `Build: development build` fallback preserved for ordinary development builds.
  - `Commit: <short-sha>` (`+dirty` indicator where applicable) - line omitted entirely when Git metadata was unavailable; no value invented.
- Added pure presentation helpers: `FormatVersionLine`, `FormatBuildLine`, `FormatCommitLine`, `FormatFooterLines`; `FooterText` now joins the lines with newlines. `FormatFooter` signature preserved (multi-line output). `ApplicationVersion` remains the raw informational version.

### InferenceManager.UI\ViewModels\MainViewModel.cs
- Replaced the single `BuildFooter` string with `VersionText`, `BuildText`, `CommitText` and `HasCommitText` bound by the view.

### InferenceManager.UI\Views\MainWindow.axaml
- Replaced the single ellipsis-trimmed `TextBlock` with a vertical `StackPanel` holding three `TextBlock`s (`Classes="muted"`, `FontSize=11` - consistent with the existing theme). No `TextTrimming`: each line is short enough for the 230 px navigation rail (longest line ~23 chars at 11 px, well within ~210 px usable width). Commit line is hidden via `IsVisible` when Git metadata is absent.

### InferenceManager.Tests\BuildIdentificationTests.cs
- Updated focused tests to the line-based format:
  - `FooterText_PresentsTheSemanticVersionWithoutRepeatingTheGitHashSuffix` (version line equals `Version: <semantic>` without the `+sha` suffix).
  - New `VersionLine_StripsTheSourceRevisionSuffix_WhilePreservingPrereleaseLabels`.
  - Updated build/commit/dirty, missing-metadata and development-fallback assertions to line-exact checks.

## Verification
- Release build: **succeeded, 0 warnings, 0 errors** (`dotnet build InferenceManager.slnx -c Release`, elapsed 5.4 s).
- Full test suite (Release): **336 passed, 0 failed, 0 skipped** (baseline was 335; +1 new focused presentation test).

## Preserved
- All Task 8d functionality and uncommitted changes retained; no publish, no commit.
- Build metadata generation mechanism (`ResolveBuildIdentification` target) untouched.
- Explicit development-build fallback and no-fabricated-metadata behaviour preserved.
