# Atlas — Inference Manager (AIM)

19 December 2026 · Richard accepted Task 9c.1R and committed combined profile management and recovery on main at `33d13b4`. Independent Windows Release verification passed with 372 tests, zero failures or skips. AIGEN10 acceptance used build `20261219145910942Z` (pre-commit `ad3fcd7+dirty`).

Linux checks covered profile management and baseline safeguards, explicit Apply, overwrite and cancellation, section state, exact model selection after discovery, redacted text-only preview and two-way monitoring restoration. Baseline reapplied (98,304 tokens, 2000 ms, GPU temperature displayed). Inference stayed stopped. Running-server behaviour and live vision remain untested. See `InferenceManager-9c1R-LinuxAcceptance-Report.md` in Windows Downloads.

## Next step

**9c.2–9c.2e uncommitted. Linux acceptance pending.** Windows Release build clean, 399 passed, zero failures/skips. Independent same-index GPU swaps verified visibility and warning identity. Include untracked MonitoringSensorReliabilityTests.cs in review.

Richard transfers `publish/InferenceManager-linux-x64.zip` and follows InferenceManager-9c2e-LinuxPublish-Report.md in Downloads. Verify footer 20261219202121716Z (33d13b4+dirty). With inference stopped, retest the 9c.2b RTX 3070 fan warning failure across multiple samples, check global and individual flags and restore previous settings.

- Later review toolbar wrapping, clipped profile descriptions, stale status messages, first-open model discovery and the incompatible projector path shown while vision is off.

## Remaining roadmap

- Profile editing moved forward from 9d. Default profile startup remains undecided. Add comparison and audit profile coverage for backend identity/version, model, devices, loading options, context/KV/slots and vision. Add safe import/export and compatibility/resource checks. Keep overflow strict by default. Verify backend shift support and client coordination before optional middle truncation, rolling windows, compaction or recovery. Unified context is shared. Never silently drop instructions.
- Verify vision on/off with real inference. Preserve Linux filesystem discovery and Windows simulation. Extend editable discovery roots, manual selection, backend versions and adapters (Strata, LM Studio, Ollama), copyable model IDs/paths, aliases, readiness and selected versus served identity.
- Verify telemetry colours, resize, stopped history, startup slots and sensor reliability. Completed-request n_tokens is historical. Authenticated /slots returned data and /metrics returned 501. Validate semantics and overhead before polling or live 80/90/95% alerts. Never infer KV occupancy from token sums. Check completion counts after Minimal if reproducible. Separate generation and prompt rates. Preserve per-device sensor reliability controls. Benchmark standalone, Minimal, Performance and Standard externally under matched conditions. Near-zero optional overhead and Standard below 1% remain targets.
- Review credential storage/redaction, shutdown failures, disposal and thread safety. Keep source private initially. Plan separate public downloads, a short demo and preview README with verified installation, capabilities and limitations. Windows real inference remains unverified.

## Evidence and time

Windows Downloads holds AIM_Local_Project_Handover_2026-12-19.md (supersedes 18 December) and InferenceManager-ConfigurationProfileRecovery-Report.md. Handover estimate ≈14h28m includes setup and ~80m recovery. The recovery report gives ~85m (13:00–14:25 UTC), yielding a reconciled ≈14h34m through 9c.1R using ~35m for 9b. Carry this total once. Includes interrupted Task 7, excludes unknown 8c time, unmeasured 9c.1 interruption, documentation review and independent/manual checks.

9c.2 local implementation ~61m (16:05–17:06 UTC, ETA 8–15m), cumulative ~15h35m. Independent verification ~6s excluded. See InferenceManager-MonitoringSimplification-Report.md in Downloads.
9c.2a ~6m (17:17–17:23 UTC, ETA 3–5m), cumulative ~15h41m. Independent verification ~6s and compatibility probes excluded. See InferenceManager-MonitoringCorrection-Report.md in Downloads.
9c.2b reported ~37m (18:04–18:42 UTC, ETA 3–5m), cumulative ~16h18m excluding independent checks and packaging. See InferenceManager-MonitoringSerialization-Report.md in Downloads.
9c.2c 8m14s (18:57:35–19:05:49 UTC, ETA 3–5m), cumulative ~16h26m. Independent verification ~6s excluded. See InferenceManager-SensorReliability-Report.md in Downloads.
9c.2d dispatch to finish 51m07s including interruption (19:10:47–20:01:54 UTC). Resumed 6m19s, earlier active time unknown. Recorded implementation time at least ~16h32m excluding unknown portion and independent verification (~7s). See InferenceManager-CompleteSensorReliability-Report.md in Downloads.
9c.2e 7m33s (20:11:38–20:19:11 UTC), cumulative at least ~16h40m excluding independent checks and packaging. See InferenceManager-GpuIdentityCorrection-Report.md in Downloads.
