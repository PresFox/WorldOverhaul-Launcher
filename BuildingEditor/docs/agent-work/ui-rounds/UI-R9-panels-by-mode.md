# UI-R9: Snap and Labels fixed, Effects and Edit ini buttons with Routing last, the side panel driven by the mode, and the Menu window shell

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 220)
Phase: post-plan UI rounds (user feedback on the Building Editor)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor (edits are accepted only here)
Read-only inputs: none
Baseline: no Git in this tree. The tree is as UI-R8 left it (accepted by Fable before this dispatch):
the tool bar holds the title, a Menu button whose `Flyout` is `MainMenu` (a `MenuFlyout` with
`MenuOpen`, `MenuReload`, `MenuFit`, a separator and the radio items `MenuWorld`, `MenuNative`),
six image mode toggles (`WorkspaceMode` Mesh, Building, Connections, Assembly, Routing,
Construction; `SetMode`) and image Undo / Redo; the side panel is a `TabControl` named
`SidePanel` with the tabs Outline (0), Inspector (1), Problems (2), Text (3), Meshes (4), Roads
(5), and `SetMode` selects a tab; Mesh mode has the Mesh card above `MeshList`. The Debug build
has 0 errors, `--self-test` passes 63/63 and `--ui-smoke-test` passes every check (read
`TotalChecks`). Read the files as they are.
Dependencies: UI-R8 (accepted).
Report path: docs\agent-work\ui-rounds\UI-R9-report.md

## Goal and non-goals
The user's feedback (2026-09-23):
- "Snapping is not aligned correctly." The Snap checkbox's box and label sit about 3 px lower
  than the dropdown and the toggles beside them.
- "Move the routing button to the end of the row. Add an Effects button. Add an edit ini button."
- "Remove those tab controls." (the side panel's Outline / Inspector / Problems / Text / Meshes /
  Roads tab strip)
- "For the 'Menu' button, open a new window on top with the usual controls: 'Create new
  building' 'open saved building' 'Open native building' 'Open workshop building' 'Save
  building' 'Save building as' 'Upload to workshop' 'Quit'."
- "Also fix the labels button, right now I have to click in the window before the labels appear /
  disappear."
- And then: "don't go too fast and populate the menus already, just make them."

Goal: the Snap checkbox lines up with its neighbours; the Labels toggle acts at once; the mode
bar becomes Mesh, Building, Connections, Assembly, Construction, Effects, Edit ini, Routing
(Routing last, two new buttons with the given images); the side panel has no tab strip: each
mode shows its own panel and the Problems list is docked under it; the Menu button opens a
window with the eight named controls (plus the mode choice, Reload and Fit view that lived in
the flyout). Only what already exists is wired: the three Open entries open the existing Open
dialog on the matching source, Save saves, Quit closes, the mode radios switch the mode. The new
entries (Create new building, Save building as, Upload to workshop) are present but disabled:
their behaviour is a later round, as is any content for Effects mode (palette, sounds, lights).
Non-goals: no new behaviour behind the disabled entries, no Effects palette or cards, no change
to `ToolState`, to the viewport's rendering, to the floating cards' colours, no new packages,
no new image files (the two PNGs are given and already in the tree).

## Done when
- UI-R9-A: Snap alignment. In `ViewTopRow` the checkbox's 20 px box is vertically centred on
  the same line as the `SnapBox` combo and the two toggles: the box's centre is within 1 px of
  the combo's centre (both measured in `ViewTopRow` coordinates through `TranslatePoint`), the
  label's centre within 2 px of the box's centre, and the box lies inside the checkbox's bounds.
  Preferred implementation: on the checkbox's `TemplateApplied`, find the theme's box border
  (`e.NameScope.Find<Border>("NormalRectangle")`), take its parent grid (the Fluent theme's
  32 px top-aligned box grid) and set that grid's `Height = double.NaN` and
  `VerticalAlignment = VerticalAlignment.Center`; then the checkbox goes back to `Height = 22`,
  `Padding = (4, 0, 2, 0)` and `VerticalContentAlignment = Center` like the other controls (undo
  UI-R7's 26 px / top-padding workaround). Fallback if the template part cannot be reached: keep
  26 px and give the checkbox a negative top margin so its box centre meets the combo's.
  Also in this item: `OnPicked` in `EditorWindow.cs` formats the status bar's pick coordinates
  with `CultureInfo.InvariantCulture` (today `{point.X:0.00}` follows the user's locale and shows
  "2,01" instead of "2.01").
- UI-R9-B: Labels at once. Today `LabelsToggle` only sets `Host.Overlay.ShowLabels`, and
  `ViewportOverlay.Update` runs only after a rendered frame or a size change, so nothing happens
  until something else redraws. Required: toggling Labels repositions or hides the labels
  synchronously (the handler calls `Host.Overlay.Update(Host.Viewport)` and
  `Host.Viewport.RequestNextFrameRendering()`, or the overlay's `ShowLabels` setter does the
  equivalent through the host), and with `ShowLabels == false` `Update` hides the world labels
  (marker names, bay end points) as well as the mesh labels instead of returning early and
  leaving them at stale positions. The HUD is unaffected.
- UI-R9-B2: Effects view toggle (user: "add an effects toggle under labels that is turned to
  on by default"). `ViewStrip` gets a fourth toggle `EffectsToggle` ("Effects",
  `EditorControls.Toggle`, `SmallToggle` look, checked at start) directly below `LabelsToggle`,
  bound to a new `ToolState.ShowEffects` (public bool, default true; setting it rebuilds the
  retained layers, the world labels and requests a frame). With `ShowEffects == false`, markers
  whose spatial style is `particle` (`$PARTICLE`, `$PARTICLE_REACTOR`, `$PARTICLE_SNOWREMOVE`)
  are neither drawn, nor labelled, nor hit-testable in the viewport (they stay in the Outline
  and Inspector); with true, everything is as today. This toggle is the switch for the particle
  preview and lights that later rounds add; it does nothing else now.
- UI-R9-C: `WorkspaceMode` gains `Effects` and `EditIni`; the mode bar order is Mesh, Building,
  Connections, Assembly, Construction, Effects, EditIni, Routing with toggles named `ModeEffects`
  (`topbar/effects.png`, tooltip "Effects mode") and `ModeEditIni` (`topbar/editini.png`,
  tooltip "Edit ini mode"); `ModeRouting` keeps its name and its Native-mode rule (disabled in
  Native mode, with the fallback to Building mode). The window's `MinWidth` stays 1100 and the
  bar has to fit at 1100 px (the `ui.layout` check below); if the eight 56 px buttons plus the
  title do not fit, the title goes into a star column of the `left` container with
  `TextTrimming = TextTrimming.CharacterEllipsis` and `MinWidth = 160` so the title shrinks first
  and the buttons never clip.
- UI-R9-D: the side panel. `SidePanel` is no longer a `TabControl`: it is a `Grid` named
  `SidePanel` (Margin as today) with rows `*`, `Auto` (a 4 px `GridSplitter`) and `160`: row 0
  holds a `Panel` named `PanelHost` whose children are the mode panels (each a Control with
  `IsVisible` set by `SetMode`), row 2 a `ProblemsDock` (the existing Problems header and
  `ProblemsList`, names kept, header text "Problems (n)" with the current count, shown in every
  mode). Mode panels: `BuildingPanel` (a Grid, rows `Auto`, `3*`, a 4 px `GridSplitter`, `2*`:
  an empty `ModeCardHost` Panel on top, reserved for later mode cards, then the existing Outline
  content, then the existing Inspector scroll; used by Building, Connections, Assembly,
  Construction and Effects), `MeshesPanel` (the Mesh card + `MeshList` as UI-R8 built them),
  `TextPanel` (the existing Text content), `RoadsPanel` (the existing Roads content). Exactly one
  mode panel is visible at a time. `SetMode`: Mesh -> MeshesPanel; EditIni -> TextPanel;
  Routing -> RoadsPanel; the other five -> BuildingPanel, scrolling the Outline to the mode's
  category header (Connections -> "connections", Assembly -> "stations", Construction ->
  "construction", Effects -> "visualization"; Building -> the top). Keep the existing
  `ScrollOutlineToCategory`. The palette row keeps today's rules (Effects and EditIni hide it).
  The Native-mode hiding of the Roads content keeps working inside `RoadsPanel`.
- UI-R9-E: the Menu window shell. `MenuWindow` (`Editor\Ui\MenuWindow.cs`, a `Window` named
  `MenuWindow`, title "Menu", 380 x 560, `CanResize = false`, centred on the owner, Escape
  closes it) is opened by `MenuButton`'s click through `EditorWindow.ShowMenu()` (public, returns
  the window for tests; shown with `ShowDialog(this)`); the `MainMenu` flyout and the
  `MenuButton.Flyout` go away. Contents, top to bottom, as full-width buttons in three
  `EditorControls.Card`s: "Building": `MenuNew` "Create new building…" (disabled),
  `MenuOpenSaved` "Open saved building…", `MenuOpenNative` "Open native building…",
  `MenuOpenWorkshop` "Open workshop building…"; "Save": `MenuSave` "Save building" (enabled only
  while the session is dirty and writable), `MenuSaveAs` "Save building as…" (disabled),
  `MenuUpload` "Upload to workshop…" (disabled); "Editor": the radio buttons `MenuWorld`
  "WorldOverhaul mode" and `MenuNative` "Native mode" (checked from `EditorMode`, calling
  `SetEditorMode`), `MenuReload` "Reload", `MenuFit` "Fit view", `MenuQuit` "Quit". The three
  disabled buttons carry the tooltip "Not available yet" and nothing else. Every enabled action
  closes the menu window first, then runs: the Open entries call the existing Open dialog with
  the source preselected (`OpenBuildingDialog` gains an `initialSource` constructor parameter,
  default `Editor`, applied before the first load; the chosen location goes through
  `OpenLocationAsync` as today), Save calls `SaveBuilding`, Reload and Fit view keep their
  current behaviour, Quit calls `Close()` (the existing `OnClosing` prompt applies).
- UI-R9-F: tests. `NamedControls` gains `ModeEffects`, `ModeEditIni`, `PanelHost`,
  `BuildingPanel`, `ModeCardHost`, `MeshesPanel`, `TextPanel`, `RoadsPanel`, `ProblemsDock`,
  `EffectsToggle` (`SidePanel` stays, as a Grid). `SelectTab(window, index)` goes away; its callers use
  `window.SetMode(...)`: Outline / Inspector -> Building (both visible at once; an Inspector
  check no longer needs a tab switch), Problems -> no switch (the dock is always visible), Text ->
  EditIni, Meshes -> Mesh, Roads -> Routing; every assertion on `SidePanel.SelectedIndex`
  becomes an assertion on which panel `IsVisible`. `ui.modes` covers the eight modes: the visible
  panel, the visible palettes (Effects and EditIni: none), one checked toggle, the mode bar
  order (the toggles' left edges increase in the order of C), Effects scrolling the Outline to
  the visualization header. `ui.layout` at 1500x950 and 1100x700: the mode bar, `UndoButton`,
  `RedoButton`, `SaveButton` and the visible panel per mode inside the window with no clipped
  text or button (`CheckNamedBounds` + `CheckNoClippedTextOrButton`), `ModeRouting`'s right edge
  left of `UndoButton`'s left edge, the Problems dock visible in every mode. `ui.toggles` gets
  the alignment assertions of A and the Labels assertions of B: after clicking `LabelsToggle`
  off, with no frame event, every overlay TextBlock except the HUD is hidden; after clicking it
  on again at least one mesh label of the loaded fixture is visible. `ui.toggles` also covers
  B2: `EffectsToggle` is checked at start and `window.ToolState.ShowEffects` is true; after
  `window.AddDirective("$PARTICLE")` and `Host.Overlay.Update(Host.Viewport)` a visible world
  label carries the particle marker's label; clicking `EffectsToggle` off and updating the
  overlay leaves no visible label with that text and `ShowEffects` false; clicking it on brings
  the label back; the added directive is undone at the end. `ui.menu` is rewritten for
  the window: `window.ShowMenu()` opens `MenuWindow`; the thirteen named controls exist in the
  order of E; `MenuNew`, `MenuSaveAs` and `MenuUpload` are disabled; `MenuSave` is disabled on a
  clean session and enabled after an edit (undo it afterwards); `MenuWorld` is checked at start,
  clicking `MenuNative` checks it, writes Native to `StatusMode` and disables `ModeRouting` (the
  assertions the old `ui.menu` made on the flyout items move here); Escape closes the window;
  the `ui.menu` check must leave the window closed and the mode back on WorldOverhaul. The
  Open dialog's `initialSource` gets an assertion in `ui.open.dialog` (constructed with Native,
  `CurrentSource` is Native before any click). `ui.spatial.*`, `ui.roads.*` and `ui.mesh.*` keep
  passing (they switch modes where they switched tabs). `TotalChecks` is unchanged.
- UI-R9-G: `dotnet build` 0 errors and no new warnings, `--self-test` 63/63, `--ui-smoke-test`
  all checks; README's tool bar, Menu, side panel and modes paragraphs updated (the eight modes
  and their panels, the Problems dock, the Menu window and which entries are placeholders, the
  Labels behaviour); the report written.

## Contracts
- `WorkspaceMode { Mesh, Building, Connections, Assembly, Routing, Construction, Effects, EditIni }`
  (append the two; do not renumber the existing members).
- `EditorWindow.SetMode(WorkspaceMode)`, `Mode`, `SetEditorMode`, `EditorMode`, `ConfirmDiscard`,
  `OpenLocationAsync`, `SelectMesh` / `SelectedMesh` / `RotateModel` / `ScaleModel` / `ResetModel` /
  `IsModelDirty` keep working; new `ShowMenu()`. `MainMenu` is removed (`ui.menu` was its only
  user). `OpenBuildingDialog(EditorEnvironment environment, BuildingSource initialSource =
  BuildingSource.Editor)` and the same default parameter on the `(string gameRoot, string?
  workshopCachePath)` constructor.
- Names kept: `ToolBar`, `AppTitle`, `MenuButton`, `ModeBar`, the six existing mode names,
  `UndoButton`, `RedoButton`, `SaveButton`, `SidePanel`, `OutlineSearch`, `OutlineList`,
  `AddButton`, `RemoveButton`, `InspectorScroll`, `ProblemsHeader`, `ProblemsList`, `TextBox`,
  `MeshList`, `MeshCard`, `PaletteRow`, `PaletteConnections`, `PaletteAssemblies`,
  `PaletteMarkers`, `ViewportHost`, `ViewStrip`, `ViewTopRow`, `SnapEnabled`, `SnapBox`,
  `UndergroundToggle`, `WireToggle`, `GridToggle`, `LabelsToggle`, `StatusMode` and every other
  existing name; `MenuWorld`, `MenuNative`, `MenuReload`, `MenuFit` reappear as the window's
  controls. New names as in C, D and E.
- `ViewportOverlay.ShowLabels` stays a public bool; `Update(BuildingViewport)` stays public.
- Assets (given, already in the tree, included by the csproj's `assets\icons\**\*.png` glob):
  `Editor\assets\icons\topbar\effects.png` and `editini.png` (192x148 and 192x163).
- Window `MinWidth` 1100, `MinHeight` 700, default 1500x950 (unchanged).

## Context to read
- `Editor\Ui\EditorWindow.cs`: the constructor (the menu items ~lines 88-106, the toggles
  ~108-113, the tool bar ~127-181 with `MenuButton` at 137, `_sidePanel` and its six `TabItem`s
  ~186-192, `body`), `OpenBuilding` (~306), `OpenLocationAsync`, `SetMode` (~495),
  `SetEditorMode` (~520), `SaveBuilding` (~546), `OnKeyDown`, `OnClosing` (~754), `MinWidth`.
- `Editor\Viewport\ViewportOverlay.cs` (`ShowLabels`, `Update`, `UpdateWorldLabels`) and
  `Editor\Viewport\BuildingViewportHost.cs` lines 47-48 (when `Update` runs today).
- `Editor\Ui\OpenBuildingDialog.cs` (the constructors, `_source`, `SelectSource`, `CurrentSource`,
  `ShowAsync`).
- `Editor\Ui\EditorWindow.Outline.cs` (`BuildOutlineTab`, `ScrollOutlineToCategory`),
  `EditorWindow.Inspector.cs` (`BuildInspectorTab`), `EditorWindow.Problems.cs`
  (`BuildProblemsTab`, `_problemsHeader`, `_problemsList`), `EditorWindow.Text.cs`
  (`BuildTextTab`), `EditorWindow.Roads.cs` (`BuildRoadsTab`, the Native-mode hiding),
  `EditorWindow.Mesh.cs` (UI-R8's Meshes content), `EditorWindow.Palettes.cs` (`ShowPaletteRow`,
  `BuildViewTopRow` with the checkbox).
- `Editor\Ui\EditorControls.cs` (`Card`, `Button`, `Toggle`, `Horizontal`), `Editor\Ui\ImageButtons.cs`
  (how the toggles are built), `Editor\Ui\WorkspaceMode.cs`.
- `Editor\Tests\UiSmokeTests.cs`: `NamedControls`, `TotalChecks`, `SelectTab` and its callers,
  `CheckModes`, `CheckLayout`, `CheckToggles` / `CheckSnapCheckbox`, `CheckMenu` (~527),
  `CheckOpenDialog`, `CheckScreenshot`, `Find<T>`, `ForceLayout`, `CheckNamedBounds`,
  `CheckNoClippedTextOrButton`.
- `README.md`: the tool bar, Menu, side panel and modes paragraphs.

## Files and ownership
May change: `Editor\Ui\EditorWindow.cs`, `Editor\Ui\EditorWindow.Outline.cs`,
`Editor\Ui\EditorWindow.Inspector.cs`, `Editor\Ui\EditorWindow.Problems.cs`,
`Editor\Ui\EditorWindow.Text.cs`, `Editor\Ui\EditorWindow.Roads.cs`, `Editor\Ui\EditorWindow.Mesh.cs`,
`Editor\Ui\EditorWindow.Palettes.cs`, `Editor\Ui\WorkspaceMode.cs`, `Editor\Ui\OpenBuildingDialog.cs`,
`Editor\Viewport\ViewportOverlay.cs`, `Editor\Viewport\BuildingViewportHost.cs`,
`Editor\Ui\ToolState*.cs` (only for `ShowEffects` and the particle-style exclusion of B2),
`Editor\Tests\UiSmokeTests.cs`, `README.md`.
May create: `Editor\Ui\EditorWindow.Panels.cs` (the side panel builder), `Editor\Ui\MenuWindow.cs`,
`docs\agent-work\ui-rounds\UI-R9-report.md`, `test-work\`.
Must not change: everything else, in particular `Editor\Ui\OverlayTheme.cs`, `Editor\Ui\ImageButtons.cs`,
`Editor\Viewport\BuildingViewport*.cs`, `Editor\Formats\*`, `Editor\Document\*`,
`Editor\Sources\*`, `Editor\assets\**`, `App\`, both `.csproj` files and both `packages.lock.json`,
`build.ps1`, `status.md`, `docs\` other than your report.
Never: delete anything, add packages, add or edit image files, touch files outside the working directory.

## Implementation freedom
How the panels are hosted (a `Panel` with `IsVisible` children is enough), the splitter details,
how the Problems count reaches the header, and the Menu window's internal layout within the
three cards are yours. Keep every existing public and named surface listed above.

## Verification (run by the worker; Fable reruns the main command once)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
- `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` -> "Build succeeded", 0 errors, no new warnings.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` -> "63/63 checks, 0 failed, 0 skipped", exit 0.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` -> "<TotalChecks>/<TotalChecks> checks, 0 failed, 0 skipped", exit 0; `test-work\ui-smoke\building-editor.png` and `building-editor-1100x700.png` show the eight mode buttons, no tab strip, the Outline over the Inspector and the Problems dock.
Required test cases: the alignment and Labels assertions in `ui.toggles`, `ui.modes` for eight
modes, `ui.layout` per mode at both sizes, the rewritten `ui.menu`, the `initialSource`
assertion in `ui.open.dialog`, all `ui.spatial.*` / `ui.roads.*` / `ui.mesh.*` still green.
Allow rules needed: PowerShell(dotnet:*), PowerShell(Get-ChildItem:*), PowerShell(Get-Content:*),
PowerShell(Select-String:*), PowerShell(Test-Path:*), PowerShell(New-Item:*),
PowerShell(Copy-Item:*), PowerShell(Get-Item:*), PowerShell(Measure-Object:*).

## Budget, checkpoint and stop rules
Turn budget 220. Milestones: (1) the Snap alignment and the Labels fix, build green; (2) the two
modes and the bar order; (3) the side panel without tabs, the panels per mode, the Problems
dock; (4) the Menu window shell and the Open dialog's initial source; (5) tests adapted (no
`SelectTab`, `ui.menu` rewritten), both suites green; (6) README and the report. Never write
more than about 250 lines of code in one response: write a file in parts (Write, then Edit
appends of at most ~200 lines). Take milestone 1 as a small concrete first step. If a check
outside your scope fails for a reason you cannot fix within the "may change" list, stop and
report it with the failing assertion text. Continue the in-scope test, code and fix loop
autonomously. Report missing contracts, unsafe conflicts, unavailable environment or repeated
failures instead of inventing requirements. No nested agents, no permission changes, no
commits, merges or deploys.

## Required return
The report from the role prompt: STATUS, task and workspace, changed paths and behaviour, each
verification command with exit status and result, outstanding risks and decisions for Fable,
resume checkpoint if unfinished. Write it to the report path and repeat it in your reply. Only
Fable accepts.
