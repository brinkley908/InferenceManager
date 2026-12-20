# InferenceManager — Task 9e.2a.1 Profile Persistence Safety Corrections

## Summary

All four Atlas review findings were corrected in Core, with regression tests
added and one existing test updated. Working tree is uncommitted as required;
all Task 9e.2a work and the pre-existing PROJECT_STATUS.md modification are
preserved. Stopped for independent Atlas review. Task 9e.2b not started.

## Timing

- Estimated: 10–15 minutes.
- Actual start (UTC): 2026-12-20T16:58:02Z.
- Actual finish (UTC): 2026-12-20T17:18:24Z (report written).
- Actual elapsed: ~20 minutes (slightly above estimate; driven by one build
  retry and careful test authoring).

## Root causes and corrections

### Correction 1 — Corrupt profile storage ([null] accepted as Valid)

Root cause: `ConfigurationProfileStore.LoadDetailed` only checked that JSON
deserialization succeeded; a list containing null entries was classified Valid
and `SaveAll` then overwrote the damaged file.

Correction: single private `ReadStoredProfiles()` validation is now shared by
`LoadDetailed` and the `SaveAll` save guard. It rejects profile lists containing
null entries (structurally unusable data) as `UnreadableOrCorrupt`, and
distinguishes genuinely missing storage (`FileNotFoundException` /
`DirectoryNotFoundException` → `Missing`) from inaccessible or corrupt storage
(`JsonException` / `IOException` / `UnauthorizedAccessException` →
`UnreadableOrCorrupt`). Nothing silently repairs or overwrites damaged storage;
the classic `Load()` startup fallback behaviour is unchanged.

### Correction 2 — UI exception compatibility

Root cause: `SaveAll` threw `InvalidOperationException`, which
`ProfilesViewModel.Persist` (catches only `IOException` and
`UnauthorizedAccessException`) would not handle, so the UI error path and
rollback would not engage.

Correction: new `ProfileStorageException : IOException` in Core; the corrupt
storage save guard throws it. It is compatible with the existing UI filter and
rollback mechanism with zero UI changes. No exceptions are broadly swallowed;
only the two expected exception types are caught, exactly as before.

### Correction 3 — Confirmed import persistence

Correction: new `ConfigurationProfileOperations.PersistImportedProfile(
imported, store, confirmPersistence)` returning
`ProfileImportPersistenceResult` (Success / Cancelled / Errors). Behaviour:

- Re-reads current storage via `LoadDetailed` before importing.
- Refuses unreadable or corrupt storage (controlled failure, no writes).
- Validates the proposed name via `EnsureImportedProfileNameIsAcceptable`
  (non-empty, reserved baseline name rejected, case-insensitive duplicates
  rejected) before any confirmation prompt.
- Requires the confirmation delegate to return true; null or false produces a
  `Cancelled` result and zero writes.
- Appends the imported profile as a fresh ordinary profile (new identity from
  the model's default initializer, `IsProtectedBaseline = false`) with an
  independent, credential-free snapshot; existing profiles, identities and the
  protected baseline are preserved; `SaveAll`'s whole-list replacement contract
  is unchanged; imported settings are never applied.

### Correction 4 — Export size consistency

Root cause: `ExportProfileToFile` never enforced `MaximumDocumentBytes`, so a
271005-byte export could be written and then refused on reimport.

Correction: the export now UTF-8 encodes the document and checks
`documentBytes.Length > MaximumDocumentBytes` before creating or replacing any
file. An oversized export returns a controlled failure, leaves an existing
destination byte-for-byte unchanged and creates no temporary output. Exported
documents are now always importable by construction.

### Additional test safety

`ExportProfileToFile` gained an optional `additionalProtectedDestinations`
parameter so protected-destination tests can exercise explicit overwrite
authorisation against isolated synthetic paths. No test ever attempts an
authorised overwrite of real user application-data files (the real-path
protected-destination test only checks refusal before any write).

## Files changed (uncommitted, as required)

- InferenceManager.Core/Profiles/ConfigurationProfileStore.cs (modified)
- InferenceManager.Core/Profiles/ConfigurationProfileOperations.cs (modified)
- InferenceManager.Core/Profiles/ConfigurationProfileExchange.cs (modified, 9e.2a)
- InferenceManager.Core/Profiles/ConfigurationProfileExchange.Files.cs (new, 9e.2a)
- InferenceManager.Tests/ConfigurationProfileExchangeFileTests.cs (new/extended)

PROJECT_STATUS.md: pre-existing modification preserved, untouched by this task.

## Regression coverage (new/updated in 9e.2a.1)

- NullProfileEntriesMakeStorageUnusableAndSaveAllPreservesTheDamagedFile
- CorruptStorageSaveFailureMatchesTheExistingUiExceptionContract
- LoadDetailedDistinguishesInaccessibleStorageFromGenuinelyMissingStorage
- PersistImportedProfileAppendsToMissingStorageWithFreshOrdinaryIdentity
- PersistImportedProfilePreservesEveryExistingProfileAndTheProtectedBaseline
- PersistImportedProfileWritesNothingOnCancellation
- PersistImportedProfileRejectsDuplicateAndReservedNamesWithoutWriting
- PersistImportedProfileRefusesCorruptStorageAndPreservesIt
- PersistImportedProfileStripsCredentialsAndKeepsAnIndependentSnapshot
- ExportToFileRejectsOversizedDocumentsBeforeTouchingAnyFile
- ExportToFileProtectsInjectedSyntheticDestinationsEvenWhenOverwriteIsAuthorised
- Updated: SaveAllRefusesToOverwriteCorruptStorageAndLeavesItUntouched now
  expects `ProfileStorageException` (strictly stronger than the previous
  `InvalidOperationException` expectation; no coverage weakened or removed).

## Verification results

- `git diff --check HEAD`: clean (no whitespace errors).
- `dotnet build .\InferenceManager.slnx -c Release`: succeeded, 0 warnings, 0 errors.
- `dotnet test .\InferenceManager.slnx -c Release --no-build`:
  **Passed — 497 total, 497 passed, 0 failed, 0 skipped** (baseline 486 + 11 new).

## Retries

- One build failure between attempts: CS0102 duplicate member (`Cancelled`
  property vs factory method in `ProfileImportPersistenceResult`); fixed by
  renaming the factory to `CancelledOutcome()`. Build then succeeded with 0
  warnings/0 errors. No test retries were needed.

## Limitations

- No UI integration yet (by design): import/export file pickers, confirmation
  dialogs and status display remain for Task 9e.2b.
- `ProfileImportPersistenceResult.Errors` is a read-only list of controlled
  messages; richer error codes can be added in 9e.2b if the UI needs them.
- Protected-destination default checks use the current user's application-data
  paths for comparison only; nothing there is read or written by these tests.

## Remaining UI integration requirements (Task 9e.2b)

1. Import flow: call `ImportProfileFromFile`, show controlled errors, then call
   `PersistImportedProfile` behind an explicit user confirmation dialog
   (confirmation delegate maps user accept/decline to true/false).
2. Export flow: call `ExportProfileToFile` with explicit overwrite
   authorisation sourced from the UI; surface controlled errors.
3. Show `ProfileStoreLoadStatus.UnreadableOrCorrupt` recovery guidance in the
   profiles page without ever auto-repairing storage.
4. Keep `ProfilesViewModel.Persist`'s existing IOException handling as-is — the
   corrupt-storage refusal now flows through it correctly.
