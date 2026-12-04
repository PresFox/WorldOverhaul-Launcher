# UI-R15 report: the Mesh panel becomes two model rows, an info card and an Edit nodes toggle

STATUS: done, verified. Build 0 errors / 0 warnings, `--self-test` 63/63, `--ui-smoke-test` 38/38
(`TotalChecks` unchanged at 38). Executor: Claude subagent (Opus), 2026-09-24.

Both corrections that arrived during the round were applied, the second replacing the first:

1. "Edit nodes. One button." — one button, plural label, on the main row only.
2. "No, again too complicated. … when edit nodes is pressed, the labels turn on, and the nodes can be
   individually selected. Nothing else yet." — **no Nodes window at all** (it was never written, so
   nothing had to be moved to `docs\agent-work\ui-rounds\retired\`), **no transform controls**, and
   `EditNodes` is a toggle that switches the view's Labels on and arms node picking.

## Changed paths and what they do now

* `Editor\Ui\EditorWindow.Mesh.cs` — rewritten. The Meshes panel is now, top to bottom:
  * `MainModelRow` — caption "Main model", `MainModelName` (the model's file name, or "no model" in
    `TextMuted`), `MainModelNodes` ("4 nodes" / "1 node"), the dark `MainModelAction`
    ("Import model…" without a model, "Replace model…" with one, both calling `ImportModel()`), and
    `EditNodes`, a choice-toggle labelled "Edit nodes" shown only when the model has more than one
    node.
  * `UndergroundModelRow` — the same three labels plus `UndergroundModelAction` calling
    `ImportUndergroundAsync()`; `UndergroundModelNodes` is empty without a declaration, the node
    count once the declared NMF has been read, and "not found" in `DangerText` when it cannot be read.
  * `ModelInfo` — `EditorControls.Card(…, "Model size")` with `ModelLength` (Z extent), `ModelWidth`
    (X), `ModelHeight` (Y) as "0.00 m" and `ModelPolygons` ("360 polygons"), which turns
    `DangerText` + SemiBold above 15 000 polygons and gains a tooltip there.
  * Both actions are disabled with the tooltip "read-only building" when `Session.IsWritable` is false.
  * `NodeEditing` / `SetNodeEditing(bool)` are public. On: the `LabelsToggle` is switched on (so the
    node names show over the view) and `SelectPickedMesh` lets a viewport click select the node under
    the pointer through the existing `SelectMesh` path, highlight box and axis-size labels. Off: the
    selection is cleared and a click selects nothing; the Labels toggle is left as the user left it.
    `LeaveMeshMode()` (called when the workspace leaves Mesh) turns it off and clears the selection,
    and a model with one node hides the toggle and forces it off.
  * New internal helper `ModelInfoFormat`: `HeavyPolygons` (15 000), `IsHeavy(int)`, `Polygons(int)`,
    `Nodes(int)`, `Size(float)`.
  * Gone: `MeshListItem`, `PopulateMeshList`, `OnMeshListSelectionChanged`, the Mesh card's
    selected-mesh block (`MeshName`, `MeshSizeX/Y/Z`, `MeshCounts`, `ModelSizeX/Y/Z`), the transform
    controls (`RotateAxis`, `RotateAngle`, `RotateMinus`, `RotatePlus`, `ScaleFactor`, `ScaleApply`,
    `FitAxis`, `FitTarget`, `FitApply`, `ModelReset`), `MeshTransformNote` and `MeshCardNote`.
  * Kept unchanged in name and behaviour: `SelectMesh`, `SelectedMesh`, `RotateModel`, `ScaleModel`,
    `ResetModel`, `IsModelDirty`, `ApplyModel`, `UpdateMeshHighlight`, `MeshIndexOf`, `ModelEdit` and
    the NMF write-back in `SaveBuilding`. `RefreshMeshCard()` also kept its name (it now refreshes the
    rows and the info card) so `UpdateChrome` in `EditorWindow.cs` did not have to change.
* `Editor\Ui\EditorWindow.Underground.cs` — the row's state (`_undergroundDeclaredName`,
  `_undergroundNodeCount`, `_undergroundReading`) is kept beside the view state and refreshed from
  `UpdateUnderground` / `DisableUnderground` / `LoadUndergroundAsync`. `ImportUndergroundAsync` now
  accepts `*.nmf`, `*.obj`, `*.gltf`, `*.glb`: an NMF continues with the MTL picker and
  `BuildingStore.ImportModelFiles` exactly as before, a convertible file goes through
  `ConvertUndergroundAsync` (asks `ConfirmReplaceAsync` when `<stem>.nmf` exists, runs
  `ModelConverter.Convert` into the building folder, **puts `renderconfig.ini` back byte for byte**
  because the converter repoints it at what it wrote — right for the main model, wrong for the
  underground one — then `UndergroundMesh.ApplyPaths`). New test hook
  `PickUndergroundFile` (called once for the model, again for the MTL), `PickStorageFileAsync` now
  takes a pattern array. `DeclaredNodeCount` reads the declared NMF straight off disk for the row.
* `Editor\Ui\EditorWindow.cs` — six small edits only: the `_meshList` field, its construction and its
  `SelectionChanged` wiring removed; `PopulateMeshList(building)` → `OnBuildingLoaded(building)`;
  `SelectMesh(null)` on leaving Mesh mode → `LeaveMeshMode()`; the pick path → `SelectPickedMesh(pick)`;
  `ImportModel`'s "no control binds it" remark replaced by the Main model row.
* `Editor\Tests\UiSmokeTests.cs` — `TotalChecks` stays 38, no check added or removed.
  `ui.open` and `ui.open.native` read the new rows (the native one also asserts both actions disabled
  and the "read-only building" tooltip); `ui.layout`'s `CheckNamedBounds` names `MainModelRow`,
  `UndergroundModelRow`, `ModelInfo`; `ui.mesh.select` covers the rows, the info values (44.80 /
  36.00 / 5.00 m, "360 polygons" in the `Text` brush), `ModelInfoFormat.IsHeavy(15000/15001)` and the
  whole Edit nodes contract (click selects nothing while off, the toggle switches Labels on, a click
  then selects, `SelectMesh(2)` drives the highlight, off clears, leaving Mesh mode turns it off);
  `ui.mesh.transform` drives `RotateModel` / `ScaleModel` / `ResetModel` directly and watches the info
  card's Length / Width swap and the dirty star; `ui.import.obj` clicks `MainModelAction` and checks
  the row afterwards ("import_smoke.nmf", "1 node", "2 polygons", no Edit nodes);
  `ui.spatial.underground` adds the row assertions for the missing-file declaration ("missing.nmf",
  "not found", "Replace model…") and an import through `PickUndergroundFile` of a temp copy of the
  fixture's NMF + MTL ("underground_smoke.nmf", "4 nodes", both files copied, the declaration
  rewritten). `ui.screenshot` also writes `building-editor-mesh.png` (see below).
* `README.md` — the Mesh mode section rewritten (the two rows, Import / Replace, node counts, the Edit
  nodes toggle with labels-on + click-to-select, the Model size card with the 15 000 polygon warning,
  the underground import's formats and the renderconfig note); the side-panel sentence, the
  `DangerButton` role list, the Ctrl+Z text-box list, the `$UNDERGROUND_MESH_WORKSHOP` paragraph (the
  import has a home again), the converter's entry points (now three) and the smoke-test file list
  updated.
* `docs\agent-work\ui-rounds\UI-R15-report.md` — this report.

Nothing else was touched: `ModelEdit.cs`, the formats, the store, `OverlayTheme.cs`,
`ImageButtons.cs`, `EditorWindow.Palettes.cs`, `EditorTheme.cs`, the assets, the csproj,
`src\GuiInjector`, the game, the launcher and `build.ps1` are unchanged, no package was added, and
every colour comes from `EditorTheme` / `EditorControls` (the rows use `Row` / `RowBorder`, the card
`EditorControls.Card`, the toggle `EditorControls.ChoiceToggle`).

## Verification (from the working directory, PowerShell 7)

| Command | Exit | Result |
| --- | --- | --- |
| `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` | 0 | Build succeeded, **0 Warning(s), 0 Error(s)** |
| `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` | 0 | **63/63 checks, 0 failed, 0 skipped** (with the known `plaza.obj: FAIL` line inside a passing check) |
| `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` | 0 | **38/38 checks, 0 failed, 0 skipped** |

Every suite passed on its first run; the smoke suite was run again only to produce the new Mesh-mode
screenshot, and the whole set was re-run at the end so the numbers above describe the final tree.

## Screenshots (`test-work\ui-smoke`)

* `building-editor-mesh.png` (new, 1500×950, Mesh mode, node editing on, node 0 selected) — the round's
  actual result: the **Main model** row with `two_floor_test.nmf`, "4 nodes" and the dark
  **Replace model…** / **Edit nodes** pair (the toggle dark = checked), the **Underground model** row
  with "no model" and **Import model…**, and the **Model size** card (dark title bar) reading
  Length 44.80 m · Width 36.00 m · Height 5.00 m over "360 polygons". The view carries the four node
  labels (`upper_slab`, `structure`, `ground_slab`, `ramp_deck`) that Edit nodes switched on, and the
  Mesh button in the dock is lit. No clipping, no overflow, the Problems dock unchanged underneath.
* `building-editor.png` (1500×950) and `building-editor-1100x700.png` — Building mode as before
  (Outline, Inspector with `$NAME_STR`, Problems dock, the floating view cards and the mode dock); the
  panel rework changed nothing there, and both still render the launcher's cream/charcoal look.
* `spatial-after-place.png` / `spatial-after-copy.png` — untouched by this round.

## Risks for Fable

1. **The underground row's node count is deliberately independent of the underground view.** It is read
   straight off the declared NMF, so a model the view refuses (its coordinates are not underground, its
   MTL is missing) still reports "N nodes" while the status bar keeps the view's error. That is what
   makes the brief's "the row shows the name with 4 nodes" possible with the fixture's own (above-ground)
   NMF. If you would rather the row say "not found" whenever the view refuses the model, it is one line
   in `LoadUndergroundAsync`.
2. **The transform API is now UI-less.** `RotateModel` / `ScaleModel` / `ResetModel`, `ModelEdit` and the
   `<name>.nmf.bak` write-back in `SaveBuilding` still work and are checked by `ui.mesh.transform`, but
   nothing in the window can make the model dirty any more, so the read-only note
   ("the transformed model cannot be saved") and that save path are unreachable from the UI this round.
3. **Converting an underground model writes into the building folder.** `renderconfig.ini` is restored,
   but a converted underground model whose stem equals the main model's would still overwrite the main
   `<stem>.nmf` (the Replace prompt asks first). The conversion path has no smoke check — `TotalChecks`
   had to stay 38, so only the `.nmf` branch is covered.
4. **The NMF branch still shows a real dialog on a name clash** (`ConfirmReplaceAsync` on "already
   holds"), so a headless caller must pick a file name the building folder does not hold yet; the smoke
   test copies the fixture NMF as `underground_smoke.nmf` for exactly that reason.
5. **Pre-existing, now visible:** `_undergroundNmf` / `_undergroundMtl` are not cleared by a reload, so a
   different building declaring the same relative paths keeps the previous read (and therefore the
   previous node count in the row) until the declaration changes.
6. `RefreshMeshCard` kept its name although there is no Mesh card left, purely to keep `UpdateChrome` in
   `EditorWindow.cs` out of the diff; rename it whenever `EditorWindow.cs` is open for other reasons.
7. The underground row reserves an empty line where its node count goes, so both rows keep the same
   height while nothing is declared — deliberate, but it is the one place the panel looks slightly airy.
