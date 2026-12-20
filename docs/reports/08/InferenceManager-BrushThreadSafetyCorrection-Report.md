# InferenceManager — Brush Thread Safety Correction Report

- **Date:** 2026-12-18 (UTC)
- **Task:** Investigate and fix the intermittent Release-test failure
  `ActivityStatusIndicatorPresentationTests.EveryActivityStateHasADefinedAccentBrush`
  (`System.InvalidOperationException: The calling thread cannot access this object
  because a different thread owns it.` at `InferenceActivityMonitoringTests.cs:707`,
  stack: Avalonia `Dispatcher.VerifyAccess` → `AvaloniaObject.GetValue` →
  `SolidColorBrush.get_Color`).
- **Scope:** Brush cache in `InferenceActivityText` (Task 8b additions), one test cast,
  one new regression test. No publish, no commit. All uncommitted Task 8b changes preserved.

## Timeline (UTC)

| Phase | Start | Finish | Elapsed |
|---|---|---|---|
| Investigation (root cause, probe of Avalonia 12.2.1 brush threading) | 16:01:10 | ~16:06:55 | ~5 m 45 s |
| Release build of the solution | 16:07:00 | 16:07:04 | 3.7 s |
| Test run 1 (Release, --no-build) | 16:07:13.886 | 16:07:18.833 | 4.9 s |
| Test run 2 (Release, --no-build) | 16:07:18.849 | 16:07:23.448 | 4.6 s |
| Test run 3 (Release, --no-build) | 16:07:23.449 | 16:07:28.030 | 4.6 s |

## Root cause

Order-dependent, cross-thread sharing of a thread-bound mutable Avalonia object:

1. `InferenceActivityText.StateAccentBrushes` is a static cache of
   `Avalonia.Media.SolidColorBrush` instances. Its static initializer runs on
   whichever thread first touches the class — under xUnit's parallel test
   execution that is an arbitrary test-class worker thread.
2. In the installed Avalonia version (12.2.1), mutable `AvaloniaObject`s such as
   `SolidColorBrush` are bound to the thread that creates/owns them. Reading a
   brush property (here `brush.Color` in the failing test) from a different thread
   throws `InvalidOperationException` via `Dispatcher.VerifyAccess`.
3. Whether the test passed depended on whether the xUnit thread that ran
   `EveryActivityStateHasADefinedAccentBrush` happened to be the same thread that
   triggered the static brush-cache initialization. The previous run passed all 328
   tests only because the scheduler placed both on one thread; it is inherently
   intermittent under parallelisation.

Confirmed empirically with a throwaway net10.0 probe project referencing
Avalonia 12.2.1: a `SolidColorBrush` created on one thread throws
"The calling thread cannot access this object because a different thread owns it"
when `.Color` is read on another thread; the immutable equivalent
(`SolidColorBrush.ToImmutable()` → `Avalonia.Media.Immutable.ImmutableSolidColorBrush`,
public, implements `IBrush`/`ISolidColorBrush`/`IImmutableBrush`) was read from 8
concurrent threads with 0 failures.

## Fix (narrowly scoped)

1. **`InferenceManager.UI/ViewModels/InferenceActivityText.cs`** —
   `CreateAccentBrushes()` now freezes each cached brush with the supported
   Avalonia API `SolidColorBrush.ToImmutable()` and stores the immutable instances.
   Immutable brushes are safe to read from any thread while preserving:
   - identical colours (same `Color` values, unchanged palette constants),
   - shared-palette behaviour (`TelemetryCollectionAccentBrushes` still aliases the
	 same instances as the activity accents),
   - reference identity per state (`Assert.Same` caching semantics unchanged),
   - `IBrush` typing used by all existing bindings — no XAML/binding change needed.
2. **`InferenceManager.Tests/InferenceActivityMonitoringTests.cs`** —
   - `EveryActivityStateHasADefinedAccentBrush`: the cast changed from the
	 thread-bound `SolidColorBrush` class to the `ISolidColorBrush` interface. The
	 assertion (`brush.Color.A == 255` for every state) is unchanged and still
	 meaningful; it now also exercises the cross-thread read that previously failed.
   - Added one focused regression test,
	 `CachedAccentBrushesAreImmutableSoTheyAreSafeAcrossThreads`, asserting every
	 cached activity and telemetry-collection accent brush is an
	 `Avalonia.Media.IImmutableBrush` (the thread-safe representation), so a future
	 regression to mutable cached brushes fails deterministically rather than
	 intermittently.
3. No test parallelisation was disabled, no tests skipped, no exceptions suppressed.

## Verification results

- **Release build:** `dotnet build -c Release` — succeeded, 0 warnings, 0 errors
  (16:07:00–16:07:04 UTC).
- **Test runs (Release, `dotnet test --no-build`, three consecutive runs):**
  - Run 1: **Passed — 329 passed, 0 failed, 0 skipped** (4.9 s)
  - Run 2: **Passed — 329 passed, 0 failed, 0 skipped** (4.6 s)
  - Run 3: **Passed — 329 passed, 0 failed, 0 skipped** (4.6 s)
- Total is 329 (328 original tests, all passing, plus the one new regression test);
  meets the "minimum 328 passing on every run" requirement with no intermittent
  failures across the three consecutive runs.
- Working tree after the fix contains only the expected uncommitted modifications:
  `InferenceActivityMonitoringTests.cs`, `InferenceActivityText.cs`, plus the
  pre-existing Task 8b changes `MonitoringViewModel.cs`, `MonitoringView.axaml`
  (untouched by this task). No publish, no commit performed.
