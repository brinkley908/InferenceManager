# Task 9a — Configuration Profile Inventory Report

- **Repository:** . (InferenceManager)
- **Baseline:** HEAD c85b1b1 ("Add embedded build identification and persistent sidebar version display") — confirmed via `git rev-parse HEAD`
- **Working tree:** Clean before and after investigation (`git status --porcelain` empty)
- **Start time:** 2026-12-18T18:27:20 UTC
- **End time:** 2026-12-18T18:29:03 UTC
- **Total elapsed:** ~1 minute 43 seconds
- **Mode:** Strictly read-only. No source, spec, config or test files modified. No build/test run (baseline already verified). No inference processes started or stopped. No commits.

## 1. Actual serving model and backend

**Unknown / not applicable on this machine (confirmed).** No `InferenceManager` or `llama-server` process is running here, and no settings file exists at `%APPDATA%\InferenceManager\settings.json` (checked: `Test-Path` → False). The application has evidently never been run on this Windows host. Per SPECIFICATION.md §9/§10, the intended target configuration is the Qwen4-35B-A3B Q4_K_M GGUF served by the LM Studio bundled llama.cpp backend on Linux — this is a documentation fact, not an observed runtime state.

## 2. Existing functionality (confirmed)

### Single-configuration persistence (the de-facto "one implicit profile")
- `InferenceServerSettings` (InferenceManager.Core\InferenceServerSettings.cs) — the single authoritative, UI-independent settings object with `INotifyPropertyChanged`. It already contains every field a profile needs except backend identity/version and profile metadata:
  - Backend: `LlamaServerPath`, `BackendLibraryDirectories`
  - Model: `SelectedModelPath`, `ModelSearchDirectories`, `UseMockModels`
  - Compute: `GpuDevices`, `SplitMode`, `AutoFit`, `ContextSize`, `ParallelSlots`, `FlashAttention`
  - KV cache: `KvUnified`, `KvUnifiedPerSlotContext`, `KCacheQuantization`, `VCacheQuantization`
  - Vision: `EnableVision`, `SelectedProjectorPath` (with `Validate()` enforcing projector-when-vision rule)
  - Network/auth: `ApiHost`, `ApiPort`, `ApiKey`
  - `MonitoringSettings` sub-object
- `SettingsStore` (InferenceManager.Core\SettingsStore.cs) — persists one `settings.json` under the per-user ApplicationData folder; atomic write (tmp + move); corrupted/missing file falls back to defaults.
- `AppServices` (InferenceManager.UI\AppServices.cs:22) loads settings once at startup; `ConfigurationViewModel.Save()` (line 578-581) is the **only** caller of `SettingsStore.Save` — persistence is explicitly user-initiated ("Unsaved changes" status otherwise). There is **no save-on-exit**.

### Profiles UI
- `ProfilesViewModel` (InferenceManager.UI\ViewModels\ProfilesViewModel.cs) is a pure placeholder stub; `ProfilesView.axaml` renders only `PlaceholderPanel`. The stub text states "Saved configuration profiles will be managed here once profile persistence is implemented. No profiles exist yet." No profile model, store, service, or tests exist anywhere in the solution (grep for `Profile` across all .cs returns only these two UI stubs plus one Linux path-helper mention).

### Manual start/stop/restart is enforced (Task 9a item 4)
- `InferenceServerController` (InferenceManager.Core\InferenceServerController.cs) exposes explicit `StartAsync`/`RestartAsync` with lifecycle guards. Nothing subscribes to settings `PropertyChanged` to auto-start or auto-restart: applying/changing configuration never touches inference. The UI actively informs users of this: `ConfigurationViewModel.EvaluateVisionState` shows "Inference is running — a manual restart is required for vision changes to take effect." / "Vision changes take effect on the next manual start or restart." SPECIFICATION.md §73 ("manual user control") and §1088 ("No automatic inference startup is permitted in any phase") are honoured. **No defect found here.**

### Credential handling
- `ApiKey` is a secret by design: `LaunchCommandBuilder.BuildArguments` passes it verbatim only to the real process; `BuildPreview`/`BuildEndpoint`/log paths redact it (`RedactedSecret = "********"`, `SecretRedactor.Redact` in `InferenceServerController.cs:468`). `ApiKeyPipelineTests` covers all six paths (actual launch args, redacted preview, sync preservation, save/reload, structured args, log redaction).
- The key is stored **in plain text** inside `settings.json` (SettingsStore uses raw `JsonSerializer` with no encryption/DPAPI). This matches current scope but conflicts with SPEC §854's spirit for future *exports*.

### Existing test coverage relevant to profiles
- `SettingsStoreTests`: defaults-on-missing-file, **SavedSettingsRoundTrip** (single settings round-trip), corrupted-file fallback, PropertyChanged member names, atomic replacement.
- `ApiKeyPipelineTests`: credential preservation/redaction pipeline.
- **Zero profile round-trip coverage exists** — no test file references profiles at all.

## 3. Missing functionality (confirmed)

Everything the SPEC requires for profiles is absent:
- Profile entity (name, protected flag, creation info, backend version pin — SPEC §228, §557-562, §785)
- Profile store/repository and multi-profile persistence
- Create / rename / duplicate / delete / apply / compare / import / export
- Protected verified-baseline profile (SPEC §785, acceptance criterion §1113 "Load the protected baseline profile", §1121 restart, §1122 baseline restore)
- Backend identity/version property (only an executable *path* is stored; no version capture — SPEC §228 pinning requirement)
- LM Studio backend support (SPEC §215-228 describes LM Studio bundled backend discovery; `BackendCapabilityProbe` exists but is limited to projector-argument probing of a given executable)
- Config backup / schema migration / export (SPEC §20) — none implemented
- Any profile tests

## 4. Potential defects / risks (observations, not changes)

1. **Settings loss on exit:** changes only persist via the explicit Save command; quitting with "Unsaved changes" silently discards them. Pre-existing behaviour; SPEC §1120 requires persistence across restarts, so Task 9b should consider (or explicitly defer) save-on-exit.
2. **Plaintext API key on disk:** acceptable for local settings; must be excluded from any future profile *export* (SPEC §854).
3. **Silent fallback to defaults on corruption:** `SettingsStore.Load` swallows corruption with no backup or migration (SPEC §20 requires backup + migration). Pre-existing; defer.
4. **No versioned schema:** System.Text.Json defaults give forward/backward tolerance (missing members → field initializers), which is why `EnableVision`/monitoring compatibility works, but there is no schema version marker for future migration.

## 5. Recommended Task 9b scope (smallest safe increment)

**In scope:**
1. Core: a `ConfigurationProfile` record (Name, IsProtectedBaseline, optional CreatedUtc) and a `ProfileStore` that saves each profile as one serialized `InferenceServerSettings` JSON (either `profiles\<name>.json` files or one `profiles.json` index). Reuse `SettingsStore`'s atomic-write pattern. **No changes to `InferenceServerSettings` itself** — it already carries every configurable field; adding backend-version pinning can wait for actual backend-discovery work.
2. Core: create / duplicate / rename / delete / load (apply) operations. Apply = copy profile fields into the live shared `InferenceServerSettings` instance (the existing PropertyChanged fan-out then updates all pages for free). Exclude `ApiKey` from any export/serialize path used for import/export.
3. Protected baseline: seed from the §10 working configuration on first run; refuse delete/overwrite.
4. UI: replace the `ProfilesViewModel` placeholder with real commands reusing the existing placeholder-free navigation; keep application side-effect-free with respect to inference (apply only mutates settings; start/restart stays manual — matches the enforced rule).
5. Tests: round-trip tests in the existing test-project style — save/reload each configurable field (model path, GPU devices, ctx, slots, KV settings, vision/projector), baseline protection, credential exclusion from export, corrupted-profile fallback.

**Out of scope (later increments):** import/export file interchange format, profile comparison, backend version pinning, LM Studio backend discovery, schema versioning/migration framework, settings backup, DPAPI/encrypted credential storage, save-on-exit (decide separately).

This avoids duplicate functionality (the settings object and atomic store are reused, not reimplemented), avoids schema changes, and preserves the mandatory manual-start invariant.

## 6. Commands executed

- `Get-Date`, `git rev-parse HEAD`, `git status --porcelain`, `git log --oneline -3`
- Read-only file inspection (grep/glob/view) over Core, UI, Tests and SPECIFICATION.md
- `Test-Path %APPDATA%\InferenceManager\settings.json` (False) and process list check (no llama-server/InferenceManager)
- Report written to this file; file existence verified afterwards

## 7. Final Git status

Clean working tree; HEAD still c85b1b1; no files created, modified or committed inside the repository (this report is stored outside the repo in the user's Downloads folder).

## 8. Confirmed vs assumed

- **Confirmed:** all code/test/spec findings above; git state; absence of running inference processes and of a local settings file.
- **Assumed:** that the intended production deployment is Linux (per SPEC §821+ and DEPLOY-LINUX-X64.md); that the "actual serving model" question refers to the production Linux host, which is not this machine and therefore unverifiable from here.
