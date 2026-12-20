# InferenceManager — Live Context Occupancy Investigation Report

**Question investigated:** Can Atlas — Inference Manager obtain reliable, *actual in-flight* context occupancy from the current inference backend (llama.cpp), given that the existing occupancy card intentionally shows historical occupancy from the last completed request against verified context capacity?

**Answer (short):** No reliable live per-slot context occupancy is available from the log stream the app already captures. The only authoritative context-token measurement in the observed llama.cpp output is `stop processing: n_tokens = N`, which is emitted **only when a request finishes** — it is inherently historical. Live in-flight signals exist (prompt-processing cumulative tokens, `n_gen`, activity flags) but they are per-request counters, not per-slot KV/context occupancy, and cannot be composed into a trustworthy live occupancy figure without assumptions the backend does not guarantee. The current display is therefore correct as-is; any live-occupancy increment must first be grounded in runtime evidence Richard collects on the Linux deployment (notably whether the deployed llama.cpp build exposes `/slots` or `/metrics` with KV-cache gauges).

---

## 1. Git checkpoint and working-tree status

| Item | Value |
|---|---|
| Start timestamp | 2026-12-18T14:15:04 UTC |
| Latest commit at start | `ccaefb57b5539b825a7999f1f5c8b90d6d6f3d5e` — "Correct inference lifecycle counter independence and server instance resets" (Fri Dec 18 13:13:04 2026 +0000) — Tasks 7/7a committed |
| Working tree at start | Clean (`git status --porcelain` empty) |
| Working tree at finish | Clean (no files modified, created or deleted in the repository) |
| Expected test baseline | 324 passing tests (not re-run; see §9) |

No production, test or configuration files were modified. No server restart, network request, polling, commit or push was performed.

## 2. Measurement taxonomy — what each signal actually is

All seven measurement classes, with exact source evidence. These are **not interchangeable**:

| # | Measurement | Available? | Source of truth (file → symbol) | Representative log field |
|---|---|---|---|---|
| 1 | **Actual live occupied context tokens per slot** | **NO — unavailable** | No observation type, parser pattern or snapshot field exists for it. `InferenceTelemetryModels.cs` → `SlotInferenceTelemetry` has `ContextTokensOccupied` documented as "after the most recent completed request". | — (no live KV-size line in captured output) |
| 2 | **Prompt token totals (completed request)** | Yes, historical | `LlamaCppTelemetryParser.cs` → `PromptEvalCompletedObservation.Tokens`; stored in `LlamaCppTelemetrySource.cs` `_lastRequestPromptTokens` / `SlotState.LastRequestPromptTokens` | `prompt eval time = 6501.82 ms / 3482 tokens …` |
| 3 | **Prompt processing progress (in-flight)** | Partially — cumulative tokens + rate + elapsed seconds; the `progress` fraction is matched by the regex but **not captured** (the pattern has only 3 groups: n_tokens, t, tokens/s) | `LlamaCppTelemetryParser.cs` → `PromptProcessingPattern`, `PromptProcessingLiveObservation`; consumed in `LlamaCppTelemetrySource.cs` `NoteLivePromptSample` | `prompt processing, n_tokens = 3478, progress = 1.00, t = 6.41 s / 542.26 tokens per second` |
| 4 | **Generated token counts (in-flight cumulative)** | Yes, per current request only | `LlamaCppTelemetryParser.cs` → `GenerationProgressLiveObservation.GeneratedTokens` (`n_gen = N`) | `n_gen = 150, tg = 49.56 t/s, tg_3s = 49.89 t/s` |
| 5 | **Configured context capacity** | Yes, verified once at start-up | `LlamaCppTelemetryParser.cs` → `SlotsConfiguredObservation.PerSlotContextTokens` (`n_ctx_slot`); retained even in Minimal mode via `LlamaCppTelemetrySource.ProcessSuspendedLine` → `ParseSlotsConfiguration` | `initializing, n_slots = 4, n_ctx_slot = 98304, kv_unified = 'true'` |
| 6 | **Historical completed-request occupancy** | Yes — this is the *only* occupancy measurement | `LlamaCppTelemetryParser.cs` → `RequestStoppedObservation.ContextTokens` (`n_tokens` on the stop line); stored in `LlamaCppTelemetrySource.cs` `_lastContextTokensOccupied` (line 516) and `SlotState.ContextTokensOccupied` (line 819), surfaced as `InferenceTelemetrySnapshot.LastContextTokensOccupied` (line 908) | `stop processing: n_tokens = 57360, truncated = 0` / `slot release: id 0 \| task 2196 \| stop processing: …` |
| 7 | **Physical KV cache utilisation** | **NO — structurally unavailable** | `InferenceTelemetrySnapshot.KvCacheUtilizationPercent` is hard-coded `null` in `LlamaCppTelemetrySource.BuildSnapshotLocked` (line 896); the model's XML doc states the observed backend output does not expose it and it is never derived from token occupancy | — |

Important semantic distinction the code already enforces: `stop processing: n_tokens` is the slot's context (KV) token count **at request completion** (item 6), whereas the prompt-processing line's `n_tokens` is the cumulative tokens processed for the *current prompt evaluation* (item 3). They are different populations; conflating them would misreport occupancy.

## 3. Is reliable live occupancy exposed by the backend?

**From the log stream the app consumes: no.**

- llama.cpp's server emits per-slot context token counts (`stop processing: n_tokens = N`) **only in the slot-release line**, i.e. when a request finishes. During idle, prompt processing or generation there is no per-slot KV/context size line in the captured output (see the parser's documented fixture set in `LlamaCppTelemetryParser.cs`, which mirrors the real logs and contains no such line).
- Live in-flight signals are per-*request* counters, not per-*slot* occupancy:
  - `prompt processing, n_tokens = N …` — cumulative prompt tokens of the current prompt eval; appears only while a prompt is being processed (and typically only for prompts of meaningful length), and can reset between phases.
  - `n_gen = N` — cumulative generated tokens of the current request; excludes prompt tokens and any LCP-retained cache.
  - `processing task, is_child = 0` — activity flag only (`InferenceActivityMonitor` uses it for phase state: ProcessingPrompt / Generating).
- A composed estimate ("last stop-time n_tokens for that slot + live prompt tokens + live generated tokens") is **not reliable**: context shifting/truncation silently changes counts, parallel slots each have independent KV, LCP cache reuse (`f_keep`) alters the baseline, `kv_unified` mode shares cache across slots, some completion lines omit slot attribution (the app already tolerates this via the slot −1 "unattributed" bucket in `ResolveSlotKey`), and the prompt-processing line is not guaranteed per request. Presenting such an estimate as live occupancy would violate the project's no-fabricated-measurements rule.

**Via an HTTP read-only endpoint: unverified — this is the one plausible route to real live data.**

- The app makes exactly one HTTP call: the `/health` readiness probe (`InferenceManager.Core\ServerReadiness.cs` → `HttpServerReadinessProbe`, 2 s timeout). There is no existing client, polling loop or model of `/slots` or `/metrics`.
- Upstream llama.cpp server builds have in recent versions exposed `GET /slots` (per-slot state) and Prometheus `GET /metrics`; **whether the deployed build has them, and whether they contain a reliable per-slot KV/context size, has not been verified here** (network requests were out of scope for this investigation). This must be settled by the Linux runtime evidence in §8 before any live-occupancy feature is designed.

Scenario walkthrough (log-derived behaviour):

| Scenario | What the app sees | Live occupancy? |
|---|---|---|
| Idle | Activity monitor reports idle; occupancy shows last completed value | N/A (nothing in flight) |
| Prompt processing | `prompt processing` lines → live prompt rate; occupancy value unchanged (historical) | No |
| Generation | `n_gen`/`tg` lines → live generation rate; occupancy unchanged | No |
| Concurrent slots | Per-slot tracking is bounded and independent (`SlotState`, `MaxTrackedSlots = 64`); occupancy is last-completed per the global `_lastContextTokensOccupied` plus per-slot `ContextTokensOccupied` | No |
| Context shift / truncation | Surfaced only after completion via `truncated = 1` on the stop line | No |
| Request completion | `stop processing: n_tokens = N` updates the historical occupancy | Becomes historical |

## 4. Provenance verification: Dashboard vs Monitoring

**Dashboard `Snapshot.ContextTokensUsed`** ([InferenceManager.UI\ViewModels\DashboardViewModel.cs](vscopilot://file?path=./InferenceManager.UI/ViewModels/DashboardViewModel.cs&line=384)):

- `ServerStatusSnapshot` is created only as `ServerStatusSnapshot.Empty` and mutated only via `Snapshot = Snapshot with { State = state }` (DashboardViewModel.cs:560). **Nothing anywhere in the codebase assigns `ContextTokensUsed` or `ContextTokensCapacity`** (repository-wide grep: only the property declaration and the Dashboard fallback reads). They are therefore permanently `null`.
- Consequence: every Dashboard fallback `InferenceTelemetry.LastContextTokensOccupied ?? Snapshot.ContextTokensUsed` is functionally identical to plain `LastContextTokensOccupied`. The fallback is **dead but harmless** — it cannot misrepresent a measurement, and it cannot ever mask one either.

**Monitoring `LastContextTokensOccupied`** ([InferenceManager.UI\ViewModels\MonitoringViewModel.cs](vscopilot://file?path=./InferenceManager.UI/ViewModels/MonitoringViewModel.cs&line=325)):

- Reads `Telemetry.LastContextTokensOccupied` / `LastContextUtilizationPercent` directly, with no snapshot fallback. Monitoring's `Snapshot` property is a `HardwareSnapshot` (GPU data) — unrelated to context occupancy.

**Labels:** both pages route through the shared `InferenceActivityText.OccupancyBasisSlotText` → `OccupancyBasisText`, which renders **"Last completed request"** (with optional ", slot N") or **"No completed request"**. The label is accurate and explicitly historical; it never claims live data.

**Parity:** Dashboard and Monitoring ultimately display the same historical measurement (`LastContextTokensOccupied` vs `LastContextUtilizationPercent`, both derived from the same `RequestStoppedObservation` in `LlamaCppTelemetrySource`). Parity holds today. The only asymmetry is the dead `?? Snapshot.ContextTokensUsed` fallback on the Dashboard — a latent trap only if `ServerStatusSnapshot` is ever populated in future (e.g. from a `/metrics` poller) without updating the occupancy labels; worth noting, not worth changing now.

**Minimal-suspension and instance isolation (verified, must be preserved):**

- Minimal mode suspends log parsing but `LlamaCppTelemetrySource.ProcessSuspendedLine` → `ParseSlotsConfiguration` retains the one-time start-up capacity line, so verified capacity never depends on monitoring mode (`ContextOccupancyCapacityRetentionTests.cs` covers this). Any live-occupancy feature must keep this property.
- `BeginInstance` resets all occupancy state per server instance (`_lastContextTokensOccupied = null`, line 198), preserving instance isolation. `ResetStatistics` deliberately does **not** touch occupancy (documented pure-statistics boundary).

## 5. Available vs unavailable telemetry (consolidated)

Available today: configured per-slot context capacity (verified, suspension-safe); historical completed-request occupancy + truncation flag + slot attribution; live prompt-processing and generation *throughputs*; live per-request cumulative prompt/generated token counts (parsed; only throughputs are surfaced in the snapshot); prefix (LCP) similarity; slot activity flags; physical KV-cache unified flag (from start-up line only).

**Unavailable today:** actual live in-flight occupied context tokens per slot; physical KV-cache utilisation (`KvCacheUtilizationPercent` is structurally null); the prompt-processing `progress` fraction (matched by the regex but not captured); anything live about *other* concurrent slots' contexts.

## 6. Outstanding uncertainties

1. **Does the deployed llama.cpp build expose `/slots` and/or `/metrics`, and do they carry a trustworthy per-slot KV/context size?** Not verified (no network access permitted). This is the deciding fact for any live-occupancy feature.
2. Does the deployed build emit any additional per-slot KV lines at higher verbosity that the current fixture set does not capture? Unverified.
3. Exact semantics of `stop processing: n_tokens` w.r.t. LCP-retained tokens across sequential requests on the same slot (does it include cached-prefix tokens?) — consistent with "slot KV size at stop" in upstream source, but should be confirmed against the deployed build's behaviour.
4. Backend version/build of the running server: **not verifiable from this Windows workstation** (no local logs found under `%LOCALAPPDATA%`/`%APPDATA%\InferenceManager`; the server runs on the Linux deployment). The actual served model name is likewise a deployment fact; neither is recorded in the repository.

## 7. Recommended implementation increment (smallest evidence-supported)

**Increment A (recommended now — evidence collection, zero production code):** Have Richard collect the Linux runtime evidence in §8. Do not build a live-occupancy display until it confirms a real live source.

**Increment B (only if §8 confirms a live source, e.g. `/metrics` exposes per-slot KV gauges):** Add an opt-in, Full-mode-only read-only poller for the confirmed endpoint, reusing the existing `HttpServerReadinessProbe` HttpClient pattern:
- Poll **only while** `MonitoringSettings.Mode != Minimal` and an instance is running (preserve Minimal suspension; gate the timer on `MonitoringSettings.IsAnyTelemetryCollecting` semantics).
- Bind results into the existing per-slot `SlotInferenceTelemetry` (a new nullable `LiveContextTokensOccupied` member — never overwrite the historical one), preserving Dashboard/Monitoring parity by feeding both through `InferenceActivityText`.
- Label live values distinctly ("Live (in-flight)") from the historical basis ("Last completed request"), and keep physical KV-cache utilisation a separate, never-derived field.
- No new polling when idle/suspended; one bounded request per interval, reusing the server's configured `ApiEndpoint`.

**Increment C (cosmetic, optional, any time):** Remove or comment the dead `?? Snapshot.ContextTokensUsed` / `?? Snapshot.ContextTokensCapacity` fallbacks in DashboardViewModel (lines 384–427) or populate them deliberately; until then they are inert. Not required for correctness.

**Do not** fabricate live occupancy from `stop-time n_tokens + live prompt/generated counts`. It is an estimate with unquantifiable error under truncation, shifting, LCP reuse, unified KV and parallel slots, and would misrepresent the measurement basis the project has carefully established.

## 8. Manual verification plan (Linux runtime evidence needed from Richard)

All read-only; no configuration changes required:

1. **Backend version:** capture the server start-up banner (e.g. `journalctl -u <service> -n 200` or the service log) and record the `version/build` line; also `curl -s http://<host>:<port>/props` if reachable.
2. **Endpoint discovery:** during an active streaming request, run `curl -s http://<host>:<port>/slots` and `curl -s http://<host>:<port>/metrics` (and `/health?verbose=true` if present). Save full responses. If either exists, note whether any field represents per-slot KV/context token count while a request is in flight.
3. **Log capture across phases:** with Atlas monitoring attached, capture raw server output covering: idle → short request → long prompt (> a few thousand tokens) → generation → completion, then two **concurrent** requests, then a request forced to truncate (small context). Search the capture for any line naming a per-slot token/KV size **during** processing (patterns: `n_kv`, `kv`, `cache`, `ctx`).
4. **Occupancy semantics check:** compare consecutive `stop processing: n_tokens` values for the same slot across related prompts (shared prefix) to confirm whether LCP-retained tokens are included in the stop-time count.
5. Report whether a live occupancy figure was ever observable; that answer selects Increment B or the "unavailable" terminal state.

## 9. Commands executed and results

| Command | Result |
|---|---|
| `Get-Date`; `git log -1`; `git status --porcelain` (start) | 2026-12-18T14:15:04 UTC; commit `ccaefb57`; tree clean |
| `Get-ChildItem` project/source inventory | 7 projects; source files enumerated |
| Repository-wide grep: `ContextTokensUsed`, `LastContextTokensOccupied`, `new ServerStatusSnapshot`, `HttpClient`, `/slots`, `/metrics`, Minimal/suspend, occupancy tests, log fixtures | Evidence gathered as cited above; no other assignment sites exist |
| `Get-Date`; `git status --porcelain` (finish) | 2026-12-18T14:19:10 UTC; tree still clean |
| Test suite | **Not run** — findings are static source-provenance conclusions; no code changed, so the 324-test baseline is unaffected. Running it would only repeat a previously successful full run without informing any finding. |
| Builds | None (no code modified) |

## 10. Timing

| Phase | Duration |
|---|---|
| Investigation (checkpoint → evidence complete) | 2026-12-18T14:15:04 → ~14:19:10 UTC, ≈ 4 min 06 s |
| Build | 0 (none required) |
| Tests | 0 (none required, see §9) |
| Reporting (write + verify) | ≈ 1–2 min after 14:19:10 UTC |
| **Total elapsed** | ≈ 5–6 min |

**Model / backend version:** not verifiable from this workstation without contacting the deployment (see §6.4); to be filled in from Richard's §8 evidence.
