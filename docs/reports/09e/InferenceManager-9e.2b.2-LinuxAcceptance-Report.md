# 9e.2b.2 Linux acceptance — 21 December 2026

Partial pass. Richard supplied screenshots and confirmations for the [published candidate](InferenceManager-9e.2b.2-LinuxPublish-Report.md). Installed hashes and sidebar ID were not independently observed. Manual testing through ~18:05 UTC, start and ETA unrecorded. No implementation time added.

Export enabled on selection. Richard saved the protected baseline to Downloads and reopened the exported JSON. Preview showed the GPU warning and the expected fan reliability difference. Reserved and duplicate names blocked import. A unique name enabled it. Import selected an editable profile alongside both originals. Comparison with the baseline showed zero differences. Live settings retained the single RTX 3070 fan reliability difference. The imported profile survived restart. Cancelling a further import left three entries. Cleanup screenshot shows only the two originals. The baseline description remains clipped and status feedback was outside the visible area.

## Open overwrite defect

On selecting the existing export, Linux asked for replacement confirmation and AIM asked again despite ShowOverwritePrompt = false. Windows tests covered the AIM handler only. Actual replacement and byte preservation on refusal remain to be verified on Linux.

Next, address duplicate prompts without assuming every Linux provider confirms replacement. Keep explicit consent and Core destination protections. Retest refusal and acceptance against a disposable export, checking bytes after refusal and successful reimport after replacement. Keep the original profiles unchanged.
