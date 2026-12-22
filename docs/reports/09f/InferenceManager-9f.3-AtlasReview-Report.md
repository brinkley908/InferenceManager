# 9f.3 independent review

Hold for 9f.3a. Reviewed unstaged changes on main at `6c33f0f`. Release build passed with zero warnings or errors. All 616 tests passed, zero skipped. Tracked and untracked whitespace checks passed with a line-ending advisory.

Additional synthetic GGUF v3 headers were read through the compiled Release GGUFMetadataReader.TryRead using temporary files removed after each probe. No real models or inference operations.

| Input | Observed | Required for slider guidance |
| --- | --- | --- |
| Two general.architecture values a and b, with a.block_count 32 and b.block_count 48 | 48 in a,b order and 32 in b,a order | Unknown in either order |
| Architecture a, a.block_count integer 32 and same key string bad | 32 | Unknown |
| Architecture a, a.block_count 32 encoded separately as unsigned byte, signed byte and unsigned 32-bit integer | Unknown, unknown, 32 | 32 for each supported integer width |
| Architecture clip, general.type mmproj, clip.block_count 24 | 24 | Exclude projector counts from text-model guidance |

The architecture assignment currently takes the last declaration. The candidate filter ignores non-integers and both byte types. The projector test omits the matching count key. Retain other identity and vision evidence when suppressing BlockCount. The projector result is a prospective integration risk. No slider exists yet.

Independent review began approximately 00:33:12 UTC on 22 Dec 2026. No prior review ETA, no build or test retries. Exclude review time from agent totals.
Review recorded at 00:34:36 UTC.
