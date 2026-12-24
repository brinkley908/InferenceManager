# 9f.4 independent review

Hold for 9f.4a on main at base `8caac41`. Release build passed with zero warnings or errors. All 648 tests passed, zero skipped. Whitespace checks passed with an existing line-ending advisory.

Independent checks used the compiled production view model with the test fixture’s isolated settings and standalone Avalonia controls with equivalent reflection bindings. No rendered window, keyboard input, Linux execution or live inference. The first binding probe used an unavailable type and was retried with ReflectionBinding.

- Before any inventory sample, CpuThreads was null but CpuThreadsSourceText was empty and the view model exposed slider value and maximum zero against minimum one. The standalone control coerced both to one. Initialise a valid disabled range and show Auto even without a monitor. The current initialisation test checks argument omission and status but misses this text.
- Slider snapping was off and tick frequency zero. Consecutive CPU slider values 2.1 and 2.4 left the bound thumb at 2.4 while the requested count was 2. GPU view-model values 4.1 then 4.3 left 4.3 versus 4. The same-integer early return bypasses resynchronisation. Configure unit snapping and handle fractional feedback consistently.
- Setting the standalone CPU NumericUpDown value to 2.6 converted it to 3 through the binding. Increment one alone does not enforce integer input. Check actual text entry and reject invalid edits before writing settings. Preserve blank Auto and above-range integers.
- Auto survived range reductions. GPU 60 and CPU 24 survived maxima shrinking to 10 and 4. A bound CPU slider also retained 24 with maximum 8. The assessment reuses existing block-count evidence.

Agent endpoints imply ~92 minutes through verification, counted once. Independent review started about 11:10:31 UTC on 22 Dec 2026. No prior review ETA or build/test retries.
Review recorded at 11:12:13 UTC.
