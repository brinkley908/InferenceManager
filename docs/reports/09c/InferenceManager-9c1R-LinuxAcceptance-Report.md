# Task 9c.1R accepted — 19 December 2026

Richard accepted and committed 33d13b4dfd326ecc70c814995e5b5b527079e61c on main. Clean tree verified before updating the checkpoint. Independent Windows Release build clean, 372 passed, none failed or skipped. Linux footer matched 20261219145910942Z (ad3fcd7+dirty before commit). Evidence from Richard's screenshots and manual observations.

- Profiles persisted across relaunch. Protected baseline controls, duplication, independent rename and successful deletion observed. A new Acceptance Test snapshot was subsequently created. Final cleanup unconfirmed.
- Save as, selection without Apply, explicit Apply, overwrite cancellation and confirmation, context restoration from 65,536 to 98,304 and expander state across navigation passed.
- Eight models discovered manually. Configured Qwen4 automatically highlighted. Two projectors found, neither confirmed compatible. Incompatible Qwen3.5 path remained visible. Preview included --no-mmproj, omitted the incompatible path and masked the key.
- Applying Acceptance Test restored 7500 ms and GPU temperature Disabled. Reapplying Verified baseline restored 2000 ms and Displayed. No automatic start observed.
- Running restart behaviour, live vision and a missing-model Linux fixture were not exercised. No claim of Linux hash verification from screenshots.

Carry forward approximately 14h34m recorded implementation time through recovery. Independent Windows verification and manual Linux acceptance are separate. Manual duration unmeasured. Checkpoint review began 16:02:22 UTC. No implementation work, retries or blockers.
