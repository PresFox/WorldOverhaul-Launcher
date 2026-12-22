# Building Editor

Start the editor with `gameDev/WorldOverhaul/buildingEditor.exe`. The launcher currently displays **Building editor · Coming soon** as a disabled button. Its retained integration shares the standalone host's Avalonia editor library. That library owns the building document, selection, picking, undo and saving. NativeViewer renders the building through the selected game's C3D engine. [Editor guide](../BuildingEditor/README.md) · [Launcher navigation](../GuiInjector/MainWindow.cs)

## Open and save a building

Press **Esc** for the menu. Choose **Create new building** or **Open building**. When the building has no saved editor state, choose a map and place the site. The centre of the site anchors the model's original (0, 0, 0), preserving any offset in the model.

The model follows the pointer on the overhead map. Use the wheel to zoom toward the terrain under the pointer. The camera moves closer and renders a fresh view at each zoom level. **Click once to place the building** or set the centre of an empty site. You can move it later under **Terrain → Building site**. When moving a site, **Use current location** keeps the original centre and applies your adjustments there.

The band across the top of the map shows the placement controls. The square grid starts at least twice as wide as the longer side of the building footprint, rounded up to 20 m. Off-centre models get enough room for the authored offset. The grid can grow to the full 4 km width of the map. A new empty site starts at 100 m.

| Site control | Action |
|---|---|
| **R** | Turn 90° |
| **Ctrl + wheel** | Turn 5° per step, or 1° with **Shift** |
| **Alt + wheel** | Enlarge or shrink the grid by 20 m, down to the building minimum |
| **↶ / ↷** buttons | Turn 15° |
| **Q / E** or **Page Down / Page Up** | Lower or raise by 1 m, or 0.1 m with **Shift** |

The base starts at the average height of dry terrain under the rotated grid. With no land under the grid it starts at sea level. The height offset is relative to that base. For harbors, blue marks required water, green marks required land and orange marks the flexible shoreline. Purple marks mountain areas from `$CORE.INSIDE_TERRAIN`. Use these areas as placement guides. The editor allows placement without checking the terrain requirements or collisions.

The map and site stay temporary until **Save building** or **Save as…** succeeds. Closing or reloading before that first save discards the choice. After saving, the editor automatically remembers the map, site position, size, rotation, height offset, era, season and time in `WorldOverhaul/state/building_editor`. These placement adjustments preserve the model and its local coordinates. **Save as…** carries the current settings to the copy. Opening a native or subscribed original always asks for a fresh map and site. Terrain sculpting lasts only for the session.

In **Open building**, choose the source, then combine text search with **All types** and **All buildings**. The first list contains the building types in that source. Search also matches subtypes, internal names, selected translations and model details. The second list shows all buildings, **WorldOverhaul only** or **Without WorldOverhaul**. A small WorldOverhaul logo at the bottom right of a row marks a building with WorldOverhaul directives. This includes optional features such as lamps.

Under **Workshop buildings** or **Workshop WIP**, type all or part of a numeric **Workshop ID** in the same search box. A pack's ID matches every building in that pack. The type and WorldOverhaul filters still apply.

**Workshop buildings** checks the game's Workshop folder and the Steam libraries listed by the launcher. New installations can appear before the launcher updates its list. If Steam has just finished downloading a building, use **Refresh** in this tab to rescan the folders.

The editor builds a search index in memory on the first visit and reuses it until you close the editor. **Refresh** rebuilds the selected source and reloads previews. The per-building JSON stores the field `"worldOverhaul_only": "yes"` or `"no"` alongside the listing information. A **yes** lets the browser use the saved listing without opening the INI, including on refresh. With **no** or an older state file the index reads the definition. Opening a building for editing always reads its files. Saving updates the flag and listing.

- **Save building** (**Ctrl+S**) asks for a name on first save. Later saves update the local building or writable Workshop WIP project in place.
- **Save as…** (**Ctrl+Shift+S**) makes a local copy and switches to it. Native and subscribed buildings only offer **Save as…**. Clear **Disable original** to keep both available. Otherwise, after saving a complete copy, the editor backs up the original INI and adds `$DISABLED`.
- **Share building** is coming soon.

New local folders use a four-digit number and the building name, for example `1234_Station`. Choose a valid folder name of up to 74 UTF-8 bytes. The copy includes referenced building and Workshop models, materials and textures. Shared game assets stay linked. Game or Workshop updates may restore the original INI.

Under `media_soviet/buildingeditor`, complete buildings go into `userbuildings`. A missing asset or validation error sends a new copy to `drafts`. Reopen it under **Local buildings** and save after fixing it to move it into `userbuildings`. Use **Save as…** to keep incomplete changes to a playable building.

If you requested **Disable original** and the copy becomes a draft, the dialog gives the first validation error, missing asset or model problem. The original stays enabled even after a later save moves the draft into `userbuildings`.

Edits and imports stay in a private working copy until you save. Switching buildings, reloading or closing prompts you to save or discard changes. Choose **Cancel** to keep editing.

## Viewport guides

Choose **Old**, **Mid** or **Late** at the top of the viewer to preview an era. Click the selected era again to turn eras off. The WorldLight preview follows the same selection. The **Season** buttons and **Time** slider beside the eras change the preview in place. The clock moves in 15-minute steps.

Choose **Terrain** in the bottom row to change the map. **Building site** reopens the placement map for moving, turning, adjusting height or resizing the grid. **Dig terrain** reveals the brush radius, depth and reset controls. Leaving Terrain turns the brush off.

Buildings open in **Building**, even when a routing file is present. Select **Routing** for vehicle bays, parking, waypoints and routes. Select **Connections** for connection icons, paired rail links, worker areas, secondary roads and ground textures. Pavement stays visible throughout the editor. Its selection and editing handles are available only in **Connections**. Select **WorldLight** to edit the fixtures and aim their beams. Leaving a tab hides its guides and stops them from receiving clicks, wheel changes or Delete.

Windows follow the game's dusk and dawn lighting. The editor uses `MATERIALEMISSIVE` for the first skin and, if present, `MODELEMISSIVE` for a separate window mesh. A night skin on the main model follows cuts and edits. A separate window mesh appears only on the original uncut building. Missing night assets leave the daytime material in place.

## WorldLight

Open a building in WorldOverhaul mode and choose **WorldLight** between **Effects** and **Edit ini**. The button appears when the selected installation contains `WorldOverhaul/bin/wo_worldlight.dll`. The editor checks for the file without loading the component. It reads `config/worldlight/settings.ini` and `vfx/worldlight/content/lightfixtures/lightfixtures.json` under that installation’s `WorldOverhaul` directory. Missing settings use the component defaults. The panel reports catalogue errors.

1. Each time you open **WorldLight**, beam view is on and no light is selected. Click a light icon or a numbered marker to show its beam. The last light you interact with becomes active, including when you grab a beam handle. Its marker is gold and the panel shows its model and one set of controls. The other selected beams stay visible. Click the building or empty space in the viewport to clear the selection.
2. **Change model** opens the gallery for the active light. **+ Add light** opens the gallery for a new light. **Duplicate light** puts a copy of the active light on the cursor with its model, settings, aim and group. You can adjust the copy before placing it. Press **Esc** to cancel.
3. Point at a wall, sloped roof or dry ground. The base aligns to the surface. While placing or dragging a fixture, scroll to turn it 5° per notch. Otherwise the wheel zooms, even with a light selected. **Shift + wheel** always zooms. **R** turns the active mount 90° during placement or after selection, independently of head aim.
4. Click once to place a light. Drag its marker or panel preview to move it. Green means the base fits. On an unsupported face the lamp keeps moving, with a red outline and the reason beside the cursor. Try rotating it to fit a narrow surface. An invalid drop returns a placed lamp to its previous position. A new light stays on the cursor until you find a valid spot or cancel. Move clear of the building to place a lamp on the ground.
5. Choose off, at night or day and night. Use the two colour sliders for hue and saturation. Spotlights have a beam width slider. Floodlights have separate width and height sliders. Hover over **Strength** to see each light’s effective strength, maximum and reach.
6. Choose **Day** (noon) or **Night** (22:00), or use the **Time** slider above the viewer for another time. Night lamps follow the clock. Off leaves the housing in place. The preview assumes the building has power.
7. **Ctrl+Z** undoes a change. **Remove light** removes the active light or the indicated members of its group. **Save building** or **Save as…** writes the building to disk. Moving or rotating a mount or changing a fixture can change its identity in existing saves.

The gallery uses version 2 of the installed fixture catalogue. The editor rereads `lightfixtures.json` when you open a building or the WorldLight panel. While the panel is open it checks for changes every second. Finish any active drag, placement or model choice to see the new limits. If the file cannot be read, the editor warns you and keeps the last working catalogue until it can reload.

The mounting plate determines the contact surface. Free-standing poles stay upright and need dry ground or a level yard near ground height. All the heads on a pole are drawn. On buildings, worldLight currently lights only its first emitter.

Choose **Bulb lamp** for a point light with no housing. This writes `$FIXTURE NONE`. The glowing point still needs a surface when placing it. Strength is capped at 50 in every era. Bulbs shine through objects and terrain, and cannot be far lights. Each building can carry 256 lights in total, including at most 64 modeled fixtures. The remaining places can hold bare bulbs. Switching between a fixture and a bulb keeps the strength percentage.

The editor rereads `WorldOverhaul/config/worldlight/settings.ini` when you open the panel. **Strength** is a percentage of the maximum for each fixture’s size and placement era. **Placed in** defaults to **New here**, which uses the preview era’s maximum. Select an earlier placement era to see how a light keeps its original percentage as the eras advance. Changing either era alone leaves the file untouched. Moving the strength slider sets the corresponding absolute value for the active light or each selected member of its group.

**Rotation speed** sets `$ROTATE` on fixtures with a full swivel. The slider goes from −120 to 120 turns per minute. Zero holds the head still. Choose a nonzero speed on a placed fixture and click **Test rotation**. The head and beam guide turn together. Use **Night** to see a night-only lamp light the building. **Stop rotation** or leaving WorldLight restores the starting aim. The preview angle is never saved.

**No shadows** writes `$NO_SHADOWS`. Only terrain can then block that light.

**Far light** works on any modeled fixture. Checking it adds a bare `$FARLIGHT` line to the lamp block. Clearing it removes the line. Each lamp keeps its own strength percentage when you switch, including in a group. Far lights use `farlightMaxStrength` from the same settings file for every fixture size. The default is 300,000 and the usual era reductions apply. Ordinary Tiny fixtures use `tinyMaxStrength`, which defaults to 600 before era reductions.

The world has room for 16 far lights across all buildings. The preview assumes this building is alone and gives the slots to the first 16 far lights in file order. Any others shine at their ordinary size and era limits. They keep the flag when you save.

Check **Blink** and adjust **Every**, **Lit for** and **Start** in seconds. For example, `$BLINK 2 0.5 1` shines for half a second starting one second into each two-second cycle. **Every** accepts 0.05 to 3600 seconds in the INI. The sliders normally cover the first ten seconds and expand for longer saved cycles. **Lit for** defaults to half the cycle and must be positive and at most the cycle length. **Start** defaults to zero and must be shorter than the cycle. To alternate two lights, use `$BLINK 1` and `$BLINK 1 0.5 0.5`. Clear **Blink** for steady light.

Blinking follows real time in the viewport. The beam guide stays visible while you aim. As with other lamps, **Night** mode needs darkness and illumination needs compatible Core shaders.

### Aim a beam

Use **Tilt** to point the active head up or down and **Rotation** to swivel it. Only the axes available on that fixture appear. Hover over a slider for its limits in the preview era. Both sliders adjust `$TURN` in degrees and work with the beam guides hidden. The active lamp leads its named group just as it does when you drag a handle. The sliders follow the handles as you drag.

**Show beam handles** starts on. A spotlight shows a cone, a floodlight a pyramid and a point light a ball and a ground disc. The guides use the preview era’s reach, angles and fixture joints. **Strength** shows the unobstructed reach in metres beside the percentage. On a group it shows the range of reaches. Narrowing a spot or flood beam makes it brighter at a distance while its maximum reach stays fixed. At an effective strength of 4,000 the light reaches about 115.5 m at any beam width.

When part of a beam hits the building, the blocked sections stop there while the clear sections can extend farther. Handles follow the central ray. **No shadows** allows the guide to pass through the building.

The aiming guide is visible even in daylight. A night-only fixture illuminates surfaces after dark and needs compatible Core shaders. A lamp without a colour uses yellow for the guide. Click the four-arrow button to hide the guides.

Drag the four-way orange handle on a spotlight to aim it across a level plane. Drag its middle handle to tilt it up or down, including above the horizon. A floodlight has only the tilt handle. A fixed point lamp has none. A handle turns white under the pointer. Red indicates that a fixture has reached its limit. The other lamps can keep moving.

Press **Esc** to cancel a drag. Releasing the mouse records one undo step for the selection. Only `$TURN` changes, in tenths of a degree. The mount position and rotation identify the lamp in existing saves.

### Group lights

1. Click several light icons to select them together. Click an already selected light to activate it. Click the active light's panel icon again to deselect it. The first icon under **Ungrouped** selects or clears all ungrouped lights. Hover over a panel icon to see its number and model.
2. Open **Add to group** and select a group to move the selected lights into it immediately. To start a group, choose **Create new** at the bottom, enter a name of up to 63 ASCII letters, digits or underscores and press **Enter** or click **Create**. You can also choose the group before placing a new light. The small cross on a light takes it out of its group and leaves it on the building. Saving writes one `$GROUP` per grouped light.
3. Click the group selector in the bottom right corner of a group to edit all its members together. The controls apply only to selected members of the active light’s named group. Shared sliders start at their average and adjust only the compatible lights. An ungrouped light always has its own settings. **Change model**, **Duplicate light** and mount rotation always target the active light alone.
4. Aiming any member always moves the whole named group. Lights across the centre swivel in reverse, central lights only tilt, and inverted fixtures compensate for their orientation. Each light keeps its own travel limits. Separate groups and individual ungrouped lights have independent controls and aim independently.

The panel uses the icons, slider artwork and mounting marker in the selected installation’s `WorldOverhaul/vfx/worldlight/panel` folder.

In WorldOverhaul mode, fixtures load with the building and stay visible across tabs. Their light follows the clock and each lamp's mode. Underground and wireframe views hide the fixtures. Only **WorldLight** shows the markers, handles and beam guides. The editor draws the cone and pyramid from the lamp's angles and reach. It uses WorldLight's installed meshes for the handles and the game's sphere for point lights. Illumination uses the selected installation’s [Core effects](native-viewer.md#fixture-lighting).

If a cached shader is rejected, the viewport shows **Some lighting shaders couldn’t load**. Hover over the warning to see which files were rejected. **Dismiss** hides the warning for this session. You can continue to edit the building. Run the game once with WorldOverhaul and load a map to update the shaders. Then reopen the editor. The editor never rewrites the shader cache.

Each lamp uses one `$WORLDLIGHT.LAMP` to `$WORLDLIGHT.LAMP_ADD` block in the building INI. A missing fixture ID, position or strength makes WorldLight skip the lamp. Mistyped optional fields use their defaults. Repair unclosed or nested blocks in **Edit ini** before saving. Core rejects buildings with broken block structure. [Block reader and writer](../BuildingEditor/Editor/Document/WorldLightBlocks.cs) · [Settings and catalogue](../BuildingEditor/Editor/Document/WorldLightCatalogue.cs)

## What Routing opens

| Source | What the editor can do |
| --- | --- |
| Building INI | Read road connections, service and parking bays, ordered waypoints and vehicle rules. In **Legacy routing**, clicking **Routing** creates a missing legacy XML in the private working copy. In WorldOverhaul mode, **Infrastructure preview** converts the current draft in memory when the building has no enhanced file. |
| Legacy XML | Show the authored records directly on the building. In a writable building, place a connection, bay or waypoint, move its endpoints, change a waypoint's type, order or bay assignment, and remove components. A waypoint can apply to all eligible bays. This format has no lane or junction record. |
| Enhanced XML | Inspect Infrastructure lanes, ramps, door ports and bay entry and exit points. The game connects each vehicle to the lanes at runtime. Earlier graphs with fixed place nodes still show their per-bay routes. Both views are read-only. |

New legacy files are called `wo_legacy_graph.xml` and sit beside the INI. Saving a native or subscribed building places the graph in the local copy.

Edits accumulate in the document's undo history. Saving updates both the INI and its legacy XML. If the files disagree, the editor shows the XML and asks which routing to keep. Existing graph comments survive synchronization. A partially placed connection or bay can be cancelled with **Esc**. This creates no history entry. [File discovery](../BuildingEditor/Editor/Graphs/BuildingGraphSidecar.cs) · [Session and save behavior](../BuildingEditor/Editor/Ui/EditorSession.Legacy.cs)

## Format and dependency boundaries

Infrastructure installs the x64 `WorldOverhaul/include/buildingGraph.dll` for the selected game. Both hosts load it on demand for current XML, INI conversion, checks and lane sampling (API 3). The launcher and editor never build, publish or replace this library. If it is missing or incompatible, sync Infrastructure and select the graph again. The rest of the editor works before sync.

`$INFRASTRUCTURE.ENHANCED_GRAPH` names a file beside the building INI. It takes precedence over older filename conventions. Current graphs use format 1 with bays. Older place-based XML and raw `format="legacy"` records predate that API. The editor reads those documents directly to preserve older content and editable source indices. It leaves Infrastructure’s cache alone. The **WorldOverhaul road tools** panel has separate INI tokens. [API binding](../BuildingEditor/Editor/Graphs/BuildingGraphNative.cs) · [Road tool token format](../BuildingEditor/VEHICLE_GRAPH_FORMAT.md)

## Development direction

Use the standalone host for day-to-day editor work. Put document and UI changes in the shared assembly so the launcher can use them too. For routing changes, exercise a writable building through **Routing → edit → Save → reopen** and compare the INI and legacy XML. Enhanced graph authoring is a separate future step.

Keep model import shared across screens. OBJ with MTL and glTF/GLB use the same review and conversion flow for NMF, game MTL and DDS. Animation-capable destinations can export supported clips as NAF. The review explains why an unsupported clip would be lost. [Model import guide](../BuildingEditor/README.md#import-a-model)

## Verification history

| Installation | Result |
| --- | --- |
| Isolated Windows x64 Release editor, 8 December 2026 | The published standalone self-test passed all 43 checks that run without external fixtures and skipped 31. The OBJ check verified that the last `usemtl` before a face selects its material, and that both material assignments survive a mid-object switch and NMF export. |
| `_WODEV/gameDev`, 5 December 2026 | The x64 `RelWithDebInfo` build installed the standalone host and its three dependencies. All four SHA-256 hashes matched the publication. All 21 build-script contract checks passed. The standalone host converted the two-floor GLB fixture to NMF, game MTL and DDS. |
| Former Dev, 2 December 2026 | A native garage session verified two-click placement, endpoint height editing, cancellation, selection at shared waypoint positions, and saving and reopening both files. The full suites reported 68/74 core and 32/43 UI checks passing. [Dated journal](status/BuildingEditor.md) |

The new checkout's editor checks ran against `gameDev` and the restored source fixtures. The core suite passed 63/74, with nine failures and two skips. All eight routing checks passed. Failures covered differences in the building fixtures, catalogue counts and model conversion expectations. Two comparisons need an external `two_floor_test_src.obj` absent from this installation.

The headless UI suite passed 24/43. Open issues include fixture and control expectations, the OBJ import reload timeout and the legacy routing assertion for deleting two selected bays in one undoable edit. Per-check output from the workspace setup is in `_WODEV/build/building-editor/checks/workspace/core.txt` and `ui.txt`.

## Open work · 8 December 2026

- Reproduce the failed UI check for deleting two selected bays in one undoable edit, then check what survives saving and reopening. All eight core routing checks passed on 5 December. Triage the OBJ reload timeout and the other failing checks against the current fixtures and controls. Two skipped checks still need the external OBJ fixture.
- Enhanced routing graphs open for inspection. Creating, editing and saving them is future work. Legacy INI and XML already support those operations.
- The editor and viewer build changes, C3D compatibility fix and 11 OBJ fixtures are present locally and still need to be committed. Review the shared build-script changes with the launcher maintainer before staging them. The viewer’s C3D 1.2.0.9 fix passed its development-installation checks on 5 December. [Viewer verification](native-viewer.md#verification-history)

The migration comparison found every tracked file from the retired launcher checkout in the new import. All 11 authored OBJ fixtures also matched by SHA-256. No editor or viewer source change was found only in the retired checkout.
