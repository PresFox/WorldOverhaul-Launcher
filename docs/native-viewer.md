# Native C3D viewer

[Photograph a vehicle on a road or track](native-viewer-stills.md) · [Generate model and road sheets](native-viewer-sheets.md)

[Scene XML and map editor](native-viewer-scenes.md) · [Live scene commands and limits](native-viewer-scenes.md#drive-a-scene-from-an-editor) · [Playback commands](native-viewer-playback.md#drive-an-editor-preview)

The Building Editor and launcher asset editors share `WorldOverhaul.NativeViewer.exe`. The Windows x64 helper loads the selected game's `C3DDLL64.dll` and media. It can supply a live editor view or run a capture from the command line. Leon maintains the viewer and its Building Editor integration. [Viewer commands and examples](../NativeViewer/README.md)

## What the viewer owns

- **Scene editor and heightmaps.** [Paint and preview a scene](native-viewer-scenes.md#edit-a-scene-on-the-map) with terrain, water, buildings and rail signals. Raise or lower the ground, or level it to the centre height of the first click. Plant mixed forests and straight rows, then clear individual trees with a brush. The viewer supports 50,000 trees. Draw single or paired roads and railways with the wheel to steer. Upgrade a section by clicking it. The editor limits rail bends by class and groups nearby parallel tracks into one level crossing. NativeViewer also reads [grayscale heightmaps and water levels](native-viewer-scenes.md#import-terrain-in-xml) directly from scene XML.
- **Road junctions.** Draw into or across another road to create a T or X. Click its map marker to enable traffic lights and choose the active approaches. In older scenes, click **T+** or **X+** to convert existing roads.

- **Road sheets.** The PNG shows twelve views in three columns and four rows. Material and lighting details stay in the companion JSON. [Add `--enable lines`](native-viewer-sheets.md) for solid white outside lines and a dashed centre line. Use `--marker <file.mtl>` to test a paint material while keeping the catalogue widths and dash spacing.

- **Raised rail.** [Place monorail and maglev guideways](native-viewer-scenes.md#raise-a-monorail-or-maglev) over roads, buildings and rail lines. Set the beam height and choose support positions. The [example](../NativeViewer/tests/guideway_scene.xml) includes four moving trains and a truck.

- **Films.** Press F9 to [record the 3D view with sound at 30 FPS](native-viewer-scenes.md#record-a-live-preview) or [render a film from a script](native-viewer-scenes.md#render-a-film). A camera can zoom, move between keys, aim at a moving vehicle or follow it. Trains can carry separate lists of wagons and use individual acceleration and braking rates.

- **XML scenes.** [Build and play a scene](native-viewer-scenes.md) with a world, roads, railway lines, buildings, junctions, level crossings, moving vehicles and walking citizens. [Join straight sections and bends](native-viewer-scenes.md#join-straight-sections-and-bends) by ID. The viewer reads the same scene from `--scene` and `loadScene`.
- **Vegetation.** [Place grass and trees](native-viewer-scenes.md#place-grass-and-trees) in XML scenes. Set a tree's exact position or scatter a grove and grass across circular or rectangular areas. The viewer uses the installed tree catalogue and seasonal grass textures.
- **Fixture lighting.** Named NMF parts, mounted lamps, live turns, group commands and simulated power share the existing world-light input. [Fixture example and commands](#fixture-lighting)
- **Vehicle definitions.** [Open a vehicle script](native-viewer-playback.md#open-a-vehicle-script) with `--vehicle` or `loadVehicle`. The same loader assembles the trainset, trailer, resource loads and effects for playback and model sheets. Use `getVehicleScript` to inspect a definition without replacing the preview.
- **Editor playback.** An optional frame clock drives trucks and trains along prepared lanes, tracks or explicit paths. Each scene vehicle has its own native movement clip, particle emitters, wheels, bogies and one live C3D sound event where the vehicle provides them. [Playback commands and moving examples](native-viewer-playback.md)
- **Junction inspection.** The catalogue editor opens on a four-way junction. Choosing an element frames a placed pole and head or signpost and sign face. The camera fits their transformed model bounds at the current viewport aspect ratio. Reset view and catalogue thumbnails use the full junction overview.
- **Models and scenes.** The helper renders NMF models with game materials, lighting, shadows and water. Road, footpath, rail and bridge previews use the launcher's copy of the infrastructure geometry and catalogue readers. Use these same commands for draft and saved definitions so changes in surface, accessories or width are visible as they will be saved. [Native support](../NativeSupport/README.md)
- **Building terrain and editing.** The plain, coast, mountain and border islands retain their heightmap edits for the viewer session. The helper supplies the building scene and camera. The Building Editor owns XML interpretation, component selection, undo and saving. It projects routing guides against the displayed frame so a click can select a bay or place a waypoint. [Building Editor routing](../BuildingEditor/README.md) · [Terrain presets](../NativeViewer/README.md#water-and-terrain-presets)
- **Material comparison.** The same helper photographs a road at dawn, day, dusk and night. For an NMF and MTL pair, it takes ten daytime views and one right-side night view. A named road comparison produces twelve full-resolution PNGs, a contact sheet, per-frame metadata and the material and light reports. The reports distinguish the C3D readbacks from the calibrated luminance the road sheet uses for bloom. Keep the game root, graphics settings, material, camera and phase with comparison evidence. [Capture commands and metadata](../NativeViewer/README.md#generate-a-road-or-model-sheet)

## Building site placement

On a building map, `getBuildingSite` takes centre `x` and `z`, square grid
`size` in metres and optional `yaw` in degrees. Positive yaw turns +X toward
−Z. For a cursor on the Building Editor's overhead map, set `projected` to
true and supply the ray's intersection with sea level. Pass the displayed
camera's world position in `eyeX`, `eyeY` and `eyeZ`. These default to
(0, 1600, 0) for the full map. The viewer finds the terrain beneath that
cursor first. Omit the flag for an existing world position.

The site picker uses a zero-size grid to locate the terrain under the wheel
pointer. It changes the native camera position and field of view to render
the visible 250–4000 m span at 2048 × 2048. Each frame carries its own
projection for placement, the grid and the terrain requirement overlays.

The reply gives the resolved `x`, `z`, mean dry height `y` and `landSamples`.
The viewer samples equal-area cell centres at about one metre spacing, up to
256 × 256 cells. Water and positions outside the heightfield contribute
nothing. With no dry samples, `y` is zero. The editor applies the user's
height offset after sampling and rotates the model about its authored origin.

## Fixture lighting

On a building map, `pickBuildingTerrain` checks the current terrain, including
dig edits, independently of models and guides. Supply the displayed near-plane
point `x,y,z` in world metres and a unit direction `dx,dy,dz`. A successful
reply includes `hit: true`, world position `x,y,z` and upward normal
`nx,ny,nz`. The optional positive `radius` in metres checks eight points
around a fixture base. Water, missing support and deviations over 1 cm from
the fitted plane return `hit: false`. The editor checks the building mesh
first and uses this command only when the ray misses it.

A generic building in `replaceModelInstances` accepts an absolute
`emissiveMaterial` path. The viewer switches the main mesh to that material
as the game's window lighting comes on. Supply an optional `emissiveModel`
path for a separate window mesh on a whole building. These use the same
night rendering as XML scene buildings. Both paths appear in `getState`
when supplied.

The viewer checks `WO_WORLD_LIGHT_CONTRACT` in each composed Core shader.
It requires contract 7. If the marker is missing, invalid or different, the viewer reports the
effect and versions on standard error and draws that surface without world
lights. Compatible surfaces keep their lighting. `worldLights.rowContract`
reports 7 and `worldLights.rejectedShaders` lists rejected
effects. The Building Editor shows a warning when the list is nonempty.
Run the game once with WorldOverhaul, load a map and reopen the editor to
use the refreshed shaders. Only Core writes its cache.

Set `"farLamp": true` on a free or mounted lamp for up to 1 km reach.
Supply strength from 0 to 300000 for a far lamp or 0 to 12000 for an ordinary
lamp. The viewer uses this strength directly for colour and reach. For spots
and rectangular beams, texel 4.w holds `sqrt(max(1, π / solidAngle))`.
Point lamps have a gain of 1. Core divides the squared distance in the
falloff by this gain, so narrower beams stay brighter within the same reach.
Shadow projection still uses the lens near plane.

The first 16 far lamps use the shared list in the last row of the 256 × 129
grid texture. They occupy no ordinary cell slots. Additional far lamps use
ordinary cells and the ordinary strength limit. The Building Editor applies
the fixture size and era limits before sending these extra lamps.

Free and mounted lamps can blink. These fields work in a lamp definition
and in `setWorldLightGroup`.

| Field | Default | Meaning |
|---|---|---|
| `blinkPeriod` | 0 | Seconds per full cycle, from 0.05 to 3600. Zero keeps the lamp steady. |
| `blinkOn` | 0.5 | Fraction of the cycle spent on, greater than 0 and at most 1. |
| `blinkPhase` | 0 | Starting point in the cycle, from 0 up to but excluding 1. |

For two alternating lamps, give both a period of 1 second and leave
`blinkOn` at 0.5. Set the second lamp’s `blinkPhase` to 0.5.
The viewer measures elapsed seconds independently of the hour of day.
During controlled playback it uses the frame number divided by the frame
rate, so pausing, seeking and recording keep the flashes in sync with the shot.
In an on-demand preview, `captureEditorFrame` can return `nextBlinkSeconds`.
The Building Editor uses this delay to refresh a stationary view at the next
blink without resending the fixtures. Controlled frames omit this field.

Pass this JSON to `--world-lights` or send it with `command` set to
`replaceWorldLights`. The example uses the late pan-and-tilt spotlight.
Paths in a file resolve beside the JSON. Live commands take absolute paths.
The [Building Editor](building-editor.md#worldlight) resolves its selected
catalogue era, applies the size and era limits and sends the current fixtures
with `buildingId` set to `building` on all editing tabs. An empty outer
`lights` array prevents double lighting from the saved file.

When opening a generic model or an XML scene directly, the viewer reads
`building.ini` beside the model or render configuration. It resolves
`$FIXTURE` from the installed version 2 catalogue and reads the strength
limits from `config/worldlight/settings.ini`. An XML `building` can set
`era="old"`, `"mid"`, `"late"` or `"default"` for its fixtures. A building
with several meshes gets one set of lights. As in worldLight, only the first
emitter shines on a building. The INI form `$BLINK 2 0.5 1` uses seconds
for the cycle, duration and delay. The corresponding JSON fields are
`blinkPeriod: 2`, `blinkOn: 0.25` and `blinkPhase: 0.5`.

```json
{
  "fixtures": [{
    "id": "tower", "model": "custom.nmf", "material": "material.mtl",
    "position": {"x": 0, "y": 12, "z": 0},
    "parts": [
      {"id": "mount", "node": "mount"},
      {"id": "rotate", "node": "rotate", "parent": "mount",
       "pivot": {"x": 0, "y": 0.095, "z": 0}},
      {"id": "pan", "node": "pan", "parent": "rotate",
       "pivot": {"x": 0, "y": 0.4321, "z": 0}, "turn": {"pitch": 40}},
      {"id": "light", "node": "light", "parent": "pan"}
    ],
    "lights": [{
      "part": "light", "shape": "spot", "coneAngle": 50,
      "position": {"x": 0, "y": 0.4321, "z": 0.153},
      "direction": {"x": 0, "y": 0, "z": 1},
      "colorSrgb": {"r": 255, "g": 215, "b": 145}, "strength": 100,
      "apertureRadius": 0.12,
      "group": "YARD", "needsPower": true, "mode": "night"
    }]
  }]
}
```

Set `buildingId` on a fixture to follow a generic model instance, or use
`@model` for the main generic model. Position and rotation are then local
to that building. Standalone fixtures use world metres and can set
`mirrored: true` to reflect local Z. Attached fixtures inherit the building
transform. A missing building hides its fixtures until it returns.

Declare parents before children. Each building can carry up to 256 lamps including 64 modeled fixtures,
each with up to 64 nodes. The scene limit is 4096 nodes. A part can
override the fixture's model and material. Use an exact drawable node name
or omit `node` for the entire mesh. Keep those two uses of a mesh separate.
Positions are in the parent's model space. Pivots, lamp positions, directions
and up vectors are in the selected mesh's rest space. Rotation and turn use
yaw, pitch and roll in degrees. Positive pitch tilts a +Z beam down.

By default every part blocks light except the exact part named by that lamp's `part`.
Set `"noShadows": true` on a lamp to skip all shadow pictures for it. Terrain
blocking still uses the configured heightmap test. The face count in texel
6.y is zero in this case, one for ordinary spots and rectangular lights,
and six for ordinary point lights.
A lamp without a binding uses fixture coordinates and skips no blocker.
A missing binding suppresses the lamp and increments `worldLights.missingBindings`.
Use `shadow: true` on a part to also cast a sun shadow.
[Point, spot and rectangular beam fields](../NativeViewer/README.md#world-lights)

### Mounts and moving heads

Use `hostId` on a fixture for an XML building, road, rail, footpath, planted
tree or viewer model instance. On a segment, `hostStation` is the distance
in metres along the centreline from its start, defaulting to halfway.
Local +Z follows the curve, +X points right and +Y points out of the surface.
Elevated tracks use the deck height and slope. On a tree, local zero is the
trunk base. For a tree planted by a grove use its grove ID and one-based
index, for example `pines:1`. The following fixture puts a light 2 m to the right of a track
and 4 m up, 20 m along it. Replace `track` with the segment ID.

```json
{"fixtures":[{"id":"platform","hostId":"track","hostStation":20,
  "position":{"x":2,"y":4,"z":0},"parts":[],
  "lights":[{"shape":"point","bulb":true,"mode":"always","strength":20,
    "colorSrgb":{"r":250,"g":190,"b":85},"position":{"x":0,"y":0,"z":0}}]}]}
```

Attach a child with `parentFixture` and optionally `parentPart` on a later
fixture. The child follows the named parent node. A lamp's `part` specifies
which node carries it. Set `attachedBlocks: true` for the housing to cast
its own shadow, or `ignorePart` to skip a different node of the same fixture.
An empty `ignorePart` restores the default.

On a part, `spinRpm` runs from −600 to 600. The default axis is local +Y,
the default pivot is the part pivot and the initial angle is zero. Override
them with `spinAxis` and `spinPivot` XYZ objects and `spinPhase` in degrees.
Use `axisVector` for a single fixed turn about an arbitrary axis.
Rotation and blinking share the playback clock, including pauses and seeks.
For example, send `{"command":"setFixtureTurn","fixture":"tower","part":"rotate","spinRpm":6}`.

### Bulbs and cables

Use `bulb: true` on a point light with strength up to 50. Bulbs skip shadow
pictures and terrain tests. A lit bulb has a visible coloured spot. An
optional `glowRadius` from 0 to 0.5 m lights nearby surfaces with an extra
glow. Bare building bulbs use `$FIXTURE NONE` and zero extra glow.

```json
{"lights":[
  {"shape":"point","bulb":true,"mode":"always","strength":10,"wire":7,
   "position":{"x":-2,"y":14,"z":0},"colorSrgb":{"r":255,"g":130,"b":40},
   "wireThickness":0.02,"wireColor":{"r":55,"g":45,"b":35}},
  {"shape":"point","bulb":true,"mode":"always","strength":10,"wire":7,
   "position":{"x":2,"y":14,"z":0},"colorSrgb":{"r":255,"g":180,"b":75}}
]}
```

The same positive `wire` number connects lamps in input order, first the
free lights and then the fixtures. Even an off lamp anchors the cable.
Each span uses its starting lamp's `wireColor` in sRGB bytes and
`wireThickness` in metres (0.002 to 0.1, default 0.01). Zero removes a
lamp from a string.

In `worldLights`, `buildingFixtures` and `skippedFixtures` report saved
placements and skips during catalogue resolution. The scene limit is
4,096 created lamps, including lights supplied directly. `bulbEffects` lists the
loaded Core shaders with bulb support. `publishedBulbs` is included in
`published`. The separate bulb grid holds up to 4,096 bulbs and 128 per
4 m cell. Check `bulbOverflowCells` and `bulbTableTruncated` for overflow.

### Live lighting commands

```jsonl
{"id":1,"command":"setFixtureTurn","fixture":"tower","part":"rotate","turn":{"yaw":35}}
{"id":2,"command":"setWorldLightGroup","group":"YARD","mode":"always","strength":4,"blinkPeriod":2,"blinkOn":0.25}
{"id":3,"command":"setWorldLightPower","powered":false}
```

A turn replaces all three angles, with omitted axes set to zero. Group edits
apply `mode`, `colorSrgb` or linear `color`, `strength`, `needsPower`, `farLamp`,
`noShadows` and the blink fields to all matching lamps at once. Omitted
blink fields keep their values. When clearing `farLamp` on a group with strengths above 12000, supply
a valid ordinary strength in the same command.
Group names accept up to 63 letters, digits and underscores, ignoring
ASCII case. Power can target a `buildingId` or reset all buildings and fixtures.
As in Core, a power cut affects power-dependent lamps only while it is dark.
Free world lights ignore power. Replacing the lighting scene resets overrides.

## Development direction

The bridge type editor sends the staged deck, pillar and side-wall assets to
`setBridgeAssetPreview`. The native viewer builds the crossing with the
Infrastructure span planner. Its two dry banks meet the ends of the deck, and
the riverbed determines the depth of each pillar stack. Straight road bridges
use primary spans with secondary pieces at the open ends. Curved types follow
an arc of secondary sections and use the installed road-bridge smoothing
setting. The catalogue thumbnail uses the same scene as the editor.

Use the same C3D helper for standalone captures and embedded previews. Keep building selection and edits in the managed editor, and use the viewer for rendering, camera state and frame capture. Compare renderer changes against matching game captures using the same camera, phase, graphics settings and material. Road sheets use the mid era and grow season and report measured and adapted luminance for each pose. [Frame capture and comparison commands](../NativeViewer/README.md#generate-a-road-or-model-sheet)

## Verification history

| Date and installation | What was verified |
| --- | --- |
| October 2026, previous Dev | The standalone viewer rendered textured terrain and sky through C3D and shut down after a bounded run. [First native smoke check](../NativeViewer/README.md#first-milestone-validation-2026-10-29) |
| November 2026, previous Dev | Island captures checked the ocean horizon, excavation and camera changes. A hidden C3D footpath run widened a draft from 3 m to 5 m while retaining its lamp spacing. [Ocean checks](status/NativeViewer.md#building-island-ocean-and-horizon-2026-11-19) · [Footpath checks](status/NativeViewer.md#footpath-definition-editor-2026-11-21) |
| November 2026, previous tester | The mud-road material sheet contained twelve 2560 × 1600 PNGs with matching frame metadata. The lighting row shared the same phase across poses, while luminance was measured for each pose. [Material and lighting checks](status/NativeViewer.md#material-and-lighting-column-2026-11-26) |
| December 2026, previous Dev | A writable garage with 32 bays exercised component selection and placement in the native scene. The edited INI and legacy XML reopened with the saved coordinates. [Garage check](status/BuildingEditor.md#editing-legacy-components-in-the-viewer-2026-12-02) |
| 5 December 2026, `_WODEV/gameDev`, C3D 1.2.0.9 | The deployed viewer supported mesh picking, cut height and orbit in the Building Editor. The border-island test also exercised terrain digging and reset. All 12 mud-road shots on both 1.2.0.9 and 1.1.1.13 returned identical measured luminance for matching poses, applied the bloom correction and verified restoration of the original adapted luminance. |

The x64 `RelWithDebInfo` helper installed in `gameDev/WorldOverhaul/include` matched the executable in `build/native-viewer/RelWithDebInfo` by SHA-256. The paired sheets, capture metadata and Building Editor interaction log from the compatibility check are in `_WODEV/build/native-viewer/checks/c3d-1.2.0.9-fixed-20261205-142655/`. [Development build](../README.md#development-build-in-_wodev)

For another C3D build, check the exported interfaces and the frame readbacks used by the comparison. Wine/Proton graphics compatibility also remains unverified. [Compatibility notes](../NativeViewer/README.md#compatibility)

The [historical status archive](status/NativeViewer.md) retains the original commands, build hashes, capture locations and limitations for each dated check.
