# InferenceManager — Task 9d.2 Profile Comparison Presentation Refinements

- Task: 9d.2 — improve the read-only configuration comparison dialog presentation
- Repository: . (branch main, HEAD 0caa237 as expected)
- Agent start: 2026-12-20 09:55 UTC (local)
- Agent finish: 2026-12-20 10:53 UTC (local)
- Total elapsed agent time: ~58 minutes wall time. Note: the first part of this window
  was covered by a context summarisation checkpoint; the estimate below excludes time
  spent blocked on that checkpoint hand-off. Independent Atlas review time is not included.

## Verification results

- `git diff --check HEAD` — clean (exit 0; only the pre-existing CRLF warning on
  SPECIFICATION.md, unrelated to content).
- `dotnet build .\InferenceManager.slnx -c Release` — **succeeded, 0 warnings, 0 errors**.
  Duration ≈ 4–6 s (first build after restore), incremental rebuild ≈ 1.5 s.
- `dotnet test .\InferenceManager.slnx -c Release --no-build` — **Passed! Failed: 0,
  Passed: 431, Skipped: 0, Total: 431**, test duration ≈ 6 s (command total ≈ 9 s).
- Test count explanation: baseline was 425 passing; **+6 new focused regression tests**
  were added (all in the existing `ConfigurationComparisonTests.cs`; no new test
  framework, no new project). 425 + 6 = 431. No tests were removed or skipped.
- One retry: the first test run had 1 failure caused by an incorrect assertion in a new
  test itself (compared the wrong expected label for the "unknown GPU key" fallback).
  Fixed in the test, rebuilt, all 431 pass. No production code retry was required after
  the single compile fix (Avalonia `ScrollViewer.ViewportProperty` is typed `Size`, not
  `Rect`; observer adjusted accordingly).

## Files changed (all unstaged; nothing staged, committed or pushed)

1. `InferenceManager.Core/Profiles/ConfigurationComparison.cs`
   - Public setting-label constants (`ApiPortSettingLabel`, `BackendLibraryDirectoriesSettingLabel`,
	 `ModelSearchDirectoriesSettingLabel`) so the UI layer maps formats/labels without
	 duplicating magic strings.
   - `BuildGpuRowSetting(gpuKey, metricLabel)` / `TryParseGpuRowSetting(...)` expose the
	 GPU row label contract; row construction rewired to use them.
   - Comparison semantics, grouping and results unchanged (all pre-existing comparison
	 tests still pass untouched).
2. `InferenceManager.UI/Views/ConfigurationComparisonDisplay.cs`
   - `ProfileLabelPrefix = "Profile: "` applied to every saved-profile selector label;
	 the live source keeps `Current settings (live)`.
   - `ComparisonValueFormat` (Auto / PortNoGrouping / OnePerLine) + `FormatForSetting`
	 (API port → no grouping; directory lists → one entry per line, original order).
   - `ResolveGpuSettingLabel(setting, HostInventory?)` — friendly GPU naming (see below).
3. `InferenceManager.UI/ViewModels/ProfilesViewModel.cs`
   - `CachedHardwareInventory => _services.HardwareMonitor?.Latest?.Inventory` — a
	 read-only view of the already-cached inventory; triggers no discovery, query or poll.
4. `InferenceManager.UI/Views/ConfigurationComparisonWindow.cs`
   - Light high-contrast difference colour `#FF8FB8FF` + very subtle differing-row
	 background wash (alpha 0x1F); semibold weight retained. Differences are signalled by
	 colour **and** weight **and** row background — never colour alone.
   - Both selectors stretch across their columns.
   - Pinned column heading row replaced the generic "Left value"/"Right value" headings:
	 it shows the two selected configuration names, updates immediately on any selection
	 change, stays visible while rows scroll, and its right margin tracks the vertical
	 scrollbar width (via a hand-written `IObserver<Size>` on `ScrollViewer.ViewportProperty`
	 plus a one-shot `Opened` dispatcher fallback) so headings and values stay aligned.
	 No new dependency was introduced (no System.Reactive).
   - Per-GPU rows show friendly GPU names when resolvable, with the full raw stable
	 identity kept in the tooltip; falling back to the raw label otherwise.
   - Value columns given more horizontal space (setting column 2.2★ → 1.6★; value columns
	 unchanged 1.7★ each). Heading text uses semibold rather than the muted class.
   - Selector row, differences-only checkbox, difference-count summary and Close button
	 unchanged in placement and accessibility; dialog remains resizable (MinWidth 480 /
	 MinHeight 320) and themed with the existing application theme.
5. `InferenceManager.Tests/ConfigurationComparisonTests.cs` (+6 tests)
   - `ApiPortRendersWithoutThousandsSeparators` — port formats as `1234`/`60000`;
	 98,304 / 65,536 / 2,000 / 60,000 keep grouping under the default format.
   - `DirectorySettingsRenderOneEntryPerLinePreservingOrder` — directory settings use
	 OnePerLine in original order; unrelated settings keep Auto; comma-join preserved.
   - `SavedProfileSourceLabelsAreDistinctFromLiveSource` — saved profiles labelled
	 `Profile: <name>` including the namesake "Profile: Current settings (live)"; live
	 source keeps its label; identity-based selection unaffected.
   - `FriendlyGpuNamesReplaceStableKeysWithFallbacks` — friendly name resolution, null /
	 empty inventory fallback, unnamed GPU fallback, unknown-key fallback, non-GPU labels
	 untouched, key round-trip parse.
   - `IdenticalGpuModelsAreDisambiguatedByDeviceIdentifier` — identical models get
	 `(0000:01:00.0)` / `(0000:02:00.0)` discriminators; a single card gets none.
   - `PresentationChangesPreserveComparisonResults` — difference set/counts identical,
	 differences-only filtering intact, credential exclusion still holds under the new
	 formatting path.

## GPU identification strategy

- Basis of identity remains the stable key from `MonitoringSettings.StableKey` (GPU UUID →
  PCI bus id → `index:N`). Friendly presentation is purely a display layer:
  a row's raw key is matched against the **already-cached** hardware inventory
  (`HardwareMonitorService.Latest`, captured once when the dialog opens).
- A single named GPU shows its marketing name (e.g. `NVIDIA GeForce RTX 4070`).
  Identical models are disambiguated with the device identifier (PCI bus id, falling back
  to UUID). Unnamed, unmatched, absent or null inventories keep the full raw stable label,
  which additionally appears as a tooltip whenever the friendly name replaces it.
- No device identity is invented; preferences are never attributed to the wrong GPU.
  No hardware discovery, query or polling was introduced (reading `Latest` is a
  lock-guarded property read of the existing cache). Hardware-specific presentation lives
  outside Core; Core only exposes the label contract (constants + build/parse helpers).

## Preserved functionality (verified by the pre-existing test suite, all passing)

Read-only comparison, protected baseline handling, live unsaved-configuration comparison,
differences-only filtering, difference counts, invalid snapshot handling, credential
exclusion, monitoring inheritance semantics, legacy Hidden/Disabled equivalence, stable
GPU identity matching, identity-based selector selection, dialog ownership/focus
restoration. Stored configuration and profile schemas were not changed. No import/export,
no Task 9e/9f work, no inference lifecycle actions, nothing launched, deployed or staged.

## Remaining limitations

- Interactive rendering was **not** verified in this environment (no UI launched, per task
  restrictions). The pinned-heading/scrollbar alignment relies on Avalonia's
  `ScrollViewer.ViewportProperty` observable; it is covered by a defensive fallback sync
  on `Opened`, and worst case is cosmetic (headings slightly misaligned when a vertical
  scrollbar is visible), never a data issue.
- The pre-existing unstaged modifications to PROJECT_STATUS.md and SPECIFICATION.md were
  preserved and left untouched, as required.

## Recommended Linux visual acceptance checks

1. Open the dialog with many per-GPU monitoring rows and a long list of differences:
   confirm the pinned heading row shows both selected configuration names, remains
   visible while scrolling, and stays aligned with the value columns when the vertical
   scrollbar appears (headings and values share the same right edge).
2. Confirm the difference colour `#FF8FB8FF` + semibold + subtle row wash reads clearly
   against the dark theme, and that differences are still distinguishable in greyscale
   (weight + row background).
3. Check both dropdowns stretch to their column widths; confirm saved profiles show the
   `Profile: ` prefix and the live source shows `Current settings (live)`.
4. On a multi-GPU host, confirm per-GPU rows show friendly names, identical models are
   disambiguated, and the tooltip carries the full stable identity (UUID / bus id).
   On a host without cached inventory, confirm raw stable labels are shown.
5. Confirm API ports render as `1234` (no separators) while token counts and intervals
   keep separators; directory settings render one entry per line with wrapping, order
   preserved, no clipping.
6. Resize the window down to the minimum (480×320): selectors, checkbox, difference
   count, Close button remain reachable; long paths wrap rather than clip.

Status: complete and verified by build + automated tests; **stopped for independent
Atlas review** as instructed.
