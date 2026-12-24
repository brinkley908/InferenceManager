# Task 9f.4a Implementation Report — Whole-number controls and CPU initialisation

- Task: 9f.4a (Atlas follow-up to the 9f.4 GPU offload / CPU thread controls)
- Agent: Codex (local assistant), supervising assistant Atlas
- Date: 22 December 2026
- Initial ETA: 35–50 minutes
- Actual UTC window: ~11:13 start → 12:10 finish (~57 minutes, slightly above ETA; the over-run was consumed by diagnosing the headless control-binding test, see Retries)
- Elapsed (to final test run): ~57 minutes
- Baseline: branch `main`, HEAD `8caac41`, pre-existing uncommitted 9f.4 implementation work preserved throughout.

## Scope

Corrections only for the two 9f.4 controls (GPU offload layers, CPU thread pool size):

1. Whole-number slider behaviour (snapping and fractional-input display consistency).
2. Integer-only numeric entry (no silent rounding of fractional text).
3. Coherent CPU control initialisation before the first hardware snapshot.

No Core settings changes, no profile schema changes, no launch semantics changes, no
unrelated controls, no new dependencies, no inference lifecycle operations, no publishing,
no staging/committing.

## Changed files

| File | Change |
| --- | --- |
| `InferenceManager.UI/ViewModels/ConfigurationViewModel.cs` | CPU range initialisation in the constructor; CPU slider maximum floor; same-integer resynchronisation in both slider handlers. |
| `InferenceManager.UI/Views/ConfigurationView.axaml` | Whole-number snapping properties on both sliders; integer parsing on both numeric inputs. |
| `InferenceManager.Tests/GpuCpuControlsUiBehaviourTests.cs` | Six new regression tests (21 → 27 in this file). |

All existing corrections, tests and reports preserved. `git status` shows only the
expected working-tree changes plus the untracked 9f.4a test additions and reports.

## Implementation decisions

### 1. Whole-number slider behaviour

- Both sliders now set `IsSnapToTickEnabled="True"`, `TickFrequency="1"`,
  `SmallChange="1"` in the production XAML, so pointer, keyboard and spinner
  interaction produce whole numbers only.
- View-model fix for the Atlas reproduction (CPU 2.1 then 2.4; GPU 4.1 then 4.3):
  in both `OnSliderValueChangedForGpu` / `OnSliderValueChangedForCpu`, the
  early-return branch taken when successive fractional positions round to the same
  authoritative integer now calls the corresponding `Sync*Display()` helper before
  returning. This forces the slider's visual value back onto the exact integer
  position, so the display can never end on a fractional value such as 2.4 or 4.3.
  All existing guards (feedback-loop suppression, above-range preservation, no
  spurious manual override) are unchanged.

### 2. Numeric input validation

Investigated the actual Avalonia 12.2.1 `NumericUpDown` implementation from the
tagged source:

- `Text` is a TwoWay styled property; user text flows through
  `OnTextChanged → SyncTextAndValueProperties(true, Text) → ConvertTextToValue`,
  which parses with `decimal.TryParse(text, ParsingNumberStyle, NumberFormat, …)`.
- Parse failures are caught internally: the control keeps its last valid `Value`
  and simply marks the spinner direction as invalid — the value is never coerced
  or rounded into the binding.
- Empty text produces `Value = null`, which is exactly the Auto representation
  used by the nullable settings.

Correction applied: both production `NumericUpDown`s set
`ParsingNumberStyle="Integer"`. With that style:

- `"6"` and `"24"` parse to exact integers and bind through unchanged (above-range
  integers are accepted, as required).
- `"2.6"` fails to parse and is rejected — the last valid configured value is
  preserved instead of being silently rounded to 3.
- Empty input still restores Auto (null setting, argument omitted).
- No slider maximum is imposed on either numeric control (`Minimum` unchanged:
  0 for GPU, 1 for CPU).

### 3. CPU initialisation before the first hardware snapshot

- The `ConfigurationViewModel` constructor now calls
  `RefreshCpuThreadsRange(null)` after vision evaluation, so the CPU control
  starts coherent regardless of hardware discovery timing.
- `RefreshCpuThreadsRange` now floors the slider maximum at the slider minimum
  (`CpuThreadsSliderMaximum = count is > 0 ? count : CpuThreadsSliderMinimum`,
  minimum 1), removing the previous max 0 / min 1 incoherence.
- Resulting initial state without hardware: `CpuThreads = null`,
  source text starts with "Auto" (or "Manual override" when a saved value exists),
  slider disabled with a valid range [1, 1], display value 1, numeric entry
  available, no `--threads` argument, no dirty state.

### 4. Headless control-level testing (test-harness note)

The control-level regression test drives a real `NumericUpDown` with the
production parsing settings and the real binding path. A detached Avalonia
control is never initialised headlessly (`IsInitialized` is set when a control
attaches to a visual tree, which requires a windowing platform), and
`NumericUpDown` only converts typed text to a value once initialised. The test
therefore invokes the same protected `InitializeIfNeeded` hook Avalonia uses
(via reflection on the pinned 12.2.1 assembly) so the genuine
text-parsing and binding path is exercised. This was established through a
scratch probe (since deleted) that traced each step: valid integer text
propagates to the view model, fractional text is rejected with the last valid
value preserved, empty text yields null (Auto), and direct `Value` changes bind
to the view model.

## Default resolution

Unchanged from 9f.4 and respecting SPECIFICATION.md §16: both controls start on
Auto (null) unless explicitly configured; the verified installed engine defaults
remain GPU offload auto and CPU generation threads -1 (automatic). No numeric
defaults are substituted from block count or processor counts.

## Regression coverage

Six new production-behaviour tests, all passing:

1. `SuccessiveFractionalSliderPositionsRoundingToTheSameIntegerEndAtWholeNumberDisplay`
   — exact Atlas reproduction (2.1→2.4 and 4.1→4.3 end at integer display).
2. `WholeNumberSliderPositionsEstablishWholeNumberAuthoritativeValues` — slider
   movement yields whole authoritative values for both controls.
3. `FractionalNumericEntryIsRejectedAndTheLastValidValueIsPreserved` — real
   control with `ParsingNumberStyle=Integer`: "6" binds 6, "2.6" is rejected
   (not rounded to 3), "24" above-range accepted exactly, empty restores Auto.
4. `InitialCpuAutoPresentationIsCoherentWithoutHardware` — coherent Auto state,
   valid disabled range, no argument, no dirty state.
5. `InitialCpuManualPresentationIsCoherentWithoutHardware` — coherent Manual
   state when a saved value exists before any snapshot.
6. `HardwareAvailabilityTransitionsKeepCpuRangeCoherent` — range and value stay
   coherent across hardware available → changed → unavailable.

All 21 previous 9f.4 tests retained unmodified; nothing weakened or removed.

## Verification evidence

- `git diff --check HEAD` — clean (exit 0; only the benign working-copy LF→CRLF
  advisory for the edited view model).
- `dotnet build .\InferenceManager.slnx -c Release` — succeeded, **0 warnings,
  0 errors**.
- `dotnet test .\InferenceManager.slnx -c Release --no-build` — **654 passed, 0
  failed, 0 skipped** (648 baseline + 6 new).
- Final on-disk state confirmed directly: XAML snapping/parsing properties, view
  model changes and the full test file inspected after the final build.
- Working tree contains only intended changes: modified `VisionSupport.cs`
  (9f.3b, preserved), UI `csproj` (`InternalsVisibleTo`, 9f.4, preserved),
  `ConfigurationViewModel.cs`, `ConfigurationView.axaml`, `PROJECT_STATUS.md`;
  untracked new test file and 9f.4/9f.4a reports. No staging, committing,
  publishing or inference operations.

## Retries

1. First control-level test run failed (expected 6, actual null): the control→VM
   binding never received a value because a detached control is not initialised
   headlessly. Two candidate fixes were probed (`BeginInit/EndInit` — ineffective
   because the logical root is only non-null for `TopLevel`; `new Window` —
   requires a windowing platform). The protected `InitializeIfNeeded` reflection
   hook resolved it; scratch probe deleted afterwards.
2. Scratch probe initially failed to compile (missing namespace for
   `AppServices`/`SettingsStore`); corrected by matching the usings used by the
   main test file.

## Limitations and Linux interactive checks

Automated tests cover view-model behaviour, XAML control properties and the real
`NumericUpDown` parsing/binding path (headless). They cannot establish:

- Visual layout, snapping feel and focus/tab order of the two rows on the Linux
  desktop (dark theme, spacing, no clipping).
- Real pointer drag and keyboard arrow behaviour on the deployed Slider
  (snap-to-tick is a control-level property; the tests assert the property and
  the view-model handling, not rendered pixels).
- Spinner button and mouse-wheel interaction end-to-end in the running app.

Recommended Linux acceptance checks (deferred to the 9f.4a Atlas/acceptance pass):

1. Drag each slider slowly across its range; the numeric box must always show a
   whole number and the authoritative setting must match the display.
2. Type `2.6` into the CPU numeric box: it must not become 3; the last valid
   value must persist. Type `24` (above the slider range): preserved exactly and
   shown in the launch preview as `--threads 24`.
3. Before/without hardware discovery, confirm the CPU slider is disabled with a
   coherent range and the source text reads Auto.
4. Reset to Auto for each control independently; confirm argument removal in the
   launch preview and that the other control is untouched.
5. Apply an older profile without these overrides; confirm both controls return
   to Auto, then restore the protected baseline.