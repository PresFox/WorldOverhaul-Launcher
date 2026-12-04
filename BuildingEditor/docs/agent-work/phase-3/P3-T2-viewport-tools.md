# P3-T2: spatial objects in the viewport (overlay layers, tool state, palettes, Inspector, underground)

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 300)
Phase: 3 (spatial objects), bundle 2 of 2
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
Read-only inputs (never edit anything there):
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\tools\nmf_viewer  (markers.js second half and app.js drawing/input are the behaviour oracles; icons live in tools\nmf_viewer\icons)
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\GuiInjector
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\workshop_wip\9000000042
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\paths  (station.dds, parking.dds, stationairplane.dds, stationheliport.dds: the game's bay markings)
Baseline: phases 1, 2 and P3-T1 are accepted. Read docs\agent-work\CHECKPOINT.md,
  docs\agent-work\phase-3\web-tool-spatial-map.md (sections 2, 4, 5 are the rules you implement),
  docs\agent-work\phase-3\P3-T1-report.md, then the code: Editor\Objects\*.cs (the pure API),
  Editor\Viewport\*.cs (BuildingViewport + .Render.cs, ViewportOverlay, GlBindings, Shaders,
  BuildingScene, Geometry), Editor\Ui\*.cs (EditorWindow partials, EditorSession, EditorControls),
  Editor\Formats\DdsImage.cs, Editor\Tests\UiSmokeTests.cs, App\Program.cs, App\ScreenshotMode.cs. No Git.
Dependencies: P3-T1 (done), P2-T2 (done).
Report path: docs\agent-work\phase-3\P3-T2-report.md (write it, and also return it as your reply).

## Goal and non-goals
Goal: the objects of P3-T1 are drawn in the viewport (decals, marker shapes, handles, labels),
selectable, placeable from palettes, draggable, liftable, copyable and deletable with undo, and
the Inspector edits them in game axes; connection spacing and crossing errors block Save; an
underground model can be declared, imported and viewed. Non-goals: roads (phase 4), other
buildings (phase 5), any change to the pure rules of P3-T1 (report a needed fix instead).

## Done when
- D1 builds; `--self-test` green; `--ui-smoke-test` green with the `ui.spatial.*` checks below.
- D2 `--screenshot` of the fixture shows the road connection decal (icon on the ground at the
  model edge), the dead square and the caption polyline; Fable inspects the PNG.
- D3 Fable's check (you do not run the window): the smoke PNGs and the screenshot are
  inspected, and the scripted sequence of check 2 (place a bay with two clicks, copy it right,
  drag one handle, lift with the wheel, delete, undo everything) and check 5 (save; the file
  diff shows only the touched lines) stand in for a mouse session. Make the smoke checks
  produce `artifacts\ui\spatial-after-place.png` and `spatial-after-copy.png` captures of the
  window so the shapes can be seen (headless has no GL: the captures show the labels, HUD,
  palettes and Inspector, not the decals; say so in the report).

## Contracts

### Viewport overlay layers (Editor\Viewport\OverlayBatch.cs, BuildingViewport additions)
    public sealed record OverlayQuad(Vector3[] Corners, Vector4 Color, OverlayTexture? Texture = null, Vector4? Tint = null, bool UvRotated = false, bool Outline = false);
    public sealed record OverlayTriangle(Vector3 A, Vector3 B, Vector3 C, Vector4 Color);
    public sealed record OverlayLine(Vector3 A, Vector3 B, Vector4 Color);
    public enum HandleShape { Square, Diamond, TurnPoint }   // TurnPoint = orange diamond size*1.3 inside a 16-segment ring radius size*1.9
    public sealed record OverlayHandle(Vector3 Point, float Size, Vector4 Color, HandleShape Shape);
    public sealed class OverlayBatch { public List<OverlayQuad> Ground = []; public List<OverlayQuad> Quads = []; public List<OverlayTriangle> Tris = []; public List<OverlayLine> Lines = []; public List<OverlayHandle> Handles = []; }
    public sealed class OverlayTexture { public static OverlayTexture FromImage(RgbaImage image, string name); public string Name; public RgbaImage Image; }   // GL handle created lazily on the GL thread, cached per viewport by reference, freed on deinit/loss
    // BuildingViewport:
    public OverlayBatch? Overlay { get; set; }            // set on the UI thread; drawn on the next frame; the batch is immutable once set (replace, do not mutate)
    public BuildingScene? UndergroundScene { get; set; }  // drawn instead of Scene while ShowUnderground, with its own bounds for Fit
    public bool ShowUnderground { get; set; }
    public IViewportInputHandler? InputHandler { get; set; }   // consulted before the camera logic; true = consumed
    public Ray PickRay(Point logical);  public Vector3? PlanePoint(Point logical, float height);  public Vector3? SurfacePoint(Point logical, float lift);   // mesh hit (respecting CutHeight) else ground plane, + lift
    public bool Occluded(Point logical, Vector3 world);   // a mesh hit nearer than the point by more than .05
    public Vector2? ToScreen(Vector3 world);              // logical pixels, null behind the camera
    public IReadOnlyList<Vector3> SceneBoundsCorners ...   // or expose Scene.Bounds; whatever ToolState needs
Draw order per frame: grid, Ground quads (assemblies: depth test on, blend, polygon offset -1,-1),
meshes (main or underground), Quads (decals and marker bodies: blend, polygon offset -1,-1;
textured quads sample the texture with alpha < .08 discarded and the tint rule of the map's
section 5; `Outline` quads also draw their 4 edges with alpha + .45), Tris, Lines (line width 2,
uCutHeight not applied to overlay geometry), Handles (depth test off). Every state is restored at
frame end as today. Add a `decal` program (textured quad with tint, discard, invalid/selected
mixes) to Shaders.cs; reuse the line program for flat quads and lines. Buffers are rebuilt per
frame from the batch with GL_DYNAMIC_DRAW (small data; simplicity first) and deleted at frame end
or reused. All of this is inside the three GL hooks with the existing try/catch.

    public interface IViewportInputHandler
    {
        bool OnPointerPressed(ViewportPointerEvent e);  bool OnPointerMoved(ViewportPointerEvent e);  bool OnPointerReleased(ViewportPointerEvent e);
        bool OnWheel(ViewportPointerEvent e, float delta);  bool OnKeyDown(Key key, KeyModifiers modifiers);
    }
    public readonly record struct ViewportPointerEvent(Point Position, MouseButton Button, KeyModifiers Modifiers, int ClickCount);   // own record so tests can construct it
The viewport calls the handler first for left-button presses/moves/releases, the wheel and keys;
middle/right orbit and pan stay in the viewport unless the handler consumes the press (right
click during placement cancels: the handler consumes it). A consumed press means the viewport
does not start its own drag/pick for that gesture.

### Tool state (Editor\Ui\ToolState.cs; the one placement/selection/drag state)
    public enum ToolKind { Select, PlaceConnection, PlaceAssembly, PlaceMarker }
    public abstract record SpatialSelection(int DirectiveLine);  sealed records MarkerSelection(Marker Marker, int? Handle), ConnectionSelection(Connection Connection), AssemblySelection(Assembly Assembly, int? Handle)
    public sealed class ToolState : IViewportInputHandler
    {
        public ToolState(EditorSession session, BuildingViewport viewport, ViewportOverlay overlay);
        public IReadOnlyList<Marker> Markers; public IReadOnlyList<Connection> Connections; public IReadOnlyList<Assembly> Assemblies;   // rebuilt by Refresh()
        public SpatialSelection? Selection { get; }   public ToolKind Tool { get; }   public string? ArmedKey { get; }
        public bool UndergroundView { get; set; }   public bool ConnectUnderground { get; set; }   public float SnapStep { get; set; } = 0f;   public float PlacementElevation { get; set; }
        public IDictionary<string, float> SpacingByStyle { get; }   // bay copy spacing; default = marker width
        public event Action? Changed;                                 // selection, tool, hover or geometry changed (UI thread)
        public void ArmConnection(string type); public void ArmAssembly(string typeKey); public void ArmMarker(string token); public void Disarm();
        public void Refresh();                        // markers (skip BuiltInLines, bounds = scene bounds), connections, assemblies from Session.Document; rebuild the OverlayBatch; keep the selection by directive line when it still exists
        public void Select(SpatialSelection? selection); public bool SelectByLine(int line);   // Outline/Problems -> object; sets Session.Selected to the directive too
        public void DeleteSelected(); public void DuplicateSelected(int side); public void LiftSelected(int direction); public void CycleRailDirection(); public void SetEndOfLine(bool enabled);
        public void SetMarkerPoint(Marker marker, int index, Vector3 point); public void SetConnection(Connection c, Vector3 front, Vector3 back); public void SetAssembly(Assembly a, Vector2 p1, Vector2 p2, float height);   // Inspector edits
        public string HudText { get; }                // the HUD line of the selection or the placement hint
    }
Rules (all from the map, sections 1, 2, 4): hit order marker handles (10 px) before bodies (7 px),
selected first, planes last, occlusion honoured; then connections (decal quad), then assemblies
(handles 12 px, then quads); a click on nothing clears. Placement clicks per kind (point/box/plane
1, segment/rect 2, polyline until Enter or double click with >= 2 points; plane inserts at the
wheel elevation immediately); assemblies two clicks (second ignored within .1 m); connections one
click (rail types place a pair). Shift straightens the second point / the dragged point
(Straightened); Escape: node pick -> placement -> selection; right click cancels placement or
deselects; Delete removes; Ctrl+D / Ctrl+Shift+D copy right/left with SpacingByStyle[style] or
the width; wheel: placement -> elevation step (NextElevation), selection -> lift by the next
snapped elevation (connections revert when SpacingValid/RailPairValid fails; water squares
+-.25), else camera zoom (return false). Drag: the anchor is the grabbed handle or point 0 on the
anchor's height plane; handle null moves every point; DraggedValue snapping; a drag that moves
nothing does not dirty; every move applies through Session.Apply(..., "Move <token>",
coalesceKey: "drag:<line>:<gesture>") so one gesture is one undo step; connection moves use
ConnectionModel.MoveTo and revert on invalid; assembly handle 0/1 resizes, body translates.
Preview: the armed marker in Preview colour follows the cursor (SurfacePoint + elevation), a
connection preview decal at the nearest edge with the median length, the assembly's first point.

### Overlay batch content (built in ToolState.Refresh from MarkerModel.Geometry, AssemblyModel.WorldQuad, decals)
- Markers: quads/tris/lines with `MarkerModel.ColorOf(style)` (alpha + .26, plane alpha .13 with
  lift .10), Selected / Invalid / Preview colours per state; bay quads with a game texture
  (`MarkerModel.BayTexture` loaded from `<media root>\paths\<file>` through DdsImage, cached) get
  the TINTS alpha factor 2.2; handles size max(.2, min(2, camera.Distance * .014)), turn point
  shape for station/parking second points; the selected bay adds the arrow and stop bar.
- Connections: one decal quad per visible connection (icon texture from the embedded PNG, size
  `DecalSize`, half-width size/2, lift .025, from front outward along the slope, UvRotated for
  RAIL_ALLOWPASS_INPUT), invalid mix and selected mix; rail link bars (Lines at back.y + .06,
  [.42 .23 .08 1], invalid [1 .05 .025 1]); the placement link when placing a rail pair.
- Assemblies: Ground quads with the type colour (selected: rgb + .28/.28/.12, alpha + .12);
  handles .65 m squares [.86 .94 .28 1] at height + .06 for the selected one.
- Labels (ViewportOverlay additions): marker label at points[0] + .5 m offset (-50 %, -165 %),
  culled by the map's rules; the selected bay adds "1 - stop point" / "2 - turn point"; the HUD
  shows ToolState.HudText. Labels are Avalonia TextBlocks as today (pooled).

### Icons and textures
Copy `tools\nmf_viewer\icons\connections\*.png` (28) and `tools\nmf_viewer\icons\assembly\*.png`
(13) into `Editor\assets\icons\connections\` and `Editor\assets\icons\assembly\` as
`<AvaloniaResource Include="assets\icons\**\*.png" />`. Decode a PNG to `RgbaImage` through
`Avalonia.Media.Imaging.Bitmap` + `CopyPixels` in `Formats\PngImage.cs` (works headless; the
self-test does not need it). Palette buttons show the icons as `Image` controls (24 px).

### Palettes (Editor\Ui\EditorWindow.Palettes.cs)
A strip docked above the viewport (inside the viewport column, row Auto) with three groups in a
TabStrip or Expander row: Connections (the 24 palette entries as icon buttons with tooltips from
`DisplayName`; the armed one highlighted), Bays & strips (the 3 BayMarkers then the 9 assembly
types, icons + labels), Markers (every spatial token not already covered, grouped by style with
the schema label as button text). Plus: Snap (ComboBox 0 / .25 / .5 / 1 m), toggles Underground
(view) and Connect underground (placement bounds), and a Rail: Direction button + End-of-line
CheckBox enabled when a rail connection is selected. Names for tests: "PaletteConnections",
"PaletteAssemblies", "PaletteMarkers", "SnapBox", "UndergroundToggle", "ConnectUndergroundToggle",
"RailDirectionButton", "EndOfLineToggle".

### Inspector integration (Editor\Ui\EditorWindow.Inspector.cs additions)
When the selected directive has a marker/connection/assembly, a "Position" card precedes the
field grid: one row per point with X / Y / Z TextBoxes in game axes (game X = file x, game Y =
file z, game Z = file y; 4 decimals; Enter/focus loss applies through ToolState.SetMarkerPoint /
SetConnection / SetAssembly), an Elevation stepper (LiftSelected), for bays "Copy left" /
"Copy right" + a spacing TextBox (SpacingByStyle), for rails the direction mode text and the
Cycle button, for assemblies the height. Selecting a marker's Outline row selects the object
(`ToolState.SelectByLine`) and vice versa.

### Problems and Save
Register `document => ConnectionModel.Problems(ConnectionModel.Parse(document.Text.Texts))` in
`Session.Analyses` so spacing/crossing Errors appear in the Problems tab and block Save.

### Underground model (Editor\Ui\EditorWindow.Underground.cs)
On load and after every document change, `UndergroundMesh.Declaration` decides the state: none
-> the Underground toggle is disabled with tooltip "No $UNDERGROUND_MESH_WORKSHOP"; declared ->
`BuildingStore.LoadUnderground` on `Task.Run`, success sets `Viewport.UndergroundScene`, failure
shows the error in the status bar. An "Import underground model..." button (writable buildings
only) opens two file pickers (NMF, then MTL; `StorageProvider.OpenFilePickerAsync`), calls
`ImportModelFiles`, then `Session.Apply(UndergroundMesh.ApplyPaths(...), "Import underground model")`.
`ImportModelFiles(folder, nmf, mtl, overwrite: false)` refuses a destination that already exists
(IOException "already holds ..."): catch it, ask "Replace <file name>?" (Replace / Cancel), and
retry with `overwrite: true` on Replace. `BuildingStore.LoadUnderground(building, out error)`
returns an `UndergroundModel?` (model, bounds, the two declared paths); P3-T1's report lists the
delivered signatures, read `Editor\Objects\*.cs` and the store before writing against them.
While UndergroundView is on, markers and assemblies are hidden, connections follow
`VisibleForMode`, and the cut slider applies to the underground scene.

### Polish carried over from phase 2 (small, do first)
- The side panel's five tab headers wrap onto two rows at the 420 px panel width (the Fluent
  TabItem header font is about 20 px; seen in the phase 2 captures). Give the TabItems a header
  FontSize of 14 (a Style for `TabItem` on the `SidePanel`, or set `FontSize` on each TabItem) so
  every header fits on one row; `ui.layout` keeps passing.
- `CheckScreenshot` captures the Meshes tab today. Make the 1500x950 capture show the Outline tab
  with `$NAME_STR` selected and the 1100x700 capture the Inspector for that selection, so the
  captures document the editing UI; keep the distinct-colour assertion. The spatial captures
  named below are additional.

### Smoke checks (Tests\UiSmokeTests.cs, `ui.spatial.*`; drive ToolState through IViewportInputHandler with synthetic events, positions from `Viewport.ToScreen`)
1. ui.spatial.fixture: after load, Markers has the caption polyline only, Connections one ROAD
   (icon set), Assemblies one square; the overlay batch has >= 1 ground quad, 1 decal quad and
   the polyline's line; no Problems Error.
2. ui.spatial.place: ArmMarker("$VEHICLE_PARKING"), two presses/releases at projected world
   points (3, 0, 4) and (3, 0, 10) -> a `$VEHICLE_PARKING` directive inserted at the schema's
   insertion index with 4-decimal coordinates; it is selected; DuplicateSelected(+1) adds a copy
   2.5 m to the right directly after it; a synthetic drag of the copy's handle 1 by +2 m in z
   rewrites that head line only and is one undo step; LiftSelected(+1) raises both points to .25;
   DeleteSelected removes it; two Undo calls restore the copy and its height.
3. ui.spatial.connection: ArmConnection("ROAD") and a click near the model's +x edge -> a block
   before the first `$COST_` line, decal size 8; a second ROAD placed 4 m from the first is
   flagged invalid (Problems has an Error, Save disabled); DeleteSelected clears it.
4. ui.spatial.assembly: ArmAssembly("WATER_DEAD_SQUARE") with two clicks -> block with the
   "0.0000" height line; ArmAssembly("PEDESTRIAN_DEAD") -> two directives; both selectable by
   line; SetAssembly changes the value lines only.
5. ui.spatial.save: on a temp copy of the fixture (as ui.edit.save does), place a bay, Save;
   the file differs from the original only by the inserted lines (and one blank line if the
   insertion pads one).
6. ui.spatial.underground: the fixture has no declaration -> toggle disabled; after
   `Session.Apply(UndergroundMesh.ApplyPaths(doc, "missing.nmf", "missing.mtl"))` the status
   shows "Underground mesh file not found" and the window keeps working; Undo re-disables it.

## Context to read
web-tool-spatial-map.md sections 2, 4, 5 (rules), markers.js 330-970 (drawing, HUD, labels,
input), app.js 1331-1600 (draw order, decals, hit tests), 1883-1932 (placement cursor),
2097-2163 (drags), 2236-2380 (pointer and key handling), markers.css only for colours if any;
Editor\Objects\* (the API), Editor\Viewport\BuildingViewport*.cs, Shaders.cs, GlBindings.cs,
ViewportOverlay.cs; Editor\Ui\EditorWindow*.cs, EditorSession.cs; Tests\UiSmokeTests.cs;
GuiInjector\RoadLayoutEditor.cs for the field helpers; docs\reference\avalonia-opengl-api.md.

## Files and ownership
May create/change: Editor\Viewport\OverlayBatch.cs, BuildingViewport*.cs, Shaders.cs, GlBindings.cs
(additions), ViewportOverlay.cs, Editor\Formats\PngImage.cs, Editor\Ui\* (ToolState.cs, the
EditorWindow partials), Editor\assets\icons\**, Editor\WorldOverhaul.BuildingEditor.csproj
(the AvaloniaResource group), Editor\Tests\UiSmokeTests.cs (+ new test files), App\ScreenshotMode.cs
(only if the screenshot needs a Refresh before capture), README.md, status.md (phase 3 entry).
Must not change: Editor\Objects, Editor\Document, Formats other than PngImage, App\Program.cs
switches, the read-only inputs. No new packages.

## Verification
- both builds; `--self-test` green; `--ui-smoke-test artifacts\ui` green (all `ui.*` PASS), delete artifacts\ui afterwards
- `dotnet run --project App\...csproj -- --screenshot artifacts\phase3.png` exits 0 (GL present on this machine); report the printed size and colour count; delete the file
- no interactive windowed runs (Fable does D3)

## Budget and stop rules
Up to 300 turns. One large file per response (about 350 lines). Milestones in this order, each
leaving the build green: (1) OverlayBatch + rendering + PickRay/PlanePoint/SurfacePoint/Occluded/ToScreen
+ input handler hook; (2) ToolState selection, refresh, batch building, labels, HUD; (3)
placement, drag, wheel, keys, copies, delete; (4) palettes + Inspector integration + Problems
registration; (5) underground; (6) smoke checks, screenshot, docs. If the budget runs low, stop
at a milestone boundary and write the resume checkpoint; never leave a half-wired handler.

## Required return
STATUS; changed paths and behaviour; each command with exit status and salient output (smoke
lines, screenshot size and colours); decisions for Fable; resume checkpoint if unfinished.
