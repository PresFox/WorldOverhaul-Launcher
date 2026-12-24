# Preview an animation, particles or sound

The building and vehicle editors can use the same NativeViewer command stream.
The helper loads C3D and media from the selected installation. It runs in its
own process. No game session, mod loader or separate renderer is required.
The animation, particle and sound bindings currently require C3D 1.2.0.9.

## Open a vehicle script

Pass the path to the definition. The viewer finds `main.nmf` and `material.mtl`
beside it. A standalone window plays in place. Wheels and movement emitters
stay still until you specify a positive speed. Add `--out <sheet.png>` to
photograph the complete assembly at frame zero.

```powershell
$game = 'D:\projects\_WODEV\gameDev'
$viewer = "$game\WorldOverhaul\include\WorldOverhaul.NativeViewer.exe"
$media = "$game\media_soviet"
& $viewer --vehicle "$media\dlc3\vehicles\br80\script.ini" --speed-kmh 30
& $viewer --vehicle "$media\vehicles\garbage_big_skd_706mts\script.ini" --animation loading --cargo waste
& $viewer --vehicle "$media\cwc\vehicles\ej460_head\script.ini" --out .\ej460.png
```

With `--stdio`, `getVehicleScript` reads one definition and its sound profiles
without changing the scene. The reply contains `definition` and `profile`.
Inspect `definition.animations`, `particles`, `jointParticles`, `trainset`,
`joint`, `cargoSlots`, `allowedResources` and `diagnostics`. Use `profile.events`
for the available sound roles. A numeric name is a game text ID.

```jsonl
{"id":1,"command":"getVehicleScript","vehicleScript":"media_soviet/vehicles/gravel_gz53/script.ini"}
{"id":2,"command":"loadVehicle","vehicleScript":"media_soviet/vehicles/gravel_gz53/script.ini","cargo":"gravel","fill":0.75,"speedKmh":30,"volume":0}
{"id":3,"command":"play"}
```

`loadVehicle` and `loadModel` with `vehicleScript` start paused and frame the
assembled model unless `preserveView` is true. The response includes `profile`,
`vehicleMotion`, `effects` and `playback`. An explicit NMF and MTL pair still
selects a single mesh. Use `clearModel` to release the assembly.

- `animationRole` (`--animation`) selects one lead clip. Choices depend on the
  script and can include `movement`, `working`, `landingGear`, `loading`,
  `unloading` and `unloading2`. Movement uses the authored distance rate.
  Other clips loop at their NAF frame rate. A working or refuse clip supplies
  the whole vehicle, while wheels and landing gear draw alongside the body.
  In place, movement takes priority, followed by landing gear or the loading
  clip for a bone-bound load. Otherwise the rigid vehicle is shown.
- `speedKmh` (`--speed-kmh`) defaults to zero in place. `soundRole`
  (`--sound-role`) selects one event from the lead profile. Playback
  uses the same effects and clock as a moving vehicle.
- Omit `cargo` for an empty vehicle. With a resource name such as `gravel`,
  `boards` or `waste`, `fill` runs from 0 to 1 and defaults to 1. The viewer
  reads the mesh and MTL under `media_soviet/resources` and interpolates
  each slot's position and scale. The author can preview resource slots on
  a body, a trailer or a named bone of the active lead clip. Explicit
  `$RESOURCE_ALLOW_ONLY` lists filter the load. This preview does not
  simulate the game's full transport rules. Carried-vehicle slots expose
  their bounds for inspection. They do not spawn a second vehicle.
- The script reader covers these preview directives. It does not simulate
  assignments, vehicle AI, special crane mechanisms or aircraft flight.

For trains, `loadVehicle` and `setVehicleMotion` accept a mixture of script paths and objects in `wagons`. A path inherits the train’s cargo. An object uses `script`, optional `count` and the same [cargo and fill rules as XML](native-viewer-scenes.md#load-freight-wagons). For instance, this list adds two half-full wagons and one empty wagon.

```json
[
  {"script":"media_soviet/trains/russian_vagon_gravel/script.ini","count":2,"cargo":"coal","fill":0.5},
  {"script":"media_soviet/trains/russian_vagon_gravel/script.ini","fill":0}
]
```

Resolve script paths from the viewer’s working directory or send absolute paths. Each rendered cargo body reports its resource in `cargo`, its `fill` and its parent body index. Each scene traffic entry reports `loadCount` as the number of cargo meshes.

## Move a truck or train

From the launcher repo, run either example in PowerShell. These use the
installed road and rail definitions, the stock KmZ 5320 or the DLC 3 BR 80
with two box wagons, and the vehicle's engine event at 10% volume.

```powershell
$game = (Resolve-Path '..\..\gameDev').Path
$viewer = (Resolve-Path '..\..\build\native-viewer\RelWithDebInfo\WorldOverhaul.NativeViewer.exe').Path
& $viewer --game-root $game --phase day --startup .\NativeViewer\tests\truck_motion.jsonl
& $viewer --game-root $game --phase day --startup .\NativeViewer\tests\br80_motion.jsonl
```

For an editor, send `loadRoad`, `loadRail` or `setRailClassPreview` and inspect
`motionRoutes` in the reply or `getState`. Each route lists an ID and world-space
start and end points. Pick one by ID or omit `route` to use the first. A road
lane follows its traffic direction. Gaps in the surface split a lane into
separate routes. The two tracks of a paired rail preview have separate IDs.

```jsonl
{"id":1,"command":"loadRoad","definition":"WorldOverhaul/config/infrastructure/roads/native/road_asphalt/road_asphalt.ini","era":"mid","length":160}
{"id":2,"command":"setVehicleMotion","vehicleScript":"media_soviet/vehicles/covered_kmz_5320/script.ini","route":"road_lane_0_ba","speedKmh":36,"acceleration":2,"braking":3,"volume":0.1}
{"id":3,"command":"play"}
```

- One active road vehicle or train owns the effects and starts paused at
  frame zero at the selected clock rate. A new selection replaces it.
  `clearVehicleMotion` restores the stationary scene and ordinary clock.
  Replacing the network, clearing effects or resetting playback also ends the run.
- By default the viewer appends each `$TRAINSET` and `$TRAINSET_REVERSE`
  member in file order once. A reversed copy of the head is a valid tail.
  The viewer resolves stock names, CWC and DLC prefixes, physical Workshop
  item folders and package-relative references. Use `wagons` to replace this
  list with up to 31 wagon script paths, or `[]` for the head alone. Each body uses its
  sibling `main.nmf` and `material.mtl`. Longitudinal mesh bounds and signed
  train corrections set the coupler spacing. Optional `gap` adds metres per pair.
  All cars must fit on the route. Each samples its own position and heading.
- For a custom course, supply `path` instead of `route`. It takes 2–4096
  world points such as `[{"x":0,"y":10,"z":-40},{"x":0,"y":10,"z":40}]`.
  Use the vehicle origin height. This path does not generate road or rail geometry.
- `speedKmh` defaults to the script's movement speed or 40 if absent.
  `acceleration` and `braking` use m/s² and default to zero (instant).
  Short runs limit peak speed to leave stopping room. `reverse` turns the
  vehicle around. `repeat` places it back at the beginning after each run.
- Rigid tires roll by distance. Numbered bogies follow the track tangent.
  The lead vehicle's `$MOVEMENT_ANIM` uses its authored rate per distance.
  `$PARTICLE_MOVEMENT` emits in world space at the moving outlet until stopped.
  Emitters on other cars and `$PARTICLE_MOVEMENT_JOINT` outlets follow
  their own bodies. Each vehicle supports up to 16 emitters. Trailer placement
  uses the authored overlap and follows the preview route independently.
- `soundRole` defaults to `auto`, which uses the engine or a rolling
  fallback, switching to the authored brake event when available. Specify a
  profile role such as `sound_underlay_rail` or `sound_horn` to audition it
  alone. The source follows the lead vehicle. Road gear curves use speed,
  steam uses its speed curve and other rail engines estimate traction from
  speed divided by top speed. Each vehicle plays one event at a time. Motion defaults
  to `volume` 0.15. Set `sound`, `animation` or `particles` to false to skip a
  subsystem. Use `volume` 0 to test native audio silently.
- Switch events without restarting the run using
  `{"id":4,"command":"setVehicleSound","soundRole":"sound_horn"}`.
  This replaces the current voice. Select `auto` to return to the engine
  and brakes, or `off` to silence the vehicle. Optional `volume` changes the
  level for subsequent selections. Re-selecting a one-shot triggers it again.
  In an [XML scene](native-viewer-scenes.md#vehicle-effects) add `"vehicle":"following"`
  to address a specific vehicle by ID. The first vehicle is the default.
- `getState` and `captureEditorFrame` include `vehicleMotion` with route
  length, duration, distance travelled, phase, speed, each body's pose and
  velocity, sound role, pitch, gain and diagnostics. `effects` reports the
  actual selected event, source position, emitter names and animation frame.
  These top-level fields describe the first vehicle. In a scene, each entry in
  `traffic` reports its own `effects`, `soundRole`, `gain`, `animationRole` and
  `diagnostics`. Traffic stops and queues affect playback for that vehicle.

## Try the stationary locomotive

From the launcher repo, run the following in PowerShell with a game installation
that includes the BR 80. The example uses its body, animated wheels, three
steam emitters and the engine event from its two sound profiles.

```powershell
$game = (Resolve-Path '..\..\gameDev').Path
$viewer = (Resolve-Path '..\..\build\native-viewer\RelWithDebInfo\WorldOverhaul.NativeViewer.exe').Path
& $viewer --game-root $game --phase day --camera-mode Off --startup .\NativeViewer\tests\br80_playback.jsonl
```

The [example](../NativeViewer/tests/br80_playback.jsonl) is muted. To hear it,
change `volume` in a copy to a low level such as `0.1` and use that copy.
Only the viewer's own mixer changes. A working audio output is required
even for a muted sound test. Omit the sound command to preview visuals alone.

## Drive an editor preview

For a complete XML scene, see [live scene commands and limits](native-viewer-scenes.md#drive-a-scene-from-an-editor).
That section covers reloading a heightmap and planted trees while keeping the camera position.

Send one JSON object per line over `--stdio`, with a numeric `id`. The same
commands work in a UTF-8 `--startup` file. Relative media paths start at
the game root. The viewer clock is separate from sky time and camera motion.

```jsonl
{"id":1,"command":"setPlaybackClock","fps":30}
{"id":2,"command":"play"}
{"id":3,"command":"pause"}
{"id":4,"command":"seek","frame":90}
{"id":5,"command":"step","frames":-1}
{"id":6,"command":"getState"}
```

- `setPlaybackClock` starts paused at the optional `frame` (default 0).
  Valid rates are 1–240 fps and frames are 0–2147483647. Adding a preview
  without a clock selects 30 fps, paused.
- `play` advances according to real time. With `"realtime":false` the first
  draw uses the current frame and each further draw advances one frame.
  Hidden helpers render on request. For exact samples, configure a frame
  stream and request one `captureEditorFrame` per frame.
- `pause` holds the last drawn frame. `seek` and `step` both pause.
  Omit `frames` to advance one. Read `playback` and `effects` in the
  capture reply to check what was drawn. `getState` reports the selected
  time and the last particle and voice state.
- `clearPreviewEffects` releases the clip, emitters and voice. Use
  `setRunningGear` with `"enabled":false` to restore rigid parts.
  `resetPlaybackClock` clears all four and restores ordinary rendering.

## Animated model

Use `loadModel` for the static body or building. Add its moving part with
`loadAnimatedModel`. The second command leaves the static mesh in place.

```jsonl
{"id":7,"command":"loadModel","model":"media_soviet/buildings/powerplant_wind1.nmf","material":"media_soviet/buildings/powerplant_wind.mtl"}
{"id":8,"command":"loadAnimatedModel","model":"media_soviet/buildings_types/powerplant_wind1_anim.nmf","material":"media_soviet/buildings/powerplant_wind.mtl","animation":"media_soviet/buildings_types/powerplant_wind1_anim.naf","preserveView":true}
{"id":9,"command":"play"}
```

One skinned NMF with a matching version 10 NAF is active at a time. Optional
`position` and `rotation` are XYZ objects in world metres and radians. Omit
`preserveView` to frame the part. C3D binds the clip, interpolates the pose
and draws it with its own BumpAnim technique. The clip loops at its authored
rate and holds the last sample until the loop boundary. The animated overlay
currently draws in the main view only. It has no separate picking, shadow
caster or water reflection pass.

For rigid wheels use a vehicle-profile `loadModel` followed by
`{"id":10,"command":"setRunningGear","speedKmh":40}`. The reply lists the
native indices of lowercase `tire` and numbered `chass` nodes. To exercise a
bogie, send the same command with `"bogies":[{"index":0,"yaw":0.2}]`.
Yaw is in radians. A wheel inherits yaw only when exactly one chassis spans
its axle. The viewer computes the pose from the axle bounds, preview speed
and time. This standalone command keeps the model in place. Use
`setVehicleMotion` for travel along a track with automatic bogie yaw.

## Particle emitters

```jsonl
{"id":11,"command":"setParticlePreview","effect":"trainsmoke_black","position":{"x":0,"y":14.33,"z":0.35},"duration":2}
```

Alternatively send an `emitters` array of up to 16 such entries. An empty
array removes them. Positions are world metres. Flat ground is at Y = 10.
`duration` ends emission that many seconds from frame zero. Omit it or use
zero for continuous emission. Existing particles live out their own lifetime.
C3D loads the selected installation's particle library and renders type 0
billboards in unsorted batches. Ordinary previews run at 60 ticks per second.
Backward and long seeks rebuild at most the last ten seconds. Native random
variations can differ between passes.

### Workshop vehicle exhaust

XML vehicle routes and `setVehicleMotion` read movement emitters directly
from the vehicle script. For example, the Aérotrain I80 HV uses these rows.

```ini
$CORE.ADD_PARTICLE_EFFECTS %ITEM_ROOT%/fx
$CORE.MOVING_PARTICLE aerotrain_i80.flame_mouth 0 2.82 -15.25 0.95 1 speed=2-48
$CORE.MOVING_PARTICLE aerotrain_i80.flame_tail 0 2.82 -15.25 1 1 speed=12-500 per=0.48
$CORE.MOVING_PARTICLE aerotrain_i80.jet_heat 0 2.82 -15.25 0.24 1 speed=12-500 per=0.8
```

- `%ITEM_ROOT%` is the vehicle folder. `%WS_ROOT%` is its Workshop item.
  A shared pack can use `12345/common/steam`. The viewer reads
  `particlesystems.ini` and `particleeffects.ini` from the declared folders,
  qualifies names by Workshop ID and loads them with the stock library from
  a private copy. Textures must be local DDS or PNG filenames.
- The operands are the effect name, local X Y Z, optional alpha and optional
  size. Both multipliers default to 1. Core coordinates use the signed body
  axes directly. Use `$CORE.MOVING_PARTICLE_JOINT` for a trailer outlet.
- Movement requires more than 1 km/h. The optional `speed=` range is inclusive
  in km/h. Without `per=`, C3D checks the effect's spawn interval.
  With `per=`, C3D emits by metres travelled, even with `$SPAWNFREQ 0`.
  Distance trails use finer steps aligned with film frames to resolve short
  fades. Type 0 systems with `TAG 2 0 0` use the native heat distortion pass
  when the selected graphics settings provide depth and heat effects.
- Inspect `particleFolders`, `particles` and `jointParticles` with
  `getVehicleScript`. A bound emitter can be outside its speed range.
  Check `traffic[].diagnostics` for missing files or unsupported options.
  This preview covers movement loops with `speed=` and `per=`. Other Core
  trigger states and bone attachment options are outside its scope.

## Sound

```jsonl
{"id":12,"command":"getVehicleSounds","vehicleScript":"media_soviet/trains/russian_loco_060da/script.ini"}
{"id":13,"command":"setSoundPreview","vehicleScript":"media_soviet/trains/russian_loco_060da/script.ini","role":"sound_engine","position":{"x":0,"y":12,"z":0},"volume":0.1}
{"id":14,"command":"play"}
```

`getVehicleSounds` returns the merged events, numeric parameters and diagnostics.
The viewer reads `$SOUND_PARAMS` relative to the selected media directory and
`$SOUND_PARAMS_WORKSHOP` relative to the vehicle script. Later profiles override
only the values they specify.

For an event named `itemID/event`, live preview and film audio read the
numeric pack under `media_soviet/workshop_wip`. The pack must register
the bank in `workshopconfig.ini` with `$ADD_CUSTOM_SOUNDS3D`. The bank's
`$EVENT3D` uses the local name. Bank and sample paths start at the pack root.
The [guideway scene](native-viewer-scenes.md#raise-a-monorail-or-maglev)
uses `9000000046/cd71_transrapid_hum` for the Transrapid.

Select one role (default `sound_engine`) or pass an installed 3D bank event
directly, for example `{"id":15,"command":"setSoundPreview","event":"horn_train1","loop":false,"volume":0.1}`.
Horn, engine start, stop and gear-change roles default to one shot. Other
roles and direct events default to looping. Set `loop` to override. Volume is
0–1, default 0. Pitch is a frequency ratio from 1/1024 to 2, default 1.
An empty event clears the voice.

The native listener follows the camera. [Audio zoom](native-viewer-scenes.md#audio-zoom)
is enabled by default for live and recorded sound. Standalone sound preview uses one
voice. Scene vehicles share the listener and play their own spatial voices
concurrently. Pause retains the buffers. Stepping is silent. Rewinding
restarts the sample on the next play. C3D reads a temporary bank with the
selected event, its variations and stock curves. For ordinary 16-byte WAV
format chunks, the private copy supplies the two zero extension-size bytes
that C3D expects. The original WAV and sample data stay intact.
For silent frame stepping with a synchronized soundtrack written to disk,
use [the scene film recorder](native-viewer-scenes.md#render-a-film).
`queued` is the C3D voice buffer state. It cannot verify speaker output.

## Check the integration

Run `python -B NativeViewer/tests/actor_effects_smoke.py --viewer <viewer.exe> --game-root <game-root> --output <output-directory>`
against the traffic example's installation. It checks muted concurrent voices,
vehicle selection, smoke and wheel animation, replay, reload and resize.

Run `python -B NativeViewer/tests/playback_smoke.py <viewer.exe> <game-root> <output-directory>`
with Pillow installed. Output must be outside the installation. Use
`--checks timer animation particles audio combined gear` to select tests.
The combined test uses the BR 80. The audio checks stay muted.

Run `python -B NativeViewer/tests/vehicle_motion_smoke.py <viewer.exe> <game-root> <WorldOverhaul-folder> <output-directory>`
for moving traffic. This test needs the asphalt road, concrete railway, KmZ,
BR 80 and Box066 assets. It writes frame images and JSON to a fresh directory.

Run `python -B NativeViewer/tests/vehicle_script_smoke.py --viewer <viewer.exe> --game-root <game-root> --output <output-directory>`
for script inspection, reversed trainsets, a steam tender, an articulated bus,
resource fill, a moving container, animation seeking and rejected replacements.
This test needs CWC and DLC 3 media.
