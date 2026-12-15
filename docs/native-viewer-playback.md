# Preview an animation, particles or sound

The building and vehicle editors can use the same NativeViewer command stream.
The helper loads C3D and media from the selected installation. It runs in its
own process. No game session, mod loader or separate renderer is required.
The animation, particle and sound bindings currently require C3D 1.2.0.9.

## Try the locomotive

From the launcher repo, run the following in PowerShell with a game installation
that includes the BR 80. The example uses its body, animated wheels, three
steam emitters and the engine event from its two sound profiles.

```powershell
$game = (Resolve-Path '..\..\gameDev').Path
$viewer = (Resolve-Path '..\..\build\native-viewer\RelWithDebInfo\WorldOverhaul.NativeViewer.exe').Path
& $viewer --game-root $game --phase day --startup .\NativeViewer\tests\br80_playback.jsonl
```

The [example](../NativeViewer/tests/br80_playback.jsonl) is muted. To hear it,
change `volume` in a copy to a low level such as `0.1` and use that copy.
Only the viewer's own mixer changes. A working audio output is required
even for a muted sound test. Omit the sound command to preview visuals alone.

## Drive an editor preview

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
and time. C3D draws the parts in place. There is no track or train simulation.

## Particle emitters

```jsonl
{"id":11,"command":"setParticlePreview","effect":"trainsmoke_black","position":{"x":0,"y":14.33,"z":0.35},"duration":2}
```

Alternatively send an `emitters` array of up to 16 such entries. An empty
array removes them. Positions are world metres. Flat ground is at Y = 10.
`duration` ends emission that many seconds from frame zero. Omit it or use
zero for continuous emission. Existing particles live out their own lifetime.
C3D loads the selected installation's particle library and renders type 0
billboards in unsorted batches. The simulation runs at 60 ticks per second.
Backward and long seeks rebuild at most the last ten seconds. Native random
variations can differ between passes.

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

Select one role (default `sound_engine`) or pass an installed 3D bank event
directly, for example `{"id":15,"command":"setSoundPreview","event":"horn_train1","loop":false,"volume":0.1}`.
Horn, engine start, stop and gear-change roles default to one shot. Other
roles and direct events default to looping. Set `loop` to override. Volume is
0–1, default 0. Pitch is a frequency ratio from 1/1024 to 2, default 1.
An empty event clears the voice.

The native listener follows the camera. One selected voice plays during
real-time playback. Pause retains its buffer. Stepping is silent. Rewinding
restarts the sample on the next play. This is a live audition without a
driving simulation, automatic layering, sample-accurate seeking or soundtrack
export. `queued` is the C3D voice buffer state. It cannot verify speaker output.

## Check the integration

Run `python -B NativeViewer/tests/playback_smoke.py <viewer.exe> <game-root> <output-directory>`
with Pillow installed. Output must be outside the installation. Use
`--checks timer animation particles audio combined gear` to select tests.
The combined test uses the BR 80. The audio checks stay muted.
