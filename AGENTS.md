# Atlas — Inference Manager (AIM)

Start with PROJECT_STATUS.md. Check the Git root, branch, HEAD, staged and unstaged diffs, and `git status --short --untracked-files=all`. Inspect relevant untracked files. Resume from the actual changes and preserve existing work.

- Richard approves milestones and commits through VS Insiders. Atlas handles architecture and review. Local LLMs normally generate code. Codex inspects, verifies and implements when asked.
- Preserve .NET 10, Avalonia MVVM and separation between Core and backend implementations.
- Start, stop or restart inference only by explicit manual action. Protect credentials, existing settings, profiles, models and backend installations.
- For deployments, verify embedded build IDs and compare SHA-256 hashes programmatically. Never prompt for manual checksum entry.
- Store sanitised implementation, review, publish and acceptance reports in `docs/reports/<milestone>/` relative to the Git root. Use the two-digit task number and phase letter where applicable (9e.2b → `09e`). Keep raw diagnostics and temporary material outside Git. Historical report instructions are archival.
- Update PROJECT_STATUS.md at accepted milestones and interruptions. Keep it short, recording remaining work and the next step without duplicating Git history or SPECIFICATION.md.

Richard calls the supervising assistant Atlas. Use SPECIFICATION.md for requirements, PROJECT_STATUS.md for current evidence and priorities, and DEPLOY-LINUX-X64.md for release gates. Historical opening prompts and proposed phases do not reset the checkpoint. Keep local-agent prompts focused on one verifiable increment. Review progress at 5 and 10 minutes. Before interrupting a stalled run, capture the diff, AIM state, context, rates and sanitised logs. Let productive work continue.

Continue in the local conversation while context remains reliable. Say whether to resume or start fresh when handing off. Use one writer at a time. Richard reviews private details before staging and approves releases.

Carry forward measured agent wall time once per interval. Mark estimates and gaps, exclude overlapping substeps and keep independent verification separate. Give every local-agent prompt the exact output path, e.g. `docs/reports/09e/InferenceManager-9e.2b-Implementation-Report.md`. Use distinct task and role filenames for Atlas reviews and acceptance. Write and verify the report there, including ETA, UTC start/end, retries, evidence and blockers. Exclude credentials, raw process arguments, private paths and host identifiers.

Keep inference logic out of UI. Linux, Hardware and LlamaCpp adapters implement platform-independent Core interfaces. Preserve Linux filesystem discovery, Windows simulation, shard filtering and identity-based projector matching. Verify the served model and CUDA/driver stack when relevant. Unified KV capacity is shared across slots.

Never disrupt inference serving an active agent. Report external processes without adopting or terminating them. Preserve model and projector names, configurable paths and installed versions. No silent downloads, upgrades or system changes.
