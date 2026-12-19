# Atlas — Inference Manager (AIM)

19 December 2026 · DEVBOY · G:\AI\InferenceManager · main at ad3fcd7 (profile foundation)

**9c.1R recovery complete. Linux runtime acceptance pending.** 9c management and recovery remain uncommitted together. At reconciliation, eight tracked implementation files were modified and five C# files were untracked (two dialogs, date converter and two test suites). AGENTS.md and this checkpoint are also untracked. Nothing staged. Include untracked work in review.

Earlier Linux checks confirmed profile creation, persistence, baseline creation, context restoration (98,304 → 65,536 → 98,304), rename, duplication, baseline controls and delete cancellation. Successful deletion was unconfirmed. 9c had 364 independently verified tests.

The Windows recovery report records a successful Release build and **372 passed, 0 failed, 0 skipped** (364 + 8). No interactive UI acceptance. Configuration now hosts the shared profile manager, explicit Apply, confirmed overwrite, Save as without applying, separate Save settings and six collapsible sections. Exact saved model paths are restored or retained with a warning. Monitoring changes refresh the controls.

## Next step

Independent Windows verification passed 19 December at 14:55 UTC. Release build clean, 372 passed, zero failed/skipped. Git diff check passed and candidate hashes stayed unchanged. See InferenceManager-9c1R-WindowsVerification-Report.md in Windows Downloads. Reuse this evidence for unchanged source.

Linux package verified at `publish/InferenceManager-linux-x64.zip` (build 20261219145910942Z, ad3fcd7 dirty). Next, Richard transfers this ZIP and follows InferenceManager-9c1R-LinuxPublish-Report.md in Windows Downloads for guarded installation. Check the footer without starting inference, then on AIGEN10:

- Resize and scroll. Verify fixed controls, expansion, values and validation across navigation.
- Use a disposable Save as snapshot. Selection must leave settings unchanged. Open Manage twice, check one prompt per action, independent rename, overwrite cancellation, protected baseline and deletion of a disposable copy.
- Apply after temporary unsaved changes. Check context, exact model, vision/projector state after model switches, redacted preview and monitoring-only refresh. Preserve live credentials. Only Save settings persists working settings. Restore prior values. Use safe fixtures for missing paths. No automatic inference actions.

Richard reviews and commits after acceptance. Record SHA, test totals and observed Linux results.

## Remaining roadmap

- Profile editing moved forward from 9d. Default profile startup remains undecided. Add comparison and audit profile coverage for backend identity/version, model, devices, loading options, context/KV/slots and vision. Add safe import/export and compatibility/resource checks. Keep overflow strict by default. Verify backend shift support and client coordination before optional middle truncation, rolling windows, compaction or recovery. Unified context is shared. Never silently drop instructions.
- Verify vision on/off with real inference. Preserve Linux filesystem discovery and Windows simulation. Extend editable discovery roots, manual selection, backend versions and adapters (Strata, LM Studio, Ollama), copyable model IDs/paths, aliases, readiness and selected versus served identity.
- Verify telemetry colours, resize, stopped history, startup slots and sensor reliability. Completed-request n_tokens is historical. Authenticated /slots returned data and /metrics returned 501. Validate semantics and overhead before polling or live 80/90/95% alerts. Never infer KV occupancy from token sums. Check completion counts after Minimal if reproducible. Separate generation and prompt rates. Preserve per-device sensor reliability controls. Benchmark standalone, Minimal, Performance and Standard externally under matched conditions. Near-zero optional overhead and Standard below 1% remain targets.
- Review credential storage/redaction, shutdown failures, disposal and thread safety. Keep source private initially. Plan separate public downloads, a short demo and preview README with verified installation, capabilities and limitations. Windows real inference remains unverified.

## Evidence and time

Windows Downloads holds AIM_Local_Project_Handover_2026-12-19.md (supersedes 18 December) and InferenceManager-ConfigurationProfileRecovery-Report.md. Handover estimate ≈14h28m includes setup and ~80m recovery. The recovery report gives ~85m (13:00–14:25 UTC), yielding a reconciled ≈14h34m through 9c.1R using ~35m for 9b. Carry this total once. Includes interrupted Task 7, excludes unknown 8c time, unmeasured 9c.1 interruption, documentation review and independent/manual checks.
