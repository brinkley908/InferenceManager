# Atlas independent review — 9e.2a.1, 20 December 2026

Hold commit. Windows main eb5d3f0. Agent ETA 10–15m, reported 16:58:02–17:18:24 UTC (~20m22s), one compile retry. Cumulative ~21h48m excluding independent checks. Independent verification 17:20:07–17:20:35 UTC including build/test ~8.8s, no retries. Release clean, 497 passed, 0 failed/skipped. Source hashes unchanged across run. Tracked and new files checked for whitespace. No UI or Linux execution.

Synthetic isolated store. [null] rejected, save exception matches IOException, damaged file preserved. Cancellation reported, ordinary confirmed append preserved existing protected identity. Oversized export refused and existing bytes preserved.

Blocker in ConfigurationProfileOperations.PersistImportedProfile. Start with [] and valid trial candidate. In confirmation callback save a protected Verified baseline using the same store and return true. Import reports success, storage contains only trial. The initial list is stale and SaveAll only checks readability. After explicit acceptance, reload and validate the latest store, check conflicts again, append to that list or refuse safely. Exercise baseline addition and same-name addition during confirmation, preserving all changes. No need to change SaveAll replacement semantics or add multi-process locking for this reproduction.

Direct caller with a named ConfigurationProfile and null Snapshot also reported success and saved a useless profile. Reject before writing. Normal validated file imports already have snapshots. Duplicate name error passes through the supplied name despite the persistence result documentation. Use a fixed conflict message for this result without changing general rename behavior.

Next 9e.2a.2 Core and tests only. Temporary probe files removed. No real user storage accessed.
