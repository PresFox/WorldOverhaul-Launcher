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

The [S-bend example](../NativeViewer/tests/curved_scene.xml) runs a truck
and a steam locomotive along two 140 m curves each. The camera starts
11 seconds into playback, as the train approaches a red signal. Omit
`--startup` and its file to play from the beginning with a wider view.

```powershell
& $viewer --game-root $game --scene .\NativeViewer\tests\curved_scene.xml --startup .\NativeViewer\tests\curved_scene_camera.jsonl
```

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

## Place grass and trees

The [wooded road example](../NativeViewer/tests/vegetation_scene.xml) opens
beside a passing truck, nine seconds into the scene. From the launcher repo,
run the following in PowerShell.

```powershell
$game = 'D:\projects\_WODEV\gameDev'
$viewer = "$game\WorldOverhaul\include\WorldOverhaul.NativeViewer.exe"
& $viewer --game-root $game --scene .\NativeViewer\tests\vegetation_scene.xml --startup .\NativeViewer\tests\vegetation_scene_camera.jsonl
```

Add a `vegetation` section alongside `world`. It also works in a scene with
no buildings, vehicles or roads.

```xml
<scene version="1">
  <world size="160" season="grow" timeOfDay="09:30"/>
  <vegetation>
    <tree id="landmark" type="pine1" x="6" z="7"/>
    <grove id="pines" type="pine2" x="-26" z="10" width="36" length="55" count="18" seed="1701"/>
    <grass id="meadow" x="0" z="6" radius="28" density="0.85" seed="41"/>
  </vegetation>
</scene>
```

- A `tree` stays at the exact X/Z position you give it, even on a road.
  Use the internal `type` from `WorldOverhaul/vfx/core/trees/trees.json`.
  Scenes with trees load the catalogue automatically. Send `listTreeTypes`
  to see the choices. For an empty viewer, start it with `--trees` first.
- A `grove` scatters `count` trees of one type. Combine groves for a mixed
  forest. The scene can contain up to 4,096 trees in total. If there is too
  little clear ground, enlarge the grove or lower its count.
- A `grass` patch accepts `density` from 0 to 1, with 1 as the default.
  The viewer draws grass close to the camera, fading it out at 50 m.
  Harvest uses autumn grass and winter hides the blades.
- For both areas, X and Z specify the centre in metres and default to zero.
  Give either a `radius` or both `width` along X and `length` along Z.
  Keep the whole area inside the world. The ID and integer `seed` (0 to
  10,000,000, default 1) keep placement repeatable when reloading a scene.
- Scattered trees and grass avoid road surfaces, junctions, tracks, ballast
  and the rectangular bounds of ground-level buildings. Keep individual
  trees clear of those areas yourself.

For automation, `getState` reports the counts in `scene.trees` and
`scene.grassPatches`. Its `roadTrees` array lists each tree's type and
position. Grove members have IDs such as `pines:1` and `pines:2`.

## Lay out the network

Put these items in one `infrastructure` section. Positions are in metres,
with `yaw` in degrees from +Z towards +X. Position and yaw default to zero.

| Item | How to place it |
| --- | --- |
| `road`, `railway` | Use `definition` for the road or ground rail INI. Each segment has its own `era` and `length` (1–1,000 m, default 100). Position it by midpoint and heading or use `after`. Add `curve` or `radius` for a bend. |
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

## Join straight sections and bends

These two roads form an S. The second starts where the first ends and
continues in the same direction before bending the other way.

```xml
<road id="road_in" definition="WorldOverhaul/config/infrastructure/roads/native/road_asphalt/road_asphalt.ini"
      x="-20" z="0" yaw="0" length="140" curve="65"/>
<road id="road_out" definition="WorldOverhaul/config/infrastructure/roads/native/road_asphalt/road_asphalt.ini"
      after="road_in" length="140" curve="-65"/>
```

The same attributes work on `railway`.

- `length` measures distance along the centreline. The point at `x`, `z`
  is halfway along that line. Its tangent there has heading `yaw`.
- `curve` gives the total turn in degrees, up to 180° in either direction.
  Positive turns from local +Z towards +X. Negative turns the other way.
  Zero or omitting both bend attributes gives a straight section.
- Alternatively specify a signed radius in metres. For a 140 m section,
  `radius="-123.406294"` gives the same turn as `curve="-65"`. Use one
  attribute per bend. Chain sections for a larger turn.
- Use `after` in place of `x`, `z` and `yaw`. It joins the start to the
  named segment's positive end. A road may also follow the through arm
  of a junction. Keep lane positions, travel directions and track dimensions
  consistent across the join. Use `from` and `to` to route vehicles.
- Signal `station` measures travel along the arc from the track's midpoint.
  The signal faces the tangent there. The train stops 2 m short of red
  when there is room. Use `reverse="true"` for the opposite approach.
- The viewer warns when the radius falls below the rail class minimum.
  It rejects bends tight enough to fold the road or track surface over itself.
  Junction arms and the two segments forming a level crossing must be
  straight. Use short straight sections between bends at a crossing.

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
