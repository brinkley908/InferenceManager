# Task 9e.2a.2 independent review — 20 December 2026

Recommend committing the 9e.2a storage foundation and both corrections together. Windows main at eb5d3f0. Reviewed the Core persistence path and six added tests against the prior findings.

Independent checks ran 17:33:40–17:34:10 UTC, including about 8.6 seconds for Release build and tests. No retries or blockers. Zero build warnings or errors. All 503 tests passed with none skipped. Git diff whitespace checks passed, with Git line-ending notices for two Markdown files. Also checked both untracked C# files. Working tree hashes unchanged during verification.

In a disposable store, adding a protected baseline and ordinary profile during confirmation preserved both IDs and baseline protection. The import received a fresh ordinary ID. A case-only name collision introduced during confirmation returned a sanitised error. SHA-256 checks confirmed the exact file produced during confirmation survived both collision and corruption refusals. A missing snapshot failed before prompting or writing. A synthetic credential was absent from the exchange document.

The confirmation fix assumes a single writer after the final read. It does not coordinate simultaneous processes. No interactive UI or Linux tests at this Core stage. Next is 9e.2b after Richard commits. Await the UI confirmation before invoking persistence and keep imports separate from applying settings.

[Implementation report](InferenceManager-ImportConfirmation-Report.md) records the 5–10 minute estimate and actual 17:25:35–17:29:17 UTC interval. Already included once in the approximate 21h52m cumulative implementation time. Independent checks excluded.
