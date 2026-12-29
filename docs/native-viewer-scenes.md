# NativeViewer scenes

For a single picture, start with [NativeViewer stills for agents](native-viewer-stills.md). It includes a truck, a freight train and commands to capture a specific moment as a PNG.

[Edit XML and refresh via MCP](#edit-xml-and-refresh-via-mcp) · [Building lamps and aiming](#aim-lights-on-a-building) · [Light attributes](#place-and-time-lights) · [Plazas](#pave-a-plaza) · [Citizen models and skins](#pick-models-and-skins-from-a-list) · [Animation sequences](#play-a-clip-or-an-ordered-sequence)

[Edit a scene](#edit-a-scene-on-the-map) · [Flowing water](#add-flowing-water) · [Record a live preview](#record-a-live-preview) · [Control the viewer from a script](#drive-a-scene-from-an-editor) · [Render a two-train film with sound](#render-a-film) · [Direct the camera](#direct-the-camera) · [Assemble trains](#assemble-trains) · [Raise a monorail or maglev](#raise-a-monorail-or-maglev)

## Edit XML and refresh via MCP

If the Scene Editor already has your scene open, skip to step 2.

1. **Open a working copy.** Run this in a writable shot folder to copy
   [Night plaza](../NativeViewer/tests/night_plaza_scene.xml) and open it
   in the map editor. Press **F5** once if you want to see changes in 3D.

   ```powershell
   $native = 'D:\projects\_WODEV\sourceCode\launcher\NativeViewer'
   $shot = Join-Path $PWD ("night-" + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '.xml')
   Copy-Item -LiteralPath "$native\tests\night_plaza_scene.xml" -Destination $shot -ErrorAction Stop
   $editor = Start-Process -FilePath 'C:\Python314\pythonw.exe' -WorkingDirectory $native -PassThru `
       -ArgumentList ('-B scene_editor.py "' + $shot + '"')
   $shot
   $editor.Id
   ```

2. **Edit the open XML on disk.** Check that the map has no unsaved changes.
   In Night plaza, find the light with `id="sweep"`, set `rotate="-10"` and
   save. This reverses the searchlight and gives it a six-second revolution.
   Finish writing any heightmap before requesting a reload. Keep a copy of
   the previous files if you need to undo.
3. **Call `reload_scene` on the `scene_editor` MCP server.** Pass `{}` for one
   editor, or `{"editor_pid": 12345}` with the actual `$editor.Id` from step 1.
   The PID belongs to the Python map editor. The tool always reads its open file.
4. **Read the reply.** Check `ok`, compare `file` with the XML you edited,
   and check `previewRefreshed` before reporting a 3D update. Repeat steps 2–4.
   [Setup, failure cases and command-line fallback](#refresh-the-open-scene-from-disk)

Start with `<scene version="1">` and one `<world/>`. Each top-level section
can appear once. Merge new items into the existing `<lights>`, `<buildings>`
or other section. Give scene objects unique IDs across sections, using
1–48 ASCII letters, digits, underscores, dots or hyphens. Attribute names
are case-sensitive. Use `true` or `false` and decimal points. NativeViewer
reports unknown attributes with the XML line number. Paths beginning with
`media_soviet/` or `WorldOverhaul/` resolve under the game folder. Other
relative paths resolve beside the XML.

## Edit a scene on the map

Double-click [Scene Editor.pyw](../NativeViewer/Scene%20Editor.pyw) in the
launcher's NativeViewer folder. It opens a new 300 m square. **Example**
loads an editable [valley with a lake](../NativeViewer/tests/valley_scene.xml)
as a fresh draft. **New** lets you choose another world size.

**F5** previews the current draft. After another program changes the XML
or its heightmap, click **Refresh XML** beside **Fit** on the map toolbar.
It rereads both files and updates the map and any open 3D preview. The map
keeps its zoom and centre, and the preview keeps its camera. Playback
returns to frame zero and keeps its playing or paused state.

Open or save a scene to enable **Refresh XML**. If the scene has unsaved
edits, choose **No** to keep them or **Yes** to discard them and reload.
Reloading starts a fresh undo history. The [`reload_scene` MCP tool](#refresh-the-open-scene-from-disk)
always refuses to discard edits.

| Tool | How to use it |
| --- | --- |
| Trees | Use **Single** for precise placement, **Brush** for a patch of forest or **Line** for a straight row. Pick one species from the list or select several under **Mix…**. |
| Raise and Lower | Adjust the radius and height per pass. Click or drag over the ground. Hold Shift to reverse the brush. |
| Level | Place the centre dot at the height you want. Click to flatten the circle, or drag to keep that first height along the stroke. The bottom bar shows the centre height before you click and the locked height as you drag. Roll the wheel to size the brush. **Ctrl + wheel** zooms. **Ctrl+Z** undoes the stroke. |
| Water → Sea level | Enter the water level in metres and press **Apply level**. Use **0** for the scene datum. **Remove level** switches the water plane off. |
| Water → Springs | Set flow in m³/s and radius in metres, then click the map to add a spring. Click a blue dot to edit it and choose **Apply changes** or **Remove**. [Speed and warmup](#add-flowing-water) apply to all springs. Press **F5** to preview from the start. |
| [Lights](#place-and-time-lights) | Click **Edit light…** to pick a fixture and its settings. Click the map to place, click a light to edit, drag to move or Shift-click to copy. **Night** and **Day** set the scene time. Press **F5** for the 3D view. |
| [Plaza](#pave-a-plaza) | Choose a surface by its thumbnail. Use **Area** for a rectangle, **Line** for a strip, **Brush** for a freehand shape or **Paint** to change an existing surface. |
| Road, Rail and Path | Choose a definition, click the start, then roll the wheel to bend by 5° per step. Click to build. Keep clicking to extend. Shift aligns a free endpoint to 45° steps. Right-click or Esc ends the run. |
| Path | Choose a ground footpath or bicycle path. Lit paths place lamps along the bend. Paths snap to other paths and create no automatic junctions or crossings. |
| Raised rail | Choose monorail or maglev. Set **Start** and **End** beam heights before placing the span. Snapping to a station, tower or existing beam sets the matching height. The bottom bar shows the grade. |
| Camera | Click the camera position, then the point to look at. Change either height or the field of view with **Apply settings**. Press **F5** to see the opening view. **Clear start** restores the previous camera behaviour. |
| Upgrade | Pick **Road**, **Rail** or **Footpath**, choose a replacement and click the highlighted section. Zoom in to target one track of a pair. Road mode also works on junctions. |
| Road junctions | Draw into another road for a **T** or across it for an **X**. Click the round **T** or **X** marker to set the traffic lights. |
| Parallel pair | Enable this under Road, Rail or Path and set the distance between centrelines. Draw down the middle. To continue, move the pointer to set the length and roll the wheel to steer. Both lines join the last pair. Finish the run to change the spacing. |
| Buildings | Search by name, source or Workshop ID. Select a result to see its picture and dimensions, or browse to a `renderconfig.ini`. Roll the wheel to rotate in 15° steps or use the slider. Click to place the building. |
| Station tracks | Choose **Rail**, leave **Snap ends** on and click a station dot to start or finish. Click two opposite dots on the same station to lay a through track. |
| Trains | Hover over a track with **Rail** to see its ID. Open **Trains…** in the top bar to choose the locomotive, route, wagons and [cargo](#load-freight-wagons). |
| Signals | Choose red or green. Hover over the track to check the train direction arrow. Reverse the direction to serve the opposite approach. Click to place the signal. Zoom in to choose between tracks. |
| Erase → Single item | Click the item on the map. Erase signals and the gold crossing markers before deleting the lines they use. Other XML references such as vehicle routes must also be removed first. |
| Erase → Tree brush | Click or drag to clear individual trees within the red circle. Roll the wheel to size it. Release to apply, or press **Esc** during the drag to cancel. **Ctrl+Z** restores the whole stroke. XML groves, grass and other objects stay in place. |
| Import heightmap | Pick a grayscale PNG and enter the elevations represented by black and white. Undo restores the previous terrain. |

Under **Trees**, each selected species has an equal chance at each spot.
To return to one species, pick it from the list. The scene stores each
tree's species and coordinates so that refreshing the preview, redoing a
stroke or reopening a save keeps exactly the same arrangement.

- **Brush** paints a circle. Roll the wheel to change its radius or use
  the slider. **Ctrl + wheel** zooms. Set **Trees / ha** to the target
  number per 10,000 m². Click once or drag. Retracing a stroke while
  holding the mouse button avoids planting the same ground twice.
- **Line** previews a row between the first click and the pointer. Set
  the spacing in metres, click the end and keep clicking to extend.
  Hold **Shift** to snap to 45° steps. Right-click or **Esc** finishes.
- Both skip water, roads, paths, tracks and nearby trunks. They also leave 6 m
  around building origins. Check the edges of larger buildings yourself.
  **Single** places a tree at the chosen point or draws a freehand row
  when dragged. **Ctrl+Z** removes one stroke or line section.

The bottom bar shows the actual bend and radius. Rail curves stop at the
class minimum, measured on the inside track for a pair. Raised guideways
use the bridge radius. The initial spacing is the line width plus at least
0.5 m of clearance. One undo removes the whole pair and its new crossings.

In **Building → Choose building…**, search for `userbuildings` to see the
local saves in `media_soviet/buildingeditor/userbuildings`. You can combine
that with a building name or a folder number. Reopen the chooser after
saving in the Building Editor. It checks local saves again and keeps the
stock and Workshop lists cached. Unpublished drafts stay out of the list.

The building chooser looks beside `renderconfig.ini` for `imgpreview`, then
`imagegui` or `preview`. It accepts PNG, JPG, JPEG, DDS, TGA and BMP images.
The map uses the outer convex outline of the full-size models, including
overhangs, rotated about the building's own origin. The roof label gives the
highest point in metres above that origin. Buried foundations add nothing
to the height. A question mark means the model geometry could not be read.

**Connecting a station**

1. Place the station and select a compatible rail type. Pale dots mark the
   track ends defined in its `building.ini`. A gold dot is under the pointer.
   Mint means a railway endpoint is already there. Zoom in with **Ctrl + wheel**
   to separate neighbouring platforms.
2. Click a dot to leave the station in the direction of the short line.
   Move to set the length, roll the wheel to steer and click to lay track.
   To arrive, click a dot as the end of a run. The editor fits the curve to
   the platform direction and checks the rail class's minimum radius.
3. Use **Parallel pair** for two adjacent parallel platforms. Click the
   middle dot to use their spacing. A continuing pair keeps its spacing.
   For a through route, lay the section between opposite dots as well.
   The editor saves ordinary `railway` sections that vehicles can use.
4. If the entrance sits above or below the ground, use **Level** around
   the building first. Monorail and maglev spans use the station elevation
   within the guideway's height limits. A span through a station omits
   automatic pillars. Underground station tracks are unsupported.

An upgrade keeps the section's position, bend, ID, era and connections.
The editor checks curve radius and crossing clearance. A raised guideway
needs a replacement that supports both heights and the grade. Use **Ctrl+Z** to
undo the last replacement.

Water fills every depression below the chosen level. At exactly 0 m the
waves can wash over a new flat map. To keep roads dry, tick **Raise low
land to 0.5 m above water** before applying. This edits the heightmap
across the scene, raising land in the first half metre above the waterline
and leaving the basin and higher hills alone. **Ctrl+Z** undoes the level
and terrain change together. Removing water alone keeps the edited land.

For a road junction, finish the through road with **Esc**. Start the side
road and click on the through road for a T, or continue past it for an X.
To turn a T into an X, draw from the open side to the T marker. The editor
finishes the run at a junction. Click the marker to switch **Traffic lights**
on or off and choose **Main road green**, **Side road green** or **All red**.
New junctions start with the main road green. The preview holds the chosen
phase throughout playback. Press **F5** to preview a change.

Existing drawings can show gold **T+** or **X+** markers where roads already
meet. Click one, choose the lights and press **Create junction**. Opening
the scene leaves the roads untouched. **Ctrl+Z** restores the original
approaches in one step.

Meet at 45° or more and leave at least 20 m of road on each arm. The
viewer uses a right-angle junction with the through road's definition
and era. The editor fits the approaches to its ends. Nearby level crossings
stay on the appropriate road section. Leave room for both junctions when
drawing across multiple roads. Move any vehicle routes or chained sections
that refer to a road before splitting it.

Drawing a ground railway across a road, or a road across a ground railway,
adds a level crossing automatically. Look for one gold X per crossing.
The segments must cross once at 45° or more with room for both approaches.
Use longer segments if the intersection is close to an endpoint. Nearby
parallel tracks share one marker and one set of outside barriers, open by
default. Erasing that marker removes the crossing for both tracks. Opening
an existing XML scene leaves its authored intersections alone.

Zoom with the mouse wheel or use **Ctrl + wheel** while bending a line
or rotating a building. Drag with the middle button to pan. **Fit**
returns to the whole map. Ctrl+Z and Ctrl+Y undo and redo one stroke at a time.
**Preview in 3D** or F5 sends a temporary copy to NativeViewer. Use it again
to refresh the same window. Zoom in on the map before previewing to frame
a smaller area. A saved opening view takes priority, followed by any scripted
camera. The camera and target heights are measured above terrain when you
place them. Later terrain edits leave their world positions unchanged.

Real-time previews sample motion on a 120 Hz clock and present each
finished frame without waiting for desktop VSync. This can cause tearing.
The game's settings and the frame rate chosen for film export stay unchanged.
To measure actual rendering speed over the control pipe, send `ping` twice
and divide the change in `renderedFrames` by elapsed seconds. The playback
clock counts simulation steps and can advance several steps per frame.

**Save** writes an XML scene and a 16-bit PNG beside it. Keep the pair
together. The editor uses a 513 × 513 elevation grid and resamples imported
maps to that size. The imported PNG stays intact. Use **Save as** with a new
filename for a separate copy. A local definition or model referenced by
an existing scene stays in its own folder when you save elsewhere.

Vehicles, groves and camera keys pass through when saving.
Add traffic routes in XML as described below.

The editor uses Python 3.10+ with Tk, Pillow and NumPy. It finds the workspace
`gameDev` installation by default. To use another installation or viewer build,
run this from the launcher repo.

```powershell
python -B NativeViewer/scene_editor.py --game-root $game --viewer $viewer --example
```

## Import terrain in XML

```xml
<scene version="1">
  <world size="320" heightmap="valley.png" minHeight="-2" maxHeight="16"
         waterLevel="0.35" season="grow" timeOfDay="15:20"/>
</scene>
```

Use an 8-bit or 16-bit single-channel grayscale PNG, 2–4096 pixels per side.
The image spans the square world. The top left corner is negative X and
positive Z. Columns increase X and rows decrease Z. The viewer samples
between pixels with bilinear interpolation and rebuilds C3D terrain and
collision data in memory.

Black maps to `minHeight` (default 0) and white to `maxHeight` (default 100).
Both and the optional water plane are metres relative to the usual ground
at engine Y = 10. Values run from −500 to 500. The range must span at least
1 mm. In this example the terrain runs from Y = 8 to 26 m and water is at
Y = 10.35 m. Omit `waterLevel` to leave out the flat water plane.

Roads, footpaths, ground rails and their routes follow the terrain. Buildings use
the height at their origin. Individual trees plant exactly where placed.
Scattered trees and grass avoid ground below the water plane. Raised rail chains measure
all beam heights from terrain at the first piece's midpoint. Supports
extend down to local ground. A buried support produces an error. Check
steep grades, clearances and building foundations in 3D.

For automation, `getTerrainHeight` takes `x` and `z` in metres and returns
the engine elevation `y`. `getState.scene` reports the map path, dimensions,
and elevation range when the scene uses a PNG.

## Add flowing water

Open [the river example](../NativeViewer/examples/flowing_water.xml) in the Scene Editor
and press **F5**. Its 138 m³/s spring feeds a bend through a wooded valley.
To watch the dry riverbed fill, select **Water → Springs**, click the blue
dot near the top, set warmup to **0** and speed to **50**, then click
**Apply changes** and press **F5**. Keep the adjacent PNG with the XML.

Save this as `spring.xml` and [play the scene](#play-a-scene). Water spreads
out from the middle of a flat field. For a river, add a [heightmap](#import-terrain-in-xml)
with a downhill channel and move the spring to its upper end. The water
follows the shape of the ground, so a hollow can fill before it spills.

```xml
<scene version="1">
  <world size="256" timeOfDay="14:30"/>
  <flowingWater speed="2" warmup="5">
    <spring x="0" z="0" flow="20" radius="3"/>
  </flowingWater>
  <cameras start="bank">
    <camera id="bank">
      <key time="0" x="0" y="25" z="-30" lookX="0" lookY="10" lookZ="0"/>
    </camera>
  </cameras>
</scene>
```

- Add one `flowingWater` section alongside `world` with 1–128 springs.
  An [imported map window](#import-a-river-from-a-game-map) can have zero extra springs.
  Leave it out to skip the simulation. The optional `world` attribute
  `waterLevel` still sets the sea. Water drains into the sea and off the
  edges of the scene. Place springs above sea level.
- Each spring requires `x` and `z` in metres from the scene centre and
  `flow` in cubic metres per simulated second, greater than 0 and at most
  100,000. Springs have no ID. Keep the whole `radius` inside the scene.
  Its value in metres spreads the total flow over a circle. Omit it or
  use 0 for the nearest interior cell.
- `warmup` runs the water for 0–3,600 simulated seconds before the first
  frame (default 0). `speed` sets the number of simulated seconds per
  playback second, from 0.1 to 60 (default 1). In this example the first
  frame shows five seconds of flow, and five seconds of playback bring
  the water to 15 seconds.
- The simulation uses 256 × 256 cells. Each cell spans 1 m in this example
  and 4 m in a 1,024 m scene. Make channels several cells wide. Small
  scenes need more calculation steps per second, so start with a short
  warmup and a low speed when checking the layout.

The viewer takes four water samples per playback second. Pausing also
freezes the ripples. In a live view the last surface stays visible while
the calculation catches up. Stepping, seeking and recording wait for the
requested sample. `getState.flowingWater` reports `ready`, `wetCells`
(excluding the sea), `cellMetres` and `simulatedSeconds` for the latest
rendered sample. `imported` tells you whether a map supplied the initial
water. `springs` counts only the springs in XML. Without a `flowingWater`
section the whole status is null.
One seek can calculate up to 500,000 steps. A step takes 0.05 simulated
seconds per metre of cell width. Seeking backwards starts from dry ground
or the imported water, then repeats the warmup on the current terrain.

In the standalone viewer, `digTerrain` also works on a scene with springs.
It lowers the ground under a viewport pixel and keeps the existing water.
`resetTerrainEdits` restores the loaded terrain. These temporary edits
survive resizing and disappear on reload. For permanent terrain changes,
use the Scene Editor brush and save the scene. The next **F5** starts a
fresh simulation on that terrain.

## Import a river from a game map

Use [import_water_scene.py](../NativeViewer/import_water_scene.py) on
Windows with Python, NumPy and Pillow. Supply the original game map
through `--game-root` and the matching miningOverhaul `.wochange` file.
The importer verifies the original and reconstructed ground files in
memory. It writes only to a new folder outside the game.

From `sourceCode/launcher`, this example uses the Polish map from DLC 4.
Choose an output folder that does not yet exist.

```powershell
python .\NativeViewer\import_water_scene.py --game-root ..\..\gameDev --change ..\components\miningOverhaul\vfx\maps\dlc4-terrains-poland.wochange --output "$HOME\Documents\PolandRiver"
```

Open `river.xml` in the Scene Editor and press **F5**. The first frame
already has water. Use **Water → Springs** to adjust speed and warmup,
or click the map to add extra springs. The map's own springs stay fixed.
Keep `river.heightmap.png` and `river.water` beside the XML. **Save As**
in another folder keeps a reference to the original water file.

By default the importer finds a square with the most moving inland water.
For a specific location append `--origin 180 464`. These are column X
and row Z of the first cell, each from 0 to 1792. The original 2048 × 2048
grid begins at (−10000, −10000) m and increases towards +X and +Z.
Each step is 9.765625 m. For the Polish map, `--origin 1092 321` selects
a section with culverts.

The generated `<flowingWater initial="river.water"/>` works at a world
size of 2500 m. The 256 × 256 cells retain their depths, east and south
flows, sea mask, culvert beds and source rates. Wet river cells at the
cut edges hold their individual starting levels. Dry cut edges drain.
The heightmap is a 16-bit representation of the changed ground. High
windows shift down together to fit the editor's height range. The XML
comment records the shift. The importer leaves out trees, ground paint,
buildings, roads and bridges. The `overhead` camera shows the whole square.

## Play a scene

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

- Only `world` is required. Its square has a side of 64 to 4,000 metres
  (default 1,000). Its centre is X/Z zero. Ground is at engine Y = 10 m.
  Time accepts `HH:mm` or decimal hours. Seasons are `grow`, `harvest` and
  `winter`. Defaults are noon and `grow`.
- A citizen stands still unless given a different `toX` or `toZ`. The omitted
  coordinate stays unchanged. Walk once and switch to idle on arrival, or use
  `repeat="true"` to walk back and forth. Speed defaults to 5 km/h and accepts
  0 through 20. Walks follow a straight line. Place both ends clear of obstacles.
- With no `model`, the installed looks catalogue chooses a model, material and compatible
  native walk and idle animations. Use `era="old"`, `mid`, `late` or
  `default` for the catalogue root. Specify an integer `seed` to keep the
  person reproducible when reordering the list. Changing the season reselects
  the outfit and mesh for that seed at the current point on the walk.
- Set `yaw` to face a fixed direction, in degrees from −360 to 360. Zero faces
  +Z, 90 faces +X and 180 faces −Z. Without it, walkers face their direction
  of travel and stationary people start facing +Z. Feet follow terrain height.
- Each scene supports 1,024 citizens, separate from the 512 general scene items.
  Citizens sharing a mesh, skin, animation and scale reuse that loaded clip.
  Each still has a separate pose, position and draw call.

### Pick models and skins from a list

The [cast example](../NativeViewer/tests/citizen_cast_scene.xml) uses installed
assets. Put `citizenModels` beside `citizens` in the scene. Each citizen draws
one entry, keeping its model and skin together.

```xml
<citizenModels>
  <list name="males">
    <model id="worker1" skin="media_soviet/workers2/worker1.mtl"/>
    <model id="worker2" skin="media_soviet/workers2/worker2.mtl"/>
    <model file="media_soviet/workers2/proffesor1.nmf"
           skin="media_soviet/workers2/proffesor1.mtl"/>
  </list>
  <list name="onlookers" alias="guest">
    <model id="workerin1"/>
    <model id="workerin2"/>
  </list>
</citizenModels>
<citizens>
  <citizen id="andrei" model="male" x="-2" yaw="90"/>
  <citizen id="boris" model="male" x="2" yaw="-90" seed="7"/>
  <citizen id="vera" model="guest" z="4" yaw="180"/>
</citizens>
```

- List names and aliases ignore case. An exact match wins. Otherwise the
  viewer tries the name with an **s** appended, so `male` finds `males`.
  Use `alias` for irregular names. If neither matches, the name refers to
  an installed catalogue model.
- Every entry is equally likely. List picks are based on the citizen ID,
  so reordering citizens, seeking or rendering another take keeps the same
  cast. Use `seed` (0–10,000,000) to choose a different draw or reproduce
  a draw on another citizen. Changing the list contents or order can change picks.
- Use `id` from `WorldOverhaul/vfx/core/citizens/citizens.json` or a `file`
  pointing to a skinned NMF. A catalogue ID can pick an available MTL for
  that model. A file needs a `skin`. Use an MTL for a complete material, or
  a diffuse DDS for all submaterials with the game's neutral specular and bump.
  Repeat a model on separate rows with different skins for outfit choices.
- To cast one exact person, set `model="worker1"` or
  `model="people/actor.nmf" skin="people/actor.mtl"` directly on a citizen.
  The citizen's `skin`, `scale`, `walk` and `idle` override the selected entry.
  `scale` accepts 0.001–100 and requires a model. Native workers use 0.1.
  A custom mesh outside the catalogue needs compatible NAF files for
  the poses it uses. You can set `walk` and `idle`
  on the list entry or specify the sequence below.

### Play a clip or an ordered sequence

Use `animation="idle"`, `animation="walk"` or a compatible NAF path for one
clip. For several clips, omit that attribute and put them in playback order
inside the citizen. These example paths assume a `dance` folder beside the XML.

```xml
<citizens>
  <citizen id="solo" model="worker1" yaw="180"
           animation="dance/worker1_75_01.naf" loop="true"/>
  <citizen id="partner" model="worker1" x="2" yaw="160" loop="false">
    <animation file="idle" startFrame="30" speed="1.25"/>
    <animation file="dance/worker1_150_03.naf" repeat="2"/>
    <animation file="dance/worker1_150_04.naf"/>
  </citizen>
</citizens>
```

- `loop="true"` is the default and restarts the entire sequence.
  `loop="false"` holds the final pose after the last clip.
  A sequence may contain up to 64 entries. Clips switch directly without blending.
- Each animation takes optional `repeat` (1–10,000 plays), `speed` (0.01–100
  times the file's frame rate) and zero-based `startFrame` (the first sample
  on each play). The model's `walk` and `idle` work as clip names here too.
  As in the game's worker clock, the last sample closes the loop. A 193-sample
  dance at 30 fps runs for 192 intervals, or 6.4 seconds.
- An explicit animation controls the pose throughout the scene. Movement
  still follows the separate `toX`, `toZ`, `speedKmh` and citizen-level
  `repeat` settings. Leave out the destination to animate in place.
  Every chosen clip must fit the selected skeleton.

The [dance example](../NativeViewer/tests/citizen_dance_scene.xml) uses the
five Worker 1 clips from the workspace's `Assets/Animations/native_workers/dance_clips/worker1`
folder. Open it from its original location or update the relative paths.
Both examples open as editable drafts in the Scene Editor. Press **F5**
for 3D playback. Citizen lists and choreography are authored in XML.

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
  At distance the engine replaces nearby models with seasonal tree images.
  Their final fade follows the selected game's `GRAPHIC_DRAWDISTANCE` in
  metres, read at viewer startup. Film captures use the same setting as
  the interactive preview. There is no separate scene or camera override.
- A `grove` scatters `count` trees of one type. Combine groves for a mixed
  forest. The viewer supports up to 50,000 trees in total, including
  individual trees, groves and roadside trees. Each scene XML file can
  be up to 16 MiB. Individual trees do not use any of the 512 slots
  for other scene items. If there is too little clear ground, enlarge the
  grove or lower its count.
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

## Aim lights on a building

**To use a building's saved lamps**, place the building once using
`renderConfig`. NativeViewer looks for `building.ini` in the same folder and
loads its `$WORLDLIGHT.LAMP` … `$WORLDLIGHT.LAMP_ADD` blocks. You can omit
`<lights>` entirely. Copying those lamps into XML would light the building twice.
The [Building Editor](building-editor.md#aim-a-beam) previews unsaved edits
privately. Save the building and point the scene at the saved copy to share
those changes with another agent.

**To add lights for a shot**, put them in `<lights>`. This complete scene
adds an upward-facing floodlight and a sweeping spotlight. Move or turn
`shop` to carry the floodlight with it. The spotlight stays on the ground.

```xml
<scene version="1">
  <world size="100" season="grow" timeOfDay="22:00"/>
  <buildings>
    <building id="shop" era="late" x="0" z="0" yaw="0"
              renderConfig="media_soviet/cwc/buildings/kiosk_food_noheating/renderconfig.ini"/>
  </buildings>
  <lights>
    <light id="wash" fixture="flood_facade_wide" era="late" hostId="shop"
           x="0" y="0" z="-7" tilt="-12" horizontalAngle="70" verticalAngle="30"
           strength="150" color="255 205 145" mode="night" group="SHOP"/>
    <light id="sweep_head" fixture="spot_yard_searchlight" era="late"
           x="8" z="-6" swivel="305" tilt="4" rotate="5" coneAngle="12"
           strength="250" color="155 202 255" mode="night"/>
  </lights>
  <cameras start="front">
    <camera id="front">
      <key time="0" x="-13" y="17" z="-20" lookX="0" lookY="11.5" lookZ="-2" fov="48"/>
    </camera>
  </cameras>
</scene>
```

The building's `era` selects its saved fixtures. `renderConfig` chooses the
building model. Each XML light has its own `era`, even with `hostId`. Choose
`old`, `mid`, `late` or `default`. If the requested fixture variant is
unavailable, the viewer tries `default`. A saved building fixture lights
only its first emitter. An XML light uses every emitter, including when
attached to a host.

### Match the editor controls to XML

| What to change | In a saved `building.ini` lamp block | On an XML `<light>` |
|---|---|---|
| Model and position | `$FIXTURE flood_facade_wide` and `$POSITION 0 0 -7` | `fixture="flood_facade_wide" hostId="shop" x="0" y="0" z="-7"` |
| Mount orientation | `$ROTATION 90 0 0` | `yaw="90" pitch="0" roll="0"` |
| Head **Rotation** and **Tilt** | `$TURN 305 4` | `swivel="305" tilt="4"` in degrees on a swivelling head |
| **Rotation speed** | `$ROTATE -10` | `rotate="-10"` in RPM. Omit it for a stationary head. |
| Beam opening | `$ANGLE 12` for a spot or `$ANGLE 70 30` for a flood | `coneAngle="12"` or `horizontalAngle="70" verticalAngle="30"` |
| Output | `$STRENGTH 150` and `$COLOR 255 205 145` | `strength="150" color="255 205 145"`. Strength is absolute even when the editor displays a percentage. |
| Schedule and group | `$MODE NIGHT` and `$GROUP SHOP` | `mode="night" group="SHOP"`. Give each light its own aim. Group names allow [live group changes](native-viewer.md#live-lighting-commands). |
| Extended reach and shadowing | `$FARLIGHT` and `$NO_SHADOWS` | `farLight="true" noShadows="true"`. Either flag can be used alone. Terrain still blocks light. |
| Blink timing | `$BLINK 2 0.5 0.5` | `blinkEvery="2" blinkLitFor="0.5" blinkStart="0.5"`. All three are seconds. |
| Bare bulb | `$FIXTURE NONE` | `fixture="NONE" strength="20" glowRadius="0.1"`. Leave out aiming, beam angles, rotation speed and far light. |

For the blink example, the lamp turns on half a second into a two-second
cycle and stays on for half a second. The equivalent phase advance is
`blinkPhase="0.75"` (75% in the Scene Editor). Use it **instead of**
`blinkStart`. With a nonzero delay, phase is `1 − delay / period`.
When using the [viewer protocol](native-viewer.md#fixture-lighting) the same
flash uses `blinkPeriod=2`, `blinkOn=0.25` and `blinkPhase=0.75`.

### Find the permitted angles

Look up the fixture ID in the selected game's
`WorldOverhaul/vfx/worldlight/content/lightfixtures/lightfixtures.json`.
In `fixtures[].era.<era>.parts[].motion`, read `axis`, `minAngle` and
`maxAngle`. Use the emitter's `maxConeAngle` or its `maxHorizontalAngle`
and `maxVerticalAngle` for beam width and height.

| `mountType` | Aim the head |
|---|---|
| `fixed` | Use the mount angles only. |
| `pan` | Set `tilt` for the pitch joint. Omit `swivel` or use zero. A nonzero swivel resets both head angles on this mount. |
| `pan_rotate` | Set `swivel` for yaw and `tilt` for pitch. Add `rotate` for a continuous sweep. |

Positive tilt points down. The current `flood_facade_wide` allows −90°
to +90° in all four variants. To turn this floodlight sideways, use `yaw`
on its base. A swivel joint with 360° travel wraps around. Other joints stop
at their catalogue limits. After changing the installed catalogue or saving
a building, [reload the scene](#refresh-the-open-scene-from-disk) to refresh
an open 3D preview. The Building Editor refreshes its own panel separately.

## Place and time lights

Open [Night plaza](../NativeViewer/tests/night_plaza_scene.xml) in the Scene
Editor. It opens as an untitled draft. Press **F5** to see a rotating searchlight
and a string of bulbs above the paving. Click a coloured dot on the map to edit
that light. A dashed ring marks a blinking light. If several share a position,
pick the one you want from the menu.

- **Light** sets the fixture, era, RGB colour, strength, group and mode.
  The readout shows the effective strength limit and reach for this installation.
  A bare bulb offers glow radius. Modelled fixtures offer **Far light** and
  **No shadows**. The latter still respects terrain.
- **Placement & aim** sets height, orientation, head swivel, tilt and beam angles.
  A head that turns all the way around also accepts signed rotations per minute.
  Roll the wheel over the map to turn the next placement. **Ctrl + wheel** zooms.
- **Blink & wire** sets the cycle length in seconds, how long the light is on
  and the timing offset. Zero cycle length keeps it steady. Leave **Lit for**
  empty for half a cycle. **Start** delays a flash in seconds. **Phase** advances
  it as a percentage of one cycle. Editing either updates the other.
  For alternating lights, use the same speed and choose **Pair A** on one and
  **Pair B** on the other. The presets select 0% and 50% with equal on and off times.
- **Row** places evenly spaced lights between two clicks. With **Cable**
  checked they share a new wire unless you supply a wire number. Ctrl+Z
  undoes the row. **Attach to object** uses the nearest tree, building origin,
  road, path or rail within 15 screen pixels. Drag with attachment off to detach.
  Move attached lights before splitting a road or removing their host.

Put a single `lights` section inside `scene`, alongside `world`. For example,
these bulbs take turns every 0.8 seconds and the spotlight turns once in 12 seconds.

```xml
<lights>
  <light id="a" fixture="NONE" x="-2" y="3" z="6" mode="always"
         color="255 90 60" strength="20" wire="1" blinkEvery="1.6" blinkPhase="0"/>
  <light id="b" fixture="NONE" x="2" y="3" z="6" mode="always"
         color="69 210 255" strength="20" wire="1" blinkEvery="1.6" blinkPhase="0.5"/>
  <light id="sweep" fixture="spot_yard_searchlight" mode="night" group="YARD"
         tilt="6" coneAngle="19" rotate="5" strength="130" color="168 218 255"/>
</lights>
```

| XML attributes | Meaning |
|---|---|
| `id`, `fixture`, `era` | Give each placement a unique ID. Use `NONE` or an ID from `WorldOverhaul/vfx/worldlight/content/lightfixtures/lightfixtures.json`. Era is `default`, `old`, `mid` or `late`. A multi-head model uses all its emitters. |
| `x`, `y`, `z`, `yaw`, `pitch`, `roll` | Position in metres and orientation in degrees. Y is height above the terrain. Attached lights use local coordinates and angles. |
| `hostId`, `hostStation` | Use a building, tree, grove member such as `pines:3`, or network segment ID. Station is metres from a segment's start and defaults to its midpoint. |
| `parentFixture`, `parentPart` | To follow a fixture instead, name an earlier light and optionally a node on its model. It inherits the parent's host. The overhead map approximates moving nodes and grove members at their parent or grove centre. NativeViewer resolves their 3D positions. |
| `mode`, `group` | `night` by default, `always` or `off`. Group names use 1–63 ASCII letters, digits or underscores and are stored in uppercase. |
| `color`, `strength`, `farLight`, `noShadows` | Space-separated sRGB bytes. Maximum strength is 50 for bare bulbs, 12,000 for fixtures and 300,000 for far lights. The installed `config/worldlight/settings.ini` and era can reduce fixture limits. The two flags use `true` or `false`. |
| `swivel`, `tilt`, `rotate` | Head angles in degrees. Rotation speed is −120 to 120 RPM on `pan_rotate` fixtures, with zero for still. [Check the joints for the chosen era](#find-the-permitted-angles). |
| `coneAngle` or `horizontalAngle` and `verticalAngle` | Full beam angles in degrees, within the selected spot or floodlight's limits. |
| `blinkEvery`, `blinkLitFor` | Cycle of 0.05–3,600 seconds and optional positive on-time up to one cycle. Omit blink attributes for steady light. |
| `blinkPhase` or `blinkStart` | Specify one. XML phase is a fraction from 0 to less than 1. Start is a delay from 0 to less than one cycle in seconds. Both default to zero. |
| `glowRadius`, `wire`, `wireThickness`, `wireColor` | Bare bulb glow radius is 0–0.5 m. Matching positive wire numbers connect lights in XML order. Thickness is 0.002–0.1 m and defaults to 0.01 m. Colour uses three sRGB bytes. |

Scene lights supplement saved building lamps. An explicit `lights` array
in a `--world-lights` file replaces the authored lights. A fixture-only
file can accompany XML lights. There is room for 4,096 emitted lamps and
4,096 fixture model nodes, separate from the 512 general scene items.
Multi-head XML fixtures count once per head against the lamp limit.
Each building can supply up to 256 lamps, including at most 64 modelled
fixtures. Only the first 16 far lamps get extended reach, up to 1 km.
Additional far lamps use ordinary limits.

If a lamp is missing, check `timeOfDay` and `mode` first. In a script that
controls NativeViewer directly, send `getState` and inspect `worldLights`.
`buildingFixtures` counts fixtures loaded from building definitions.
`skippedFixtures` and `missingBindings` help identify missing assets,
exceeded limits and unresolved attachments. Check `requested`, `published`,
`publishedBulbs` and [`rejectedShaders`](native-viewer.md#fixture-lighting)
before adjusting strength. The MCP reload reply reports the refresh only.

## Pave a plaza

Pick a thumbnail from the installed Infrastructure surfaces. **Area** places
a square on click or a rectangle when you drag opposite corners. The wheel
turns it in 15° steps. **Line** joins the ends of a drag with a rounded strip.
**Brush** paints a continuous stroke or stamps a circle. **Alt + wheel** adjusts
width and **Ctrl + wheel** zooms. **Paint** changes the material and tile size
without changing the outline. Use **Erase** or **Ctrl+Z** to remove paving.

```xml
<plazas>
  <plaza id="square" surface="15" x="0" z="0" width="32" length="20" yaw="15" tileSize="3.5"/>
  <plaza id="approach" surface="18" width="4">
    <point x="0" z="-8"/>
    <point x="0" z="-15"/>
    <point x="6" z="-21"/>
  </plaza>
</plazas>
```

Use the numeric `id` from `WorldOverhaul/vfx/infrastructure/content/surfaces/surfaces.json`.
Rectangles use centre coordinates, length and width. A stroke uses width
and one or more points. A single point makes a circle. Dimensions are 0.25–1,000 m,
tile size is 0.5–20 m and defaults to 3.5 m. Paving follows the terrain and
is cut back at roads. Later strokes cover earlier ones. Plazas are decorative.
Use a footpath for a route. The scene accepts 4,096 plazas and 32,768 brush
points in total, subject to the shared geometry limit.

## Lay out the network

Put these items in one `infrastructure` section. Positions are in metres,
with `yaw` in degrees from +Z towards +X. Position and yaw default to zero.

| Item | How to place it |
| --- | --- |
| `road`, `railway` | Use `definition` for the road, ground rail or raised guideway INI. Each segment has its own `era` and `length` (1–1,000 m, default 100). Position it by midpoint and heading or use `after`. Add `curve` or `radius` for a bend. |
| `footpath` | Use a ground footpath INI and the same placement attributes as a road. Chain with `after` to another path. Paths are scenery. Citizen walks are authored separately. |
| `junction` | Set `type="T"` or `type="X"` and give one road definition for all arms. Length is the full through span, at least 40 m. Each arm ends half that length from the centre. The T's side arm points towards local −X. |
| `crossing` | Reference a `road` and ground `railway` by ID. The viewer fits the pavement to the running rails and positions the barriers outside the tracks. Use `set` for a crossing catalogue ID or omit it for the installed selection. `closed="true"` lowers the barriers, flashes the lamps and stops road traffic. |
| `signal` | Reference a `railway` ID. Set `station` in metres from the midpoint along the track, negative towards the start. Use `aspect="red"` (default) or `green`. Set `reverse="true"` for traffic running towards the start. |

Roads, junction arms and footpaths draw the selected definition's
`$LIGHTS`, `$TREE` and `$MESH` rows by default. Rows follow bends. A
junction opening or level crossing skips obstructing pieces without
moving the remaining ones. Streetlights use the road editor's night glow
and pool of light. For a night shot try `<world timeOfDay="22:00"/>`.

Set `roadsideObjects="false"` on one `road`, `junction` or `footpath` to
hide its repeated objects, including lamp effects. Traffic signals and
routes remain in place. A junction's setting covers all its arms.

In hand-written XML, omitting `trafficLights` leaves a junction unsignalled.
With `trafficLights="true"`, set
`green="main"` for the through approaches, `side` for the side approaches,
or `none` for all red. Signals and barriers keep the authored state until
the scene is reloaded. Trains do not operate the barriers automatically.

Put buildings in `buildings`. Each `building` takes `renderConfig`, `x`,
`z`, `yaw` and optional height `y` relative to the ground. The viewer uses
the principal `MODEL` with its first `MATERIAL` skin and skips LOD alternatives.

At dusk the current weather brings up the windows from that skin's
`MATERIALEMISSIVE`. If the file names a separate `MODELEMISSIVE`, the
viewer draws it over the building. Otherwise it uses the main model with
the night material. Missing night assets leave the daytime model in place.
The preview assumes power and occupancy. Change `timeOfDay` or send
`setTime` to see the transition without editing any building assets.

`LIGHT` and `LIGHT_RGB` points in `renderconfig.ini` give visible glows at
the building's local coordinates. For illumination of nearby surfaces the
viewer also reads `$WORLDLIGHT.LAMP` blocks from a sibling `building.ini`.
See [Aim lights on a building](#aim-lights-on-a-building) for `era`, host
coordinates and the matching XML settings.
The 16,384 lamp effects available per scene include these native point
glows and the road and footpath glows and ground pools.

## Join straight sections and bends

These two roads form an S. The second starts where the first ends and
continues in the same direction before bending the other way.

```xml
<road id="road_in" definition="WorldOverhaul/config/infrastructure/roads/native/road_asphalt/road_asphalt.ini"
      x="-20" z="0" yaw="0" length="140" curve="65"/>
<road id="road_out" definition="WorldOverhaul/config/infrastructure/roads/native/road_asphalt/road_asphalt.ini"
      after="road_in" length="140" curve="-65"/>
```

The same attributes work on `railway` and `footpath`. For example, this
brick path has lamps along its curve.

```xml
<footpath id="walk" length="120" curve="-50"
          definition="WorldOverhaul/config/infrastructure/footpaths/native/pedestrianway_brick_lamps/pedestrianway_brick_lamps.ini"/>
```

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
  Junction arms must be straight. A level crossing can use bends on either
  or both lines. Their centrelines must meet once inside both segments at
  an acute angle of at least 45°, measured between the local tangents.
  Leave enough length for the full road width and the approaches. For
  multiple tracks, add a crossing per road and track pair. Nearby parallel
  lines share posts when the catalogue selection and barrier state match.
  Each pair fits the pavement to its own rails. In `getState`,
  `scene.crossings` counts physical crossings and `scene.crossingPairs`
  counts the XML pairs. A closed crossing stops traffic before the first
  track in each direction.

## Raise a monorail or maglev

[The guideway example](../NativeViewer/tests/guideway_scene.xml) runs the ALWEG,
P30 and Transrapid with their script trainsets alongside freight and a truck.
Try the `overpass`, `monorail` and `maglev` cameras around 12.5 seconds.
From the launcher repo, record the pass with sound using

```powershell
python .\NativeViewer\render_film.py --game-root D:\projects\_WODEV\gameDev `
  --scene .\NativeViewer\tests\guideway_scene.xml --camera overpass `
  --start 9 --seconds 6 --fps 30 --width 1280 --height 720 --output .\guideways.mp4
```

In `infrastructure`, use the installed bridge INIs with ordinary `railway` elements.

```xml
<railway id="mono" height="10" endHeight="21.75" x="-3" length="160"
         definition="WorldOverhaul/config/infrastructure/rail_bridges/custom/rail_bridge_monorail/rail_bridge_monorail.ini">
  <pillar station="-60"/>
  <pillar station="60"/>
</railway>
<railway id="exit" after="mono" length="140" curve="12"
         definition="WorldOverhaul/config/infrastructure/rail_bridges/custom/rail_bridge_monorail/rail_bridge_monorail.ini">
  <pillar station="20"/>
</railway>
<railway id="express" height="15" x="-29" length="600" radius="-760"
         definition="WorldOverhaul/config/infrastructure/rail_bridges/custom/rail_bridge_maglev_basic/rail_bridge_maglev_basic.ini"/>
```

- `height` sets the starting beam top in metres above terrain at the first
  segment's midpoint. `endHeight` sets the other end against the same datum.
  Omit it for a level beam. Each `after` inherits the previous end height.
  Omit both on ground track. Both installed guideways accept 10–35 m.
- The maximum grade comes from the rail class, currently 12% for monorail
  and 4% for maglev. Divide the absolute rise by the centreline length.
  A monorail climb from 10 to 21.75 m needs at least 97.92 m of track.
  On parallel bends the shorter track needs to fit the grade too.
- Scripted trains follow the rail class's model origin. In `traffic[].position.y`
  the 10 m terrain datum is already included. The P30 at a 10 m beam height
  reads 18.66 m, and the Transrapid at a 15 m beam height reads 24.44 m.
  Aim cameras by vehicle ID as usual. Set `from="mono" to="exit"` to run
  over both sections.
- Monorail spans have no automatic supports. Each `pillar` places a single
  power tower from `media_soviet/workshop_wip/9000000045/mr_power_single_10`.
  The viewer scales its height to put the seat 1.75 m below the beam top.
  At `height="11.75"` the tower is at its original scale.
- Maglev uses the bridge planner's supports by default. Supply `pillar`
  children to replace that entire segment's automatic layout, or
  `pillars="none"` for a clear span. Stations run from −length/2 to +length/2
  along the arc. Zero is the midpoint. Use up to 256 distinct stations per
  segment. Supports follow the tangent and extend down to the ground.
- For an overpass, overlap lines in plan view and omit `crossing`. That element
  is for a road and ground rail meeting at grade. Traffic respects the height
  difference. The viewer leaves building, vehicle and pillar clearance to the
  scene author. It does not enforce building connectors or construction span limits.
  The scene allows 16,384 railway sleepers, 16,384 monorail and maglev
  deck slices combined, and 4,096 other placed models including buildings,
  pillars, masts, signals and lamps. The surface limit is 3 million indices.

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

`speedKmh` accepts 1–600 and defaults to 35. Set `offset` in metres
from the route start to the **rear** of the vehicle. The XML accepts
0–50,000 m and the vehicle must fit on its route. Stagger vehicles that
share a starting lane.
The viewer rejects initial overlaps. Drivers brake for queues and fixed
controls, account for vehicle length and reserve intersecting paths. Turn
indicators use script mounts or derive them from front and rear lights.

This is a preview simulation. It samples up to ten minutes at 10 Hz with
interpolation between steps, then holds the last vehicle poses. It handles
up to 24 vehicles and 1,024 citizens. Each citizen plays its own automatic
walk and idle poses or an authored sequence. Citizens have no sound or particle emitters.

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
- `volume` runs from 0 to 1 and defaults to 0.15. Hidden XML previews mute
  the speakers and preserve the authored volume for film export. Set it
  above zero to hear the vehicle in the film. Live sound plays in real time.
- `particles="false"` skips the vehicle's emitters. `animation="false"`
  skips the movement clip. Neither setting stops wheels or bogies from
  following the route.
- With particles on, the vehicle's `script.ini` supplies both stock exhaust
  and [Workshop movement effects](native-viewer-playback.md#workshop-vehicle-exhaust).
  Check the **actual** speed in `traffic[].speedKmh` at the shot time. For a jet
  trail, allow room to accelerate and aim the camera at the rear outlet.
  At 30 km/h an effect lasting 106 ms covers only 0.88 m. At 180 km/h
  the same trail covers 5.3 m.

## Assemble trains

The [two-train example](../NativeViewer/tests/two_trains.xml) sends a freight
train and a passenger train along parallel tracks in opposite directions.
Each train has its own entry in `vehicles`. They share one clock.

```xml
<vehicle id="freight" from="west" script="media_soviet/trains/russian_loco_060da/script.ini"
         speedKmh="78" acceleration="1.2" braking="1.1" offset="68" gap="0.05" volume="0.85">
  <wagon script="media_soviet/trains/russian_vagon_box066/script.ini" count="3"/>
  <wagon script="media_soviet/trains/russian_vagon_gravel/script.ini" count="2"/>
</vehicle>
```

Wagons appear in the order written. `count` defaults to 1. Adding any wagons
replaces the locomotive script's built-in trainset. Omit them to keep the
script's own formation and reversed members. Use up to 31 trailing wagons
per train and allow enough track for every car. `gap` adds 0–25 metres
between cars. Each complete train occupies one of 24 vehicle slots.

`acceleration` and `braking` are positive rates in m/s². Zero or omitted
rates use 0.6 and 0.9 for trains, 2 and 3 for road vehicles. Use `speedKmh`
for the target speed. The solver limits speed to leave stopping room.

### Load freight wagons

Open the [loaded train example](../NativeViewer/tests/loaded_train.xml) in the scene editor and click **Trains…**. The first two wagons carry gravel, the next two carry half loads of coal and the last travels empty. Press **F5** on the map to see the train move.

1. Select a train or click **+ Add train**. Choose a locomotive and start track. Pick **Start track only** for a single stretch, or choose an end track for a longer connected route. Rear offset is in metres from the start. Give each train room for its whole length.
2. Set **Default cargo** and **Fill %** for the train. Leave the wagon list empty to keep the locomotive’s built-in formation. Adding custom wagons replaces that formation.
3. Use **+ Add wagons**, select a model and set **Count**. **List cargo wagons only** filters the model choices to scripts with resource slots. Use **Train default**, choose a specific resource or select **Empty** for that row. **Split 1** separates the last wagon in a group so you can load it differently. Move rows with the arrows.
4. **Apply** updates the scene in one undo step. **Cancel** discards your edits. Save the scene to keep the changes.

The editor uses percentages. XML uses fractions from 0 to 1.

```xml
<vehicle id="freight" from="line" script="media_soviet/trains/russian_loco_060da/script.ini" cargo="gravel">
  <wagon script="media_soviet/trains/russian_vagon_gravel/script.ini" count="2"/>
  <wagon script="media_soviet/trains/russian_vagon_gravel/script.ini" cargo="coal" fill="0.5" count="2"/>
  <wagon script="media_soviet/trains/russian_vagon_gravel/script.ini" fill="0"/>
</vehicle>
```

Omitting both attributes inherits the train load. A wagon with only `fill` changes the amount of the inherited resource. Naming a resource without a fill means full, even if the train default is partial. Use `fill="0"` for an empty wagon. Without cargo anywhere, the train runs empty. Scene road vehicles also accept `cargo` and `fill`.

The viewer reads resource models from `media_soviet/resources` and uses the wagon script’s visualization positions and scales. The default load skips vehicles without suitable slots. An explicit wagon load needs a drawable slot and must satisfy any `$RESOURCE_ALLOW_ONLY` list. The preview does not simulate full transport rules or load other vehicles onto flatbeds.

## Direct the camera

For a free opening view, set `start` to a camera with a single fixed key
and no vehicle target. It takes priority over `active` on load, then lets
you move freely. Scripted shots remain selectable with `setSceneCamera`.

```xml
<cameras start="entrance">
  <camera id="entrance">
    <key time="0" x="108" y="38" z="-36" lookX="0" lookY="23" lookZ="-12" fov="51"/>
  </camera>
</cameras>
```

Place `cameras` alongside `world`. The first camera runs by default, or
set `active` to a camera ID. Each camera accepts up to 4,096 keys.
Times are seconds from the start of playback, from 0 to 86,400.
The first key needs X, Y and Z. Later keys inherit omitted coordinates,
aim and vertical field of view. Keys must have increasing times.

```xml
<cameras active="pass">
  <camera id="pass" target="freight">
    <key time="0" x="-29" y="13.8" z="-36" lead="-7" height="2" fov="18" ease="smooth"/>
    <key time="8" x="-39" y="21" z="-18" fov="42"/>
  </camera>
  <camera id="chase" target="freight" follow="true">
    <key time="0" x="19" y="6" z="28" height="2" fov="30"/>
  </camera>
  <camera id="fixed">
    <key time="0" x="42" y="27" z="48" lookX="0" lookY="12" lookZ="0"/>
  </camera>
</cameras>
```

- A camera with `target` aims at the named vehicle every frame. Aim offsets
  in metres are `lead` forward, `side` to the right and `height` up from the
  vehicle origin. Defaults are 0, 0 and 2. Negative lead aims down the train.
- With `follow="true"`, the eye also travels with the vehicle. X, Y and Z
  then mean right, up and forward relative to its heading. Otherwise they
  specify a world position. In this world the ground is at Y = 10.
- Without a target give a world point in `lookX`, `lookY` and `lookZ`.
  Animate that point to pan across a scene.
- `fov` is the vertical angle from 1.89844° to 120°, default 45°. Use
  `fov="1.89844"` for **25×** magnification relative to the 45° lens.
  Each key sets the transition to the next key. `ease="linear"`
  is the default, `smooth` eases in and out, and `hold` cuts on the next key.
  The first and last key values persist outside the keyed interval.

### Audio zoom

Audio zoom starts **on** in the viewer, in recordings and in film exports.
In the standalone free camera, hold **Ctrl** and roll the wheel to change
the field of view from a fixed position. The wheel alone moves the camera.
Scripted shots use their own `fov` keys.

At 45° or wider the mix uses the real distance to each vehicle. Below 45°
the lens brings sounds close to the centre of the shot nearer and raises
their level. The extra gain reaches +6 dB at 5× and +12 dB at 25×.
At full zoom a source 160 m straight ahead sounds 6.4 m away before the
extra gain. The total change depends on the vehicle's distance curve.

The effect fades towards the sides. Sources behind the camera keep their
normal level. Turning the lens preserves stereo direction and the pitch
change from actual movement. Live preview caps each voice at its normal
maximum. The recording mixer limits peaks across both channels together.

Press **F8** to toggle audio zoom for the current viewer. The title bar
shows its state. Scripts can send
`{"id":9,"command":"setAudioZoom","enabled":false}` and check
`getState.audioZoom`. Use `--no-audio-zoom` with `render_film.py` for
physical distance throughout a film.

## Record a live preview

1. Open **Preview in 3D** with F5 or open a scene in the standalone viewer.
2. With the 3D window focused, press **F9** and choose a new `.mp4` file.
   The title bar shows **REC** and the elapsed video time.
3. Move the camera as usual. Press **F9** again to stop and save.
   Closing the viewer normally also finishes the recording.

The MP4 contains the rendered view at the current resolution, H.264 at
30 FPS and stereo AAC at 48 kHz. The viewer mixes the scene's vehicle
sounds relative to the camera. Scenes without audible vehicles record
silence. The microphone, desktop sound, pointer and window controls stay
out of the recording. Windows Media Foundation supplies the encoders.
Windows N needs the Media Feature Pack.

Recording starts at the current scene time, rounded to the closest 30 FPS
frame. Each picture advances the scene by one tick and gets 1,600 stereo
sample pairs. If encoding takes too long, the preview slows down so the
movie keeps every tick. Stopping restores the previous clock rate and
play or pause state. Stop recording before refreshing or resizing the view.

Scripts can record visible or hidden scenes. Use an absolute path that
doesn't exist. This example records exactly ten seconds.

```jsonl
{"id":10,"command":"startRecording","file":"D:/scenes/pass.mp4","frames":300}
{"id":11,"command":"ping"}
```

Poll `ping` until `recording.active` is false and check `recording.error`
is empty. The result includes `file`, `fps`, `frames` and `samples`.
Omit `frames` for an open-ended take and send
`{"id":12,"command":"stopRecording"}` to finish it. You can still change
camera and vehicle sound during a take. The separate film helper below
supports other frame rates and a separate WAV track.

## Render a film

From the launcher repo on Windows, use Python 3 and FFmpeg on PATH.
The [film helper](../NativeViewer/render_film.py) runs the installed
NativeViewer offline, waits for each frame and encodes H.264 with stereo AAC.
Choose fresh output names. This take starts just before the trains meet.

```powershell
python .\NativeViewer\render_film.py --game-root D:\projects\_WODEV\gameDev `
  --scene .\NativeViewer\tests\two_trains.xml --camera pass `
  --start 8.5 --seconds 9 --fps 30 --width 1920 --height 1080 `
  --output "$env:TEMP\two-trains.mp4" --gain-db 12 --wav "$env:TEMP\two-trains.wav"
```

- Try `--camera chase` or `--camera wide` with a different output filename.
  Omit `--camera` to use the scene's default view. Use even dimensions.
  The start and duration round to the nearest frame. The helper takes
  four discarded exposures on the first frame before writing the film.
- The optional `--wav` keeps a separate stereo PCM mix at 48 kHz. The
  optional `--gain-db` adjusts only the MP4 track, default 0. Use
  `--silent` to skip audio entirely.
- Each moving vehicle contributes one selected sound event. The offline
  mixer uses the installed WAV samples, profile pitch and gain, bank curves,
  camera position, stereo panning and relative motion. Filtering and Doppler
  approximate live C3D playback. Sample selection is repeatable per vehicle
  and event. Sample phase starts at the beginning of each exported take.
  Native particle variations can differ between passes.
- For Workshop sounds such as `9000000046/cd71_transrapid_hum`, the viewer
  reads the event banks declared by `$ADD_CUSTOM_SOUNDS3D` in that local
  pack's `workshopconfig.ini`. Keep the bank and WAV files inside the pack.

## Refresh the open scene from disk

The [Scene Editor MCP server](../NativeViewer/scene_editor_mcp.py) exposes one
tool, **`reload_scene`**. It rereads the current XML and its heightmap. Use
`{}` for a single editor. To target a particular window, send the Python
editor's process ID as a number.

```json
{"editor_pid": 12345}
```

A successful refresh of both windows gives a reply like this one.

```json
{"ok": true, "file": "D:\\scenes\\night.xml", "editorPid": 12345, "previewRefreshed": true}
```

| Reply | What to do |
|---|---|
| `ok: true`, `previewRefreshed: true` | Both windows reloaded. The map keeps its centre and zoom within the new bounds. The preview keeps its camera and field of view. Playback returns to frame zero in the previous playing or paused state. |
| `ok: true`, `previewRefreshed: false` | Only the map reloaded. Press **F5** to open 3D and check assets and rendering. Map loading alone can miss errors caught by NativeViewer. |
| `ok: false` with `editorPids` | Match the intended map editor to a listed PID and retry with `editor_pid`. |
| No active editor | Open the file in the [Scene Editor](#edit-xml-and-refresh-via-mcp). An editor launched before the MCP update needs a restart. A standalone viewer has no editor bridge. |
| Unsaved edits, new scene or busy editor | Resolve the draft with its owner before changing the file. Finish the current placement, dialog or preview. Save a new scene before reloading. An untouched built-in example can reload its source XML. |
| XML or preview error | Read `error` and correct the saved file. A failed preview restores the prior map if nobody edited the replacement. The files on disk stay as written. |

A successful reload starts a fresh undo history. After an external save,
use **`reload_scene`** first. Then press **F5** if you want to jump to a
changed opening camera. The tool takes no file path and cannot open another
scene, change a camera or capture a frame. For these tasks see
[viewer commands](#drive-a-scene-from-an-editor) and [single shots](native-viewer-stills.md).

### Find the server or use the command line

The local `_WODEV` workspace registers `scene_editor` in `.codex/config.toml`
and `.mcp.json`. From that workspace, `codex mcp get scene_editor --json`
shows the configured interpreter and script. If the tool is missing in an
already open chat, use the fallback below or start a new project session.

For another checkout, merge this entry into the client's `mcpServers`
map. Point it at a Python interpreter with the `mcp` package and the actual
script location. Allow 135 seconds for a tool call. The bridge waits up to
120 seconds for the editor and its preview.

```json
{
  "mcpServers": {
    "scene_editor": {
      "type": "stdio",
      "command": "C:/Python314/python.exe",
      "args": ["-B", "D:/projects/_WODEV/sourceCode/launcher/NativeViewer/scene_editor_mcp.py"]
    }
  }
}
```

For a one-off refresh from the launcher checkout, this command works
without an MCP client or the Python `mcp` package. Add `--pid 12345` to
choose an editor. The command prints the same JSON result.

```powershell
python -B NativeViewer/scene_editor_mcp.py --reload
```

## Drive a scene from an editor

For direct control, start a separate NativeViewer with `--stdio` and wait
for its `ready` event. The following examples use
[protocol 1](../NativeViewer/README.md#embedding-and-commands-protocol-1).
Send one UTF-8 JSON object per line to that process and match each response
by its numeric `id`. These commands are separate from the `scene_editor`
MCP tool. Loading a scene starts playback paused.

**To refresh an edited landscape**, save the scene first. Level writes its
result into the heightmap PNG. The tree brush adds individual `<tree>`
entries to the XML and the eraser removes them. There are no brush commands
to replay. Keep the XML and PNG together and reload the XML by absolute
path. For example, after editing a copy of the valley scene, substitute
your saved path here.

```jsonl
{"id":20,"command":"loadScene","file":"D:/scenes/valley-edited.xml","preserveView":true}
{"id":21,"command":"getState"}
```

Check `ok` on the reply to `loadScene`. Its `scene` object gives the tree
count and heightmap path. Use `getState` for the individual `roadTrees`
positions. Read replies continuously, as a forest can produce a large reply.

| Input | Limit and behaviour |
| --- | --- |
| XML file passed to `loadScene` | Up to 16 MiB. The forest holds 50,000 trees including groves, individual trees and roadside trees. |
| One incoming `--stdio` command | Up to 4 MiB of UTF-8 data. For a large forest, pass the XML path instead of sending a tree array. |
| `replaceTrees` | Replaces the separate tree list and keeps the loaded road and scene trees. Both lists share the forest limit. |
| `refreshTrees` | Loads a dedicated tree preview and clears the previous scene content. Use `loadScene` to keep roads, rails and buildings together with the trees. |

**To play the traffic example**, send these commands in order.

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
rendered frame. Each citizen reports the current model, mesh, material,
animation, frame, position, yaw in degrees and walking state. List picks
include `modelList`. Authored clips include the zero-based `animationIndex`.
Reload with `preserveView:true`
to keep the camera. [Single vehicle playback](native-viewer-playback.md)
also accepts `route` and `destination` on this network. Calling
`setVehicleMotion` replaces the group with that one vehicle.

`getState` lists camera IDs in `scene.cameras`, the current name in
`sceneCamera`, and the sampled pose and vertical FOV in `camera`. Traffic
entries include lead rotation, velocity and `bodyCount`. Pick a shot at the
current clock time with `setSceneCamera`. Manual camera commands release
the shot. Both `setCamera` and `setEditorCamera` accept `fov` alone or with
the usual position and angles. Yaw and pitch remain in radians.

```jsonl
{"id":10,"command":"setSceneCamera","camera":"pass"}
{"id":11,"command":"seek","frame":360}
{"id":12,"command":"setCamera","fov":20}
{"id":13,"command":"setSceneCamera","camera":"chase"}
```

For a custom recorder, set a frame stream, pause on the first wanted frame
and finish any exposure warm-up first. Send `startSceneAudio` with `file`
set to a new absolute WAV path. Each `captureEditorFrame` writes one frame
of sound. Send `step` once between captures. The viewer rejects duplicate
or skipped frames and frame-rate changes during recording. End with
`finishSceneAudio` to close the WAV and read `frames`, `samples` and
`sampleRate`. The WAV data limit is 1 GiB.

To change one vehicle's sound without restarting the scene, use its XML ID.
Omitting `vehicle` targets the first entry. Reloading restores the XML settings.

```jsonl
{"id":6,"command":"setVehicleSound","vehicle":"following","soundRole":"off"}
{"id":7,"command":"setVehicleSound","vehicle":"following","soundRole":"auto","volume":0.08}
```
