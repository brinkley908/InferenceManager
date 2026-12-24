# 9f.4 implementation report — GPU offload and CPU thread configuration UI

## Scope

Added two user-facing controls to the existing Configuration → Inference
settings section: GPU offload layers and CPU thread pool size. Each control
provides a whole-number slider, editable numeric input, independent Reset-to-Auto
button, source text and tooltip. Changes restricted to:

- `InferenceManager.Core/VisionSupport.cs`
- `InferenceManager.UI/ViewModels/ConfigurationViewModel.cs`
- `InferenceManager.UI/InferenceManager.UI.csproj`
- `InferenceManager.UI/Views/ConfigurationView.axaml`
- `InferenceManager.Tests/GpuCpuControlsUiBehaviourTests.cs` (new)

No GPU device selection redesign, K/V quantisation, CPU batch thread controls,
automatic GPU fitting, monitoring, new dependencies, model loading, inference
lifecycle operations, publishing, deployment, staging or commits.

## Changes

### InferenceManager.Core/VisionSupport.cs

- `VisionAssessment` record gained `public int? ModelBlockCount { get; init; }`.
- `VisionCapabilityEvaluator.Assess` populates it from the single existing
  `GGUFMetadataReader` read (`ModelBlockCount = metadata?.BlockCount`), so the
  model header is not read a second time. This is the narrowly scoped addition
  to the assessment plumbing permitted by the task.

### InferenceManager.UI/ViewModels/ConfigurationViewModel.cs

- Authoritative nullable state: `[ObservableProperty] int? GpuOffloadLayers`
  and `int? CpuThreads`, mirroring the existing nullable settings fields.
- Display-only slider state (never bound to the authoritative value):
  `GpuOffloadSliderValue`/`GpuOffloadSliderMaximum`/`IsGpuOffloadSliderEnabled`
  and CPU equivalents, plus `GpuOffloadSourceText`/`CpuThreadsSourceText`.
- A single `_syncingSliderDisplay` guard prevents recursive updates: every
  programmatic write to a slider display value is wrapped, and the slider
  value-changed handlers ignore events while `_syncingSliderDisplay`,
  `_isLoading` or `_writeBackInProgress` is active.
- `RefreshGpuOffloadRange(int?)` / `RefreshCpuThreadsRange(int?)` recompute
  slider minimum/maximum/enabled state and source text. Ranges are refreshed
  only on model or hardware change, never on slider drag.
- `OnGpuOffloadLayersChanged` / `OnCpuThreadsChanged` partial handlers call
  the existing `SettingChanged()` (unsaved-change tracking, validation, launch
  preview) only when not loading or writing back, then refresh the display.
- `ResetGpuOffloadToAutoCommand` and `ResetCpuThreadsToAutoCommand` set only
  their own authoritative property to null, participating in normal
  unsaved-change tracking. Nothing is saved automatically.
- `RegisterDiscoveredGpus` renamed to `internal RegisterDiscoveredHardware`,
  which processes the CPU range first (`snapshot?.Inventory?.LogicalProcessorCount`)
  before the existing GPU logic, so CPU availability is independent of GPU
  discovery (including machines with no GPUs). Both call sites updated.
- `LoadFromSettings` / `WriteBackToSettings` carry both values through the
  existing loading guard. `EvaluateVisionState` feeds
  `RefreshGpuOffloadRange(assessment.ModelBlockCount)` after vision assessment.

### InferenceManager.UI/InferenceManager.UI.csproj

- New `ItemGroup` with `<InternalsVisibleTo Include="InferenceManager.Tests" />`
  so the test project exercises production view-model behaviour directly.

### InferenceManager.UI/Views/ConfigurationView.axaml

- Inference section grid extended from 7 to 9 Auto rows.
- Row 7 — GPU offload layers: label, horizontal slider (min 0, maximum bound
  to `GpuOffloadSliderMaximum`, enabled bound to
  `IsGpuOffloadSliderEnabled`), `NumericUpDown` (min 0, increment 1, bound to
  the authoritative `GpuOffloadLayers`), Reset to Auto button.
- Row 8 — CPU thread pool size: same structure, slider min 1, bound to
  `CpuThreads`/`CpuThreadsSliderValue`/`CpuThreadsSliderMaximum`/
  `IsCpuThreadsSliderEnabled`/`ResetCpuThreadsToAutoCommand`.
- Two wrapped muted source-text lines after the grid, bound to
  `GpuOffloadSourceText`/`CpuThreadsSourceText`.
- Tooltips per the task wording. Dark theme, expander, scrolling, toolbar and
  fixed footer untouched; no unrelated controls modified.

### InferenceManager.Tests/GpuCpuControlsUiBehaviourTests.cs (new, 21 tests)

Synthetic GGUF v3 fixtures (architecture string plus optional
`<arch>.block_count`), isolated temporary directories, real
`ConfigurationViewModel` + `SettingsStore` production paths.

## Architectural decisions

- **Nullable authoritative value, bounded slider display.** Avalonia slider
  range coercion would clamp a value above the maximum; therefore sliders bind
  only to display doubles and authoritative values live in nullable VM
  properties. Above-range values (e.g. GPU 60 with max 40; CPU 24 with 16
  logical processors) are preserved exactly; the slider shows the clamped
  bounded value. Programmatic range changes never replace Auto, clamp manual
  values, or create spurious dirty state (guarded).
- **Whole-number steps without Avalonia range support.** Avalonia 12.2
  `Slider` has no step property; `Math.Round` at the slider handler boundary
  plus `Increment=1`/`SmallChange=1` on the numeric inputs enforces whole
  numbers.
- **Single metadata read.** Block count reaches the view model through the
  existing `EvaluateVisionState` vision assessment rather than a second header
  read; slider changes never re-read metadata (SettingChanged does not call
  EvaluateVisionState).
- **CPU processed before GPU early return.** `RegisterDiscoveredHardware`
  refreshes the CPU range first, so a machine with no discovered GPUs still
  gets a working CPU slider.
- **No hard-coded topology.** Slider maxima derive solely from the observed
  `LogicalProcessorCount` and per-model `BlockCount`; nothing about the
  Linux acceptance machine (8 physical / 16 logical) is embedded.
- **InternalsVisibleTo** lets tests drive the production view model directly.

## Default resolution (SPECIFICATION.md §16)

Both controls start at Auto (null) because no explicit configuration exists,
the engine defaults are GPU offload auto and CPU generation threads −1
(automatic), and no verified numeric model-specific recommendations exist.
Model block count and processor count are used only as slider range guidance —
never as engine defaults, never clamping a manual entry. Source text states
"engine-managed automatic selection" for Auto and "manual override" (plus a
range note when applicable) for explicit values.

## Range synchronisation semantics

- The configured numeric value is authoritative; the slider is a bounded
  visual representation.
- Above-range numeric values are preserved exactly through saving, reloading
  and launch preview (`--gpu-layers 60`, `--threads 24` verified in tests).
- Moving a slider establishes a new whole-number manual value.
- When range data is missing the slider is disabled, numeric entry remains
  available, and the source text says the range is unavailable.

## Regression coverage (task §10)

21 new tests covering: automatic initialisation and argument omission; no
spurious dirty state from initialisation; explicit saved values; explicit GPU
zero; above-range numeric preservation for both controls; slider movement
after an above-range value; programmatic range changes without clamping or
Auto replacement; model change raising and lowering the slider maximum;
missing model metadata; hardware count changes; CPU inventory without GPUs;
missing hardware information (CPU slider disabled, GPU untouched); independent
reset of each control; reset of an already-Auto value; persistence through the
settings store; profile application refreshing both controls with an older
profile restoring Auto; protected baseline application; unrelated configuration
untouched; no runtime lifecycle actions (ServerState stays Stopped).

## Verification

- `git diff --check HEAD` — exit 0; only the pre-existing LF→CRLF advisory.
- `dotnet build .\InferenceManager.slnx -c Release` — succeeded, 0 warnings,
  0 errors.
- `dotnet test .\InferenceManager.slnx -c Release --no-build` — Passed,
  648/648 (627 baseline plus 21 new), 0 failed, 0 skipped.
- Retries: one build failure (`InternalsVisibleTo` initially placed in a
  `PropertyGroup`, MSB4066 — moved to an `ItemGroup`) and one test failure
  (case-sensitive assertion wording; fixed by `OrdinalIgnoreCase` comparison,
  after which the source-text builder was also improved to surface the
  "range unavailable" note for manual values when the range is unavailable).
- `git status` shows exactly the five intended files plus the pre-existing
  `PROJECT_STATUS.md` modification, preserved.

## Limitations and interactive-only behaviour

Not establishable through automated tests, requiring the Linux acceptance pass:

- Slider drag feel, whole-number stepping in the real Avalonia control.
- Visual alignment of numeric inputs and reset buttons, label clipping,
  dark-theme rendering, spacing and scrolling behaviour.
- Keyboard accessibility and tab order across the new rows.
- Live hardware inventory refresh behaviour on the acceptance machine.
- Actual backend honouring of `--gpu-layers`/`--threads` (out of scope; no
  inference operations performed).

## Recommended Linux interactive acceptance checks

1. Open Configuration → Inference settings; confirm both controls show Auto,
   sliders disabled/enabled per range availability, and layout is unclipped.
2. GPU slider max should match the selected model's GGUF block count; enter a
   value above the max in the numeric input and confirm it is preserved and
   appears in the launch preview as `--gpu-layers N`.
3. Enter CPU threads above the logical processor count; confirm preservation
   and `--threads N` in the launch preview.
4. Set GPU to 0; confirm it is treated as an explicit manual value, not Auto.
5. Reset each control independently; confirm only that control returns to Auto
   and the other is unchanged.
6. Apply an older profile without these overrides; confirm both controls
   return to Auto; apply a profile with overrides; confirm immediate refresh.
7. Save, restart the app, confirm values reload unchanged.
8. Tab through the section with the keyboard; confirm reachability of sliders,
   numeric inputs and reset buttons.

## Timing

Initial ETA 60–90 minutes. UTC start approximately 09:35 on 22 Dec 2026
(after the 9f.3b Atlas review at 09:16 UTC); first production edit 10:16 UTC;
final verification (build 0 warnings/0 errors, 648/648 tests) completed
11:07 UTC; elapsed approximately 1 h 35 m including context gathering and the
two retries. Independent Atlas review time excluded.

Stopped for independent Atlas review. Task 9f.5 not begun; no publishing or
deployment performed.