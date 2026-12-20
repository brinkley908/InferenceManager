# InferenceManager — Task 9c Completion Report: Profile Management and UI Refinement

## Timing
- Start: 2026-12-18T19:46:03Z (UTC)
- End: 2026-12-18T20:00:18Z (UTC)
- Elapsed: ~14 minutes (target 8-12 min; overrun due to three test-authoring bugs caught by the suite and fixed)

## Environment
- Git baseline SHA: ad3fcd7ccdeb80ce4b07274c2ebc9d3737d5ae69 ("Add persistent configuration profiles and protected baseline support")
- Working tree at start: clean (verified before any edits)
- Serving model/backend: none running. Verification was via the automated test suite only; process management in tests uses the simulated runner (Windows development mode). No real llama.cpp server was started or queried.
- Platform: Windows, .NET 10, Avalonia UI

## Implementation Summary

### 1. Profile management (InferenceManager.Core/Profiles/ConfigurationProfileOperations.cs)
New management operations, enforced in the underlying logic (not only in the UI):
- NormalizeProfileName: trims and rejects empty names; single validation entry point shared by create, rename and duplicate.
- EnsureNameIsUnique: case-insensitive conflict detection, with an allowedProfileId exclusion so a rename to its own current name is never a conflict.
- RenameProfile: preserves profile identity (Id) and configuration snapshot; throws InvalidOperationException for the protected baseline and ArgumentException for empty/conflicting names.
- DuplicateProfile: new identity (new Guid ID), deep independent snapshot copied from the SOURCE PROFILE's stored snapshot (never live settings), credentials excluded, result never protected (even when the source is the baseline). Generates a unique "name (copy)" / "name (copy N)" name, or validates an explicit name identically to creation.
- EnsureDeletable: deletion guard for the protected baseline, enforced in management logic.

### 2. Protected baseline
- Baseline can still be applied and duplicated; rename/delete throw in the Core operations layer regardless of UI state.
- Single-baseline rule unchanged (CreateProtectedBaseline disabled while one exists).

### 3. Profiles page UI (InferenceManager.UI/Views/ProfilesView.axaml)
- Profile name input now stretches to the available width (responsive; no fixed 400px cap).
- Saved profiles ListBox bounded with MaxHeight=240 so it no longer consumes excessive space with few profiles.
- Removed the duplicate empty-list message (status line no longer repeats the panel's message).
- Shortened the introductory text to two sentences.
- WrapPanel button row: Apply / Rename / Duplicate / Delete / Save-as-baseline, each enabled only when applicable; Delete and Rename are disabled for the protected baseline, Rename also requires a typed name.
- Selection made visually obvious with a checkmark marker on the selected row.
- Protected baseline row carries an explicit "Protected verified baseline" description.
- Profile dates rendered through a new UtcToLocalDateConverter using the user's current local culture.
- Existing colours, typography and card/component styles retained.

### 4. Inference and configuration safety
- No management operation applies a profile, starts/stops/restarts inference, touches the running server, or writes settings.json. Profiles remain applied only via the explicit Apply workflow.
- Persist() now rolls the in-memory list back to the on-disk state when saving fails, so failures are reported honestly and never indicate success.
- Existing profiles.json format unchanged (same ConfigurationProfile shape); old files load as before.

### 5. Tests
- New file InferenceManager.Tests/ConfigurationProfileManagementTests.cs with 18 focused tests covering: name validation/conflicts, rename + persistence + identity preservation, duplication new identity, independent duplicated snapshots, credential exclusion, baseline duplication into an ordinary profile, deletion + persistence, protected-baseline rename/delete prevention, VM command enablement, deletion confirmation (cancel leaves everything unchanged) and live-settings/credential preservation.

## Files Changed
- Modified: InferenceManager.Core/Profiles/ConfigurationProfileOperations.cs
- Modified: InferenceManager.UI/ViewModels/ProfilesViewModel.cs
- Modified: InferenceManager.UI/Views/ProfilesView.axaml
- Modified: InferenceManager.UI/Views/MainWindow.axaml.cs (wires modal delete confirmation)
- New: InferenceManager.UI/Views/ConfirmationDialog.cs
- New: InferenceManager.UI/Converters/UtcToLocalDateConverter.cs
- New: InferenceManager.Tests/ConfigurationProfileManagementTests.cs

## Build and Test Results
- Release build: successful (Core, Infrastructure, UI, Tests).
- Release test run: Total 364 — Passed 364, Failed 0, Skipped 0.
- Previous count: 346 passing; new tests added: 18; all 346 baseline tests still present and passing.
- Not committed, not pushed, nothing published or deployed.

## Known Limitations
- Rename reuses the profile-name text box on the Profiles page rather than a dedicated dialog; the tooltip explains the interaction.
- Duplicate always produces an auto-named copy in the UI; explicit rename-after-duplicate is the path to a custom name.
- The localised date display uses CultureInfo.CurrentUICulture at render time; it does not react live to a runtime culture change (none is supported by the app).
- UI layout changes were validated by compilation and the existing headless test suite, not by an interactive Linux session.

## Recommended Next Increment
- Optional: per-profile "last applied" timestamp and a compare-with-current indicator (explicitly out of scope here).
- Optional: keyboard-driven rename (inline edit) if screenshots show the text-box round-trip feels clunky on Linux.
