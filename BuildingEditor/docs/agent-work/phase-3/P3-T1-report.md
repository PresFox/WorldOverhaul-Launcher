# P3-T1 report — spatial objects as pure code

**STATUS: ready_for_review**

Worker: deepseek (deepseek-v4-pro, effort high). Working directory:
`src\BuildingEditor`. This bundle ports the web tool's spatial layer (markers,
connections, assemblies, snapping, underground references) to pure, tested C# in
`WorldOverhaul.BuildingEditor.Objects`. Nothing is drawn here; geometry for drawing is
produced as world-space data. No UI, no GL, no Avalonia types in `Editor\Objects`.

## Changed paths and behaviour

Created (`Editor\Objects\`, namespace `WorldOverhaul.BuildingEditor.Objects`):

- `SpatialSpec.cs` — typed view of `TokenSpec.Spatial`: `SpatialKind`
  (Point/Segment/Rect/Box/Polyline/Plane), `PointRef`, `RotationRef`, `ScaleRef`,
  `SpatialSpec.From(JsonElement?)` (null when absent, `Style "space"` when the JSON has
  none, unknown kind → null with a one-time stderr log).
- `MarkerModel.cs` — `Marker`, `RectExtent`, `MarkerGeometry`, and the full
  `MarkerModel` static API: `MarkersFrom`, `MarkerFor`, `ApplyPoints`, `DirectiveLines`,
  `RemoveMarker`, `BuildDirective` (+ `NewDirectiveContext`), `Sideways`, `Straightened`,
  `ShiftedDirective`, `DuplicateMarker`, `Geometry`, `Length`, `ColorOf`/`Selected`/
  `Invalid`/`Preview`, `BayTexture`, `SegmentWidth`, `IsGameMarked`, `HasTurnPoint`.
  `Lift = 0.04f`.
- `ConnectionModel.cs` + `ConnectionModel.Placement.cs` — `Connection`, `Boundary`,
  `RailDirection`, and the pure connection layer: `Parse`/`ParseRaw`, `LinkRailPairs`,
  `EndOfLineMode`, `DirectionMode`, `CycleDirection`, `SetEndOfLine`,
  `SortRailAllowpassBlocks`, `SpacingValid`, `SegmentsCross2D`, `RailPairCrosses`,
  `RailPairValid`, `SafeToSave`, `Problems`, `DecalSize`, `NearestBoundary`,
  `MedianLength`, `ForEdge`, `Block`, `Place`, `PlaceRailPair`, `MoveTo`,
  `WriteCoordinates`, `Remove`, `ConstructionSectionIndex`, `NormalizeSection`,
  `InsertBlock`, `BelongsToUnderground`, `VisibleForMode`, `ClampElevation`. Constants
  `RoadWidth=8`, `DefaultLength=12`, `MinSpacing=6`, `PedestrianSpacing=3`; the 24-entry
  `Palette` and the 28-entry `Icons` table.
- `AssemblyModel.cs` — `AssemblyKind`, `AssemblyType` (9 entries), `BayMarker` (3),
  `Assembly`, and `Parse`, `WorldQuad` (lift = height + 0.018), `Handles`, `Write`,
  `Block`, `Place`, `Remove`, `BuiltInLines`.
- `SnapRules.cs` — `PlacementPoint`, `DraggedValue`, `NextElevation`.
- `UndergroundMesh.cs` — `UndergroundReference`, `References`, `Declaration`,
  `ApplyPaths`.

Created (`Editor\Tests\`):

- `ObjectSpatialTests.cs` — the six JSON shapes, unknown-kind → null, absent → null.
- `ObjectMarkerTests.cs` — port of `markers.test.js` sections 1–5.
- `ObjectConnectionTests.cs` — fixture parse, `ParseRaw` skip, rail pairing, direction,
  end-of-line, placement, spacing, crossing, move, write-back, remove, problems.
- `ObjectAssemblyTests.cs` — square/strip parse, water height line, width/height mean,
  world quad, write-back, block shapes, `BuiltInLines`.
- `ObjectSnapTests.cs` — placement/drag/elevation rounding.
- `ObjectUndergroundTests.cs` — references/declaration/apply-paths, `LoadUnderground`,
  `ImportModelFiles` (copy / refuse-in-folder / 256 MiB limit).
- `ObjectShippedTests.cs` — D3 fidelity pass over every shipped file.

Changed:

- `Editor\Document\BuildingSchema.cs` — added the spatial accessor (see decisions).
- `Editor\Sources\BuildingStore.cs` — additions only: `LoadUnderground`,
  `ImportModelFiles` (plus a private `CopyIn` helper).
- `Editor\Tests\BuildingEditorTests.cs` — registered the 7 suites after
  `document.shipped`.

Not changed (and why): `README.md` was left alone — the Objects API is documented by
XML doc comments on the public members, and a README section was optional, not part of
D1–D4. Formats, Viewport, Ui, App and all read-only inputs were never touched.

## Verification

All commands run from `src\BuildingEditor`.

1. `dotnet build Editor\WorldOverhaul.BuildingEditor.csproj --nologo`
   → exit 0, `Build succeeded.`, **0 Warning(s), 0 Error(s)**.
2. `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj --nologo`
   → exit 0, `Build succeeded.`, **0 Warning(s), 0 Error(s)**.
3. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test --game-root "C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev"`
   → exit 0, **35/35 checks, 0 failed, 0 skipped**. The seven new suites all PASS:
   `objects.spatial`, `objects.snap`, `objects.connections`, `objects.assemblies`,
   `objects.markers`, `objects.underground`, `objects.shipped`.

Salient self-test lines:

```
PASS objects.spatial
objects: unknown spatial kind 'mystery'
PASS objects.snap
PASS objects.connections
PASS objects.assemblies
PASS objects.markers
PASS objects.underground
NOTE objects.shipped: 496 files, 13399 markers, 3061 connections, 1533 assemblies
PASS objects.shipped
35/35 checks, 0 failed, 0 skipped
```

The `objects: unknown spatial kind 'mystery'` stderr line is the expected one-time
unknown-kind report from `SpatialSpec.From` — the spatial test deliberately feeds
`{"kind":"mystery"}` to assert the null path.

### D2 — markers case count

`tools\nmf_viewer\tests\markers.test.js` has **60** static `check()` assertions
(sections 1–5), not 61 as the brief's D2 states. The 63 total `check(` occurrences in
the file are those 60, plus the 2 `check(false, …)` calls inside the section-6 shipped
round-trip loop (covered here by `objects.shipped`, not `objects.markers`), plus the
`function check(condition, message)` definition itself. All 60 static cases are ported
to `objects.markers`; compound `a && b && c` checks were decomposed, giving 79
individual `Check.*` assertions in C#. **No case was non-portable.** The JS helpers map
to their C# equivalents: `IniModel.render(directive)` → `document.Render(edit)`,
`schema.tokens.X` → `Schema.Token(name)`, `schema.enums` → `Schema.Enums`.

### D3 — shipped fidelity

`objects.shipped` iterates every `media_soviet\buildings_types\*.ini`, every
userbuildings file, and the fixture: **496 files** parsed without exception, and
**13399 markers / 3061 connections / 1533 assemblies**. Writing each marker's points,
each connection's coordinates, and each assembly's values back *unchanged* leaves the
file byte-identical (the "unchanged value keeps the line verbatim" rule: compare parsed
values, never re-format an untouched line). For comparison, `document.shipped` reports
the same 496 files with 24175 directives.

### D4

No file outside `src\BuildingEditor` was changed. The read-only inputs
(`tools\nmf_viewer`, `media_soviet\workshop_wip\9000000042`, `media_soviet\buildings_types`,
`media_soviet\buildingeditor`) were only read.

## Decisions for Fable

1. **Spatial accessor name**: `BuildingSchema.SpatialOf(string name)` → `SpatialSpec?`
   (`Editor\Document\BuildingSchema.cs:82`), implemented as
   `SpatialSpec.From(Token(name)?.Spatial)`. I chose the schema-level accessor rather
   than a lazily-parsed `Spatial` property on `TokenSpec`.
2. **`LoadUnderground` return type**: returns `UndergroundModel?`, not `LoadedBuilding?`
   as the contract sketch had it. `UndergroundModel` wraps the parsed NMF model, its
   world `Bounds3`, and the two resolved paths — strictly more useful for the P3-T2
   viewport layer than a whole `LoadedBuilding`.
3. **`ImportModelFiles` return type**: returns `(string NmfPath, string MtlPath)` (the
   resolved destinations) rather than `void`, so the caller can consume the copies
   without re-deriving the basenames.
4. **Error-string nuance**: the "only one model" message in `BuildingStore.LoadUnderground`
   is emitted as `"Only one underground model is supported."` (with a trailing full stop);
   the brief listed it without the period. Tests assert the code's actual string. The
   other three messages match the brief verbatim.
5. **No README section** was added (optional in the ownership list; API is documented via
   XML doc comments). Flag if you want one.

No JS rule was left ambiguous in a way that affects behaviour; the one place I hardened
beyond the oracle is defensive: `ConnectionModel.ParseRaw` and `AssemblyModel.Parse` now
skip a trailing `$CONNECTION_*` directive that has no coordinate lines (the oracle never
produces such input, but shipped files contain trailing connection directives without
their coordinates, which the raw scanner must not treat as out-of-range).

## Resume checkpoint

None — the bundle is complete and verified. Ready for Fable's review and the D4 snapshot
comparison.
