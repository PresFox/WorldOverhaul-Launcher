# P3-T1: spatial objects as pure code (markers, connections, assemblies, snapping, underground refs)

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 300)
Phase: 3 (spatial objects), bundle 1 of 2 (pure code, no UI, no GL)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
Read-only inputs (never edit anything there):
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\tools\nmf_viewer  (markers.js and app.js are the oracles you port)
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\workshop_wip\9000000042
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\buildings_types  (488 shipped definitions)
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\buildingeditor
Baseline: phases 1 and 2 are accepted (reports in docs\agent-work\phase-1 and phase-2). Read
  docs\agent-work\CHECKPOINT.md, docs\agent-work\phase-3\web-tool-spatial-map.md (Fable's map of
  the web tool's rules with line numbers; read it in full before the JS), then the code you build
  on: Editor\Document\*.cs (BuildingDocument, BuildingSchema, DirectiveValues), Editor\Viewport\Geometry.cs
  (Bounds3, Ray, Pick; no Avalonia types), Editor\Tests\BuildingEditorTests.cs, TestSupport.cs. No Git.
Dependencies: P2-T1, P2-T2 (done).
Report path: docs\agent-work\phase-3\P3-T1-report.md (write it, and also return it as your reply).

## Goal and non-goals
Goal: every rule of the web tool's spatial layer as pure, tested C#: the schema's spatial
mapping typed; markers (every token with a `spatial` block) read from a document and their
coordinates written back line by line; connections (`$CONNECTION_*` with two coordinate lines)
with rail pairing, spacing and crossing validity, direction cycling, end-of-line mode, edge
placement and moves; assemblies (dead strips and squares); snapping; `$UNDERGROUND_MESH_WORKSHOP`
references and the underground model load. Geometry for drawing (quads, triangles, lines,
handles in world space) is produced here; nothing is drawn here. Non-goals (P3-T2): the
viewport layers, tool state, palettes, the Inspector, labels, smoke tests; roads (phase 4).

## Done when
- D1 both projects build, `--self-test` stays green and gains the suites below, all PASS.
- D2 `objects.markers` holds the 61 cases of tools\nmf_viewer\tests\markers.test.js (same
  sample INI texts, same expectations; the report lists any case you could not port and why).
- D3 `objects.shipped`: for every `media_soviet\buildings_types\*.ini`, the userbuildings files
  and the fixture: markers, connections and assemblies parse without an exception, and writing
  every marker's points, every connection's coordinates and every assembly's values back
  unchanged leaves the file byte-identical. Print the counts (files, markers, connections,
  assemblies).
- D4 no file outside the workspace changed (Fable compares a snapshot).

## Coordinate conventions (read before coding)
File coordinates are `x y z` with y the height (NMF world Y up); the viewport uses the same
frame (System.Numerics Vector3 = file x, y, z). The game's own axes differ (game X = file x,
game Y = file z, game Z = file y); only the UI shows game axes, nothing here does. Numbers are
written with `DirectiveValues.FormatValue` (4 decimals for `Fixed = 4` fields, "-0.0000" ->
"0.0000"), never with a hand-rolled format.

## Contracts (namespace WorldOverhaul.BuildingEditor.Objects, folder Editor\Objects)

### SpatialSpec.cs (typed view of TokenSpec.Spatial; the JSON shapes)
    point:    {"kind":"point","p":["x","y","z"],"style":"advanced"}                          // fields of the head args
    segment:  {"kind":"segment","a":["a_x","a_y","a_z"],"b":["b_x","b_y","b_z"],"style":"station","icon":"station.dds"}
    rect:     {"kind":"rect","a":{"line":0,"fields":["x","y"]},"b":{"line":1,"fields":["x","y"]},"plane":"xz"}   // 2 fields = ground pair at height 0
              {"kind":"rect","a":{"line":0,"fields":["x","y","z"]},"b":{"line":1,"fields":["x","y","z"]},"style":"workers"}
    box:      {"kind":"box","p":{"line":0,"fields":["x","y","z"]},"rotation":{"line":1,"field":"angle"},"scale":{"line":2,"fields":["sx","sy","sz"]},"style":"pile"}
    polyline: {"kind":"polyline","line":"all","fields":["x","y","z"],"style":"caption"}       // one point per block row
    plane:    {"kind":"plane","height":"height"}                                                // head arg; x/z come from the model bounds
A ref is either an array (fields of the head args, Line = null) or {line, fields} (block row).
    public enum SpatialKind { Point, Segment, Rect, Box, Polyline, Plane }
    public sealed record PointRef(int? Line, IReadOnlyList<string?> Fields);        // a null field name reads 0 and is never written
    public sealed record RotationRef(int Line, string Field);  public sealed record ScaleRef(int Line, IReadOnlyList<string> Fields);
    public sealed record SpatialSpec(SpatialKind Kind, string Style, PointRef? P, PointRef? A, PointRef? B, RotationRef? Rotation, ScaleRef? Scale,
        string? HeightField, IReadOnlyList<string>? PolylineFields, string? Icon)
    { public static SpatialSpec? From(JsonElement? spatial); }                    // null when absent; Style "space" when the JSON has none; unknown kind -> null (log once)
Also add `SpatialSpec? Spatial` as a lazily parsed property on TokenSpec or a `BuildingSchema.SpatialOf(name)` (your choice; name it in the report). The schema has 90 spatial tokens (26 point, 2 rect, 1 box, 1 polyline, 1 plane, 59 segment).

### MarkerModel.cs (port of markers.js lines 12-322, the MarkerModel half)
    public sealed record Marker(string Id, string Name, string UpperName, string Label, int Index, int Line, int EndLine, SpatialKind Kind, string Style,
        float Width, float Rotation, Vector3? Scale, RectExtent? Extent, IReadOnlyList<Vector3> Points, Directive Directive, TokenSpec Spec, SpatialSpec Spatial, bool Valid);
    public readonly record struct RectExtent(float MinX, float MinZ, float MaxX, float MaxZ);
    public sealed record MarkerGeometry(IReadOnlyList<Vector3[]> Quads, IReadOnlyList<Vector3[]> Tris, IReadOnlyList<(Vector3 A, Vector3 B)> Lines,
        IReadOnlyList<(Vector3 A, Vector3 B)> HitLines, IReadOnlyList<Vector3> Handles);
    public static class MarkerModel
    {
        public const float Lift = 0.04f;
        public static float SegmentWidth(string upperName, string style);              // table + `_(\d+)M$` rule, fallback 30 for airplane, 2 otherwise
        public static bool IsGameMarked(string style);  public static bool HasTurnPoint(string style);   // GAME_MARKED, TURN_STYLES
        public static IReadOnlyList<Marker> MarkersFrom(BuildingDocument document, Bounds3? bounds, IReadOnlySet<int>? skipLines = null);  // 1-based Index per token; skipLines = directive lines drawn elsewhere
        public static Marker? MarkerFor(Directive directive, TokenSpec spec, SpatialSpec spatial, int index, Bounds3? bounds);   // null when any point is unreadable
        public static BuildingDocument ApplyPoints(BuildingDocument document, Marker marker, IReadOnlyList<Vector3> points);   // RewriteLines of exactly the touched lines (head via headText, rows via rowText); the line count never changes
        public static IReadOnlyList<int> DirectiveLines(Marker marker);                 // directiveLines(): head + described block lines + terminator lines
        public static BuildingDocument RemoveMarker(BuildingDocument document, Marker marker);   // removeDirective(): RemoveLines, then collapse a leftover blank pair and a trailing blank exactly as the JS does
        public static DirectiveEdit BuildDirective(string name, TokenSpec spec, SpatialSpec spatial, IReadOnlyList<Vector3> points, NewDirectiveContext context);   // buildDirective(); NEW_VALUE table; enum -> first option; node -> context.Node ?? "node"; file -> context.ModelStem + ext
        public sealed record NewDirectiveContext(string? Node, string? ModelStem, BuildingSchema Schema);
        public static Vector3? Sideways(Marker marker);                                   // right of a->b for 2-point segments, else null; null under 1e-9 length
        public static Vector3 Straightened(Vector3 anchor, Vector3 point);                // keep the axis with the larger |delta| (ties -> X); y unchanged
        public static DirectiveEdit ShiftedDirective(Marker marker, Vector3 delta);        // copy with every point + delta, comment dropped
        public static (BuildingDocument Document, int Line) DuplicateMarker(BuildingDocument document, Marker marker, Vector3 delta);   // insert after the last same-token directive's lines, unspaced (Insert(..., spaced: false))
        public static MarkerGeometry Geometry(Marker marker, bool selected);              // markers.js geometry(): the exact shapes and counts of section 1 of the map
        public static float? Length(Marker marker);                                       // 2-point segment length for BAY_STYLES, else null
        public static Vector4 ColorOf(string style);  public static readonly Vector4 Selected, Invalid, Preview;   // COLORS table and the three state colours
        public static string? BayTexture(string style);                                   // station.dds, parking.dds, stationairplane.dds, stationheliport.dds, else null
    }
Read markers.js 45-101 for the value buffer: port it as a private class over
`DirectiveValues.ArgValues/BlockValues` so that head args and block rows keep their extra tokens
and each row remembers its file line. `applyPoints` must not touch a line whose text would be
unchanged (compare the rendered text with the current line; the JS rewrites every touched line,
which is also fine as long as the text is identical).

### ConnectionModel.cs (port of app.js 240-386, 642-666, 1613-1687, 1826-1882, 1933-2067, 2116-2163 pure parts)
    public sealed record Connection(string Id, string Directive, string Type, Vector3 Front, Vector3 Back, int DirectiveLine, int FrontLine, int BackLine,
        string? Icon, bool Visible, string? PairId, bool Valid, string? Problem);   // Id "connection-N" (1-based file order); PairId "rail-pair-N" or null
    public enum RailDirection { Both, In, Out }
    public sealed record Boundary(float Distance, Vector3 Anchor, Vector3 Out);
    public static class ConnectionModel
    {
        public const float RoadWidth = 8f;  public const float DefaultLength = 12f;  public const float MinSpacing = 6f;  public const float PedestrianSpacing = 3f;
        public static readonly IReadOnlyList<string> Palette;                       // the 24 CONNECTION_PALETTE entries in order
        public static readonly IReadOnlyDictionary<string, string> Icons;           // the 28 CONNECTION_ICONS entries (png file names)
        public static string? IconOf(string type);                                  // Icons[type], else railconnection.png for RAIL*, roadconnection.png for ROAD*, else null
        public static string DisplayName(string type);                              // RAIL* -> "Rail connection", else underscores -> spaces
        public static bool IsRail(string type);  public static string RailFamily(string type);  public static bool IsPedestrian(string type);
        public static IReadOnlyList<Connection> Parse(IReadOnlyList<string> lines);  // parseConnections + linkRailPairs + end-of-line hiding + updateConnectionValidity (Valid/Problem filled)
        public static bool EndOfLineMode(IReadOnlyList<string> lines);
        public static float DecalSize(Connection connection);                        // ROAD* -> 8, else 2D distance front-back
        public static bool SpacingValid(Connection candidate, IReadOnlyList<Connection> all, IReadOnlySet<string>? excludedIds = null);
        public static bool SegmentsCross2D(Vector3 a, Vector3 b, Vector3 c, Vector3 d);
        public static bool RailPairCrosses(Vector3 frontA, Vector3 frontB, float height, IReadOnlyList<Connection> all, IReadOnlySet<string>? excludedIds = null);
        public static bool RailPairValid(Connection first, Connection second, IReadOnlyList<Connection> all, IReadOnlySet<string>? excludedIds = null);
        public static bool SafeToSave(IReadOnlyList<Connection> connections);
        public static IReadOnlyList<Problem> Problems(IReadOnlyList<Connection> connections);   // one Error per invalid connection: Kind "spacing" or "crossing", Line = DirectiveLine, Token = Directive, the JS message text
        public static RailDirection DirectionMode(Connection connection, IReadOnlyList<Connection> all);   // from the ordered pair's suffixes
        public static BuildingDocument CycleDirection(BuildingDocument document, Connection connection);   // both -> in -> out -> both, then SortRailAllowpassBlocks; no-op in end-of-line mode
        public static BuildingDocument SortRailAllowpassBlocks(BuildingDocument document);
        public static BuildingDocument SetEndOfLine(BuildingDocument document, bool enabled);   // setRailEndOfLine(): rewrite every $CONNECTION_RAIL* head, insert/remove the two flag lines before the first rail
        public static int ConstructionSectionIndex(IReadOnlyList<string> lines);    // first $COST_ line, else the END line, else Count
        public static BuildingDocument NormalizeSection(BuildingDocument document);   // normalizeConnectionSection(): moves misplaced blocks before the boundary
        public static BuildingDocument InsertBlock(BuildingDocument document, IReadOnlyList<string> block);   // insertConnectionIniBlock(): normalize, then splice at the boundary with blank padding
        public static Boundary? NearestBoundary(Bounds3? bounds, Vector3 point, float height);
        public static float MedianLength(IReadOnlyList<Connection> all, string type);   // lengths sorted, [n/2], DefaultLength when none
        public static (Vector3 Front, Vector3 Back) ForEdge(Boundary boundary, float length);   // front = anchor, back = anchor - out * length
        public static IReadOnlyList<string> Block(string type, Vector3 front, Vector3 back);   // "$CONNECTION_<type>", then two "x y z" lines with 4 decimals
        public static BuildingDocument Place(BuildingDocument document, string type, Vector3 point, Bounds3 bounds, IReadOnlyList<Connection> all);        // placeConnection(): single block at the nearest edge with the median length; rail types place a pair (read the JS to see which types do)
        public static BuildingDocument PlaceRailPair(BuildingDocument document, string type, Vector3 point, Bounds3 bounds, IReadOnlyList<Connection> all);  // anchors on opposite edges
        public static (Vector3 Front, Vector3 Back, Vector3? PartnerFront, Vector3? PartnerBack)? MoveTo(Connection connection, Connection? partner, Vector3 target, Bounds3 bounds);   // moveConnectionTo(): re-anchor to the nearest edge keeping the length; the partner goes to the opposite edge; null when off-bounds
        public static BuildingDocument WriteCoordinates(BuildingDocument document, Connection connection, Vector3 front, Vector3 back);   // rewrites FrontLine/BackLine only (4 decimals, -0 -> 0)
        public static BuildingDocument Remove(BuildingDocument document, Connection connection, IReadOnlyList<Connection> all);   // removes the block and its rail partner's block, then collapses the blank pair like the JS
        public static bool BelongsToUnderground(Connection connection, Bounds3 undergroundBounds);   // .1 m tolerance rule
        public static bool VisibleForMode(Connection connection, bool undergroundView, bool connectUnderground, Bounds3? undergroundBounds);
        public static float ClampElevation(float value, bool connectUnderground, Bounds3? bounds);
    }
The validity revert rules of the UI (a move that becomes invalid is reverted) belong to P3-T2;
here every function is pure and total.

### AssemblyModel.cs (port of app.js 273-290, 387-417, 711-735, 1507-1518, 2072-2096 pure parts)
    public enum AssemblyKind { Square, Strip }
    public sealed record AssemblyType(string Key, string Label, AssemblyKind Kind, string Icon, Vector4 Color, float Width, bool Water);
    public sealed record BayMarker(string Token, string Label, string Icon);          // ASSEMBLY_MARKERS (3)
    public sealed record Assembly(string Id, string Type, AssemblyKind Kind, float Height, Vector2 A, Vector2 B, int DirectiveLine, int? HeightLine, int LineA, int LineB,
        int? SecondDirectiveLine, float Width, Vector4 Color);   // A/B are (x, z); Id "assembly-N"
    public static class AssemblyModel
    {
        public static readonly IReadOnlyList<AssemblyType> Types;   // the 9 ASSEMBLY_TYPES in order (colours and widths verbatim)
        public static readonly IReadOnlyList<BayMarker> BayMarkers;
        public static AssemblyType? TypeOf(string key);
        public static IReadOnlyList<Assembly> Parse(IReadOnlyList<string> lines);        // squares with the optional water height line; strips as directive + line, directive + line (second block marked used)
        public static Vector3[] WorldQuad(Assembly assembly);                             // lift .018: square = axis-aligned rect, strip = +-width/2 along a->b
        public static Vector3[] Handles(Assembly assembly);                               // the two points at height + .06
        public static BuildingDocument Write(BuildingDocument document, Assembly assembly, Vector2 a, Vector2 b, float height);   // writeAssembly(): the exact lines only
        public static IReadOnlyList<string> Block(AssemblyType type, Vector2 a, Vector2 b, float height);   // squares: directive, (water: "0.0000"), two 2-value lines; strips: directive, "x y z", "", directive, "x y z"
        public static BuildingDocument Place(BuildingDocument document, AssemblyType type, Vector2 a, Vector2 b, float height);   // ConnectionModel.InsertBlock(Block(...))
        public static BuildingDocument Remove(BuildingDocument document, Assembly assembly);   // every line of the assembly (+ the blank between strip halves), blank pair collapsed
        public static IReadOnlySet<int> BuiltInLines(IReadOnlyList<Connection> connections, IReadOnlyList<Assembly> assemblies);   // builtInLines(): connection directive lines that have an icon + every assembly directive line (both halves)
    }

### SnapRules.cs (app.js 1866-1882)
    public static class SnapRules
    {
        public static Vector3 PlacementPoint(Vector3 point, float step);                    // step 0 = no snap; x and z rounded, y kept
        public static float DraggedValue(float value, float start, float step);            // ceil away from the start, exact start returns start
        public static float NextElevation(float value, int direction, float step = 0.25f); // the next multiple strictly above/below
    }

### UndergroundMesh.cs (app.js 209-238, 494-508, 1005-1066) and BuildingStore additions
    public sealed record UndergroundReference(string NmfPath, string MtlPath, int DirectiveLine, int PathLine);
    public static class UndergroundMesh
    {
        public static IReadOnlyList<UndergroundReference> References(IReadOnlyList<string> lines);   // throws InvalidDataException when a directive lacks the two paths
        public static UndergroundReference? Declaration(IReadOnlyList<string> lines);               // first directive, paths possibly empty
        public static BuildingDocument ApplyPaths(BuildingDocument document, string nmfPath, string mtlPath);   // rewrite the declaration's line(s) or insert `$UNDERGROUND_MESH_WORKSHOP "<nmf>" "<mtl>"` where applyUndergroundModelPaths puts it (read it)
    }
    // Sources\BuildingStore.cs additions (same folder-relative and media-root resolution as Load):
    public static LoadedBuilding? LoadUnderground(LoadedBuilding building, out string? error);   // null + error "Underground mesh file not found" / "Underground material file not found" / "Mesh coordinates are not underground" (any vertex y > .0001) / "Only one underground model is supported"
    public static void ImportModelFiles(string folder, string nmfSource, string mtlSource);       // copies both files into the folder with their own names through AtomicFile (each at most 256 MiB; refuses a source inside the folder; PathGuard containment for the target)

### Tests (Editor\Tests\ObjectTests.cs and friends; register in BuildingEditorTests)
1. objects.spatialspec: the six shapes above parse to the expected records; 90 spatial tokens; a token without spatial -> null.
2. objects.markers: the 61 cases of markers.test.js (port the helper that builds documents
   from the sample texts; keep the case names as check messages so Fable can map them).
3. objects.connections: the fixture parses to one `ROAD` connection with the file's coordinates,
   icon road_input.png, Valid; a synthetic file with two `$CONNECTION_RAIL_ALLOWPASS` blocks on
   opposite edges (same y, dominant axis x, opposite signs) pairs them and the farther of two
   candidates wins; |delta front y| > .05 does not pair; DirectionMode Both/In/Out from the
   suffixes and CycleDirection rewrites both heads then sorts plain RAIL_ALLOWPASS blocks first;
   SetEndOfLine(true) turns `$CONNECTION_RAIL_ALLOWPASS` into `$CONNECTION_RAIL` and inserts
   the two flag lines before the first rail, SetEndOfLine(false) restores; spacing: two road
   connections 5 m apart -> both invalid, 6 m -> valid, two pedestrians 3 m -> valid, |delta
   y| >= 5 ignored; SegmentsCross2D on a crossing and a parallel pair; NearestBoundary picks
   the closest edge with the clamped anchor; MedianLength of lengths 10, 12, 20 -> 12, none ->
   12; Place inserts before the first `$COST_` line with blank padding and the decal size of a
   ROAD is 8; NormalizeSection moves a block placed after `$COST_WORK` back before it;
   WriteCoordinates changes only the two lines; Remove of a paired rail removes both blocks.
4. objects.assemblies: the fixture parses to one `ROAD_DEAD_SQUARE` with its two corners; a
   water square with a height line and one without; a strip pair (two directives) gives one
   strip with width 8 and height = mean; WorldQuad of a strip is width wide; Write rewrites the
   value lines only; Block for WATER_DEAD_SQUARE has the "0.0000" line; Place of a strip emits
   the directive twice separated by a blank; BuiltInLines contains the road connection's line
   and both strip halves but not a `$CONNECTION_TRAMROAD_DEAD` (no icon).
5. objects.snap: PlacementPoint with step .5; DraggedValue away from the start rounds outward;
   NextElevation(0.3, +1) = .5, (0.5, -1) = .25, (0.25, -1) = 0.
6. objects.underground: References parses a one-line and a two-line declaration and throws on
   a path-less one; ApplyPaths rewrites an existing declaration and inserts a new one; LoadUnderground
   on the fixture (no declaration) -> null without error; a temp copy of the fixture with a
   declaration naming the fixture's own NMF -> error "Mesh coordinates are not underground"
   (its vertices are above 0); ImportModelFiles copies two small files and refuses a 257 MiB
   source by size check without reading it.
7. objects.shipped: as D3.

## Context to read
docs\agent-work\phase-3\web-tool-spatial-map.md (first), tools\nmf_viewer\markers.js 1-330,
tools\nmf_viewer\app.js 205-420, 594-735, 1507-1518, 1551-1586, 1613-1687, 1826-1882, 1933-2163,
tools\nmf_viewer\tests\markers.test.js (all), Editor\Document\BuildingDocument.cs and
DirectiveValues.cs (the API you call), Editor\Viewport\Geometry.cs (Bounds3), media_soviet\workshop_wip\9000000042\two_floor_test\building.ini,
media_soviet\buildings_types\bus_endstation_big.ini and one rail building (search for
`$CONNECTION_RAIL_ALLOWPASS` in buildings_types) to see real connection blocks.

## Files and ownership
May create: Editor\Objects\*.cs, Editor\Tests\ObjectTests*.cs. May change: Editor\Document\BuildingSchema.cs
(the spatial accessor only), Editor\Sources\BuildingStore.cs (additions only), Editor\Tests\BuildingEditorTests.cs
(register), README.md (Objects section). Must not change: Formats, Viewport, Ui, App, the
read-only inputs. No new packages. No Avalonia types in Editor\Objects.

## Implementation freedom
File split (about 600 lines per file at most), private helpers, whether Marker keeps the value
buffer, test data layout. Keep the JS numbers and messages verbatim; keep the JS order of
candidates and ties (tests depend on them).

## Verification
- `dotnet build Editor\...csproj`, `dotnet build App\...csproj` -> 0 errors, 0 new warnings
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test` -> all PASS, 0 failed, 0 skipped
No windowed runs. Allow rules as before.

## Budget and stop rules
Up to 300 turns. One large file per response (about 350 lines). Milestones: SpatialSpec +
MarkerModel with the 61 cases; ConnectionModel + tests; AssemblyModel + snap + tests;
underground + store; shipped fidelity. If a shipped file's connection or assembly write-back is
not byte-identical, find the formatting rule (the JS writes 4 decimals; shipped files may hold
fewer) and report it rather than special-casing: the identity test compares only lines that
hold a value the model actually rewrites with an unchanged number, so implement "unchanged value
keeps the line verbatim" (compare parsed values, not text).

## Required return
STATUS; changed paths and behaviour; each command with exit status and salient output (the
self-test tally, the shipped counts, the number of ported markers cases); decisions for Fable
(spatial accessor name, any JS rule you found ambiguous); resume checkpoint if unfinished.
