# UI-R18 report: Move / Scale / Rotate at the top centre of the view, Labels off by default

STATUS: DONE, verified. Build 0 errors / 0 warnings, `--self-test` 63/63, `--ui-smoke-test` 38/38
(`TotalChecks` unchanged at 38). All three suites were green on the first run; nothing had to be
rerun. Executor: Claude subagent (Opus), 2026-09-24.

Built exactly what the Design section asked for and nothing more: the three dock buttons have empty
click handlers, no transform, no selection and no state of their own; Edit model's only effect is the
dock; no other control was added, renamed or removed. The three PNGs Fable made were already in
`Editor\assets\icons\topbar\` when the round started, so no waiting and no placeholders.

## Changed paths and what they do now

* `Editor\Ui\EditorWindow.cs`
  * **The edit dock (UI-R18-A).** New `BuildEditDock()` beside `BuildModeDock()`, added through the
    same group of `Host.AddControls(...)` calls (last, so it sits above the other floating cards in
    the z-order; they never overlap). It builds an `OverlayTheme` `Border` named `EditDock`
    (Padding 6, Margin (0,12,0,0), `HorizontalAlignment.Center`, `VerticalAlignment.Top`,
    `IsVisible = false`) holding a horizontal StackPanel of Spacing 4 with three
    `ImageButtons.Button`s at the mode dock's own `ModeButtonSize` (50) x `ModeButtonWidth` (60)
    boxes: `ToolMove` ("topbar/move.png", tooltip "Move"), `ToolScale` ("topbar/scale.png", "Scale"),
    `ToolRotate` ("topbar/rotate.png", "Rotate"), each with an empty `() => { }` handler. Kept in the
    fields `_editDock`, `_toolMove`, `_toolScale`, `_toolRotate`. Measured card: **200 x 62 px**.
  * **When it shows (UI-R18-A/2).** `RefreshEditDock()` sets `EditDock.IsVisible = NodeEditing ||
    ModelEditing`; it is called from both toggles' handlers, from `LeaveMeshMode()` and from
    `OnBuildingLoaded` (all in `EditorWindow.Mesh.cs`). Hidden at start and in every mode but Mesh.
  * **No overlap at the minimum width (UI-R18-A/4).** `PlaceEditDock()` compares the two cards'
    `Bounds` in the host's coordinate space: when the dock's rectangle *at its default 12 px margin*
    would intersect `ViewTopRow`'s, the dock's Margin becomes (0, ViewTopRow bottom + 8, 0, 0),
    otherwise (0,12,0,0). Five lines, no timer. Testing the default position rather than the current
    one is what keeps the two margins from oscillating. It runs on `Host.SizeChanged` and whenever
    either card's `Bounds` change (`PropertyChanged` on `Visual.BoundsProperty`) — I used the Bounds
    change rather than `LayoutUpdated` because it is raised *inside* the arrange pass, so the new
    margin is taken in the same layout pass instead of one pass later; it is the same signal
    `LayoutUpdated` reports, one step earlier.
  * **Labels off by default (UI-R18-C).** `_labelsToggle = EditorControls.Toggle("Labels", false, …)`.
    Nothing else about labels changed: the toggle still acts synchronously, `L` still flips it,
    Edit nodes still switches it on, `--screenshot` was not touched.
  * A new field `_viewTopRow` holds the card `BuildViewTopRow()` returns (the builder itself, in
    `EditorWindow.Palettes.cs`, is unchanged — that file is outside this round's ownership).
* `Editor\Ui\EditorWindow.Mesh.cs`
  * **Edit model is a toggle (UI-R18-B).** `EditModel` is now
    `EditorControls.ChoiceToggle("Edit model", false, ApplyModelEditing)` with Edit nodes' alignment
    (`HorizontalAlignment.Left`, centred content), still between `MainModelAction` and `EditNodes` in
    the same one-row StackPanel, still `IsVisible` exactly while a model is loaded. New
    `public bool ModelEditing`, `public void SetModelEditing(bool)` (sets the toggle, like
    `SetNodeEditing`) and the private `_modelEditing` / `ApplyModelEditing`. `ApplyModelEditing` does
    one thing: record the flag and call `RefreshEditDock()`. No selection, no highlight, no
    exclusivity — both toggles may be on and the dock shows while either is. No tooltip was added.
  * `LeaveMeshMode()` and `OnBuildingLoaded` now also call `SetModelEditing(false)` and end in
    `RefreshEditDock()` (the explicit refresh matters when the toggle was already off, since then no
    `IsCheckedChanged` fires). `ApplyNodeEditing` gained the same `RefreshEditDock()` call and is
    otherwise unchanged — Edit nodes keeps its UI-R15 behaviour exactly.
  * Everything else in the file is untouched: `SelectMesh` / `SelectedMesh` / `SelectPickedMesh` /
    `NodeEditing` / `UpdateMeshHighlight` / `RotateModel` / `ScaleModel` / `ResetModel` /
    `RefreshMeshCard` / the two cards / `TotalPolygons` / `ModelStats`.
* `Editor\Viewport\ViewportOverlay.cs` — `ShowLabels` now defaults to **false** (the doc comment says
  why). That is the only change in the file; `Update` and the world labels are untouched.
* `Editor\Tests\UiSmokeTests.cs` — `TotalChecks` stays **38**; no check added or removed (UI-R18-D).
  * `ui.open`: `LabelsToggle.IsChecked != true` and `!Host.Overlay.ShowLabels` right after the load.
  * `ui.toggles`: the Labels block now starts from off (both assertions), presses the toggle on and
    asserts a visible mesh label, then keeps the UI-R9-B synchronous-hide assertion (off with no
    `RunJobs`), then switches back on — the world labels share `ShowLabels`, so the Effects block
    below still needs the labels on, exactly as before this round.
  * `ui.layout` (at both 1500x950 and 1100x700): with `SetModelEditing(true)` in Mesh mode,
    `CheckNamedBounds` for `EditDock`, the dock has a size, its bounds do not intersect
    `ViewTopRow`'s (both translated to the window), its centre x is within 2 px of the viewport
    host's, its top edge never comes closer than 12 px to the view's top edge,
    `CheckNoClippedTextOrButton`; at 1500x950 the top edge sits within 12..14 px of the view's top,
    at 1100x700 the dock must sit at least 8 px below `ViewTopRow`'s bottom edge (it does — the rule
    fires there). `SetModelEditing(false)` afterwards, with the dock hidden again.
  * `ui.mesh.select`: `EditModel` is a `ToggleButton` with the content "Edit model", unpressed,
    `!ModelEditing`, still sharing one StackPanel row with `MainModelAction` and `EditNodes`;
    `EditDock` not visible. `editModel.IsChecked = true` → `ModelEditing`, dock visible,
    `CheckOverlayCard(dock, "EditDock")`, `ToolMove` / `ToolScale` / `ToolRotate` found, visible and
    carrying the tooltips "Move" / "Scale" / "Rotate", `!NodeEditing` and `SelectedMesh == null`.
    A raised Click on `ToolMove` changes nothing (`SelectedMesh` still null, `!IsModelDirty`, the
    window title unchanged). `editModel.IsChecked = false` → dock hidden. The Edit nodes flow then
    runs unchanged with two added lines: the dock is visible while Edit nodes is on and hidden once
    both toggles are off. At the end `SetModelEditing(true)` before the final `SetMode(Building)`,
    after which `!NodeEditing`, `!ModelEditing` and the dock is hidden.
  * `ui.import.obj`: `EditModel` is looked up as a `ToggleButton` and is visible for the one-node quad.
  * `ui.screenshot`: unchanged apart from a comment — node editing is on there, so the dock is in the
    capture.
* `README.md` (UI-R18-E) — the Mesh-mode button-row paragraph now describes Edit model as a toggle
  whose only effect is the edit dock (not exclusive with Edit nodes, both unpressed by leaving Mesh
  mode or loading another building); a new paragraph describes the edit dock (three buttons, no
  action yet, shown while either toggle is pressed, top centre, 12 px below the view's top edge,
  dropping under the top-right card only at the minimum width); the floating-cards paragraph lists it
  over the top centre and says **Labels** is off by default and is switched on by Edit nodes.
* `docs\agent-work\ui-rounds\UI-R18-report.md` — this report.

Nothing else was touched. `ImageButtons.cs`, `OverlayTheme.cs`, `EditorControls.cs`, `EditorTheme.cs`,
`ToolState.cs`, `EditorWindow.Palettes.cs`, `BuildingViewportHost.cs`, the assets, the csproj,
`src\GuiInjector`, the game, the launcher, `build.ps1`, `tools\`, `media_soviet`,
`WorldOverhaul\assets`, `WorldOverhaul\bin`, `WorldOverhaul\include` and `WorldOverhaul\*.exe` are
unchanged. No Git command was run, no package added, no file deleted or renamed, and the editor exe,
the game and the launcher were never started. Every colour comes from `EditorTheme` /
`OverlayTheme` / `EditorControls`; there is no literal colour in the diff.

## Verification (once, at the end, from `…\src\BuildingEditor`, PowerShell 7)

| # | Command | Exit | Result |
| --- | --- | --- | --- |
| 1 | `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` | 0 | **Build succeeded. 0 Warning(s), 0 Error(s)** (no new unused-field or unused-using warning) |
| 2 | `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` | 0 | **63/63 checks, 0 failed, 0 skipped** (the known stale `plaza.obj` sample sits inside the passing `convert.official-tolerance` check and does not touch the tally) |
| 3 | `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` | 0 | **38/38 checks, 0 failed, 0 skipped**; every `PASS ui.*` line, `TotalChecks` still 38 |

## What `test-work\ui-smoke\building-editor-mesh.png` shows at the top centre of the view

1500x950, Mesh mode, node editing on, node 0 selected (so the dock is up because **Edit nodes** is
pressed). Measured off the PNG: the dock is a dark translucent `OverlayTheme` card of exactly
**200 x 62 px** spanning x 440..639 and y 64..125. The view runs from the tool bar's bottom edge
(y 52) to the side panel (x 1080), so the card's top edge sits **12 px below the view's top edge** and
its centre (x 539.5) is on the view's centre (x 539.5) to the pixel. Inside it are the three beige
buttons in one row with 4 px gaps, each in the same 60 x 50 box as a mode button, showing Fable's
artwork with its caption printed in the PNG: **Move** (four arrows around a square), **Scale**
(an arrow from a small square to a large one) and **Rotate** (a cube inside a circular arrow). None is
lit — they are plain buttons with no state — and nothing else appeared over the view: the Cut card is
still at the left, the Snap / Underground / Wireframe card at the top right (clear of the dock by
about 125 px at this width) and the Menu + nine mode buttons at the bottom centre.

In the side panel the Main model card's row now reads **Replace model…** (dark) — **Edit model** (the
cream choice toggle, unpressed) — **Edit nodes** (the same toggle, dark because it is pressed), so the
two toggles are visibly the same kind of control. The four node labels
(`upper_slab`, `structure`, `ground_slab`, `ramp_deck`) are in the view because Edit nodes switched
Labels on. `building-editor.png` and `building-editor-1100x700.png` are Building mode, so they show no
dock, and they look as UI-R17 left them — including their node labels: the checks that
run before `ui.screenshot` (`ui.toggles`, `ui.mesh.select`, `ui.mesh.transform`) leave the Labels
toggle switched on, so the captures do not show the new default. A freshly opened editor does: that is
what `ui.open` and the head of `ui.toggles` assert (`LabelsToggle` unchecked, `ShowLabels` false).

## Risks for Fable

1. **The three buttons do nothing when clicked** — the round's explicit instruction, but they are
   fully enabled, hover and press like the mode buttons and give no feedback at all. Same holding
   pattern as Edit model had after UI-R16 if the user objects: one `IsEnabled = false` plus a tooltip
   in `BuildEditDock`. They also have no checked state, so when the transforms arrive the user will
   probably want them as `ImageButtons.Toggle` (a tool choice), which is a one-word change per button
   plus whatever `ToolState` needs.
2. **Edit model and Edit nodes are independent**, as Design 3 says, so both can be pressed at once and
   the dock then shows for two different reasons. Nothing tells the user which of the two the Move /
   Scale / Rotate buttons would act on once they do something — that question has to be answered
   before the transforms are wired.
3. **The dock can cover the model.** It is a solid card over the top centre of the view, so clicks
   that land on it never reach the 3D view (the same rule as the other three cards). At the minimum
   width it drops to y≈46, which eats a little more of the view. Node picking near the top centre of a
   tall building is the case to watch.
4. **The no-overlap rule only watches `ViewTopRow`.** The Cut card on the left and the mode dock at
   the bottom are never near the centred dock at any size the window allows (MinWidth 1100), so they
   are not compared; a future card over the top centre or a much wider `ViewTopRow` would need the
   rule extended. The rule also depends on the dock being centred — it adjusts only the top margin.
5. **Labels off also hides the marker names at start.** `ViewportOverlay.ShowLabels` gates the node
   labels *and* the world labels (marker names, bay end points) in the same `if` at the top of
   `Update`, which is pre-existing behaviour of the Labels toggle — but it now applies from the
   moment the editor opens, so a freshly opened building shows no marker names until Labels is
   pressed (or Edit nodes is). Wider than "node labels off"; worth a check with the user if they
   meant only the node names. `--screenshot` is genuinely unchanged: it reads the GL framebuffer back
   through `RequestScreenshot`, which never contained the overlay's Avalonia labels. The smoke-test
   captures are unchanged too, because earlier checks switch Labels on before `ui.screenshot` runs.
6. **`_toolMove` / `_toolScale` / `_toolRotate` are only read where the row is built.** They are kept
   as fields because the brief asked for it; the day nothing else reads them and the `row.Children.Add`
   calls are refactored away, the compiler will start warning (CS0414). Wiring the transforms will
   read them anyway.
7. **Pre-existing, unchanged:** `RefreshMeshCard` / `RefreshUndergroundRow` still carry names from the
   row era, `WorkspaceMode.cs`'s class comment still mentions the palette that UI-R17 removed, and the
   transform API (`RotateModel` / `ScaleModel` / `ResetModel`) still has no UI in front of it — the
   dock is where it is going to live, but this round wired none of it.
