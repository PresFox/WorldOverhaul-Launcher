# UI-R7: the Snap checkbox's box is cut off, the Underground toggle is greyed out on most buildings, and F1 / F3 shortcuts

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 80)
Phase: post-plan UI rounds (user feedback on the Building Editor)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor (edits are accepted only here)
Read-only inputs: none
Baseline: no Git in this tree. The tree is as UI-R6 left it (accepted by Fable before this dispatch):
the tool bar holds a title, a Menu button, six image mode buttons and image Undo / Redo, the
palettes show by mode, and the two translucent cards float over the 3D view (`ViewStrip` left,
`ViewTopRow` top-right, themed by `Editor\Ui\OverlayTheme.cs`). The Debug build has 0 errors,
`--self-test` passes 59/59 and `--ui-smoke-test` passes every check (read `TotalChecks` in
`Editor\Tests\UiSmokeTests.cs` for the count). Read the files as they are; do not assume older layouts.
Dependencies: UI-R6 (accepted). Do not touch `OverlayTheme` or the cards' structure beyond what A needs.
Report path: docs\agent-work\ui-rounds\UI-R7-report.md

## Goal and non-goals
The user sent a zoomed screenshot of the top-right card at 14:50 and wrote: "Snap doesn't fit and
underground doesn't work." Two causes, both confirmed on a capture of the published build:
- The Fluent `CheckBox` control theme places its 20 px box inside a 32 px tall, top-aligned grid
  (box at y 6..26). The Snap checkbox is built with `Height = 22` (`BuildViewTopRow`), so the
  bottom 4 px of the box are cut off and the box shows as a "U".
- `EditorWindow.Underground.cs` disables the Underground toggle whenever the document has no
  `$UNDERGROUND_MESH_WORKSHOP` directive (phase 3 tied the view to the underground model). The
  fixture and nearly every building have none, so the underground view (see-through soil, the
  camera allowed below ground, underground connection placement) is unreachable.

Then the user asked for two shortcuts (verbatim): "F1 -> when grid is disabled -> enable grid;
F1 -> when grid is enabled, but snapping disabled -> keep grid enabled, enable snapping; F1 ->
disable grid; F3 -> toggle underground mode." Fable reads F1 as a three-state cycle: no grid ->
grid -> grid + snapping -> no grid (the third step also turns snapping off, so the cycle returns
to its start; snapping alone is still available through the checkbox).

Goal: the checkbox box is whole at the card's size, the Underground toggle works for every loaded
building (showing the declared underground model when there is one), and F1 / F3 drive the grid,
snapping and the underground view from the keyboard. Non-goals: no change to the card's colours
or `OverlayTheme`, to the snap steps, to `ToolState`, to the viewport, to the tool bar, no packages.

## Done when
- UI-R7-A: the Snap checkbox (`SnapEnabled`) shows its whole box: the theme's 20 px square and
  its border lie inside the CheckBox's own bounds, the label's vertical centre is within 3 px of
  the box's centre, and the card `ViewTopRow` is at most 38 px tall. Suggested: `Height = 26`
  (with `MinHeight = 0`) so the theme's top-aligned box grid is cut only in its empty bottom
  margin, plus `VerticalContentAlignment = Top` and `Padding = (4, 7, 2, 0)` so the 11 px label
  centres on the box; or reach the theme's inner box grid after `ApplyTemplate()` and centre it.
  Any approach that meets the assertions in C and keeps the theme's box and check glyph is fine.
- UI-R7-B: the Underground toggle (`UndergroundToggle`) is enabled whenever a session exists.
  `UpdateUnderground` / `DisableUnderground`: without a declaration the underground model is
  cleared as today (`Host.Viewport.UndergroundScene = null`, `_undergroundNmf/_undergroundMtl`
  reset, status text empty) but the toggle stays enabled and keeps its checked state, with the
  tooltip "Underground view: see-through soil, camera below ground (no $UNDERGROUND_MESH_WORKSHOP
  model declared)"; with a declaration the tooltip is "Underground view: see-through soil, camera
  below ground, and the declared underground model" and the model loads as today. Before any
  session (`_session == null`, before the first load) the toggle may stay disabled. A reload or
  another building keeps the view: where the load path creates the new `ToolState` and seeds
  `SnapStep` (`EditorWindow.cs`, "a reload or another building keeps the chosen snapping"), also
  seed `_toolState.UndergroundView` from the toggle and keep `Host.Viewport.ShowUnderground` in
  step (calling `SetUndergroundView(_undergroundToggle.IsChecked == true)` is enough; do not
  refit the camera when the toggle is off).
- UI-R7-E: F1 cycles the grid and snapping, handled in `EditorWindow.OnKeyDown` for the whole
  window (before the `IsKeyboardFocusWithin` guard that keeps the letter keys F / G / L / X to the
  viewport; F1 and F3 never type a character, so they work while a text box has focus too;
  `e.Handled = true`): grid off (whatever snapping says) -> grid on, snapping unchanged; grid on
  and snapping off -> grid on, snapping on; grid on and snapping on -> grid off and snapping off.
  "Grid" is `_gridToggle.IsChecked`, "snapping" is `_snapEnabled.IsChecked` (so the existing
  `ApplySnap` and `SnapStepSetting` keep doing the work). Tooltips: Grid "Grid (G; F1 cycles grid,
  grid + snap, off)", Snap "Snap placed and dragged points to the step beside (F1 cycles grid,
  grid + snap, off)".
- UI-R7-F: F3 toggles the underground view (`_undergroundToggle.IsChecked` flipped when the
  toggle is enabled, else ignored), handled in the same place, `e.Handled = true`. The
  Underground tooltips of B end with "(F3)".
- UI-R7-C: tests. `ui.toggles`: after `ForceLayout`, find the checkbox's box (the `Border` named
  `NormalRectangle` among `snapEnabled.GetVisualDescendants()` — `using Avalonia.VisualTree;`) and
  its label (the `TextBlock` whose `Text` is "Snap" among the descendants) and assert, in the
  checkbox's coordinates (`TranslatePoint` to `snapEnabled`): box top >= -0.5, box bottom <=
  `snapEnabled.Bounds.Height + 0.5`, |label centre - box centre| <= 3, and
  `row.Bounds.Height <= 38` for `ViewTopRow`. `ui.spatial.underground` (`CheckSpatialUnderground`):
  the toggle is enabled without a declaration and its tooltip contains "no $UNDERGROUND_MESH_WORKSHOP";
  `window.ShowUndergroundView(true)` sets `window.Host.Viewport.ShowUnderground` and
  `window.ToolState.UndergroundView` to true, `ShowUndergroundView(false)` back to false; with the
  missing-file declaration the "Underground mesh file not found" status still appears and the
  window keeps working; after Undo the toggle is still enabled. A new check `ui.keys`
  (`TotalChecks` + 1), driven through the headless window input like `ui.viewport.input`
  (`window.KeyPress(Key.F1, RawInputModifiers.None)` from `Avalonia.Headless`, then
  `Dispatcher.UIThread.RunJobs()`): starting from the defaults (grid on, snapping off,
  underground off; set them explicitly first), F1 -> grid on and `SnapEnabled` checked and
  `window.ToolState.SnapStep` equal to the dropdown's step; F1 -> grid off, snapping off,
  `SnapStep` 0; F1 -> grid on, snapping off; then with the Outline search `TextBox` focused
  (`.Focus()`), F1 still cycles (grid on -> snapping on) and the text box's text is unchanged;
  F3 -> `UndergroundToggle` checked and `window.Host.Viewport.ShowUnderground` true; F3 -> both
  false; finally restore grid on, snapping off, underground off.
- UI-R7-D: `dotnet build` 0 errors and no new warnings, `--self-test` 59/59, `--ui-smoke-test`
  all checks green; README's view-controls paragraph says the Underground view works for every
  building and adds the declared underground model when there is one, and the keyboard sentence
  ("Undo/Redo/Save (Ctrl+Z/Y/S) ...") gains F1 (grid, grid + snap, off) and F3 (underground view)
  next to F / G / L / X; the report written.

## Contracts
- Names kept: `SnapEnabled`, `SnapBox`, `UndergroundToggle`, `WireToggle`, `ViewTopRow`,
  `ViewStrip`, `StatusUnderground` and every other existing name.
- `EditorWindow.ShowUndergroundView(bool)` stays public and drives the toggle; the App's
  `--screenshot --underground` path keeps working.
- `SnapStepSetting`, `ApplySnap`, the snap steps and the checkbox semantics are unchanged; F1 and
  F3 only flip the existing toggles / checkbox, so every state change still flows through them.
- The letter keys F / G / L / X keep their viewport-focus guard; F1 / F3 are window-wide.

## Context to read
- `Editor\Ui\EditorWindow.Palettes.cs`: `BuildViewTopRow` (the checkbox, the toggles, the card),
  `SetUndergroundView`.
- `Editor\Ui\EditorWindow.Underground.cs`: `UpdateUnderground`, `DisableUnderground`,
  `LoadUndergroundAsync`, `ShowUndergroundView`.
- `Editor\Ui\EditorWindow.cs`: the load path where the new `ToolState` is created and `SnapStep`
  is seeded; `SmallToggle`; `OnKeyDown` (Ctrl+Z / Y / S, then F / G / L / X behind the
  viewport-focus guard).
- `Editor\Ui\ToolState.cs`: the `UndergroundView` property and what it affects.
- `Editor\Viewport\BuildingViewport.cs` / `BuildingViewport.Render.cs`: `ShowUnderground`,
  `UndergroundScene`.
- `Editor\Tests\UiSmokeTests.cs`: `CheckToggles` (`ui.toggles`), `CheckSpatialUnderground`,
  `CheckViewportInput` (how `window.MouseDown` / `KeyPress` drive the headless window), `Report`,
  `Find<T>`, `ForceLayout`, `TotalChecks`.
- `README.md`: the view-controls paragraph (search for "Underground") and the keyboard sentence
  (search for "Ctrl+Z").

## Files and ownership
May change: `Editor\Ui\EditorWindow.Palettes.cs`, `Editor\Ui\EditorWindow.Underground.cs`,
`Editor\Ui\EditorWindow.cs` (only the load-path seeding, `OnKeyDown` and the tooltips),
`Editor\Tests\UiSmokeTests.cs`, `README.md`.
May create: `docs\agent-work\ui-rounds\UI-R7-report.md`, `test-work\` (your smoke output).
Must not change: everything else, in particular `Editor\Ui\OverlayTheme.cs`, `Editor\Ui\ToolState*.cs`,
`Editor\Viewport\*`, `Editor\Formats`, `Editor\Sources`, `Editor\assets\**`, other tests, `App\`,
both `.csproj` files and both `packages.lock.json`, `build.ps1`, `status.md`, `docs\` other than
your report.
Never: delete anything, add packages, add or edit image files, touch files outside the working directory.

## Implementation freedom
How the checkbox is sized (A lists two ways), where the tooltip strings live, and how the
underground state is re-applied after a load are yours. Keep every existing public and named
surface listed above.

## Verification (run by the worker; Fable reruns the main command once)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
- `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` -> "Build succeeded", 0 errors, no new warnings.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` -> "59/59 checks, 0 failed, 0 skipped", exit 0.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` -> "<TotalChecks + 1>/<TotalChecks + 1> checks, 0 failed, 0 skipped", exit 0; `test-work\ui-smoke\building-editor.png` shows the whole checkbox box and an enabled Underground toggle.
Required test cases: the `ui.toggles` box / label / card-height assertions, the reworked
`ui.spatial.underground` and the new `ui.keys` as in C.
Allow rules needed: PowerShell(dotnet:*), PowerShell(Get-ChildItem:*), PowerShell(Get-Content:*),
PowerShell(Select-String:*), PowerShell(Test-Path:*), PowerShell(New-Item:*),
PowerShell(Copy-Item:*), PowerShell(Get-Item:*), PowerShell(Measure-Object:*).

## Budget, checkpoint and stop rules
Turn budget 80. Milestones: (1) the checkbox fit, build green; (2) the Underground toggle always
enabled and the state kept across loads; (3) F1 / F3 in `OnKeyDown` with the tooltips; (4) tests
adapted, `ui.keys` added, both suites green; (5) README and the report. Take milestone 1 as a small concrete first step. If a smoke check outside your scope
fails for a reason you cannot fix within the "may change" list, stop and report it with the
failing assertion text. Continue the in-scope test, code and fix loop autonomously. Report missing
contracts, unsafe conflicts, unavailable environment or repeated failures instead of inventing
requirements. No nested agents, no permission changes, no commits, merges or deploys.

## Required return
The report from the role prompt: STATUS, task and workspace, changed paths and behaviour, each
verification command with exit status and result, outstanding risks and decisions for Fable,
resume checkpoint if unfinished. Write it to the report path and repeat it in your reply. Only
Fable accepts.
