# NativeViewer status

## Flowing water (29 December 2026)

[Scene guide](../native-viewer-scenes.md#add-flowing-water) ·
[Example](../../NativeViewer/examples/flowing_water.xml) ·
[Map import](../native-viewer-scenes.md#import-a-river-from-a-game-map) ·
[Native check](../../NativeViewer/tests/flowing_water_smoke.py)

The Scene Editor places springs under Water → Springs. XML scenes opt in
with `flowingWater`. The viewer samples the loaded terrain, simulates on
a worker, blends two water textures at four samples per playback second
and draws after the optional sea. The playback clock drives the ripples,
simulation and recording. A native dig updates the wet cells in place.
Reloading XML restarts from the saved terrain and any initial water.

`import_water_scene.py` combines the player's map with a miningOverhaul
v1 change file in memory. It exports a 2.5 km window as XML, a 16-bit
heightmap and a `WOFLOW01` file. The viewer restores the two signed flows,
depth, springs, culverts and sea mask. Each wet perimeter point retains
its own level. The Scene Editor keeps the water file linked and allows
extra springs. Import covers terrain height and water only.

The solver and kernels in `NativeViewer/flow` follow miningOverhaul
`1402e4d`. They scale deep-water friction and mixing with the pressure
limit and damp oscillations around an hourly mean per face. Restored
currents seed that mean. The change threshold is 1 mm on an active tile
and 5 mm on a sleeping tile. Shore rules come from `4d7898c`.
The effect follows `b25cf00`, including the
lit patches of foam, rotated second sample and reduced moonlight tint.
The viewer uses 256 × 256 cells, a step of 0.05 seconds per metre
of cell width, a separate terrain texel
offset and the selected sea elevation. The effect ships inside the EXE
and compiles in the private viewer cache. No component checkout is needed.
Dams, locks, terrain material changes, grass masking
and WorldLight glints on this surface remain outside this integration.
Very shallow sea areas can expose ground between waves.

Matched 1280 × 720 captures of the steep and calm valleys checked the
effect from above, from the bank and at night in the standalone viewer.
In the steep valley view the number of pixels with all three RGB channels
at least 250 fell from 124,330 to 8,513. Wet counts stayed at 5,160 and
5,618 respectively. The river and sea still share the same water colour.

RelWithDebInfo built. The flow CTest covers shallow and deep Manning
channels, bend friction, mean flow, map restoration and rewind. All 39
map changes at miningOverhaul `1402e4d` passed the ground file checks and
exported scenes that the editor document loader reopened. Reimport
older windows to pick up the revised map data.

At Warsaw (Poland, origin 1248, 908), the CPU simulation started at
18.14 m depth. After three simulated hours the centre was 0.132 m
above sea level and flowing at 0.51 m/s. The previous solver gave
0.12 m/s with the same starting data. This measures a 2.5 km window
with fixed edge levels. The installed viewer showed 6,125 wet cells
at frame zero and again on rewind, and 6,129 after 299.8 seconds.

Earlier checks with `4f5dd05` covered five windows on gameDev, including a US coast
and Polish culverts. Frame zero and rewind matched the stored inland
wet counts in each. The Polish river at cell (180, 464) began with
23,997 wet cells and had 23,996 after 299.8 simulated seconds. The
installed viewer recorded 180 frames at 1600 × 900 and 30 fps. A hidden
Scene Editor preview kept the imported river after changing the timing
and adding and removing a spring.

The gameDev standalone C3D run also checked moving ripples,
replay, a dry control, digging and reset, sea level and resize. In the
512 m example the updated solver reached 2,552 wet cells at 100 simulated
seconds and 5,580 at 500. The earlier recorded fill had 270 frames at
1280 × 720, 30 fps.
The installed EXE matched the tested build and rendered the example at
1600 × 900. The installed Building Editor border brush check passed.
No game launch or in-game comparison.

## Workshop vehicle exhaust (24 December 2026)

NativeViewer loads the particle folders declared by vehicles in the scene
into a private C3D library alongside stock effects. Core movement loops
support signed body and joint offsets, alpha, size, speed ranges and
distance spacing. Heat uses C3D's depth-based distortion pass. Distance
trails sample the current pose in steps of at most 1/480 s to resolve short
fades at high speed. Ordinary previews retain the 60 Hz clock.

The RelWithDebInfo viewer and vehicle script tests built. Parser and library
fixtures and the stock gameDev script checks passed. In matched 1080p
NativeViewer frames with the Aérotrain I80 HV, the 1 km/h pair was identical.
The original front angle hid most of the 30 km/h effect. Rear views showed
the flame at 30 and 180 km/h, and heat alone changed 10,138 pixels at 180.
The stock 060DA frames with smoke on and off each matched their pre-change
PNG byte for byte. The viewer-only install in gameDev matched the tested
binary. The installed viewer showed the flame meeting the outlet at
417.6 km/h on frame 180. No Workshop edits or in-game verification.

## Local buildings in the Scene Editor (22 December 2026)

The building chooser lists valid `media_soviet/buildingeditor/userbuildings`
saves with their `$NAME_STR` and folder. It refreshes local saves when the
chooser opens and caches stock and Workshop results. Search includes paths.

The hidden Tk chooser found 12 gameDev saves for `userbuildings` and three
for `userbuildings christmas tree`. Selecting the DJ Booth and Palace of
Soviet returned their game-relative render configurations. No game launch,
3D render or test suite.

## Scene Editor Refresh XML button (22 December 2026)

**Refresh XML** beside **Fit** reloads the open XML and heightmap through
the same path as MCP. The button asks before discarding unsaved edits.
MCP continues to refuse a dirty draft. **F5** previews the in-memory scene.

Invoked the button on a temporary scene with a hidden gameDev NativeViewer.
The map changed from noon to 20:00 and the sampled terrain rose 4 m.
The map centre, 2× zoom, 3D camera and paused state stayed unchanged.
Declining the discard prompt kept the draft. No game launch or test suite.

## Scene XML guide for agents (22 December 2026)

The [scene guide](../native-viewer-scenes.md#edit-xml-and-refresh-via-mcp)
now walks through editing a copy, choosing an editor process and interpreting
the MCP reply. A night scene shows how saved building lamps and XML lights
work together. The guide maps lamp tokens to XML, including the distinction
between mount orientation, head angles and rotation speed.

The Scene Editor reader loaded the new example. Its two fixtures and
angles matched the installed gameDev catalogue. XML, JSON, PowerShell and
local links checked. The configured MCP server advertised `reload_scene`
with optional `editor_pid`. No open scene was refreshed and no 3D render
or game launch was needed for this documentation change.

## Scene Editor refresh from disk (22 December 2026)

The local [`reload_scene` tool](../native-viewer-scenes.md#refresh-the-open-scene-from-disk)
reads the open scene and its heightmap. It keeps the map view and reuses an
open 3D preview. F5 continues to preview the in-memory draft.

A local stdio MCP call refreshed a temporary scene in Tk and the gameDev
NativeViewer. The map changed from noon to 19:00 and the sampled ground
rose by 4 m. The map centre, 2× zoom, viewer process, camera and 35° field
of view stayed the same. A reload with an unsaved tree was refused.
No game launch or test suite.

## Citizen casting and animation (22 December 2026)

[Scene XML](../native-viewer-scenes.md#pick-models-and-skins-from-a-list)
accepts reusable model and skin lists, fixed headings and individual
animation sequences. The scene limit is 1,024 people, independent of
the general scene item count. Matching actors share the same loaded
animation resources and worker shader pass. Scene Editor previews and
Save As preserve relative citizen assets, list names and clip choices.

Built RelWithDebInfo, compiled the Scene Editor sources and matched the
gameDev executable to the build. The standalone dance example rendered
three performers and six guests in different outfits. No test suite or
game launch. Full crowd performance and all clip boundaries remain unmeasured.

## Scene lights and plazas (22 December 2026)

The Scene Editor and scene XML now place WorldLight catalogue fixtures
and bare bulbs, including wired rows, RGB colours, head rotation, blink
timing and phase, host attachments and all heads of a loose fixture.
The [scene guide](../native-viewer-scenes.md#place-and-time-lights) covers
the controls and the editable night plaza example. Plaza areas and brush
strokes use installed Infrastructure materials and follow terrain. They
add no traffic routes. No global lighting switch or new power rules.

Built RelWithDebInfo and matched the installed gameDev viewer to the build.
The Scene Editor opened the example as a draft. In its standalone 3D
preview I saw the paving, the red and blue bulbs alternating and the
spotlight turning across the square. No test suite or game launch.
Nested attachments, road cuts and sloped plazas were not visually checked.

## Bulbs, attachments and saved buildings (22 December 2026)

NativeViewer uses Core's contract 7 cache with its separate bulb grid.
The viewer draws coloured bulb spots and wires, supports nested and
spinning parts, and resolves XML building, segment and tree hosts.
Bridges and poles use Core lighting in the main pass. Generic and XML
buildings can load the current fixture blocks directly with installed
catalogue and era limits. Explicit light lists still replace saved lamps.
Power handling is unchanged. There is no global light shortcut.

Built RelWithDebInfo and matched the gameDev viewer to the build. The
Building Editor displayed a C3D frame of the local Headquarters with
three of three lamps published and no missing bindings or shader rejection.
The earlier contract 3 cache mismatch is resolved on this installation.
No tests or game launch. Cables, bulbs, moving attachments and direct INI
loading on standalone scenes still need visual verification.

## Core contract 7 (20 December 2026)

NativeViewer requires contract 7. The eleventh texel carries blink period,
on fraction and phase. The shader clock uses elapsed seconds in live views
and frame time in controlled playback. Free lamps, mounted lamps and group
edits accept `blinkPeriod`, `blinkOn` and `blinkPhase`. On-demand captures
report the delay to the next blink for the Building Editor.

Built RelWithDebInfo and matched the installed gameDev viewer. The local
Headquarters displayed a C3D frame with three lamps requested and none
published. Core's eight cached effects use contract 3 and were rejected.
No tests or game launch. Visual verification awaits a Core cache refresh.

## Core contract 6 (20 December 2026)

NativeViewer requires contract 6. Texel 4.w carries the square-root beam
gain for Core's falloff calculation. Colour and reach use the supplied
strength. The near plane stays in the shadow projection matrix. The far
list and ordinary lamp grid are unchanged.

Built RelWithDebInfo and matched the installed gameDev viewer. The installed
Core DLL matches the new Core build. The editor's Headquarters frame still
reported the eight contract 3 effects as rejected and zero of two lamps
published. No tests or game launch. Contract 6 falloff remains unverified
until the game refreshes the cache.

## Core contract 5 and far lamps (20 December 2026)

NativeViewer requires shader contract 5. Free lights, mounted fixtures
and group edits accept `farLamp`. The last grid row holds up to 16 far
lamps outside the ordinary cell lists. A far beam can reach 1 km.

Built RelWithDebInfo and matched the installed gameDev viewer to the build.
The editor displayed a C3D frame of the local Headquarters. The viewer
reported all eight contract 3 shaders as rejected and published zero of
two lamps, with no missing bindings. Contract 5 illumination awaits a Core
cache refresh. No tests or game launch.

## Core beam strength (19 December 2026)

NativeViewer uses Core contract 4 for brightness and reach, including
the solid angle of spot and rectangular beams. Shader markers 3 and 4
share the same layout and shader. Both work with the new calculation.
The Building Editor uses setFixtureTurn to preview automatic rotation.

Built RelWithDebInfo and verified the installed gameDev executable. The
Building Editor opened the local 8647 Headquarters with two published
lamps and no missing bindings using the existing contract 3 cache.
Updated earlier contract and beam expectations. No tests or game launch.

## Building Editor night materials (19 December 2026)

`replaceModelInstances` accepts `emissiveMaterial` and optional
`emissiveModel` on generic buildings. The existing XML scene window pass
handles both. The Building Editor sends catalogue fixtures on all tabs.
The standalone shape-based INI reader is unchanged.

Built RelWithDebInfo and verified the installed gameDev executable. The
local 8647 Headquarters opened in the Building Editor at midnight with
illuminated windows, two published lamps and zero missing bindings.
Skipped the test suite. No game launch.

## Site map camera (19 December 2026)

Projected `getBuildingSite` queries accept the displayed camera's eye.
This keeps the picked ground point aligned as the editor moves its
overhead camera away from the centre of the island. Omitting the eye
preserves full-map picking. The editor uses a zero-size sample for zoom.

Built RelWithDebInfo, verified installation in gameDev and relaunched the
standalone Building Editor. No tests or visual walkthrough were run.

## Building site sampling (19 December 2026)

`getBuildingSite` resolves a cursor on the overhead map or accepts a world
position. It returns the mean dry terrain height under the rotated grid
and the number of land samples. Empty grids return sea level. The Building
Editor applies the height offset and sends the model, camera and surfaces
in the site's world pose.

Built RelWithDebInfo, verified the installed gameDev executable against the
build and restarted the standalone editor. No test suite or visual checks.
The deployment helper left the previous viewer as a file ending in
`73d151c8a5584ec5b768d791ba564710.old` after Windows denied cleanup.

## Terrain contact for building lights (19 December 2026)

`pickBuildingTerrain` uses C3D terrain collisions to find a dry contact
and the slope beneath a fixture. The editor sends the ray for the displayed
frame. The eight rim samples can miss a gap between them. Built RelWithDebInfo
and installed in gameDev with the Building Editor. No tests or live terrain
walkthrough were run.

## Single shots for agents (19 December 2026)

[NativeViewer stills](../native-viewer-stills.md) documents the existing
command line for a paused scene and one PNG. The two example scenes include
a road vehicle and a locomotive with three loaded wagons. Each has named
cameras. The guide covers selecting the instant, aiming at a wagon and
keeping the matching scene and capture settings. Based on the viewer source
and installed asset definitions. No viewer code changed or shots rendered.

## Freight loads in scenes (19 December 2026)

The scene editor’s **Trains…** dialog, XML and playback commands support
[cargo and fill per train or wagon group](../native-viewer-scenes.md#load-freight-wagons).
The [example scene](../../NativeViewer/tests/loaded_train.xml) runs two full
gravel wagons, two half-full coal wagons and one empty wagon. Loads use the
resource slots in vehicle scripts. Vehicles carried on flatbeds are outside
this preview.

The RelWithDebInfo build passed five focused CTests, 134 scene editor tests
and the vehicle script and motion checks. The editor saved and reopened a
mixed train, and NativeViewer rendered the exported scene. Moving train
captures against an empty control are under
`build/native-viewer/train-cargo-1219/train-cargo-7tdp0j3a` in the workspace.
The installed gameDev viewer matches the tested build, SHA-256 prefix
`6E8846D75994`. The game was not started.

## Core world-light contract 3 (18 December 2026)

[Fixture lighting](../native-viewer.md#fixture-lighting) requires contract 3.
The viewer reports rejected cached shaders to the editor and accepts
`noShadows` on standalone lamps, attached lamps and group edits. These lamps
use no atlas tiles or depth draws. The terrain test stays enabled when configured.

The RelWithDebInfo build passed six focused CTest checks and the installed
cache selector test. The selector rejected all eight gameDev contract 2
effects. Disposable copies exercised version selection only. No replacement
shaders were compiled or installed. The editor and viewer showed the warning
together using gameDev’s cache. Installed viewer SHA-256 starts with
`690F2B1F214D`. The game was not started. Actual contract 3 illumination awaits
a map load with the updated Core.

## 25× optical and audio zoom (18 December 2026)

[Audio zoom](../native-viewer-scenes.md#audio-zoom) starts enabled for
live voices, F9 recordings and film exports. The lens reaches 25× at
1.89844° in the free camera, XML shots and scene editor. Below 45° it
reduces the apparent distance to sources near the optical axis and adds
up to 12 dB. Live levels stay within the C3D voice range. The recording
mixer limits boosted peaks across both channels with an 80 ms recovery.
Panning and Doppler use the original bearing and motion. F8 toggles the
effect. In the standalone free camera Ctrl + wheel changes the lens.

RelWithDebInfo passed the camera, XML and mixer tests, including a loud
pair of voices. The editor document and opening camera checks passed.
With gameDev media, replaying the freight pass at 160 m in standalone C3D
gave an RMS increase of 8.04 dB at 14° and 24.46 dB at full zoom relative
to 60°. Both include the train's distance curve. Turning audio zoom off
or returning to 60° reproduced the original PCM exactly. A nine-second
1080p30 recording with only the freight engine audible decoded to stereo
AAC with a peak of 0.663 full scale. These checks used the command
interface. The hotkeys and speaker levels were not tested interactively.
The game was not started.
Installed and verified the gameDev viewer by SHA-256
`9FB8FA4B2E897BA9C746CCD0BD2A96C0BF119AB30BDD7B27559713F7BFF77252`.

## Live video recording (18 December 2026)

[F9 recording](../native-viewer-scenes.md#record-a-live-preview) writes
the current render target and the camera-relative vehicle mix to a new
MP4 through Windows Media Foundation. The 30 FPS timer runs only during
a take. Scripts can use `startRecording`, an optional frame count,
`stopRecording` and the recording status on `ping` or `getState`.

RelWithDebInfo built. Clock tests and a byte comparison of the in-memory
mix with WAV output passed. The standalone
[`recording_smoke.py`](../../NativeViewer/tests/recording_smoke.py) check
with gameDev media recorded two moving trains at 1920 × 1080. The decoded
MP4 had 120 H.264 frames over four seconds and audible 48 kHz stereo AAC.
The first frame matched the native view within compression tolerance.
Manual stop, automatic finish on close, restoring playback and refusing
an existing file passed. The Scene Editor preview also recorded at
1200 × 750. These were hidden viewer checks through the command interface.
The file picker was not exercised and the game was not started.

The installed gameDev viewer matches the tested executable by SHA-256
`1F8733A1BC5724647E1E800FFFE6BF9454356F2659956CED6F433EE3C22D88E3`.

## Real-time train scenes (17 December 2026)

The viewer batches compatible infrastructure meshes through C3D and
checks placement bounds separately for the camera, reflections and each
sun shadow band. Sleepers use the game's 135 m submission distance and
shader fade. They receive shadows and stay out of shadow and reflection
draws. Roads reuse uploaded materials. Trees follow the game's detail
setting for switching to cards. The sun shadow maps still redraw each frame.

Real-time XML playback uses a 120 Hz motion clock and skips the desktop
VSync wait for presentation. This can cause tearing. Film export and
the game's own settings are unchanged. The control pipe now reports
`renderedFrames` in `ping`.

Measured the hidden standalone viewer at 1920 × 1080 on an RTX 4070
Laptop GPU with water and shadows enabled, tree detail 2, shadow detail 4
and draw distance 7000. Each full map copy had two moving trains with
five and four wagons on railway_21 and railway_22. Each train moved at
least 55 m. The original maps were untouched.

| Scene | Average FPS | Lowest one-second sample |
| --- | ---: | ---: |
| Old_design | 256.38 | 240.28 |
| Mid_design_pre | 110.69 | 109.23 |
| late_design_pre | 79.55 | 78.60 |

Each run measured rendered frames over ten seconds after warm-up at
the same fixed camera (205, 55, -90), yaw -0.67474094, pitch -0.36468236,
60° field of view. Captures followed timing. These measurements cover
that view only. The game was not started. Results and frames are under
`build/native-viewer/checks/model-batch-1217/candidate` in the workspace.

RelWithDebInfo built, the native camera and visibility tests passed and
the scene editor Python source parsed. Verified the installed gameDev
viewer against the measured executable by SHA-256
`813283B0AAB4EF62F8B154E4B59092372C53C33697C9469F17F59CF2F5A3B94A`.

## Building windows and light points (17 December 2026)

The [scene loader](../native-viewer-scenes.md#lay-out-the-network) pairs
the first skin with its night material and reads native building light
points. The C3D building shader uses the active weather's window colour.
The viewer assumes occupied, powered buildings. The separate mesh option
was checked in the reader tests. No building on the train-spotting map
used one.

The building tests passed including the gameDev kiosk. Standalone C3D
rendered `late_design_pre.xml` by day, at dusk, at 22:00, in winter and
back at noon. Of 247 buildings, 242 loaded night materials. The scene
loaded 124 building light points and 826 streetlights. One incomplete
`LIGHT_RGB` row in `round_fountain_medium_1` was skipped. Frames and counts
are in `build/native-viewer/checks/scene-buildings-night-1217`.

The gameDev viewer matches RelWithDebInfo SHA-256
`F88033E89AC3CCD50E26C4EA28A059EB7EC885EB7AF5B000F9F0FE3D8473A90D`.
It includes the road lighting below. No game launch or in-game test.

## Scene roads with lighting and divider objects (17 December 2026)

XML roads and junction arms now place the definition's lights, trees and
meshes by default. Lamp heads follow pole height, pools follow terrain and
the renderer reserves separate space for up to 16,384 lamp effects. The
[scene guide](../native-viewer-scenes.md#lay-out-the-network) covers
`roadsideObjects="false"` and night views.

The scene file and road tests passed, including a bend with a railway
opening and the per-segment switch. Standalone C3D rendered the unchanged
`late_design_pre.xml` with gameDev assets by day and at 22:00. The map
had 826 road and junction lamps, 117 roadside trees and 1,948 ordinary
model placements. Frames, counts and the Scene Editor shortcut are in
`build/native-viewer/checks/scene-streetlights-1217`. The RelWithDebInfo
viewer SHA-256 started with `4DF9C7B4056A`. The changes are now in the
installed building lighting build above.

## Train spotting map capacity (17 December 2026)

The scene planner and renderer now count primary and secondary guideway
deck slices separately from other models. The scene file test passed at
each limit and rejected the first excess placement. The RelWithDebInfo
viewer rendered the unchanged `late_design_pre.xml` in standalone C3D
with gameDev assets, three footpaths and the saved opening camera.
It used 5,170 of 16,384 guideway slices, 13,740 of 16,384 sleepers and
799 of 4,096 other placements. The frame and counts are in
`build/native-viewer/checks/guideway-budget-1217`.

This change is included in the installed viewer. No game launch or in-game test.

## Scene Editor opening view, footpaths and raised rail (17 December 2026)

The [map editor](../native-viewer-scenes.md#edit-a-scene-on-the-map) saves
a two-click opening camera with adjustable eye height, aim height and field
of view. Loading the scene restores that view and leaves the camera free.
Path draws and upgrades ground footpaths and bicycle paths. Citizen routes
remain separate. Rail sets start and end heights for new monorail and maglev
spans, matches station and tower sockets and checks the rail class grade.

The RelWithDebInfo viewer passed four focused native tests and the hidden
guideway checks. All 122 Scene Editor tests passed. Standalone C3D runs
using gameDev assets showed seven path types, lamps following bends and a
124 m monorail climb from 10 to 21.75 m. Moving the camera and reloading
restored the opening view. The samples are in
`build/native-viewer/checks/guideway-grade-1217`. These features are
included in the installed viewer above.

## Scene Editor building scale and station tracks (17 December 2026)

The [map editor](../native-viewer-scenes.md#edit-a-scene-on-the-map) shows
the selected building's preview and dimensions. Placed buildings and the
placement cursor use the model's convex footprint and height above its
origin. Rail reads compatible station connections, aligns single tracks
and parallel pairs and saves ordinary railway sections. Ground approaches
need level entrances. Raised through spans omit automatic pillars. There
is no tunnel placement or station service simulation.

All 107 Scene Editor tests passed offline. The chooser listed 650 buildings
from gameDev. Hidden editor checks placed a conventional passenger station,
a rotated narrow-gauge Kleinbahnhof, Eyzenshteyna monorail and a maglev
terminal. The installed gameDev NativeViewer rendered each saved scene
with six track sections. Screens and samples are under
`build/native-viewer/checks/station-map-1217`. The Python editor runs
directly from the checkout. No binary installation or game launch.

## Mounted building lights and Core contract 2 (17 December 2026)

NativeViewer uses the installed Core contract 2 effects. It derives reach
from strength, converts sRGB bytes to linear colour and uses the lens position
for falloff, grid coverage and light obstruction. An incompatible receiver
stays unlit. [Fixture lighting](../native-viewer.md#fixture-lighting) describes
the input and the Building Editor connection. The cache and shader sources
remain under Core and Infrastructure ownership.

Six focused CTest checks and the installed Core effect selection check passed.
Hidden C3D frames accepted all 60 gameDev catalogue models from the editor,
with zero missing bindings. The separate articulated fixture check passed all
27 reference variants, power, mirroring, blocker exclusion and resize. The
world light checks passed for buildings, trees, day and night, terrain
occlusion and water glints. The terrain check now aims a spot across the cut
so exposure in the near pit cannot mask the far floor. Its original sample
area and thresholds are unchanged. Evidence is under
`build/native-viewer/checks/fixture-live-1217`.

The RelWithDebInfo executable in gameDev matched the tested SHA-256
`6139E9D7072BA64A23BDFEFD6DB2689161DA102A153107F7A44E3C5DC2983B51`.
No game launch.

## Distant trees in film frames (17 December 2026)

The final tree billboard fade now scales the 0.93 and 1.05 factors by
`GRAPHIC_DRAWDISTANCE`. The two native billboard techniques compare against
depth before perspective division. Passing the bare factors discarded the
distant image while C3D continued to draw the shadow. The close model
transition, shadow passes, shaders and configuration files are unchanged.

The RelWithDebInfo executable installed in gameDev has SHA-256
`2C5128C08D7C1BEF08DBB7E1988388399604006F3BC2E0B08EFF85380C205859`.
The hidden viewer vegetation check compared an empty skyline with a row
of pines and poplars. It measured 41,408 changed sky pixels at 300 m,
34,058 at 600 m and 13,669 at 1,000 m, excluding ground shadows. Three
focused CTest checks passed. The trainSpotting `Mid_design_pre.xml` scene
loaded 10,188 trees. Matching cameras showed the wooded hill and town
canopies again. See `build/native-viewer/checks/distant-trees-1217` for
the before and installed frames. No game launch. The existing Core shader
contract warning for world lights still applies to these daylight checks.

## Level terrain, erase trees and preview larger forests (17 December 2026)

[Level](../native-viewer-scenes.md#edit-a-scene-on-the-map) samples the
ground at the centre of the first click and holds that height throughout
the drag. The entire circle is flat up to its edge. **Erase → Tree brush**
clears planted trees with a preview until release. Each stroke takes one
undo step. The scene XML limit is 16 MiB. The native forest holds 50,000
trees including individual trees, groves and roadside trees. The map draws
individual trees in one layer and grove generation checks nearby cells.

The installed junction catalogue switched its three existing markings
to MTL files. The offline reader and crossing preview accept those files
and still support DDS textures. This restored the T-junction in the scene.

All 92 editor tests and 10 focused native tests passed. The installed
gameDev RelWithDebInfo viewer (SHA-256
`89FD3058BFD031CE52EEEB203B9C9C8D95A08F7A6891896366D681DF3498E402`)
rendered a levelled copy with 50,000 trees, 38 rail sections, a junction
and one shared crossing. It reloaded the original 4,095-tree drawing.
The original XML and heightmap hashes stayed unchanged. The separate
tree eraser check removed 8,974 trees in one drag and checked cancel,
undo, redo and reopening. The viewer reported that it disabled world
lights because the installed Core shaders use contract 2 while the viewer
still writes contract 1. These were daytime viewer checks. No game launch.

## Tree planting in the Scene Editor (17 December 2026)

[Trees](../native-viewer-scenes.md#edit-a-scene-on-the-map) supports
individual placement, a circular brush with density in trees per hectare
and straight rows with adjustable spacing. All three can use a mix of
installed species. Each stroke or line section is one undo step. The map
and viewer count individual trees against the combined 4,096-tree limit
without using up the 512 slots for other scene items.

All 85 editor tests and five native scene tests passed. The RelWithDebInfo
viewer rendered a test forest of 662 trees and a row of 33 in a copy of
the 28-section railway scene. Reloading the cleared copy reported zero
trees and retained the infrastructure and heightmap. Verified 4,096 tree
placements in the installed gameDev viewer (SHA-256
`F4248231C3CD5C09A7E4545EA887BDC6A510802C2692D605753F18C0163084E3`).
No game launch.

## Longer rail scenes, shared crossings, upgrades and water (17 December 2026)

The [Scene Editor](../native-viewer-scenes.md#edit-a-scene-on-the-map) can
replace a road, junction or railway in place. Water accepts 0 m, with an
optional 0.5 m lift for low land. Each change has one undo step. Nearby
parallel tracks share one marker, one set of barriers and one stop on each
road approach. The XML keeps one pavement intersection per track.

Scene loading reuses each era's road and rail catalogues within a load.
Repeated sleepers have their own 16,384 instance limit. The limit on
other models stays at 4,096. All 74 editor tests, five native scene tests
and the mixed scene smoke test passed. The installed gameDev viewer
(SHA-256 `0E060F3434E2E20CA6D79528AAA85113A37B4766671500ADE21D6D473D227C9E`)
rendered a copy of the 3.86 km railway drawing with 4,624 sleepers,
one crossing across both tracks and water at 0 m. Inspected the shoreline
and dry crossing after applying the lift. No game launch.

## Road junctions in the Scene Editor (17 December 2026)

The [map editor](../native-viewer-scenes.md#edit-a-scene-on-the-map)
fits T and X junctions to new road strokes and offers existing contacts
as optional conversions. A fourth approach converts a T to an X while
keeping the lights. Click a junction to enable or disable signals and
choose main green, side green or all red. The phase stays fixed in playback.
The editor stages approach cuts and crossing references as one undoable edit.

All 56 editor tests passed. Checked Tk button actions and rendered copies
of a gravel T and an asphalt X in the installed NativeViewer. Inspected
the phase changes and confirmed that disabling lights removes the signal
models. The original drawing and installed viewer stayed unchanged.
No game launch.

## Map placement and level crossings (17 December 2026)

[Scene Editor](../native-viewer-scenes.md#edit-a-scene-on-the-map) draws
single or paired roads and railways. Wheel steering respects the minimum
radius of the selected class on the inner track. It places buildings from
installed or local render configurations and snaps directional red or green
signals to the nearest track. New at-grade intersections receive crossings
when the segments meet once at 45° or more and have room for the approaches.
The viewer fits pavement to curved rails and groups the barrier equipment
for adjacent parallel tracks. Barrier states are fixed during playback.

Built x64 RelWithDebInfo and installed the tested helper in gameDev after
the game exited. The installed binary includes the road sheet changes below.
All 35 scene editor tests and five focused native tests passed. Checked
the installed building picker and inspected C3D renders using a separate
copy of a 2,500 m scene with parallel curved tracks, signals, a rotated
kiosk and shared barriers. Also checked a skew crossing with closed barriers
and both lines curved. These were viewer runs. No game launch.

## Road sheets (17 December 2026)

`--road <pavement.mtl> --marker <marker.mtl>` enables both solid edges and
the dashed centre. The override uses a separate C3D material with diffuse,
specular and bump slots. `--enable lines` alone keeps the catalogue textures.
The [guide](../native-viewer-sheets.md) includes an editable MTL example.

The road sheet smoke test passed with and without the override, in either
flag order, for standalone and named output. Checked invalid paths and
broken textures. A separate yellow paint test confirmed all three authored
maps bound in C3D and only the expected three stripes changed visibly in
the daytime plan view.

The [road sheet](../native-viewer-sheets.md) contains only the twelve
camera views. Standalone sheets measure 1920 × 1600. Named comparisons
use 1920 × 1920 centre-crop grids and keep the original individual shots.
Both preserve material and lighting data in JSON, including the existing
frame coordinates. Model and vehicle sheets retain their labels and maps.

Built x64 RelWithDebInfo and checked the layout with a private copy of
gameDev's C3D and assets. The tests cover markings, texture mapping, named
comparisons, model sheets and vehicle orientation. Inspected the marked
road PNG. The copied Core cache uses world-light contract 2 while this
viewer sends contract 1, so those effects stayed disabled during the checks.

## Terrain and scene authoring (17 December 2026)

[Scene Editor](../native-viewer-scenes.md#edit-a-scene-on-the-map) is a
standalone Python tool in the checkout. It writes XML and a 16-bit PNG.
The editor stages separate drafts for the native preview. Animated
traffic and cameras remain XML controls.

NativeViewer samples 8-bit and 16-bit grayscale PNGs into its private C3D
terrain and regenerates collision and normals. Ground networks, routes
and scenery follow that terrain. Level elevated lines adapt the lengths
of their supports. The optional water plane uses the same elevation datum.

RelWithDebInfo passed 38 native tests. Hidden C3D runs against gameDev
checked measured elevations, a grounded pine, RGB rejection, flat reload,
guideways, traffic, Workshop audio and vegetation. The editor checks
exercise the catalogue, map, height import, strokes, eraser, history, save
and reopen. Inspected the example in the editor and rendered the exported
draft through C3D. No game launch.

## Road sheet markings (17 December 2026)

`--road <material.mtl> --enable lines` draws white catalogue markings through
the road geometry builder. The outer lines follow both edges. The dashed
line stays centred with or without the divider. Omit the switch for a
road without added paint. [Examples](../native-viewer-sheets.md)

Compared native C3D sheets of `road1_nolines.mtl` with and without paint.
Checked all twelve frame records and inspected daylight plan and oblique
views. Also checked a 37° heading without divider or lights.

## Raised monorail and maglev (17 December 2026)

[Guideway guide](../native-viewer-scenes.md#raise-a-monorail-or-maglev) ·
[Four trains and a truck](../../NativeViewer/tests/guideway_scene.xml)

XML railways accept the two guideway bridge definitions and a constant
beam-top height. Chained bends and straight sections carry complete trainsets.
Use signed pillar stations to place monorail towers or replace automatic
maglev supports. The viewer fits one maglev support to grade at each station
because stacking the installed mesh leaves a gap below every repeat.
The author checks clearance. The film mixer and live bank staging can now
resolve declared local Workshop events including the Transrapid hum.

RelWithDebInfo passed 29 focused CTests. Hidden native checks covered
10 m monorail, 15 m maglev, explicit and automatic supports, isolated
Transrapid audio, a raised red signal under a higher line, rejection of
an 8 m height, curved ground rail and the two-train recording regression.
Evidence under `build/native-viewer/checks/scenes` is in `guideways-g9uzcqwv`,
`film-scene-sfs50pbd` and `curved-scene-ck3ofko7`.

The installed gameDev viewer produced `guideway-film-1898e3f/guideways.mp4`
with 180 frames at 1920 × 1080 and 30 fps plus six seconds of stereo AAC.
Viewer SHA-256 `5C1E615E9B3A4B05ABA834A5DDFDDE0E33DC279DACD748956FC9B51C22357426`.
No game launch or speaker test.

## Cameras, multiple trains and film sound (17 December 2026)

[Scene and recording guide](../native-viewer-scenes.md#render-a-film) ·
[Two trains](../../NativeViewer/tests/two_trains.xml) ·
[Film helper](../../NativeViewer/render_film.py)

Named XML camera keys control position, zoom and aim on the vehicle clock.
Target a scene vehicle from trackside or follow its heading. Both camera
commands accept vertical FOV in degrees. Custom wagons, gaps, acceleration
and braking apply independently to each scene vehicle. The XML trainset
override accepts up to 31 trailing wagons in each of 24 traffic slots.

The viewer writes stereo WAV samples as the recorder captures frames.
FFmpeg encodes the MP4. Hidden rendering keeps the speakers muted.
The offline mix follows one selected event per vehicle and uses installed
WAVs, drive curves, attenuation and camera-relative motion. Low-pass
filtering and Doppler approximate live C3D. A new take starts sample phase
at zero. The recorder discards four initial exposures.

RelWithDebInfo passed 26 focused CTests. Hidden native checks covered
camera and train controls, the mix of two independently muted vehicles,
repeatability, skipped or duplicate capture protection, 24 simultaneous
muted voices, resize, mixed scenes, crossings, traffic, curves and motion.
Under `build/native-viewer/checks/scenes`, see `actor-effects-pyrhiyq7`,
`traffic-sbp0_9ka`, `mixed-scene-yph4bu0n`, `curved-scene-7se4e2fb`,
`motion-z7sstpnz` and `two-train-film-01271c8/film-scene-56dzdlui`.

The installed gameDev viewer produced `two-train-film-01271c8/pass.mp4`
and `chase.mp4`. Both have 270 frames at 1920 × 1080 and 30 fps, with
9 seconds of 48 kHz stereo AAC. Only the viewer executable was installed,
SHA-256 `C024E5FC5EE656477D60B69A22B89BBC7719306C3A41CE4F948D62D8B4D786B9`.
No game launch.

## Grass and trees in scenes (17 December 2026)

[Scene guide](../native-viewer-scenes.md#place-grass-and-trees) ·
[Wooded road](../../NativeViewer/tests/vegetation_scene.xml) ·
[Roadside camera](../../NativeViewer/tests/vegetation_scene_camera.jsonl)

XML scenes now place individual catalogue trees, seeded groves and grass
patches. Scattered plants avoid the rendered road and track surfaces and
the bounds of buildings at ground level. C3D draws the trees and grass.
The viewer chooses the grass positions and batches the clumps for the
engine's billboard pass. Grass fades out at 50 m and disappears in winter.

The RelWithDebInfo build passed 18 focused CTests. The gameDev catalogue
check found 42 tree types and 339 billboard files. Hidden viewer checks
covered tree replacement and resize, a 47-tree scene, deterministic reload,
all three seasons, invalid tree rollback, clearing, and a garden without
roads. With the same frame and camera, adding grass changed 40,149 pixels
in the lower quarter of the image. The mixed and curved scene checks passed.

Evidence under `build/native-viewer/checks/scenes` is in
`vegetation-scene-xsv2teuq`, `mixed-scene-ef2aff74` and `curved-scene-9qjpcl2i`.
The installed gameDev viewer produced `installed-plants-59467544.png`.
Only the viewer executable was installed. Its SHA-256 is
`50767C5E742D1E2F517E8BB677D5122C026F57648BF2E1C655A6D0B21E08DA6D`.
No game launch.

## Curved roads and railways (16 December 2026)

[Scene guide](../native-viewer-scenes.md#join-straight-sections-and-bends) ·
[S-bend example](../../NativeViewer/tests/curved_scene.xml)

Road and ground rail sections now take a signed circular sweep or radius.
`after` joins successive sections by position and heading. Vehicles follow
the rendered lanes and track in either direction. A rail signal uses the
track tangent and the distance from the midpoint along the arc. Connected
sections share a coincident mast and carry sleeper spacing across joins.
Junctions and perpendicular level crossings still use straight sections.

The RelWithDebInfo build passed 20 focused CTests and four installed-data
checks. Hidden C3D runs against gameDev verified S-bends in both directions,
the 2 m stop before red, passage on green, replay and a rotated 120° curve
with a straight exit. Both road and rail joins were within 1 mm and the
concrete sleepers kept their 0.83 m spacing. The tight test raised the
expected warning for a radius below 40 m. Traffic, mixed scene and
single-vehicle motion checks passed as well.

Evidence under `build/native-viewer/checks/scenes` is in `curved-scene-9afc8zny`,
`traffic-sy6q5jpt`, `mixed-scene-czy4_pk_` and `motion-an1yev1i`.
The installed viewer produced `installed-bends-0dbd5910.png`. Its SHA-256 is
`8016AD9699B51135F11C20E32C693C34BAAAEBD7A18CFAC68ED1D610959B36C4`.
No game launch.

## Core shader compatibility (16 December 2026)

NativeViewer checks each of Core's seven composed receivers and the staged
Infrastructure road against its lamp data format. The viewer supports
contract 1, including the unmarked gameDev cache. It logs and skips world
lighting for mismatched effects. Core's `building-parts` revision `983470b`
defines contract 2. Its lens, falloff and sRGB changes still need a viewer
port before those effects can receive world lights.

The RelWithDebInfo build passed six focused CTests. The installed-cache test
selected all eight gameDev effects and rejected contract 2 markers on disposable
copies of the water and road texts. This tested version selection only.
Two hidden native runs with the installed contract 1 shaders checked buildings,
trees, terrain occlusion, water glints and daylight gating. The installed
viewer produced the same night PNG as the tested build. Evidence is under
`build/native-viewer/checks/lighting` in `world-light-80j_oy6k` and
`world-light-ground-water-uzyhtnav`. Installed viewer SHA-256
`BFB5768EAB51D1E50D3E82B71A36E82D5183732F268A5605CED1EC146229721C`.
No game launch or Core cache changes.

## XML scenes and traffic (16 December 2026)

[Scene guide and CLI example](../native-viewer-scenes.md). The viewer loads
mixed scenes from `--scene` and `loadScene`. Directed routes connect aligned
lanes through T and X junctions. Vehicles brake for fixed traffic lights,
closed level crossings, rail signals and queues. Turn lamps and walking
citizens follow the playback clock. Era, season and seed select each citizen's
model and skin from the installed catalogue.

The current scope is flat terrain, straight or curved roads and ground rails,
perpendicular crossings, fixed signal and barrier states and straight citizen
walks. The traffic solver covers ten minutes. Each of up to 24 vehicles
has independent movement animation, up to 16 emitters and one spatial sound
event at a time. Citizens play their own walk or idle clips without sounds
or particles. See [vehicle settings](../native-viewer-scenes.md#vehicle-effects)
for XML options and the command to change one vehicle's sound.

RelWithDebInfo passed 20 focused CTests plus installed-data checks for the
building, vehicle script and both citizen readers. Six hidden C3D tests
against gameDev covered mixed scenes, traffic, concurrent effects, single
vehicle motion, scripts and playback. The queued trucks had 1.5 m clearance and the
locomotive stopped 2 m before red. Changing the controls and reloading let
them through. Captures include the turn lamp on and off, winter clothing and
the idle pose after a walk.

The capacity check ran 22 trucks and two BR 80s with 24 simultaneous
muted C3D voices and 28 emitters. Both locomotives emitted smoke and steam
and sampled their wheel clips at different frames. The smaller scene checked
individual overrides, pause, rewind, reload, season change and resize.
Audio checks read C3D queue state. Speaker output was not tested.

Evidence under `build/native-viewer/checks/scenes` is in `actor-effects-nmc6yx_i`,
`traffic-4xq2gpun`, `mixed-scene-8j0ogzoe`, `motion-3rcf46hd`, `playback-u2iehjrt`
and `vehicle-script-blwqg10w`. The installed gameDev viewer also rendered
`installed-bd0c7514.png` with the example camera. Its SHA-256 matched the build at
`AC9042B517FE3CEB7174228CBAEC4FE2B714A1C70F435A3F6239B7452B595C10`.
No game process was started.

## Vehicle scripts (16 December 2026)

[Vehicle script commands](../native-viewer-playback.md#open-a-vehicle-script)
load the assembled vehicle for interactive use, model sheets and route
playback. `getVehicleScript` reads one definition without replacing the
scene. Trainsets resolve authored members once, including reversed copies
and tenders with a shared origin. Resource loads can follow a trailer or
the active animation bone. Only the lead clip and one sound voice play.
Carried-vehicle slots expose their bounds only.

RelWithDebInfo, nine focused CTests and the stock reader fixtures passed.
The isolated C3D viewer parsed 1,342 stock and expansion scripts and loaded
all 70 trainsets in that inventory. Seven vehicle scripts reference missing
sound profiles. Those warnings are retained. Materials must still resolve
their textures. For example, the big KmZ waste truck references a missing
`vehicles/garbage_big_lz100/specgarbage.dds`. For the DLC 3 tunnelling train,
the second wagon's missing local `extra.dds` resolves to the first wagon
through a linked folder with an identical submaterial, slot and filename.

Hidden tests covered truck and rail motion, a reversed tail, a steam tender,
an articulated trolleybus, empty/half/full gravel, the SKD 706 waste
container during loading and rewind, BR 80 steam, audio queueing with the
volume at zero, playback, resize and invalid replacements.
Evidence is under `build/launcher/vehicle-script` in `vehicle-script-31pobpl7`,
`motion-x_pdj44z`, `playback-ktxl99aw` and `scan-de9i88z9`.

Installed the verified executable in `gameDev/WorldOverhaul/include`
(SHA-256 `EB209E6F18696A36027ADF25E3210FEE3F106F300160ADC3D294A71C64900995`).
It includes the earlier fixture and motion work. Checked BR 80 frame advance
there and captured 11-view sheets for the five-car Workshop ER200, EJ460,
tunnelling train, loaded GZ53 and the original single-body command in
`installed-czsbokle`. No in-game run or speaker check. No asset edits.

## Fixture lighting (16 December 2026)

NativeViewer draws named fixture parts and whole meshes, moves their lamps
with the parent chain and excludes only a lamp's own bound part from its
depth pictures. A turn rebuilds the preview atlas, including other lamps.
The [viewer JSON and live commands](../native-viewer.md#fixture-lighting)
support group edits and simulated building power. No new building.ini
syntax, editor UI, streetlight changes or shader copies.

RelWithDebInfo and six focused native tests passed. The hidden C3D viewer
used the isolated installation in `build/launcher/wlf20e7d3/game`. Its
C3DDLL64 and all seven compiled Core receivers matched gameDev by SHA-256.
All 27 delivered luminaire variants emitted light using test beam settings.
Checked yaw, tilt, mirroring, building attachment and removal, group and
power changes, invalid replacement, resize and whole meshes. A point-light
test kept the housing visible and confirmed that an unbound lamp, a second
housing and a child guard each produced occlusion where the lamp's own
housing did not. Captures are in `build/launcher/fixtures/fixture-jbt775uv`.
The existing lamp, building, tree, terrain and water checks passed.
No in-game test. The game was running, so the executable stayed in
`build/native-viewer/RelWithDebInfo`.

## Moving vehicles (16 December 2026)

`setVehicleMotion` moves one road vehicle or a locomotive with up to 31
wagons on a prepared route or explicit path. The preview clock drives speed
ramps, wheel rotation, bogie yaw, the lead vehicle's movement clip and
particle outlets. `setVehicleSound` switches one positional C3D event
without rewinding. [Commands and two startup examples](../native-viewer-playback.md)

Fixed intermittent XAudio2 voice creation failures during bank loading and
resize. The viewer stages the selected event with its original curves and
sample data and an explicit WAV format extension length in its private cache.

RelWithDebInfo and seven focused CTests passed. The hidden C3D 1.2.0.9
viewer ran against an isolated engine with gameDev media and Infrastructure
definitions. Repeated checks covered a KmZ 5320, a BR 80 and two Box066
wagons, steam and exhaust, muted event switching, pause, rewind, braking,
reverse and device recreation. A 163 and wagon followed an explicit bend.
Both startup examples rendered with muted audio and an added seek.
Stationary playback checks passed. No speaker or in-game verification.
The game was running so the executable stayed in
`build/native-viewer/RelWithDebInfo`. No launcher or editor UI changes.

## Building and vehicle preview playback (15 December 2026)

Added an opt-in frame clock, C3D NMF/NAF playback, native particle emitters,
and live camera-relative C3D sound. Vehicle profiles resolve in script order.
The viewer can exercise individual rigid wheel and bogie nodes, with explicit
bogie yaw. The vehicle stays in place. [Commands, limits and sample](../native-viewer-playback.md)

RelWithDebInfo built. Clock, time-of-day, running-gear and sound-profile CTests
passed. The hidden viewer ran against a separate C3D 1.2.0.9 installation
with gameDev media and the Core shader fixture. Checked a turbine pose and
rewind, diesel smoke expiry, a muted loop beyond the WAV duration, a one-shot
ending, BR 80 moving rods with all three emitters and a queued engine sound,
device recreation, and rigid wheel roll and bogie yaw on the 163.
Terrain lamp occlusion and water glint checks passed. No in-game test or
speaker verification. The game was running so the candidate stayed under
`build/native-viewer/RelWithDebInfo`. No launcher or editor UI changes.

## Core world lights (14 December 2026)

NativeViewer uses the selected installation's compiled Core effects for
buildings, terrain, trees, roads, vehicles and water. The viewer's old road shader
copy and its build step are gone. Without compatible Core effects the viewer
can render a scene without world lights. [Inputs and limits](../../NativeViewer/README.md#world-lights)

Saved building lamps and explicit point, spot and rectangular lights use
Core's grid and depth atlas format. Buildings and foliage block light.
The preview updates depth on scene changes, with a limit of 32,768 caster
draws per rebuild. Vehicles receive light in the main pass. Road lamp decals
and glows remain separate. Core's height-aware effects sample the live C3D
terrain texture, including brush edits. Each effect enables blocking only
when it has all four height inputs. Core's water effect lights the tiled
surface in the normal and weather-transition passes.

The RelWithDebInfo viewer installed in `gameDev/WorldOverhaul/include` has
SHA-256 `CBADBF34DBEFFFF8FAF8CD34C3F4941D41874EFA06F3EB1ED9C68FEC1B90C830`.
Five targeted native tests and both sheet suites passed. The installed
Core DLL matches the build for `f20e7d3` (SHA-1
`63a6586e7d138b107f66f4048a7e10930c86309b`). The 13 December gameDev
cache still has seven effects and no height inputs. All 17 shader files
and six composition files kept their hashes. The viewer uses stock water
and terrain mode 0 until Core stages the new effects at first world load
and the viewer restarts.

For the stable check, an isolated installation used the effects generated
by Core's `f20e7d3` library. All 14 hashes in section 13 of Core's guide
matched. All eight effects, including Infrastructure's road, were byte
identical to the earlier test set. Viewer `a7d09e1` passed both lighting
suites with standalone C3D 1.2.0.9. The game was not launched.

A ridge blocked the lamp. In debug mode the far slope changed from red
to green on the first frame captured after cutting a channel. Water
showed a glint at night and during a weather blend, with zero responding
pixels in the dry control region. With lamps off, the six-frame mean of
each RGB channel in the daylight water sample was within 0.1 of stock
on a 0–255 scale. Waves move between captures.

Stable evidence is under `build/launcher/wlf20e7d3` (see `shader-pins.txt`,
`ground.log`, `general.log` and `diagnostics.log`). Earlier mode and tap
checks are in `build/launcher/native-wl-ground-4259ac3/modes.log`.

## Three-column model sheets (14 December 2026)

The installed viewer generates 2000 × 2370 model sheets with three texture
thumbnails, eleven views and the luminance table. Full material and lighting
data remain in the JSON. Road sheets retain their fourth column. Both sheet
smoke tests passed. The installed ER200 capture matched the previous eleven
camera and lighting configurations. The RelWithDebInfo executable in
`gameDev/WorldOverhaul/include` has SHA-256
`9842924E1999C86890EE44C26C4A2059F59C8C7829A233F0AF33C8F28573B4B2`.

## Vehicle orientation, sheet paths and engine log (14 December 2026)

Standalone models, `loadModel` and model sheets recognise a sibling `script.ini`
with `$TYPE VEHICLETYPE_*`. They select the vehicle shader and ask the native
mesh loader to mirror X once. Buildings keep the generic orientation. For
loose exports, specify `--model-shader vehicle` or `shaderProfile` on
`loadModel`. Explicit assembly instances keep their own mirror settings.
Model sheet JSON records `modelShaderProfile` and `mirrorX`. The vehicle
catalogue reads the four era keys independently of an empty Core `hideDLC` list.

`--out` and `--output` select the same PNG path for model and unnamed road
sheets. Models also accept a folder. Each engine start refreshes one
`c3d-viewer.html` beside the executable, using the existing private cache
so simultaneous viewers cannot append to each other's logs. Cross-volume
builds and filesystems without hard links publish on exit.

Vehicle fixtures, installed catalogue checks, model and road sheet smoke
tests and an overlapping viewer check passed. The installed viewer generated
eleven-view sheets of the covered wagon and ER200 motor car. At identical
cameras both standalone side captures matched explicit mirrored vehicle
instances pixel for pixel. Verified with the installed engine outside the game.

## Basic rail class editor (12 December 2026)

Infrastructure and Create content open the same editor for existing rail classes.
It edits operating limits, equipment spacing, appearance references and bridge
limits. The name appears as plain text. The wood and concrete profiles show their
individual class names since both use the builder label Standard. The Metro
class opens for viewing only. It remains selectable for rail definitions. Save validates
and patches only the selected profile in `config/infrastructure/rails/profiles/rail_classes.ini`.
The direct route is `worldOverhaul.exe --edit-asset rail_classes CONVENTIONAL_CONCRETE`.

The class selectors for tracks, rail bridges and guideways open this same
Basic/Advanced editor from Edit rail class. Saving a shared class returns to
the filtered selector and refreshes the class choices. Selecting a different
class still requires confirmation. Closing the selector refreshes the current
definition's inherited values and preview without replacing the unsaved draft.
Metro remains selectable with editing disabled. In Content creator mode the
catalogue and selectors show a disabled Create new tile marked coming soon.
The older Appearance/Details editor has no launcher entry point.

Basic opens by default. Track includes the initial and maximum selectable curve
radii. Both must be positive, and the maximum must cover the minimum and initial
radii. Equipment shows sleeper and mast spacing. The editor preserves any
legacy track builder bypass, badge and tutorial directives without displaying them.
Advanced edits gauge, width and six track heights or dimensions. Network uses
removable selections for vehicle groups, service groups, connections, supported
forms and required phases. Upgrade category is a single choice. The editor checks
shared gauges, distinct train and service groups, installed rail connections
and known construction phases on Save. It preserves curve sampling, bridge
clearance, placement mode and metro geometry without showing those controls.
Switching tabs preserves the draft and camera.
The seven standard classes provide all nine optional train dynamics directives.
The viewer and definition validator check the same ranges and argument counts
as Infrastructure. A single service brake rate applies to passenger and freight
trains. Advanced shows separate rows for rolling resistance A and B and for
passenger and freight braking. An empty freight field shows the inherited rate.
The settings take effect only when rail dynamics is enabled in Infrastructure.

On Basic, two panels sit side by side above the viewer. The six component rows
and the catenary and signal sets share one modal tile picker. The first tile,
Create new, and the lower-left Edit model action are disabled placeholders.
The current choice opens highlighted. Select updates the draft and preview.
Cancel leaves both alone. Default for signals restores inheritance from
Infrastructure. The picker reads catalogue artwork for the viewing era, shows
the rails from local DDS files and draws a shaded view of small models such as
the metro third-rail holder when no catalogue preview is available.
The Bridges panel lets users allow crossing over buildings. It shows the class
permission to split and merge as a disabled checkbox and omits side clearance.
Saving preserves both protected values as authored.
Guideway models come from the bridge definition and remain read-only. No model,
material, texture or catalogue JSON is written.

The bottom viewer shows a static scissors crossover with one approaching train
on each track and regular and chain signals. Both tracks extend another 100 m
at each end. Opening and Reset view keep the trains and crossover in frame.
Conventional, narrow-gauge and high-speed track use overhead wires. Metro uses
its contact rails. Monorail and maglev use their guideway sections for the X
when the class permits splitting and merging. The crossover is a viewer example
with a compact curve radius range, independent of in-game switch operation.

An isolated native run rendered all seven installed classes. The revised
controls were checked on concrete, monorail, narrow gauge and metro. Only metro
produced the wall and strip layers in those runs. On a copied concrete profile,
choosing wooden sleepers changed the rendered model and increasing the signal
offset by 0.2 m moved all four signals. Save and reopen preserved just those
edits, the two curve radius changes, a speed change and the explicit signal pack.
The launcher rail class UI, editor-token and native profile tests passed.
The offline Infrastructure registry test read 77 dynamics fields from each of
the standard and gameDev profiles. The checks did not enable train dynamics.

## Railway crossing catalogue editor (12 December 2026)

Infrastructure's Railway crossings page opens the shared assembly editor for the
signal pole and moving barrier arm. The era selector loads each part's model,
material, hinge settings and warning lamps. The preview places a pair of units
on either side of a fixed two-lane road and single-track crossing. Select a
part to focus it, or use Reset view to return to both units. Open and Closed
change the preview pose. Closed shows alternating warning lamps using their
authored flash groups and glow. Saving captures a complete crossing thumbnail.

An isolated native editor run checked both sections, opposite units, open
and closed poses, alternating mid-era lamps and the Old appearance. The
catalogue suite exercised model replacement, blank creation, save and reopen,
and native validation in all four era slots. The editor opens directly with
`worldOverhaul.exe --edit-asset rail_crossings native_1`.

## Rail preview trains (11 December 2026)

Track, tunnel, railway bridge, guideway and rail class previews load their example
vehicle from `vfx/launcher/trainmodels`. Conventional wood and concrete share
CONVENTIONAL, and narrow gauge uses NARROW_GAUGE. Overhead and integrated power
select the corresponding _E model for those families. HSR, METRO, MAGLEV and
MONORAIL each have one model. The 200 m monorail preview couples its supplied
head to the Workshop cars when available. Rail definition icons omit the example train.

An isolated C3D editor run rendered all eight supplied models, including a
live power change on concrete, a metro at the tunnel entrance, a curved railway
bridge, both guideways and the HSR class preview. A separate icon capture
confirmed the track-only image and the train's return to the editor.

## Surface rail definition preview (11 December 2026)

The definition editor renders a 200 m ground track with the selected signal
set’s blue chain signal 20 m before the centre and green regular signal 20 m
after it. Both face the same approach at the rail class’s lateral offset.
Opening or resetting a surface track frames the two signals broadside with
the rails crossing the lower part of the view. Old, Mid and Late in the
viewport select the same era as the construction price buttons. The rail
definition preview uses the grow season. The electrification menu offers
Integrated on tunnels and on classes without an assigned catenary set.
Previously authored power modes survive opening the editor.
An isolated Concrete railway editor capture confirmed the 200 m length, both
mid-era signal models, their positions and two active signal billboards.

## Monorail track preview (11 December 2026)

Opening or resetting a guideway frames its centre broadside with room ahead
for the signal. Generate icon renders the middle of the guidebeam diagonally
from lower left to upper right in the 96 px icon. The photograph includes
one installed Monorail tower under the beam, afternoon grass and sky. The isolated Monorail
editor generated the icon and retained its opening and reset camera poses.

Change rail class is available for track, tunnel, guideway and railway bridge
definitions. After a class has been selected, the picker restricts changes to
the current profile's UPGRADE_CATEGORY. Form and bridge-type compatibility
apply when choosing an initial structural template. The isolated Monorail editor showed a single Monorail tile.
The guideway settings row shows crossing height tolerance, minimum height
and maximum span. The preview reads pillar distance from the stored definition. Deck vertical offset is
under Advanced settings.

The Monorail and Maglev track previews use a 200 m beam and a 185 m orbit
visibility limit. The Monorail fixture adds the installed single 10 m towers,
the EPS P30 trainset from its vehicle script, and one regular rail-class signal.
An isolated native render showed six cars seated on the beam with a green
signal facing the lead cab 14 m ahead. The rail definitions stay in the
preview fixture throughout the capture. The camera policy test passes with the
current length-based top-road framing, guideway pivot and rail class tails.

## Utility definition previews (11 December 2026)

The definition editors use the line terrain and native underground mode for
assembled utility runs. Square asset captures refit the line to the icon frame
before restoring the editor camera. The gameDev build was installed after
native captures of 15 definitions and a heating icon with both ends and all
four supports visible.

## Electricity line terrain and framing (2026-12-11)

Cable line previews switch to the native underground lighting and translucent
surface pass. The model-side capture command fits an orthographic right-side
view to the loaded meshes and returns transparent BGRA pixels for line icons.
The Debug build was installed in gameDev. Tests and visual checks were skipped.

The electricity definition preview uses a level 4 km × 4 km grow-season grass
field. Opening the preview or pressing Reset view fits the full line side-on,
including the outer towers and the wires. Resizing the default view refits the
line to the new viewport. Manual orbit and zoom remain available.

The Debug viewer and managed editor assemblies built and were deployed to
gameDev. The launcher was restarted on the 34 MW line. Tests and visual checks
were skipped for this quick fix.

## Bridge type editor river crossing (2026-12-11)

The road bridge type editor and its saved catalogue thumbnail now use the same
native crossing between two dry banks. The Infrastructure span planner places
the draft's deck pieces, side walls and pillar stacks. Curved previews follow
the installed bridge smoothing setting.

The Release editor showed five primary spans and two end pieces for the straight
steel truss, and 18 secondary sections for curved concrete. Both met the banks
and produced a 512 × 512 thumbnail. The catalogue suite, bridge placement,
terrain, junction mesh and model sheet checks passed. The three installed
gameDev binaries match the captured build. Verification used the native editor.

## Model sheets (2026-12-10)

The installed viewer accepts `--model <file.nmf> <file.mtl>` for a sheet of
eight daytime ground views, two daytime roof views and one right-side night
view. The night view uses the same camera as the daytime right view.
`--output` accepts a PNG filename or a folder and the viewer prints the
completed PNG path. A JSON beside it records the material and all eleven poses.

The Release model and road sheet smoke tests and the junction mesh test passed.
The installed gameDev viewer rendered the fire station into a new output folder.
Its sheet and camera records were checked. The separate camera policy test
still fails its road top-view assertion at line 75, also reproduced on the
unmodified parent revision `d4efca9`.

## Bridge type catalogue preview (2026-12-10)

The asset editor can place a complete bridge specimen in the native bridge channel. The orbit camera frames the visible decks and supports above the waterline. The 512 × 512 catalogue capture uses its own fitted camera and restores the editing view. The installed steel truss editor and an isolated capture verified both deck sections, the three pillars and water reflections.

## Material and lighting column (2026-11-26)

Road and cube sheets show the loaded C3D material in the fourth column beside
the texture previews. Each phase row lists its lighting, weather, shaders and
post effects. The three cameras share the phase. Each view gets its own
measured and adapted luminance readings.

Verified the road and cube sheets, source-map order, texture fallbacks and a
material binding slots 7 and 40. The tester's regenerated 3680 × 2770 mud-road
sheet has twelve matching 2560 × 1600 PNG/JSON pairs. The thirteen original
game JPEGs match their pre-capture hashes.
Tester EXE SHA-256: `1d81fd6a1c68a9a61f7307800adef90c01197d2e032b0adaff569ca8e1e2761c`.

## PNG capture and frame metadata (2026-11-26)

The tester viewer saves lossless PNGs with JSON sidecars. Named comparisons
publish all twelve PNG/JSON pairs and the sheet pair together. The viewer reads
active lighting, shader tables, fade and post effects after composition.
The post record also includes the measured and adapted GPU luminance on the
verified tester and Dev C3D builds. IPC photo calls accept `includeLighting`.

Verified single-frame and sheet capture, PNG decoding, named replacement on
rerun, road and cube tiles, halfway sunset-to-night fade, and underground
lighting. The tester mud comparison was recaptured at 93.38 degrees. All
thirteen original game JPEGs passed their hash checks. The previous viewer
JPEGs and binaries are in `WorldOverhaul_build/viewer-png-20261126-094747674`.
Tester EXE SHA-256: `1c3c0cd7ee35630e69fa6cfd8f59db82fdb509588fb98067a9cd7d35dcfac1b7`.

## Named phase captures (2026-11-25)

Road and cube sheet rows follow Core’s `setDayLight` moments. Dawn is cycle
date 9 at 30 s, Day is 1 at 45 s, Dusk is 6 at 30 s, and Night is 8 at 15 s.
The `--phase` and `setPhase` entry points use the same named samples.
Material sheets present five frames after each phase change and ten after
each camera move before reading the next frame. This follows the game
comparison tool. In the tester mud-road control, changing only the season
of the surrounding terrain shifted mean road brightness by 2.5–4 levels
on a 0–255 scale across dawn, day and dusk.
The chronological row order was verified on tester road and cube sheets.
The refreshed named mud road sheet matched all twelve individual shots.

Road material sheets accept `--road-heading` in degrees from world +Z toward
+X (default 90). The road geometry, camera poses and lamp rows share the
heading. The tester mud road was recaptured at 93.38°, matching the logged
game placement. Plan-view rut brightness profile correlation at dawn changed
from −0.76 to +0.996. The day and dusk profiles also match; absolute brightness
still differs. Before/after evidence: `WorldOverhaul_build/mud-heading-20261125-210019458`.
The installed tester build for the heading comparison has SHA-256
`4d4cc3aff0bc3a1eeaee0441b08a14515fe2b1e252d63b7a05ddbb54d24b0c23`.

The exposure candidate times consecutive renders so C3D's HDR adaptation includes
presentation and time between frames. It passed the named road, cube sheet and
hidden clock smoke checks with tester assets. Mean absolute road brightness error
over the nine dawn, day and dusk photographs fell from 12.5 to 7.4 on a 0–255
scale. The two angled dawn views moved farther from the reference. A separate
fixed-camera control measured dawn at 87.6 after night and 79.3 after day after
15 frames at 30 Hz. Both reached 85.0 after three seconds. The game's prior
exposure is unknown. In a separate 30 FPS comparison, enabling the tester
world's depth of field and ambient occlusion settings changed the nine
dawn, day and dusk road crops by less than 0.05 levels each. The baseline
rerun reproduced all twelve JPEGs byte for byte. These post effects were
tested in a separate executable. The exposure candidate is available in
`WorldOverhaul_build/mud-exposure-20261125-211258791` with the measurements.

## Native sun and moon cycle (2026-11-25)

The preview clock samples the game's moving-light cycle for clear skies. The first
material sheets used 06:30, 12:00, 18:00 and 00:00. The shared Dev viewer passed native
direction readback at all four times and at intermediate dawn and dusk blends,
including the midnight wrap and viewport resize. Evidence and the mud road sheet
are in `WorldOverhaul_build/native-lighting-20261125-141118821`.

## Road and cube material sheets (2026-11-25)

The Dev viewer accepts `--road <material.mtl>` and `--cube <material.mtl>`.
Each PNG shows the three bound material maps and twelve native views. By default,
road sheets place streetlights on both shoulders. `--no-lights` omits their poles,
glow and ground lighting in every view, including when combined with `--no-divider`.
The four lighting phases still run. The cube uses only scene
lighting. The CLI returns the absolute PNG path on stdout. The 120 m road has
two 4.6 m lanes and a 0.5 m catalogue asphalt divider by default. Passing
`--no-divider` puts the two lanes edge to edge at a total width of 9.2 m
and positions the streetlights at the new shoulders. The tester's
`comparison/mud_lane_no_streetlights` capture verified both flags across all
twelve frames against the camera and scene lights in `comparison/mud_lane_no_divider`.
The sheet uses the production lane geometry
and the first diffuse DDS header to set the repeat distance, with a 1 m
fallback. Elevation uses the selected game's infrastructure builder constants.

Road, bridge and material-sheet lane strips use the same C3D vertex conversion.
Consecutive lanes with the same surface alternate 0° and 180° regardless of
traffic direction. Each lane retains its longitudinal phase before the rotation.
With `--no-divider` the second sheet lane starts at +0.61803399 of a repeat and samples
the half-turned material. With the divider, the right lane is strip index 2 and has a phase
of +0.23606798. Direct and catalogue lane materials use the slot-0 DDS dimensions,
foundations use the full width, and road tram overlays repeat every metre.
The viewer also reads line profiles from the installed flat markings catalogue.

The installed Dev viewer rendered the two-lane mud sheet in
`WorldOverhaul_build/mud-lane-sheet-20261125-133448994/mud-lane.png`. The
directional chart in that directory passed all 1,328 swatches for the restored
rotation, including the 1 m fallback.

The Dev viewer loaded the installed Brick road through the editor command and
rendered the stock and editor brick material sheets in
`WorldOverhaul_build/road-surface-mapping-20261125`. The directional image
fixture passed all 1,328 swatches, including the DDS and 1 m fallback cases.
The direct/catalogue geometry and crossing checks passed. Two broader fixture
assertions still use the old road length and junction positions.

The installed Dev executable produced two 2000 × 2370 cobblestone sheets in
`WorldOverhaul_build/surface-uv-20261125`. Native pixel checks there cover slot
assignment, source aspect ratios, lane phases, the 1 m fallback, lighting on
both road shoulders and material replacement across all twelve cube photographs.
The cube mesh is embedded in the executable. The general asset-scene regression
also passed using an isolated native-tree catalogue fixture.

The original three-row capture and path-handling checks are under
`WorldOverhaul_build/surface-sheet-20261125`. Checks there covered game and
material-relative textures, long paths, Cyrillic filenames, automatic exit and
output collisions. An ordinary corduroy road preview matched its pre-change frame
pixel for pixel.

## Footpath definition editor (2026-11-21)

The ground-road preview reads a footpath draft using its registered family,
including its surface, foundation and repeated objects. Surface and lamp picks
refer to the edited lane. The viewer omits illustrative road junctions and
ordinary truck traffic for a footpath.

A hidden Dev C3D run widened Brick footpath with lighting from 3 m to 5 m.
Both frames kept the same camera, two surface layers and 18 lamps at 14 m
spacing. The original definition was unchanged. The capture and IPC state are
in `WorldOverhaul_build/footpath-editor-20261121/native-probe/c3d-13c6fd8a`.
The focused `native_viewer_road_tests --footpath` check also passed for a new
draft with staged assets and first-person surface and lamp targets.

The footpath icon command photographs a continuous 15 m section, or the whole
path if shorter. All paths are photographed diagonally from 57° above the
horizon. The camera centres on a local detail such as a bench or lamp. The raw
icon photo omits native Forestry and its shadows so the editor can identify
trees with a separate badge. The original paving, tree surrounds, lamps and
furniture retain their authored placement and scale. The normal editor view
keeps its complete 3D trees. The capture reply includes the camera and world-space
ends of the section. The viewer restores the displayed camera, first-person
markers, season and time of day after the photograph.

Twelve C3D captures of plain brick, lit brick and two furnished paths at
960 × 540, 300 × 600 and 1080 × 210 all included both ends of the selected
15 m. The visible centreline through the complete square measured 16.71 to
16.85 m. Native frames and projection measurements are in
`WorldOverhaul_build/footpath-icon-20261121/projection/final-high`.
Separate hidden captures confirmed the stone wall, hedge and cable barrier
meshes at the authored 2 m starting station and 8 m repeat spacing.

Hidden native captures with and without 25 trees confirmed that Forestry
disappears from the raw icon while the authored tree surrounds remain visible.
The same editor camera showed intact trees before and after capture.
The frames and pixel comparison are in
`WorldOverhaul_build/footpath-icon-20261121/forestry-overlay`.

## Building island ocean and horizon (2026-11-19)

Building presets draw a 4 × 4 km native water surface. A radial mask on the
game's particle shader blends its outer kilometre into the current sky fog
colour. This keeps the inshore water visible from a high orbit. Terrain
sampling and excavation use the original 2 km heightmap.

The native captures measured all four edges at 2,000 m from centre within 0.1 m.
They cover all three islands, daytime, dusk, midnight, high orbit, excavation
and a return from a legacy preset. All 16 checks passed in
`WorldOverhaul_build/building-ocean-20261119/run-114229-527334`.

## Building islands in a 2 km sea (2026-11-19)

Building presets stage the game's matched 2048 × 2048 heightmap, collision and quadtree.
The native grid spacing is 0.977 m and each scene keeps its edited height samples while the
viewer is open. Ground slopes meet the sea on every side. Island cameras and picks use a
6 km far plane. The terrain shader retains the native distant shadow fade.

The terrain profile test and 27 native scene checks passed on the Dev helper. The coastal
shore crossed sea level along a 300 m straight line and all three sites retained a level
500 m square. A 1.3 m radius brush cut 4.0 m with neighbouring points 1.95 m away untouched.
A live transition to a 512-sample legacy scene and back retained edits, model and camera.
See `WorldOverhaul_build/building-islands-20261119/run-112201-923102`
and `terrain-cache-check/live-result.json` under the same build directory.

## Editable building heightmaps and exposed plot edges (2026-11-19)

The coast building site sits at Y=4 m with its shoreline 100 m from the southern edge.
The other two sites retain their Y=50 m elevation. Ground selection, brush shape and
depth operate on the native C3D heightmap. Each preset retains its changes on resize
and switches. Cuts below Y=0 m expose water. The perimeter mesh follows the edited
heights, including the edge of a brush stroke. Mountain rock coverage uses the local
terrain gradient with the game's rock diffuse, normal and winter material.

The terrain profile test passed, as did 47 native rendering and collision checks on
the deployed helper. Side-on captures cover all four edges, a 55 m excavation through the
plain's water table, independent reset, switching presets and reopening a clean session.
See `WorldOverhaul_build/building-terrain-edges-20261119/run-110416-235115`.

## Initial Building Editor landscapes (2026-11-19)

The three building terrain presets use a 500 × 500 m heightfield. In the initial version
each had a level central site at Y=50 m. C3D renders the seasonal terrain materials and the water pass. The
building plot bounds the water grid while retaining the viewing camera for lighting,
foam and reflections. Terrain changes synchronize the render quadtree with the collision
heightfield.

The terrain profile test and 29 native viewer checks passed on the installed build. The
captured area measured 499.9 × 498.4 m within pixel resolution. The shoreline measured
99.4 m from the southern edge. Captures also cover mountains, lighting, winter, resize
and restoring the legacy terrain. The Dev helper matches the verified executable in
`WorldOverhaul_build/building-terrain-20261119/publish/include`. Captures are in
`run-103403-919738` and `reflection-103430` under the same build directory.

## Seasonal bridge accessories (2026-11-17)

- The shared bridge/rail model adapter now accepts seasonal-only material
  bindings, using harvest initially as the road preview already does. All
  season paths remain available; missing material bindings still fail.
- Fix addresses the matching bridge planter preview error without changing
  catalogue assets. RelWithDebInfo build passed (existing warnings); EXE/PDB in
  WorldOverhaul_build/editor-refresh-20261112/native-preview/native/RelWithDebInfo.
  Root deployed EXE/PDB with the managed handoff fix to tester/include and
  launched Stone tee road as an unsaved steel truss bridge. No tests/checks or
  live verification; game untouched.

## Authored bridge surface clearance (2026-11-16)

- Martijn now explicitly selects SURFACE_VERTICAL_OFFSET per bridge: zero by
  default and 0.10 m for wood. The launcher-owned parser accepts one finite
  signed value in road-bridge definitions only. DECK_VERTICAL_OFFSET retains
  its separate pillar support-depth meaning.
- Removed the former fixed 0.10 m structural-model drop. Planner deck samples,
  deck/side/pillar records and pillar stacking remain unchanged. A separate
  published lane course receives the surface offset once before probe geometry.
  Lane surfaces, lines, wires, direction arrows, repeated objects, lights and
  walking/edit targets therefore share the offset. Only the demonstration's
  short ground approaches taper back to zero at the ends. Rail behavior and
  the late BridgeDeck surface pass remain unchanged.
- Optimized RelWithDebInfo NativeViewer and DefinitionValidator builds passed
  (existing conversion/shadowing/linker warnings). Viewer output is under
  WorldOverhaul_build/bridge-editor-20261114/native/RelWithDebInfo; validator is
  under WorldOverhaul_build/bridge-surface-datum-20261115/validator/RelWithDebInfo.
  Root deployed matching viewer/validator/launcher outputs and PDBs to tester
  and reopened Wooden combi. Receipt/backup:
  WorldOverhaul_build/bridge-surface-offset-20261116/delivery.json.
  No tests, visual verification or game launch. Infrastructure game-side
  support is outside this launcher change.

## Wooden bridge overlap and offset correction (2026-11-15)

- Removed the surface-course lift described below after Infrastructure owner
  Pavel confirmed DECK_VERTICAL_OFFSET is support attachment depth, not surface
  elevation. Lane layers, attachments and walking/edit targets again follow
  the original course. Pillar world-height fix and late Bump/BumpSnow remain.
- Wooden deck upward faces lie above the lane axis and hide the selected lane
  material in production too. Other bridge models have deck tops below the axis.
  Keep all lane layers; do not suppress wood surfaces or alter authored meshes.
  Any new wooden-surface rule awaits Martijn's decision and Infrastructure's
  implementation before the viewer adopts it.
- Optimized native build passed (existing LNK4075 warning); EXE/PDB deployed to
  tester include and --new-bridge reopened. Backup under
  WorldOverhaul_build/bridge-axis-restore-20261115. No tests/checks or visual
  verification under the standing quick-fix workflow. Installed assets,
  definitions, catalogues, configuration and game DLLs unchanged; no game launch.

## Superseded bridge deck surface lift (2026-11-15)

- This temporary change incorrectly interpreted the deck offset: previews applied the definition's
  DECK_VERTICAL_OFFSET to the surface course after structure planning. An absent
  token adds zero. Lane materials, overlays/wires, markings, walking/edit targets,
  repeated objects and lamp ground heights share that adjusted course. Ground
  approaches transition to the original land elevation at their outer endpoints.
- Structural deck and pillar records remain unchanged; the late Bump/BumpSnow
  surface pass is retained. Source/asset inspection found the selected gravel
  retained in the draft and wood plank tops above the former zero-offset surface.
- Optimized native build passed (existing LNK4075 warning). EXE/PDB deployed to
  tester include and --new-bridge reopened; backup under
  WorldOverhaul_build/bridge-deck-offset-20261115. No tests/checks, screenshots or
  runtime visual verification, per quick-fix workflow. No game launched and no
  installed definitions, catalogues, assets, configuration or game DLLs changed.

## Bridge lane surfaces and pillar feet (2026-11-15)

- Bridge span surfaces now use the existing BridgeDeck profile: Bump/BumpSnow
  in the late pass after structural models. Ground approaches remain ordinary
  Road/BumpBias; wires retain their pass. No artificial surface lift. This follows
  BRIDGE_FORM_POLICY_RESTORATION.md's native 140588E60 pass and Pavel's owner
  guidance about the production bucket routing.
- Pillar planning uses the displayed terrain preset and native absolute world Y.
  Previously local ground 0 plus the scene's +10 m lift stopped stacks above
  water. Course and attachment heights now enter the planner in world space;
  samples and structural positions convert back once for normal scene placement.
  End ground is max(terrain, WATER_LEVEL); fixed profile attachment heights stay
  authoritative. Native -1 m foot floor, mesh-min-Y repetition and stack cap are
  unchanged. Pillars submerge by the native rule, not necessarily to a deep bed.
- Optimized native build passed with existing warnings, EXE/PDB deployed to
  tester and --new-bridge reopened. Backup under
  WorldOverhaul_build/bridge-surfaces-pillars-20261115. No tests/checks, captures
  or live visual verification; installed content and game DLLs unchanged.

## Bridge editing and INI material bindings (2026-11-15)

- Road bridges publish surface targets every 25 m plus authored lane ownership
  for lights, furniture, barriers and poles through the existing edit protocol.
  Structural meshes stay uneditable; rail bridge editing remains excluded.
- First-person bridge walking interpolates deck elevation along the grade and
  retains the existing 1.70 m eye offset. Sideways editing retains deck height.
  Ordinary road walking and fixed bridge orbit/reset framing are unchanged.
- Shared descriptor loading binds INI MODEL roles to same-batch MATERIAL roles,
  preserving explicit catalogue bindings. The first deployment still failed:
  paired INI materials deliberately have createNativeObject=false because C3D
  loads them with the mesh. The offline adapter now registers their runtime
  path descriptors too, leaving registry creation flags intact. No side meshes
  are required for straight bridges. Errors say "Preview model", not "Rail model".
- Follow-up optimized native build succeeded (existing link warning). EXE/PDB
  deployed to tester and --new-bridge reopened; backup under
  WorldOverhaul_build/bridge-material-descriptors-20261115. Initial copy hit the
  exiting viewer's file lock; normal copy succeeded after process exit. No tests,
  checks or live visual verification performed.
- Optimized native build passed with existing warnings; EXE/PDB deployed with
  four managed payloads and tester --new-bridge reopened (PID 104204). Backup:
  WorldOverhaul_build/bridge-camera-controls-20261115/delivery-104115/backup.
  No tests/checks, captures or live visual verification; no game launch.

## Road bridge editor profile (2026-11-14)

- Ordinary road bridge previews now use short ground approaches and three
  actual PlanStructure segments: ascent, level span and descent. Existing
  definition primary/end/pillar/side models are instantiated from structure
  records, with no artificial platform or bend of a whole rigid span.
- The editor requests 250 m and a 10 m peak. Authored maximum end height and
  grade constrain the peak/ramp length. Positive minimum-height, level-only,
  IS_RAMP and very short definitions retain a valid level span with a diagnostic.
  Rail bridge behavior is unchanged.
- Procedural lanes, markings/wires, trees, objects and lamp pools follow the
  same course. Lane normals/tangents include slope. The launcher-owned preview
  reader overlays adjacent unsaved bridge assets before its original source
  folder, without changing runtime asset resolution or installed resources.
- Optimized managed build passed with zero warnings/errors; native EXE/PDB
  passed with existing compiler/link warnings under
  WorldOverhaul_build/bridge-editor-20261114. Exact inventory/output paths and
  limitations are in that folder's report.md. Subsequently deployed EXE/PDB
  with the authorized launcher blank-name preview fix; fresh road editor
  launched (PID 102792). Backup: WorldOverhaul_build/new-road-preview-name-20261114/
  delivery-210301/backup. No game launch, tests/checks, captures or runtime
  probing; visual behavior is unverified.

## Junction seams, footpaths, camera and texture reloads (2026-11-14)

- Launcher-owned road cuts now use the host centreline frame and the branch
  carriageway edge midpoint. A first-lane/sidewalk physicalOrigin no longer
  shifts the sidewalk opening away from its curved replacement paving.
- Receiving sidewalk continuations keep their crossing route through the
  branch mouth. Paint includes the actual replacement lane triangles and the
  full flared width, retaining lane crossing permissions and marking support.
  Existing stop-line policy is unchanged; preview citizens follow decal geometry.
- Opposing-arm divider openings use driving-edge midpoints too, avoiding a
  displaced narrow intersection of first-lane-based mouth spans.
- T-junction object clearance respects the divider boundary in the host frame;
  a tree surround merely touching that boundary no longer counts as overlapping
  the opening (positive lateral overlap must exceed 0.1 mm).
- Each central footpath side requires only its own outer lane's pedestrian
  access. The central crossing still requires both sides and crossing permission.
- A/D can recenter an off-centre road whose projected width is narrower than the
  viewport instead of locking both keys; zoomed-in side limits remain in place.
- Staged material textures keep process-wide unique compact filenames, avoiding
  recyclable NTFS short-name aliases in C3D's retained texture cache. This is a
  source-confirmed collision risk; the reported purple frame is not live-verified.
- Native optimized EXE/PDB build succeeded in
  WorldOverhaul_build/junction-sidewalk-fix-20261114/native/RelWithDebInfo (compiler
  warnings remain). Includes current previously staged bridge support. After
  explicit user restart approval, deployed EXE/PDB with the managed refinement
  batch and requested Unter der linden standalone editor launch (PID 28428).
  Backup: WorldOverhaul_build/junction-sidewalk-fix-20261114/deployment-backup-165107.
  No tests/checks or live/visual verification; no game launched.

## Reusable road/rail bridge preview API (2026-11-14)

- Added `--bridge` startup plus `loadBridge`, `setBridgeEra` and `clearBridge`.
  The definition domain selects road or rail; source-definition, era, length
  (default 200m) and requested height (default 6m) are supported. Positive height
  is clamped to authored limits and both requested/actual height are exposed.
- Road bridges use launcher-owned `PlanStructure`, `structure_records::Build`
  and `BuildRoadGeometryProbeBatch`; rail bridges reuse their existing adapter.
  Includes spans, end pieces, pillars, mergeable side meshes and authored road
  attachments. Lamp pools use deck elevation. Existing shader profiles remain
  authoritative; no live manager or external source tree is linked.
- Appended managed options and client/viewport bridge API; era overlay/loading
  routing and 120-second load budgets include bridges. Existing editor pages
  are unchanged. The scene is a straight isolated finished bridge over the
  level preview ground, without junctions or simulated traffic.
- Native RelWithDebInfo EXE/PDB and optimized Release BuildingEditor DLL built
  into `WorldOverhaul_build/bridge-viewer-20261114`. Report and exact integration
  inventory are in that folder's `report.md`. No tests/checks, runtime execution,
  deployment, screenshots or game launch; visual behavior remains unverified.

## Full-length road overview (2026-11-14)

- Main road length is now 250m in the editor, native/managed road defaults and
  demonstration startup. Rail length defaults remain 200m. Junction stations
  remain one-fifth/four-fifths (50m/200m from road start).
- Top startup and Reset fit the main surface's full Z length horizontally using
  current aspect/FOV, centred on the road. Height uses its highest surface;
  side roads, props and previous 10m/20m margins do not drive framing. Reset exits
  ground mode to the overview. Resize recomputes the reset pose and refits an
  unchanged overview, preserving manually adjusted views.
- Optimized native/helper and managed launcher/editor builds passed; deployed
  EXE/PDB and Injector DLL/PDB + BuildingEditor DLL to tester include. Asphalt
  editor reopened (PID 73904). Backup: WorldOverhaul_build/road-length-250-20261114/
  deployment-backup-115349. No tests/checks, hashes or runtime verification;
  no game launch or installed definition/configuration changes.

## Camera guidance and centreline zoom (2026-11-14)

- Inward road CenterOrbit zoom reanchors target X to the main surface centreline,
  retaining the panned Z station. Reset now uses full-length framing; failed
  orbit moves restore the prior target. Outward zoom is unchanged.
- Native controlTip events: orbit once on first active hover with content;
  slide once after successful inward CenterOrbit wheel movement; ground on each
  actual entry (startup Ground waits for first hover). Managed client buffers
  startup events and viewport marshals them to UI-thread guidance.
- Tips appear top-centre for 4.5s using the shared control glass/font/border.
  Orbit then slide queue; mode changes clear obsolete hints. Ground wording
  names the actual Exit view button. Tip popup uses existing owner z-order,
  no-focus/input-transparent treatment and is excluded from bottom control inset.
- Native RelWithDebInfo EXE/PDB and optimized BuildingEditor DLL built/deployed
  to tester include; Asphalt road editor reopened (PID 84780). Backup:
  WorldOverhaul_build/road-camera-tips-20261114/deployment-backup-114842.
  No tests/checks, hashes, runtime verification or game launch; installed data
  and configuration untouched by delivery.

## Hover input and orbit panning (2026-11-14)

- CenterOrbit A/D pans in screen-horizontal direction with a centred moving
  pivot; W/S is ignored. The clipped main-road bounds set the pan interval:
  zooming in permits more travel, full fit closes it. Branches are excluded.
  Preserved-view reloads retain the target; reset realigns it. Explicit model
  auto-framing still uses its bounds centre. Limits use surface AABB geometry.
- Both orbit and ground input activate on scene hover in the foreground editor,
  without a click. Ground uses an eye cursor; the complete lower overlay band
  restores the arrow and suppresses camera gestures, keys, wheel and clicks.
  Hover never activates another application/background editor.
- Optimized native EXE/PDB and managed BuildingEditor built and deployed to tester
  include. Asphalt editor reopened (PID 16548). Backup: WorldOverhaul_build/
  road-hover-pan-20261114/deployment-backup-114412. No tests/checks/runtime
  verification, hashes or game launch. Installed data/configuration not edited.

## Registered footpath preview context (2026-11-14)

- Source now loads the centre connection through the owned registry's footpath
  parser/binder and normal geometry builder. Width, surfaces, foundation, UVs,
  overlays and repeated assets belong to the selected definition. Central zebra
  width and divider continuation follow it; pedestrian-access conditions and
  obstacle clearance remain. No installed definitions are modified.
- Fixed era table (T / X / path): Old uses custom road_corduroy / native
  road_gravel / pedestrianway; Mid and Default use road_brick / road_brickside /
  pedestrianway_brick_lamps; Late uses highway_3lanes / road_asphaltside /
  pedestrianway_aphalt_lamps. Authored path lamps use the selected era catalogue.
  No new public API, configuration or editor controls.
- Native RelWithDebInfo build succeeded in
  `WorldOverhaul_build/editor-refresh-20261112/native-preview/native`, with PDB.
  Parent deployed the helper EXE/PDB to tester include and reopened the Asphalt
  road editor (PID 44412). Backup: WorldOverhaul_build/road-era-surroundings-20261114/
  deployment-backup-113900. No tests/checks, hashes or game launch; runtime
  appearance remains unverified. Installed definitions/configuration unchanged
  by this delivery.

## Rail definition assembly (2026-11-14)

- Added startup `--rail`, `--rail-source`, `--rail-era`, `--rail-length`,
  `--rail-form` and IPC `loadRail` / `setRailEra` / `clearRail`. Managed options,
  client methods and viewport era controls use the same contract. Form defaults
  to the authored definition (`auto`); explicit forms must match. Length 1..1000m.
- Launcher-owned registry adapter resolves rail/bridge definitions and rail
  classes without identity writes. Owned pure rail/structure generators assemble
  metal profiles, ballast, flat ribbons, sleeper models, catenaries, metro
  walls/strips/holders, bridge spans/pillars/end pieces and tunnel tubes/portals.
  Catalogue disabled selectors suppress their layers; era/season materials use
  existing resource owners. Surface picking identifies rail layers as `rail`.
- Metro walls use native `fences/meshfence.mtl` + `BumpFences`; metro strips keep
  the class rail material even for tunnel stream routing. Powered metro uses
  masts instead of duplicate holders. Fixed native fence material has no class
  selector in the current registry. Details are in the material-parity research.
- Shared scene loading keeps rollback, camera/era/environment and resize state;
  model-only elevated classes can frame from structure meshes. Scope is one
  straight finished segment over level terrain. No network switches, rail
  crossings, trains, construction animation, live obstacles or attached buildings.
  Bridge display height is 6m clamped to the definition's supported height range.
- Isolated native RelWithDebInfo and optimized managed BuildingEditor builds
  passed in `WorldOverhaul_build/rail-viewer-20261114`. No tests, validation
  checks, hashes, deployment or viewer/game launch performed by the rail fork.
  Runtime/visual behavior remains unverified. The final native metro mappings
  are included in the parent's road-era-surroundings delivery. The managed rail
  API is included in the subsequent road-hover-pan BuildingEditor delivery.
- Handoff: `WorldOverhaul_build/rail-viewer-20261114/report.md`.
  Imports: `NativeSupport/import-manifests/rail-preview-20261114.md`.

## Centre path, ground camera and night lamps (2026-11-14)

- T/X scene junctions move to one-fifth/four-fifths of the host road. Main-road
  signal glows use the authored green lamps; side-road signals remain red.
- A central 3m footpath extends from both sides only when both outside lanes
  support pedestrians. The crossing additionally requires road-wide pedestrian
  crossing permission, using the existing paint and divider-path builders.
  Crossing metadata feeds stopped vehicles and pedestrians on the stripes;
  roadside objects are excluded from its connection/crossing corridors.
- Ground camera holds terrain height +1.70m, enters with level pitch, and uses
  WASD and scene-only mouse look. Ground movement polls keys over the active
  scene instead of requiring keyboard focus in the separate native process.
  Managed overlay layout sends its full bottom control-band height through
  setInput.groundControlInset, in physical pixels. Ground pitch maps the scene
  height to its look limits, reaching maximum downward look at that boundary;
  the entire lower band (including gaps) leaves the cursor free of mouse look.
  Exit view/Orbit/Escape restore the previous orbit view. The Reset
  group exposes mode buttons and receives typed mode events through existing IPC.
- Green X-junction paint retains junction identity: crossing citizens are
  omitted there and a through vehicle is prioritized on each main traffic lane.
  Branch red stops and centre-footpath pedestrians/stops remain. Actors are
  static examples, still subject to era assets and placement clearance.
- Roadside glows use the same yaw and mirrored X as their models. Authored
  vehicle LIGHT_FORWARD/LIGHT_BACKWARD points supply white/red night glows,
  transformed per part and branch. Forward lamps also use native carlight_decal
  ground patches: local lamp +7m forward at y=0.5, 16m texture quad, vehicle
  heading, EMISSIVE_Lights and native 0.5 alpha/night fade. User screenshot
  showed the initial split node/local-rotation version was not visible. The
  follow-up routes vehicle patches through the existing visible GroundLight
  world-plane construction, oriented to vehicle heading with identity local
  matrix. Native size/tint/offset remain; visual result is not yet established.
  Branch transformations include patch position/direction; rear lamps remain
  glow-only. This uses the same native queue draw as Infrastructure's headlight
  path, through the existing viewer billboard layer; no hook or source-tree
  build dependency was added. Native geometry evidence is recorded in
  research analysis/infrastructure/STREETLIGHT_EMISSION_PARAMETERS.md.
- Quick-fix: native RelWithDebInfo helper and managed BuildingEditor built and
  deployed to tester; latest forward-patch native build deployed with PDB and
  Asphalt editor killed/reopened (latest ground-plane correction PID 25912). No tests or runtime checks
  performed; visual/interaction results await user review.

## Main-road framing and traffic density (2026-11-14)

- Top framing, centre orbit and the zoom-out boundary use the edited road's
  ground layers; contextual T/X arms no longer enlarge those bounds. Fog still
  covers the complete scene.
- Crossing-stop examples no longer replace all distributed traffic. Successful
  vehicle placements are budgeted by road length (five per 200 m lane, normally
  one per 35 m branch lane), retaining direction, era and obstacle clearance.
- Quick-fix delivery: RelWithDebInfo native helper built and copied with its PDB
  to the tester; Asphalt road editor killed/reopened as requested. No tests or
  runtime checks performed. Visual result awaits user review.

## Launcher-owned source boundary (2026-11-08)

- NativeViewer now compiles only launcher-owned `NativeSupport` geometry, catalogue and appearance readers. No sibling Infrastructure/Core/Loader source tree or SDK is needed. Registry implementation is linked once through `launcher_content`; the adapter consumes `offline_content.h`, not a registry `.cpp` inclusion.
- Geometry/appearance provenance: `NativeSupport/import-manifests/geometry-appearance.json` records 107 source/owned hashes and the original revision. Adaptations only remove unused runtime host declarations from two CPU contracts and replace the tree reader's logging-header dependency with its existing severity value.
- `BUILD_TESTING` now governs every native test target. Asset-backed CTests require explicit `NATIVE_VIEWER_TEST_GAME_ROOT`; it is never inferred from a developer installation. The tree test verifies all rows in the supplied catalogue instead of a stale 41-row count.
- Isolated RelWithDebInfo output: `WorldOverhaul_build/launcher-standalone-20261108/native`; all 13 focused CTests passed against isolated fixtures (camera/time/terrain/fog/staging, road/crossing/junction/control geometry, vehicles, citizens and trees). Compiler read-dependency audit found zero sibling project source inputs. Game assets and C3D DLL remain runtime inputs. No deployment or game launch by this change; hidden baseline comparison is separately coordinated.

## Era traffic, seasonal crowds and native fog (2026-11-03)

- Implemented in `WorldOverhaul_build/road-users-20261103/publish` (optimized RelWithDebInfo, matching PDBs). Native road examples now use introduction-year-filtered trucks/trams/trolleybuses and complete native horse-cart assemblies. Configured Core era ranges are reread per load; no newer-era fallback. Citizen selection reuses Core `looks_data`/`looks_pick`, correct owned asset roots and native scale. All seasonal model/material sets use shared geometric anchors and are cached with the road.
- Pedestrian density targets one per 10m, with variation, pairs and both directions. Shared-lane walkers stay at the outer edge. Ground footprints reserve props, tree surrounds/trunks, lamp bases, vehicles and other citizens before placement; crowded lanes may show fewer people. Canopy overhang remains valid.
- Optional `--preview-fog`/`setPreviewFog` uses exported C3D lighting density/power setters, native colour and scoped restoration. Road hosts enable it; other hosts default off. It fades distant terrain while preserving nearby material lighting. At >=80 degrees downward it keeps native fog, because depth fog cannot surround a flat top view.
- Verification: six focused CTests pass (road/crowd/obstructions, vehicles, camera, time, terrain and fog policy). Core adapter checks cover four eras/three seasons/80 identities with 144 combined looks, including winter meshes. Hidden C3D IPC verifies 40 citizens/15 models/12 materials, era boundary edits, seasonal anchors within 1 mm, invalid commands, clear/resize/shutdown and mixed 34 trees/40 citizens. Exact-aspect resize preserves camera; changed aspect retains orientation while the established road-fit zoom cap adjusts distance.
- Seven native JPEGs were reviewed, including fog off/on, raised side fade, overhead Grow, night Winter and pre-1900 horse teams. Reports: `WorldOverhaul_build/road-users-20261103/report.md`, `hidden/visual-review.md`, `hidden/visual-evidence.json`. Current hidden evidence supersedes older CPU-only tree/season limitations below. No deployment, visible test windows, desktop input, game launch or Wine/Proton validation.
- Limits: current citizens use MTLs; direct DDS look references are omitted. Offline people have no workplace, so Core reports skipped workplace branches. Native vehicle metadata is bounded/cached for 30 s, with explicit invalidation. Crowd silhouettes remain static preview examples, without walking simulation.

## Road preview

- Lane Trees selector integration (2026-11-01): viewer and DefinitionValidator initially reused the current Infrastructure registry/builder; those implementations are now owned under `NativeSupport` (see source boundary above). `TREE_HOLE_MODEL` uses the production tree-holes binding; road preparation emits paired native tree instances at each surround's position. `loadRoad` lazily initializes the existing Forestry owner from the selected ContentRoot, keeps explicit host trees separate, and replaces road models/trees together with rollback on tree-load rejection. Clear/resize/era changes retain the correct road-tree state; the preview intentionally renders mature trees regardless of authored SIZE/GROWTH. RelWithDebInfo viewer/validator builds and focused CPU road/season/traffic/tree placement tests pass in `WorldOverhaul_build/lane-trees-native` and `lane-trees-validator`. This new integration has not yet had native image or Wine validation; no deployment/game launch in this step.
- Road previews reuse the production registry, `BuildRoadGeometryProbeBatch`, and repeated-object binding. The offline tester fixture currently produces 6 layers, 328 triangles, 6 accessories, and 6 lights; its left and right rows use distinct yaw values 180 degrees apart.
- `road_preview.cpp` reads local NMF bounds for mesh assets so the production streetlight orientation correction can run. `terrain_scene.cpp` now loads meshes with the C3D mirror flag disabled; per-instance `mirror_x` supplies the requested reflection once. Native research identifies the C3D `LoadFromFile` flag as an X mirror.
- Visual acceptance is complete for the straight tester road in NativeViewer. The native `BumpBias` shader divides projected Z by `DistanceYOffset`; the viewer now supplies the native `25000.0f` value, so asphalt, both sidewalks and dashed markings render. The draw also follows native `UseForRendering` -> `UseThisMaterial` -> `ShaderUploadChanges(+0x28)` order. The six tester streetlights face inward on their respective sides, with night ground-light pools visible.
- Camera policy and tester-road CPU tests pass. Hidden IPC load/render/resize/clear/reload/shutdown passes at 800x600, and hidden C3D day/night captures were reviewed. No game launch, injection or deployment is recorded; curves/slopes, terrain blending/clearance and live gameplay behavior remain unverified. See `soviet-republic-research/analysis/c3d_engine/VIEWER_ROAD_RENDERING_REUSE.md` for native-build evidence and capture paths.
- Road top framing uses rendered surface vertex bounds and the same shared 45-degree vertical FOV as native projection. Its vertical span is width + 30m (10m above, 20m below); camera yaw -pi/2 keeps the road horizontal, definition lanes top to bottom, and A_TO_B rightward. The lateral view centre is road centre X + 5m to preserve those margins. Standalone road/top startup defaults to 1100x350 unless height is specified; resizing preserves the framing span, and road reloads refit unless explicit `setCamera` has overridden it. Road length defaults to 200m across native CLI/reload commands, managed options, viewport and demo.
- Orientation correction (2026-10-31): built in `WorldOverhaul_build/road-editor-lanes-20261031/publish`. Camera policy CTest passes lane order, A_TO_B direction, 10m/20m margins and orbit zoom after framing. Offscreen embedded C3D load/refresh/reset, era/time, parent-close and source-preservation checks passed. The earlier image evidence below used the previous opposite orientation; the offscreen check does not capture a native-render image.
- Hidden IPC verification used the actual tester `road_asphaltside` definition: default window 1100x350, camera `{x:-5,y:51.664,z:0,yaw:pi/2,pitch:-pi/2}`, render, resize to 800x600 (camera unchanged), clear, reload a narrower existing tester road (camera y changed to 47.319), then `setCamera` and road reload (manual camera unchanged). The helper shut down with exit 0. Camera/road CTest passed 2/2; tester-definition CPU preview passed at default200m (6 layers, 1090 triangles, 20 accessories, 20 lights). Hidden day capture: `WorldOverhaul_build/nv-road-width/captures/road200-top-day.jpg` (1100x350), visually confirms margins and horizontal road. No game launch, injection, or deployment occurred.

- Native tree rendering uses the tester catalogue at `WorldOverhaul/vfx/core/trees/trees.json` by default (`--trees`), or an explicit `--tree-catalogue` path.
- Generated native INI, instance data, and copied billboard resources live under `WorldOverhaul/cache/nv-trees/<PID>`; source catalogue/assets are read-only.
- Protocol commands: `listTreeTypes`, `replaceTrees`, and `clearTrees`. Managed equivalents are exposed by `NativeViewerClient`.
- Hidden helpers support `renderFrame` and `setVisible`; idle hidden helpers do not continuously draw.
- Resize still recreates C3D/device resources and restores tree state. Resize can therefore reload assets and incur a delay.
- Automatic launcher prewarm/startup is not wired in this change. Production editor pages remain unchanged.

## Verification

- Native build: `WorldOverhaul_build/nv-trees/RelWithDebInfo/WorldOverhaul.NativeViewer.exe`.
- Managed build: `WorldOverhaul_build/nv-trees-managed/bin/NativeViewerDemo.dll`.
- Native catalogue CPU test: `WorldOverhaul_build/nv-trees/RelWithDebInfo/native_viewer_tree_catalogue_tests.exe`; CTest passes all 41 tester entries.
- Hidden runtime smoke: `tests/trees_hidden_smoke.py`; passed listing, replacement/rejection, clear/re-add, resize restoration, explicit render, hide, and shutdown. Showing the helper is behind the opt-in `--test-visibility` flag and is off by default.
- Camera CTest passes; C3D export verification passes for 134 references.
- The current tester-definition road CPU regression passes: 6 layers, 328 triangles, 6 accessories, and 6 lights, with separate left/right lamp yaws. This does not validate visible road rendering or in-game behavior.
- SHA-256 comparison found no changes in 519 files across tester `WorldOverhaul/vfx/core/trees` and `media_soviet/trees`.
- The tree hidden smoke rendered in the hidden helper without a separate appearance review. An earlier road candidate was rejected visually; the subsequent native `DistanceYOffset` correction is accepted for the straight road as described above. During the earlier tree smoke, `setVisible(true)` briefly displayed the top-level helper for under one second; activation was not measured. No game launch or deployment occurred.

## Point orbit and bottom controls (2026-10-30)

- Added PointOrbit (`point-orbit`) startup/runtime camera mode. Left drag rotates about the visible hit under the press; click without a drag remains selection, wheel zooms, WASD is ignored. The rigid transform preserves the pivot's screen position and top-down startup does not snap. Invalid picks clear the previous pivot; focus/capture/mode changes cancel pending input. Cursor is an outlined orbit glyph only over the viewer client area.
- Non-selectable visible primitives retain internal occlusion positions: they block road hits behind them while providing physical camera pivots, without emitting selectable identities.
- `resetView` restores current-content framing; `setRoadEra` reloads current road assets with unchanged camera and length. `getState` includes roadEra/roadLength.
- Managed viewport has optional translucent bottom day/night, season, era and reset controls. Season selection now sends the native command before publishing the host callback. Road demo enables all controls, starts PointOrbit/top/200m and does not activate itself when opened.
- Native camera/road tests passed 2/2. Hidden embedded IPC input regression passed click/drag/zoom/WASD, cancellation, non-pickable occlusion, resize, reset and old/mid/late camera preservation, exit0; no desktop input or activation used. Managed demo build passed with 0 warnings/errors and headless controls/layout/callback checks passed at 1100 and650 px. Headless overlay image reviewed at WorldOverhaul_build/nv-road-controls-managed/overlay-smoke.png; actual native popup compositing still needs visual confirmation after user activation.
- Isolated native output: WorldOverhaul_build/nv-road-point-orbit. Managed demo: WorldOverhaul_build/nv-road-controls-managed. No launcher/game DLL deployment or game launch.

## Tree season investigation (2026-10-30; corrected below)

- Static verification of matching installed C3DDLL64 instructions confirms RenderHighModels(bool, season, transition) and RenderBillBoardModels(season, transition). Stable IDs are 1=green/base, 2=fall, 3=winter, transition0=none. The previous forest_layer.cpp passed season0/transition1 and reversed Winter/Fall; it worked through the transition branch's base texture. Both draw paths now pass the selected stable season with transition0.
- Existing season report: soviet-republic-research/analysis/simulation/SEASONS_AND_SEASONAL_MATERIALS.md. Import/render contract: analysis/c3d_engine/TREE_TYPES_CLIMATES_AND_PLANTING_API.md. Confirmed high-model argument stores at18005E407/18005E40B, stable selection18005EEE3; billboard argument stores180061B34/180061B3E and branch18006200A. Native game calls14000C1F8 and14000C45C pass season first, transition second.
- Trees reuse one mesh and seasonal materials; native billboard filenames are misleading (physical winter-suffix slot generated with fall material and vice versa). Do not infer season IDs from filenames.

## Seasonal props and bottom popup correction (2026-10-30)

- Road accessory seasonal paths come from production registry load descriptors, scoped to the exact entry/era load batch. Native materials are loaded once through the existing safe material loader; C3D SetMaterial selects the appropriate material immediately before each instance draw. Ordinary instances restore their base material, avoiding shared-mesh material leakage. No inline catalogue parser or source-asset rewrite was added.
- setSeason accepts grow/harvest/winter, defaults to harvest and drives both props and trees. The selected season survives era reload, reset and resize; invalid values reject without changing state. Managed buttons await the native reply before changing selection/callback.
- Native camera/road CTest passed 2/2. Synthetic registry fixtures cover all four eras and independent designs sharing material role names. Hidden runtime tests passed season switches, invalid rejection, camera preservation, era/reset/resize and clean shutdown without activation.
- Actual C3D captures were inspected: nv-season-checks/planters-corrected/planter-{grow,harvest,winter}.jpg show foliage, flowers and bare soil; nv-season-checks/run1/tree-{grow,harvest,winter}.jpg show green, autumn and white winter foliage. The distant tree was occluded, so the images establish close-tree appearance, not billboard appearance. Seasonal roads with stale unrelated references were avoided using a private road fixture with real tester planter assets; installed data was not edited.
- The popup had a zero-height PlacementRect, which Avalonia discarded while intersecting it with target bounds. It now uses a nonempty inset rectangle with bottom placement. The child renderer also used a different DPI context from its host; it now inherits the parent context before HWND creation. Managed sizing uses actual host-client pixels and synchronizes the child origin.
- Actual offscreen Win32 geometry test passed at DPI138: initial1581x503, resized1150x417, moved and resized1725x647. Renderer and host rectangles matched exactly; popup stayed centered inside the bottom with an11px (8DIP) inset. Foreground window did not change. Evidence: nv-road-seasons-managed/native-layout-smoke.txt. This tests real HWND positions, unlike the earlier headless image.
- Current isolated outputs: WorldOverhaul_build/nv-road-seasons and nv-road-seasons-managed. No production launcher deployment or game launch.

## Independent glass controls and preview clock (2026-10-30)

- Four separate translucent, rounded glass panels: time/light, season, era and reset. Each has its own popup HWND; gaps between panels remain scene input. LightControl, SeasonControl, EraControl and ResetViewControl are now bindable runtime visibility properties, all default false. Hiding/re-enabling preserves the same controls, selections and scene. Visible panels reflow into centred bottom rows.
- Real offscreen HWND checks passed every individual flag, each panel alone, all off/on, two-row layout at 650px, move and resize. The renderer fills its host; the diagnostic never activated or emitted scene clicks. Evidence: nv-road-aero-managed/native-layout-smoke.txt. Headless wide/narrow glass captures were inspected.
- Startup accepts --time HH:mm or decimal hours; managed TimeOfDay is nullable and overrides Lighting. Defaults are noon for Day and midnight for Night. The slider covers 00:00 through 24:00 in 15-minute steps and displays HH:mm; native 24 wraps to zero. Startup command overrides are read back before showing controls.
- setTime/hour uses a fixed 24-hour preview clock with sunrise06/noon12/sunset18. Native SetSunDirection runs after InterpolateValues and the getState vector is read back from native C3D. The continuous sun path uses the game formula but intentionally does not fold/clamp to its above-horizon moon cycle. Authored sky transitions, native material lighting and road lamp fade follow the clock. No sun disc or model-cast sun shadows were added.
- Native camera/time/road CTests passed 3/3. Hidden runtime checks verified opposite sun X at09:00/15:00 with identical daylight, normalized vectors, native readback, noon/night elevation, startup formats, invalid rejection, legacy daylight, and persistence across resize/reset/era/season. Actual same-camera morning/afternoon/night captures were inspected under nv-time-checks/run1; the planter's illumination changes direction and streetlight pools appear at night.
- Managed headless checks cover noon,09:30,00:00/24:00, quarter-hour snapping and retained time across control visibility changes. Current outputs: WorldOverhaul_build/nv-road-time and nv-road-time-managed. No installed catalogues/definitions changed, production deployment or game launch.

## Overlay visibility correction (2026-10-30)

- The previous owner-IsActive gate hid all four panels on non-activating startup or when focus moved into the cross-process renderer. Visibility now follows the viewport and owner visibility instead. Hidden/minimized hosts close the panels; focus changes do not. Popups do not take focus from the native renderer and are explicitly placed in the ordinary owned-window band, avoiding Avalonia Win32 PopupImpl's initial WS_EX_TOPMOST style.
- Earlier HWND layout checks bypassed the activation gate by clearing overlayOwner and forcing IsOpen. Those checks established geometry but missed this visibility defect. NativeLayoutSmoke now retains the real owner and uses production opening/closing behavior. Its only popup setup override is a diagnostic-only placement-constraint style so offscreen panels are not clamped onto the desktop.
- Build passed with 0 warnings/errors. Real HWND regression verified all four panels have IsWindowVisible=true while owner.IsActive=false, GW_OWNER matches the managed window, and WS_EX_TOPMOST is absent. Individual flags, all off/on, viewport and owner hide/show, move, narrow wrapping and resize passed without changing scene/camera/time. Diagnostic windows stayed offscreen and never became foreground. Minimization was not exercised. Report: WorldOverhaul_build/nv-road-overlay-visibility-managed/native-layout-smoke.txt.
- Native renderer is unchanged at nv-road-time; corrected managed demo is nv-road-overlay-visibility-managed. No installed catalogues, definitions or game DLLs changed.

## Owner-relative stacking and edge layout (2026-10-30)

- Merely removing WS_EX_TOPMOST placed newly shown panels at the front of the ordinary window band. They could therefore cover another application while their viewer was behind it. Each popup now opens directly above its actual native owner, below the preceding unrelated window; the same SetWindowPos operation clears the topmost style. No desktop focus manipulation or polling was added.
- Time has an explicit label and a compact slider template with the same panel height as Season, Era and Reset. Time anchors left and Reset right; visible groups use equal gaps per row and wrap at narrow widths. Independent visibility flags still work.
- Build passed with zero warnings/errors. The real offscreen HWND regression now includes unrelated ordinary and topmost windows covering the viewer: both remain above all panels, which remain above their owner. It also checks equal heights/gaps, edge anchors, one-panel alignment, narrow wrapping, inactive-owner visibility, hide/show and scene/time preservation. Headless checks verify the Time label and equal panel heights; their image is for control styling, not native positioning. Outputs: WorldOverhaul_build/nv-road-overlay-zorder-managed, native renderer unchanged at nv-road-time. No game launch or installed data changes.

## Grey glass palette (2026-10-30)

- Shifted current managed panels, borders, selected/hover states and slider to neutral grey/silver while retaining translucent gradients, highlights, rounded corners and the existing edge layout. No native rendering or window lifecycle change.
- Built nv-road-grey-glass-managed with zero warnings/errors. Existing headless control checks passed and the rendered palette was inspected. Native stacking/layout verification remains the preceding run; this change only adjusts brushes. C3D_GUI integration is still a proposed next step. Skin feasibility and native selected-state limits are recorded in analysis/gui/C3D_GUI_MENU_CONTROLS.md in the research repository.

## Seasonal terrain and camera clearance (2026-10-30)

- Terrain now uses native season selectors 1/2/3 (grow/harvest/winter), transition 0. The editor terrain lacks seasonal MTLs; its private working copy gains the game's matching terrainblank fall/winter MTLs only when missing. Installed resources remain unchanged. Existing research: analysis/simulation/SEASONS_AND_SEASONAL_MATERIALS.md, C3D InitializeFromFolder 1800F05A0 and Render 1800F7560.
- All camera modes enforce 1m terrain clearance, including direct host position/movement commands. Orbit gestures reject unsafe moves while preserving their pivot geometry. Initial and API camera state synchronize the controller's constrained position immediately.
- RelWithDebInfo output nv-winter; camera/time/road tests passed 3/3 and 137 imported C3D exports verified. Existing alignment/deprecation warnings remain. Hidden runtime checks passed season switching back and forth, invalid seasons, era/reset/resize preservation and 1m API clearance in all five modes. Native terrain winter/harvest captures were personally inspected under nv-winter-checks/run1: snow covers the ground in winter and disappears in harvest. No game launch or production deployment.
- The next section completes native cast shadows and normal game terrain rendering. Weather simulation and snow accumulation remain outside scope.


## Native game terrain, cast shadows and material parity (2026-10-30)

- Switched terrain to the game's high-detail `EditorTexture`, supplying native emission fallback, noise and seasonal-transition inputs. Private terrain settings now retain native physical layer/detail texture scale, and ground is at Y=10m to avoid the compiled shader's hardcoded shoreline mud at 0..2m. Road geometry/accessories/lights and standalone model framing/picking use that baseline; `getState.groundElevation` exposes it for API positions. Installed assets are read unchanged.
- Added a thin native C3D_SHADOW owner using verified exports, a native 4096 R32F atlas/depth target and four engine-built cascades. Models and forest cast; terrain, roads, models and forest receive. Mirrored model techniques now match their transforms. Neutral player-projector inputs remain separate. Existing environment command gains optional `shadows`, including a compatible managed overload; it defaults on and survives resize. Selection primitives/billboard effects are not casters.
- User explicitly chose to restore native night lighting. Removed the previous ambient/diffuse darkening and redundant fog override; preserve native HDR exposure and postprocessing. Preview time still follows the fixed day clock, not full seasonal calendar/moon/weather simulation. No material brightness or gamma compensation was added.
- Built isolated native output `WorldOverhaul_build/nv-game-render` and managed demo `nv-game-render-managed` (managed 0 warnings/errors; native existing alignment/deprecation/shadowed-local warnings). Camera/time/road CTests passed3/3;153 native exports verified. Hidden seasonal runtime checks covered all5 camera-mode API floors, seasons/eras, invalid commands, resize/reset and actual forest rendering. Hidden shadow checks covered on/off and resize, finished-frame readback, day/night, road+forest seasons, with360-frame captures. Final source rebuild and360-frame top road capture passed after the private emissive-path correction.
- Personally inspected shadow-on/off comparisons: lamp and tree shadows fall on roads and terrain, disappear when disabled, and nighttime lamps/glows remain. Inspected harvest/winter ground and tree images; snow and seasonal tree appearance change. Evidence: `WorldOverhaul_build/nv-render-checks/season`, `shadow-final`, `road-final.jpg`. These are real native viewer render-target captures, not live-game parity proof. Exact matched in-game comparison and Wine/Proton rendering are unverified.
- Reopened the demonstration non-activating with final helper,200m road,Mid era,09:30,existing grey controls; managed PID155700 reported ready/responding. No desktop input/focus control, game launch, production deployment, or installed catalogue/definition/game-DLL modification. Generated runtime caches only.
- Authoritative native findings: research `analysis/c3d_engine/NATIVE_VIEWER_GAME_TERRAIN.md`, `NATIVE_VIEWER_CASCADED_SHADOWS.md`, `NATIVE_VIEWER_MATERIAL_PARITY.md`; indexed in ANALYSIS.md.

## Infrastructure profiles, water and terrain presets (2026-10-31)

- Added native road/deck/ballast/rail/ribbon/wire surface profiles plus infrastructure and sleeper model profiles, with the audited native effects, part ordering, distance fade, shadow and winter inputs. Submitted geometry carries real normals/tangents/alpha. No shader or material asset rewriting. Mirrored sleepers reject; mirrored solid structure casters use the native alpha-aware ShadowMirror fallback.
- Existing IPC and managed client now support model-instance/surface-layer replacement and readback. Runtime input is bounded to 4 MiB per line; startup files retain their separate limits. Invalid profiles/assets/geometry reject before replacing current collections. Complete rail/bridge definition assembly is not part of this renderer extension.
- Added a thin native C3D_WATER owner, initialized before terrain and released after it. Native projector/bump/shore-foam, reflection/refraction targets and water surface rendering are used. Water follows native sky endpoint interpolation through MeshTransition, including night. Reflection currently includes terrain/models, not the separate forest/raw-surface callbacks; the installed waterriver asset disables a separate scene refraction pass.
- Startup `--terrain flat|river|coast`, `--water`, `--no-water`, `--water-level`; runtime `setTerrainPreset` and `setWater`, with typed managed equivalents. Flat is land Y=10/water off; river is north-south with 60 m between waterlines, bed -4; coast has west land/east water, bed -6. Preset water level is zero. Explicit overrides survive resize and season/time changes. Nonzero water planes retain native sea-zero shoreline/refraction limitations.
- Presets edit the private native heightmap and rebuild collision, collision normals and quadtree bounds. Camera clearance queries the actual updated terrain. River waterline heights measured within 0.0002 m of zero at X=+-30. Installed source assets are unchanged. Road loading preserves the preset, and caller-owned geometry stays in absolute world coordinates.
- Isolated combined build: `WorldOverhaul_build/nv-shader-profiles/RelWithDebInfo/WorldOverhaul.NativeViewer.exe`; managed demo: `WorldOverhaul_build/nv-shader-profiles-managed` (0 warnings/errors). Native build retains existing alignment/u8path warnings. All five CTests passed. Shader hidden runtime passed all profiles, mirror cases, rejection, road compatibility, shadows, seasons/time and resize; 25 asset hashes unchanged. Water hidden runtime passed preset/height/water API, invalid values, startup override ordering, resize, seasons/time and shutdown; 19 asset hashes unchanged.
- Final captures under `nv-shader-checks-final` and `nv-water-checks-final`. Personally reviewed native bridge/rail material and shadow output, river and coast water, winter banks, night water and a reflected pylon. Coastal oblique images expose a distant terrain boundary seam; the current compiled heightmap sampler wraps U/V, a supported cause when opposite coast edges have different heights. No native clamp override or missing rebuild step was found. This limitation remains documented; no custom shader workaround was introduced. No matched live-game comparison or Wine/Proton validation is claimed.
- Test processes remained hidden; no desktop focus/input manipulation, game launch, production deployment, or installed catalogue/definition/game-DLL change. Authoritative mechanisms documented in `NATIVE_VIEWER_WATER.md` and the implementation follow-up in `NATIVE_VIEWER_MATERIAL_PARITY.md`.

## Unsaved road-editor drafts (2026-10-31)

- The road editor now embeds this helper in its bottom viewport. Terrain working copies use the selected game's `WorldOverhaul/cache/nv-terrain/<pid>` so deeply nested launcher publication paths do not exceed C3D's 128-byte media-relative terrain path. Native capture and actual offscreen Avalonia embedding pass with the published helper; installed terrain assets remain read-only.

- Extended the existing `loadRoad` command with `sourceDefinition` and `preserveView`. Cached draft text still uses the production registry parser; rebasing the parsed logical path preserves source-local assets, definition domain and identity without modifying the installed definition. Logical sources outside the infrastructure roads directory reject.
- First loads frame normally even with `preserveView:true`; later edits retain the current camera while updating Reset view bounds. Era reloads retain the draft/source pair, including Default. Startup `--road-source`, managed `RoadSourceDefinition`, and string `SetRoadEraAsync` expose the same contract.
- Isolated native helper and road regression built successfully under `WorldOverhaul_build/nv-road-editor/RelWithDebInfo`; existing alignment/u8path warnings remain. CPU regression verifies edited cached widths, identity/local-asset resolution, source/draft preservation and source-path rejection.
- `tests/road_draft_hidden_smoke.py` passed against the tester asphalt white-light road: cached loading, first framing, width edits without camera resets, all four eras, reset using updated bounds, rejected sources, clearing and shutdown. Helper stayed hidden and never foreground; the installed definition hash stayed unchanged. No visible window, game launch or deployment was performed by this change. The old `nv-road/road-demo` fixture is incompatible with the current parser because its legacy light block is outside a lane; current tester data was used instead.

## Road direction and representative road users (2026-10-31)

- Straight road previews add surface direction arrows and static native trucks, trams, trolleybuses and citizens according to lane access. General traffic rotates between open_v3s, gravel_t138 and white open_avi (material_2.mtl), with stable staggered lane positions. Their distinct cab/load silhouettes show the authored direction, including reverse-only roads; citizens face both ways. These are editor aids, not traffic simulation or walking animation, and are never serialized into definitions or icon generation.
- Shared vehicle/pedestrian lanes place all citizens at the lane edge nearest the road exterior, inset 0.5 m, while vehicles remain centred. The centre lane may use both edges. CPU checks cover both outer sides and bidirectional citizens.
- Reuses existing surface/model-instance rendering and selection. Optional missing example assets skip safely; examples fit within lane and road bounds. Surface placement excludes overhead-wire triangles. Clicking an example selects its lane. Era reloads and resize preserve camera/state; clear removes examples.
- Vehicles use native Enviro shading (ENV7, glass8, window emission, solid shadow caster) rather than generic alpha cutout. Native mirror-on-load preserves vehicle door orientation; cache, bounds and picking distinguish the baked mirror. Biased roads render before models so grounded tires and feet remain visible. No placement-height compensation was introduced. Vehicle water reflections retain Enviro with the existing reflected transform; this adaptation is not claimed as native water-reflection parity.
- Built native helper and CPU road tests in `WorldOverhaul_build/nv-road-editor`; focused regression passed including direction, permissions, asymmetric bounds, mirrors, profiles, missing textures and overhead-wire placement. All 190 referenced C3D exports exist. Hidden IPC checks with tester assets passed road-user types, era camera preservation, day/night, shadows on/off, resize and clear/shutdown. Installed files were only read.
- Personally inspected actual hidden native captures under `WorldOverhaul_build/road-editor-access-20261031`: `traffic-glass-final.jpg`, `transit-glass-final.jpg`, `citizen-detail.jpg`, and same-camera `car-detail-correct.jpg`/`car-glass-final.jpg`. The final car capture has intact windows and visible grounded tires. No game launch, desktop input/focus manipulation, or installed binary/data deployment was performed.
- Truck follow-up: native helper/CPU regression rebuilt successfully; checks cover three distinct truck meshes per lane, the authored white material, access/direction and staggered positions. Personally inspected `trucks-top.jpg` rendered hidden with tester assets: three contrasting trucks per lane, cabs facing correctly and no paired rows. Installed model/material/definition assets remain unchanged.
- Pedestrian follow-up: removed arrows from pedestrian-only lanes and added three native male/female meshes with four outfits. Native workers2 scale 0.1 goes through the existing node transform; bounds and inverse picking transforms use the same scale. Narrow/shared lanes retain a slimmer natural-size native pose with three outfits. All pedestrians remain static examples facing both ways, with shared-lane placement at the outer edge.
- Native build and road CPU regression passed, including scaled placement and 1 m lane fallback. Hidden C3D checks passed eight citizens/three meshes/four materials, vehicle-only arrows, invalid-scale rejection without scene replacement, era/resize retention and unchanged tester road hash. Personally inspected `road-editor-access-20261031/people-road.jpg` and `people-outfits.jpg`; the latter shows the static A-poses. Picking transform was source-reviewed, not tested by desktop clicks. Managed publication passed at `WorldOverhaul_build/road-editor-people-20261031/publish`. No game or installed content changes.

### Fixed-centre road camera (2026-10-31)

CenterOrbit adds left-drag rotation around the road surface centre and wheel zoom, with no WASD. The target is raised to at least terrain + 1 m so the lowest orbit can look level; camera clearance stays 1 m. Road zoom-out stops at the projected surface bounds: left/right edges in the initial view, or top/bottom when rotated upright. Uses the live viewport aspect and excludes accessories. Orbiting preserves distance; outward wheel input stops without snapping inward if rotation leaves it beyond the cap. Resize and reset enforce the new cap, while era reloads preserve the pose. Existing Orbit and PointOrbit modes are unchanged.

RelWithDebInfo native build and camera CPU regression passed (centre/radius, level and vertical limits, zoom, ignored keys, invalid input and clearance). Hidden native IPC checks passed startup/runtime modes, level view, era/resize/reset retention and unchanged tester road hash. Personally inspected center-orbit-level.jpg rendered at 1 m height with a level horizon. Zoom-cap CPU checks passed for side/end/oblique views, repeated/large wheel input, quarter-turns, resize, invalid aspect, clear and unrelated modes. Hidden C3D resize/era/reset/clear checks passed; personally inspected road-zoom-cap.jpg with both road ends at the viewport sides. One initial load exceeded the 15-second test timeout; the rerun with a 60-second allowance passed. Desktop mouse gestures were not automated; input routing was source-reviewed. No game launch or installed content/binary changes.

## Lane tree preview (2026-11-01)

- Road preview uses the current experimental production registry and emits native Forestry instances at the same longitudinal stations and lateral offsets as their tree surrounds. Tree types retain exact catalogue spelling; authored SIZE/GROWTH remain in the definition while the viewer deliberately displays mature trees. Forestry initializes lazily from the selected content root's core tree catalogue. Road and explicit caller trees share the existing owner, with independent clear/replace behavior and combined resize restoration.
- `WorldOverhaul_build/lane-trees-native/RelWithDebInfo` road CPU regression passed, including tree/surround pairing, left/right/centre offsets, exact type spelling, removal, invalid surround rejection and the earlier road regressions. Hidden C3D IPC passed lazy catalogue loading (42 types), 12 road trees, changed type, all eras/seasons, resize and finished-frame rendering, removal, caller-tree preservation on clearRoad, and atomic rejection of a changed surround plus unknown tree type. Source road/catalogue hashes remained unchanged; helper exits were 0.
- Personally inspected actual 360-frame captures in `WorldOverhaul_build/lane-trees-20261101/native-review`: `trees-top.jpg`, `trees-detail.jpg`, and `trees-winter.jpg`. The detail capture shows mature trunks centred in square sidewalk surrounds and native shadows; the winter capture shows seasonal foliage and terrain. Forestry still grounds trunks to terrain rather than the supplied road Y, so CPU/readback equality does not establish elevated or nonflat-road vertical alignment. These captures validate the flat road only.
- Road reloads compare the saved tree catalogue bytes and refresh Forestry after a tree is created or edited. This reuses native shutdown/initialize/import with numbered private caches, preserving the old cache and forest/model state on invalid input. Failure to restore the previous native owner stops the helper. Editor saves publish fresh asset filenames, so their catalogue changes also refresh materials; external in-place asset edits without a catalogue change do not trigger this path.
- Refresh follow-up rebuilt `lane-trees-native/RelWithDebInfo` and passed the road CPU regression. `native_reload.py` passed actual hidden native addition (42 to 43 types) and material editing after initialization, preserving camera/mode/era/time/season. Malformed JSON and a changed valid catalogue with an invalid requested type both preserved the prior scene, including rollback after native owner replacement. Personally inspected `native-review/reload-new-type.jpg` and `reload-edited-material.jpg`: the same view changes from green foliage to the edited white material while terrain remains harvest. The private catalogue was restored byte-for-byte. Final tested EXE SHA-256: `09d83eb29a151fccd4a787f2416064f0372272304718c7803140abef647a757e`.
- Review used `_Dev` engine/media and a private short content copy at `_Dev/nvlt-review-20261101`; the deeply nested original build fixture exceeded C3D's material texture-token path limit. Scripts/results are under `WorldOverhaul_build/lane-trees-20261101`. No game launch, deployment, tester write or desktop focus/input manipulation occurred.
# 2026-11-04 — Crossing examples in road previews

Enabled ordinary-road previews add crossing scenes at one-third and two-thirds of the road length. The new wrapper calls the production road-marking crossing code using its authored DDS, native UVs and surface heights. Shared geometry/triangulation helpers were extracted without changing their bodies; no parallel junction renderer or live graph dependency was introduced. Vehicles face their lane direction with their full front bounds before the paint, and crossing citizens face both ways. Existing era/season selection and obstacle clearance apply. Turning crossings off restores ordinary traffic without resetting the camera/environment. Examples are static; NoMarkings retains its production restriction and blocked actor placements may be omitted.

Release publish, two focused native CTests, hidden C3D on/off/default/era/season integration and managed editor checks passed. Three native images were opened and reviewed, showing both crossing scenes, a detail of stopped trucks and citizens, and the off state. Scope, source extraction audit and hashes: WorldOverhaul_build/road-crossings-20261104/report.md and build-receipt.json. Isolated fixtures/output only; no installed data writes, visible windows, deployment or game launch. Flexible midpoint crossroads are researched separately in junction-preview-research-20261104/report.md and remain unimplemented.

## 2026-11-04 — Pedestrian passages through preview dividers

Crossing-enabled previews now use the production footpath geometry probe to add
a transverse path through every divider at each crossing station. The path uses
the crossing width and nearest pedestrian surface, with an ordinary lane surface
fallback. It shares the road elevation and applies the surface separation once.
This is a preview policy, not a change to in-game divider or vehicle permissions.

Obstructing repeated instances are omitted using rotated/mirrored ground bounds
and 0.15m clearance. Long barriers are checked over their full extent; lights use
their bases, and trees use both trunk and surround. Tree and surround removal is
paired, removed lamps leave no light effects, and unaffected repeats retain their
original placement and spacing. Turning crossing off restores the full sequence.

Release native helper and two focused CTests passed. Hidden C3D checks passed for
Old/Mid/Late, winter, resize, camera preservation and on/off restoration. A real
asset fixture removed exactly six obstructing instances (including two tree
surrounds and their trees), preserving every safe instance. Its INI/JSON hashes
were unchanged. Three final aligned captures were personally opened: two paved
links and barrier gaps are visible, and the off view restores the tree, lamp and
barrier. The first visual fixture had its barriers turned sideways; only that
private fixture was corrected and the complete hidden check rerun.

Output: WorldOverhaul_build/road-divider-passages-20261104. Tested helper SHA-256:
2aac06000feb898e5f62dcbca0d08c5e430410fa72b8da52ca3fe8fe3fcd9495.
Source/build/hidden-preview validation only; no deployment, visible windows or
game launch. Installed configuration, catalogues and definitions were not edited.


### 2026-11-14: Junctions require vehicle access
- Gate reference T/X junctions and connected footpaths on a non-divider vehicle/tram/trolley lane before loading surrounding definitions. Re-evaluated on every draft preparation, including last-vehicle-lane removal.
- Optimized native viewer build succeeded; EXE/PDB deployed to tester include, originals backed up, empty road editor reopened. No tests, hashes, visual checks or game launch (requested quick-fix workflow).

### 2026-11-15: Bridge startup terrain
Added bridge terrain preset aligned to preview Z span: waterline at +/-85 m, dry approaches from +/-105 m for 250 m scene, existing native water shading. Managed bridge viewport selects this on startup; empty bridge gets initial overview bounds. First geometry load fits normally; subsequent loads preserve view/terrain. Optimized native/managed builds succeeded and delivered to tester include with matching native symbols; bridge picker reopened. No tests/checks or visual verification per quick-fix instruction.

### 2026-11-15: Bridge river framing and zoom cap
Bridge terrain source coordinates were already centered; previous distant fit exposed finite terrain outer edges as water. Added fixed crossing camera bounds at Z +/-125m and land Y10, pitch -70 degrees, horizontal crossing yaw. Initial empty view, populated load, reset, clearBridge and viewport resizing share this frame. Existing projected zoom cap stops zooming out at land ends; edits preserve camera. Reset exits ground/editor mode. Native optimized build and tester EXE/PDB delivery succeeded; bridge picker reopened. No tests/checks or live visual verification; inspected only supplied screenshot and source.

### 2026-11-15: Shared bridge direction arrows
Extracted existing road direction aid to append_lane_direction_preview and invoked it for road-bridge lanes. Uses authored A_TO_B/B_TO_A/BOTH direction and traffic-support rules; pedestrian-only/divider lanes get no arrows. Samples each vertex on the published lane surface so arrows follow slopes, with BridgeDeck late shading for bridges. Authored lane markings already use the bridge probe/late pass; managed editor now exposes their controls. Retained the viewer-only 0.10 m structural drop, original lane course, pillar planning and separate rail behavior.
RelWithDebInfo optimized native build succeeded (warnings); EXE/PDB deployed with managed width/crossing/marking changes to tester include, bridge editor opened. Backup: WorldOverhaul_build/bridge-usable-width-markings-20261115/backup. No tests/checks or visual verification under the requested quick-fix workflow. No game launch or game/catalogue/asset edits.
# Bridge asset short-path fallback (2026-11-15)

Path shortening no longer rejects long sources before private staging can run.
The shared byte-identical copy helper handles both 120-character MTL texture
tokens and 190-character native asset paths, including bridge meshes and direct
road textures. Unique process-wide short filenames preserve the retained C3D
texture-cache identity rule; cleanup owns only private copies. Source assets,
catalogues and definitions remain unchanged; no junctions are introduced.

Optimized isolated RelWithDebInfo NativeViewer build passed with existing
compiler warnings. Deployed EXE/PDB SHA256 (EXE):
4F3B41CCFBC23BB29BB041A445218E45F43E5D666C2ECF85D2053AB0048DEF34.
Computer Use verified sequential Wood -> Prefab -> Concrete -> Steel -> Stone
-> Wood preview swaps with the accompanying managed fixes. Concrete now loads
its own structure without the former native path-capacity error. No game launch.

### 2026-11-25 — Core enhanced visuals

NativeViewer reads the selected game's Core settings at startup and uses the
Core asset table for terrain, weather and winter selection. Native sky aliases
are staged under the viewer's private terrain cache. RelWithDebInfo viewer
and matching PDB deployed to the development installation. Focused policy test
passed. Hidden C3D frames with identical camera and phase verified stock,
enhanced and enhanced winter scenery using the packaged assets in a fixture.
Road and cube sheets also completed. Captures and prior binaries are in
`WorldOverhaul_build/ev-20261125-155207`. The development Core config lacks
the option and its installed enhanced pack is absent.

### 2026-11-25 — WorldOverhaul road shader

NativeViewer embeds the Infrastructure road effect and loads it for roads and
bridge decks independently of the Core enhanced visuals setting. The same
RelWithDebInfo executable and matching PDB were deployed to Dev and tester.
Executable SHA-256 is `e0964909fafb06d3f19a66da219f2e78fcfcef15e7ccb76a3e83a997fbf8d450`.
Both installed viewers rendered a brick lane material sheet. A stone bridge
preview rendered with the stock game shader directory present. At both tested
sun angles the 180-degree lane matched the reference with both normal axes
inverted. Captures and previous binaries are in
`WorldOverhaul_build/viewer-road-effect-20261125-162020290`.

### 2026-11-25 — Named road comparison captures

`--road <mtl> --name <folder>` writes twelve 2560 × 1600 PNGs and
`viewer_sheet.png` under `WorldOverhaul/comparison/<folder>`. The current
fourth column expands to fit its material and lighting data.
The original JPEG build was verified on Dev and tester with their brick materials,
centre-cropped 640 × 480 sheet tiles, rerun replacement, a locked-file rollback,
and the existing one-off PNG commands. The original comparison build SHA-256 was
`5b7fa90d6e14fe3520f875d976b6d5ab0c2f8e4c2b2636a8aaf197776bb89727`.

