# Web tool spatial-object rules (map for the phase 3 port)

Source: read-only exploration of `tools\nmf_viewer` on 2026-09-22 (markers.js, app.js, markers.css,
building_ini_tokens.json, tests\markers.test.js). Line numbers refer to those files as they are
then. The native port keeps the rules and numbers; the code structure is free.

## 1. markers.js, the generic spatial layer

Data shape
- `asRef` markers.js:27: array ref -> `{line:null, fields}`; object -> `{line, fields}`.
- `pointRefs(spatial, count)` :35-43: point/box -> `[p]`; segment/rect -> `[a, b]`; polyline -> one
  ref per block row `{line: index, fields: spatial.fields}`; plane -> `[{line: null, fields: [null, spatial.height, null]}]`; default `[]`.
- `readPoint` :69-73: 3 fields -> `[x, y, z]`, 2 fields -> `[x, 0, z]`, a null field name reads 0;
  any non-finite value -> the whole point is null.
- `valueBuffer(spec, directive)` :48-53: `{spec, fields: spec.args, args[], extra[], rows: [{fields, extra, at, values}]}`
  from `Ini.argValues` / `Ini.blockValues`; `at` = source line index, so one row rewrites exactly
  one file line. `readField` / `writeField` :56-67 match by field name.
- `markersFrom(directives, schema, options)` :105-116: skips directives without `spec.spatial` or
  whose `directive.line` is in `options.skipLines`; per-token counter gives the 1-based `index`.
- `markerFor` :117-137 emits `{id: "$TOKEN#n", name, upperName, label: spec.label || name, index, line, endLine,
  kind, style: spatial.style || "space", width, rotation, scale, extent, points, directive, spec, spatial, valid}`;
  `valid` = `Ini.validate(spec, directive).length === 0`.
- Plane extent :122-125: `options.bounds` -> `[minX, minZ, maxX, maxZ]`, else `[-10, -10, 10, 10]`;
  the plane's x/z are forced to the extent centre (the file stores only the height).
- Rotation :130 = `Number(readField(spatial.rotation.line, field)) || 0` (radians, box only).
  Scale :131-134 per field; non-finite or 0 -> 1; null when the spec has no scale. Rotation and
  scale are never written back; only coordinates are (see applyPoints).

Widths: `SEGMENT_WIDTH` :17 = station 3, parking 2.5, ship 6, heliport 8, conveyor 1, workers 1,
connection 2.5. `segmentWidth(name, style)` :28-32: non-airplane -> `SEGMENT_WIDTH[style] ?? 2`;
airplane -> regex `/_(\d+)M$/` on the upper-cased token name (`$AIRPLANE_STATION_40M` -> 40),
fallback 30.

geometry(marker, {selected}) :252-303, `LIFT = .04` :25. Returns `{quads, tris, lines, hitLines, handles}`;
handles = every point at y + LIFT.
- point :256-265: 1 quad = diamond of radius .6 at y + LIFT; 8 lines forming an octagon halo at
  radius .6 * 2.2; plus 1 ground tick line when |y| > .001 (9 lines).
- segment :266-278: 1 quad of half-width width / 2 from a to b at y + LIFT. Arrow and stop bar only
  when `!GAME_MARKED.has(style) || selected` (`GAME_MARKED = {station, parking, airplane, heliport}` :20):
  1 tris arrow, size = min(half * .9, length * .22) || .4 at t = .78, base 1.6 * size back,
  half-span .8 * n; 1 lines bar across a at y + LIFT * 2.
- rect :279-283: axis-aligned quad from min/max of a, b at y = (ay + by) / 2 + LIFT.
- box :284-291: base quad from scale || [1, 1, 1] rotated by rotation, lifted by LIFT; lines = 4
  verticals + 4 top edges (8); top at + |sy|.
- polyline :292-297: n - 1 lines, each also in hitLines (the only grabbable lines).
- plane :298-301: one quad over the extent at y = first[1], no LIFT.

Write-back
- `applyPoints(lines, marker, points)` :140-153 writes into a valueBuffer, then rewrites only the
  touched lines: head via `headText` (:92-95, `name + serializeArgs + "  " + comment`), rows via
  `rowText` (:96-101, formatValue per field, null tokens dropped, extra appended). The line count
  never changes (:88-91); the input array is not mutated.
- `directiveLines(marker)` :157-167: head + the block lines the spec describes (`block.repeat` ->
  all entries, else `block.lines.length + (block.terminator ? 1 : 0)`) + any entry whose lowercased
  text equals `block.terminator`.
- `removeDirective` :168-175 deletes those lines, then collapses a leftover blank pair and a
  trailing blank.
- `buildDirective(name, spec, points, context)` :191-205: rowCount = points.length for polyline
  else spec.block.lines.length; non-coordinate fields from `newValue` :177-188
  (`NEW_VALUE = {sx: 1, sy: 1, sz: 1, steps: 1, radius: 1}` :24; int/float/bool01 -> 0; word ->
  fixedValue ?? "0"; node -> context.node || "node"; file -> model<ext>; string -> label;
  enum -> options[0]; else enums[type][0]).

Sideways copies and Shift
- `sideways` :215-219: null unless a 2-point segment; returns `[-dz, 0, dx] / len` (right when
  facing a -> b); null when length < 1e-9.
- `straightened(anchor, point)` :222-225 keeps the axis with the larger |delta| (ties -> X).
- `shiftedDirective` :228-235: copy with every point + delta, comment dropped.
- `duplicateMarker` :240-245 inserts at `max(directiveLines(lastSameToken)) + 1` with
  `Ini.insert(..., false)` (no blank line), so per-slot `_PID` tokens keep their indices.
- UI: `duplicateSelected(side)` :633-641, spacing = `view.spacingByStyle[style]` else
  `marker.width` (`spacingFor` :558-561); Ctrl+D right / Ctrl+Shift+D left :955-957; drag Shift
  straightening :706-708; placement Shift :729-732 and key handling :942-945, :964-968.

Exclusions (app.js draws them): `builtInLines()` :357-365 = every `state.connections` entry that
has an icon (its `directiveLine`) plus every assembly's `directiveLine` and `secondDirectiveLine`.
Icon-less connection tokens (`$CONNECTION_TRAMROAD_DEAD`, `$CONNECTION_ELETRIC_LOW_INPUT`, ...)
stay markers (:353-356).

Styles: the schema uses 16 style values; `$WATER_STORAGE_POSITION` (plane) and
`$CONNECTIONS_SPACE` (rect) carry none -> "space". Colours `COLORS` :314-321 (RGBA):

| style | colour | width |
|---|---|---|
| station | .36 .70 1 .34 | 3 |
| parking | .42 .86 .94 .30 | 2.5 |
| ship | .26 .52 .96 .32 | 6 |
| airplane | .72 .58 1 .24 | from _NNM, else 30 |
| heliport | .86 .48 .96 .28 | 8 |
| connection | 1 .64 .28 .34 | 2.5 |
| strip | 1 .80 .38 .38 | (point kind) |
| advanced | .46 .95 .62 .50 | |
| detour | 1 .58 .52 .50 | |
| entry | .56 .86 1 .50 | |
| particle | .96 .86 .42 .50 | |
| pile | .84 .62 .36 .42 | |
| conveyor | .70 .88 .36 .42 | 1 |
| caption | .92 .94 .88 .62 | |
| door | .96 .68 .90 .50 | |
| workers | .38 .92 .84 .28 | 1 |
| space (default) | .62 .70 .60 .18 | default 2 |

State colours :322: SELECTED = .86 .94 .28 .58, INVALID = 1 .16 .10 .52, PREVIEW = .86 .94 .28 .40;
plane override alpha .13, lift .10, others + .26 (:384-390); edge = fill with alpha + .45 (:435).
Bay textures `TEXTURES` :325 (station.dds, parking.dds, stationairplane.dds, stationheliport.dds),
tints `TINTS` :326 (alpha factor 2.2), handle colours TURN = 1 .62 .25 .95, STOP = .90 .96 .34 .95
(:327), `BAY_STYLES` :328 (adds ship; used only for the length label).

## 2. app.js connections

- `parseConnections(lines)` :327-355: regex `/^\$CONNECTION_(\S+)/`, then the next two non-blank
  lines must both be 3-number `coordinate()` (:291-294) or the block is skipped; emits
  `{id: "connection-N", directive, type, front, back, directiveLine, frontLine, backLine, icon, visible: true}`.
  Icon: `CONNECTION_ICONS[type]` (:240-254) else railconnection.png for RAIL*, roadconnection.png
  for ROAD*, else null. Then `linkRailPairs(result)`; in end-of-line mode the later of each pair
  is hidden (`railEndPrimary` / `railEndSecondary`, :344-353).
- `isRailConnection` :356 (`type.startsWith("RAIL")`); `railConnectionFamily` :357 strips
  `_INPUT` / `_OUTPUT`.
- `linkRailPairs` :362-386: dominant axis of front - back (`|dx| >= |dz| ? 0 : 1`); a partner must
  be unpaired, same family, |delta front y| <= .05, same dominant axis, opposite sign on that axis,
  perpendicular offset < .15; among candidates the farthest wins (sort db - da). Ids `rail-pair-N`.
- `connectionDecalSize` :259-261 with `ROAD_WIDTH = 8` :255-258: ROAD* -> 8 m, everything else ->
  the 2D distance between the two INI points.
- Palette: `CONNECTION_PALETTE` :262-269 (24 entries) + `CONNECTION_ICONS` :240-254 (28 entries);
  labels from `connectionDisplayName` :270-272 (RAIL* -> "Rail connection", else underscores ->
  spaces). Rendered :594-633; underground hides CONNECTION, FENCE, CABLEWAY (:596-599).
- Spacing: `connectionSpacingValid` :1947-1955 and `updateConnectionValidity` :1956-1966: pairs
  with |delta front y| >= 5 are ignored; minimum 3 when both are PEDESTRIAN* (`isPedestrianConnection`
  :1944-1946), otherwise 6, measured with `segmentDistance2D` :1939-1943. Rail pairs may not cross
  (`segmentsCross2D` :1996-2000, `railPairCrosses` :2001-2011, `railPairValid` :2012-2015). Save is
  blocked on any invalid connection: `connectionsSafeToSave` :1982-1995.
- Direction cycling: `railDirectionMode` :1617-1623 (both / in / out from the ordered pair's
  suffixes); `switchSelectedRailDirection` :1640-1661 cycles both -> in -> out -> both writing
  `[RAIL_ALLOWPASS, RAIL_ALLOWPASS]`, `[..._INPUT, ..._OUTPUT]`, `[..._OUTPUT, ..._INPUT]`, then
  `sortRailAllowpassBlocks` :1624-1639 (plain RAIL_ALLOWPASS blocks first).
- End-of-line mode: `railEndOfLineMode` :358-361 = both `$VEHICLE_CANNOTSELECT_INSIDE` and
  `$RAIL_SECONDARY_NOT_RENDER_ELETRIC` present; `setRailEndOfLine` :1663-1687 rewrites every
  `$CONNECTION_RAIL*` to `$CONNECTION_RAIL` (or back to `$CONNECTION_RAIL_ALLOWPASS`) and inserts
  the two flags before the first rail. Direction switching is disabled in this mode (:1602, :1641).
- Edge placement and median length: `nearestBoundary` :1856-1864 picks the closest of the four
  bounds edges; the new connection's length is the median of existing connections of the same
  type, `lengths[floor(n / 2)]`, default 12 (:1908-1911 preview, :2028-2030 rail pair, :2057-2059
  single). `connectionForEdge(type, anchor, out, length)` :2016-2019 -> front = anchor,
  back = anchor - out * length. `placeConnection` :2042-2067, `placeRailPair` :2020-2041 (anchors on
  opposite edges).
- Underground: `connectionPlacementBounds` :1826-1828, `connectionBelongsToUnderground` :1829-1843
  (point within .1 m of a bounds face and inside the height range), `connectionVisibleForMode`
  :1844-1849, `clampConnectionElevation` :1850-1855.
- Write-back: `writeConnectionCoordinates` :642-652 (4 decimals, -0 -> 0, rewrites the partner
  too), `removeSelectedConnection` :659-666 (removes both blocks of a rail pair).

## 3. app.js assemblies (dead strips and squares)

- `ASSEMBLY_TYPES` :273-283: squares ROAD_DEAD_SQUARE "Road square" [.18 .20 .21 .82],
  AIRPORT_DEAD_SQUARE "Airport square" [.38 .45 .50 .82], PEDESTRIAN_DEAD_SQUARE "Pedestrian
  square" [.58 .56 .48 .82], WATER_DEAD_SQUARE "Water square" [.16 .38 .52 .75] + water: true;
  strips ROAD_DEAD width 8, AIRPORT_DEAD width 8, PEDESTRIAN_DEAD width 3, WATER_DEAD width 5,
  MUDROAD_DEAD width 5; squares have no width.
- `ASSEMBLY_MARKERS` :286-290: `$VEHICLE_STATION` "Vehicle station" assembly_veh_station.png,
  `$VEHICLE_PARKING` "Vehicle parking" assembly_veh_parking.png, `$VEHICLE_PARKING_PERSONAL`
  "Car parking" assembly_veh_parking_personal.png; placement delegated to `beginMarkerPlacement`
  :702-707.
- `parseAssemblies` :387-417: squares `/^\$CONNECTIONS_(ROAD|AIRPORT|PEDESTRIAN|WATER)_DEAD_SQUARE$/`,
  then an optional height line only when `definition.water` and the next content line is a
  single finite number (:395-397), then two 2-number lines -> `{kind: "square", height, a, b,
  directiveLine, heightLine, lineA, lineB}`. Strips `/^\$CONNECTION_(ROAD|AIRPORT|PEDESTRIAN|WATER|MUDROAD)_DEAD$/`
  + one 3-number line, then the same directive repeated (:409) + one 3-number line; the second
  pair is marked used; height = (a.y + b.y) / 2, a / b stored as [x, z], width and colour from
  `ASSEMBLY_TYPES` (:405-414).
- `assemblyWorldQuad` :1507-1518: lift = height + .018; square -> axis-aligned min/max rect;
  strip -> +-width / 2 perpendicular offsets along a -> b.
- Write-back: `writeAssembly` :711-721 (square rewrites heightLine when present + two 2-value
  lines; strip rewrites both 3-value lines with the shared height); `placeAssemblyPoint`
  :2072-2096 writes the block via `insertConnectionIniBlock`, strips emit `$CONNECTION_<type>`
  twice separated by a blank line (:2091-2092), water squares emit a literal "0.0000" height line
  (:2087); two clicks, the second ignored if closer than .1 m (:2084). `removeSelectedAssembly` :727-735.
- Section placement: `constructionSectionIndex` :295-300 = index of the first `$COST_` line, else
  the first END line, else EOF. `insertConnectionIniBlock` :301-307 normalizes first, then splices
  at that index padding with blank lines. `normalizeConnectionSection` :308-326 moves every
  connection block that sits after the boundary back before it, blank-separated.

## 4. Selection and drag model

- No hover state exists for markers, connections or assemblies; the only pointer-move feedback is
  node-pick mesh highlighting (markers.js:900-903).
- Hit order for markers: `markerAt` markers.js:663-689: the selected marker first, then all
  handles (<= 10 px), then bodies reversed with plane last; body = quad triangles or hitLines
  within 7 px (`bodyHit` :655-662). Connections: `connectionAt` app.js:1563-1571 (quad triangles
  only). Assemblies: `assemblyAt` :1572-1586 (selected handles <= 12 px first, then quads).
- Click order in `pointerdown` app.js:2261-2293: hooks first (markers.js:874-897 consumes), then
  RMB cancel/deselect, then assembly placement -> connection placement -> connection pick ->
  assembly pick -> clear.
- Placement click counts: `PLACEMENT_POINTS = {point: 1, box: 1, plane: 1, segment: 2, rect: 2}`
  markers.js:719; polyline unbounded, finished by Enter/NumpadEnter (:946-950) or a double click
  (`event.detail >= 2`, :791-794), both needing >= 2 points; plane inserts immediately at the wheel
  height (:796). Preview via `previewMarker` :739-754; insert position from
  `IniModel.insertionIndex` + category order (:806-812).
- Drag: `beginDrag` / `moveDrag` markers.js:692-716: the anchor is the grabbed handle or point 0,
  the cursor is projected onto the anchor's height plane; handle === null moves every point,
  otherwise only that one; `snapDraggedValue` app.js:1870-1876; a drag that moves nothing does
  not dirty the file (:711). Every frame calls `movePoints` -> `MarkerModel.applyPoints`
  (:616-619): in-place line rewrites, so line indices stay valid mid-drag. Planes cannot be
  dragged (:695).
- Connection drag `moveConnectionTo` app.js:2116-2163: re-anchors to the nearest bounds edge,
  keeps the length, moves the rail partner to the opposite edge, reverts when `railPairValid` /
  `connectionSpacingValid` fails. Assembly drag `beginAssemblyDrag` / `moveAssemblyDrag`
  :2097-2115 (handle 0/1 resize, otherwise translate).
- Copies: Ctrl+D / Ctrl+Shift+D markers.js:955-957 -> `duplicateSelected(+-1)` :633-641; same on
  the HUD buttons :546-547.
- Delete: markers.js:959-961 (selected marker) and app.js:2370-2371 (connection / assembly).
  Escape: markers.js:934-939 (node pick -> placement -> selection) and app.js:2372-2379.
- Lift with the wheel: markers.js:916-930: in placement mode it steps `placement.elevation`;
  otherwise it raises all points of the selected marker by `nextSnappedElevation(height, dir) - height`;
  app.js:2324-2357 does the same for a selected connection (with validity revert) and for water
  squares only (+-.25 m, :2352-2353). `nextSnappedElevation` :1877-1882 uses `state.connectionSnap || .25`.
- Occlusion: `occludedAt` app.js:1774-1781: a mesh hit nearer than the target by more than .05
  hides it; used by markers.js:674-680 (handles use their world position, bodies use `planePoint`
  at the marker height + LIFT), app.js:1569 and :1577/:1583.
- Cut height: the feature is `state.clipHeight` (app.js:17, slider `resetHeightClip` :1228-1240,
  handler :2230-2233, separate values for model and underground). `meshAt` drops hits above
  `clipHeight` when not underground (:1765), so lowering the cut reveals lower floors visually and
  makes the markers under them pickable (:1771-1773, markers.js:672-673).

## 5. Decal drawing

- `drawConnectionDecals` app.js:1460-1506: program `decal` (shaders :100-109: alpha < .08
  discarded, `uTint` multiplies rgb and scales alpha, invalid mixes (1, .05, .025) at .72, selected
  mixes (.86, .94, .28) at .42). The quad starts at front and extends outward by
  size = `connectionDecalSize()` (8 m for ROAD*, else the point distance), half-width size * .5,
  lift .025 m, following the slope between the two points (:1489-1493). `uvRotated` for
  RAIL_ALLOWPASS_INPUT (:1481-1482). Blending SRC_ALPHA / ONE_MINUS_SRC_ALPHA + POLYGON_OFFSET_FILL
  with polygonOffset(-1, -1) (:1477-1479). `connection.screenQuad` stored from `projectPoint` for
  hit testing (:1494).
- Rail link bars: `drawRailLinks` :1420-1439 (line at back.y + .06, colour [.42 .23 .08 1],
  invalid [1 .05 .025 1]); placement link `drawRailPlacementLink` :1440-1459 (half width .28,
  y = max + .38).
- `drawAssemblies` :1519-1550: one quad per assembly at height + .018, colour from the table,
  selected brightens rgb by +.28 / +.28 / +.12 and alpha +.12; handles at height + .06, .65 m
  squares in [.86 .94 .28 1].
- Markers: `drawMarkers` markers.js:477-492 (program `line`, blending + polygonOffset(-1, -1)),
  `drawMarker` :430-452 (quads -> 2 triangles + 4 outline edges, tris fill, lines with lineWidth 2);
  bay quads with a game texture go through `drawTexturedQuad` :410-429 (static UVs, U across the
  bay, V from stop to turn). Handles `drawHandles` :455-476: size max(.2, min(2, camera.distance * .014)),
  drawn with DEPTH_TEST disabled; a turn point (styles station / parking, :22) is an orange
  diamond size * 1.3 inside a 16-segment ring of radius s * 1.9.
- Draw order per frame `draw()` app.js:1331-1384: sky -> ground -> grid -> assemblies -> meshes ->
  underground -> rail links -> connection decals -> markers -> HUD.
- Screen space: `projectPoint` app.js:1551-1557 returns NDC -> 0..1 plus w. Labels `updateLabels`
  markers.js:508-528: marker label at points[0] + .5 m, translate(-50%, -165%), culled when
  w <= 0 or more than 80 px / 40 px outside the canvas; the selected bay adds "1 - stop point" /
  "2 - turn point" at + .15 m with offset 45%. HUD inputs are game-space via
  `GAME_AXIS = {x: 0, y: 2, z: 1}` markers.js:329.

## 6. tests\markers.test.js cases (check call line)

1 `$VEHICLE_STATION` is a segment marker :18; 2 station style and 3 m width :20; 3 schema label
and 1-based index :20; 4 station endpoints in NMF world coordinates :21; 5 a complete station
line is valid :23; 6 moved station line (4-decimal rewrite) :27; 7 applyPoints does not mutate
the input lines :29; 8 the rewritten line parses back to the moved point :31; 9 parking keeps
its trailing comment :38; 10 parking is 2.5 m wide :40; 11 four block markers from the block
sample :63; 12 `$RESOURCE_VISUALIZATION` is a box :66; 13 box position from the `positon` line
:67; 14 box rotation/scale :68; 15 box position line rewritten :71; 16 box keeps its other block
lines byte-identical :72; 17 rewriting a block keeps the line count :74; 18 `$TEXT_CAPTION` is a
2-point polyline :76; 19 caption second point :78; 20 caption point rewritten :81; 21 caption
keeps its `end` terminator :82; 22 rewriting a caption keeps the line count :83;
23 `$WATER_STORAGE_POSITION` height :85; 24 the plane is centred on the model bounds :86;
25 plane extent from the bounds :87; 26 plane height rewritten :89; 27 `$WORKER_RENDERING_AREA`
corners :91; 28 a block-less directive owns only its own line :97; 29 deleting a particle keeps
the file terminator :99; 30 deleting a caption removes head, points, `end` and the blank line
:101; 31 the caption terminator goes too :103; 32 right of a bay facing +x is +z :112; 33 a point
marker has no sideways direction :113; 34 Shift keeps the point on the axis it is closer to :114;
35 the copy follows the bay, shifted and without its comment :117; 36 one line is added and the
per-slot token keeps its place :119; 37 a station copy to the left, before the file's `end` :122;
38 without a skip list both directives are markers :127; 39 a skipped directive line produces no
marker :128; 40 a caption without its `end` terminator is invalid :130; 41 new station directive
:136; 42 new caption directive :140; 43 new pile directive :144; 44 new particle uses the first
enum option :147; 45 a ground-plane rectangle stores x/z pairs :151; 46 new plane directive :155;
47 new door placeholder file names :157; 48 airplane width comes from the token name :161;
49 ship and heliport widths :162; 50 a game-marked bay draws one quad and no arrow while
unselected :165; 51 the selected bay shows its direction arrow :167; 52 a bay without a game
marking always shows its arrow :169; 53 segment handles sit just above the points :170; 54 a bay
reports its stop-to-turn length :171; 55 a point has no length :172; 56 vehicle stations and
parking bays have a turning point :173; 57 a raised point draws a diamond, an 8-segment halo and
a ground tick :177; 58 a point at height 0 has no ground tick :179; 59 a box draws its four
verticals and the top outline :181; 60 a 2-point polyline has one grabbable segment :182;
61 every shipped `media_soviet/buildings_types/*.ini` marker round-trips its points without
changing the line count :186-201.
