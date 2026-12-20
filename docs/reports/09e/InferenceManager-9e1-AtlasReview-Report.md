# AIM 9e.1 independent Atlas review — 20 December 2026

Windows verification 13:04:10–13:04:19 UTC. Release build 0.90s clean. Runner 6s, 460 passed, zero failed/skipped. Git diff check and separate whitespace checks on both untracked files clean. No tracked or untracked source changes during testing. Local LLM ~67m wall time (11:43–12:50, ETA 10–15m), cumulative ~20h16m, independent verification excluded.

Compiled synthetic profile round trip produced zero configuration differences, preserved a Linux model path and returned a fresh ordinary ID from a protected profile. Neither the API key property nor synthetic key value appeared in the export. Nested mixed-case key rejected. No live files or inference actions.

## Task 9e.1a — prompt for local LLM

Continue the existing local session if reliable. Read PROJECT_STATUS.md and AGENTS.md. Verify Git including untracked files. Preserve existing work. Base main 478b474, 460 passing tests. Limit edits to ConfigurationProfileExchange.cs and ConfigurationProfileExchangeTests.cs. No UI, live data, lifecycle operations, publishing, deployment, Git writes or project documentation edits.

Atlas reproduced the following in the compiled assembly. Correct these before 9e.2.

1. Treat schema v1 as a complete snapshot. A valid envelope with Configuration = {} succeeds and creates defaults. Removing Monitoring from a complete export also succeeds. Require all 20 configuration and eight monitoring fields emitted by the v1 exporter. Distinguish missing fields from allowed explicit nulls. Preserve valid empty lists and dictionaries and omitted per-metric State for inherited preferences. Do not silently default missing settings. Exercise missing fields and a valid production export.

2. Validate metric names exactly. In an otherwise valid export, replace Monitoring.MetricPreferences with {"GpuFan, SystemMemory":{"State":2}}. It is accepted as GenerationThroughput. Reject combined, undefined and noncanonical names. {"GpuFan":{"State":2},"6":{"State":0}} is accepted as a single metric and loses one entry. Reject duplicate resolved identities before deserialization. If supporting numeric keys, accept only canonical defined integers and detect collisions with named keys. Otherwise document and enforce names only. In GpuMetricPreferences reject non-GPU metrics such as CpuUtilization, and blank device keys. Preserve stable keys, legacy Hidden and valid inheritance. Test both global and per-GPU dictionaries.

3. A JSON escape consisting of a lone high surrogate (backslash-uD800) in Name, Format or a property name throws InvalidOperationException during string decoding. Return a safe failure with no candidate. Cover malformed names and values, nested cases, and valid Unicode. Handle decoding errors narrowly. Do not catch unrelated faults or echo raw input.

Use full synthetic production exports with targeted mutations for negative tests so missing-field validation cannot mask the defect being tested. Assert no mutation, no credential leakage and no partial candidate. Run git diff --check HEAD and also inspect the two untracked files. Build Release, run the full suite --no-build and explain the test count. Save timing, ETA, retries, blockers and evidence to %USERPROFILE%\Downloads\InferenceManager-ProfileExchangeValidation-Report.md. Stop for independent Atlas review.
