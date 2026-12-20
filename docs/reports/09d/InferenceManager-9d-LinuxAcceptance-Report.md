# Task 9d profile comparison — Linux observations, 20 December 2026

Richard committed 0caa237 on main. All four new files included, commit diff whitespace check passed and tree clean before checkpoint update. Independent Windows candidate verification passed 425 tests, zero failures or skips. the Linux host screenshot confirmed pre-commit build 20261220092357387Z (def4041+dirty).

The dialog opened with Verified baseline and Current settings (live). Both selectors, three columns and difference filtering worked. Full view showed all six groups. No credential row visible. Baseline and live both retained the Qwen3.5 projector path with vision off. Initial comparison showed one fan reliability difference. Richard confirmed zero differences for identical selections. Unsaved edits added context (98,304 vs 65,536) and slots (4 vs 2), with the fan difference preserved.

Automated non-mutation coverage passed. Final manual check after closing both dialogs and restoration to 98,304 / 4 were not explicitly confirmed. Dedicated narrow-width and focus checks remain open.

Proposed 9d.2 presentation review includes high-contrast differences, unambiguous sources, readable GPU labels with stable IDs available, persistent column headings, paths and ungrouped port numbers.

Local implementation ~56m plus ~20m, cumulative lower bound ~17h56m. Independent Release checks ~9s per increment excluded. Manual Linux duration unmeasured. No new build or implementation work for this checkpoint.
