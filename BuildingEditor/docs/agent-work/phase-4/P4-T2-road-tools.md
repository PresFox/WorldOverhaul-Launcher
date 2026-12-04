# P4-T2: road tools in the viewport (Select / Road / Curve, snapping, drawing, Roads panel, HUD)

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 300)
Phase: 4 (WorldOverhaul roads), bundle 2 of 2
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
Read-only inputs (never edit anything there):
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\tools\nmf_viewer  (routing_graph.js 638-1389 is the behaviour oracle)
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\GuiInjector
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\workshop_wip\9000000042
Baseline: phases 1 to 3 and P4-T1 are accepted. Read docs\agent-work\CHECKPOINT.md,
  docs\agent-work\phase-4\web-tool-roads-map.md sections 5 and 7, P4-T1-report.md, then the code:
  Editor\Roads\*.cs, Editor\Ui\ToolState.cs, EditorWindow*.cs, EditorSession.cs,
  Editor\Viewport\OverlayBatch.cs and BuildingViewport*.cs, Editor\Tests\UiSmokeTests.cs. No Git.
Dependencies: P4-T1 (done), P3-T2 (done).
Report path: docs\agent-work\phase-4\P4-T2-report.md (write it, and also return it as your reply).

## Goal and non-goals
Goal: in WorldOverhaul mode the user draws roads with the Road and Curve tools, selects and
drags them with Select, sees lanes, nodes and handles drawn from the generated graph, edits road
rows in a Roads tab, and the graph block in the file follows every change; road and graph
problems show in Problems and block Save. In Native mode the feature is hidden. Non-goals: any
change to Editor\Roads rules (report a needed fix), other buildings (phase 5).

## Done when
- D1 builds; `--self-test` green; `--ui-smoke-test` green with `ui.roads.*` below.
- D2 `--screenshot` on a copy of the fixture that holds one road from its road connection to a
  dead end shows the road ribbon, the two lanes with chevrons, the port discs and the U-turn.
  The smoke test's temp game root is deleted when the test ends, so check 7 also copies every
  file of the saved building folder into `artifacts\road-fixture\` (under the workspace, never
  under the game); D2 is then
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --screenshot artifacts\phase4.png --building artifacts\road-fixture`
  (that folder is read-only for the store, which the screenshot does not mind). Report the
  printed size and colour count and leave both artifacts in place for Fable.

## Amendments after P3-T2 (delivered 2026-09-23; read before the contracts)
- `Editor\Ui\ToolState.cs` is `public sealed class ToolState : IViewportInputHandler`, not
  partial: add the `partial` modifier there and put the road code in `ToolState.Roads.cs`.
  `ToolKind` is `{ Select, PlaceConnection, PlaceAssembly, PlaceMarker }` (gains `PlaceRoad`);
  `SpatialSelection` is `abstract record SpatialSelection(int DirectiveLine)`, so
  `RoadSelection(int RoadId, string? Handle)` passes the road's directive line to the base.
  `ArmConnection/ArmAssembly/ArmMarker/Disarm` reset the tool; arming a road tool must clear a
  pending palette placement and vice versa, and `Refresh()` (runs on every session change)
  re-derives the road list and the generated graph beside the markers.
- The palette strip (`EditorWindow.Palettes.cs`) is a `ToolsRow` WrapPanel over a `PaletteTabs`
  TabControl (Connections / Bays & strips / Markers). The road tool buttons do not go there:
  they live in the Roads tab of the side panel as specified below. The side panel `SidePanel`
  has five TabItems with `FontSize = 14`; the Roads tab is added as the sixth in WorldOverhaul
  mode and removed in Native mode (the mode radio buttons are `NativeMode` / `WorldMode`,
  `EditorSession.Mode` recomputes problems when set). All six headers must stay on one row at
  the 420 px panel width: `ui.layout` must keep passing (drop every TabItem to `FontSize = 13`
  if six headers at 14 do not fit).
- `Session.Analyses` holds `Func<BuildingDocument, IReadOnlyList<Problem>>`: register
  `document => RoadsAnalysis.Problems(document, session.Mode)` once per load (next to the
  `ConnectionModel.Problems` registration in `EditorWindow.LoadSceneAsync`), so the mode
  switch alone re-evaluates it.
- Overlay primitives (`Editor\Viewport\OverlayBatch.cs`): `OverlayQuad` (untextured with
  `Outline = true` for ribbons and lane edges), `OverlayTriangle` (build the 14-step node discs
  and the chevrons from triangles), `OverlayLine`, `OverlayHandle` with shapes Square / Diamond /
  TurnPoint (handles skip the depth test). Add a new primitive only when one is truly missing and
  name it in the report. Labels go through `ViewportOverlay.SetWorldLabels` as ToolState does.
- Headless smoke tests never see a `DispatcherTimer` tick. Expose `ToolState.FlushRoadCommit()`
  (stop the 350 ms timer and run the commit once) and call it in the checks, mirroring
  `EditorWindow.FlushTextDebounce`; one timer instance with one stopping `Tick` handler (the
  phase 2 lesson). The existing checks use `ResetToClean(window)` (undo everything) at their
  start and end, `viewport.CutHeight = float.NegativeInfinity` while clicking so surface points
  land on the ground plane, and `Viewport.ToScreen` for pointer positions; follow those idioms.
  `TotalChecks` becomes 25 and the README's count follows.
- Deletion is blocked in your sandbox: never delete `artifacts\`; leave it for Fable.

## Contracts

### ToolState additions (Editor\Ui\ToolState.Roads.cs, partial class)
    public enum RoadTool { Select, Road, Curve }     // ToolKind gains PlaceRoad; RoadTool says which
    public RoadTool RoadToolKind { get; }  public VehicleRoad? SelectedRoad { get; }   // a RoadSelection(int RoadId, string? Handle) joins the SpatialSelection hierarchy
    public Graph? GeneratedGraph { get; }  public IReadOnlyList<GraphProblem> RoadProblems { get; }
    public RoadSketch? Sketch { get; }     // {Start: SnapResult, Corner: Vector3?}
    public SnapResult? Snap { get; }       // the current snap under the cursor
    public RoadOptions Options { get; }    // OneWay, Width?, Speed?, Categories (the panel's options row)
    public void ArmRoadTool(RoadTool tool);   // Select returns to the ordinary select tool
    public SnapResult? SnapAt(Point logical, SnapOptions options);   // the port of snapAt(): junction 14 px -> road connection 14 px -> bays 14 px -> road interior 9 px (split when .02 < t < .98) -> free; reachability gate |dy| <= 1.5 and not occluded
    public void SketchClick(Point logical);   // sketchClick(): start, (corner), end; "The end must differ from the start" flash
    public void FlipSelectedRoad(); public void StraightenSelectedRoad(); public void RemoveSelectedRoad(); public void RegenerateGraph();
    public void CommitRoadRow(int roadId, RoadRowEdit edit);   // the panel's commitRow(): a typed start/end moves the whole junction with the bindings cleared, corner rewrites the control line, others go through UpdateRoad
Edits go through `Session.Apply(RoadsAnalysis.Commit(mutated).Document, label, coalesceKey)`;
drags and the wheel use the light path (moved(): the road line rewritten in place, coalesced
under "drag:road:<id>") and a 350 ms `DispatcherTimer` flush that runs Commit (resolve crossings +
rewrite the graph) once the gesture rests. `RoadsAnalysis.Problems` is registered in
`Session.Analyses` (WorldOverhaul mode only). Escape/Backspace/Delete/right click/wheel exactly as
the map's section 7; the road tools are blocked while a connection, assembly or marker placement
owns the pointer. Ending a road re-arms the sketch from its end with the continuation tangent.

### Drawing (OverlayBatch content from ToolState.Refresh)
Roads: `ribbon` quads (width, LIFT .05) in ROAD / ROAD_SELECTED / ROAD_INVALID with ROAD_EDGE
outlines; lane edges as 1 m ribbons in LANE / LANE_INVALID with chevrons (spacing 7, size
max(.35, min(1, width*.3))); nodes as 14-step discs with ROLE_COLORS and NODE_RADIUS, bound nodes
with a ring x1.6 alpha .9, non-LANE raised nodes with a drop line; handles of the selected road
(squares size max(.25, min(1.4, distance*.012)) at the ends, a diamond x1.3 for the control point
plus GUIDE lines) drawn as OverlayHandles (no depth test); the sketch as PREVIEW / PREVIEW_FILL
with the SNAP ring (radius 1.1 at y + LIFT*3). Draw order: roads, lane edges, nodes, handles,
sketch. Labels: road `R<id> · <len> m[ · rise ±x m][ · one-way][ · curve]` at the polyline
midpoint (lift .3), node labels for bound or invalid nodes (`Entry 1`, `N7`), edge labels only
on error (`E3`); off-screen culling 80/40 px.

### Roads tab (Editor\Ui\EditorWindow.Roads.cs), visible in WorldOverhaul mode only
Tool buttons Select / Road / Curve (Names "RoadToolSelect", "RoadToolRoad", "RoadToolCurve") with
the three hint texts as tooltips; header line `${n} road(s) · ${n} node(s) · ${n} lane(s)[ · n
error(s)][ · n warning(s)]`; options row for the drawing tools (one-way CheckBox, Width
watermark 7, Speed watermark none, Lift showing the elevation, Categories watermark all);
problems list (buttons `R1 · message`, `N3 (road 1) · message`, `Graph · message`; click selects
the road); one card per road: id, `${len} m[ · curve] · ${lanes} lane(s)` or "incomplete",
one-way CheckBox, flip button, remove button, start/end/corner X/Y/Z fields in game axes (file x,
z, y), a straighten button on the corner row, width/speed/categories fields, the row's issues in
red, `endName` texts ("connection 1", "junction · 3 roads", "dead end"); the generated-graph
note and a "Rewrite it now" button when out of sync; empty state "No roads yet. Start one at a
road connection with the Road or Curve tool." Selection syncs both ways with the viewport.

### HUD
While a drawing tool is armed: title `Road · ${tool}[ from ${start label|a free point}]`, the
cursor point in game axes (4 decimals), and the hint of the map's `hudHint` (flash 2200 ms).

### Smoke checks (Tests\UiSmokeTests.cs, `ui.roads.*`; drive ToolState with synthetic events)
1. ui.roads.mode: in Native mode the Roads tab is absent and ArmRoadTool is a no-op; switching
   the radio to WorldOverhaul shows it.
2. ui.roads.draw: ArmRoadTool(Road); SnapAt over the projected road connection front returns
   kind "junction"/"road connection" with label "road connection 0" (the fixture's only
   connection is the road; check the index the context gives); two SketchClicks (connection,
   then a free point 20 m inside) -> one `$VEHICLE_ROAD 1` with `start ... CONNECTION 0`, a graph
   block below it (comment once, 4 nodes, 3 edges), Problems has no Error; the sketch is re-armed
   from the end.
3. ui.roads.curve: ArmRoadTool(Curve), three clicks -> a road with a `curve` line; the corner
   lies on the start tangent when the start was a connection.
4. ui.roads.split: a second road drawn across the first at one level -> after Commit 4 roads
   share the crossing junction key; the graph has JUNCTION nodes.
5. ui.roads.edit: CommitRoadRow width 8 -> the width line only changes and the lanes carry 4;
   Flip swaps start and end; Remove deletes the road and the block disappears when no road
   remains; Undo restores both.
6. ui.roads.drag: a synthetic drag of the selected road's end handle by +3 m moves every road
   end at that junction, is one undo step, and after the flush the graph is in sync.
7. ui.roads.save: on a temp copy, draw one road, Save; the file gains the road and the block
   below it and keeps `end` last; write that copy's path in the report for D2.

## Context to read
web-tool-roads-map.md sections 5, 7 and 8; routing_graph.js 638-1389; Editor\Roads\*.cs (the API);
Editor\Ui\ToolState.cs and EditorWindow.Palettes.cs / Inspector.cs (phase 3 idioms);
Editor\Viewport\OverlayBatch.cs; GuiInjector\RoadLayoutEditor.cs (field helpers).

## Files and ownership
May create/change: Editor\Ui\ToolState.Roads.cs, EditorWindow.Roads.cs, small additions to
ToolState.cs / EditorWindow.cs / ViewportOverlay.cs, Editor\Tests\UiSmokeTests.cs (+ files),
README.md, status.md (phase 4 entry). Must not change: Editor\Roads, Objects, Document, Formats,
the read-only inputs. Viewport changes only when a drawing primitive is missing (name it).

## Verification
- both builds; `--self-test` green; `--ui-smoke-test artifacts\ui` green (leave artifacts\ui in place)
- `--screenshot artifacts\phase4.png --building artifacts\road-fixture` (the copy check 7 writes); report size and colours; leave it in place
- no interactive windowed runs

## Budget and stop rules
Up to 300 turns. Never emit more than about 250 lines of code in one response (the 32,000
output-token cap discards the whole response): Write a file's first part, then append the rest
with Edit calls of at most ~200 lines each. Milestones: tool state + snap + sketch + commit;
drawing + labels + HUD; Roads tab; drag/wheel/flush; smoke checks and docs. Stop at a milestone
boundary when the budget runs low.

## Required return
STATUS; changed paths; commands with exit status and salient output; decisions for Fable; resume checkpoint if unfinished.
