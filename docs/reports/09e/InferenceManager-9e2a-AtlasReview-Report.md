# 9e.2a independent review — 20 December 2026

Hold commit before UI integration. Windows main eb5d3f0. Agent ETA 15–25m, reported implementation 16:03–16:15 UTC (~12m), one fixture retry. Cumulative ~21h28m excluding independent work and unmeasured gap. Independent checks 16:42:06–16:42:44 UTC. Build and test commands ~9.2s, zero warnings/errors, 486 passed with zero failures/skips. No retries. Tracked diff and both new files checked for whitespace. Source hashes unchanged across tests. No UI run or Linux verification.

Synthetic temporary files only, removed after probes. Raw UTF-16 rejected cleanly. Valid protected snapshot round trip excluded synthetic credential and returned a fresh ordinary identity.

1. Malformed JSON { returned UnreadableOrCorrupt and blocked SaveAll with InvalidOperationException. ProfilesViewModel.Persist catches only IOException and UnauthorizedAccessException. Creation adds before persistence. Use a storage-specific IOException compatible with the existing rollback path and verify rollback. LoadDetailed and the independent guard both accepted [null] as valid and SaveAll replaced it with []. Share validation, reject null entries and distinguish actual absence from access failures. Preserve supported legacy profiles.
2. No confirmed import append operation or corresponding persistence regression. SaveAll is a whole-list replacement by design. Supplying only the candidate removed the synthetic protected baseline. Keep SaveAll semantics. Add a confirmed import operation reading current data, validating names and appending a fresh ordinary credential-free snapshot without applying it. Test cancellation, conflicts, protected baseline preservation and failure without mutation.
3. A synthetic 270000-character model path yielded a successful 271005-byte export rejected by AIM on reimport. Reject oversized UTF-8 output before writing, including authorised replacements.
4. Existing protected-destination tests target default user paths without overwrite. Use isolated injected protected paths and assert specific refusal even with overwrite authorised. Never exercise overwrite on real user files.

Next 9e.2a.1 Core storage correction before 9e.2b UI. No staging or publishing.
