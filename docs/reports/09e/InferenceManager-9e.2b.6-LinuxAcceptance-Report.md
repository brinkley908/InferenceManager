# 9e.2b.6 Linux acceptance — 21 December 2026

Richard confirmed the final interactive checks by 21:06 UTC. Manual start and ETA unrecorded. No implementation time added. Atlas recommends acceptance and commit. [Published build](InferenceManager-9e.2b.6-LinuxPublish-Report.md) 20261221204806985Z, 790a3b5+dirty, matched the Linux footer screenshot. Windows Release 558/558. Rechecked ZIP hash and source digest against the publish run, accounting for the later publish report and checkpoint text.

- Verified baseline displayed separately from its selected filename. Downloads was the default. Invalid extension disabled Export. Valid edits updated the destination and appended .json. Cancelling Browse retained the folder and filename.
- Cancel, Escape and X created no file and produced no overwrite prompt. New export created AIM Export #1 %20.json with literal percent text, spaces and hash intact, without a replacement prompt.
- Repeating export to that file showed one AIM prompt. Keep file left the file present. No duplicate native prompt. Authorised overwrite with the development profile was confirmed by reopening the same file in the import preview. Duplicate-name protection blocked import and the live GPU fan reliability difference remained visible.
- [Prior run](InferenceManager-9e.2b.2-LinuxAcceptance-Report.md) covered persistence, round-trip comparison, live settings preservation and cleanup.

Limitations. The Linux clipboard pasted an escaped sequence in both AIM and a separate editor. Unicode entry in this dialog remains unverified interactively. Linux refusal was checked by file presence, with byte preservation covered by automated tests. No other blocking finding. Retain profile description clipping and status visibility for UI refinement.
