# Atlas — Inference Manager (AIM)

19 December 2026 · Richard accepted Task 9c.2 through 9c.2e, committed on main at `def4041`. Windows Release build clean, 399 passed, zero failures/skips. Linux acceptance package `20261219202121716Z` was built before commit from `33d13b4+dirty`.

Linux checks confirmed switch visibility, profile restoration, persistent RTX 3070 fan warning, global and individual GPU flags, CPU and system memory indicators. Same-index device swaps verified synthetically. Older 9c.1R readers treat omitted metric state as Displayed. Current readers inherit the global preference.

## Next step

Task 9d.1 profile comparison uncommitted (four new files). Independent Windows Release verification passed 425/425, zero warnings/errors. Source inspection confirms both selectors, column positions and dialog ownership. Malformed preference probes and global default equivalence passed. 20 December Linux package verified at `publish/InferenceManager-linux-x64.zip` (20261220092357387Z, def4041+dirty). Next, Richard transfers the ZIP and follows InferenceManager-9d1-LinuxPublish-Report.md in Downloads. Test selectors, unsaved comparison, filtering, resizing and repeat opening without mutation.

Remaining UI ambiguity: live and saved sources can both display “Current settings (live)” despite correct indices. Recommend prefixing saved labels with “Profile: ” and asserting distinct rendered labels. Review during Linux acceptance.

## Remaining roadmap

- Later review toolbar wrapping, clipped profile descriptions, stale status messages, first-open model discovery and the incompatible projector path shown while vision is off.
- Profile editing moved forward from 9d. Default profile startup remains undecided. Add comparison and audit profile coverage for backend identity/version, model, devices, loading options, context/KV/slots and vision. Add safe import/export and compatibility/resource checks. Keep overflow strict by default. Verify backend shift support and client coordination before optional middle truncation, rolling windows, compaction or recovery. Unified context is shared. Never silently drop instructions.
- Verify vision on/off with real inference. Preserve Linux filesystem discovery and Windows simulation. Extend editable discovery roots, manual selection, backend versions and adapters (Strata, LM Studio, Ollama), copyable model IDs/paths, aliases, readiness and selected versus served identity.
- Verify telemetry colours, resize, stopped history, and startup slots. Completed-request n_tokens is historical. Authenticated /slots returned data and /metrics returned 501. Validate semantics and overhead before polling or live 80/90/95% alerts. Never infer KV occupancy from token sums. Check completion counts after Minimal if reproducible. Separate generation and prompt rates. Preserve per-device sensor reliability controls. Benchmark standalone, Minimal, Performance and Standard externally under matched conditions. Near-zero optional overhead and Standard below 1% remain targets.
- Review credential storage/redaction, shutdown failures, disposal and thread safety. Keep source private initially. Plan separate public downloads, a short demo and preview README with verified installation, capabilities and limitations. Windows real inference remains unverified.

## Evidence and time

Windows Downloads holds InferenceManager-9c2-LinuxAcceptance-Report.md, InferenceManager-9c2e-LinuxPublish-Report.md, InferenceManager-9c1R-LinuxAcceptance-Report.md and AIM_Local_Project_Handover_2026-12-19.md. Recorded implementation time at least ~16h40m (~14h34m through 9c.1R plus ~2h06m monitoring). Count 9c.2d resumed time once. Exclude unmeasured work before interruption, independent checks, packaging and manual acceptance.

9d reported ~56m (20:34–21:30 UTC, estimate 10–15m). Cumulative recorded implementation time at least ~17h36m excluding independent verification (~9s). See InferenceManager-ProfileComparison-Report.md in Downloads.
9d.1 reported ~20m (22:05–22:25 UTC), cumulative recorded implementation at least ~17h56m. Independent verification ~9s excluded. See InferenceManager-ProfileComparisonCorrection-Report.md in Downloads. Independent VSTest summary confirms zero skipped despite report typo.
