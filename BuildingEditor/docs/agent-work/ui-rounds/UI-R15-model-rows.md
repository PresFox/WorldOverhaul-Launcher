# UI-R15: the Mesh panel becomes two model rows, an info panel and a Nodes window

## Assignment
Executor: Claude subagent (Opus), 2026-09-24.
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
(edits are accepted only here; no other worker is editing).
Baseline: no Git. The tree is as UI-R14 left it (published 2026-09-24 10:16: Debug build 0
warnings, `--self-test` 63/63, `--ui-smoke-test` 38/38).
Report path: docs\agent-work\ui-rounds\UI-R15-report.md

## The user's request (2026-09-24, with a crossed-out screenshot of the Mesh panel)
"Will need a lot of simplification and changes. Two rows, one for a main mesh, one for a
underground mesh. Both either have a "import model" when there is no mesh yet, and a "Replace
model" when there is. Show the name of the mesh when loaded and the amount of nodes. If there is
more then 1 node, offer a "Edit node" button. A simple information panel for the length / width /
height of the mesh in meters, and the amount of polygons. Red when above 15000."

The crossed-out part is the mesh list (per-mesh and per-texture summary lines). Today's Mesh mode
(`Editor\Ui\EditorWindow.Mesh.cs`, built by UI-R8 and restyled by UI-R13) shows a "Mesh" card
(selected mesh name and size, model size, the Transform tools Rotate / Scale / Fit / Reset with
their notes) above the `MeshList` ListBox; a mesh is selected by clicking the model or a list
row (`SelectMesh`, viewport highlight through `ToolState.MeshHighlight`). Two actions exist
without any button: `EditorWindow.ImportModel()` (EditorWindow.cs ~689: picks .obj / .gltf /
.glb, `ModelConverter.Convert` into the building folder, asks "Replace model?" when the NMF
exists, `BeginLoad()`) and `ImportUndergroundAsync()` (EditorWindow.Underground.cs ~89: NMF
then MTL pickers, `BuildingStore.ImportModelFiles`, `UndergroundMesh.ApplyPaths` rewriting the
`$UNDERGROUND_MESH_WORKSHOP` line; `UpdateUnderground()` loads the declared model into
`Host.Viewport.UndergroundScene` and reports a load error in `_statusUnderground`).

## Corrections (the user, 2026-09-24, in this order; the later one wins)
1. "Edit nodes. One button" — the label is "Edit nodes" and there is one such button.
2. "No, again too complicated. I want the controls to be user friendly and intuitive. That
   means that when edit nodes is pressed, the labels turn on, and the nodes can be individually
   selected. Nothing else yet." — so: NO Nodes window, NO transform controls in the UI. `EditNodes`
   is a ToggleButton in the main model row (shown when the main model has more than one node):
   checked = the view's Labels toggle is switched on and a click on a node in the 3D view selects
   it (the existing `SelectMesh` path and highlight); unchecked = selection cleared and viewport
   clicks no longer select nodes (Labels stay as they are); leaving Mesh mode turns it off.
   `public bool NodeEditing` / `public void SetNodeEditing(bool)` for the tests. The transform
   methods (`RotateModel` / `ScaleModel` / `ResetModel` / `IsModelDirty`, `ModelEdit`, the NMF
   write-back in `SaveBuilding`) stay as internal API; `ui.mesh.transform` drives them directly.
   The panel is only the two rows and the `ModelInfo` card. Design items 4 and 5 below are
   superseded accordingly (no `NodesWindow.cs`; if one was created it is moved to
   `docs\agent-work\ui-rounds\retired\NodesWindow.cs.txt`).

## Design (Fable's decisions)
The Meshes panel (`MeshesPanel`, shown in Mesh mode) becomes, top to bottom, inside the existing
panel card:

1. Row `MainModelRow` — caption "Main model"; `MainModelName` (13 SemiBold `TextStrong`: the
   model file name, e.g. `two_floor_test.nmf`, or "no model" in `TextMuted` when the building has
   no model or zero meshes); `MainModelNodes` (12 `TextMuted`: "4 nodes" / "1 node", empty
   without a model); the action button `MainModelAction`: "Import model…" when there is no model,
   "Replace model…" when there is (both call `ImportModel()`; a dark button); `EditNodes`
   ("Edit nodes", a standard button; the user's correction of 2026-09-24: "Edit nodes. One
   button" — this is the only such button in the panel) shown only when the main model has
   more than one node; it opens the Nodes window (4). For a read-only building
   (`Session.IsWritable` false, e.g. native) the action button is disabled with the tooltip
   "read-only building".
2. Row `UndergroundModelRow` — caption "Underground model"; `UndergroundModelName` (the
   declared NMF file name from `UndergroundMesh.Declaration`, or "no model"); `UndergroundModelNodes`
   ("N nodes" once the declared model is loaded, "not found" in `DangerText` when the load
   failed, empty when nothing is declared); `UndergroundModelAction`: "Import model…" without a
   declaration, "Replace model…" with one, disabled read-only; NO Edit nodes button on this row
   (the user's correction: one button; the Nodes window lists the underground nodes in a second
   section when an underground model is loaded). The action calls `ImportUndergroundAsync()`, extended so
   its first picker accepts `*.nmf`, `*.obj`, `*.gltf`, `*.glb`: an `.nmf` continues with the MTL
   picker and the copy as today; a convertible file is converted with `ModelConverter.Convert`
   into the building folder (asking "Replace <stem>.nmf?" through `ConfirmReplaceAsync` when it
   exists, like `ImportModel`), and the converted NMF / MTL basenames are applied with
   `UndergroundMesh.ApplyPaths`. Keep the test hook pattern: a `PickUndergroundFile` func like
   `PickModelFile` so the smoke test can drive it without a dialog.
3. Info card `ModelInfo` (an `EditorControls.Card(content, "Model size")` under the rows): three
   labelled values on one row, `ModelLength` = the main model's Z extent, `ModelWidth` = its X
   extent, `ModelHeight` = its Y extent, each "0.00 m" (12 SemiBold `Text`, captions "Length",
   "Width", "Height" in `TextMuted`), and `ModelPolygons` on a second row: "360 polygons" (the sum
   of `TriangleCount` over the main model's meshes) in `Text`, switching to `DangerText` (and
   SemiBold) when the count is above 15 000; add an internal static helper
   `ModelInfoFormat.IsHeavy(int polygons)` (or similar) so the threshold is testable. The values
   follow the current (possibly transformed) model, like the old "Model size" line did.
4. `NodesWindow` (new `Editor\Ui\NodesWindow.cs`): a non-modal owned window (`Show(owner)`,
   one instance per editor window, `Activate()` when already open, closed when the building
   reloads or the editor closes; Escape closes it), 460 px wide, `SizeToContent.Height`,
   `CenterOwner`, `EditorTheme.Apply`, title "Nodes — <model file name>". Content: `NodeList`
   (a ListBox, one row per node: "<name> — <vertices> vertices, <triangles> triangles, material
   <name>"; selecting a row calls the owner's `SelectMesh(index)` and the owner's selection
   changes (a click on the model) select the row, the same two-way sync `MeshList` has today
   through `_syncingMeshList`), the selected node's size `NodeSizeX` / `NodeSizeY` / `NodeSizeZ`
   ("X 36.00 m" …, empty without a selection, with the hint "click a node in the list or on the
   model" in `TextMuted`), and — for the main model only — the Transform card exactly as today
   (`RotateAxis`, `RotateAngle`, `RotateMinus`, `RotatePlus`, `ScaleFactor`, `ScaleApply`,
   `FitAxis`, `FitTarget`, `FitApply`, `ModelReset` with its danger role, the transform note and
   the read-only note `MeshCardNote`), driven by the owner's existing `RotateModel` /
   `ScaleModel` / `ResetModel`; the window refreshes when the owner's model changes
   (`ApplyModel`). When an underground model is loaded, the same window also lists its nodes
   in a second, list-only section under an "Underground model" caption (names, counts and
   sizes; no Transform card, no viewport selection sync, since the highlight is for the main
   model). A Close button at the bottom right (standard).
5. Gone: the `MeshList` ListBox, `MeshListItem`, the per-texture summary lines, the "Mesh" card's
   selected-mesh block, the "no mesh selected — click the model" hint (a click on the model still
   selects a node and highlights it; the Nodes window shows it when open). `SelectMesh`,
   `SelectedMesh`, `RotateModel`, `ScaleModel`, `ResetModel`, `IsModelDirty`, `ImportModel()` and
   the save path keep their names and behaviour. The status bar's underground error stays.

## Done when
- UI-R15-A the two rows, the action buttons with their Import / Replace states and read-only
  disabling, the node counts and the Edit node buttons as in Design 1–2.
- UI-R15-B the info card as in Design 3, refreshed on load, on every transform and after an
  import.
- UI-R15-C the Nodes window as in Design 4, opened by the one Edit nodes button, with the
  underground section when an underground model is loaded.
- UI-R15-D the underground import accepts .nmf and the convertible formats as in Design 2.
- UI-R15-E tests in `Editor\Tests\UiSmokeTests.cs`, `TotalChecks` stays 38 (rename / extend the
  existing checks, add none): `ui.mesh.select` asserts `MainModelName` == the fixture's NMF
  name, `MainModelNodes` == "4 nodes", `MainModelAction` content "Replace model…" and enabled,
  `EditNodes` visible with the content "Edit nodes" (and no other Edit nodes button anywhere),
  `UndergroundModelName` "no model" with `UndergroundModelAction` "Import model…", the info values (Length 44.80 m, Width 36.00 m, Height 5.00 m, "360 polygons" in the
  `Text` brush) and the heavy helper (15 000 not heavy, 15 001 heavy), then opens the Nodes
  window headless (`window.ShowNodes()` or the button's click), checks four `NodeList` rows,
  selects row 0 and sees `SelectedMesh` == 0 and `NodeSizeX/Y/Z` filled, then `SelectMesh(2)`
  from the owner and sees the list follow; `ui.mesh.transform` drives the transform controls
  inside the Nodes window (same assertions as today, including Reset and the dirty title) and
  sees the info card's Length / Width swap after a 90° Y rotation; `ui.import.obj` clicks
  `MainModelAction` (with `PickModelFile` set) instead of calling `ImportModel()` directly;
  `ui.spatial.underground` also asserts `UndergroundModelName` shows the declared name and
  `UndergroundModelNodes` "not found" after the missing-file declaration, and, with
  `PickUndergroundFile` returning a temp copy of the fixture's NMF (and the MTL through the
  second hook or the same func called twice), that "Import model…" imports it and the row shows
  the name with "4 nodes"; `ui.open.native` asserts `MainModelAction` is disabled for the
  native building; `ui.layout`'s `CheckNamedBounds` names `MainModelRow`, `UndergroundModelRow`,
  `ModelInfo` instead of `MeshList`; every early check that used `MeshList` (around line 182 and
  1092) uses the new names. Every other check stays green.
- UI-R15-F README: the Mesh mode section rewritten (rows, Import / Replace, node counts, Edit
  node, the Nodes window with the transforms, the info card with the 15 000 polygon warning,
  the underground import formats).
- UI-R15-G Verification ONCE at the end: `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug`
  (0 errors, no new warnings); `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test`
  (63/63; one `plaza.obj: FAIL` line inside a passing check is a known stale sample);
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
  (38/38). Fix what fails, rerun only the failing suite, read the screenshots
  `test-work\ui-smoke\building-editor*.png`, then write the report.

## Files and ownership
May change: `Editor\Ui\EditorWindow.Mesh.cs` (rewrite), `Editor\Ui\NodesWindow.cs` (new),
`Editor\Ui\EditorWindow.Underground.cs`, `Editor\Ui\EditorWindow.cs` (only the `_meshList`
wiring, the import remarks, load / close hooks the rows and the Nodes window need),
`Editor\Ui\EditorWindow.Panels.cs` (only if the panel host needs it), `Editor\Tests\UiSmokeTests.cs`,
`README.md`; may create the report. Nothing else: not `ModelEdit.cs`, the formats, the store,
`OverlayTheme.cs`, `ImageButtons.cs`, `EditorWindow.Palettes.cs`, `EditorTheme.cs`, the
assets, the csproj, `src\GuiInjector`, the game, the launcher, `build.ps1`, the editor exe
interactively. No new packages. Use `EditorControls` (Card, PanelCard, Button, DarkButton,
DangerButton, Caption, Restyle) and `EditorTheme` tokens for every colour; no literal colours.

## Required return
The report at the report path and as the final answer: STATUS, changed paths with behaviour,
the three verification commands with exit status and result, what the screenshots show, risks
for Fable.
