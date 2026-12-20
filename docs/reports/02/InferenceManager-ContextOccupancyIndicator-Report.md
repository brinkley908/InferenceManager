# AIM Task 2e — Context Occupancy Visual Indicator Correction

## Timestamps
- Start: 2026-12-17 18:43:38 +00:00
- End: 2026-12-17 18:49:43 +00:00
- Total duration: ~6 minutes
- Build duration: ~5 s (Release, 0 warnings / 0 errors)
- Test duration: ~5 s wall (test host reported 3 s run)

## Root cause
The Context Occupancy indicator's visible thickness was delegated to the Fluent2
ProgressBar theme template. Setting `Height="14"` on the control only sizes the
control's allocation; the template's internal track/indicator geometry does not
follow the control height, so the rendered bar remained visually thin. Task 2c's
attempt to retemplate ProgressBar globally was incorrectly scoped and was
reverted in Task 2d. Both approaches were avoided; instead the dependency on the
theme ProgressBar template was removed entirely.

## Implementation rationale
Per the task's preferred approach, a dedicated locally rendered read-only
occupancy indicator was introduced, avoiding any dependency on the Fluent2
ProgressBar template (global or local):
- The track is a `Border` with an explicit `Height="14"`, `CornerRadius="3"` and
  a lighter background (#FF3B414D) than the card surface (#FF20242E), so the
  unfilled track stays visually distinguishable against the dark card.
- The filled indicator is a child `Border` (stretching the full 14 DIU track
  height) whose `Width` is computed in code-behind:
  `trackWidth * clamp(percent, 0, 100) / 100` via the pure static method
  `ContextOccupancyCard.CalculateFillWidth(percent, trackWidth)`.
- Width updates are driven by `AvaloniaObject.PropertyChanged` subscriptions on
  the card's `Value` property (percentage changes) and the track's `Bounds`
  property (card resizing), so the fill always tracks both value and geometry.
- Threshold colours are preserved exactly: the same WarningLevel switch (0
  normal #FF3E7C5A, 1 amber #FFB59A3A, 2 orange #FFC97B32, 3 red #FFC94A3E)
  now sets the fill's `Background` instead of the old bar's `Foreground`.
- Unavailable measurement / visibility behaviour is preserved: the track's
  `IsVisible` binds to the existing `HasValue` property, and unavailable
  measurements (NaN, non-positive) yield a zero-width fill.

## Files modified
- `InferenceManager.UI/Controls/ContextOccupancyCard.axaml` — replaced the
  theme-styled `ProgressBar` with the local track/fill indicator.
- `InferenceManager.UI/Controls/ContextOccupancyCard.cs` — fill-width
  computation (`CalculateFillWidth`), resize/value-driven width updates,
  warning brush applied to the fill; doc-comment updates.
- `InferenceManager.UI/Assets/Styles.axaml` — removed the redundant
  `ProgressBar[Name=occupancyBar]` height style (no longer required).
- `InferenceManager.Tests/ContextOccupancyIndicatorTests.cs` (new) — focused
  regression tests for the fill-width presentation logic (13 test cases).

## Indicator sizing and proportional width mechanism
- Track height: fixed 14 DIU (`Height="14"` on the track Border; the fill
  stretches to fill it).
- Fill width: `CalculateFillWidth` clamps the occupancy percentage to [0, 100]
  and scales it against the track's laid-out width. 0 % → 0 px; 100 % → full
  track width; intermediate values are exactly proportional. Card resizing
  changes the track bounds, which triggers recomputation.

## Unrelated progress bars unaffected
No global ProgressBar styles or templates were introduced or modified.
`MetricCard`, GPU utilisation, GPU memory, system memory, CPU utilisation and
other Monitoring progress bars still use the untouched Fluent2 defaults. The
only removed style was the occupancy-specific one.

## Regression coverage
New tests (`ContextOccupancyIndicatorTests`): exact proportional widths for 0,
25, 50, 80, 90, 95, 100 %; zero fill for non-positive percentages; clamping of
over-full percentages; zero fill before the track is laid out (resize edge);
safe handling of unavailable measurements (NaN / infinite geometry).

## Build and test
- `dotnet build -c Release` → succeeded, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build` → Passed: 291, Failed: 0, Skipped: 0
  (278 baseline + 13 new).

## Outstanding
- Live visual verification on Linux (indicator thickness, track contrast,
  resize responsiveness) has NOT been performed in this session.
