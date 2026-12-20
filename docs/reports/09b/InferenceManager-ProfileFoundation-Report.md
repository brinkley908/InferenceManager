# Task 9b — Configuration Profile Foundation — Completion Report

- **Repository:** . (InferenceManager)
- **Baseline:** HEAD c85b1b1, clean working tree, 336/336 Release tests passing (verified at task start)
- **Start time:** 2026-12-18T18:45:49 UTC
- **Finish time:** 2026-12-18T19:22 UTC (approximate; report written immediately after final verification)
- **Total elapsed:** ~35 minutes
- **Commit/push:** None performed, as required. Working tree left with uncommitted changes.

## 1. Actual serving model/backend

Not verifiable from this host: no InferenceManager or llama-server process is running, and no live settings exist under %APPDATA%\InferenceManager on this Windows machine (confirmed in Task 9a). The documented target remains the Qwen4-35B-A3B Q4_K_M GGUF on the LM Studio bundled llama.cpp backend on Linux (SPECIFICATION.md §10) — a documentation fact, not observed runtime state.

## 2. Implementation summary

### New Core files (no changes to InferenceServerSettings or existing persistence)
- `InferenceManager.Core\Profiles\ConfigurationProfile.cs` — profile entity: stable `Id` (GUID), `Name`, `CreatedUtc`, `IsProtectedBaseline`, and an independent `Snapshot` that reuses `InferenceServerSettings` (no parallel configuration types).
- `InferenceManager.Core\Profiles\ConfigurationProfileStore.cs` — persists profiles as `profiles.json` in the same configurable per-user ApplicationData directory as `settings.json`, using the identical atomic write pattern (tmp file + move). Missing or corrupted storage loads as an empty list and the damaged file is left untouched; the settings file is never touched by profile storage.
- `InferenceManager.Core\Profiles\ConfigurationProfileOperations.cs` — snapshot creation and application:
  - `CreateProfile` deep-copies live settings via the existing JSON serialization conventions (fresh lists/dictionaries; snapshot never shares mutable state) and nulls `ApiKey` so credentials are never persisted in profiles.
  - `ApplyToLiveSettings` restores every supported field (backend path and library directories, model search directories and selected model, API host/port, context size, parallel slots, GPU devices, split mode, auto-fit, flash attention, unified KV cache + per-slot limit, K/V cache quantisation, mock-models toggle, vision enablement + projector path, and the full MonitoringSettings sub-object including metric and per-GPU preferences as fresh collections) onto the shared live settings instance. `ApiKey` is deliberately not copied, so applying always preserves the currently configured credential. Applying only mutates settings — it never starts, stops or restarts inference.

### UI
- `ProfilesViewModel` rewritten from placeholder to a functional MVVM view model: lists saved profiles (sorted by name), creates a named profile from current live settings (name validation, duplicate-name rejection, persisted immediately via the store), creates the protected verified baseline (single-baseline rule; button disables once a baseline exists), and applies the selected profile only on the explicit Apply command. Selection alone changes nothing. Status text explains that inference-related changes take effect on the next manual start or restart and that the Configuration page Save workflow remains the only path to persistence.
- `ProfilesView.axaml` rewritten to match the existing page style (sectionTitle/muted/card/accent classes): saved-profile list with empty-list message, protected-baseline marker, Apply and Create-baseline buttons with tooltips, create-profile card, status line.
- `MainViewModel` now constructs `ProfilesViewModel(services)`.

### Tests (new file, 10 tests)
`InferenceManager.Tests\ConfigurationProfileTests.cs`:
1. ProfileRoundTripPersistsEverySupportedConfigurationField — full-field round-trip through the store.
2. MissingProfileStorageLoadsEmptyList.
3. CorruptedProfileStorageLoadsEmptyListAndLeavesFileUntouched — recovery does not destroy storage.
4. ApiKeyIsNeverPersistedInProfileStorage — key absent from file and from reloaded snapshot.
5. ProfileSnapshotsAreIndependentOfLiveSettingsAndEachOther — mutable collections are not shared.
6. ApplyingProfileUpdatesLiveSettingsAndPreservesTheCurrentApiKey — credential preserved, all fields restored.
7. ApplyingProfileRaisesSettingsChangeNotifications — bindings update; no ApiKey notification.
8. ApplyingProfileNeverTouchesTheInferenceLifecycle — controller stays Stopped, nothing launched.
9. ProtectedBaselineFlagRoundTripsAndIsVisibleAfterReload.
10. SavingProfilesDoesNotTouchTheSettingsFile.

## 3. Build and test results

- Release build: **0 warnings, 0 errors** (one transient MVVMTK0034 warning during development was fixed; final build clean).
- Previous test count: **336**. New tests added: **10**.
- Full Release run: **Passed 346, Failed 0, Skipped 0** (~3 s test duration).
- Git diff summary (uncommitted):
  - Modified: `InferenceManager.UI/ViewModels/MainViewModel.cs` (+1/-1), `InferenceManager.UI/ViewModels/ProfilesViewModel.cs`, `InferenceManager.UI/Views/ProfilesView.axaml`
  - New: `InferenceManager.Core/Profiles/` (3 files), `InferenceManager.Tests/ConfigurationProfileTests.cs`

## 4. Known limitations

- Profile duplication, renaming, deletion, comparison, import/export and backend-version pinning are deferred, as scoped.
- The protected baseline is enforced only against creating a second baseline; deletion protection arrives with the deletion feature.
- The baseline is seeded from whatever the live settings are when the user clicks "Save current settings as protected baseline" — there is no hard-coded Qwen4 baseline yet.
- Profiles are stored unencrypted (consistent with existing settings.json handling); API keys are excluded from profiles by design.
- No save-on-exit was added (pre-existing behaviour retained deliberately).
- The UI page was verified by successful XAML compilation and binding checks at build time; no interactive GUI session was run on this host.

## 5. Recommended next focused increment

Profile management operations: rename, duplicate (including duplicating the baseline for experiments) and delete, with deletion guardrails for the protected baseline, plus profile comparison and import/export (credentials always excluded).
