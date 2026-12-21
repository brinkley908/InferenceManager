# Task 9f.1 — GPU Offload and CPU Thread Pool Controls Investigation

- **Repository:** InferenceManager, branch `main`, HEAD `9ee97e8` (confirmed via `git log --oneline -3`).
- **Working tree before investigation:** `M PROJECT_STATUS.md`, `M SPECIFICATION.md` (pre-existing modifications, preserved untouched). No other changes; no untracked files.
- **UTC start:** 2026-12-21 21:19:00 (system clock)
- **UTC finish:** 2026-12-21 21:36:17 (system clock, after report written and verified)
- **Actual elapsed:** ~17m17s. **Estimated:** 5–10m (exceeded; extended by the strict exchange-schema and GGUF reader source review). No retries, no interruptions.
- **Mode:** Strictly read-only investigation. No implementation changes, no existing documentation modified, no builds, no tests run, no inference lifecycle operations, no hardware probing, no backend execution, no staging or committing. The only new file is this report.

## 1. Current implementation behaviour (confirmed by repository source)

### GPU-related settings today

- `InferenceServerSettings` (`InferenceManager.Core\InferenceServerSettings.cs`) holds `AutoFit` (bool, default **true**), `GpuDevices` (List<string>, empty = backend default) and `SplitMode` (nullable string, null = backend default). There is **no GPU layer offload property and no CPU thread property anywhere in the solution** (grep for `n-gpu-layers`, `--threads`, `-ngl`, `tbatches` returns nothing in production code).
- `LaunchCommandBuilder.BuildArgumentPairs` (`InferenceManager.Core\LaunchCommandBuilder.cs`) generates:
  - `--device <joined>` **only when** `GpuDevices.Count > 0` — omission means backend default device selection.
  - `--split-mode <value>` only when `SplitMode` is non-null/non-blank.
  - `--fit on` **only when `AutoFit` is true**.
- **What AIM currently generates when Automatic GPU fitting is checked vs unchecked:**
  - Checked → `--fit on` is passed explicitly (matches SPECIFICATION.md §10 baseline).
  - Unchecked → **the `--fit` argument is simply omitted**. AIM never passes `--fit off`, `--n-gpu-layers 0` or any other argument that would explicitly disable the capability. Omission therefore hands the decision to the backend's own default for layer offload, whose value for the installed LM Studio bundled backend is **not established from this repository** (see §7). This omission-vs-explicit-disable distinction is exactly the pattern SPECIFICATION.md §16 requires to be preserved for the new controls: *omission of a backend argument must not be conflated with explicitly disabling the corresponding capability*.
- `BackendCapabilityProbe` (`InferenceManager.Core\VisionSupport.cs:378`) only distinguishes llama.cpp-family executable names for projector arguments. It has no knowledge of offload/thread arguments.

### CPU thread support today

- None. `HostInventory.LogicalProcessorCount` exists (`InferenceManager.Core\Hardware\HardwareModels.cs:75`; populated on Linux from cpuinfo parsing in `InferenceManager.Infrastructure.Hardware\HostReaders.cs:75`, on Windows from `Environment.ProcessorCount` at line 221). **Physical core count is not collected anywhere** — no `lscpu`, `nproc` or physical-core parsing exists.
- `LlamaCppTelemetryParser` (`InferenceManager.Infrastructure.LlamaCpp\LlamaCppTelemetryParser.cs`) parses runtime slot/throughput lines (`n_slots`, `n_ctx_slot`, `n_gen`, `tg`, …) but captures no startup lines carrying effective `n_threads`, layer placement or offload decisions. Whether the installed backend even emits such startup lines (e.g. `n_threads = `, layer-offload progress) must be verified on the Linux host; upstream llama.cpp does log device/layer placement at load time, but this build's behaviour cannot be assumed.

### Settings persistence and profile paths

- `SettingsStore` serialises `InferenceServerSettings` directly with plain `System.Text.Json` (`InferenceManager.Core\SettingsStore.cs`); missing JSON members fall back to field initialisers. New **nullable** properties therefore round-trip automatically and old settings files stay compatible (null ⇒ automatic).
- Profiles are `ConfigurationProfile.Snapshot` objects of the same settings type (`InferenceManager.Core\Profiles\ConfigurationProfile.cs:34`); `ConfigurationProfileOperations.ApplyToLiveSettings` copies fields explicitly, so **it must be extended** for any new property.
- The portable exchange format (`InferenceManager.Core\Profiles\ConfigurationProfileExchange.cs`) is a **strict schema**: `SchemaVersion = 1`, explicit property allowlists, `ValidateConfiguration` rejects both unknown properties ("Configuration contains an unsupported property.") and missing required ones (`RequiredConfigurationProperties` must all be present). Consequently:
  - Adding the new properties to the exporter makes new documents **unimportable by older builds** regardless of choices, and old v1 documents become "incomplete" for a v2-required-property policy.
  - Recommended handling: bump `SchemaVersion` to 2; importer accepts v1 (new properties absent → treated as automatic/null) and v2 (new properties required). The existing envelope code already distinguishes newer-than-supported versions with a clear message, so the mechanism is in place. Whether to bump the exporter version immediately or after a compatibility window is a decision for Richard (see §11).
- `ConfigurationComparison.Compare` (`InferenceManager.Core\Profiles\ConfigurationComparison.cs:220-260`) lists rows explicitly per group; two new rows ("GPU offload layers", "CPU inference thread pool size") belong in the Inference group. Comparison of null (automatic) vs a number must be defined (likely "Automatic (n)" style display, mirroring the existing `Row(label, left, right)` pattern).

### UI wiring today

- `ConfigurationViewModel` (InferenceManager.UI\ViewModels\ConfigurationViewModel.cs) uses CommunityToolkit `[ObservableProperty]` with `partial void OnXChanged` → `SettingChanged()` → guarded `WriteBackToSettings()` (`_isLoading`/`_writeBackInProgress` guards at lines ~30–37, 395–417). Model selection on the Models page writes `Settings.SelectedModelPath` directly (`ModelsViewModel.cs:148`), which fans back through `OnSettingsPropertyChanged` → `LoadFromSettings()`. This is the natural trigger point for recomputing automatic offload/thread values when the model or backend changes.
- `ConfigurationView.axaml` uses the established `Grid ColumnDefinitions="260,*"` label/control pattern inside the "Inference settings" Expander. **No `Slider` control is used anywhere in the UI yet** (grep confirms); `NumericUpDown` is the established integer input (`Increment`, `Minimum`, `Maximum` set per-control). Avalonia 12.2.1 provides `Slider` with `Minimum`/`Maximum`/`SmallChange`; whole-number increments follow from integer binding plus `SmallChange="1"`.

## 2. Model-specific default availability

- **Confirmed:** AIM already owns a GGUF key-value metadata reader — `GGUFMetadataReader.TryRead` (`InferenceManager.Core\VisionSupport.cs:112-336`) parses format v2/v3 headers and the KV section, skipping unknown types safely. It currently materialises only vision/identity string keys; **`<architecture>.block_count` (the model layer count) is skipped, not captured**. Capturing it requires a small, low-risk extension of the existing reader (add a case for `{arch}.block_count` and a `BlockCount` member on `GGUFModelMetadata`); no new parsing infrastructure is needed.
- **Key finding — do not conflate layer count with an offload default.** A GGUF file's `block_count` tells how many layers the model *has*; it is not an engine-recommended offload count. No standard GGUF key expresses "recommended n-gpu-layers" for a given model, and inventing one would violate the "never invent a numeric default" rule. Model-specific *offload defaults* therefore remain **unestablished** until the installed backend's behaviour is verified (§8 commands); if the backend itself computes offload at load time (e.g. under `--fit on` or automatic fitting), the honest UI representation is **Auto**, not a number.
- Split-model shard filtering (`GGUFFileNames.IsSecondarySplitShard`) and projector exclusion already guarantee the reader is pointed at the primary shard; a block-count read should use the same selection logic.

## 3. Engine default availability (CPU threads)

- Upstream llama.cpp-family servers default `--threads` to the processor count (and expose `--threads-batch` separately), but **the installed backend is the LM Studio bundled llama.cpp build** (`...llama.cpp-linux-x86_64-nvidia-cuda13-avx2-2.86.1` per SPECIFICATION.md §10). Its defaults, accepted argument names and any LM Studio-injected environment overrides are **unverified for this deployment**. LM Studio's own GUI defaults are also not guaranteed to equal the standalone engine's defaults.
- Physical core information is not currently collected. If a thread control needs a physical-core count for its slider maximum or validation guidance, that requires a new reader (e.g. `/proc/cpuinfo` `cpu cores`/siblings, or `lscpu`), which should only be built if verification shows it matters. **Processor counts are not engine defaults** — they are at most slider-maximum evidence, per SPECIFICATION.md §16 ("Model layer counts and CPU counts alone do not establish defaults").
- Effective runtime thread counts may be observable from the backend's own startup log (upstream prints lines like `n_threads = N`); `LlamaCppTelemetryParser` would need new tolerant patterns **only if** the installed backend actually emits them — verify first, then parse. This is the only way to obtain "effective runtime values" without additional polling; it must remain display/diagnostic evidence, never a silent conversion of an omitted argument into an explicit one.

## 4. Proposed control semantics

### Settings representation

- Add two **nullable** properties to `InferenceServerSettings`: `GpuOffloadLayers` (`int?`) and `CpuThreads` (`int?`). Null = automatic/omitted (today's behaviour); non-null = explicit user value. This mirrors the existing `SplitMode`/`KCacheQuantization` nullable pattern and keeps existing settings.json files and profiles byte-compatible (absent → null → no new argument emitted).
- Validation (`InferenceServerSettings.Validate` and `PreLaunchValidator`): reject negative or zero-ambiguous values consistently with the verified backend semantics established on Linux (see §8). Do not hard-code an upper bound as an error; above-range values must be permitted (SPECIFICATION.md §16).

### Launch command generation

- `LaunchCommandBuilder.BuildArgumentPairs`: emit `--n-gpu-layers <value>` and `--threads <value>` **only when the respective property is non-null**. Argument names to be confirmed against the installed backend's `--help` (§8). Omission must remain the automatic path; displaying a backend default in the UI must never cause an argument to start being emitted.
- Interaction with `AutoFit`: recommended relationship — when Automatic GPU fitting is checked and no explicit offload value is set, keep generating exactly `--fit on` and nothing else (today's verified baseline). An explicit offload value is an independent, user-initiated override; if both are present the UI should warn (not block) that the backend's behaviour with `--fit on` plus `--n-gpu-layers N` is backend-defined and must be verified before relying on it. Never silently clear either value.

### Slider + numeric input behaviour

- Bind both controls to the same nullable int source. Avalonia pattern: `Slider` (`Minimum`, `Maximum`, `SmallChange=1`, `IsSnapToTickEnabled`) beside a `NumericUpDown` (`Increment=1`, no `Maximum`, or a very large ceiling). The "value above slider maximum" requirement means the slider must be driven by a clamped *display* projection while the authoritative value lives in the settings property:
  - Keep the exact value in the VM property and settings; never clamp it.
  - Derive the slider position as `Math.Clamp(value, Minimum, Maximum)` for display only.
  - Guard against binding feedback: when the slider's Maximum changes (model change, dynamic recomputation) or during `LoadFromSettings`, suppress the slider→VM path with the existing `_isLoading`/`_writeBackInProgress`-style guard so the above-range value survives. This is the same re-entrancy discipline `ConfigurationViewModel` already applies to settings write-back; the same pattern should wrap slider synchronisation, ideally encapsulated in a small testable Core helper (e.g. a `SliderRangeSync` style class) rather than inline XAML converters, keeping inference logic out of the UI.
  - Moving the slider deliberately writes the clamped-to-range value as the new explicit value (spec: "Moving the slider explicitly selects a new value"); typing a number writes the exact value even above the slider maximum, with the slider visually pinned at maximum.

### Intelligent defaults — resolution hierarchy (per control, independently)

1. Explicit user value or saved-profile value (non-null property) — always wins, never overwritten.
2. Verified model-specific default supported by the selected engine — currently **nothing verified exists** (see §2); if Linux verification finds none, this tier is permanently "not applicable" for the current backend and must be displayed as such, not guessed.
3. Verified installed-engine default — obtainable only via the §8 verification commands; until then unknown.
4. Automatic / engine-managed — the honest fallback: display "Auto" with a source note ("engine decides at load time" / "no verified numeric default"), keep the property null, emit no argument.

- Re-evaluation triggers: `SelectedModelPath` change (model layer count becomes known/unknown) and backend executable change. Both already fan out through `Settings.PropertyChanged`; the VM hook belongs in the existing `OnSettingsPropertyChanged` path. Explicit user overrides survive model/engine changes (only the *automatic* display and slider range change).
- Reset-to-default actions: per-control "Reset" restoring the property to null (automatic), independent of the other control. After reset the launch preview must show the argument omitted, matching the baseline.

### Proposed UI layout (approved design, existing styling)

Inside the existing "Inference settings" Expander, two new rows in the established `260,*` grid, each: label | horizontal `StackPanel` containing `Slider` (stretch) + `NumericUpDown` (width ~120, `Increment=1`) + small "Reset" button + muted source/status text ("Auto — engine decides" / "Model layers: 48" / "Above slider range"). Placement immediately below the existing "Automatic GPU fitting" row keeps GPU concepts adjacent; the thread row can follow or open a future "CPU" grouping without layout churn. ToolTips carry the semantics (null = backend default; slider range is guidance, not a hard limit). No new sections, no redesign.

### Suggested slider ranges (provisional; confirm against verified backend limits)

- GPU offload layers: 0 … model `block_count` when known (from extended GGUF metadata); when the model is unknown/unreadable, a conservative default maximum (e.g. 128) purely as slider *range*, explicitly labelled as a range, with typed values always allowed above it. 0 semantics (all-CPU vs backend-defined) must be verified, not assumed — upstream treats `-n-gpu-layers 0` as CPU-only but this build is unverified.
- CPU threads: 1 … logical processor count when available (`HostInventory.LogicalProcessorCount` already exists); physical-core count once collected, if verification shows it matters. Range is guidance only.

## 5. Backward compatibility checklist (eventual changes)

| Area | Required change | Compatibility note |
|---|---|---|
| `InferenceServerSettings` | Add `int? GpuOffloadLayers`, `int? CpuThreads` | Absent JSON ⇒ null ⇒ today's launch behaviour exactly |
| `Validate()` / `PreLaunchValidator` | Range checks only once backend semantics verified | No hard-coded numeric defaults |
| `ConfigurationViewModel` | Two observable properties + change hooks + reset commands | Reuse `_isLoading` guard discipline |
| `ConfigurationView.axaml` | Two slider+input rows | Established styling; no redesign |
| `LaunchCommandBuilder` | Two conditional argument pairs | Omission preserved when null |
| Backend adapters | None required for launch (args flow through runner) | Windows simulation unaffected (arg-count logging only) |
| Saved profiles (`profiles.json` snapshots) | Old snapshots deserialize with nulls | No migration needed |
| Protected baselines | Unaffected; remain usable | Baseline launch args unchanged |
| Profile comparison | Two new rows; define null-vs-value display | Additive |
| Profile exchange | **Schema version decision required** (see §1) | Importer must accept v1 (absent ⇒ automatic) and v2 |
| settings.json | None (plain STJ tolerance) | Old files load unchanged |
| Regression tests | New scenarios (§9) | Existing 558 must stay green |

## 6. Recommended implementation increments

1. **9f.2 — Core settings + argument generation + tests.** Nullable properties, `Validate()` rules (per verified §8 semantics), `LaunchCommandBuilder` pairs, comparison rows, exchange v2 handling, profile apply/round-trip tests. No UI. Independently verifiable via the existing test suite. *Risk: exchange versioning decision — needs Richard's approval.*
2. **9f.3 — GGUF block-count metadata capture + tests.** Extend `GGUFMetadataReader` (`{arch}.block_count`), surface via existing metadata plumbing; feeds slider range and validation guidance only, never a fabricated default.
3. **9f.4 — UI controls.** Slider+NumericUpDown pair with the clamped-display sync helper (Core, unit-tested), reset actions, source/status text, model-change re-evaluation. *Risk: Avalonia slider feedback loops during load/maximum changes — mitigated by the guard pattern and dedicated tests.*
4. **9f.5 — Linux interactive acceptance.** Verify argument acceptance, defaults, effective runtime values against the installed backend; confirm no lifecycle side effects; protected baseline restore check.

Dependencies: 9f.2 first (defines representation); 9f.3 independent; 9f.4 depends on both; 9f.5 gates any claim of "verified default". Each increment keeps existing launch behaviour identical when the new properties are null.

## 7. Required future test coverage (recommendations)

- Null (automatic) properties produce byte-identical launch arguments to today's builder (protected baseline preservation).
- Explicit values produce exactly `--n-gpu-layers N` / `--threads N` with the typed value, including values above slider maximum; no clamping anywhere in settings→preview→profile→exchange paths.
- Slider/numeric sync helper: slider moves write value; typed above-range value pins slider display at maximum; maximum change does not lose the value; load/model-change/apply-profile/reset do not clobber explicit values (guard tests mirroring `ModelSelectionSyncTests` style).
- Round trips: settings.json, profiles.json snapshot, profile apply, exchange export/import v1→v2 and v2→v2, legacy v1 import with absent properties ⇒ automatic.
- Comparison shows new rows and null-vs-value differences.
- Model change with/without readable block_count; unreadable file ⇒ unknown, never guessed.
- No test or UI action triggers inference lifecycle (existing invariant tests continue to cover; add assertions that changing the new properties raises no controller events).
- Production UI event wiring beyond VM tests: manual Linux acceptance (9f.5) plus a Windows-simulated smoke check of the Configuration page rendering, since Avalonia binding behaviour (slider ↔ NumericUpDown feedback) is not fully exercised by headless VM tests.

## 8. Proposed Linux verification (unexecuted, revised by Atlas)

Use the configured backend and library directories in SPECIFICATION.md. Check version and filtered help in memory, including wrapped defaults, and read CPU topology. The original draft wrote a temporary help file and searched the system journal. Omit both. Defer metadata inspection to 9f.3. No inference or service actions.

Verification targets: exact argument names accepted (`--n-gpu-layers` vs `-ngl`), their documented defaults for this build, `--fit` semantics when combined with explicit layer counts, whether `--threads` exists and its default, whether startup output exposes effective values without polling, and whether any model-specific recommendation metadata exists in the Qwen4 GGUF.

## 9. Findings classification

**Confirmed by repository source:** all §1–§5 statements about current code; absence of offload/thread settings; strict exchange schema; nullable-property precedent; guard patterns; absence of any `Slider` usage; absence of physical-core collection.

**Confirmed by existing project evidence:** 558 passing Release tests at `9ee97e8` (per PROJECT_STATUS.md); backend family name and path from SPECIFICATION.md §10; `--fit on` baseline argument behaviour covered by `LaunchCommandBuilderTests`; vision `--mmproj` arguments previously verified via `--help` on the installed backend (LaunchCommandBuilder comment) — proof that the §8 verification approach is feasible.

**Requires verification against the installed Linux backend (§8):** `--n-gpu-layers`/`--threads` availability and defaults; `--fit` interaction semantics; startup-log effective values; physical-core sourcing relevance; GGUF block-count presence in the Qwen4 file; whether LM Studio injects overrides.

## 10. Unknowns and assumptions

- **Unknown:** installed backend's offload/thread argument names, defaults and semantics; whether GGUF files carry any offload recommendation; effective runtime thread count observability; LM Studio environment overrides.
- **Assumed:** the production backend remains the SPECIFICATION.md §10 LM Studio bundled build; SPECIFICATION.md §16 wording governs the control contract; the 558-test baseline holds (not re-run — read-only task).
- **Explicitly rejected:** treating model layer count, logical or physical CPU counts as engine defaults; inventing numeric defaults; converting omitted arguments into explicit ones merely because a default is displayed; clamping typed values to slider ranges.

## 11. Outstanding decisions for Richard

1. Exchange schema: bump to version 2 now (new documents unimportable by older builds) or hold export at v1 with optional-property import first?
2. Whether to collect physical core count now (new reader) or defer until §8 verification shows it affects the thread control.
3. Approval of the §6 implementation increments and the §8 verification script execution on Linux.