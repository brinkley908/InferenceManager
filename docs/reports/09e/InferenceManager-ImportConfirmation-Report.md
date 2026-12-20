# InferenceManager — Task 9e.2a.2 Import Confirmation and Data Preservation

## Summary

All three Atlas findings were corrected within the restricted scope
(`ConfigurationProfileOperations.cs` and
`ConfigurationProfileExchangeFileTests.cs` only — no other production file
required modification). Working tree is uncommitted as required; all previous
uncommitted work and the pre-existing PROJECT_STATUS.md modification are
preserved. Stopped for independent Atlas review. Task 9e.2b not started.

## Timing

- Estimated: 5–10 minutes.
- Actual start (UTC): 2026-12-20T17:25:35Z.
- Actual finish (UTC): 2026-12-20T17:29:17Z (test run completed; report
  written immediately after).
- Actual elapsed: ~4 minutes (within estimate).

## Corrections

### Correction 1 — Stale profile storage during confirmation (data loss)

Root cause: `PersistImportedProfile` read storage before the confirmation
callback and later saved that stale list, so any profile saved during
confirmation (e.g. a protected baseline) was silently dropped by the
subsequent `SaveAll`.

Correction: after the confirmation delegate authorises persistence, the
method now re-reads storage (`LoadDetailed`), refuses unreadable/corrupt
storage (preserving the damaged file byte-for-byte), revalidates the name
against the latest contents, and appends to the latest list. Profiles added
during confirmation are preserved; a conflicting name introduced during
confirmation refuses the import safely with no import write. A pre-confirmation
validation was kept for early refusal. No locking or new infrastructure was
introduced; the `SaveAll` whole-list replacement contract is unchanged.

### Correction 2 — Missing imported snapshot

Correction: `PersistImportedProfile` now rejects an imported profile whose
`Snapshot` is null with a fixed controlled failure, before any storage read or
write and before any confirmation prompt. No unusable profile can be
persisted; existing storage is untouched.

### Correction 3 — Sanitised conflict messages

Root cause: the duplicate-name `ArgumentException` message (containing the
imported profile name) was passed straight through to the persistence result.

Correction: both duplicate/reserved-name refusal paths now return a fixed
descriptive message ("The imported profile name is reserved or duplicates an
existing profile; the import was refused and storage is unchanged."). Imported
names, JSON and credential values are never echoed. The general
`EnsureNameIsUnique`/`RenameProfile` behaviour is unchanged — only the import
path sanitises.

## Files changed (uncommitted, as required)

- InferenceManager.Core/Profiles/ConfigurationProfileOperations.cs (modified —
  `PersistImportedProfile` rewrite plus two fixed-message constants)
- InferenceManager.Tests/ConfigurationProfileExchangeFileTests.cs (extended —
  6 new tests)

No other production file required modification, so scope was not expanded.
PROJECT_STATUS.md's pre-existing modification is preserved untouched.

## New regression tests (6)

1. PersistImportedProfilePreservesAProtectedBaselineAddedDuringConfirmation
2. PersistImportedProfilePreservesAnOrdinaryProfileAddedDuringConfirmation
3. PersistImportedProfileRefusesADuplicateNameIntroducedDuringConfirmation
   (duplicate appears only during confirmation; existing file preserved, no
   import write)
4. PersistImportedProfileRefusesStorageCorruptedDuringConfirmation
   (`[null]` written during confirmation; damaged file preserved
   byte-for-byte)
5. PersistImportedProfileRejectsANullSnapshotWithoutAnyWrite (no confirmation
   prompt, no file created)
6. PersistImportedProfileDuplicateNameErrorsDoNotEchoImportedContent (fixed
   message contains no imported name, no document fragment, no credential)

All existing meaningful tests retained (one 9e.2a.1 test's reserved-name case
now fails earlier via the snapshot guard, but its assertions still hold and no
coverage was removed or weakened).

## Verification results

- `git diff --check HEAD`: clean.
- `dotnet build .\InferenceManager.slnx -c Release`: succeeded, **0 warnings,
  0 errors** (no retries needed).
- `dotnet test .\InferenceManager.slnx -c Release --no-build`:
  **503 total / 503 passed / 0 failed / 0 skipped** (baseline 497 + 6 new).

## Retries

- One test-authoring correction before the first build: the duplicate-name
  test originally introduced the conflicting name in a way the pre-confirmation
  check would have caught before confirmation ran; the scenario was adjusted so
  the duplicate genuinely appears only during confirmation. No build or test
  failures occurred.

## Limitations

- No UI integration yet (by design): the confirmation dialog, file pickers and
  status display remain for Task 9e.2b.
- The re-read-after-confirmation closes the reported race window but, per the
  task requirements, introduces no locking; concurrent writers outside the
  confirmation callback remain the caller's concern, bounded by the existing
  `SaveAll` contract and the corrupt-storage guards.
- Conflict messages are fixed strings without error codes; structured codes
  can be added in 9e.2b if the UI needs them.

## Remaining UI integration requirements (Task 9e.2b)

1. Import flow: `ImportProfileFromFile` → controlled error display →
   `PersistImportedProfile` behind an explicit confirmation dialog
   (accept/decline → true/false delegate).
2. Export flow: `ExportProfileToFile` with explicit overwrite authorisation.
3. Surface `ProfileStoreLoadStatus.UnreadableOrCorrupt` recovery guidance
   without auto-repair.
4. Keep `ProfilesViewModel.Persist`'s IOException handling as-is; the
   corrupt-storage refusal already flows through it via
   `ProfileStorageException`.
