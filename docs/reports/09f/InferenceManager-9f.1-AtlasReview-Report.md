# 9f.1 independent inventory review

Reviewed main at 9ee97e8. The inventory supports proceeding to installed-engine verification. No implementation or runtime acceptance claimed.

- LaunchCommandBuilder emits fitting on when selected and omits it otherwise. Preserve this behaviour. InferenceServerSettings has neither manual control. Keep nullable overrides distinct from displayed defaults, including explicit zero GPU layers if supported.
- HostReaders exposes logical counts. GGUFMetadataReader has no block-count extraction. Use counts only for slider ranges. Defer physical-core collection. Preserve exact overrides in ConfigurationViewModel, profile application, comparison, exchange and launch preview.
- ConfigurationProfileExchange requires the v1 fields and rejects unknown fields. Recommend strict v1 and v2 readers, mapping v1 to automatic. Write v1 when both overrides are automatic and v2 when either is explicit. Require both nullable fields in v2. Await Richard on this choice.
- Inventory section 8 sanitised and narrowed. The proposed temporary file and system journal query were unnecessary. Verify the bundled backend and documented options on Linux. Leave unresolved defaults automatic and verify fitting interactions separately if help is inconclusive.

Inventory reported 21:19:00–21:36:17 UTC on 21 Dec 2026. Original report modification time 21:48:23 UTC does not establish additional work. Count only the reported interval.

Independent source review started approximately 22:22:16 UTC on 21 Dec 2026. No prior ETA recorded. One documentation edit retry for PowerShell quoting. Git whitespace check passed with line-ending advisories. No build, tests or inference operations. Last accepted Release baseline 558 tests.
Review recorded at 22:24:23 UTC. Independent time excluded.

## Follow-up from Richard’s Linux version and help output

Backend 1.1.0-dev, build 1, commit `59b7165`. GPU layer maximum defaults to `auto` and supports an integer or `all`. Generation threads default to `-1`. Batch threads follow generation threads by default. Fitting defaults on and adjusts unset arguments. The documented minimum fitting context is 4,096. AIM currently omits the fitting option when unchecked, so that checkbox cannot guarantee fitting is off.

Keep both overrides absent in Auto. No fixed numeric default, actual offload, effective thread count, environment override or model-specific recommendation was verified. No additional implementation time recorded.

The initial topology filter returned no rows. Richard’s repeat Linux check confirmed one socket, eight physical cores, two threads per core and 16 available logical processors. Recommend using the existing logical processor count for the CPU slider maximum (1–16 here). Preserve larger manual entries. No physical-core reader is needed for this design.
