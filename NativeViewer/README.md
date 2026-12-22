# Native C3D viewer

Standalone Windows x64 C++ helper using the installed `C3DDLL64.dll` exports.
No game process, injection, hooks or fixed-address function calls. The launcher
road editor hosts this engine-backed viewport through the existing command channel.

The viewer reads `enhancedVisuals` from the selected game's
`WorldOverhaul/config/core/settings.ini` at startup. With `enhancedVisuals=1`
it uses installed Core scenery from `WorldOverhaul/vfx/core/enhanced` for
terrain textures, sky textures and weather lighting, including seasonal
weather variants. This applies to editor previews and material sheets.
Reopen the viewer after changing the setting.

The viewer reads graphics options from the selected installation's
`media_soviet/config.ini`. Missing integer settings come from
`media_soviet/config_default.ini`. Editor views and material sheets use the
same settings for terrain detail and draw distance, shadow quality, material
texture quality, VSync, depth of field, anti-aliasing, ambient occlusion and
particles. The caller still sets the viewport and screenshot dimensions.
The game’s FXAA setting (`GRAPHIC_AA -1`) uses a single-sampled HDR render
target. On this D3D11 backend, requests for multisampling (2 or higher) also
use FXAA so HDR readback and depth-based effects remain available. The viewer
records that fallback in its engine log.

## Generate a road or model sheet

Run the installed viewer from PowerShell in the game directory. It prints the
absolute path of the completed sheet and exits.

```powershell
$viewer = '.\WorldOverhaul\include\WorldOverhaul.NativeViewer.exe'
$mtl = '.\media_soviet\paths\road1_nolines.mtl'
& $viewer --road $mtl --name asphalt | Write-Output
& $viewer --road $mtl | Write-Output
& $viewer --road $mtl --enable lines --out .\marked.png | Write-Output
& $viewer --road $mtl --marker .\marker.mtl --out .\custom-paint.png | Write-Output
& $viewer --road $mtl --no-divider --name asphalt_undivided | Write-Output
& $viewer --road $mtl --no-lights --out .\asphalt_without_lamps.png | Write-Output
$building = '.\media_soviet\buildings'
& $viewer --model "$building\firestation.nmf" "$building\firestation.mtl" --out ".\previews\Fire station.png" | Write-Output
$wagon = '.\media_soviet\trains\russian_vagon_covered'
& $viewer --model "$wagon\main.nmf" "$wagon\material.mtl" --out ".\previews\Wagon.png" | Write-Output
```

Road PNG sheets show only twelve views in a grid. The columns show the plan,
three-quarter and grazing views. The rows show dawn, day, dusk and night.
An unnamed sheet is 1920 × 1600 with 640 × 400 views. Use `--enable lines`
to add solid edges and a dashed centre. The viewer reads each marking's DDS
directly from the installed markings catalogue and uses the road shader.
The supplied MTL controls the lane surface.

To test a paint material, use `--marker <file.mtl>` with `--road`. It enables
the lines automatically and also works with `--enable lines` in either order.
The first submaterial supplies all three painted strips. The catalogue still
sets the width, offsets and dash spacing. The road shader uses slots 0, 1
and 2 for diffuse, specular and bump. Missing specular or bump slots use the
standard blank maps. Use `$TEXTURE_MTL` for files next to the MTL.

Both standalone and named sheets record the loaded paint material and its
actual texture bindings in `frames[].roadLayout.markerMaterial` when you supply
an override. The top-level `material` still describes the pavement.

For a named road comparison, the viewer saves twelve 2560 × 1600 lossless PNGs in
`WorldOverhaul\comparison\<name>\` beneath the selected game installation.
Filenames follow `viewer_<pose>_<phase>.png`, using `plan`, `three_quarter`,
and `grazing` with `dawn`, `day`, `dusk`, and `night`. The same folder gets
`viewer_sheet.png`, a 1920 × 1920 grid of 640 × 480 centre crops.
Each PNG has a matching JSON file. Two additional reports use the game's
comparison layout. `viewer_material.json` lists the loaded material and bound
textures. When the comparison name matches a card in the selected installation's
road identity ledger, it also includes the card's main and sub IDs.
`viewer_light.json` groups the twelve captures by phase and pose, including
lighting, shader inputs, post effects and HDR luminance. Unavailable simulation
fields and uninitialized texture memory dimensions are JSON null.
A rerun replaces both reports and all thirteen image and metadata pairs together.
The folder can also contain `game_*.jpg` reference shots and older viewer JPEGs.

For a model sheet, pass the NMF and its game MTL as two adjacent filenames.
The viewer takes eight ground-level views in daylight, one from each corner,
side and end. Front is local +Z and right is local +X. Two roof views look
down at 45° and 90°. The eleventh picture uses the same right-side camera at
night. Each pose fits the model's bounds. The viewer applies the named
submaterials in the supplied MTL. To open the interactive viewer, use
`--model <file.nmf> --material <file.mtl>`.

For a model with a `script.ini` beside the NMF declaring `$TYPE VEHICLETYPE_*`,
the viewer uses the native vehicle shader and mirrors X once during mesh load,
as the game does. The vehicle's own origin sits at ground level. For a loose
vehicle export, add `--model-shader vehicle` to the sheet or frame command.
Use `--model-shader generic` to force the building convention. Model sheet
JSON records the selected `modelShaderProfile` and `mirrorX`.

Model sheets and unnamed road sheets write one PNG and a matching JSON file.
Pass `--out "D:\previews\asphalt.png"` to choose a new PNG filename.
`--output` works the same way. Use either spelling once, or omit both for a
unique file in `%TEMP%\WorldOverhaul\surface-previews`. Named road comparisons
use their own output folder and cannot combine `--name` with either spelling.
For a model, `--out ".\previews"` writes `<model-name>_sheet.png` in that
folder. The viewer creates missing parent directories. Choose a new filename for each
capture. Relative paths are resolved from the calling directory. The installed viewer finds
the game automatically. For a separate build, pass `--game-root <game directory>`.
On failure the command writes the reason to standard error and exits with code 1.
The output option controls the PNG and JSON. Each engine start refreshes
`c3d-viewer.html` beside the executable. Overlapping viewers keep their log
entries separate. If the cache and executable are on different volumes or
hard links are unavailable, the viewer updates the log on exit.

For a single frame, open the JSON with the same filename stem as the PNG.
For a sheet, its JSON contains the loaded `material` and one record per
rendered camera view in `frames`. Model sheets also record the absolute NMF path in `model`.
Camera views use `sheetRow` 1–4 and `sheetColumn` 0–2 on both types of sheet.
The first road view is at the top left. Only model sheets have a texture row above it.
Road frames include `roadLayout` with the sample dimensions and all strips in
definition order. Each strip records its kind, width, lateral centre offset,
material, rotation, longitudinal repeat distance and starting texture phase.

Each record identifies the camera, phase, sun or moon, and active weather file.
The fields shared with the game's diagnostic capture use the same names.
`light` contains the directional light, fog, particles, clouds and FX/SFX.
`shaderFloats` and `shaderVectors` hold the active named shader inputs.
`fade` gives the target file and blend factor during a transition.
`post` includes middle gray (the exposure key), bloom, bright-pass settings and
the volume-fog switch. On supported C3D builds, `measuredLuminance` and
`adaptedLuminance` in that block are read from the frame's two HDR textures.
Unavailable GPU readings are JSON null. The `weather` block records the endpoint files.
Each frame's `graphics` block records the effective terrain and shadow settings,
native post-effect switches, depth texture format and HDR color sample count.
These details are also present in the sheet manifest.

Road sheets calibrate the adapted luminance used by the bloom bright pass for
each pose and phase. The twelve multipliers come from matched captures of the
15 opaque test roads. During a corrected shot, `post.nativeAdaptedLuminance`
records C3D's adaptation history, `post.adaptedLuminanceMultiplier` records the
applied factor, and `post.adaptedLuminance` is the input used for bloom. The
matching `viewer_light.json` HDR entry and the sheet show this last value.
The frame reports `post.adaptedLuminanceCorrectionStatus` as `applied` after
verifying the corrected input on the GPU. If the native backend cannot apply
the correction, the frame records the reason, the requested factor and an
applied multiplier of 1.
Warmup, live previews and model sheets use native adaptation. The engine
continues to derive exposure from the measured luminance.

For an in-memory editor capture, pass `"includeLighting": true` to
`captureEditorFrame` or `captureFootpathIcon` to get the same record in
`captureMetadata` alongside the frame sequence.

On model sheets, the black header lists the first submaterial’s diffuse, specular and ambient RGBA
values and its specular power as written in the MTL. An omitted setting reads
`Not set`. The first row shows the diffuse, specular and normal maps used by the first
submaterial, with their filenames and original aspect ratios. An empty slot
reads `Unassigned`. Road sheet JSON records the native fallback textures for
omitted specular and normal slots. Both commands support native
texture paths and paths relative to the MTL.

Model sheets are 2000 × 2370 pixels with three columns. The final tile lists
measured and adapted luminance for all eleven views. The matching JSON retains
the full material and lighting data.

For road sheets, see the JSON for material values read from C3D, bound texture
paths, GPU formats, sizes and mip counts. Each view records its own lighting
and luminance.

Road and model sheets use the mid era and grow season for every view, including warmup.
Their flat terrain uses the RoadShots save's exposed-soil layer across the full
ground plane. The native terrain material pairs `tiles_normal/burma_dirt2.dds`
with `tiles_normal/grass1bump.dds` in Grow. C3D draws it through
`default_terrain.ini` using `EditorTexture` in clear, stable lighting.
Each named phase samples the game's moving sun or moon at the cycle date below.
That date also controls the clear-weather preset and streetlight darkness.

| Phase | Viewer cycle date | Light | Direction (X, Y, Z) |
|---|---:|---|---|
| Dawn | 9.50 | Sun | (0.69458, 0.13250, 0.70711) |
| Day | 1.75 | Sun | (0.00000, 0.70711, 0.70711) |
| Dusk | 6.50 | Sun | (−0.68089, 0.19078, 0.70711) |
| Night | 8.25 | Moon | (0.00000, 0.70711, 0.70711) |

Road and model sheets render five frames after each lighting change and ten
after each camera move, then capture the next frame. The in-game comparison tool
requests the same waits. C3D meters the entire view and adapts over elapsed frame
time. The surrounding terrain, sky, lights and preceding camera view can all
change how bright the same road looks.
For individual captures, use `--phase dawn`, `--phase day`, `--phase dusk` or `--phase night` with the
normal viewer command. For an open viewer, send a JSONL request such as
`{"id":1,"command":"setPhase","phase":"dawn"}`. The managed client also exposes
`SetPhaseAsync(NativeViewerDayPhase.Dawn)`. The reply to `getState` includes the
selected name in `lighting.phase` and the exact position in `lighting.cycleDate`.

Model sheets use the mesh's authored UVs and scene lighting. The road cameras show
plan, three-quarter and grazing views. By default, every road phase shows the mid-era Moscow
single streetlights from the road editor’s lights catalog. The 120 m road has
six opposing pairs on the outer lane edges, spaced 20 m apart. The poles are
4.85 m from the centreline by default and 4.6 m away with `--no-divider`.
The first and last pairs stand 10 m from the ends. The catalog supplies each pole’s model,
material and light points. The pole models use the game's roadside model pass
in `default_perpixel2.ini`, including `BumpDecalCascadeShadow` with active
detail-4 shadows. The fixtures have power throughout the capture,
and the active game lighting controls their glow and light on the road.
Each road frame reports the scene darkness used to draw the streetlight ground
effect in `streetlights.groundLightDarkness`. It is 0 at dawn, day and dusk,
and 1 at night.

Use `--no-lights` with a standalone or named `--road` material sheet to remove
the poles, lamp glows and pools of light from all four phases. The native sun,
moon, sky and HDR exposure remain active. Each frame records
`streetlights.powered` as false, empty `poles` and `lights` arrays, and the
current phase's ground-light darkness. Combine `--no-lights --no-divider` to
photograph two adjoining sample lanes under ambient and directional light alone.

The default road sample is straight and level, 120 m long and 9.7 m wide.
Its A→B heading is 90° (world +X). For an in-game comparison, pass the measured
road heading in degrees from +Z toward +X, e.g. `--road-heading 93.38` for
the tester mud road. The camera and streetlights follow the road while the
sun retains its world direction. Two unmarked 4.6 m lanes flank a 0.5 m divider
using the catalogue's `asphalt_lane` material. The outer lanes use the supplied
MTL. All three strips use the bundled WorldOverhaul road shader.

| Definition index | Strip | Distance from centreline, left to right | Starting V phase |
|---:|---|---|---:|
| 0 | Sample material | −4.85 m to −0.25 m | 0 |
| 1 | Asphalt divider | −0.25 m to +0.25 m | 0.618034 |
| 2 | Sample material | +0.25 m to +4.85 m | 0.236068 |

Each strip covers one texture width. U is the signed distance from the road
centreline divided by that strip's width. V advances along A→B and repeats every
`strip width × DDS height / DDS width`, using diffuse slot 0 of the first
submaterial. If DDS dimensions are unavailable the repeat is 1 m. Both axes wrap.
Consecutive strips sharing a material alternate between 0° and 180°. A different
divider material starts a new run, so both sample lanes keep their original
orientation. Selecting the divider's own asphalt produces rotations of 0°, 180°
and 0°. For a half turn, the shader samples at `(1 - U, 1 - V)` after applying
the phase and derives the normal-map axes from the turned UVs.

Pass `--no-divider` to a named or standalone `--road` material sheet to place
the two 4.6 m sample lanes directly against each other. The road is centred and
9.2 m wide. Lane 0 extends from −4.6 m to the centreline and uses phase 0 at
0°. Lane 1 extends from the centreline to +4.6 m and uses phase 0.618034 at
180° because the adjacent lanes share the same material.

The surface elevation follows the selected game's
`WorldOverhaul/config/infrastructure/builder_constants.ini`.

## Road users and preview fog

Road examples read the selected ContentRoot's `config/core/settings.ini` era
ranges. Trucks, powered trams and trolleybuses are filtered by their native
script's availability **start year**; the end year does not move an older design
into a later era. Model and authored skin vary deterministically. Native DLC
horse carts include the joint and horses. An unavailable kind is omitted with a
diagnostic, without substituting a newer design. Native vehicle metadata has a
bounded 30-second cache; the configured year ranges are reread on each road load.

Citizens use `vfx/core/citizens/citizens.json` and Core's production look resolver,
including weighted model/material combinations, age/sex and seasonal winter
meshes. They keep stable identities and geometric ground anchors between seasons.
Three seasonal sets are prepared with the road; `setSeason` replaces only the
model-instance selection, retaining the camera, road geometry, viewing era and
clock. Default uses Core's eras-off root looks; road editors initially view Mid.
Native/local/folder asset roots remain distinct. The offline preview has no
workplace, so workplace-conditioned branches are skipped with Core diagnostics.
The current catalogue uses MTLs; direct DDS looks are omitted by this preview.

Pedestrian-enabled lanes target one person per 10 metres, with stable uneven
spacing, occasional pairs and both directions. Shared lanes keep them at the
outside road edge. Placement reserves the ground footprints of props, lamp
bases, tree surrounds, vehicles and other citizens; it tries nearby gaps or shows
fewer people. Tree canopies may overhang. All three seasonal body extents must fit.

`--preview-fog` opts into native camera-depth fog, off by default for other hosts.
The road editor enables it. It protects the road and nearby content and follows
native time/weather fog colour. Runtime control uses:

```json
{"id":1,"command":"setPreviewFog","enabled":true,"length":200,"width":20}
```

Omitted dimensions retain the current area; road loads update its dimensions.
`getState.previewFog` reports the option. Managed hosts have `PreviewFog` on
`NativeViewerOptions`/`NativeViewerViewport` and `SetPreviewFogAsync` on the client.
The native lighting getters/setters scope the density/power override to a render
frame and restore native values afterwards. Nearly vertical views retain native
fog because ordinary depth fog cannot form a ring around a horizontal road.

## Responsibilities

- `main.cpp`: standalone/child window, command dispatch, input and isolated terrain working copy.
- `CommandServer`: bounded JSON-lines IPC over redirected standard pipes.
- `EngineHost`: C3D device, resource managers, export access and lifetime.
- `TerrainScene`: camera, native terrain, weather lighting, sky and post-processing.

Scenes borrow the host; they release native resources before the host shuts down.
Keep editor-specific assembly and selections out of the engine host. Future scene
types can reuse it without inheriting terrain or editor UI. The external protocol
controls the scene without exposing native C3D pointers to the parent process.

## Native infrastructure shader profiles

The helper selects the installed compiled effects; it does not reimplement their
shaders. `--model-shader generic|infrastructure|sleeper|vehicle` selects the standalone
model profile. `loadModel` accepts the same optional `shaderProfile` field.
Both commands detect a vehicle from its sibling `script.ini` when the profile
is omitted. Otherwise the default is generic (`default_perpixel`). Infrastructure,
sleeper and vehicle use `default_perpixel2`, including the native shadow and
winter variants. For assemblies each instance still specifies its own
`shaderProfile` and `mirrorX`.

Hosts can submit complete assemblies through the existing command channel:

- `replaceModelInstances { instances: [...] }` replaces only model instances.
  Each entry has `id`, absolute `model`/`material` paths, optional `position` and
  `rotation` vectors, `mirrorX`, `shaderProfile`, and optional
  `seasonalMaterials: {grow,harvest,winter}` paths. Positions are absolute world
  metres and rotations are radians. `clearModelInstances` empties the collection.
- `replaceSurfaceLayers { layers: [...] }` replaces only submitted surfaces.
  Each layer has `id`, absolute `material`, optional `materialIsTexture`, optional
  `textureRotationDegrees` (0/90/180/270), `shaderProfile`, `vertices`, and
  triangle `indices`. `clearSurfaceLayers` empties this collection.
- Vertices have `x,y,z,u,v` and optional `normalX,normalY,normalZ`,
  `tangentX,tangentY,tangentZ`, `alpha`. Defaults are up normal, X tangent and
  alpha 1. Supply the real normal/tangent frame for rail faces and wire ribbons.
  UVs are passed directly to C3D. Wire shaders require complete ribbon geometry
  and authored atlas UVs; they do not construct wires from centreline points.

| Surface profile | Native technique (dry / winter where applicable) |
|---|---|
| `road` | `BumpBias` / `BumpBiasSnow` |
| `bridgeDeck`, `railBallast` | `Bump` / `BumpSnow` |
| `railTrack` | `BumpRailTrack`, native fade 100-110 m |
| `railRibbon` | `BumpDistanceClip`, native fade 60-70 m |
| `railWire` | `BumpRailWires` |
| `wire` | `BumpWires`, native normal-directed depth adjustment |

The infrastructure mesh profile supports mirrored and winter/shadow variants.
Its ordinary solid shadow caster is `DepthNoAlpha`; mirrored instances use
`ShadowMirror`, which additionally honors alpha. Sleeper meshes use
`BumpDistanceClip`/`BumpDistanceClipWShadow` (100-110 m) and reject mirroring:
the native effect has no matching mirrored distance-clipped technique.

Vehicle meshes use `BumpEnviro` / `BumpEnviroWithShadow`, with the active
lighting's ENV cubemap on slot 7, `glass.dds` on slot 8 and night-dependent
`EMISSIVE_Window`. Diffuse alpha describes windows rather than cutout holes.
Their solid shadow caster is `DepthNoAlpha`. For `mirrorX`, the native mesh
loader bakes the reflection and correct winding; drawing and picking do not
mirror it a second time. The public state retains the requested `mirrorX`.
Water reflections retain this glass effect with the viewer's reflected node
setup; that combination is a viewer adaptation, not a verified native vehicle
water-reflection path.

Rendering puts biased road strips before generic/sleeper meshes and
infrastructure/vehicle structures, then metal rail profiles/wires, non-biased
deck/ballast surfaces, then fading flat ribbons. Layers of the same pass retain
submission order. Native noise, shadow maps and winter terrain-mask resources
are bound for the techniques which use them. The viewer loads Core's staged
Infrastructure road effect from the selected game. Its dry `Bump` and `BumpBias`
passes sample the diffuse, specular and tangent-space normal maps from material
slots 0, 1 and 2. Editor previews and road sheets use the effect regardless of
Core's enhanced scenery setting.

Malformed submissions reject before publication. Successful manual collection
replacements clear the source road association so an era reload cannot overwrite
a caller-owned assembly. The other collections remain available for composition.
`getState` reports `modelShaderProfile`, `modelInstances` and `surfaceLayers`.
Managed `NativeViewerClient` exposes typed profiles, vertices, instances and
replacement/clear methods. This provides rendering support; complete railway
and bridge definition-to-geometry builders are separate from these commands.

## World lights

The viewer reads the selected installation's compiled effects in
`WorldOverhaul/cache/core/shaders` at engine startup. That includes the road
effect Core prepares for Infrastructure. After a Core shader refresh, restart
the viewer to pick up the new effects. The viewer never writes to that cache.
It checks the C3D 1.2.0.9 and stock effect fingerprints, generated text,
compiled files and lighting variables. Unsupported or incomplete installations
can still preview assets with stock effects. For roads the fallback uses the
installed Infrastructure source when available. These fallbacks have no
world lights. The viewer ships no copies of the lighting or road shaders.

Generic models and scene buildings read catalogue fixtures and older
shape-based lamp blocks from `building.ini`. The Building Editor sends
the current fixtures including unsaved edits. Lights follow their host,
including rotating heads. See [mounts and moving heads](../docs/native-viewer.md#mounts-and-moving-heads)
and [bulbs and cables](../docs/native-viewer.md#bulbs-and-cables).
Buildings and seasonal tree meshes block light, using the material's alpha
cutout. Vehicles, bridge models and roadside poles receive light in the main pass.
Existing road lamp glows and projected decals keep their own settings.

With current Core effects, hills block world lights. The viewer samples the
live C3D heightmap, so cutting into a hill changes which surfaces a lamp can
reach. At startup it reads two settings from `WorldOverhaul/config/core/settings.ini`.

| Key | Values |
|---|---|
| `worldLightTerrainBlock` | `1` enables blocking (default), `0` disables it, `2` shows blocked rays in red and clear rays in green. |
| `worldLightTerrainTaps` | Maximum height samples per ray. Defaults to 8, clamped to 2–16. |

Core's `wo_default_water.ini` adds lamp glints to the river and ocean surface
in the main pass, including weather transitions. Core controls the glint
colour, falloff and wave response. Reflection and refraction passes stay
unlit. Older caches retain stock water and skip blocking on effects that
lack the height inputs.

For a controlled preview, pass `--world-lights <file.json>` on a model or road
sheet, or on a regular viewer command. IPC accepts the same payload with
`command` set to `replaceWorldLights`. An explicit list replaces the authored
lights for the session. An empty list turns them off. An invalid replacement
leaves the previous list in place.

```json
{
  "lights": [
    {
      "shape": "point", "mode": "night",
      "position": { "x": 4, "y": 13, "z": 0 },
      "color": { "r": 1, "g": 0.65, "b": 0.32 },
      "strength": 45
    }
  ]
}
```

Coordinates are world metres. Flat preview ground is at Y = 10. Use
`colorSrgb` for integer RGB channels from 0 to 255 or `color` for linear RGB
from 0 to 1. Strength runs from 0 to 12000 for ordinary lights.
Set `"farLamp": true` for up to 300000 strength and 1 km reach.
The [shared far list](../docs/native-viewer.md#fixture-lighting) holds 16 lamps.
Strength sets the colour and reach of `sqrt(strength / 0.3 - 1)` metres.
At or below 0.3 the lamp goes dark. Narrowing a spot or rectangular beam
slows its falloff while preserving its reach. Omit `range`
for new lights. A legacy positive range of up to 200 metres sets the strength
to `min(12000, 0.3 * (range² + 1))` on import.
`night` follows the viewer clock's darkness. `always` also lights daytime
frames and `off` skips the lamp. A `spot` requires a `direction` XYZ vector
and `coneAngle`. A `rect` requires `direction`, a nonparallel `up` vector,
`horizontalAngle` and `verticalAngle`. Angles are full angles in degrees
between 0 and 180, exclusive. For a finite lens, give a spot its
`apertureRadius` or a rectangular light its full `apertureWidth` and
`apertureHeight` in metres. The distance falloff starts at the lens.

Set `"blinkPeriod": 2, "blinkOn": 0.25` for half a second of light every two
seconds. Use `blinkPhase` to stagger lamps, measured in fractions of a cycle.
The [blink settings](../docs/native-viewer.md#fixture-lighting) follow the
playback clock during a recording. A zero period keeps the lamp steady.

Set `"noShadows": true` on a lamp to skip shadow pictures. Terrain still blocks
the beam when terrain blocking is enabled. The viewer requires Core shader
contract 7 for world lights.
If `worldLights.rejectedShaders` lists older effects, run the game once with
WorldOverhaul, load a map and restart the viewer.

Inspect `worldLights` in `getState` or each captured frame's JSON. It reports
the requested and published counts, whether lighting was armed in the last
draw, the effects in use, caster counts and any error. The preview rebuilds
lamp depth maps when the scene changes. Atlas capacity and the eight-light
limit per grid cell can affect dense scenes. Underground previews disable
world lights. `terrainMode` reports the last draw's active blocking mode,
or zero when no compatible receiver has a live heightmap. `terrainTaps`
reports the configured sample limit. Look for `default_water.ini` in
`effects` to check whether Core's water effect loaded.

## Water and terrain presets

`--terrain <preset>` selects the landscape at startup.

- **Flat** uses dark brown exposed soil across the full level terrain at Y=10 m. Water starts disabled.
- **River:** north-south (Z direction), 60 m between the nominal waterlines at
  X=-30 and X=30, a -4 m bed and banks rising to Y=10 m. Water defaults to Y=0.
- **Coast:** a straight north-south shoreline at X=0, land west (negative X)
  rising to Y=10 m and water east (positive X) above a -6 m bed. Water defaults
  to Y=0.
- `bridge` places the river across the bridge alignment with dry approaches.
- `building-plain`, `building-coast`, `building-mountains` and `building-border` are islands in a
  4,000 × 4,000 m sea at Y=0. The distant ocean fades into the sky. The editable
  heightmap covers the central 2,000 × 2,000 m, including a 500 × 500 m level building area.
  The plain and mountain sites sit at Y=50 m, and the coastal site sits at Y=4 m with
  a straight 300 m stretch of shoreline. The border site uses the plain island with a
  straight national border through the origin along X and Soviet emblems on its southern side.
  The outdoor camera uses the game's 1–25,000 m projection. Terrain visibility
  follows the configured draw distance.

`--water` enables water, `--no-water` explicitly disables it, and
`--water-level <metres>` enables it at a specified absolute world height.
Explicit startup overrides are applied after the terrain preset. Runtime commands:

```json
{"id":1,"command":"setTerrainPreset","preset":"river"}
{"id":2,"command":"setWater","enabled":true,"level":0}
```

Selecting a preset applies its default water settings; a later `setWater`
override survives resize. Water levels must be finite and within -1000..1000 m.
`getState` returns `terrainPreset` and `water: {enabled,level}`. Both `getState` and
`setTerrainPreset` return `groundElevation` for placing the building and editing guides. The managed API
provides `NativeViewerTerrainPreset`, nullable startup `NativeViewerWater`,
`SetTerrainPresetAsync` and `SetWaterAsync`.

On building presets, `digTerrain` accepts viewport pixel coordinates `x` and `y`, brush
`radius` in metres, and positive `depth` in metres. It lowers the heightmap beneath the
cursor. `resetTerrainEdits` restores the current landscape. Both commands return a
boolean `changed`. The viewer retains edits for each preset until its session ends.

Terrain changes use the native height texture, collision/normal regeneration and
quadtree rebuild, so the 1 m camera floor follows the real river/coast shape.
Only the viewer's working terrain is changed. Installed assets remain intact.
Road loading leaves the chosen terrain intact. Submitted object/mesh positions
remain caller-owned absolute coordinates; terrain changes do not reposition them.

Water uses `C3D_WATER` with the game's `waterriver` resources and `default_water`
effect, native bump/shore-foam, reflection/refraction target lifecycle and final
surface rendering before postprocessing. Reflection includes terrain and model
instances. The native asset's refraction flag decides whether a separate scene
refraction pass is required. The current wire/surface layer and forest callbacks
are not submitted to the water reflection pass. Native water level changes work,
but the terrain's shoreline/refraction shaders retain absolute sea-zero
assumptions: the provided river/coast presets use Y=0 for consistent shoreline
appearance. Water is hidden in underground mode; its state is retained.

The native preview terrain is finite. Low-angle coastal views can expose a seam
at its distant edge: the installed heightmap sampler wraps U/V, and opposite
coast edges have different elevations. No supported native sampler override was
found. The central shoreline and collision shape are verified; this is not an
infinite coastline or a claim of complete live-game visual parity.

## Embedding and commands (protocol 1)

Start one helper per viewport, redirect stdin/stdout/stderr, and supply the host's
native container HWND as an unsigned decimal string:

```text
WorldOverhaul.NativeViewer.exe --stdio --parent-hwnd 123456 --width 800 --height 500 --game-root "C:\...\SovietRepublic_Dev"
```

The helper creates a borderless `WS_CHILD` window inside that HWND. Without
`--parent-hwnd` it remains a standalone window. The helper exits when its parent
window/process disappears, its input pipe closes, or `shutdown` is accepted.
Camera interaction remains in the viewer. `--camera-mode Free|Off|Orbit|ZoomOnly|point-orbit|center-orbit|Ground` selects startup behaviour; `setCameraMode` changes it live. Keyboard control activates on scene hover while the editor is foreground; no click is required. The complete lower overlay band pauses camera input. `--model` and `--material` load an NMF/MTL pair; `--interactive` enables scene-click events.

Messages are UTF-8 JSON objects, one per line. Read stdout continuously; diagnostic
text is not written there. The initial event is:

```json
{"event":"ready","protocol":1,"hwnd":"123457","capabilities":["ping","getState","setCamera","moveCamera","setEnvironment","resize","setInput","shutdown"]}
```

Requests require a nonnegative integer `id` (at most `2^53-1`) and a `command`.
Replies repeat the ID with `ok:true`, or `ok:false` and an `error` string. Parse
errors have `id:null`. Unknown/invalid commands reject without terminating the
viewer. Startup failures emit `{"event":"error","error":"..."}` and exit 1.

| Command | Fields | Result |
| --- | --- | --- |
| `ping` | none | `protocol:1` |
| `getState` | none | `camera`, `environment`, `width`, `height`, `inputEnabled`, `embedded` |
| `setCamera` | all of `x,y,z,yaw,pitch` | Sets absolute camera position and angles in radians |
| `resetView` | none | Restores the current content's initial framing without changing lighting, era or camera mode |
| `setRoadEra` | `era`: `default`, `old`, `mid`, `late` | Reloads the current road's era assets, preserving camera and road length; rejects when no road is loaded |
| `moveCamera` | optional `forward,right,up,yaw,pitch`, default zero | Relative local-axis movement and angular deltas |
| `setEnvironment` | optional `terrain`, `sky`, `shadows` booleans; `weather`: `day`, `sunset`, or `night` | Changes only supplied environment fields |
| `resize` | integer `width,height`, each 16–8192 | Recreates owned native rendering resources while preserving camera/environment/input |
| `setInput` | `enabled` boolean | Enables/disables viewer keyboard interaction |
| `shutdown` | none | Replies successfully, then closes |

```json
{"id":1,"command":"setCamera","x":-15,"y":10,"z":15,"yaw":2.35619449,"pitch":-0.12}
{"id":2,"command":"setEnvironment","weather":"sunset"}
{"id":3,"command":"setInput","enabled":false}
{"id":4,"command":"getState"}
```

State uses `camera:{x,y,z,yaw,pitch}` and
`environment:{terrain:true,sky:true,shadows:true,weather:"day"}`. Position values are bounded
to +/-1,000,000; pitch is bounded to [-1.5,1.5] radians. Commands execute on the
render thread. A resize initialization failure returns an error and closes the
viewer, rather than rendering with partially recreated engine objects.

`--startup <file.jsonl>` runs the same commands, in order, before showing the
window and emitting `ready`. Startup replies may precede `ready`; the first
invalid startup command aborts initialization. Startup files are limited to
1 MiB/1024 lines (64 KiB per startup line). Live commands are limited to 4 MiB per line and 32 commands
per frame. Output is queued with a bound; a stalled/disconnected consumer causes
the helper to close instead of blocking the render thread indefinitely.

The C# integration lives in `BuildingEditor/Editor/NativeViewer`: the client
starts the helper and correlates requests; the Avalonia viewport owns the native
container and helper lifetime. Existing editor pages are not switched over by
this reusable-control addition.

## Build and run

Use the launcher's existing CMake/MSVC x64 toolchain, with `RelWithDebInfo`:

```powershell
cmake -S WorldOverhaul/src_launcher/NativeViewer -B WorldOverhaul_build/native-viewer -A x64
cmake --build WorldOverhaul_build/native-viewer --config RelWithDebInfo
```

Double-click the helper inside the installation, or supply an absolute game installation:

```text
WorldOverhaul.NativeViewer.exe --game-root "C:\...\SovietRepublic_Dev"
```

Free: WASD moves horizontally, wheel dollies along the view, middle-drag looks around.
Orbit: A/D circles the model bounds centre, W/S adjusts elevation (0�70 degrees with terrain clearance), wheel changes distance. Off disables user controls. Shift increases Free movement speed.

Escape closes. `--frames 120` runs a bounded smoke test and suppresses failure
dialogs. Native diagnostics are written beside the executable. Initialization
errors also go to `native-viewer-error.log` beside the executable.

### Hidden C3D frame capture

`--capture-frame` reads the native C3D colour render target before presenting
the final frame of a bounded run and saves it as a lossless PNG. It requires
`--frames` greater than zero and a new `.png` path in an existing directory.
Use `--hidden` to capture with the viewer window hidden.

```powershell
WorldOverhaul.NativeViewer.exe --hidden --frames 3 --capture-frame "C:\captures\road-night.png" --road "C:\...\road_asphaltside.ini" --road-length 60 --camera-mode Free --lighting night --game-root "C:\...\SovietRepublic_Dev"
```

Each viewer session stages terrain under the selected game's `WorldOverhaul/cache/nv-terrain/<pid>-<tick>`.
C3D generates its collision data there. Island scenes use the 2048-sample game heightmap and other
previews use the 512-sample editor map. The viewer removes its session directory on normal exit.
Game engine/media assets remain in the selected installation and are not bundled.
The helper temporarily uses the game root as its own process working directory,
matching native short relative paths; the launcher's working directory is unaffected.
Native terrain loading has a 128-byte filename buffer, so excessive logical paths
are rejected before entering the engine.

## First milestone validation (2026-10-29)

- RelWithDebInfo x64 build and matching PDB produced.
- 120-frame runtime smoke test exits with code 0, including native cleanup.
- Captured and inspected the deployed viewer: textured terrain and native cloudy sky render.
- Installed terrain files' SHA-256 values remain unchanged across the final smoke test.
- Deployed executable hash matches build output in `_Dev/WorldOverhaul/bin/tools`.
- No game launch or injection, and no clean/tester installation changes.

That initial terrain-only milestone used an empty depth input. Current model,
road and forest shadow support is described under Game rendering below. Water,
production editor integration and Wine/Proton validation remain outside this pass.

## Compatibility

The first implementation uses the verified x64 layouts for C3DDLL64 SHA-256
`65FCB6845C3CB7C25A22121F25904A855EA88657E31A3B50A15ADAC26E231516`.
Named exports do not guarantee layout compatibility with other engine versions.
The x86 ModelViewer supplies the reference call sequence, not x64 struct offsets.
Wine/Proton compatibility requires its own runtime test; using the launcher's
existing language/toolchain alone does not establish graphics compatibility.

## Model, markers and events

The managed viewport accepts `CameraMode`, model/material paths and `Interactive`
options, plus four independent bottom overlays:

| Visibility property | Control |
| --- | --- |
| `LightControl` | 24-hour clock / sun slider, in 15-minute steps |
| `SeasonControl` | Grow, Harvest and Winter buttons |
| `EraControl` | Old, Mid and Late buttons |
| `ResetViewControl` | Reset view button |

All four are bindable Avalonia properties, default to `false`, and can change while
the viewport runs. Hiding a control preserves its selection and the native scene.
The glass-styled groups use separate popup windows above the child renderer, leaving
scene input available between them. The equal-height panels sit at the bottom,
with Time left, Reset right, and equal gaps between visible groups. They wrap when
necessary; hiding a group closes its popup and reflows the others.
Panels follow viewport visibility, not window activation: native camera focus and
an inactive host do not hide them. They are ordinary owned windows, so other
applications can cover them. Opening a panel places it immediately above its
owner, below any covering window; hiding or minimizing the host hides it too.

```csharp
viewport.LightControl = true;
viewport.SeasonControl = true;
viewport.EraControl = false;
viewport.ResetViewControl = true;
```

Set `TimeOfDay = 9.5f` in viewport startup options to start at 09:30; it takes
precedence over `Lighting`. The native helper and demo also accept `--time 09:30`
or `--time 9.5`. Without an explicit time or named phase, the legacy `--lighting`
option starts Day at noon and Night at midnight.
`NativeViewerClient.SetTimeOfDayAsync(15)` changes the clock to 15:00 at runtime.

The game uses a 13-date lighting cycle. The viewer maps 00:00, 06:00, 12:00,
18:00 and 24:00 to cycle dates 8.25, 9.25, 1.75, 6.25 and 8.25, advancing
linearly between adjacent anchors through the wrap. This places midnight at the
moon's highest point, 06:00 in dawn light, noon at the sun's highest point and
18:00 in dusk light. Both arcs stay above the horizon. Shadows and specular
highlights follow that direction. The visible sun and moon are in the game's
sky textures. The viewer uses the game's clear-weather transitions and its
separate darkness value for streetlights and vehicle windows.

`getState` reports `timeOfDay`, the direction read back from C3D in
`sunDirection`, and the underlying cycle date, preset pair, blend and darkness
in `lighting`.

Seasons select the catalogue's
grow, harvest or winter material on seasonal road accessories and the corresponding
native tree and terrain seasons. Ordinary props retain their material.
The native scene remains responsible for camera interaction and picking.

Additional commands (same request/reply envelope):

| Command | Fields |
| --- | --- |
| `setCameraMode` | `mode`: `Free`, `Off`, `Orbit`, `ZoomOnly`, `PointOrbit`, `CenterOrbit` |
| `loadModel` | `model`, `material`: asset paths |
| `clearModel` | none |
| `setDaylight` | `value`: 0 (day) through 1 (night) |
| `setTime` | `hour`: decimal hours, 0 through 24; 24 wraps to midnight |
| `setPhase` | `phase`: `dusk`, `dawn`, `night`, or `day`. Samples the corresponding native date directly. |
| `setSeason` | `season`: `grow`, `harvest`, `winter` (initially `harvest`) |
| `setInteractive` | `enabled`: boolean |
| `addPrimitive`, `updatePrimitive` | `primitive`: full marker state |
| `removePrimitive` | `objectId`: caller ID |

Marker state has `id`, `type` (`sphere` or `box`), `position` and `rotation`
(`x,y,z`, radians), `dimensions` (`x,y,z`, full extents), `color` (`r,g,b,a`,0..1),
`visible`, `pickable` and an optional `depthTest` (defaults to true). Set
`depthTest` to false for an editor guide drawn over the finished scene. With
`pickable` also false, clicks pass through the guide to the underlying object.
Updates replace the full marker state. IDs are stable
and unique within the viewport. Dimensions and positions use model world units.

Interactive clicks emit independent events:
```json
{"event":"click","button":"left","x":200,"y":100,"hitKind":"primitive","objectId":"lamp-1","worldPosition":{"x":1,"y":2,"z":3}}
```
`hitKind` is `primitive`, `model`, `terrain` or `empty`; no hit has null position
and ID. Camera drags do not generate clicks. The managed viewport dispatches
callbacks on its UI thread. No continuous hover stream is generated. Native `controlTip` events carry `tip: orbit|slide|ground`; the managed viewport shows brief top-centre guidance with the existing control styling. Orbit and slide hints occur once per viewer lifetime, ground guidance on each entry. Early events are buffered until subscription.

## Verification state (2026-10-29)

Native RelWithDebInfo and managed demo build successfully. Camera policy CTest
passes. API runtime smoke passed on Windows for startup JSONL, Free/Off/Orbit
input, model loading, daylight, marker CRUD/picking, resize and shutdown before
final path/temporary-file hardening. The final hardening build succeeded.
Managed popup visibility was observed; complete model/material/daylight visual
verification is still outstanding. Wine/Proton has not been tested.

Do not run the window-based API smoke or demo without renewed user permission:
the user stopped desktop-interacting tests. No tester deployment or game launch
was performed. Source/build-only checks may continue.

## Underground view and billboards

`--underground` or `setUnderground {enabled:true}` enables the native-style
underground pass. It uses underground.ini lighting and Render2 backdrop, draws
viewer content, then overlays normal terrain/sky at22% using native RenderFinal.
The ghost surface does not block picking. The loaded model is treated as the
subject of the underground pass; no game world/utility registry is loaded.

`addBillboard` and `updateBillboard` take a full `billboard` object with `id`,
`texture` path, `position`, `width`, `height`, `color` RGBA, `visible`, `pickable`
and `depthTest` (default true). `removeBillboard` takes `objectId`. IDs are shared
with primitive IDs. Click events return `hitKind:"billboard"` and that ID.
These are native C3D camera-facing textured quads. Picking covers the whole quad,
including transparent pixels. Depth-disabled billboards render on top; otherwise
nearer scene geometry occludes them.

Set `style:"lampGlow"` and optional `strength` (default1) for native additive
lamp glow (`LookLightRGB`, type2). An empty/omitted texture uses the active
weather's LIGHTS texture. RGB, opacity, dimensions and strength are configurable;
strength0 hides it. Lamp glow requires depthTest=true. It remains selectable by
ID and works in underground mode. It is a visible glow, not a terrain-lighting
source, and does not automatically switch off during daylight. The host controls
visibility/strength. The native non-smooth glow path needs no depth texture.


Underground and billboard additions compile; 98 literal C3D exports were verified
against the installed DLL without loading it. They have not been runtime or
visually tested, respecting the user's desktop-interaction restriction.

## Additional startup options

- `--camera-start top`: optional exact top-down camera centred on the model, or the scene origin without a model. Omission keeps the existing framing. Explicit startup `setCamera` commands take precedence.
- `--camera-mode ZoomOnly`: wheel dolly only; keyboard movement and middle-button rotation are ignored. `Zoom only` is also accepted when quoted.
- `--camera-mode point-orbit`: click a visible scene hit to set the pivot; left-drag orbits it, wheel zooms and WASD is ignored. A click below the drag threshold still emits the normal selection callback when `--interactive` is enabled.
- `--camera-mode center-orbit` (also `CenterOrbit`): left-drag orbits the screen-centre target; wheel changes distance. A/D pans camera and target together, while W/S is ignored. Inward road zoom recentres the target across the main road while preserving its panned position along the road. Road pan limits use the main surface bounds, excluding branches and accessories: zooming in opens more horizontal travel, and a full-width fit closes it. The target remains at least 1 m above terrain, allowing a level view with 1 m camera clearance. Elevation spans 0–90 degrees. Startup/reset top framing and preserved-view reloads retain the centred target without a first-gesture snap. Clicking without dragging still selects normally. The existing road zoom-out cap follows viewport resizing. A/D panning requires road surface bounds; ordinary model viewers retain their existing mouse orbit behavior.
- `--camera-mode Ground`: eye cursor, mouse look and WASD at 1.70 m above terrain. Both ground and orbit camera cursors become arrows below the overlay control line; camera input and scene clicks stop there, including gaps between controls. Hovering the scene activates input without bringing background applications to the foreground.
- `--lighting day|night`: initial native lighting, default `day`, independent of whether the lighting overlay is shown.
- `--underground`: starts with underground rendering enabled; omitted means off.

Top is an initial pose, independent of mode. Orbit remains limited to 70 degrees when the user subsequently rotates or zooms; use ZoomOnly or Off to retain a vertical view. PointOrbit keeps the camera at its exact top pose until a left drag moves it, rotates the camera position and view together so the clicked hit does not snap to centre, stops at the horizon and rejects moves below terrain plus 1m clearance. Picking reuses native terrain/model collisions and the existing road/primitive tests. A miss leaves the camera unchanged and clears the previous pivot. The orbit cursor is confined to the scene client area; managed overlay controls retain their normal cursors.

Native and managed builds, console camera tests and all 99 literal native export references verified offline. No windows were opened for these additions; visual validation remains pending.

## Ground illumination

Use existing addBillboard/updateBillboard/removeBillboard commands with style `groundLight` (managed `NativeViewerBillboardStyle.GroundLight`). Empty texture selects the game's `lamp_decal.dds`; width/height specify full footprint dimensions in metres (diameter = twice lamp radius). Position X/Z is below the lamp; position Y is a minimum surface height, normally zero. The layer samples two native terrain heights/normals and places one tilted additive quad 0.3 m above their average, using NormalNoMaterialAdd/type4 and the native 0.375 alpha factor. Colour and strength are per patch. This is a surface effect, not a dynamic light; it does not conform to every terrain triangle or automatically detect arbitrary model surfaces. Patches are excluded from picking. The host controls visibility/strength, including daytime disabling.

The lamp-night JSONL example now includes a patch below each lamp. Native build is in WorldOverhaul_build/nv-ground/RelWithDebInfo; the previously opened viewer is unchanged. Compilation/export checks are not visual confirmation.
`nNight preview scales native SUNAMBIENT RGB to 25% and SUNDIFFUSE RGB to 40%, through native lighting getters/setters after loading the night endpoint. Source weather and emissive values remain untouched. tests/prepare_lamp_preview.py reads lamp colour (RGB/255), strength (default1), offsets and radius (ground diameter2r) from the selected flat lights catalogue entry and writes example startup JSONL. Lamp-head sprite size remains1.2m because it is distinct from ground radius. Regenerate JSONL after catalogue changes. Latest verification output: WorldOverhaul_build/nv-night. No visual validation of this brightness adjustment yet.

## Straight road preview

Startup: `--road <definition.ini> --road-length 250 --road-era default` (250m is the default in the native CLI and managed options).

When pedestrian crossing is permitted, the preview includes crossings at one-third
and two-thirds of the road. Each divider receives a short transverse footpath at
those stations, built with the production footpath geometry probe. Its width
matches `ROAD_MARKING_CROSSING_WIDTH`; its material comes from the nearest
non-divider pedestrian lane, falling back to the nearest ordinary surfaced lane.
The shared road elevation and native surface offset are retained.

Repeated objects whose ground footprint obstructs a divider passage are omitted
from the preview, with 0.15m clearance. Rotated and mirrored barrier/prop extents
are checked, rather than just their placement origins. Lamps reserve their bases;
trees reserve both their trunks and surrounds, and the tree and surround are
omitted together. Overhead lamp arms and tree canopies may overhang the path.
Other repeats keep their original positions and spacing. Disabling crossings
restores the omitted instances. These are preview-only changes: they neither
rewrite object placements nor grant vehicle crossing permission.

Optional `--content-root <WorldOverhaul-like directory>` selects an isolated root containing config/infrastructure and vfx/infrastructure; game-root still supplies C3D and native fallback assets. Do not combine --road and --model.
Runtime commands: `loadRoad` with definition (absolute path), era (default/old/mid/late), length (1..1000m); `clearRoad` removes the road and its repeated instances/effects. Managed options/viewport expose Road, RoadEra, RoadLength, ContentRoot; client provides LoadRoadAsync/ClearRoadAsync. getState includes road path. Road layer clicks return layer IDs.

Road previews include sparse direction arrows and static native examples of the
permitted road users: trucks, trams, trolleybuses and citizens facing both ways.
Pedestrian-only lanes have no preview arrows. Citizens use three native male and
female meshes with four outfits; narrow/shared lanes retain a slimmer native
pose with three outfits. These are static poses, not animated pedestrians.
Model instances accept an optional positive uniform `scale` (default 1), applied
through the native node transform and also used for bounds and picking. Native
workers2 meshes use scale 0.1. `getState.modelInstances` includes their asset paths,
position, rotation, scale and mirror flag.
General vehicle lanes use three contrasting native rigid trucks with distinct
cab/load silhouettes. Stable lane offsets stagger examples across adjacent lanes.
Arrows and vehicle noses follow the authored lane direction, including a road
whose lanes all specify reverse travel. The initial horizontal view maps A-to-B
to the right and definition lane order from top to bottom. These editor aids are
not written to definitions or generated road icons, and do not simulate traffic.
Optional missing example assets are skipped. Vehicle models use the game's X
mirroring; placement follows the road surface and excludes overhead wires.
Actor IDs start with `road_traffic_lane_<zero-based index>_`; clicking them selects
their lane in the road editor. Arrow layer IDs start with `road_direction_lane_`.

For unsaved editor previews, `loadRoad` also accepts optional `sourceDefinition`
and `preserveView` fields. Store the draft in a private cache and pass its absolute
path as `definition`; pass the original logical path under `config/infrastructure/roads`
as `sourceDefinition`. The existing registry parser reads the cached text and
resolves its identity and local assets relative to the logical source. The source
file need not exist yet, so this also supports new drafts. No source files are
written. Startup equivalents are `--road` plus `--road-source`; managed options
provide `RoadSourceDefinition`. `getState` returns both paths.

With `preserveView:true`, the first road still frames normally; later reloads keep
the current camera and update Reset view's bounds. `setRoadEra` retains the cached
draft and logical source, so changing era does not revert unsaved edits. Managed
`SetRoadEraAsync(string)` accepts `default`, `old`, `mid` and `late`. Road clicks
return hit kind `road`, layer ID `road_layer_n`, and world coordinates with X
across the road (centred on zero) and Z along it.

With `--camera-start top`, a road preview fits its full main-surface length across the viewport using the horizontal field of view at the current aspect ratio. The top-down camera centres on the road, presenting it horizontally (yaw -pi/2), with definition lane order running top to bottom and A_TO_B pointing right. The 250m road endpoints meet the left/right edges; contextual branches and props do not enlarge the framing. Reset recomputes this overview and exits Ground mode. Resizing refits an unchanged overview and updates the reset pose; manually adjusted views remain preserved. The former width-based 10m/20m margins no longer apply. Standalone CLI road/top startup defaults to 1100x350 unless `--height` is supplied; other viewer starts keep their existing dimensions.

The production experimental catalogue/definition reader and existing road geometry builder prepare a flat centreline. Native C3D renders foundation/surfaces/overlays/markings with authored materials. Repeated mesh instances include authored placement, rotation, spacing, mirroring and light parameters. Terrain uses native SetTerrainHeight(0) on the viewer's working terrain only. Road light effects fade from sunset to night. Scene resources and instances survive resize; source assets remain untouched.

Current _Dev runtime catalogues predate the production parser (missing integer eraSupported). Do not silently migrate them. An isolated current-format fixture at WorldOverhaul_build/nv-road/road-demo contains a two-lane road, dashed centre marking and repeated lights using copied real assets. The copied lamp recipe uses the source side-streetlight's actual lamp parameters. Definition: config/infrastructure/roads/custom/demo/demo.ini.

Verification output: WorldOverhaul_build/nv-road/RelWithDebInfo and WorldOverhaul_build/nv-road-managed. Both builds pass; two CTests pass; actual-asset fixture yields 4 layers, 208 triangles, 4 instances, 4 lights; 125 native export references verified. No road window has been launched, so shader/material appearance, native buffer drawing and interactive picking remain visually unverified. Production editor pages remain unchanged.


## Game rendering (2026-10-30)

The viewer uses the native high-detail `default_terrain` / `EditorTexture`
technique, native DDS/MTL loading and HDR exposure/tonemapping. Its required noise,
season-transition and emission-fallback textures are bound as in the game.
Season buttons select the native ground materials, including snow in Winter.
The earlier extra night darkening has been removed: day, sunset and night retain
native lighting and post-processing values. The preview clock is still a fixed
24-hour clock, independent of the game's calendar and weather simulation.

Native `C3D_SHADOW` builds a four-cascade 4096-pixel atlas. Existing model and
forest geometry casts shadows; terrain, roads, models and trees receive them.
Mirrored models select the matching native reversed-culling techniques.
Selection primitives and lamp-effect billboards are not shadow casters. Runtime
weather, rain and accumulated road snow are not simulated.

`setEnvironment` accepts optional `shadows` (default true). The managed client's
`SetEnvironmentAsync` has a compatible overload accepting that flag. Resize
preserves the flag, scene, season and camera, and recreates native targets.

The private terrain copy uses the normal game's physical texture repeat size.
Its ground is at world Y=10m, above the normal shader's hardcoded shoreline-mud
band. `getState.groundElevation` reports this baseline. Road surfaces, road props,
lights and standalone models are placed on it; standalone model framing and
picking include that translation. API camera, tree, primitive and billboard
positions remain absolute world coordinates: use the reported baseline when
placing ground-relative objects. All camera modes and direct camera commands
keep at least 1m above the actual native terrain height.

Native auto-exposure depends on the entire image; bright snow changes the
apparent road brightness without modifying its MTL. Visual comparisons should
allow exposure to settle and match scene/camera/lighting. This is native viewer
validation, not a claim of pixel equality with a running game. Source assets are
unchanged. Current isolated native build: `WorldOverhaul_build/nv-game-render`.

## Optional road junction scene (2026-11-04)

`--road-junctions` and `loadRoad`'s optional `junctionScene:true` add two junctions
to the road preview. The option defaults to false and is retained by
`setRoadEra`. The managed compact road editor enables it for ordinary roads;
footpaths and bridges keep their existing previews.

The selected road remains one intact 250-metre host. A T junction at one fifth
uses the era-selected reference road with a yield approach. An X junction at
four fifths uses its era-selected definition on both sides, with traffic
signals. Each branch retains its own definition, surfaces,
lanes and roadside content. Host layout edits rebuild the shared production
topology, cuts, curved openings, paint and control placements. Missing required
reference roads/assets reject the candidate scene and retain the previous one.

The geometry comes from the production road-builder derivation and CPU render
preparation seam; the viewer supplies its own native C3D resources and upload.
No live game road manager is created. Signal heads, supports and priority signs
use the production placement builders. Lit signal lenses use the native fixed
face direction and additive billboard path. Main-road signals are green and
branch signals red; this is a static illustration, not a traffic simulation.

Era-appropriate vehicles wait before the generated crossings, including the
incoming T road. Static seasonal citizens are placed on the actual clipped
crossing paint and on pavements. Their footprints avoid roadside objects and
vehicles; ordinary walkers and vehicles avoid junction interiors. These actors
are examples, not animated routes or definition content. Branch/junction layer
and actor IDs are prefixed separately from the editable host road.

Native texture-manager keys are short private identifiers. MTL texture tokens
longer than the native parser's limit are redirected in the viewer's private
resolved MTL to byte-identical DDS copies in its process-owned temporary folder.
Unique names prevent collisions, and those copies remain until engine resource
shutdown. Original MTL, DDS, catalogue and definition files are never edited.

Focused tests and hidden native captures for this change are recorded under
`WorldOverhaul_build/road-junctions-20261104/`. This is isolated viewer evidence;
no production DLL deployment or live-game validation is implied.


### Atomic editor asset scenes

`replaceAssetScene` accepts required arrays `instances`, `layers`, `primitives`,
`billboards`, using the existing collection entry schemas. Model instances also
accept `meshPart` (-1 for the whole mesh) and positive `axisScale: {x,y,z}`.
All positions are absolute scene coordinates; flat terrain is at Y=10.
`preserveView` defaults to true. Set false for the first revision. Every successful
replacement updates Reset view framing using the combined model/surface bounds.
When geometry is absent, visible primitive centres provide framing. Markers do
not enlarge a model's framing. Camera mode, selected season and time are retained.

The helper parses the full candidate first, replaces collections between render
frames, and restores previous collections if any loader rejects. A failed rollback
terminates the helper explicitly instead of claiming success with a partial scene.
Successful replacement clears the standalone model and road-reload bookkeeping.
Tree instances are cleared transactionally on scene replacement. Use this command
in dedicated asset viewports, not as a partial update to a loaded road scene.

`refreshTrees` accepts `trees: [{id,type,position}]` with string catalogue type
names and an optional absolute `catalogue` JSON path. It reuses the existing
Forestry preparation, private billboard cache, season restoration and rollback
path. The catalogue need not have been enabled at startup. Successful refresh clears
previous model/surface/marker/light content. `preserveView` defaults to true; false
frames a conservative box from authored `mature_height_m` (20m when absent). This
metadata affects the camera only, never native tree scale. Reset is updated either
way. Use immutable asset
paths and revised catalogue bytes for draft edits; native resource cache keys
remain path-based. This is mature tree rendering, not growth simulation.

`loadModel` additionally accepts `preserveView:true` to skip its legacy framing.
Existing callers retain their original automatic framing when omitted.

Hidden regression: `tests/asset_scene_hidden_smoke.py --viewer <exe>
--game-root <tester root> --output <isolated evidence directory>`.

## Rail definition preview (2026-11-14)

The rail entry point renders one isolated straight definition using the selected
installation's catalogues and assets. It is not a rail network, switch builder,
train animation or traffic simulation. Road and rail startup definitions are
mutually exclusive; the current infrastructure preview can be replaced later.

Startup arguments are `--rail <definition.ini>`, optional
`--rail-source <original-definition.ini>`, `--rail-era default|old|mid|late`,
`--rail-length <metres>` and `--rail-form auto|ground|bridge|tunnel`.
Length defaults to 200 and must be finite, from 1 through 1000 metres. Era defaults
to `default`. Form defaults to `auto`, which selects the form authored by the
definition. An explicit form must match that definition; the flag does not invent
bridge or tunnel assets. `surface` is accepted as an alias for `ground`.

The existing JSON command channel exposes:

- `loadRail`: required `definition`; optional `sourceDefinition`, `era` (default
  `"default"`), `length` (default `200`), `form` (default `"auto"`), and
  `preserveView` (default `false`). A cached draft can use `sourceDefinition` to
  retain the original definition's local asset resolution. Rejected candidates
  retain the previous scene.
- `setRailEra`: `era` is `"default"`, `"old"`, `"mid"` or `"late"`; reloads the
  current rail selection while preserving its form, camera and environment.
- `clearRail`: clears the current rail preview.

`NativeViewerOptions` and `NativeViewerViewport` expose `Rail`,
`RailSourceDefinition`, `RailEra`, `RailLength` and `RailForm` with the defaults
above. `NativeViewerClient` provides `LoadRailAsync`, `SetRailEraAsync` (string or
`NativeViewerEra`) and `ClearRailAsync`; the viewport also provides
`SetRailEraAsync` and routes its existing era buttons/loading indicator to rails
when `Rail` is configured. Season, time, camera and overlay controls remain shared
viewer controls. Era changes choose era assets; season changes retain the
selected era and use the existing seasonal rendering path. These controls do not
modify the source definition, catalogues or installation settings.
