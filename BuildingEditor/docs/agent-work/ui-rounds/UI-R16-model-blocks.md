# UI-R16: two distinct model blocks, an Edit model toggle, sizes per model, a Total polygons line

## Assignment
Executor: Claude subagent (Opus), 2026-09-24.
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
(edits are accepted only here; no other worker is editing).
Baseline: no Git. The tree is as UI-R15 left it (published 2026-09-24 11:10: Debug build 0
warnings, `--self-test` 63/63, `--ui-smoke-test` 38/38). Read `UI-R15-model-rows.md` (its
"Corrections" section) and `UI-R15-report.md` first: they describe the panel you are changing.
Report path: docs\agent-work\ui-rounds\UI-R16-report.md

## The user's request (2026-09-24, after seeing the UI-R15 panel)
"Make main model and underground model two much more distinct blocks.
Add an "Edit model" if there is a model loaded between replace model and edit nodes.
Put the size per model, and add a smaller "Total polygons" counter under both panels"

Build exactly these three things. The user designs this editor one step at a time and has
twice pulled back extra controls ("Nothing else yet"); an invented window, list, tool or
transform control fails the round.

## Today (Editor\Ui\EditorWindow.Mesh.cs, EditorWindow.Underground.cs)
`BuildMeshesTab()` stacks `MainModelRow` and `UndergroundModelRow` (both `ModelRow(...)`: a
`Border` in `EditorTheme.Row` / `RowBorder`, which barely stands out from the panel behind it)
and the `ModelInfo` card ("Model size": `ModelLength` = Z extent, `ModelWidth` = X, `ModelHeight`
= Y, `ModelPolygons`, red + SemiBold above `ModelInfoFormat.HeavyPolygons`). The main row holds
`MainModelName`, `MainModelNodes`, the dark `MainModelAction` ("Import model…" / "Replace
model…" → `ImportModel()`) and the `EditNodes` choice toggle (visible when the model has more
than one node; on = Labels on + viewport clicks select a node through `SelectMesh`; off = clear;
`LeaveMeshMode()` and `OnBuildingLoaded` turn it off). The underground row holds
`UndergroundModelName`, `UndergroundModelNodes` ("N nodes" / "not found" in `DangerText` /
empty) and `UndergroundModelAction` → `ImportUndergroundAsync()`; its numbers come from
`_undergroundDeclaredName`, `_undergroundNodeCount`, `_undergroundReading`, set by
`SetUndergroundModel(...)` from `UpdateUnderground` / `DisableUnderground` /
`LoadUndergroundAsync` (which uses the loaded model's mesh count or `DeclaredNodeCount`, a
direct `NmfReader.Read` of the declared file). The viewport highlight is
`ToolState.MeshHighlight = (Bounds3 Box, string[] Labels)?` + `RefreshMeshHighlight()`, filled by
`UpdateMeshHighlight()` from `SelectedMesh`.

## Corrections (the user, 2026-09-24 ~11:30; this section wins over Design 2)
Fable's Design 2 (Edit model as a toggle that selects the whole model, exclusive with Edit
nodes) was rejected: "NO. Replace model — Edit model — Edit nodes. 3 different buttons, the
edit nodes button only visible when there are more then 1 nodes". So:
- The main card's button row is three separate buttons, in this order:
  `MainModelAction` ("Import model…" / "Replace model…", the dark button, as today),
  `EditModel`, `EditNodes`.
- `EditModel` is a plain `EditorControls.Button("Edit model", …)` (the standard cream button),
  shown whenever a model is loaded (at least one node) and hidden otherwise. It has NO action
  yet: an empty click handler, no tooltip beyond the label. No toggle, no checked state, no
  whole-model selection, no highlight, no exclusivity with Edit nodes, no `ModelEditing` /
  `SetModelEditing`, no change to `UpdateMeshHighlight`, `OnBuildingLoaded` or
  `LeaveMeshMode`. The user fills the controls in later; do not guess an action.
- `EditNodes` stays exactly as UI-R15 left it (the choice toggle, visible only when the model
  has more than one node, labels on + click-to-select while pressed).
- Tests (UI-R16-E) for Edit model shrink to: `ui.mesh.select` asserts `EditModel` is visible
  with the content "Edit model" and sits in the same row as `MainModelAction` and `EditNodes`
  (a `StackPanel` parent shared by the three, checked through `Parent`); `ui.import.obj`
  asserts `EditModel` visible and `EditNodes` hidden for the one-node quad; no highlight or
  toggle assertions; the `SetModelEditing` / `ModelEditing` lines are dropped.

## Design (Fable's decisions)
1. **Two distinct blocks.** Each model becomes one of the launcher's titled cards,
   `EditorControls.Card(content, "Main model")` and `EditorControls.Card(content, "Underground
   model")`: the dark title bar (`EditorTheme.Dark` / `DarkText`) over a cream body with the
   `CardBorder`, exactly the look the old "Model size" card had. The returned Borders keep the
   names `MainModelRow` and `UndergroundModelRow`. `ModelRow(...)` and its `Row` / `RowBorder`
   styling go. The two cards are separated by `EditorTheme.CardGap` (use 12 if 8 reads cramped;
   nothing else invented — no extra colours, no icons).
   Inside each card body, top to bottom (StackPanel, spacing 6):
   - the file name (`MainModelName` / `UndergroundModelName`, as today),
   - the node count (`MainModelNodes` / `UndergroundModelNodes`, as today),
   - the size row: the three `InfoCell`s Length / Width / Height, named
     `MainModelLength` / `MainModelWidth` / `MainModelHeight` and
     `UndergroundModelLength` / `UndergroundModelWidth` / `UndergroundModelHeight`
     (same layout and formats as the old card: Length = Z extent, Width = X, Height = Y,
     `ModelInfoFormat.Size`),
   - the polygon line `MainModelPolygons` / `UndergroundModelPolygons` (as the old
     `ModelPolygons`: "360 polygons", `DangerText` + SemiBold + the tooltip above 15 000),
   - the button row: main card `[MainModelAction] [EditModel] [EditNodes]`; underground card
     `[UndergroundModelAction]` only.
   The `ModelInfo` card and the `ModelLength` / `ModelWidth` / `ModelHeight` / `ModelPolygons`
   names are removed (no aliases).
2. **Edit model.** `EditModel`, an `EditorControls.ChoiceToggle("Edit model", …)` like
   `EditNodes` (same alignment, `IsVisible` false until a model is loaded: shown whenever the
   main model has at least one node, so a single-node model offers Edit model but not Edit
   nodes). Placed between `MainModelAction` and `EditNodes`. Tooltip: "Select the whole model in
   the view". Behaviour, and nothing more:
   - on: node editing goes off (`SetNodeEditing(false)`, which clears any node selection) and the
     whole model is shown as selected in the view: `ToolState.MeshHighlight` = the model's
     `Bounds` with the three labels "X …", "Y …", "Z …" of `Bounds.Extent` (the same three-label
     form `UpdateMeshHighlight` builds for a node);
   - off: the highlight is cleared;
   - the two toggles are exclusive: Edit nodes on turns Edit model off, and the reverse;
   - `OnBuildingLoaded` and `LeaveMeshMode()` turn it off, like Edit nodes;
   - after `ApplyModel` (a transform from `ui.mesh.transform`) the whole-model box follows the
     new bounds (`UpdateMeshHighlight` is already called there; make it choose: a selected node
     → that node's box; else model editing on → the model's box; else null).
   `public bool ModelEditing` and `public void SetModelEditing(bool)` (sets the toggle, like
   `SetNodeEditing`). No transform controls, no window, no list, no other UI for it.
3. **Sizes per model.** The main card's values come from `_modelEdit.Current` as today. The
   underground card's come from the declared underground NMF: replace `_undergroundNodeCount`
   with a small `internal readonly record struct ModelStats(int Nodes, float Length, float
   Width, float Height, int Polygons)` (in EditorWindow.Mesh.cs, with `static ModelStats
   From(SceneModel)`: Meshes.Count, Bounds.Extent Z / X / Y, the sum of `TriangleCount`), so
   `DeclaredNodeCount` becomes `DeclaredModelStats` (same `NmfReader.Read`, same catch list,
   same log line) and `LoadUndergroundAsync` builds the stats from the loaded model when the
   view accepted it, else from the declared file — the numbers are the same either way. The
   underground card shows "N nodes", the three sizes and "N polygons" once read; empty sizes
   and polygons with "not found" in `DangerText` when the file cannot be read; everything empty
   without a declaration or while reading. Both `RefreshMeshCard` (main) and
   `RefreshUndergroundRow` refresh the total below.
4. **Total polygons.** Under the second card, a smaller line: `TextBlock` named
   `TotalPolygons`, FontSize 11, `EditorTheme.TextMuted`, text `Total polygons: 360`
   (`polygons.ToString("#,0", InvariantCulture)`; main + underground where the underground
   stats are known; empty when no model is loaded at all). Above 15 000: `DangerText` +
   SemiBold + the same tooltip as the per-model line. Left-aligned. The grid becomes
   `Auto,Auto,Auto,*` (main card, underground card, total line, filler).
5. Everything else stays: `SelectMesh` / `SelectedMesh` / `RotateModel` / `ScaleModel` /
   `ResetModel` / `IsModelDirty`, the import flows, the read-only disabling with the "read-only
   building" tooltip, the Labels behaviour of Edit nodes, `RefreshMeshCard`'s name.

## Done when
- UI-R16-A the two titled cards, the button rows and the removed `ModelInfo` card as in Design 1.
- UI-R16-B `EditModel` as in Design 2 with `ModelEditing` / `SetModelEditing`.
- UI-R16-C the per-model sizes and polygon lines as in Design 3, the underground ones read from
  the declared NMF.
- UI-R16-D `TotalPolygons` as in Design 4.
- UI-R16-E tests in `Editor\Tests\UiSmokeTests.cs`; `TotalChecks` stays 38 (extend the existing
  checks, add none):
  `ui.mesh.select` reads `MainModelLength` / `MainModelWidth` / `MainModelHeight` (44.80 /
  36.00 / 5.00 m, still equal to the Z / X / Y extents) and `MainModelPolygons` ("360 polygons",
  `Text` brush), `TotalPolygons` == "Total polygons: 360" in the `TextMuted` brush, then the
  Edit model contract: `EditModel` visible with the content "Edit model", `!window.ModelEditing`
  at first; `editModel.IsChecked = true` → `ModelEditing`, `!NodeEditing`,
  `tool.MeshHighlight` has three labels whose first is `SizeLabel('X', model.Bounds.Extent.X)`
  and whose box Min / Max equal `model.Bounds`; then `editNodes.IsChecked = true` →
  `!ModelEditing`, `editModel.IsChecked == false`, `NodeEditing` (the existing Edit nodes flow
  continues from there unchanged); at the end `window.SetModelEditing(true)` before
  `SetMode(Building)` and `!ModelEditing`, `editModel.IsChecked == false`, `tool.MeshHighlight
  == null` after it. `ui.mesh.transform` watches `MainModelLength` / `MainModelWidth` swap
  instead of `ModelLength` / `ModelWidth`. `ui.import.obj` reads `MainModelPolygons` == "2
  polygons", `TotalPolygons` == "Total polygons: 2", `EditModel` visible and `EditNodes` hidden
  for the one-node quad. `ui.spatial.underground`: after the missing-file declaration
  `UndergroundModelLength` and `UndergroundModelPolygons` are ""; after the import of the
  fixture copy `UndergroundModelNodes` "4 nodes", `UndergroundModelLength` "44.80 m",
  `UndergroundModelWidth` "36.00 m", `UndergroundModelHeight` "5.00 m",
  `UndergroundModelPolygons` "360 polygons", `TotalPolygons` "Total polygons: 720" (wait for
  the read with the existing `WaitUntil` pattern). `ui.layout`'s `CheckNamedBounds` names
  `MainModelRow`, `UndergroundModelRow`, `TotalPolygons`. Every other check stays green;
  `ui.screenshot` keeps writing `building-editor-mesh.png`.
- UI-R16-F README: the Mesh mode section updated (two cards, Edit model = the whole model
  selected in the view, sizes and polygons per model, the Total polygons line).
- UI-R16-G Verification ONCE at the end, from the working directory: write all code first, then
  `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` (0 errors, no new
  warnings); `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test`
  (63/63; one `plaza.obj: FAIL` line inside a passing check is a known stale sample);
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
  (38/38). Fix what fails, rerun only the failing suite, read
  `test-work\ui-smoke\building-editor-mesh.png`, then write the report.

## Files and ownership
May change: `Editor\Ui\EditorWindow.Mesh.cs`, `Editor\Ui\EditorWindow.Underground.cs`,
`Editor\Ui\EditorWindow.cs` (only if a hook the cards need is missing; today none is),
`Editor\Tests\UiSmokeTests.cs`, `README.md`; may create the report. Nothing else: not
`EditorControls.cs`, `EditorTheme.cs`, `ToolState.cs`, `ModelEdit.cs`, the formats, the store,
`OverlayTheme.cs`, `ImageButtons.cs`, the assets, the csproj, `src\GuiInjector`, the game, the
launcher, `build.ps1`, `tools\`, `media_soviet`, `WorldOverhaul\assets`, `WorldOverhaul\bin`,
`WorldOverhaul\include`, `WorldOverhaul\*.exe`; do not start the editor exe interactively, the
game or the launcher; no Git commands; no new packages; never delete a file (move it to
`docs\agent-work\ui-rounds\retired\` if one must go). Every colour through `EditorTheme` /
`EditorControls`; no literal colours. The smoke test already runs on a throwaway copy of the
fixture; keep it that way.

## Required return
The report at the report path and as the final answer: STATUS, changed paths with behaviour,
the three verification commands with exit status and result, what
`building-editor-mesh.png` shows, risks for Fable.
