# UI-R18: Move / Scale / Rotate buttons at the top centre of the view, Labels off by default

## Assignment
Executor: Claude subagent (Opus), 2026-09-24.
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
(edits are accepted only here; no other worker is editing — UI-R17 has finished before this
round starts).
Baseline: no Git. The tree is as UI-R17 left it (the palette strip above the view removed;
Debug build 0 warnings, `--self-test` 63/63, `--ui-smoke-test` 38/38). Read
`UI-R16-model-blocks.md` (its "Corrections" section), `UI-R16-report.md` and `UI-R17-report.md`
first.
Report path: docs\agent-work\ui-rounds\UI-R18-report.md

## The user's request (2026-09-24 ~11:50)
"Generate buttons for move, scale and rotate. Make them appear at the center top of the viewer
when edit nodes or edit model is clicked. Also, set labels off by default"

Build exactly this. The user designs the editor one step at a time and has rejected extra
behaviour three times today: the three buttons DO NOTHING yet (empty click handlers), no
transform is wired to them, no selection changes, no other control appears. The button images
are made by Fable on OpenArt in the dock's style and land as
`Editor\assets\icons\topbar\move.png`, `scale.png`, `rotate.png` (192 px wide, about 170
tall, beige buttons with a caption like `storage.png`); the csproj glob
`assets\icons\**\*.png` embeds them. If they are not there when you reach the build step,
wait for them (check every 30 s, up to 10 min) instead of inventing placeholders.

## Today
- `Editor\Ui\EditorWindow.cs`: `BuildModeDock()` (~line 539) is the pattern to copy — a
  `Border` named `ModeDock` with `OverlayTheme.Apply`, Padding 6, Margin (0,0,0,12),
  centred at the bottom of the viewport host, added with `Host.AddControls(...)` (~line 113);
  its buttons are `ImageButtons.Button/Toggle(name, "topbar/<file>.png", tooltip,
  ModeButtonSize = 50, onClick, ModeButtonWidth = 60)` with 4 px spacing. The Labels toggle is
  `_labelsToggle = EditorControls.Toggle("Labels", true, …)` (~line 92) and
  `Editor\Viewport\ViewportOverlay.cs` has `public bool ShowLabels { get; set; } = true;`
  (~line 54). The Snap / Underground / Wireframe card `ViewTopRow` floats at the TOP RIGHT of
  the view (`BuildViewTopRow` in `EditorWindow.Palettes.cs`, Margin (0,8,10,0)); the Cut /
  Grid / Labels / Effects card at the top left.
- `Editor\Ui\EditorWindow.Mesh.cs`: the Main model card's button row is `MainModelAction` /
  `EditModel` (a plain `EditorControls.Button("Edit model", () => { })`, visible with a model)
  / `EditNodes` (a `ChoiceToggle`: on = Labels on + click-to-select, `NodeEditing`,
  `SetNodeEditing(bool)`, `ApplyNodeEditing`). `LeaveMeshMode()` and `OnBuildingLoaded`
  turn node editing off.

## Design (Fable's decisions)
1. **The edit dock.** A new floating card named `EditDock`, built by `BuildEditDock()` in
   `EditorWindow.cs` next to `BuildModeDock()` and added through the same
   `Host.AddControls(...)` call: `OverlayTheme.Apply`, Padding 6, `HorizontalAlignment.Center`,
   `VerticalAlignment.Top`, Margin (0,12,0,0). It holds three `ImageButtons.Button`s in a
   horizontal StackPanel with Spacing 4, each `ModeButtonSize` tall and `ModeButtonWidth` wide
   like the mode buttons: `ToolMove` ("topbar/move.png", tooltip "Move"), `ToolScale`
   ("topbar/scale.png", "Scale"), `ToolRotate` ("topbar/rotate.png", "Rotate"). Empty click
   handlers. Kept in fields (`_editDock`, `_toolMove`, `_toolScale`, `_toolRotate`).
2. **When it shows.** `EditDock.IsVisible` is true exactly while `NodeEditing || ModelEditing`
   (a `RefreshEditDock()` helper called from both toggles' handlers, from `LeaveMeshMode()`
   and from `OnBuildingLoaded`). Hidden at start.
3. **Edit model becomes a toggle** so it can be "clicked" on and off like Edit nodes:
   `EditModel` is an `EditorControls.ChoiceToggle("Edit model", false, ApplyModelEditing)`
   with the same alignment as `EditNodes`, still between `MainModelAction` and `EditNodes`,
   still visible whenever a model is loaded. `public bool ModelEditing`,
   `public void SetModelEditing(bool)` (sets the toggle, like `SetNodeEditing`). Its ONLY
   effect is the edit dock (Design 2): no selection, no highlight, no exclusivity with Edit
   nodes (both may be on; the dock shows while either is). `LeaveMeshMode()` and
   `OnBuildingLoaded` turn it off. Edit nodes keeps its UI-R15 behaviour unchanged.
4. **No overlap at the minimum width.** At the 1100 px minimum window width the view is about
   680 px wide and the centred dock (200 px) would cross the top-right `ViewTopRow` card
   (~345 px wide). So `EditDock`'s top margin is decided after layout: when its bounds would
   intersect `ViewTopRow`'s (compare the two cards' `Bounds` in the host's coordinate space
   on `Host.SizeChanged` / the cards' `LayoutUpdated`), the dock's Margin becomes
   (0, ViewTopRow bottom + 8, 0, 0); otherwise (0,12,0,0). Keep it to a few lines; no timer.
5. **Labels off by default.** `_labelsToggle` starts unchecked and
   `ViewportOverlay.ShowLabels` defaults to false; nothing else about labels changes (Edit
   nodes still switches them on; the Labels toggle still works; `--screenshot` unchanged).
6. Nothing else: `ToolState`, the transform API (`RotateModel` / `ScaleModel` / `ResetModel`),
   the node selection, the mode dock, the side panel, the other cards stay as they are.

## Done when
- UI-R18-A the edit dock as in Design 1, 2 and 4.
- UI-R18-B Edit model as the toggle of Design 3.
- UI-R18-C Labels off by default as in Design 5.
- UI-R18-D tests in `Editor\Tests\UiSmokeTests.cs`; `TotalChecks` stays 38 (extend existing
  checks, add none). `ui.mesh.select`: `EditModel` is a `ToggleButton` with the content
  "Edit model", off at first, `!window.ModelEditing`, `EditDock` not visible; `editModel.IsChecked
  = true` → `ModelEditing`, `EditDock` visible, `ToolMove` / `ToolScale` / `ToolRotate` found
  and visible with the tooltips "Move" / "Scale" / "Rotate", `CheckOverlayCard(dock,
  "EditDock")`, `NodeEditing` still false and `SelectedMesh` null (no side effect); clicking
  `ToolMove` changes nothing (`SelectedMesh` null, title not dirty); `editModel.IsChecked =
  false` → `EditDock` hidden; then the existing Edit nodes flow with one added assertion:
  while Edit nodes is on the dock is visible, and after it goes off (with Edit model off) the
  dock is hidden; `SetModelEditing(true)` before the final `SetMode(Building)` and
  `!ModelEditing`, `EditDock` hidden after it. `ui.layout`: with `SetModelEditing(true)` in
  Mesh mode, `CheckNamedBounds` for `EditDock` at 1500x950 and at 1100x700, and at both sizes
  `EditDock`'s bounds do not intersect `ViewTopRow`'s (translate both to the window); at
  1500x950 the dock's top edge sits within 12..14 px of the viewport host's top edge; turn
  it off again afterwards. `ui.open` / `ui.toggles`: `LabelsToggle.IsChecked == false` and
  `Host.Overlay.ShowLabels == false` at start (fix every assertion that assumed the old
  default). `ui.import.obj`: `EditModel` is a visible `ToggleButton` for the one-node quad.
  Every other check stays green.
- UI-R18-E README: the edit dock (three buttons, no action yet, shown while Edit nodes or Edit
  model is pressed, top centre, moves down under the top-right card only at the minimum width),
  Edit model as a toggle, Labels off by default.
- UI-R18-F Verification ONCE at the end, from the working directory: write all code first, then
  `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` (0 errors, no new
  warnings); `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test`
  (63/63; one `plaza.obj: FAIL` line inside a passing check is a known stale sample);
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
  (38/38). Fix what fails, rerun only the failing suite, read
  `test-work\ui-smoke\building-editor-mesh.png` (Mesh mode with node editing on: the dock must
  be visible at the top centre with the three buttons), then write the report.

## Files and ownership
May change: `Editor\Ui\EditorWindow.Mesh.cs`, `Editor\Ui\EditorWindow.cs` (the dock builder,
the `AddControls` call, the Labels default, `LeaveMeshMode` / load hooks if needed),
`Editor\Viewport\ViewportOverlay.cs` (the `ShowLabels` default only),
`Editor\Tests\UiSmokeTests.cs`, `README.md`; may create the report. Nothing else: not
`ImageButtons.cs`, `OverlayTheme.cs`, `EditorControls.cs`, `EditorTheme.cs`, `ToolState.cs`,
`EditorWindow.Palettes.cs`, `BuildingViewportHost.cs`, the assets (Fable provides the three
PNGs), the csproj, `src\GuiInjector`, the game, the launcher, `build.ps1`, `tools\`,
`media_soviet`, `WorldOverhaul\assets`, `WorldOverhaul\bin`, `WorldOverhaul\include`,
`WorldOverhaul\*.exe`; do not start the editor exe interactively, the game or the launcher; no
Git commands; no new packages; never delete or rename a file. Every colour through
`EditorTheme` / `EditorControls` / `OverlayTheme`; no literal colours.

## Required return
The report at the report path and as the final answer: STATUS, changed paths with behaviour,
the three verification commands with exit status and result, what
`building-editor-mesh.png` shows at the top centre of the view, risks for Fable.
