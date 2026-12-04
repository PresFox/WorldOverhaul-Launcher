# UI-R16 report: two distinct model cards, an Edit model button, sizes per model, a Total polygons line

STATUS: done, verified. Build 0 errors / 0 warnings, `--self-test` 63/63, `--ui-smoke-test` 38/38
(`TotalChecks` unchanged at 38). Executor: Claude subagent (Opus), 2026-09-24.

**The user's correction of 2026-09-24 ~11:30 was applied** ("NO. Replace model — Edit model — Edit
nodes. 3 different buttons, the edit nodes button only visible when there are more then 1 nodes"). It
replaces the brief's Design 2 entirely: **Edit model is a plain button, not a toggle**. Fable's
toggle version had been written and verified green before the correction arrived; every trace of it
was then removed — no `ModelEditing` / `SetModelEditing`, no checked state, no whole-model highlight,
no exclusivity with Edit nodes, and `UpdateMeshHighlight`, `OnBuildingLoaded` and `LeaveMeshMode` are
back to exactly what UI-R15 left. The button has an empty click handler and no tooltip; no action was
guessed for it. Designs 1, 3 and 4 were unaffected and are as the brief specified.

## Changed paths and what they do now

* `Editor\Ui\EditorWindow.Mesh.cs` — the Meshes panel is now an `Auto,Auto,Auto,*` grid at
  `EditorTheme.CardGap` spacing: the Main model card, the Underground model card, the total line,
  a filler row.
  * **Two distinct blocks (UI-R16-A).** `ModelRow(...)` and its `Row` / `RowBorder` styling are gone;
    both models are now `EditorControls.Card(content, "Main model")` / `Card(content, "Underground
    model")` — the launcher's dark title bar over a cream body on the `CardBorder` — and the returned
    Borders keep the names `MainModelRow` and `UndergroundModelRow`. Each card body is a StackPanel
    (spacing 6): the file name, the node count, the three `InfoCell`s Length / Width / Height, the
    polygon line, then the buttons — `[MainModelAction] [EditModel] [EditNodes]` in the main card,
    `[UndergroundModelAction]` alone in the underground one. The `ModelInfo` card and the
    `ModelLength` / `ModelWidth` / `ModelHeight` / `ModelPolygons` names are removed with no aliases.
  * **Edit model (UI-R16-B, as corrected).** `EditModel` is `EditorControls.Button("Edit model",
    () => { })` — the launcher's standard cream button — between the dark action button and Edit
    nodes. `IsVisible` is true whenever a model is loaded (at least one node) and false otherwise, so
    a single-node model offers Edit model but not Edit nodes. It has no action, no checked state and
    no tooltip.
  * **Edit nodes** is untouched from UI-R15: the choice toggle, visible only above one node, Labels on
    + click-to-select while pressed, off clears the selection, `LeaveMeshMode()` and `OnBuildingLoaded`
    turn it off.
  * **Sizes per model (UI-R16-C).** New `internal readonly record struct ModelStats(int Nodes, float
    Length, float Width, float Height, int Polygons)` with `static ModelStats From(SceneModel)`
    (Meshes.Count, `Bounds.Extent` Z / X / Y, the sum of `TriangleCount`). The main card's values come
    from `_modelEdit.Current` as before (a rotation still swaps Length and Width); the underground
    card's come from the declared NMF. Shared helpers `ShowStats(...)` and `ShowPolygons(...)` write
    one card's four readouts, so both cards format identically and both turn `DangerText` + SemiBold
    with the "above 15,000 polygons" tooltip over the threshold.
  * **Total polygons (UI-R16-D).** `TotalPolygons`, a left-aligned `TextBlock`, FontSize 11,
    `EditorTheme.TextMuted`, text `Total polygons: 360` (`#,0`, invariant): the main model's count plus
    the underground model's where its stats are known, empty when no model is loaded at all, and red +
    semibold with the same tooltip above 15 000. `RefreshMeshCard` ends in `RefreshUndergroundRow`,
    which ends in `RefreshTotalPolygons`, so every path that refreshes a card refreshes the total.
  * `ModelInfoFormat` gained `Count(int)` and `Total(int)`; `Polygons` / `Nodes` / `Size` / `IsHeavy` /
    `HeavyPolygons` are unchanged. Everything else kept its name and behaviour: `SelectMesh` /
    `SelectedMesh` / `SelectPickedMesh` / `NodeEditing` / `SetNodeEditing` / `RotateModel` /
    `ScaleModel` / `ResetModel` / `IsModelDirty` / `ApplyModel` / `UpdateMeshHighlight` /
    `RefreshMeshCard` / `SetImportEnabled` (the "read-only building" tooltip).
* `Editor\Ui\EditorWindow.Underground.cs` — `_undergroundNodeCount` (an `int?`) became
  `_undergroundStats` (a `ModelStats?`), `SetUndergroundModel` takes the stats, and `DeclaredNodeCount`
  became `DeclaredModelStats` (same `NmfReader.Read(PathGuard.Within(...))`, same catch list, same log
  line with "card" for "row"). `LoadUndergroundAsync` builds the stats from the model the view accepted
  and falls back to the declared file when the view refused it — the numbers are the same either way,
  so a model the underground *view* rejects still reports its nodes, sizes and polygons while the
  status bar keeps the view's error. Four doc comments now say "card" instead of "row".
* `Editor\Tests\UiSmokeTests.cs` — `TotalChecks` stays 38; no check was added or removed (UI-R16-E).
  * `ui.mesh.select` reads `MainModelLength` / `MainModelWidth` / `MainModelHeight` (44.80 / 36.00 /
    5.00 m, still asserted equal to the Z / X / Y extents), `MainModelPolygons` ("360 polygons" in the
    `Text` brush) and `TotalPolygons` ("Total polygons: 360" in `TextMuted`); for Edit model it asserts
    only that it is visible, that its content is "Edit model", that its `Parent` is a `StackPanel` and
    that `MainModelAction` and `EditNodes` share that same parent — the three buttons are one row. The
    Edit nodes flow, the click-to-select path and the leaving-Mesh-mode assertions are exactly as
    UI-R15 left them.
  * `ui.mesh.transform` watches `MainModelLength` / `MainModelWidth` / `MainModelHeight`.
  * `ui.import.obj` reads `MainModelPolygons` "2 polygons", `TotalPolygons` "Total polygons: 2",
    `EditModel` visible and `EditNodes` hidden for the one-node quad.
  * `ui.spatial.underground` asserts `UndergroundModelLength` and `UndergroundModelPolygons` are ""
    after the missing-file declaration, and after the import of the fixture copy (the existing
    `WaitUntil` on "4 nodes") `UndergroundModelLength` "44.80 m", `UndergroundModelWidth` "36.00 m",
    `UndergroundModelHeight` "5.00 m", `UndergroundModelPolygons` "360 polygons" and `TotalPolygons`
    "Total polygons: 720".
  * `ui.layout`'s `CheckNamedBounds` names `MainModelRow`, `UndergroundModelRow`, `TotalPolygons`.
  * `ui.open`, `ui.open.native` and `ui.screenshot` are unchanged apart from "row" → "card" wording;
    `ui.screenshot` still writes `building-editor-mesh.png` with node editing on and node 0 selected.
* `README.md` (UI-R16-F) — the Mesh mode section rewritten: two titled cards, per-card Length / Width /
  Height and polygon count with the 15 000 warning, the Total polygons line, and the corrected button
  row (three buttons; Edit model appears once a model is loaded and has no action yet; Edit nodes only
  above one node, with its labels-on + click-to-select behaviour unchanged). The side-panel sentence
  and the underground-declaration paragraph follow the new names.
* `docs\agent-work\ui-rounds\UI-R16-report.md` — this report.

Nothing else was touched: `EditorControls.cs`, `EditorTheme.cs`, `ToolState.cs`, `ModelEdit.cs`,
`EditorWindow.cs`, the formats, the store, `OverlayTheme.cs`, `ImageButtons.cs`, the assets, the
csproj, `src\GuiInjector`, the game, the launcher, `build.ps1`, `tools\`, `media_soviet`,
`WorldOverhaul\assets`, `WorldOverhaul\bin`, `WorldOverhaul\include` and `WorldOverhaul\*.exe` are
unchanged. No Git command was run, no package added, no file deleted, and the editor exe, the game and
the launcher were never started. Every colour comes from `EditorTheme` / `EditorControls`; there is no
literal colour in the diff. The smoke test still runs on its throwaway copy of the fixture.

## Verification (from the working directory, PowerShell 7)

Run once after all the code was written, then once more after the correction was applied. Both rounds
were green on the first try; the numbers below are the final tree's.

| Command | Exit | Result |
| --- | --- | --- |
| `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` | 0 | Build succeeded, **0 Warning(s), 0 Error(s)** |
| `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` | 0 | **63/63 checks, 0 failed, 0 skipped** (the known `plaza.obj: FAIL` line sits inside a passing check) |
| `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` | 0 | **38/38 checks, 0 failed, 0 skipped**, `TotalChecks` still 38 |

## What `test-work\ui-smoke\building-editor-mesh.png` shows

1500×950, Mesh mode, node editing on, node 0 selected. The side panel is now two unmistakably separate
blocks, each with the launcher's dark title bar over a cream body:

* **Main model** — `two_floor_test.nmf` (13 SemiBold), "4 nodes", the size row **Length 44.80 m ·
  Width 36.00 m · Height 5.00 m** under its three muted captions, "360 polygons", then the three
  buttons in the user's order: **Replace model…** (dark), **Edit model** (the standard cream button
  with its own border) and **Edit nodes** (the choice toggle, dark here because the screenshot turns
  node editing on). The three read as three different buttons and fit the 420 px panel with room to
  spare.
* **Underground model** — "no model" in muted text, an empty node line, the three captions with empty
  values and an empty polygon line, then **Import model…**.
* **Total polygons: 360** in small muted text under the second card, left-aligned.

The view carries the four node labels (`upper_slab`, `structure`, `ground_slab`, `ramp_deck`) that Edit
nodes switched on, the Mesh button in the dock is lit, and the Problems dock underneath is unchanged.
No clipping, no overflow, no invented colour. `building-editor.png`, `building-editor-1100x700.png`,
`spatial-after-place.png` and `spatial-after-copy.png` are as UI-R15 left them.

## Risks for Fable

1. **Edit model does nothing when clicked.** That is the correction's explicit instruction, but the
   button is fully enabled and gives no feedback, so the user will press it and see nothing happen. If
   that is not wanted before its action exists, the cheapest holding pattern is to disable it with a
   tooltip — one line in `BuildMeshesTab`. Its visibility rule (any loaded model) is already in place
   and tested.
2. **The empty Underground model card is tall.** It reserves the node line, the three size values and
   the polygon line even while nothing is declared, so a building with no underground model shows a
   card nearly as tall as the main one with four blank lines in it (visible in the screenshot). It is
   the price of both cards having one layout; collapsing the empty rows is a few lines in
   `RefreshUndergroundRow` if the user calls it out.
3. **The total counts the declared underground model even when the view refuses it.** The underground
   stats come from the declared NMF (UI-R15's deliberate choice, carried over), so a model whose
   coordinates are not underground still adds its polygons to **Total polygons** while the status bar
   reports the load error. That is what makes "Total polygons: 720" possible with the fixture's own
   above-ground NMF in `ui.spatial.underground`.
4. **The transform API is still UI-less.** `RotateModel` / `ScaleModel` / `ResetModel`, `ModelEdit` and
   the `<name>.nmf.bak` write-back in `SaveBuilding` still work and are checked by `ui.mesh.transform`,
   but nothing in the window can make the model dirty, so that save path stays unreachable from the UI.
   If **Edit model** is where the user means the transforms to live, that is the round to bring them
   back.
5. **`RefreshMeshCard` still carries its old name** although there is no "Mesh card" left (renaming it
   would have meant touching `EditorWindow.cs`, which this round's ownership limits to missing hooks).
   Same for `RefreshUndergroundRow`, which now refreshes a card.
6. **Pre-existing, unchanged:** `_undergroundNmf` / `_undergroundMtl` are still not cleared by a reload,
   so a different building declaring the same relative paths keeps the previous read — and therefore the
   previous sizes, polygons and total — until the declaration changes.
