# 9f.4a independent review

Ready for 9f.5 Linux interactive acceptance on the uncommitted tree based on main at `8caac41`. Release build succeeded with zero warnings and errors. All 654 tests passed, zero skipped. Tracked and new files passed whitespace checks with an existing line-ending advisory.

Checked the production XAML and exercised standalone Avalonia controls configured to match it, using reflection bindings to the compiled view model with isolated settings. No rendered window, real pointer events, inference or deployment.

- CPU Auto appeared immediately with a disabled 1–1 range and clean status. Both numeric inputs retained 6 after entering 2.6. Empty input restored Auto. CPU zero was refused and GPU zero was retained.
- CPU 24 and GPU 60 survived reductions to maxima 4 and 10. Resetting GPU left CPU 24 intact. Resetting CPU then restored Auto.
- Passing positions through the control’s SnapToTick method before binding produced CPU 2, 2, 3 and GPU 4, 4, 5. Direct fractional SetCurrentValue calls bypassing that step could still leave control values 2.4 or 4.3 while settings held 2 or 4. No user interaction reproducing that bypass has been established. Check slow pointer drags, keyboard steps, and the displayed position against the numeric field on Linux.

The agent report records ~57 minutes through 12:10 UTC, replacing the earlier ~58-minute estimate once. Independent review began approximately 12:41:49 UTC on 22 Dec 2026. No prior review ETA, build retries or blockers. Independent time excluded.
Review recorded at 12:43:04 UTC.
