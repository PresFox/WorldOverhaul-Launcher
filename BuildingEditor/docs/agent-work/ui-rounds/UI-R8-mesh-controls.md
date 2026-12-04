# UI-R8: Mesh mode gets mesh picking, size readouts along the three axes, and rotate / scale of the model

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 220)
Phase: post-plan UI rounds (user feedback on the Building Editor)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor (edits are accepted only here)
Read-only inputs: none
Baseline: no Git in this tree. The tree is as UI-R7 left it (accepted by Fable before this dispatch):
the tool bar holds the title, a Menu button, six image mode buttons (`WorkspaceMode`, `SetMode`)
and image Undo / Redo; Mesh mode selects the side panel's Meshes tab (index 4), which today holds
only the `MeshList` ListBox of summary strings. The Debug build has 0 errors, `--self-test` passes
59/59 and `--ui-smoke-test` passes every check (read `TotalChecks`). Read the files as they are.
Dependencies: UI-R6 and UI-R7 (accepted).
Report path: docs\agent-work\ui-rounds\UI-R8-report.md

## Goal and non-goals
The user's request (verbatim): "Start already on the mesh controls. Add ability to click the
model, displaying sizes along all three axis and give the ability to rotate the model and to
scale the model."

Then, on Fable's first draft, the user ruled: "No, everything should be converted to nmf when it
is opened and kept as nmf in the editor. So the scaling / rotation controls should work on any
model." The editor already converts OBJ / glTF / GLB on open, so every loaded model is an NMF
`SceneModel`; the transform controls and the write-back therefore work for every loaded model,
whatever file produced it (a `fromObj` or a native `B3DMH` file, any number of material ranges
per mesh, odd or even triangle counts). Only saving needs a writable building.

Goal: in Mesh mode a click on the 3D model selects the mesh under the pointer, the Meshes tab
shows a Mesh card with the selected mesh's size along X, Y and Z and the whole model's size, the
viewport draws the selected mesh's bounding box with the three sizes as labels, and the card
offers rotate (about X, Y or Z by an angle) and scale (a factor, or fit one axis to a target
size) for the whole model. Transforms apply in memory at once (the view updates), and Save writes
the transformed NMF beside a backup. The NMF writer grows so it can write back every model the
reader loads. Non-goals: no per-mesh transforms, no translation, no non-uniform scale, no change
to building.ini objects (connections, markers, roads are not moved by a model transform; say so
in the card), no undo history for model transforms (a Reset button restores the loaded model), no
change to the underground model, no launcher changes (the launcher's `NmfDimensions` still aligns
the position stream to 4 bytes; a separate launcher round fixes that), no packages.

## Done when
- UI-R8-A (pure): `Editor\Formats\SceneTransform.cs`, `public static class SceneTransform` with
  `public enum Axis { X, Y, Z }` (top level, same file) and
  `public static SceneModel Rotate(SceneModel model, Axis axis, double degrees)`,
  `public static SceneModel Scale(SceneModel model, double factor)`,
  `public static SceneModel Transform(SceneModel model, Matrix4x4 matrix)`. Rotation is about the
  origin, right-handed, System.Numerics convention (`Matrix4x4.CreateRotationX/Y/Z` applied with
  `Vector3.Transform`): +90° about Y maps (x, y, z) to (z, y, -x); +90° about X maps (x, y, z) to
  (x, -z, y); +90° about Z maps (x, y, z) to (-y, x, z). Compute in double and snap any component
  whose magnitude is below 1e-9 to 0 so multiples of 90° stay exact and four +90° turns reproduce
  the input exactly. Positions are transformed by the matrix; normals, tangents and binormals by
  the rotation part only and re-normalised (a uniform scale leaves them unchanged); UVs, indices,
  ranges, names and material names pass through; every mesh's `Bounds` and the model's `Bounds`
  are recomputed from the transformed positions (`Bounds3.FromPoints`). `Scale` rejects factors
  that are not finite or not > 0 (`ArgumentOutOfRangeException`).
- UI-R8-B (pure): `NmfWriter.Write(SceneModel)` writes back every model the reader loads.
  (1) Every range of a mesh is written as its own sub-group record, in order, with its first
  index, index count and material index (today the writer emits one sub-group with
  `Ranges[0]`'s material; read `NmfReader` for the sub-group layout it parses: the draw-group
  header's sub-group count and one record per sub-group). A mesh with a single range covering
  all its indices writes the same bytes as today, so the `convert.*` byte-identity checks keep
  passing. (2) The odd-triangle-count refusal goes: the game reads such files (the reader is
  loader-faithful and native files have odd counts); only the launcher's `NmfDimensions`
  misreads them, and that is fixed on the launcher side later. The uint16 vertex cap stays (a
  loaded model never exceeds it). (3) The output is always the `fromObj` layout: one geometry
  record per mesh with identity matrices; a native file's transform and skip records and bone
  extras are not carried over (document that in the README: such data only exists in models
  copied out of the game's own files). `NmfWriter.Write(ObjModel)` (the OBJ / glTF conversion
  path) keeps its behaviour except that odd triangle counts are accepted there too, so a model
  with an odd number of faces converts on open instead of failing.
- UI-R8-C: mesh selection. `EditorWindow` gets `public int? SelectedMesh { get; }` and
  `public void SelectMesh(int? index)`. In Mesh mode (`Mode == WorkspaceMode.Mesh`) a left click
  in the viewport that hits a mesh selects it (`OnPicked` already receives the viewport's
  `PickResult`; use `hit.Mesh` to find the index in `Host.Viewport.Scene.Meshes`), a click on
  empty ground deselects. For that, `ToolState` gets `public bool MeshMode { get; set; }`: while
  true, a left press does not hit-test or select spatial objects and returns false (so the
  viewport picks and orbits as it does on empty space), and the right press keeps its cancel
  behaviour; `SetMode` sets `MeshMode = mode == WorkspaceMode.Mesh` on the current tool state and
  the load path seeds it for a new one. Leaving Mesh mode clears the mesh selection. The
  `MeshList` items become one object per mesh (a small record with the mesh index and the summary
  text, `ToString()` returning the text so the list looks as today; the texture lines that follow
  the meshes stay as plain strings or a second record), the list selection follows `SelectMesh`
  and selecting a mesh item in the list calls `SelectMesh` (re-entrancy guard).
- UI-R8-D: the Mesh card. The Meshes tab becomes a Grid (rows Auto, *) with a card named
  `MeshCard` (an `EditorControls.Card`) above `MeshList`. The card shows: the selected mesh's
  name (`MeshName`, "no mesh selected — click the model" when none), its size as three fields
  `MeshSizeX`, `MeshSizeY`, `MeshSizeZ` (TextBlocks, "12.50 m", from the mesh `Bounds` extents),
  the model's size `ModelSizeX/Y/Z` (from the scene bounds), the vertex / triangle counts and
  material of the selected mesh, then the transform controls: a `ComboBox` `RotateAxis` (X, Y, Z;
  Y selected), a numeric `RotateAngle` field (degrees, default 90, `EditorControls.Number` or a
  TextBox parsed with invariant culture), buttons `RotateMinus` ("Rotate -") and `RotatePlus`
  ("Rotate +"); a `ScaleFactor` field (default 1) with `ScaleApply` ("Scale"); a `FitAxis`
  ComboBox (X, Y, Z; X selected), a `FitTarget` field (metres) with `FitApply` ("Fit size": the
  uniform factor is target divided by the model's current extent along the axis; disabled while
  that extent is 0); `ModelReset` ("Reset model", enabled while the model is dirty); and a line
  "Transforms rotate / scale the whole model about its origin; building.ini objects are not
  moved." The transform controls work for every loaded model. When the session is not writable
  (a native building) they still preview in memory, and a `MeshCardNote` TextBlock says
  "read-only building: the transformed model cannot be saved"; Save stays disabled for it as
  today.
- UI-R8-E: transforms in memory. `public void RotateModel(Axis axis, double degrees)`,
  `public void ScaleModel(double factor)`, `public void ResetModel()` and
  `public bool IsModelDirty { get; }` on `EditorWindow`. The window keeps the loaded model and the
  current model (an `Editor\Ui\ModelEdit.cs` helper is fine). A transform: computes the new model
  through `SceneTransform`, rebuilds the viewport scene from it keeping the loaded materials and
  textures (add `public BuildingScene WithModel(SceneModel model)` to `BuildingScene`: same
  `Building`, `Materials`, new meshes and bounds; do not decode textures again), assigns
  `Host.Viewport.Scene`, updates `_maxY` and the cut slider (`ConfigureCutSlider`), refreshes the
  card's sizes and the highlight, fits the view (`Host.Viewport.Fit()`), and marks the model
  dirty. Reset restores the loaded model the same way and clears the flag. Loading another
  building or reloading discards the edit state.
- UI-R8-F: highlight. While a mesh is selected, the viewport draws its bounding box (12 lines,
  colour `#FFC8D98A`-like, i.e. the palette accent) and three labels "X 12.50 m", "Y 3.20 m",
  "Z 8.00 m" at the midpoints of a bottom edge along X, a vertical edge and a bottom edge along Z.
  `ToolState` owns the overlay batch and the world labels, so give it
  `public (Bounds3 Box, string[] Labels)? MeshHighlight { get; set; }` (or equivalent) that its
  rebuild includes in `OverlayBatch.Lines` and in the labels it hands to
  `ViewportOverlay.SetWorldLabels`; the window sets it from `SelectMesh` and after each
  transform, and clears it on deselect.
- UI-R8-G: saving. `SaveBuilding()` saves the ini as today, then, when the model is dirty and
  the session is writable: `NmfWriter.Write(current)`; copy the existing NMF to `<name>.nmf.bak`
  beside it (overwrite an older backup); `AtomicFile.Save(ModelPath, bytes, null)`; give the
  session the new model (`EditorSession` gets `internal void ReplaceBuilding(LoadedBuilding
  building)` that swaps `Building` and raises `Changed`); clear the dirty flag; the save message
  ends with "model saved (backup <name>.nmf.bak)". A writer exception becomes the save message
  and the ini save still counts. `SaveButton.IsEnabled`, the window title's dirty star and the
  unsaved-changes prompt on close include `IsModelDirty` (find where `_session.IsDirty` drives
  them and add the flag; the smoke test's `ConfirmDiscard` hook keeps working).
- UI-R8-H: tests. Self-tests (`Editor\Tests\BuildingEditorTests.cs`, `--self-test`, add exactly
  four checks): `transform.rotate` (a synthetic box: +90° about Y maps corners as in A, four turns
  reproduce the input exactly, normals rotate with the positions, bounds follow), `transform.scale`
  (bounds scale by the factor, normals unchanged, factor 0 and NaN rejected),
  `transform.writer` (the in-tree sample `Editor\Tests\fixtures\samples\python\cube.py.nmf`
  (through `Fixtures.SamplesDirectory`, which skips on a machine without the source tree) and,
  when `Path.Combine(Fixtures.Building, "two_floor_test.nmf")` exists (plain `File.Exists`, not
  the skipping `Fixtures.BuildingFile`, so the sample part always runs), the fixture model: each
  read through `NmfReader`, rotated +90° about Y, written through
  `NmfWriter.Write(SceneModel)` and read back with the rotated bounds and the same mesh names,
  vertex and triangle counts), `transform.ranges` (a synthetic model with a two-range mesh, an
  odd-triangle-count mesh and a `B3DMH` signature: written through `NmfWriter.Write(SceneModel)`
  and read back through `NmfReader` with the same positions, indices, ranges and material
  indices, and a `fromObj` signature; a single-range even-count mesh still writes the bytes the
  `convert.writer` check expects). Smoke tests (add exactly two):
  `ui.mesh.select` (Mesh mode; `SelectMesh(0)` shows the first mesh's name and sizes equal to
  its bounds extents formatted "0.00 m"; the list's selected item is that mesh; a left click
  through the headless window at the projected centre of that mesh's bounds (`Project.ToScreen`
  or the viewport's own projection, after `Host.Viewport.Fit()`) keeps it selected; a click at a
  point projecting to empty ground deselects; leaving Mesh mode deselects) and
  `ui.mesh.transform` (on the smoke test's throwaway copy of the fixture: `RotateModel(Y, 90)`
  gives model bounds whose X extent equals the old Z extent and vice versa; `IsModelDirty` and
  `SaveButton.IsEnabled` are true; `ScaleModel(2)` doubles the extents; `ResetModel` restores
  the loaded bounds and clears the flag; then `RotateModel(Y, 90)` and Save: the NMF on disk reads
  back with the rotated bounds, `<name>.nmf.bak` exists with the original bytes, the flag is
  clear; finally restore the file from the backup so later checks see the original model, or
  order this check last). `TotalChecks` grows by two; the self-test count by four.
- UI-R8-I: `dotnet build` 0 errors and no new warnings, `--self-test` 63/63, `--ui-smoke-test`
  all checks; README gains a "Mesh mode" paragraph (click to select, sizes, rotate / scale about
  the origin, Fit size, Reset, Save writes the NMF with a `.nmf.bak` backup, building.ini
  objects are not moved, every loaded model can be transformed and written back in the `fromObj`
  layout, native-only extras are not carried over) and the conversion paragraph notes that odd
  triangle counts now convert; the report written.

## Contracts
- `Editor\Formats\SceneTransform.cs` as in A (pure: no Avalonia, no UI types);
  `NmfWriter.Write(SceneModel)` as in B (all ranges, odd counts accepted, `fromObj` layout).
- `BuildingScene.WithModel(SceneModel)` as in E; `EditorSession.ReplaceBuilding(LoadedBuilding)`
  as in G; `ToolState.MeshMode` and `ToolState.MeshHighlight` as in C and F.
- `EditorWindow`: `SelectedMesh`, `SelectMesh`, `RotateModel`, `ScaleModel`, `ResetModel`,
  `IsModelDirty` as above. Names kept: `MeshList`, `SidePanel` (the Meshes tab stays index 4)
  and every existing name. New names as in D.
- Sizes are formatted with the invariant culture, two decimals, a space and "m".

## Context to read
- `Editor\Formats\SceneModel.cs` (`SceneMesh`, `SceneModel`), `Editor\Formats\NmfReader.cs`
  (the signature strings, how ranges are read), `Editor\Formats\Convert\NmfWriter.cs`
  (`Write(SceneModel)`: one material per mesh, the vertex and even-triangle limits).
- `Editor\Viewport\Geometry.cs` (`Bounds3`, `Project`), `Editor\Viewport\BuildingScene.cs`
  (`Load`, `LoadModel`, `BuildMesh`, `Pick`), `Editor\Viewport\BuildingViewport.cs` (`Scene`,
  `Picked`, `TryPick`, `Fit`, `PickRay`), `Editor\Viewport\OverlayBatch.cs`,
  `Editor\Viewport\ViewportOverlay.cs` (`SetWorldLabels`).
- `Editor\Ui\ToolState.cs` (`OnPointerPressed`, `Rebuild`, how it sets the overlay batch and the
  world labels), `Editor\Ui\EditorWindow.cs` (`LoadSceneAsync`, `OnPicked`, `SaveBuilding`,
  `OnSessionChanged` and the dirty title / Save button logic, `OnClosing`, `SetMode`, the Meshes
  tab), `Editor\Ui\EditorSession.cs` (`Building`, `Save`, `Changed`),
  `Editor\Ui\EditorControls.cs` (`Card`, `Number`, `Label`, `Field`, `Button`),
  `Editor\Sources\BuildingStore.cs` (`LoadedBuilding`, `Summaries`), `Editor\Sources\AtomicFile.cs`.
- `Editor\Tests\BuildingEditorTests.cs` (how checks are registered and counted; the `nmf.*`
  and `convert.*` checks and their fixture paths), `Editor\Tests\UiSmokeTests.cs`
  (`CheckViewportInput` for headless clicks, `Find<T>`, `ForceLayout`, `TotalChecks`, the
  throwaway fixture copy the smoke test edits).
- `README.md`: the side panel and Meshes tab paragraphs.

## Files and ownership
May change: `Editor\Ui\EditorWindow.cs`, `Editor\Ui\ToolState.cs` (only `MeshMode`,
`MeshHighlight` and their use in the press handler and rebuild), `Editor\Ui\EditorSession.cs`
(only `ReplaceBuilding`), `Editor\Viewport\BuildingScene.cs` (only `WithModel`),
`Editor\Formats\Convert\NmfWriter.cs` (only the sub-group ranges and the odd-count rule),
`Editor\Tests\BuildingEditorTests.cs`, `Editor\Tests\ConvertTests.cs` (only where a check asserts
the old odd-count refusal), `Editor\Tests\UiSmokeTests.cs`, `README.md`.
May create: `Editor\Formats\SceneTransform.cs`, `Editor\Ui\EditorWindow.Mesh.cs`,
`Editor\Ui\ModelEdit.cs`, `docs\agent-work\ui-rounds\UI-R8-report.md`, `test-work\`.
Must not change: everything else, in particular the other `Editor\Viewport\*` files, the other
`Editor\Formats\Convert\*` files, `Editor\Formats\NmfReader.cs`, `Editor\Sources\*`, `Editor\Ui\OverlayTheme.cs`,
`Editor\Ui\ImageButtons.cs`, `Editor\assets\**`, `App\`, both `.csproj` files and both
`packages.lock.json`, `build.ps1`, `status.md`, `docs\` other than your report.
Never: delete anything, add packages, add or edit image files, touch files outside the working
directory, touch `media_soviet` (the smoke test works on its throwaway copy only).

## Implementation freedom
The card's layout, the numeric fields' parsing, how the list items are typed, where the highlight
colour lives and how the edit state is held are yours. Keep every existing public and named
surface listed above.

## Verification (run by the worker; Fable reruns the main command once)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
- `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` -> "Build succeeded", 0 errors, no new warnings.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` -> "63/63 checks, 0 failed, 0 skipped", exit 0.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` -> "<TotalChecks + 2>/<TotalChecks + 2> checks, 0 failed, 0 skipped", exit 0.
Required test cases: the four `transform.*` self-tests and the two `ui.mesh.*` smoke checks as in H.
Allow rules needed: PowerShell(dotnet:*), PowerShell(Get-ChildItem:*), PowerShell(Get-Content:*),
PowerShell(Select-String:*), PowerShell(Test-Path:*), PowerShell(New-Item:*),
PowerShell(Copy-Item:*), PowerShell(Get-Item:*), PowerShell(Measure-Object:*).

## Budget, checkpoint and stop rules
Turn budget 220. Milestones: (1) `SceneTransform` with its four self-tests, build green; (2)
`ToolState.MeshMode`, `SelectMesh`, the Mesh card with the sizes, the list sync; (3) the
highlight; (4) transforms in memory, `WithModel`, Reset, dirty state; (5) Save with the backup,
`ReplaceBuilding`; (6) the two smoke checks; (7) README and the report. Never write more than
about 250 lines of code in one response: write a file in parts (Write, then Edit appends of at
most ~200 lines). Take milestone 1 as a small concrete first step. If a check outside your scope
fails for a reason you cannot fix within the "may change" list, stop and report it with the
failing assertion text. Continue the in-scope test, code and fix loop autonomously. Report
missing contracts, unsafe conflicts, unavailable environment or repeated failures instead of
inventing requirements. No nested agents, no permission changes, no commits, merges or deploys.

## Required return
The report from the role prompt: STATUS, task and workspace, changed paths and behaviour, each
verification command with exit status and result, outstanding risks and decisions for Fable,
resume checkpoint if unfinished. Write it to the report path and repeat it in your reply. Only
Fable accepts.
