# 9f.3a independent review

Main at `6c33f0f`, unstaged. Release build succeeded with zero warnings or errors. All 624 tests passed with no skips. Tracked and untracked whitespace checks passed with an existing line-ending advisory.

Temporary synthetic headers through the Release reader confirmed both byte types returned 32, mixed invalid duplicates and conflicting architectures returned null in either order, and mmproj returned null. A qwen2vl model retained its own 32 blocks alongside a separate clip count of 12.

## Hold for 9f.3b

The original reader assigned each string declaration to Architecture. The new first-value rule changes vision classification for malformed duplicate declarations even without block-count keys. With no other evidence, the compiled reader and classifier returned the following.

| Architecture order | 9f.3a observed | Prior behaviour from source |
| --- | --- | --- |
| llama then qwen2vl | TextOnlyConfirmed | VisionCapable |
| qwen2vl then llama | VisionCapable | TextOnlyConfirmed |

Preserve the prior last-string assignment for existing consumers while tracking a sticky conflict flag for BlockCount alone. Test both orders and a repeated declaration after a conflict. No change to vision policy is required.

Independent review started approximately 00:44:47 UTC on 22 Dec 2026. No prior ETA or build/test retries. Independent time excluded. Synthetic probes only, no inference or real model reads.
Review recorded at 00:45:57 UTC.
