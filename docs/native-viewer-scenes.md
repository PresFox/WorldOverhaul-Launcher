# NativeViewer scenes

Open [the traffic example](../NativeViewer/tests/traffic_scene.xml) from the launcher repo.
It uses the development installation's asphalt road, concrete rail, KmZ trucks,
DLC 3 BR 80, CWC kiosk and installed citizen catalogue.

```powershell
$game = 'D:\projects\_WODEV\gameDev'
$viewer = "$game\WorldOverhaul\include\WorldOverhaul.NativeViewer.exe"
& $viewer --game-root $game --scene .\NativeViewer\tests\traffic_scene.xml --startup .\NativeViewer\tests\traffic_crossing_camera.jsonl
```

The viewer starts playback automatically. Omit `--startup` and its file for
a full overview. At 14 seconds two trucks wait for the
train. At 18 seconds a truck turns left at the T junction while another waits
on the side street. [A second example](../NativeViewer/tests/mixed_scene.xml)
shows both junction shapes without traffic.

## Start with a citizen

```xml
<scene version="1">
  <world size="200" season="grow" timeOfDay="14:30"/>
  <citizens>
    <citizen id="walker" era="mid" seed="12" x="7" z="8"
             toZ="24" speedKmh="4.5" repeat="true"/>
    <citizen id="customer" era="old" seed="7" x="10" z="13"/>
  </citizens>
</scene>
```

- Only `world` is required. Its flat square has a side of 64 to 4,000 metres
  (default 1,000). Its centre is X/Z zero. Ground is at engine Y = 10 m.
  Time accepts `HH:mm` or decimal hours. Seasons are `grow`, `harvest` and
  `winter`. Defaults are noon and `grow`.
- Give each item a unique ID of up to 48 letters, digits, underscores,
  hyphens or dots. Paths starting with `media_soviet/` or `WorldOverhaul/`
  start at the game root. Other relative paths start beside the XML.
- A citizen stands still unless given a different `toX` or `toZ`. The omitted
  coordinate stays unchanged. Walk once and switch to idle on arrival, or use
  `repeat="true"` to walk back and forth. Speed defaults to 5 km/h and accepts
  0 through 20. Walks follow a straight line. Place both ends clear of obstacles.
- The installed looks catalogue chooses a model, material and compatible
  native walk and idle animations. Use `era="old"`, `mid`, `late` or
  `default` for the catalogue root. Specify an integer `seed` to keep the
  person reproducible when reordering the list. Changing the season reselects
  the outfit and mesh for that seed at the current point on the walk.

## Lay out the network

Put these items in one `infrastructure` section. Positions are in metres,
with `yaw` in degrees from +Z towards +X. Position and yaw default to zero.

| Item | How to place it |
| --- | --- |
| `road`, `railway` | Use `definition` for the infrastructure INI. Each segment has its own `era`, centre `x` and `z`, `yaw` and `length` (1–1,000 m, default 100). |
| `junction` | Set `type="T"` or `type="X"` and give one road definition for all arms. Length is the full through span, at least 40 m. Each arm ends half that length from the centre. The T's side arm points towards local −X. |
| `crossing` | Reference a straight `road` and `railway` by ID. They must intersect at right angles. The viewer fits the pavement and places two posts and barriers. Use `set` for a crossing catalogue ID or omit it for the installed selection. `closed="true"` lowers the barriers, flashes the lamps and stops road traffic. |
| `signal` | Reference a `railway` ID. Set `station` in metres from the midpoint along the track, negative towards the start. Use `aspect="red"` (default) or `green`. Set `reverse="true"` for traffic running towards the start. |

Junctions start without traffic lights. With `trafficLights="true"`, set
`green="main"` for the through approaches, `side` for the side approaches,
or `none` for all red. Signals and barriers keep the authored state until
the scene is reloaded. Trains do not operate the barriers automatically.

Put buildings in `buildings`. Each `building` takes `renderConfig`, `x`,
`z`, `yaw` and optional height `y` relative to the ground. The viewer reads
the principal `MODEL` and `MATERIAL` and uses a sibling `building.ini` for
lighting when available. It skips LOD alternatives and separate emissive meshes.

## Route a vehicle

Add a `vehicles` section. This entry uses the roads in the traffic example.

```xml
<vehicle id="turner" from="south" to="west"
         script="media_soviet/vehicles/covered_kmz_5320/script.ini" speedKmh="22"/>
```

Use segment IDs for the shortest directed route or exact lane IDs such as
`main:road_lane_1_ab` to pick a lane. With no `to`, the vehicle follows the
selected route only. Adjacent lane ends must be within 25 cm and point in
the same direction. Aim for coincident endpoints. Select the reverse track
ID for a return trip. Road and rail routes stay separate.

Speed defaults to 35 km/h. Set `offset` in metres from the route start to
the **rear** of the vehicle. Stagger vehicles that share a starting lane.
The viewer rejects initial overlaps. Drivers brake for queues and fixed
controls, account for vehicle length and reserve intersecting paths. Turn
indicators use script mounts or derive them from front and rear lights.

This is a preview simulation. It samples up to ten minutes at 10 Hz with
interpolation between steps, then holds the last vehicle poses. It handles
up to 24 vehicles and 64 citizens. Each citizen plays its own walk or idle
animation. Citizens have no sound or particle emitters.

## Vehicle effects

Each `vehicle` automatically uses the sounds, movement animation and emitters
available in its script. Two vehicles using the same script have separate
positions, animation frames and playback states. A train counts as one
vehicle. Its sound follows the locomotive. Emitters on wagons and articulated
trailers follow those bodies. Each vehicle supports up to 16 emitters.

```xml
<vehicle id="following" from="main:road_lane_1_ab"
         script="media_soviet/vehicles/covered_kmz_5320/script.ini"
         speedKmh="36" soundRole="auto" volume="0.08" particles="true" animation="true"/>
```

- `soundRole` defaults to `auto`. Each vehicle plays one event at a time,
  switching between engine or rolling noise and braking where available.
  Choose a profile role such as `sound_horn` or use `off` to skip audio.
- `volume` runs from 0 to 1 and defaults to 0.15. Hidden scene loads set it
  to zero. Sound plays during real-time playback. Pausing and stepping are silent.
- `particles="false"` skips the vehicle's emitters. `animation="false"`
  skips the movement clip. Neither setting stops wheels or bogies from
  following the route.

## Drive a scene from an editor

With `--stdio`, loading a scene starts paused. Send one JSON object per line.
Use absolute filenames when the current directory is uncertain.

```jsonl
{"id":1,"command":"loadScene","file":"D:/projects/_WODEV/sourceCode/launcher/NativeViewer/tests/traffic_scene.xml"}
{"id":2,"command":"seek","frame":420}
{"id":3,"command":"getState"}
{"id":4,"command":"setSeason","season":"winter"}
{"id":5,"command":"play"}
```

At the default 30 fps, frame 420 is the crossing shot. Inspect `scene`,
`motionRoutes`, `traffic` and `citizens` in `getState`. Each driver reports
`waitingFor`, `indicator`, `flashing`, `effects` and any `diagnostics`.
`captureEditorFrame` includes the same traffic and citizen lists for the
rendered frame. Each citizen reports the current
model, material, animation, frame and position. Reload with `preserveView:true`
to keep the camera. [Single vehicle playback](native-viewer-playback.md)
also accepts `route` and `destination` on this network. Calling
`setVehicleMotion` replaces the group with that one vehicle.

To change one vehicle's sound without restarting the scene, use its XML ID.
Omitting `vehicle` targets the first entry. Reloading restores the XML settings.

```jsonl
{"id":6,"command":"setVehicleSound","vehicle":"following","soundRole":"off"}
{"id":7,"command":"setVehicleSound","vehicle":"following","soundRole":"auto","volume":0.08}
```
