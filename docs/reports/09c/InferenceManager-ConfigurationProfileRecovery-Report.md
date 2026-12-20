# InferenceManager — Task 9c.1 Configuration Profile Recovery Report

- Date: 2026-12-19 (UTC)
- Repository: . · branch main at ad3fcd7 · working tree left dirty, nothing staged, committed, pushed or deployed
- Agent session window: ~13:00–14:25 UTC (≈1h 25m elapsed agent time; independent manual testing not performed in this session)

## Scope recovered

Resumed the interrupted Task 9c.1 (Configuration Profile Integration and Collapsible Configuration Sections) without repeating inventory or recreating completed work. All six modified tracked files and the untracked dialogs/converter/tests from the interrupted attempt were preserved and completed.

## 1. Profile management access restored

ConfigurationView.axaml was fully restructured. A fixed header (outside the scrolling area) now hosts the integrated profile toolbar bound to the existing shared ProfilesViewModel instance owned by ConfigurationViewModel:

- Profile selector ComboBox (displaying profile name plus a protected-baseline marker).
- Explicit "Apply profile" button (ApplySelectedProfileCommand) — selecting never applies.
- "Save profile" (UpdateSelectedProfileCommand) — overwrite requires explicit confirmation; the default handler refuses.
- "Save as…" (SaveAsProfileCommand) — dedicated empty-name prompt; the new snapshot is selected but never applied (TryCreateProfileWithName now passes selectProfileId).
- "Manage profiles…" — opens a modal window hosting the existing ProfilesView with the same shared view model, exposing rename, duplicate, delete, protected baseline and creation.

The standalone Profiles sidebar entry remains removed: every operation is reachable through the toolbar or the Manage dialog. Save settings remains a separate, always-visible control.

## 2. Dialog wiring corrected

MainWindow previously called WireProfileHandlers in its constructor, but App assigns DataContext via an object initializer after construction, so wiring always silently no-oped. MainWindow now observes the control's own PropertyChanged event for DataContextProperty: on each DataContext change the previous ConfigurationViewModel's ManageProfilesRequested handler is detached before the current context is wired, preventing duplicate subscriptions. Deletion confirmation (default refusal), overwrite confirmation, rename prompt (prepopulated) and Save-as prompt (empty) reuse the existing ConfirmationDialog and NamePromptDialog.

## 3. Collapsible sections

The six existing view-model expansion properties (PathsSectionExpanded, NetworkSectionExpanded, InferenceSectionExpanded (default expanded), VisionSectionExpanded, MonitoringSectionExpanded, LaunchCommandSectionExpanded) are now bound two-way to six independent Expanders. Expand All / Collapse All commands are exposed as toolbar buttons. Expansion state lives on the view model, so it survives page navigation. Validation summary, the model warning, Save settings and the status line sit in a fixed footer, always reachable regardless of expansion state.

## 4. Model restoration

ModelsViewModel restores SelectedModel by exact ordinal path match against the configured SelectedModelPath after every discovery and whenever settings change. When no exact match exists the list selection clears but the configured path is retained unchanged; an unavailable path is reported as a warning on the Models page and persistently on the Configuration page (ModelPathWarningText / HasModelPathWarning). No code path substitutes another model. Vision state, model-dependent controls and the generated launch command refresh through the existing settings-changed pipeline.

## 5. Configuration refresh

ConfigurationViewModel now subscribes to the shared MonitoringSettings.PropertyChanged, so monitoring-only changes — including profile application, which mutates the live Monitoring object in place — refresh the page's monitoring controls and metric rows (MetricsChanged continues to drive row rebuilding). Immediate monitoring behaviour is preserved. No profile operation starts, stops or restarts inference.

## Defects fixed from the interrupted work

1. Constructor-time dialog wiring (always null DataContext) → DataContext-observable wiring with clean detachment.
2. Missing profile toolbar and Expanders in ConfigurationView.axaml → full restructure.
3. Save as did not select the new snapshot → selection by id on Persist.
4. Discovery dropped the saved model selection → exact-path restoration.
5. No unavailable-model warning → Models page status + persistent Configuration page warning.
6. Monitoring-only profile application did not refresh configuration controls → MonitoringSettings.PropertyChanged subscription.

## Verification

- Release build: successful (Avalonia 12.2.1 compiled the new XAML including the fixed Grid layout, six Expanders and the toolbar).
- Full Release test suite: 372 passed, 0 failed, 0 skipped (364 pre-existing tests preserved + 8 new regression tests in InferenceManager.Tests\ConfigurationRecoveryRegressionTests.cs covering Save-as selection semantics, Save-as prompt gating and cancellation, overwrite confirmation, monitoring-only refresh via profile application and direct settings change, exact model restoration with no substitution, unavailable-path warning and expansion commands).

## Files changed

Modified: InferenceManager.Core/Profiles/ConfigurationProfileOperations.cs, InferenceManager.UI/ViewModels/ConfigurationViewModel.cs, MainViewModel.cs, ModelsViewModel.cs, ProfilesViewModel.cs, InferenceManager.UI/Views/ConfigurationView.axaml, MainWindow.axaml.cs, ProfilesView.axaml (the two Views changes originate from the interrupted work and were completed here).
New untracked: AGENTS.md, PROJECT_STATUS.md, InferenceManager.UI/Views/ConfirmationDialog.cs, NamePromptDialog.cs, InferenceManager.UI/Converters/UtcToLocalDateConverter.cs, InferenceManager.Tests/ConfigurationProfileManagementTests.cs, InferenceManager.Tests/ConfigurationRecoveryRegressionTests.cs.

## Remaining limitations

- Linux runtime acceptance NOT complete; verification was Windows-only.
- Interactive UI behaviour (dialog modality, expander layout, toolbar wrapping) is validated only via successful compilation and headless unit tests, not by running the application.
- Nothing was staged, committed, pushed or deployed, per instructions.
