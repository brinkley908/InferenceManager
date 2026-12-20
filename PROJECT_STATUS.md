# Atlas — Inference Manager (AIM)

20 December 2026 · Richard committed Task 9d profile comparison on main at `0caa237`. Independent Windows candidate verification passed 425 tests with zero failures/skips. Linux build `20261220092357387Z` (def4041+dirty) showed both selectors, six groups, filtering, identical configurations and three expected differences including unsaved context and slot edits. Manual post-close preservation and restoration to 98,304 tokens / 4 slots remain unconfirmed.

## Next step

9d.2–9d.4 committed on main at `478b474`, including the 9f specification updates. Windows Release verification passed 436/436. Linux visual checks covered 9d.3 (current ZIP). The 9d.4 ambiguous GPU identity fixes were verified with synthetic inventories on Windows.

9e.1 and 9e.1a Core exchange and tests independently verified on Windows Release (469/469). Await combined commit by Richard including both untracked files. Next, 9e.2 import/export UI and safe storage. Bound reads and decode strict UTF-8 before import. A raw unpaired UTF-16 code unit passed directly in memory throws, while invalid JSON escapes are safely rejected. Never overwrite corrupt or unreadable profile storage after Load() returns an empty fallback.

## Remaining roadmap

- 9f — Inference controls. Replace free-text GPU selection with an LM Studio-style device list and add separate K and V cache quantisation dropdowns. See SPECIFICATION.md §16. Verify profile round trips and launch preview without starting inference.
- Later review toolbar wrapping, clipped profile descriptions, stale status messages, first-open model discovery and the incompatible projector path shown while vision is off.
- Profile editing moved forward from 9d. Default profile startup remains undecided. Audit profile coverage for backend identity/version, model, devices, loading options, context/KV/slots and vision. Add safe import/export and compatibility/resource checks. Keep overflow strict by default. Verify backend shift support and client coordination before optional middle truncation, rolling windows, compaction or recovery. Unified context is shared. Never silently drop instructions.
- Verify vision on/off with real inference. Preserve Linux filesystem discovery and Windows simulation. Extend editable discovery roots, manual selection, backend versions and adapters (Strata, LM Studio, Ollama), copyable model IDs/paths, aliases, readiness and selected versus served identity.
- Verify telemetry colours, resize, stopped history, and startup slots. Completed-request n_tokens is historical. Authenticated /slots returned data and /metrics returned 501. Validate semantics and overhead before polling or live 80/90/95% alerts. Never infer KV occupancy from token sums. Check completion counts after Minimal if reproducible. Separate generation and prompt rates. Preserve per-device sensor reliability controls. Benchmark standalone, Minimal, Performance and Standard externally under matched conditions. Near-zero optional overhead and Standard below 1% remain targets.
- Review credential storage/redaction, shutdown failures, disposal and thread safety. Keep source private initially. Plan separate public downloads, a short demo and preview README with verified installation, capabilities and limitations. Windows real inference remains unverified.

## Evidence and time

Windows Downloads holds InferenceManager-9d-LinuxAcceptance-Report.md, InferenceManager-9d1-LinuxPublish-Report.md and earlier milestone reports. Recorded implementation time at least ~17h56m (~16h40m through 9c.2e plus ~56m and ~20m). Excludes unmeasured gaps, independent checks, packaging and manual acceptance.

9d.2 reported ~58m wall time (09:55–10:53 UTC, ETA 8–12m), cumulative recorded wall time ~18h54m including this interval. Checkpoint delay unquantified. Independent checks excluded. See InferenceManager-ProfileComparisonPresentation-Report.md in Downloads.
9d.3 reported ~11m (11:00–11:11 UTC, ETA 3–5m), cumulative recorded wall time ~19h05m excluding independent checks. See InferenceManager-ComparisonGpuLabels-Report.md in Downloads.
9d.4 ~4m (11:22–11:26 UTC, ETA 3–5m), cumulative recorded wall time ~19h09m excluding independent verification (~9s) and synthetic probes. See InferenceManager-AmbiguousGpuIdentity-Report.md in Downloads.
9e.1 ~67m (11:43–12:50 UTC), cumulative reported wall time ~20h16m excluding independent checks. See InferenceManager-ProfileExchangeFoundation-Report.md in Downloads.
9e.1a estimated ~60m (14:54–15:54 UTC, ETA 5–10m), cumulative ~21h16m excluding independent checks. See InferenceManager-9e1a-AtlasReview-Report.md in Downloads.
