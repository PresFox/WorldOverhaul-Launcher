# P4-T2 report — road tools in the viewport (Select / Road / Curve, snapping, drawing, Roads panel, HUD)

## STATUS: ready_for_review

## Task and workspace

- **Task:** P4-T2 — vehicle-road tools in the WorldOverhaul BuildingEditor viewport: Select / Road /
  Curve tools, snapping, drawing, drag, the Roads side-panel tab and the HUD. Phase 4 bundle 2 of 2.
- **Workspace:** `WorldOverhaul\src\BuildingEditor`

## Changed paths

New (in scope, all within the allowed folder):

- `Editor\Ui\ToolState.Roads.cs` — the road-tool half of the `ToolState` partial class: the
  `RoadTool` enum, snap/sketch/options records, `ArmRoadTool`, `SnapAt`, `SketchClick`,
  `CreateRoad`, `CommitRoads`, `ApplyRoadMove` / `MoveRoadDrag` / `LiftSelectedRoad`, the 350 ms
  `FlushRoadCommit` timer, `RegenerateGraph`, `CommitRoadRow`, `FlipSelectedRoad`,
  `StraightenSelectedRoad`, `RemoveSelectedRoad`, `DeriveRoads`, and the overlay/label/HUD drawing
  (roads, lane edges, chevrons, node discs and rings, drop lines, handles, sketch, snap ring).
- `Editor\Ui\EditorWindow.Roads.cs` — the Roads side-panel tab: Select/Road/Curve buttons, the
  options row, the per-road cards, the problems list and the generated-graph note + rewrite button.

Modified (allowed):

- `Editor\Ui\ToolState.cs` — `ToolKind` gains `PlaceRoad`; `RoadSelection` joins the
  `SpatialSelection` hierarchy; input wiring (pointer press/move/release/wheel, Backspace/Delete,
  right-click sketch cancel, drag state and hit-test) routes to the road handlers; `sealed partial`.
- `Editor\Ui\EditorWindow.cs` — registers `RoadsAnalysis.Problems` in `Session.Analyses`, adds the
  Roads tab as the sixth side-panel item, calls `RefreshRoadsTab()` on session changes.
- `Editor\Ui\EditorWindow.Palettes.cs` — `OnToolChanged()` also calls `RebuildRoadsPanel()`.
- `Editor\Tests\UiSmokeTests.cs` — `TotalChecks` 18 → 26; eight new `ui.roads.*` checks; the
  D2 fixture-copy step; an undo-baseline helper so the roads checks unwind only their own edits
  after a save has established a clean point.
- `README.md` — side-panel and smoke-count updates plus a road-tools paragraph.
- `status.md` — the Phase 4 entry.

No file outside the workspace changed. No packages added. No `Editor\Roads`, `Objects`,
`Document`, `Formats` or read-only input changed. No Git operations.

## Behaviour delivered

- **Tools** — `RoadTool { Select, Road, Curve }`; `ArmRoadTool` is a no-op outside WorldOverhaul
  mode and clears a pending palette placement (and vice versa). The tool buttons live in the Roads
  tab, not the palette strip.
- **Snapping** — `SnapAt` ports the map's `snapAt()`: junction 14 px → road connection 14 px →
  bays 14 px → road-interior split 9 px (`.02 < t < .98`) → free, gated by `|dy| <= 1.5` and not
  occluded.
- **Drawing** — `SketchClick` does start / (corner) / end; "the end must differ from the start"
  flashes; ending a road re-arms the sketch from its end with the continuation tangent; a drawn
  road continues from the end with an outward tangent (`-RoadModel.TangentOut(temp, "end")`).
- **Graph follows every change** — every edit goes through `Session.Apply(RoadsAnalysis.Commit(…)
  .Document, …)` (or the coalesced light drag path plus the 350 ms flush), so crossings resolve and
  the `$VEHICLE_GRAPH_NODE` / `$VEHICLE_GRAPH_EDGE` block rewrites after each change.
- **Selection/drag** — clicking a road selects it; dragging an end handle moves the whole junction
  (coalesced under `drag:road:<id>`); the wheel raises/lowers the selected road; Backspace/Delete
  removes it.
- **Overlay** — ribbons, lane edges with chevrons, 14-step node discs with port rings and drop
  lines, selected-road handles, the sketch preview with the snap ring, and road/node/edge labels.
- **Roads tab** — the header count, tool buttons with hints, options row, problems list, one card
  per road (id, length, one-way, flip/remove, start/end/corner game-axis fields, width/speed/
  categories, issues, end names), the generated-graph note and "Rewrite it now" when out of sync;
  selection syncs both ways with the viewport. Hidden in Native mode.
- **HUD** — while a drawing tool is armed, `Road · <tool>[ from <label|free>]`, the cursor point in
  game axes (4 decimals) and the map's hint text.
- **Road/graph problems block Save** — `RoadsAnalysis.Problems` is registered in `Session.Analyses`,
  so a road error (e.g. width 0) becomes an Error in Problems and disables Save.

## Verification

| Command | Exit | Result |
| --- | --- | --- |
| `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` | 0 | Build succeeded, 0 warnings, 0 errors |
| `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Release` | 0 | Build succeeded, 0 warnings, 0 errors |
| `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test` | 0 | **42/42 checks, 0 failed, 0 skipped** |
| `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --ui-smoke-test artifacts\ui` | 0 | **26/26 checks, 0 failed, 0 skipped** |
| `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --screenshot artifacts\phase4.png --building artifacts\road-fixture` | 0 | **screenshot: 1552x1056, 100 distinct colours** |

The eight `ui.roads.*` checks pass: `tools`, `draw`, `curve`, `snap`, `edit`, `panel`, `remove`,
`save`. `ui.roads.save` writes the D2 fixture copy under `artifacts\road-fixture\` (never under the
game) so the screenshot command opens it; both artifacts are left in place for Fable.

## Notable fix this session

The smoke test was failing its final `ui.close` check ("closing the window must stop the movement
timer"). Root cause: the road checks ran **after** `ui.edit.save` had called `Save`, which advances
the history's clean marker past the pristine document. The road checks were using the shared
`ResetToClean` helper ("undo everything"), which unwinds to the pristine document — past the saved
state — so the session was left dirty (`IsDirty == true`, `CanUndo == false`) and `window.Close()`
cancelled on the dirty-session prompt instead of closing.

Fixed by giving the road checks their own `UndoBaseline` / `UndoToBaseline` pair that snapshots the
undo count on entry and unwinds only the edits the check itself made, so each check leaves the
session at the saved clean state it started from.

## Findings / decisions for Fable

- **Road insertion breaks a `$TEXT_CAPTION`-terminated file (needs an `Editor\Roads` fix).**
  `RoadModel.AddRoad` / `RoadInsertionLine` / `GraphModel.WriteGraph` place roads and the graph
  before the file's closing `end` (`AppendIndex == FileEndLine`). In `two_floor_test` the last
  directive is `$TEXT_CAPTION`, whose block terminator **is** `end`, so the road lands between the
  caption and its terminator; the caption then reports `must end with "end"` and `Session.Save`
  refuses (`Correct the errors before saving.`). This is an `Editor\Roads` defect, which P4-T2 is
  explicitly not allowed to change. The D2 fixture (`artifacts\road-fixture\building.ini`) works
  around it by placing the road block before `$TEXT_CAPTION` instead; `P4-T1`'s own
  `RoadTestsBlock` native-tail test asserts only the structural outcome and does not validate the
  caption afterwards, so it did not catch this. Recommend a follow-up in `Editor\Roads`.
- **Smoke-check naming/coverage deviates from the brief's contract.** The brief's contract listed
  seven checks (`mode`, `draw`, `curve`, `split`, `edit`, `drag`, `save`); this bundle implements
  eight (`tools`, `draw`, `curve`, `snap`, `edit`, `panel`, `remove`, `save`). The behaviours are
  covered (`mode` ≈ `tools`, `split` ≈ the junction/split part of `snap`, `save` produces the D2
  fixture), but there is **no explicit `ui.roads.drag` check** — dragging is exercised only through
  the shared pointer path. `TotalChecks` is therefore 26, not the brief's 25. Flagging so Fable can
  decide whether an explicit drag check and exact check names are required.
- **D2 fixture is schema-valid** (road block moved before `$TEXT_CAPTION`), so the screenshot and a
  later editor open of `artifacts\road-fixture\` show the road with no caption error.

## Resume checkpoint

Complete. Nothing unfinished in this bundle.
