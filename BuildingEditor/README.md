# Building Editor

A native replacement for the browser tool that lived in `tools\nmf_viewer` and has been retired to
`tools\_retired\nmf_viewer` (see Retired web tool below). The installed C3D renderer draws the building's NMF and game materials in the editor's
3D viewport. Mesh picking, cut height, underground geometry and transform tools operate in that
same viewport. The standalone App project hosts the shared editor library during development.

Choose a map when starting the standalone editor. Once the map appears, choose
**Create new building**, **Open building** or **Exit**. Cancelling the building
catalogue returns to these choices on the same map. **Menu → Start new building…**
still starts a blank building on the island you pick. The first save creates a folder under
`media_soviet\buildingeditor\userbuildings`.

The **Terrain** selector beside **Lighting & season** offers four islands in a 4 × 4 km
sea. The distant water fades into the sky. Each island has a 500 × 500 m level building area.
**Grassy plain** sits 50 m above the water and slopes down to an irregular shoreline.
**Coastline** sits 4 m above water and has a 300 m straight beach.
**Mountains** has a ridge overlooking the 50 m building plateau.
**Straight border** has a straight national border through the centre of a grassy plain
for laying out customs houses and crossings. Switching islands preserves the camera's
position relative to the building and any unsaved edits.

Turn on **Dig terrain**, choose a brush radius and depth, then click or drag over the
ground to excavate it. Each landscape retains its own excavations while the preview is
open. **Reset terrain** restores the selected landscape. Saving the building writes
its definition and leaves the excavations in the preview session.

## Layout

| Path | What it holds |
| --- | --- |
| `Editor\Formats` | `SceneModel`, the NMF reader, MTL materials, DDS decoding, `renderconfig.ini` |
| `Editor\Formats\Convert` | the OBJ reader, the glTF/GLB reader, the NMF writer (byte-identical to `obj_to_nmf.py`), the DDS encoder, the MTL writer and `ModelConverter` |
| `Editor\Document` | `BuildingText`, the `building.ini` document model, the token schema, typed values, undo history and problems |
| `Editor\Objects` | the spatial layer as pure code over the document: markers (`MarkerModel`), connections with rail pairing and spacing rules, dead squares and strips, snapping and the underground model reference |
| `Editor\Sources` | `PathGuard`, game root discovery, `BuildingStore`, the atomic file save, and the building listing (`BuildingSources`, `WorkshopInventory`, `WorkshopConfigParser`) |
| `Editor\Viewport` | Native C3D building viewport, model staging, frame presentation, picking and editing overlays |
| `Editor\Ui` | `EditorControls` (shared buttons/toggles/sliders), the `EditorWindow` shell and the `OpenBuildingDialog` |
| `Editor\Tests` | the self-test suite behind `--self-test` and the headless UI smoke test behind `--ui-smoke-test`; `fixtures\samples` holds the OBJ + official-NMF sample pairs those tests read, and `fixtures\two_floor_test_src.glb` is the glTF-vs-OBJ agreement fixture |
| `App` | the Avalonia host and the `--screenshot` / `--ui-smoke-test` entry points |

## Build

```
dotnet build Editor\WorldOverhaul.BuildingEditor.csproj
dotnet build App\WorldOverhaul.BuildingEditor.App.csproj
```

For standalone development, from this directory:

```powershell
.\build.ps1 -Configuration RelWithDebInfo -SkipChecks
.\build.ps1 -Configuration RelWithDebInfo -SkipChecks -Run -GameRoot 'D:\Steam\steamapps\common\SovietRepublic_Dev'
```

The script builds the shared `../NativeViewer` CMake target and publishes into
`../artifacts/BuildingEditor/publish/<Configuration>/`. The managed application is
`buildingEditor.exe`; its native helper is `include/WorldOverhaul.NativeViewer.exe`.
No launcher process or installed launcher is required. The helper is a separate owned
child process, not part of the managed single-file bundle. Both hosts use the same native
source and installed helper location; there is no separate building-editor renderer distribution.
Build requirements are .NET 8, CMake and a Windows x64 MSVC toolchain. Initial CMake
configuration fetches the pinned Clipper2/libtess2 source dependencies.

`-SkipChecks` omits self-tests, headless UI checks and the optional screenshot. Without it,
those existing checks run, with logs under `../artifacts/BuildingEditor/logs/`; a screenshot
requires an explicit `-GameRoot`. `-Run` starts the published standalone editor. Only explicit
`-Deploy -GameRoot <path>` copies the editor and shared helper to that game's WorldOverhaul
directory. `-BuildRoot` and `-OutputRoot` override artifact destinations.

The selected game installation supplies `C3DDLL64.dll`, its installed dependencies and native
media/shaders. These are not copied into the editor bundle. The native helper links its own
MSVC runtime statically. Avalonia and .NET runtime libraries remain inside the managed bundle
and extract on first start. The existing native adapter rejects startup while SOVIET64 is running.

## Run

```
dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj
```

or the published `<game root>\WorldOverhaul\buildingEditor.exe`.

For `dotnet run` with a freshly built development helper, pass it explicitly:

```powershell
dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --game-root 'D:\Steam\steamapps\common\SovietRepublic_Dev' --native-viewer '..\artifacts\BuildingEditor\publish\RelWithDebInfo\include\WorldOverhaul.NativeViewer.exe'
```

The shared `NativeViewerLocator.Resolve(gameRoot, executable)` uses an explicit executable
first, then `WO_NATIVE_VIEWER`, then `include/` beside the application, the application's
directory, and finally `<game root>/WorldOverhaul/include/`. An explicit missing helper is an
error rather than a fallback to an older installed copy. `--native-viewer` sets only this
process's environment override; it does not persist configuration. Hosts can instead pass
the helper path directly to the viewport. Helper discovery does not prove protocol or engine
compatibility; the existing native ready handshake and failure reporting remain authoritative.

Arguments:

* `--native-viewer <exe>` - select a built native helper for this standalone run.

* `--self-test` - run every check, print one line per check and the tally, exit 0 only when
  nothing failed.
* `--ui-smoke-test <dir>` - open the editor in a headless Avalonia session with real Skia drawing,
  run thirty-eight UI checks (one `PASS`/`FAIL` line each plus the tally — eleven window/viewport
  checks including the rewritten `ui.menu` menu-window check, the nine-mode `ui.modes` /
  `ui.layout` checks and the `ui.theme` launcher-look check, two `ui.mesh.*` mesh-mode checks, four `ui.open.*` open-dialog checks, six
  `ui.spatial.*` placement/connection/assembly/save/underground checks, six `ui.edit.*` editing
  checks, eight `ui.roads.*` road-tool checks and one `ui.import.obj` import check) and
  write `building-editor.png`
  (1500×950), `building-editor-mesh.png` (the Meshes panel with node editing on),
  `building-editor-1100x700.png`, `spatial-after-place.png` and
  `spatial-after-copy.png` into `<dir>`; exit 0 only when every check passed. The checks run
  against a throwaway copy of the fixture in the user's temp folder, so the smoke test never
  writes into the game.
* `--screenshot <png>` - open the editor, capture one C3D frame with its editing overlays and save it to `<png>`.
* `--game-root <dir>` - the folder holding `SOVIET64.exe`; otherwise it is found by walking up
  from the executable's own folder, which finds the game from `WorldOverhaul\` in one step.
* `--building <folder>` opens that building directly. For unattended screenshots
  without a specified building, the fixture is `media_soviet\workshop_wip\9000000042\two_floor_test`.
* `--native <name>` - open a native building by its `$TYPE` name from
  `media_soviet\buildings_types` (read-only), for example `--native bus_endstation_big`.
* `--workshop-cache <file>` - override the workshop inventory cache the Open dialog reads (the
  default is `WorldOverhaul\cache\gui_injector\workshop_inventory.json`).
* `--screenshot <png>` also accepts `--underground` (the underground view is switched on and the
  capture waits for the underground model the building declares) and `--wireframe` (the building
  is captured as its edge lines only).
* `--convert <model> <folder>` - convert a model file (Wavefront `.obj`, or glTF `.gltf` / `.glb`)
  into a building folder as `<stem>.nmf`, `<stem>.nmf.mtl` (the game material, named so it never
  replaces the Wavefront `<stem>.mtl` beside an OBJ) and any `<stem>_<image>.dds` plus a
  `renderconfig.ini`, print the produced NMF's SHA-256 and exit 0 on success (Fable's manual
  byte-identity check against `obj_to_nmf.py`). glTF textures need an image decoder, which the
  command line does not have, so they fall back to the base-colour factor there (with a warning);
  the editor window decodes them.

The window shows the selected viewport on the left and a mode-driven side panel on the right, with a
tool bar on top and a status bar underneath. The side panel shows one panel per workspace mode — the
**Building panel** (Outline over Inspector) for Building, Connections, Assembly, Construction,
Storage and Effects, the **Meshes panel** for Mesh, the **Text panel** for EditIni and the **Roads panel** for
Routing — with a **Problems dock** pinned under whichever panel is showing. The Outline lists the
building's directives grouped by schema category with required/typical hints and an add picker; the
Inspector edits the selected directive as typed fields and block rows; the Problems dock lists
schema and type-requirement problems; the Text panel shows and edits the `building.ini` (re-parsed
after a short debounce); the Meshes panel holds one titled card for the **Main model** and one for the
**Underground model** over a **Total polygons** line. The tool bar is a 52 px charcoal band: the WorldOverhaul logo and **Building Editor** in
Georgia on the left, the image **Undo** / **Redo** buttons right-aligned to the 3D view's right edge
and the accent-red **Save** button at the window's right end over the side panel. The **Menu** button
and the nine image mode buttons (Building, Mesh,
Connections, Assembly, Construction, Storage, Effects, EditIni, Routing — Building first, since that is
the mode the editor opens in; the user's request of 2026-09-24, "Swap building and mesh buttons from
place") that switch the workspace are not in
the bar — all ten are uniform 60 x 50 px boxes with a 4 px gap between every pair, floating on a
card over the **bottom centre of the 3D view**, 12 px above its bottom edge (the user's layout of
2026-09-23); a click on the card never reaches the view, and the view stays hit-testable around it. Ctrl+Z undoes, Ctrl+Y (or Ctrl+Shift+Z) redoes and Ctrl+S saves from anywhere
in the window — the viewport, a button, the side panel — except inside a text box (the ini editor,
the Inspector fields, the Outline search), where Ctrl+Z stays the box's own text undo. Save is enabled only while the session is dirty, writable and
error-free, and closing a dirty session asks first — **Save** writes the building and continues only
when the save went through, **Discard** throws the edits away and **Cancel** keeps editing.

## Look

The editor wears the launcher's look (the user's request of 2026-09-23, "make the overall look of the
buildingeditor match the worldoverhaul gui"). Every colour, font and metric comes from one place,
`Editor\Ui\EditorTheme.cs` — the launcher's own design tokens copied out of `src_launcher\GuiInjector`
(`InjectorApp.axaml`, `MainWindow.cs`, `InfrastructurePage.cs`, `InfrastructureEditorPage.cs`,
`RoadLayoutEditor.cs`, `WorkshopPage.cs`): the charcoal band `#272B28`, the cream shell `#EFE8D8`,
cream cards `#F8F3E8` on a `#CEC4AD` hairline, Segoe UI 14 in `#302D26`, Georgia for display
headings, Consolas for the ini and coordinate fields, and the dark-red accent `#9C352A` on
`#FFF0D6`. Nothing in the editor invents a colour; a panel picks the nearest token.

The editor runs in two hosts — standalone and inside the launcher, where `InjectorApp.axaml`'s styles
also apply to it — and must read the same in both, so **every editor window sets what it needs
itself**: `EditorTheme.Apply(window)` gives the window its background, text colour, body font and the
WorldOverhaul icon as local values (which beat any host style) plus the window-level class styles,
and `EditorWindow`, the Menu window, the Open dialog, the add picker and the confirm dialogs all call
it. Standalone, `EditorApp.Initialize` additionally adds the code-built copy of the launcher's app
styles (`EditorTheme.AppStyles`), so Fluent-default surfaces — popups, flyouts, tool tips, the file
dialogs' owner — match too.

The areas: the tool bar is the dark band with the logo, the Georgia title and an accent Save; the
status bar is the launcher's cream footer under a 1 px top line; the side panel is cream with each
mode panel and the Problems dock in a cream card (1 px border, 3 px radius, 8 px padding, 8 px gaps)
and a hairline between the panel and the 3D view; the Outline bands its category rows in the
launcher's section colour and turns the selected row dark; the Problems dock puts an error in the
launcher's warning box; the Open dialog's four sources are a tab strip; and the Menu window's
WorldOverhaul / Native choice wears the launcher's choice toggle. Buttons carry their role —
`EditorControls.PrimaryButton` (accent: Save, Open, Add), `DarkButton` (a panel's main action: Add…,
Add row, Import model…, Rewrite graph now), `DangerButton` (destructive: Remove, Discard, ×) and
`Button` (everything else) — and `EditorControls.Restyle` gives a whole card's inputs and list rows
the launcher's field colours by shadowing the Fluent theme's own resource keys, which is the only way
to reach the hover, focus, selected and disabled states the control templates paint themselves.
The `ui.theme` smoke check asserts the shell brushes and reads the band and card colours back out of
a real headless frame, since a resource key the template never reads would change nothing.

**Mesh mode**'s panel is two titled cards over a total line (the user's request of 2026-09-24: "Make
main model and underground model two much more distinct blocks. … Put the size per model, and add a
smaller Total polygons counter under both panels"). The **Main model** card names the building's
model file (`two_floor_test.nmf`, or "no model") with its node count under it, and the **Underground
model** card does the same for the NMF the document's `$UNDERGROUND_MESH_WORKSHOP` line declares —
"not found" in red when that file cannot be read. Each card then shows its own **Length** (the Z
extent), **Width** (X) and **Height** (Y) in metres with two decimals and its polygon count, which
turns red and semibold above 15 000 polygons; the main card's values follow the model currently shown
(a transform moves them), the underground card's are read straight off the declared NMF. Under both
cards a smaller **Total polygons** line adds the two together — the whole cost of the building in the
game's renderer — and turns red the same way. Each card's action is **Import model…** while there is
no model and **Replace model…** once there is one; both are disabled with a "read-only building"
tooltip for a native building. The main card's import takes a `.obj`, `.gltf` or `.glb` and converts
it (see Convert below); the underground card's takes those three as well as a ready `.nmf`, which
continues with a picker for its `.mtl` — a converted underground model keeps the building's own
`renderconfig.ini` (only `building.ini` declares the underground model).

The main card's button row is three buttons (the user's correction of 2026-09-24: "Replace model —
Edit model — Edit nodes. 3 different buttons, the edit nodes button only visible when there are more
then 1 nodes"). **Edit model** appears as soon as a model is loaded and is a toggle, pressed and
unpressed like Edit nodes; pressing it shows the edit dock over the view and puts the transform gizmo
on the whole model. **Edit nodes** is a toggle, shown only when the model has more than one
node (the user's correction of 2026-09-24: "when edit nodes is pressed, the labels turn on, and the
nodes can be individually selected"). Pressing it switches the view's **Labels** toggle on and arms
node picking: a click on the 3D model then selects the node under the pointer, the viewport draws its
bounding box with three size labels, and a click on empty ground deselects. Those labels are named
Blender-style like the transform panel's (**X** across, **Y** depth, **Z** up), so **X** is the node's
file X extent, **Y** its file Z extent and **Z** its file Y extent — its height. Unpressing it
clears the selection and stops the picking (the Labels toggle is left as it is), and leaving Mesh mode
does both. While node editing is off a click on the model selects nothing. Leaving Mesh mode and
loading another building unpress both toggles. The two are **exclusive** since UI-R19: switching one
on switches the other off, so the gizmo always has one target.

While **Edit nodes** or **Edit model** is pressed, an **edit dock** floats over the top centre of the
3D view (the user's request of 2026-09-24: "Generate buttons for move, scale and rotate. Make them
appear at the center top of the viewer when edit nodes or edit model is clicked"): the three image
buttons **Move**, **Scale** and **Rotate** on one translucent card of their own, in the same uniform
boxes as the mode buttons. They are exclusive toggles — one transform at a time, and **Move** is
selected whenever either edit toggle is switched on ("Always select move as default") — and the dock
disappears again as soon as both toggles are off. It sits 12 px below the view's top edge,
except at the 1100 px minimum window width, where the view is too narrow for the dock and the
top-right Snap / Underground / Wireframe card side by side and the dock drops just below that card
instead; the two never overlap.

### The transform gizmo

The dock's three toggles choose one of Blender's three gizmos, drawn in the 3D view around its target
(the user's request of 2026-09-24: "the three buttons should be used to be able to move, rotate or
scale the entire mesh, using markers like blender uses … When edit nodes is selected, I want to be
able to do the same with individual nodes"). Its **target** is the whole model while Edit model is
pressed, or the selected node while Edit nodes is pressed. With Edit nodes on and nothing selected
there is no gizmo; clicking a node puts one on it, and a click on empty ground takes it away again.

The gizmo sits on its target's **origin**, which is the **bottom centre** of that target's bounding box
— the centre of its footprint, at its lowest point (the user's request of 2026-09-24: "Set the origin on
bottom, so 0,0,0 means the building is both centered and on the floor"). The same point for the whole
model and for a single node. **Rotate** turns about it and **Scale** scales about it, so a scaled
building stays standing on the floor it was on and keeps its footprint centred where it was, and a
quarter turn about the vertical leaves the model exactly where it stood. The pivot follows the model
after every commit, so it is always on the current bottom centre.

**A move never takes the model or a node below the floor, and scaling grows upward from the floor**
(the user's request of 2026-09-24: "when moving, make sure that a building mesh cannot be moved
underground, and when scaling z, only scale the upwards direction"). A Move — an axis arrow, a plane
square, the centre circle or a typed **Origin** field — stops where the target's own bounding box
reaches Y = 0; a model the file already has partly underground cannot be taken down at all, though it
can still be moved sideways and up. The clamp is applied after the snap, so a snapped drag stops exactly
on the floor rather than a step below it, and the gizmo stops with the building. A typed Origin Z below
the floor is refused with the red border, like any other unusable value. Scaling needs no rule of its
own: because the origin is the bottom centre, a Height field, a vertical cube drag, a plane square and
the white ring all keep the target's lowest point where it is and grow it upward. Rotations of a **node**
are not clamped — a turn about a horizontal axis can still dip one of its corners below zero — which the
whole model can no longer do, since it only turns in the floor plane.

* **Move** draws an arrow along each axis (X red, Y blue, Z green), the three plane squares between
  them (each in the colour of the axis it is perpendicular to, as Blender does) and a white circle at
  the pivot. An arrow slides along its axis, a square inside its plane, the circle in the plane facing
  the camera.
* **Rotate** draws a ring per axis inside a wider white ring. An axis ring turns about that axis, the
  white one about the view direction. A counter-clockwise drag turns the model counter-clockwise on
  screen, whichever way the axis points. **For the whole model only the horizontal blue ring is drawn
  and offered** (the user's request of 2026-09-24: "Let's allow rotating the entire mesh only on the
  floor plane"): the building turns in the floor plane, about the vertical through its origin, the way it
  is placed in the game. Neither the red nor the green ring is there, and nor is the white one, whose turn
  about the view direction would tilt it as well. A **node** keeps all four — its three axis rings and the
  white ring.
* **Scale** draws a short line per axis ending in a cube, the three plane squares and the white ring.
  A cube scales its own axis, a square its two axes, the white ring all three at once; the ratio is
  the pointer's distance from the pivot over the press's.

The gizmo keeps a constant size on screen (about 100 px) at any zoom, and is drawn on top of the
building and the terrain, as triangle ribbons rather than GL lines because ANGLE ignores a line width
above one pixel. The handle under the pointer lights up; while a drag runs only that handle is drawn.
The view's **Snap** card also snaps the gizmo: moves land on multiples of its step (0.25, 0.5 or 1 m,
per axis), rotations on 5° steps and scale ratios on 0.1 steps, and with Snap unchecked every drag is
free. **Escape** or a right-click during a drag throws it away and puts the model back; releasing
keeps it.

**The `building.ini` objects follow a whole-model transform** (the user's request of 2026-09-24:
"Make edit model move the building.ini objects along too. … when scaling, do scale 'structural'
things on the model, but do not scale game objects like connections, vehicle stations, routing points
etc."). A whole-model **Move** and **Rotate** carry *every* spatial object along — connections, the
dead squares and strips, every marker kind (stations, parkings, captions, boxes, points, polylines,
the water-storage plane) and the `$VEHICLE_ROAD` points, with the vehicle graph regenerated
afterwards. A whole-model **Scale** carries only the *structural* objects, the dead squares and
strips that are the footprint the game flattens; connections, markers, roads and the graph block come
out byte-identical. A square or a rect that is turned by something other than a multiple of 90° is
written as the axis-aligned box enclosing the turned rectangle, since the format has no angle for it.
A **node** transform changes the model only — a node is not a `building.ini` object. While a drag
runs the document is shown as a preview, so the decals and markers move with the building under the
pointer; nothing is written to the history until the release.

**Every committed transform is one undo step**, gizmo drag and panel field alike, and it restores the
model as well as the document: Ctrl+Z after a whole-model move puts the building *and* its objects
back, Ctrl+Y brings both forward again. A cancelled drag writes nothing at all.
`EditorWindow.RotateModel` / `ScaleModel` / `ResetModel` and `ModelEdit` remain as API the self- and
smoke tests drive; `RotateModel` and `ScaleModel` turn and scale the whole model about the **world
origin**, not about the gizmo's bottom-centre pivot — they are the plain "transform the file's
coordinates" calls and were deliberately left that way. **`ResetModel` stays
outside the history** — it pushes no entry and leaves the `building.ini` objects where the transforms
put them, so it is the way back to the loaded model, not an undo. A native (read-only) building
previews a transform in memory but cannot save it. **Save** writes a transformed model back as an NMF
beside a `<name>.nmf.bak` backup of the previous model.

### The transform panel

Right of the Cut column, over the top-left of the 3D view, a small **transform panel** on a
half-transparent card shows the gizmo's target as three numbers (the user's request of 2026-09-24:
"a transparant background little menu there that gives the option to manually change center
coordinates when moving, length, width and height when scaling and degrees per axis when rotating").
It appears with the gizmo — whenever Edit model is on, or Edit nodes is on with a node selected — and
follows the tool:

* **Move** shows **Origin**: the target's bottom centre as X / Y / Z in metres. A reading of
  **0 / 0 / 0** therefore means the building is centred on the world origin *and* standing on the
  floor, and typing **Z = 0** is what lifts a model whose file has it sunk below zero onto the floor.
* **Scale** shows **Size**: its extents in the model cards' naming — **Length** is the Z extent,
  **Width** the X extent, **Height** the Y extent (already vertical-last). Because it scales about the
  origin, a typed Height keeps the building on the floor and a typed Length keeps its footprint centred.
* **Rotate** shows **Rotation**: for the whole model **Z°** alone, the turn about the vertical, since
  that is the only rotation it can be given (its X° and Y° are therefore always 0 and their rows are not
  shown at all); for a node X° / Y° / Z° in the same shown frame.

The three coordinates are named **Blender-style, with the vertical axis last** (the user's request of
2026-09-24: "Make up the last of the three coordinates"): **X** across, **Y** depth, **Z** up. The NMF
file's own axes are X across, **Y up**, Z depth, so the panel shows file X, then file Z, then file Y —
only the order is permuted, no sign is flipped, which is why the reading still matches the gizmo's
Blender colours (red X, green Y for depth, blue Z for up). Typing into a field moves or turns about the
file axis its shown name stands for. The **Size** row and the model cards keep their Length / Width /
Height naming, and the Inspector's coordinate fields keep the `building.ini`'s own order.

A field commits on **Enter** and on leaving it, exactly like the Inspector's numeric fields, and its
border turns red while the value cannot be used — unparsable, infinite, a size at or below zero, a
size that would scale by less than 0.01 or more than 100, or an **Origin Z below the floor**. A red
field applies nothing and writes no
undo entry, and a value equal to the one on show does nothing either. What is typed is never snapped,
whatever the Snap card says. A field you are typing in is never overwritten by a refresh, so a live
preview cannot swallow a half-typed number. Everything a field applies goes through the same commit
the gizmo uses, so it moves the `building.ini` objects by the same rule and is the same one undo step.

The **rotation fields are absolute**: they are the orientation of the model (or of the selected node)
relative to the file on disk, as an Euler triple in the shown frame — **X first, then Y, then Z**, so
the turn about the vertical axis is applied **last**, which is Blender's XYZ order read in Blender's own
frame. Loading a building starts them at zero, an undo or a redo brings back the orientation that
goes with the model it restores, and **a save zeroes them**, because the file then holds the turn.
Typing a value turns the target to exactly that orientation rather than by that much. The gimbal case is
therefore a **node** rolled ±90° about the depth axis (Y) — the whole model has no depth field to type
into, so it can never reach it — and not the common quarter turn about the
vertical, which always reads back as typed: there the X and Z turns become the same rotation and the
readout puts the whole of it on Z with X at zero, so the numbers may differ from what was typed while
standing for exactly the same orientation.

The **Menu** button opens the **Menu window** — a small 380 px-wide window of three cards that takes
the height of its content, so the **Quit** button at the bottom stays visible at every desktop
scaling. The
**Building** card holds **Start new building…**, **Open saved building…**, **Open native
building…** and **Open workshop building…**; the **Save** card holds **Save building** (enabled
only while the session is dirty and writable) plus **Save building as…** and **Upload to
workshop…**; and the **Editor** card holds the WorldOverhaul / Native mode choice and **Reload**,
**Fit view** and **Quit**. Save building as and Upload to workshop are
placeholders for a later round (greyed with a "Not available yet" tooltip); every other button
closes the window, then runs its action, and Escape closes it.

**Open saved building…** opens a dialog listing buildings from four sources, with the web tool's
rules: natural sort, 60 per page, substring search over name and detail, and newest first
for the editor and WIP lists. *Building editor* lists `media_soviet\buildingeditor\userbuildings`,
*Workshop WIP* lists one entry per `$OBJECT_BUILDING` in `media_soviet\workshop_wip`, *Native game*
lists `media_soviet\buildings_types\*.ini` (read-only, with the model and material taken from the
`$TYPE` block in `buildings\buildingtypes.ini`), and *Workshop* lists the launcher's installed
building items from its Steam inventory cache, falling back to a folder scan when the cache is
missing. A disabled row (no model, or no `renderconfig.ini`) is greyed with a "no model" tag and a
read-only building shows a "read-only" tag. Choosing a building swaps the window to it, asking
first when the current one has unsaved changes.

Nothing sits between the tool bar and the viewport: the 3D view owns the whole column, in every
mode. Small view controls float over the 3D view on compact translucent
black cards (a shared overlay colour scheme that keeps every control legible in its checked,
pointer-over and disabled states): on the left the vertical **Cut** slider with its readout and
the **Grid**, **Labels** and **Effects** toggles under it — the card about a third of the view's
height — and along the top edge a **Snap** checkbox with a dropdown for the step (0.25, 0.5 or 1 m;
unchecked places freely), the **Underground** view toggle and the **Wireframe** toggle, which draws
the building as its edge lines only, over the bottom centre the **Menu** button and the nine
mode buttons, and over the top centre the edit dock described above. **Labels** is off by default (the
user's request of 2026-09-24: "Also, set labels off by default") and acts at once when pressed (the
overlay re-renders immediately); pressing **Edit nodes** switches it on.
**Effects** is on by default and, when off, hides the particle-style markers and lights from the
view. The placement tools — connections, bays and strips, and markers — have no on-screen entry
point at the moment (the palette strip that used to hold them above the view was removed on
2026-09-24 at the user's request) and are armed through `ToolState` (`ArmConnection`, `ArmAssembly`,
`ArmMarker` — the UI smoke tests show how), which turns the viewport's next clicks into placement;
the **Snap** / **Underground** / **Wireframe** card stays where it is, floating over the view's top
edge. A segment or bay is placed with two clicks (its two endpoints), a connection with one click near
the edge it attaches to, and a dead square or strip with two clicks; the selected object's
position is edited in the Inspector's Position card. A selected marker can be copied a set
distance sideways, raised or lowered a snap step with the mouse wheel, and removed with Delete or
Escape. The Underground view works for every building: the soil turns see-through and the camera
may dive below ground, and when the document holds a `$UNDERGROUND_MESH_WORKSHOP` declaration it
also shows the declared underground model (a missing model file is reported in the status bar).
The declaration is written by hand in the Text panel or the Outline, or by the Underground model
card's Import / Replace action in Mesh mode (`EditorWindow.ImportUndergroundAsync`, which rewrites the
line to what it copied or converted). The Connect underground toggle and the Rail: Direction / End of
line controls were removed from the former tools row on 2026-09-23 at the user's request, so the rail
helpers of `ToolState` currently have no UI entry point.

**Routing → Legacy routing** works in both Native and WorldOverhaul mode. It reads a building's
road connections, service stations, parking bays, ordered waypoints and two routing rules.
Click **Routing** to use an existing legacy XML beside the building INI. The editor recognises
`wo_legacy_graph.xml` and earlier `<building>.legacy.xml` files, including a single legacy file
in a renamed package. If none exists, the click creates `wo_legacy_graph.xml` from the saved
INI. Opening a building alone leaves its files untouched. Where several stock INIs share a
folder, the fixed-name XML belongs to the building named in its header.

The viewer draws the legacy XML's road connections, vehicle bays and route points on the building.
Select a bay to see its direction and the numbered waypoints assigned to it.
On a writable building, **Add road connection** takes two clicks: the road boundary and a
point inside the entrance. **Add vehicle bay** takes a stop and a turning point.
**Add route point** takes one click. Use the inspector to set its purpose, choose which bays
use it, and change its order. **Esc** cancels a placement.

Click a component to inspect it. Use **Move in viewer** to reposition one endpoint at its
current height, or enter exact building-local coordinates in metres. **Remove** or the
**Delete** key with the viewer focused removes the selection. Drag a box to select several
bays. Shift adds and Ctrl toggles selections. If a route point depends on a bay, reassign
or remove that point before deleting the bay. Each completed edit can be undone or redone.

**Save** writes the changes to the INI and its companion XML. If the two disagree, choose which
version to keep before synchronising them. In WorldOverhaul mode **Enhanced graph** opens the
file named by `$INFRASTRUCTURE.ENHANCED_GRAPH` or falls back to `*.enhanced.xml` and `*.graph.xml`.
When there is no enhanced file, **Infrastructure preview** converts the current INI in memory.
Both hosts use API 3 from the selected game's `WorldOverhaul/include/buildingGraph.dll`.
Sync Infrastructure if this file is missing or incompatible. The editor can start and edit
legacy records before sync.

Current graphs show separate door ports, ramps and the entry and exit points of each bay.
The game connects a vehicle to lanes at runtime. The controls below describe the older
place-based XML with fixed routes.
**Show graph** hides or restores the read-only overlay with the same layer choices.
The four checkboxes control lanes, bay routes, vehicle bays, and entrances and exits independently.
Clear **Show routes** for a view of the shared roads and parking spots. With **Show lanes** off,
routes remain visible as connected lines. **Fit graph** frames the full graph, including ramps.
On a straight shared through road between paired doors, the legend names the direction of
travel. For example, the garage shows **Door 0 → 1** in red and **Door 1 → 0** in green.
A vehicle can use either road while arriving or leaving a bay. Other shared lanes use red
for arrivals and green for departures. Thin terracotta lines connect individual
bays. Each amber vehicle marks a station or parking bay and points in its parked direction.
Click one vehicle or drag a box across several. Hold **Shift** to add to the selection or
**Ctrl** to toggle each vehicle you click or enclose. **Esc** cancels a drag.
With **Show routes** enabled, **Arriving** traces all selected routes from their entrances in
green and **Leaving** traces them to their exits in violet. Click empty space or choose
**Clear selection** to return to the overview.

Choose **WorldOverhaul road tools** for the original custom road tools. Select, Road
and Curve buttons arm the viewport for picking/dragging or drawing. The Road tool draws a straight
road with two clicks (snap to a road connection, station, parking, junction or an interior split),
the Curve tool draws a quadratic road with a corner click between the start and end. While a drawing
tool is armed the HUD shows the tool, the snap label and the cursor point in game axes; the Roads
panel also shows an options row (one-way, width, speed, lift, categories), the drawn roads as
editable cards (endpoints, corner, one-way, width, speed, categories, flip/straighten/remove), any
road or graph problems, and the generated graph's note with a "Rewrite it now" button. Dragging a
selected road's handle moves its junction, the wheel raises or lowers it, and Backspace/Delete
removes it; every change rewrites the `$VEHICLE_ROAD` block and the generated graph, and road/graph
errors block Save. The WorldOverhaul/Native mode choice lives in the Menu window (mirrored in the
status bar's mode cell). Native mode shows the legacy routing editor.

Viewport controls: drag with the **right** button (or **left + Alt**) to orbit, drag with the
**middle** button to pan, and scroll the wheel to zoom. The camera can move up to 935.5 m
from its orbit target. Click the viewport to give it keyboard focus. **W/A/S/D** move
over the ground, **Q/E** move down and up (with **Shift**
to go three times faster), **F** frames the building, **G** toggles the grid, **L** toggles the
labels and **X** toggles wireframe; **F1** cycles the grid (grid, grid + snap, off) and **F3**
toggles the Underground view. The building stands on a grass plane made of the game's own
tile (`media_soviet\tiles_normal\grass2.dds`; flat green when that file is missing). The camera
stays above the ground unless the **Underground** view is on: then the soil turns see-through so
the underground model shows through it, and the camera may dive under the building; leaving
that view lifts it back up. The vertical **Cut** slider floating over the view hides everything
above the chosen height (its top end shows everything).

The log is appended to `logs\building_editor.log` beside the executable, so the published editor
writes to `<game root>\WorldOverhaul\logs\building_editor.log` next to the launcher's own log.

## Launcher integration

The launcher's *Building editor* page (available to everyone, not just `$IS_DEV`) opens the editor
as a **separate resizable window** rather than inside the launcher shell. The launcher constructs an
`EditorEnvironment` with its game root, its live-or-cached Steam workshop inventory
(`WorldOverhaul\cache\gui_injector\workshop_inventory.json`) and its session log, shows the
`OpenBuildingDialog`, then opens the chosen building in a reused `EditorWindow`
(`EditorWindow(EditorEnvironment, BuildingLocation)`). A non-null `WorkshopItems` list replaces the
cache read for the workshop source. When the launcher closes while the editor has unsaved edits,
`EditorWindow.TryCloseAsync()` shows the editor's discard dialog first. In this mode the editor logs
through the launcher's own sink instead of `building_editor.log`.

## Formats

`NmfReader` reads both NMF variants the engine loader accepts - `fromObj` (converter output) and
the native `B3DMH` - with one walk, mirroring the loader in the web tool's `app.js`
(`tools\_retired\nmf_viewer\app.js`): no stream
is padded or aligned, and none of the size words are trusted. Bounds are measured from the
positions because a native file's header box is often stale.

## Import (model by conversion)

The editor imports a model file — a Wavefront OBJ, or a glTF `.gltf` / binary `.glb` — by
converting it into the building's own NMF format, so the file then loads through the one NMF
reader. The `Editor\Formats\Convert` layer ports `obj_to_nmf.py` byte-for-byte: `ObjReader` parses
the OBJ, `GltfReader` reads a glTF/GLB through SharpGLTF and bakes each node's world transform into
its vertices (a node name, else the mesh name, else `Node{index}`; multi-primitive nodes become
`name`, `name_2`, …; triangle strips/fans are expanded to lists, points and lines are skipped),
`NmfWriter` writes a `fromObj` NMF whose OBJ output is byte-identical to the Python writer's
(checked 12/12 against the sample pairs in `nmf.samples`), `DdsWriter` re-encodes the textures to
DXT1/DXT5 DDS (a base-colour factor without a texture becomes a solid-colour DDS), `MtlWriter`
writes the MTL and `ModelConverter` drives the whole thing (NMF + MTL + DDS + a rewritten
`renderconfig.ini`). Three entry points use it: `EditorWindow.ImportModel` picks a model through a
file dialog and converts it into the current writable building folder (the Main model row's Import /
Replace model… button in Mesh mode), `EditorWindow.ImportUndergroundAsync` does the same for the
underground model and then puts the building's own `renderconfig.ini` back, and a writable folder
holding exactly one OBJ/glTF/GLB and no `renderconfig.ini` converts on open (tagged "converts on
open" in the Open dialog). `--convert <model> <folder>` does the same
from the command line and prints the NMF's SHA-256. A model with an odd number of triangles
converts (the writer no longer refuses it); the uint16 vertex cap stays. Writing a loaded model back
(from Mesh mode's Save) always produces the `fromObj` layout — one geometry record per mesh with
identity matrices — so a native file's transform, skip and bone records are not carried over; such
data only exists in models copied out of the game's own files.

## Document

The `Editor\Document` layer is a pure, fully-tested model of `building.ini`, ported
behaviour-for-behaviour from the web tool's `ini_model.js` so the two stay interchangeable.

* `BuildingText` decodes the raw bytes into lines and an encoding without losing a byte: every line
  keeps its own ending (`\r\n`, `\n`, `\r` or none), strict UTF-8 when valid, Latin-1 otherwise,
  and a leading UTF-8 BOM is remembered. `Decode(…).Encode()` reproduces the input exactly, mixed
  endings included.
* `BuildingDocument` parses `$DIRECTIVE` lines with their arguments, trailing comment and
  continuation lines into immutable `Directive`s, and applies `Replace` / `Remove` / `Insert`
  edits that touch only the affected lines, so an untouched edit round-trips byte-identically.
* `BuildingSchema` loads the token schema and type requirements from the two JSON files the
  generators in `tools\building_schema` write (embedded resources, see Retired web tool below) and
  answers which tokens, categories and types are recognised.
* `DirectiveValues` parses and formats typed argument and block values (int, float, fixed decimals,
  string, bool01, enums) and validates a directive against its schema.
* `EditHistory` is the bounded undo/redo stack; `Problems` lists schema and type-requirement
  problems for a document in Native or WorldOverhaul mode.
* `AtomicFile` and `BuildingStore.Save` write a `building.ini` atomically (temp file, then move)
  and refuse to overwrite a file that changed on disk since it was loaded. The store only writes
  into `media_soviet\workshop_wip`, `media_soviet\buildingeditor` or a
  `steamapps\workshop\content\784150` subscription; native `media_soviet\buildings_types` is
  read-only.

The self-test covers this layer in `text.roundtrip`, `document.parse`, `document.edit`,
`document.shipped` (every shipped `building.ini` decodes, re-parses and rewrites byte-identically),
`schema.load`, `schema.defaults` (every recognised token's default validates), `values`, `history`,
`problems` and `atomic`.

## Roads

The `Editor\Roads` layer ports the web tool's vehicle-road and routing-graph logic
(`tools\_retired\nmf_viewer\routing_graph.js`) into pure C#, with no UI and no GL, so the two stay
interchangeable. It parses and writes `$VEHICLE_ROAD` directives exactly as the web tool does, and
generates, serialises, parses and validates the `$VEHICLE_GRAPH_NODE` / `$VEHICLE_GRAPH_EDGE` block.

* `RoadModel` parses and writes `$VEHICLE_ROAD` directives (start, end, optional quadratic-control
  point, one-way flag, width, speed, lane bindings), builds the geometry (quadratic curves sampled
  at quarter width, tangents, lengths), computes junction identity from ends within a millimetre,
  cuts roads at crossings, and moves junctions.
* `GraphModel` generates the graph block from a road set (port, lane, junction and bound nodes, and
  their edges with the arc point list), writes it below the roads replacing the previous block
  (including the legacy hand-written comment), and parses and validates a graph with the web tool's
  exact messages. The first road and the block go before the file's closing `end`; when that `end`
  also terminates the last directive (the shipped files close a last `$TEXT_CAPTION` with it), they
  go before that directive instead, so the caption stays terminated and the `end` stays last.
* `RoadsAnalysis` is the problems adapter: road faults plus graph faults as `Problem` records, and a
  `Commit` that resolves crossings and rewrites the graph block.

Numbers are written through `DirectiveValues.FormatNumber(v, 4)`. The self-test covers this layer in
`roads.parse`, `roads.geometry`, `roads.generate`, `roads.cut`, `roads.block`, `roads.graph` and
`roads.problems`.

## Retired web tool

The browser tool in `tools\nmf_viewer` is retired: the launcher's Building editor page replaced it
and nothing in the editor or the mod reads that folder any more. It has been moved to
`tools\_retired\nmf_viewer` and is kept only as a record; the editor's own tests and the format
documentation no longer refer to it except to name it as the source they were ported from.

What moved out of it (phase 6, bundle 2):

* the building.ini schema generators, together with their research inputs, to
  `tools\building_schema` — they now write `building_ini_tokens.json` and
  `building_ini_requirements.json` there, and those two files are copied into
  `Editor\assets\building_editor\`, where the project embeds them (see that folder's README);
* the vehicle graph format contract, `VEHICLE_GRAPH_FORMAT.md`, into this folder beside
  `Editor\Roads` — it documents the `$VEHICLE_GRAPH_NODE` / `$VEHICLE_GRAPH_EDGE` block;
* the OBJ + official-NMF sample pairs, into `Editor\Tests\fixtures\samples\samples` and
  `Editor\Tests\fixtures\samples\samples_material`. `nmf.samples` walks them from there and pairs
  every `.nmf` with the `.obj` beside it; the phase 7 writer is checked against the same pairs for
  byte identity. These fixtures live beside the tests in the source tree, so a machine that only
  has the published `buildingEditor.exe` skips `nmf.samples` with a note instead of failing it.
