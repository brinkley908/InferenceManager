# Inference Manager — Task 9e.2a Profile Exchange File Handling and Persistence

## Timing

- ETA (task brief): 15–25 minutes implementation.
- Actual agent wall time: ~12 minutes (16:03:02 UTC start → ~16:15 UTC implementation complete; report written shortly after).
- Independent verification: not performed in this session (Atlas review pending).

## Baseline

- Branch `main`, HEAD `eb5d3f0`, 469 passing Release tests. The pre-existing `PROJECT_STATUS.md` working-tree modification was preserved untouched.

## Changed files

- `InferenceManager.Core/Profiles/ConfigurationProfileExchange.cs` (modified)
  - Made the class `partial`.
  - Fixed the raw unpaired UTF-16 regression: `ImportProfile` now catches the `ArgumentException` that `JsonDocument.Parse` throws for input strings containing raw unpaired surrogate code units (confirmed by probe: `System.ArgumentException: Cannot transcode invalid UTF-16 string to UTF-8 JSON text.`), scoped to the parse call only, returning the controlled "Document contains malformed Unicode." error.
- `InferenceManager.Core/Profiles/ConfigurationProfileExchange.Files.cs` (new)
  - `ProfileExportFileResult` (Success, resolved DestinationPath, controlled Errors).
  - `ImportProfileFromFile(string?)`: bounded read enforcing the existing 256 KiB limit during reading (chunked, rejects at limit+1 without loading the rest); strict UTF-8 decoding (`throwOnInvalidBytes`); optional UTF-8 BOM stripped before decoding; controlled errors for missing, inaccessible, unreadable, malformed-encoding, invalid-path and oversized files; imported content never echoed; delegates to the existing `ImportProfile` validation afterwards.
  - `ExportProfileToFile(profile, destination, overwriteExisting: false)`: reuses the credential-free `ExportProfile`; requires `.json` extension (case-insensitive); rejects the four protected destinations (default `settings.json`, `profiles.json` and their `.tmp` files, compared case-insensitively against resolved absolute paths, checked before any disk write); requires explicit overwrite authorisation for an existing destination; writes a uniquely named temporary file in the destination directory and completes with a single atomic move, so the destination's previous content is preserved on failure and temporary files are cleaned up on a best-effort basis.
- `InferenceManager.Core/Profiles/ConfigurationProfileStore.cs` (modified)
  - New `ProfileStoreLoadStatus` enum (Missing / Valid / UnreadableOrCorrupt) and `ProfileStoreLoadResult` record.
  - New `LoadDetailed()` failure-aware loader; `Load()` keeps its exact existing startup fallback behaviour (implemented over `LoadDetailed`).
  - `SaveAll` now refuses (controlled `InvalidOperationException`, fixed message, no content echoed) when the existing storage file is unreadable or corrupt, so the empty fallback can never authorise replacing recoverable data. Missing and valid storage save exactly as before.
- `InferenceManager.Core/Profiles/ConfigurationProfileOperations.cs` (modified)
  - Added the `ProtectedBaselineName` constant ("Verified baseline", the reserved name) in Core.
  - Added `EnsureImportedProfileNameIsAcceptable`: rejects empty names, the reserved baseline name (case-insensitive) and case-insensitive duplicates; imported profiles keep fresh ordinary identities and an import never overwrites an existing profile.
- `InferenceManager.Tests/ConfigurationProfileExchangeFileTests.cs` (new, 17 tests)
  - File round trips with fresh ordinary identity; UTF-8 BOM accepted; malformed UTF-8 rejected with a controlled error; oversized files rejected during reading; missing/inaccessible/invalid paths handled safely; non-JSON content rejected without echoing; raw unpaired UTF-16 in-memory regression (value and property name positions); credential exclusion through export file; overwrite authorisation required and content preserved without it; destination preserved when a document cannot be produced; non-JSON destinations rejected; protected application-data destinations rejected; no temporary files left on success; `LoadDetailed` status distinctions; `SaveAll` refuses over corrupt storage leaving it untouched; `SaveAll` still writes for missing/valid storage; import name duplicate/reserved/empty guards.

No existing tests were removed or weakened. No UI, settings, profile, credential or inference-lifecycle interaction.

## Implementation decisions

- File handling lives in a second partial of `ConfigurationProfileExchange` rather than a new type, keeping the exchange API cohesive without expanding the architecture.
- Import from file reuses `ProfileImportResult` and the existing in-memory validation unchanged; the reader only adds bounded reading, strict decoding and BOM handling.
- Export protection compares against the real default application-data paths (`SettingsStore`/`ConfigurationProfileStore` defaults) resolved case-insensitively; the `.tmp` variants are additionally blocked by the `.json` extension rule. Rejection happens before any disk access, so the protected-destination tests never touch real storage.
- The corrupt-storage save guard re-validates existing storage inside `SaveAll` itself rather than trusting any prior `Load()` result.
- The reserved baseline name is now defined in Core; the UI still holds its own identical constant, to be wired in the later UI task.

## Verification results

- `git diff --check HEAD`: clean.
- `dotnet build .\InferenceManager.slnx -c Release`: succeeded, 0 warnings, 0 errors.
- `dotnet test .\InferenceManager.slnx -c Release --no-build`: **486 passed, 0 failed, 0 skipped** (baseline 469 + 17 new; the first full run showed 3 fixture-caused failures, all traced to the synthetic settings enabling vision without a projector, fixed in the test).

## Retries

- One test-fixture correction (vision-enabled synthetic settings without a projector were correctly rejected by import validation), after which the full suite passed.

## Limitations

- Export destination protection covers the four default application-data files only; a future task may extend it if the UI offers custom store directories.
- `LoadDetailed`/`SaveAll` guard are Core-level; the UI must surface the corrupt-storage state and offer repair before wiring import/export persistence.
- The UI duplicate constant `ProfilesViewModel.ProtectedBaselineName` should reference the new Core constant during UI wiring.

## Remaining UI integration requirements

- File pickers and dialogs for import/export; explicit overwrite confirmation wired to `overwriteExisting`; corrupt-storage state surfaced before any save; import acceptance flow (`EnsureImportedProfileNameIsAcceptable` + guarded `SaveAll`) only after explicit caller confirmation; no settings application on import.

## Status

Implementation complete and verified on Windows Release. Stopped for independent Atlas review. No staging, commits, pushes, resets or stashing performed.
