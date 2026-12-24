# Atlas — Inference Manager (AIM)

20 December 2026 · Richard committed Task 9d profile comparison on main at `0caa237`. Independent Windows candidate verification passed 425 tests with zero failures/skips. Linux build `20261220092357387Z` (def4041+dirty) showed both selectors, six groups, filtering, identical configurations and three expected differences including unsaved context and slot edits. Manual post-close preservation and restoration to 98,304 tokens / 4 slots remain unconfirmed.

## Next step

9d.2–9d.4 committed on main at `478b474`, including the 9f specification updates. Windows Release verification passed 436/436. Linux visual checks covered 9d.3. The 9d.4 ambiguous GPU identity fixes were verified with synthetic inventories on Windows.

Richard committed 9e.2b through 9e.2b.6 on main at `9ee97e8`. [Windows Release review](docs/reports/09e/InferenceManager-9e.2b.6-AtlasReview-Report.md) passed 558/558. [Linux acceptance](docs/reports/09e/InferenceManager-9e.2b.6-LinuxAcceptance-Report.md) passed on candidate `20261221204806985Z` (`790a3b5+dirty`).

Richard committed [9f.3 through 9f.3b](docs/reports/09f/InferenceManager-9f.3b-AtlasReview-Report.md) on main at `8caac41` after independent Release verification (627/627) and synthetic metadata checks. See [9f.1 Linux evidence](docs/reports/09f/InferenceManager-9f.1-AtlasReview-Report.md) for defaults and CPU topology.

Richard prioritised Logs and Diagnostics (SPECIFICATION.md §15, Logs and diagnostics). Next is 9g.1 private rotating log storage and redaction. Preserve the uncommitted 9f.4/4a work on `8caac41` and keep the current Linux session undisturbed. [9f.4a review](docs/reports/09f/InferenceManager-9f.4a-AtlasReview-Report.md) passed 654/654.

## Remaining roadmap

- 9g.2 searchable history, filters, copy and export. 9g.3 backend startup summary and effective Auto display. 9g.4 Linux acceptance.
- [9f.5 Linux acceptance](docs/reports/09f/InferenceManager-9f.5-LinuxPublish-Report.md) remains open. Richard showed both Auto controls, model loaded, 8 generation threads and 4 slots. GPU offload count unconfirmed. Verify footer, slow dragging, keyboard steps, above-range edits and preview, resets, persistence and profile reload before commit. Defer GPU selection and K/V dropdowns.
- Later review toolbar wrapping, clipped profile descriptions, stale status messages, first-open model discovery and the incompatible projector path shown while vision is off.
- Profile editing moved forward from 9d. Default profile startup remains undecided. Audit profile coverage for backend identity/version, model, devices, loading options, context/KV/slots and vision. Add safe import/export and compatibility/resource checks. Keep overflow strict by default. Verify backend shift support and client coordination before optional middle truncation, rolling windows, compaction or recovery. Unified context is shared. Never silently drop instructions.
- Verify vision on/off with real inference. Preserve Linux filesystem discovery and Windows simulation. Extend editable discovery roots, manual selection, backend versions and adapters (Strata, LM Studio, Ollama), copyable model IDs/paths, aliases, readiness and selected versus served identity.
- Verify telemetry colours, resize, stopped history, and startup slots. Completed-request n_tokens is historical. Authenticated /slots returned data and /metrics returned 501. Validate semantics and overhead before polling or live 80/90/95% alerts. Never infer KV occupancy from token sums. Check completion counts after Minimal if reproducible. Separate generation and prompt rates. Preserve per-device sensor reliability controls. Benchmark standalone, Minimal, Performance and Standard externally under matched conditions. Near-zero optional overhead and Standard below 1% remain targets.
- Review credential storage/redaction, shutdown failures, disposal and thread safety. Keep source private initially. Plan separate public downloads, a short demo and preview README with verified installation, capabilities and limitations. Windows real inference remains unverified.

## Evidence and time

See [milestone reports](docs/reports/), including [9d Linux acceptance](docs/reports/09d/InferenceManager-9d-LinuxAcceptance-Report.md) and [9d.1 packaging](docs/reports/09d/InferenceManager-9d1-LinuxPublish-Report.md). Recorded implementation time at least ~17h56m (~16h40m through 9c.2e plus ~56m and ~20m). Excludes unmeasured gaps, independent checks, packaging and manual acceptance.

9d.2 reported ~58m wall time (09:55–10:53 UTC, ETA 8–12m), cumulative recorded wall time ~18h54m including this interval. Checkpoint delay unquantified. Independent checks excluded. See [report](docs/reports/09d/InferenceManager-ProfileComparisonPresentation-Report.md).
9d.3 reported ~11m (11:00–11:11 UTC, ETA 3–5m), cumulative recorded wall time ~19h05m excluding independent checks. See [report](docs/reports/09d/InferenceManager-ComparisonGpuLabels-Report.md).
9d.4 ~4m (11:22–11:26 UTC, ETA 3–5m), cumulative recorded wall time ~19h09m excluding independent verification (~9s) and synthetic probes. See [report](docs/reports/09d/InferenceManager-AmbiguousGpuIdentity-Report.md).
9e.1 ~67m (11:43–12:50 UTC), cumulative reported wall time ~20h16m excluding independent checks. See [report](docs/reports/09e/InferenceManager-ProfileExchangeFoundation-Report.md).
9e.1a estimated ~60m (14:54–15:54 UTC, ETA 5–10m), cumulative ~21h16m excluding independent checks. See [report](docs/reports/09e/InferenceManager-9e1a-AtlasReview-Report.md).
9e.2a reported ~12m implementation (16:03–16:15 UTC, ETA 15–25m). Cumulative ~21h28m excluding independent verification and unmeasured gaps.
9e.2a.1 reported ~20m22s (16:58:02–17:18:24 UTC, ETA 10–15m), cumulative ~21h48m excluding independent checks.
9e.2a.2 reported ~4m (17:25:35–17:29:17 UTC, ETA 5–10m), cumulative ~21h52m excluding independent checks.
9e.2b reported ~74m (17:36–18:50 UTC, ETA 20–30m), cumulative ~23h06m excluding independent checks and unmeasured gaps.
9e.2b.1 (21 Dec, ETA 10–15m) ~15:40–17:25 UTC, ~105m elapsed including an estimated ~75m interruption. Cumulative ~24h51m elapsed or ~23h36m excluding that gap. Independent checks excluded.
9e.2b.2 (21 Dec, ETA 3–5m) ~17:29–17:39 UTC, ~10m. Cumulative ~23h46m excluding the earlier estimated interruption, ~25h01m including it. Independent checks excluded.
9e.2b.3 (21 Dec, ETA 10–15m) ~18:06–19:00 UTC, ~54m. Cumulative ~24h40m excluding earlier interruption, ~25h55m including it. Independent checks excluded.
9e.2b.4 (21 Dec, ETA 15–25m) estimated ~8m39s from ~19:08 to report timestamp 19:16:39 UTC. Supersedes erroneous 19:35 finish.
9e.2b.5 (21 Dec, ETA 10–15m) 19:22:36–20:09:13 UTC, 46m37s. Cumulative ~25h35m excluding the earlier interruption, ~26h50m including it. Independent checks excluded.
9e.2b.6 (21 Dec, ETA 10–15m) reported 20:24:33–20:37:50 UTC including final checks, 13m17s. Cumulative ~25h48m excluding the earlier interruption, ~27h03m including it. Independent checks excluded.
9f.1 inventory (21 Dec, ETA 5–10m) reported 21:19:00–21:36:17 UTC, 17m17s. Cumulative ~26h05m excluding the earlier interruption, ~27h20m including it. Later unmeasured gap and independent review excluded.
9f.2 (21 Dec, ETA 30–45m) reported 22:29:11–23:16:09 UTC, 46m58s. Cumulative ~26h52m excluding the earlier interruption, ~28h07m including it. Independent checks excluded.
9f.3 (21–22 Dec, agent ETA 25–40m) reported 23:39:51–00:13:59 UTC, 34m08s. Cumulative ~27h26m excluding the earlier interruption, ~28h41m including it. Independent checks excluded.
9f.3a (22 Dec, agent ETA 20–30m) reported 00:37:33–00:41:15 UTC, 3m42s. Cumulative ~27h30m excluding the earlier interruption, ~28h45m including it. Independent checks excluded.
9f.3b (22 Dec, agent ETA 25–40m) ~09:09–09:13:20 UTC, ~4m20s to test completion. Cumulative ~27h34m excluding the earlier interruption, ~28h49m including it. Unmeasured report time and independent checks excluded.
9f.4 (22 Dec, agent ETA 60–90m) ~09:35–11:07 UTC, ~92m to verification. Cumulative ~29h06m excluding the earlier interruption, ~30h21m including it. Independent checks excluded.
9f.4a (22 Dec, agent ETA 35–50m) [reported](docs/reports/09f/InferenceManager-9f.4a-Implementation-Report.md) ~11:13–12:10 UTC, ~57m to verification. Cumulative ~30h03m excluding the earlier interruption, ~31h18m including it. Independent checks excluded.
