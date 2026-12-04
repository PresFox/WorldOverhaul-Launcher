# UI-R9b: the Menu and mode buttons move to a floating bar at the bottom centre of the 3D view; the Menu window fits its content; the category scroll lands at the top

## Assignment
Executor: Claude subagent (Opus), 2026-09-23 18:20. The user switched coding work from DeepSeek
to Claude subagents at 18:13.
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
(edits are accepted only here).
Baseline: no Git. The tree is as UI-R9 left it (built and reviewed by Fable: Debug build 0
warnings, `--self-test` 63/63, `--ui-smoke-test` 37/37): eight image mode toggles in the tool
bar after the Menu button (`EditorWindow.cs` ~114-177: `AppTitle`, `MenuButton`, `ModeBar`
with `ModeMesh`, `ModeBuilding`, `ModeConnections`, `ModeAssembly`, `ModeConstruction`,
`ModeEffects`, `ModeEditIni`, `ModeRouting`, then `UndoButton`, `RedoButton`, `SaveButton`),
the side panel driven by the mode (`EditorWindow.Panels.cs`), the Menu window
(`Editor\Ui\MenuWindow.cs`), the floating view controls over the viewport (`ViewStrip` top-left
with Cut / Grid / Labels / Effects, `ViewTopRow` top-right with Snap / Underground / Wireframe,
both placed by `BuildingViewportHost.SetControls`, styled by `Editor\Ui\OverlayTheme.cs`).
Report path: docs\agent-work\ui-rounds\UI-R9b-report.md

## The user's request (2026-09-23 18:15, from an annotated screenshot)
"Keep the top left cut controls and buttons where they are, but put the row of top buttons in
the center of the viewer on the bottom." The row of top buttons is the Menu button and the eight
mode buttons. Undo / Redo / Save were not part of it and stay top-right; the title stays top-left.

## Done when
- UI-R9b-A: `MenuButton` and `ModeBar` (same names, order, images, 56 px size, tooltips and
  behaviour) leave the tool bar and sit in a floating dock named `ModeDock` over the 3D view:
  horizontally centred on the viewport host, 12 px above its bottom edge, a translucent dark
  card in the style of the view strip's cards (`OverlayTheme`), padding 6, the Menu button then
  the eight mode toggles with spacing 4 (the Menu button may keep a slightly larger gap, at most
  12 px, before the modes). The card has a background, so clicks on it never reach the viewport;
  outside the card the viewport stays hit-testable as today. Place it through
  `BuildingViewportHost.SetControls` (add a bottom-centre slot beside the existing two) so it
  lies above the GL control and the overlay like the other floating controls, and it must exist
  in the headless smoke tests too (the banner path). The tool bar keeps `AppTitle` at the left
  and `UndoButton`, `RedoButton`, `SaveButton` at the right; remove the now-empty star/auto
  scaffolding the title needed and let the bar take the height of its remaining content.
- UI-R9b-B: sizes. `MinWidth` 1100 / `MinHeight` 700 stay. At 1100x700 the dock lies fully inside
  the viewport host's bounds with at least 8 px to each side; at 1500x950 the dock's centre x is
  within 2 px of the host's centre x and its bottom edge 12 ± 2 px above the host's bottom edge
  (bounds translated to the window). The dock never overlaps the view strip or the top row.
- UI-R9b-C: the Menu window fits its content. Today (380 x 560) the Editor card's "Quit" button
  is cut off at 143 % scaling. Use `SizeToContent = SizeToContent.Height` (keep `Width = 380`,
  `CanResize = false`, centred on the owner) and drop the fixed `Height`; if the headless
  window then reports a zero or stale height, measure the root panel at width 380 and set
  `Height` from `DesiredSize.Height` plus the chrome. Every one of the thirteen named controls
  must lie inside the window's bounds.
- UI-R9b-D: `ScrollOutlineToCategory` (EditorWindow.Outline.cs / Panels.cs) brings the header to
  the TOP of the visible Outline when enough rows follow it (scroll to the last item first, run
  the layout, then `ScrollIntoView(header)`, or set the ScrollViewer offset directly); otherwise
  the list is scrolled to its end. Today `ScrollIntoView` alone leaves the header as the last
  visible row.
- UI-R9b-E: tests in `Editor\Tests\UiSmokeTests.cs`. `NamedControls` gains `ModeDock`.
  `ui.layout`: at both sizes the dock is inside the host with the margins of B, centred at
  1500x950, nothing clipped (`CheckNamedBounds` + `CheckNoClippedTextOrButton` over the dock's
  buttons), and it does not intersect `ViewStrip` or `ViewTopRow`; drop the old assertion that
  `ModeRouting` lies left of `UndoButton`. `ui.menu`: after `ShowMenu()`,
  `Dispatcher.UIThread.RunJobs()` and a `ForceLayout` of the menu window, every named menu
  control's bounds translated to the menu window lie inside the window's `Bounds`, and
  `MenuQuit`'s bottom edge is above the window's client height. `ui.modes`: unchanged except
  that the bar-order assertion (left edges increasing) now reads the buttons inside the dock;
  for Effects assert the "visualization" header's top edge is within one row height of
  `OutlineList`'s top edge or the list's ScrollViewer is at its end. `TotalChecks` stays 37.
- UI-R9b-F: README: the tool bar and modes paragraphs describe the bottom-centre dock, the
  thinner tool bar (title, Undo / Redo / Save) and the Menu window height.
- UI-R9b-G: verification, run ONCE at the end (the user asked for no builds or test runs while
  the code is being written): `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug`
  (0 errors, no new warnings); `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test`
  (63/63, 0 failed, 0 skipped); `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
  (37/37). Fix what fails and rerun only the failing suite. Then write the report.

## Added by the user at 18:24 ("Also, put the undo / redo button aligned with the viewer, and make sure they are wired to ctrl z and ctrl y")
- UI-R9b-H: `UndoButton` and `RedoButton` (same names, images, sizes, enablement) leave the
  tool bar's right end and sit in the tool bar row right-aligned to the viewport column: their
  right edge within 2 px of the viewport host's right edge (bounds translated to the window),
  at both window sizes. `SaveButton` stays at the window's right end above the side panel. The
  tool bar becomes a Grid whose columns mirror the body's (the viewport column and the side
  panel column with its margins), or any layout giving the same result. Assert the alignment in
  `ui.layout`.
- UI-R9b-I: Ctrl+Z undoes and Ctrl+Y (and Ctrl+Shift+Z) redoes the session from anywhere in the
  window (viewport focused, a button focused, the side panel focused), except inside the ini
  `TextBox`, whose own undo keeps the keys. Implement as window `KeyBindings` with `KeyGesture`s
  or in `OnKeyDown` before the viewport-focus guard; the buttons' tooltips keep "(Ctrl+Z)" /
  "(Ctrl+Y)". Extend `ui.keys`: after `window.AddDirective("$WORKERS_NEEDED")`, with the
  viewport focused (a headless click on it) `KeyPressQwerty(Key.Z, RawInputModifiers.Control)`
  restores the directive count, `KeyPressQwerty(Key.Y, RawInputModifiers.Control)` re-adds it;
  the same with `ModeBuilding` focused; with the ini `TextBox` focused (EditIni mode) Ctrl+Z
  leaves the session's directive count unchanged; undo the added directive at the end so the
  document is clean. `TotalChecks` stays 37.

## Files and ownership
May change: `Editor\Ui\EditorWindow.cs`, `Editor\Ui\EditorWindow.Panels.cs`,
`Editor\Ui\EditorWindow.Outline.cs`, `Editor\Ui\EditorWindow.Palettes.cs`, `Editor\Ui\MenuWindow.cs`,
`Editor\Ui\OverlayTheme.cs` (only to add a card style if the existing one does not fit),
`Editor\Viewport\BuildingViewportHost.cs` (the bottom-centre slot), `Editor\Tests\UiSmokeTests.cs`,
`README.md`. May create: the report. Must not change anything else (in particular
`Editor\Ui\ImageButtons.cs`, `Editor\Viewport\BuildingViewport*.cs` other than the host,
`Editor\Formats\*`, `Editor\Document\*`, `Editor\Objects\*`, `Editor\Sources\*`, `Editor\assets\**`,
both `.csproj` files and both `packages.lock.json`, `build.ps1`, `status.md`, `docs\` other than
the report). Never delete anything, never add packages, never touch files outside the working
directory, never run the game, the launcher or `build.ps1` (Fable publishes), never start the
editor interactively (Fable takes the captures). The smoke test already runs on a temp copy of
the fixture, never on the real game files.

## Context to read
`Editor\Ui\EditorWindow.cs` (the constructor: tool bar ~114-177, `BuildViewStrip`, `ShowMenu`,
`SetMode` ~494), `Editor\Ui\EditorWindow.Palettes.cs` (`BuildViewTopRow`, `SmallToggle`,
`ShowPaletteRow`), `Editor\Viewport\BuildingViewportHost.cs` (`SetControls`, the banner, how the
overlay and the GL control are layered), `Editor\Ui\OverlayTheme.cs`, `Editor\Ui\ImageButtons.cs`
(read only), `Editor\Ui\MenuWindow.cs`, `Editor\Ui\EditorWindow.Panels.cs`,
`Editor\Ui\EditorWindow.Outline.cs` (`ScrollOutlineToCategory`), `Editor\Tests\UiSmokeTests.cs`
(`NamedControls`, `TotalChecks`, `CheckLayout` ~420, `CheckModes`, `CheckMenu` ~616,
`CheckNamedBounds` ~2040, `CheckNoClippedTextOrButton`, `ForceLayout` ~2088), `README.md`.

## Required return
A report at the report path and in the reply: STATUS (ready_for_review or blocked), changed
paths with their behaviour, the three verification commands with exit status and result,
outstanding risks and decisions for Fable. Only Fable accepts.
