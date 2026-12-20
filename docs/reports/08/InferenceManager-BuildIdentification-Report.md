# Inference Manager — Build Identification Report

Task: Add a permanent, visible application version and build identifier to Atlas — Inference Manager.

## Timing (actual, UTC)

| Event | Time (UTC) |
|---|---|
| Start | 2026-12-18T16:35:16Z |
| Finish | 2026-12-18T16:46:51Z |
| Elapsed | ~11 minutes 35 seconds |

## Changes

### 1. `InferenceManager.UI\InferenceManager.UI.csproj`
- New `BuildId` MSBuild property (default empty; supply explicitly via `-p:BuildId=...` at publish time).
- New `ResolveBuildIdentification` target (runs before every compile):
  - Best-effort `git rev-parse --short HEAD` and `git status --porcelain` (failures leave values empty — nothing is invented).
  - Generates `obj\...\BuildIdentification.g.cs` via `WriteLinesToFile` with `WriteOnlyWhenDifferent="true"`, embedding `AssemblyMetadata` attributes for `BuildId`, `SourceCommit` and `SourceDirty`.
  - The `WriteOnlyWhenDifferent` rewrite bumps the generated file's timestamp only when values change, which forces recompilation even for incremental builds where only the command-line `-p:BuildId` changes (verified below).
- Application versioning scheme untouched (SDK default 1.0.0 preserved; the SDK's own `+<git sha>` suffix on `InformationalVersion` is unchanged).

### 2. `InferenceManager.UI\BuildInfo.cs` (new)
- Static class reading the embedded `AssemblyMetadata` attributes at runtime: `ApplicationVersion` (from `AssemblyInformationalVersionAttribute`), `BuildIdentifier`, `SourceCommit`, `SourceTreeIsDirty`, and the composed `FooterText`.
- `FormatFooter` is a pure function (unit-tested). Footer format: `v{version} · build {buildId} · {sha}` with `+dirty` appended to the SHA when the working tree was dirty at compile time. When no build identifier exists it explicitly reads `development build`; missing Git metadata is omitted entirely.
- No runtime dependency on Git, no clock reads, no network access.

### 3. `InferenceManager.UI\ViewModels\MainViewModel.cs`
- Added `BuildFooter` string property exposing `BuildInfo.FooterText`.

### 4. `InferenceManager.UI\Views\MainWindow.axaml`
- Navigation rail column restructured to `RowDefinitions="*,Auto"`: the existing `ListBox` fills row 0 (bottom margin moved from 16 to 0 so nothing overlaps), and a compact muted 11px `TextBlock` footer occupies row 1 with `TextTrimming="CharacterEllipsis"` and a tooltip. The footer is pinned to the bottom of the sidebar on every page and cannot overlap navigation items at any window size (grid row layout, not overlay).

### 5. `publish-linux-x64.ps1`
- New optional `-BuildId` parameter, forwarded to `dotnet publish` as `-p:BuildId`. When omitted, the build falls back to the explicit development-build footer. Script parses cleanly (verified).

### 6. `InferenceManager.Tests\BuildIdentificationTests.cs` (new, 6 tests)
- Footer uses the assembly informational version.
- Explicit "development build" fallback when no identifier was supplied (no invented values).
- Footer includes build identifier, commit and `+dirty` indicator when present.
- Different build identifiers produce different footer text.
- Missing Git metadata is omitted without placeholders.
- Runtime `BuildInfo` properties are consistent with the metadata actually embedded in the compiled assembly.

## Verification results

| Check | Result |
|---|---|
| Debug full test suite | **335 passed, 0 failed, 0 skipped** (baseline 329 + 6 new) |
| Release full test suite | **335 passed, 0 failed, 0 skipped** |
| Embedded `BuildId` matches supplied value | Pass — build with `-p:BuildId=VERIFYBUILD-AAA-20261218` embeds `BuildId=VERIFYBUILD-AAA-20261218` |
| Changed identifier recompiles on incremental build | Pass — incremental rebuild with `-p:BuildId=VERIFYBUILD-BBB-20261219` produced a different embedded identifier without touching any project file |
| Development-build fallback | Pass — build without `BuildId` embeds no `BuildId` metadata; footer shows `development build` |
| Git metadata | Pass — `SourceCommit=9a5621e` matches `git rev-parse --short HEAD` (9a5621e); `SourceDirty=true` correctly reflected the modified working tree |
| Displayed metadata matches embedded values | Pass — `EmbeddedMetadata_IsConsistentWithExposedProperties` test compares runtime properties against the assembly's actual custom attributes |
| publish-linux-x64.ps1 syntax | Pass (PowerShell parser, 0 errors) |

### Observed embedded metadata (reflection over `InferenceManager.UI.dll`)

```
Build 1 (-p:BuildId=VERIFYBUILD-AAA-20261218): BuildId=VERIFYBUILD-AAA-20261218, SourceCommit=9a5621e, SourceDirty=true, InformationalVersion=1.0.0+9a5621e...
Build 2 (incremental, -p:BuildId=VERIFYBUILD-BBB-20261219): BuildId=VERIFYBUILD-BBB-20261219, SourceCommit=9a5621e, SourceDirty=true
Build 3 (incremental, no BuildId): (no BuildId metadata), SourceCommit=9a5621e, SourceDirty=true
```

## Exact PowerShell publish arguments for generating the build identifier

Recommended (uses the updated script, UTC publish timestamp as the unique identifier):

```powershell
.\publish-linux-x64.ps1 -BuildId ([DateTime]::UtcNow.ToString('yyyyMMddHHmmss') + 'Z')
```

Equivalent direct `dotnet publish` for a Windows publish:

```powershell
dotnet publish .\InferenceManager.UI\InferenceManager.UI.csproj -c Release -r win-x64 --self-contained true -o .\publish\win-x64 "-p:BuildId=$([DateTime]::UtcNow.ToString('yyyyMMddHHmmss'))Z"
```

Notes:
- The identifier is generated from the **build machine's UTC clock at publish time**, passed explicitly as an MSBuild global property; the application never reads any clock, the file system or Git at runtime.
- Because the property flows through `WriteLinesToFile` with `WriteOnlyWhenDifferent`, any changed `-p:BuildId` value recompiles the UI assembly even with no file edits, so the published binary always carries the supplied identifier.
- Use a value without quotes, semicolons or other MSBuild-special characters (e.g. `20261218163500Z`).

## Scope compliance
- Navigation sidebar layout, theme, inference behaviour and versioning scheme unchanged (footer reuses the existing `muted` style).
- Task 9 not started; nothing deployed; nothing committed (working tree intentionally left dirty — the dirty indicator therefore shows `+dirty` in locally built binaries, which is correct behaviour).
