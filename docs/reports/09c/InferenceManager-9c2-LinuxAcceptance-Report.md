# AIM Task 9c.2–9c.2e accepted on 19 December 2026

Richard accepted the monitoring milestone. Verified main commit def4041500bd591b81a464ef10d29ab2aaaa3c4b includes MonitoringSensorReliabilityTests.cs. Clean working tree before checkpoint update. Commit whitespace check passed.

Independent Windows Release verification on the pre-commit candidate passed 399 tests (372 + 27), zero failures/skips, zero build warnings/errors. Final build 0.96s, runner 6s. Same-index synthetic GPU swaps A→B→B→A→B verified all five visibility flags and a single warning on B. Regression harness uses changing synthetic utilisation as its sample signal. Previous reader retained settings and profiles in compatibility probes but treats omitted state as Displayed. New reader inherits global preference.

Linux evidence from Richard's confirmations and screenshots on the Linux host. Earlier 9c.2b checks covered switches, metric visibility, sensor independence and profile restoration. That build lost the RTX 3070 fan warning on sampling. Final acceptance package 20261219202121716Z (33d13b4+dirty) showed one RTX 3070 warning while RTX 4070 remained plain after the refresh wait. Global fan flag marked both. Clearing it preserved the individual warning. Richard confirmed CPU and system memory warnings and clearing. No claim that preferences were saved. Physical GPU replacement and performance overhead were not tested on Linux.

Recorded implementation time through 9c.1R ~14h34m. Monitoring increments ~61m + ~6m + ~37m + 8m14s + 6m19s measured resumed time + 7m33s = ~2h06m. Cumulative recorded lower bound ~16h40m. The 51m07s dispatch-to-finish span for 9c.2d includes an interruption and the resumed segment. Earlier active portion unknown. Independent verification, packaging and manual acceptance excluded. Manual duration unmeasured.

See InferenceManager-9c2e-LinuxPublish-Report.md for package verification. Next recommended review is remaining Task 9 profile requirements before further implementation.
