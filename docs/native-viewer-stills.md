# NativeViewer stills for agents

Use this to photograph a vehicle in a scene with real road or track geometry. It runs the installed Windows viewer and the game's C3D engine without starting the game. You need PowerShell, the installed viewer and the assets in the XML. For a multi-angle contact sheet, see [model and road sheets](native-viewer-sheets.md).

## Make the first picture

Run the following in a writable folder you own. It copies the selected XML into a new shot folder, pauses at the requested moment and saves one PNG. Change the first three values to choose a shot.

| Example | Subject | Camera names |
| --- | --- | --- |
| [road.xml](../NativeViewer/examples/stills/road.xml) | Covered KMZ truck on asphalt | `overview`, `detail` for the cab, `fixed` |
| [train.xml](../NativeViewer/examples/stills/train.xml) | 060DA locomotive and three loaded gravel wagons on concrete track | `overview`, `detail` for the engine, `wagon` for the first wagon, `fixed` |

```powershell
$example = 'train'
$camera = 'overview'
$frame = 0

$root = 'D:\projects\_WODEV'
$game = "$root\gameDev"
$viewer = "$game\WorldOverhaul\include\WorldOverhaul.NativeViewer.exe"
$examples = "$root\sourceCode\launcher\NativeViewer\examples\stills"
$folder = Join-Path $PWD ("shot-$example-" + (Get-Date -Format 'yyyyMMdd-HHmmssfff'))
New-Item -ItemType Directory -Path $folder -ErrorAction Stop | Out-Null
$scene = Join-Path $folder "$example.xml"
Copy-Item -LiteralPath "$examples\$example.xml" -Destination $scene -ErrorAction Stop
```

Run this second block to take the picture. **Repeat only this block** after editing your copy of the XML or changing `$camera` or `$frame`. Each run uses a fresh filename.

```powershell
$take = Join-Path $folder ("$example-$camera-f$frame-" + (Get-Date -Format 'HHmmssfff'))
Copy-Item -LiteralPath $scene -Destination "$take.xml" -ErrorAction Stop
@(
    @{ id = 1; command = 'setPlaybackClock'; fps = 30; frame = $frame }
    @{ id = 2; command = 'setSceneCamera'; camera = $camera }
) | ForEach-Object { ConvertTo-Json -InputObject $_ -Compress } |
    Set-Content -LiteralPath "$take.jsonl" -Encoding ascii -ErrorAction Stop

& $viewer --game-root $game --scene "$take.xml" --startup "$take.jsonl" `
    --hidden --width 1920 --height 1080 --frames 5 --capture-frame "$take.png" | Out-Host
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath "$take.png")) {
    throw "Capture failed. Check $(Split-Path $viewer)\native-viewer-error.log"
}
Get-Item -LiteralPath "$take.png", "$take.json"
```

The PNG is the picture. Its matching JSON describes the camera and lighting. The capture block also keeps a snapshot of the scene XML and the two-line startup file (`.jsonl`) for each take. Edit the working copy (`$scene`) between takes.

For example, after the first train picture, set `$camera = 'wagon'` and `$frame = 90`, then repeat the second block. The viewer receives these two commands before it draws.

```jsonl
{"id":1,"command":"setPlaybackClock","fps":30,"frame":90}
{"id":2,"command":"setSceneCamera","camera":"wagon"}
```

**Two different frame counts matter.** `$frame` chooses the instant. At 30 fps, `0` is the starting pose, `90` is three seconds in and `150` is five seconds in. The startup command pauses playback there. `--frames 5` lets the renderer settle for five draws at that same instant. Only the last draw is written. Without a startup file the standalone scene starts playing in real time.

## 1. Lay the road or track

Open `$scene` in a text editor. Both examples have a `world`, `infrastructure`, `vehicles` and `cameras` section inside `<scene version="1">`. Every object needs its own ID. Pick a road or a railway definition. These are the elements used inside `<infrastructure>` in the two separate examples.

```xml
<road id="street" x="0" z="0" length="200" yaw="0" era="mid"
      definition="WorldOverhaul/config/infrastructure/roads/native/road_asphalt/road_asphalt.ini"/>
```

```xml
<railway id="line" x="0" z="0" length="200" yaw="0" era="mid"
         definition="WorldOverhaul/config/infrastructure/rails/native/rail_concrete/rail_concrete.ini"/>
```

- `x` and `z` locate the **midpoint** in metres. A 200 m segment at the origin with `yaw="0"` runs from Z = −100 to +100. At 90° it runs along +X. If combining both examples, move one sideways, for example `x="20"`.
- To turn, add `curve="20"` for a 20° bend. To extend, give the next segment a new ID and `after="line"` in place of `x`, `z` and `yaw`. Give the vehicle `to="nextId"` to use the extension. [Curves and connections](native-viewer-scenes.md#join-straight-sections-and-bends)
- `world` sets the size in metres, `season` (`grow`, `harvest` or `winter`) and lighting, for example `timeOfDay="17:30"`. This clock is separate from movement.
- Paths starting with `media_soviet/` or `WorldOverhaul/` are relative to `$game`. Other relative paths start beside your XML. Absolute paths also work. Use forward slashes and escape `&` as `&amp;` in XML.

## 2. Put vehicles on the route

Use the vehicle's `script.ini` so the viewer can load its model, materials, animation and effects. Inside `<vehicles>`, link `from` to the road or railway ID. A suffix selects an exact lane or track. Use the plain segment ID first when switching to an unfamiliar definition.

```xml
<vehicle id="truck" from="street:road_lane_1_ab" offset="96.14" speedKmh="36"
         script="media_soviet/vehicles/covered_kmz_5320/script.ini"/>
```

A train is one vehicle. Add wagons inside the locomotive element in front-to-back order. Here the first wagon is full, the second is half full and the last is empty. Replace the single wagon row in `train.xml` with these three rows to try it.

```xml
<vehicle id="freight" from="line:rail_track_0" offset="74.13" speedKmh="36"
         script="media_soviet/trains/russian_loco_060da/script.ini" cargo="gravel">
  <wagon script="media_soviet/trains/russian_vagon_gravel/script.ini"/>
  <wagon script="media_soviet/trains/russian_vagon_gravel/script.ini" fill="0.5"/>
  <wagon script="media_soviet/trains/russian_vagon_gravel/script.ini" fill="0"/>
</vehicle>
```

- `offset` measures from the route start to the **rear of the entire vehicle or train**. To centre it at frame 0, use `(route length − total vehicle length) / 2`. The sample train is about 51.74 m long, so `(200 − 51.74) / 2 = 74.13 m`. Include the gaps between cars.
- The front must fit on the route. For longer trains add track or reduce `offset`. Leave space ahead for movement. Use frame 0 for a parked shot. `speedKmh` is the target speed, with acceleration from rest.
- `count="3"` repeats a wagon. Custom wagons replace the built-in formation. Remove all wagon rows to keep the formation in the locomotive script. Up to 31 trailing wagons are supported. Cargo needs a compatible resource visualization in the wagon script.
- For a custom vehicle, change `script` to its own file, for example `D:/my-project/truck/script.ini`. Keep its referenced files together. Keep the vehicle ID or update the camera's `target` too.

## 3. Position the camera

For a vehicle portrait start with a following camera. This one looks towards the centre of the train from above and ahead on its right.

```xml
<camera id="overview" target="freight" follow="true">
  <key time="0" x="39" y="17" z="8.6" lead="-17.4" height="2.4" fov="42"/>
</camera>
```

| Desired result | What to change |
| --- | --- |
| Move around the vehicle | With `follow="true"`, `x` is metres right, `y` up and `z` forward from the vehicle origin. Negate `x` to switch sides. Use negative `z` for a rear view. |
| Aim at a wagon | `lead` moves the aim along the train, `side` across it and `height` up. For the sample, `lead="-14.3"` aims at the first wagon. Subtract about 11.58 m for each subsequent gravel wagon. |
| Fit a longer train | Move the eye farther away and aim farther back. Increase vertical `fov` to widen the frame. Decrease it to zoom in. Start around 35–45°. |
| Stand beside the track and pan | Keep `target` and remove `follow`. The eye now uses world coordinates and the aim tracks the vehicle. |
| Lock the entire composition | Use a fixed world eye and aim as below. On these flat scenes ground level is Y = 10, so Y = 14 is 4 m above ground. |

```xml
<camera id="fixed">
  <key time="0" x="39" y="27" z="26" lookX="0" lookY="12.4" lookZ="0" fov="42"/>
</camera>
```

Place each camera inside `<cameras>`. Set `$camera` to its exact ID and rerun the capture block. If the vehicle has already passed a fixed camera, return to frame 0 or use `overview`. For more camera options see [Direct the camera](native-viewer-scenes.md#direct-the-camera).

## 4. Hand off the shot

Open the PNG at full size. Check the wheels on the road or rails, the ends of the vehicle, visible cargo and any lettering. Give the requester the PNG and keep the XML, startup file and JSON with it. If using a scene with a heightmap or other scene-relative assets, keep those beside the XML in their original relative locations.
