# Building Editor status

## Fixture limits and aiming sliders (2026-12-22)

The editor reloads the installed fixture catalogue on opening a building
or WorldLight. The open panel checks for updates once a second between
gestures. A failed read keeps the last working catalogue with a warning.
Tilt and Rotation use the active era's pitch and yaw limits. They use the
same grouped aiming as the beam handles. Rotation speed remains separate.

Published Debug and matched the installed gameDev EXE and DLL to the build.
The published reader returned 25 choices including the bulb, no warnings
and −90° to +90° for all four wide façade floodlight variants. Reopened
3200_7566_Palace of Soviet at 22 h with the saved INI unchanged. C3D
reported five of five lamps published and no missing bindings. No manual
slider or live file replacement check, test suite or game launch.

## Beam overlays and Workshop draft validation (2026-12-22)

Spot and flood guides project faces and edges directly from the beam
angles and reach. The retired whole-beam meshes are no longer required.
Mesh clipping and the no-shadows exception share the same drawing path.

The parser accepts a bare `--` separator and six numeric
`$COST_WORK_VEHICLE_STATION` coordinates split across lines. When a draft
prevents disabling the original, the dialog identifies the first blocker.

Published Debug and matched both gameDev files to the build. The unchanged
7566 Palace of Soviet draft went from 418 validation errors to zero with
five informational findings and no missing dependencies. Reopened it in
the installed editor. C3D reported one of one lamps published with zero
missing bindings. The visual check stopped before beam confirmation.
No save, game launch or test suite.

## Newly installed Workshop buildings (2026-12-22)

The browser supplements the launcher's inventory with installed items in
the game's Workshop folder and the libraries identified by the inventory.
It watches library timestamps between searches. Refresh rescans those
folders without rewriting the launcher's cache. Items marked as updating
or downloading stay excluded.

The gameDev catalogue returned no matches for `2067209720` before this
fix. The Debug build returned one openable Palace of Soviet before and
after invalidating the index, plus Palace of Soviet Museum under its
own ID. No test suite or game launch.

## Workshop ID search (2026-12-22)

The Workshop buildings and Workshop WIP tabs match full or partial IDs
from Steam, `$ITEM_ID` and numeric package folder names. Each building
in a pack shares the package's IDs.

Published Debug and verified that the installed gameDev EXE and DLL
matched the build. The standalone editor opened and rendered its first
C3D frame. No interactive search check, test suite or game launch.

## Installed fixture catalogue and blink timing (2026-12-22)

The editor uses the schema 2 catalogue, named mounting plates and the
installed Tiny strength setting. Free-standing poles stay upright. On
building-mounted fixtures, only the first emitter shines, as in worldLight.
The gallery includes a model-free bulb that saves as `$FIXTURE NONE`.
The limits are 256 lamps in total and 64 modeled fixtures per building.
Blink controls and the INI use seconds for cycle length, lit time and delay.
The preview converts them to Core's fractions.

Published Debug and checked the installed gameDev EXE and DLL against the
build. The local 8647 Headquarters opened at midnight and displayed a C3D
frame. The night material loaded and NativeViewer published all three
lights with zero missing bindings. No test suite or game launch. New bulb
placement and timing controls have not been exercised interactively.

## Blinking fixtures (2026-12-20)

The editor reads and preserves worldLight's `$BLINK` line and sends the
period, on fraction and phase to NativeViewer. Set the line in **Edit ini**.
The viewport requests a frame at each blink transition without resubmitting
the fixtures. The beam guides remain steady.

Published Debug and matched both installed gameDev editor files. Reopened
the local 8647 Headquarters with a C3D frame, night material and no missing
bindings. The eight cached shaders still use contract 3, so blinking and
illumination remain unverified. No tests or game launch.

## Beam width and reach (2026-12-20)

The beam guides and strength readout now use the era-adjusted strength
directly. Narrowing a beam slows the falloff within its existing reach.
This applies to both ordinary and far lights.

Published Debug, matched the installed gameDev editor EXE and DLL and
reopened the local 8647 Headquarters. The C3D frame loaded the night
material. The viewer rejected all eight cached contract 3 effects.
Illumination still needs a cache refresh. No tests or game launch.

## Far lights (2026-12-20)

The WorldLight panel reads `farlightMaxStrength` and edits `$FARLIGHT` on
any fixture. Toggling preserves each selected lamp's placement percentage.
The preview, reach readout and beam guides use the same 16 available slots
and apply ordinary limits to further lights without changing their flags.

Published Debug and matched the installed gameDev EXE and DLL to the build.
The local 8647 Headquarters reopened and displayed a C3D frame. Its night
material loaded. NativeViewer rejected the eight cached contract 3 shaders,
so illumination remains unverified. No tests or game launch.

## WorldLight mouse controls (2026-12-19)

The wheel rotates a light only during placement or a mount drag. With a
light selected, the wheel zooms and R still turns the base 90°. Clicking
the building or background clears the selection. Camera gestures preserve it.

Published Debug and checked the installed gameDev editor EXE and DLL against
the build. Reopened the local 8647 Headquarters. C3D displayed a frame with
both lamps and no missing bindings. No tests or game launch.

## WorldLight rotation preview and beam strength (2026-12-19)

Entering WorldLight clears selection and enables beam view. Test rotation
uses the active selection's signed speeds on full-swivel fixtures. It moves
the yaw joints and beam guides without editing the saved aim. Stopping or
leaving the panel restores the authored pose.

The reach readout and guide use Core's concentrated beam strength after
the fixture and era limits. The slider still edits a percentage. The editor
sends the unboosted strength to NativeViewer, which applies the gain once.

Published Debug and checked the installed gameDev editor and viewer against
their builds. The local 8647 Headquarters displayed a C3D frame at midnight
with two lamps and no missing bindings. Updated the existing expected beam
dimensions. No test suite, interactive checks or game launch.

## WorldLight placement and duplication (2026-12-19)

The last light touched owns the model preview and settings. Selected beams
stay visible. Only selected members of the active named group share sliders.
Duplicate light starts placement with the active fixture's settings and group.

During placement the wheel turns the base 5° per notch and R turns it 90°
around the contact normal, including on walls. Shift + wheel zooms. An unsupported face keeps
the moving preview with a red outline and the reason at the cursor. Only
a supported placement enters the document.

Published Debug and checked the installed gameDev editor EXE and DLL against
the build. Reopened the local 8647 Headquarters. The C3D frame at 24:00
reported both lamps and no missing bindings. No interaction tests or game
launch.

## Night windows and persistent WorldLight fixtures (2026-12-19)

The building preview stages the first skin's night material and optional
separate window mesh. WorldOverhaul mode supplies fixtures from the current
document across tabs. The WorldLight tab owns selection and aiming guides.
Strength remains a percentage of the installed size and era limits.
Only legacy shape-based lights go through the viewer's saved INI reader.

Published Debug and checked the installed gameDev editor and NativeViewer
against the builds. Reopened the local 8647 Headquarters at 24:00. The
Building tab showed illuminated windows. C3D reported the night material,
2 of 2 lamps published and no missing bindings. The current Core cache
declares contract 3. No test suite or game launch.

## One-click placement and beam reach (2026-12-19)

Click the map to place the building. A shortcut strip across the top shows
the keys for rotation, height, zoom and grid size. Alt + wheel resizes the
grid in 20 m steps. Its minimum accounts for twice the longer footprint
dimension and the offset of the model from its origin.

The Strength control shows unobstructed reach in metres. A wall clips
only the rays it intercepts, so the open part of the guide can grow as
strength increases. Very thin obstacles can fall between perimeter samples.

Published Debug, verified the installed gameDev editor executable and DLL
against the build and restarted with only the game root for normal menu
startup. Skipped tests and a visual walkthrough. The installed Core shader
cache still declares contract 2. The viewer requires contract 3 for actual
illumination. The editor draws the guides independently.

## Native zoom and placement shortcuts (2026-12-19)

The site picker moves the overhead camera and changes its field of view.
It uses the displayed camera for clicks, grid lines and placement guides.
R turns 90°, Ctrl + wheel turns 5° and Q/E lower and raise the site.
Shift gives 1° or 0.1 m steps. Page Down and Page Up still adjust height.

Published Debug, verified the installed gameDev files and reopened the
native medium cargo harbor. Startup logged a C3D frame and the existing
WorldLight shader rejection. Skipped tests and visual walkthrough.

## Building placement and independent light controls (2026-12-19)

The site picker loads an existing building before placement, follows the
cursor and locks the location on click. Turn, raise, lower or resize before
confirming. The preview uses the mean dry height of the rotated grid.
Harbor, extended land and mountain footprints are advisory. The saved site
keeps rotation and height offset while preserving authored coordinates.

WorldLight shows selectable numbered mounts and keeps other selected beams
visible. Only named groups link aiming. Each selected group or ungrouped
light has its own controls. Spot and flood guides stop across their full
width at the first contact with the visible mesh. The viewport publishes
the image together with its camera and separates navigation from light drags.

Published Debug and installed in gameDev with the rebuilt NativeViewer.
Verified the installed files and restarted the standalone editor. Skipped
tests and visual walkthrough at Martijn's request for rapid iteration.

## Direct WorldLight placement and group selection (2026-12-19)

The fixture follows the pointer over the building or dry terrain. Click to
place it immediately. Placement and panel edits use the editor undo history.
The enlarged light list has one group dropdown for assigning, moving and
creating groups. Secondary road and ground texture selection, worker guides
and footprint guides now belong to Connections.

Published Debug, installed with the updated NativeViewer in gameDev and
reopened the standalone Building Editor. Skipped tests and visual walkthrough
for rapid iteration. Earlier UI checks still reference the old Apply and
group buttons.

## Terrain and frosted viewer controls (2026-12-19)

Terrain in the bottom dock opens the map, building site and digging
controls. Leaving Terrain stops digging. Season and Time now sit beside
Era above the scene. The floating viewer panels blur the part of the
displayed frame beneath each one. The road preview stays unchanged.

Published Debug, installed in `gameDev/WorldOverhaul` and relaunched the
standalone editor. No tests or visual walkthrough were run.

## Viewer controls and Environment (2026-12-19)

The top of the viewer has three era buttons shared with WorldLight.
Clicking the active era again clears the selection and preserves the
existing eras-off state. The Environment menu contains the map, building
site, clock and season. The viewer controls and docks use the road
preview's translucent panels and button colours. The top row wraps on
narrower windows, with mesh tools and shader notices underneath.

Published Debug, installed in `gameDev/WorldOverhaul` and relaunched the
standalone editor. No tests or visual walkthrough were run.

## First save and site persistence (2026-12-19)

Choosing a map or moving a site stays in memory until a successful Save
or Save as. Reopening or reloading a building without saved state asks
for a fresh location. Existing local and WIP settings still update
automatically. Native and subscribed originals ignore preview locations
from older versions. The local copy takes the live settings on Save as.

Published Debug, installed in `gameDev/WorldOverhaul` and relaunched the
standalone editor. No tests or UI walkthrough were run.

## Viewport guides by tab (2026-12-19)

Buildings open in Building even when a routing file is present. Routing
owns vehicle bays, route points and roads. Connections owns connection
icons and paired rail links. WorldLight owns fixtures, light, beam guides
and mount markers. Switching tabs cancels active placement and keeps
hidden guides out of viewport picking, labels and keyboard edits.
Save as keeps the current tab.

Published Debug, installed in `gameDev/WorldOverhaul` and relaunched the
standalone editor. No tests or visual walkthrough were run.

## Building browser index and WorldOverhaul filter (2026-12-19)

The Open browser shares a session index between visits. Each source builds
once on demand or in the background after the first page. Searches, filters
and paging use the localised listing. Refresh rebuilds one source. Saving
invalidates the affected source, including a disabled original.

The type dropdown lists distinct building types across the selected source.
A 24 px WorldOverhaul badge and the second dropdown share the same flag.
The [per-building state](../building-editor.md#open-and-save-a-building)
stores `worldOverhaul_only` as yes or no plus browser metadata. Yes skips
reading the definition for the listing. Other entries use the name and
type scan to detect component directives and legacy WorldOverhaul tokens.

Reviewed the token contracts and installed examples. Published Debug into
`gameDev/WorldOverhaul` and relaunched the standalone editor. No tests,
UI walkthrough or performance measurements were run.

## Building types in Open building (2026-12-19)

The browser shows the building name and available type and subtype labels
beside the preview in all four sources. Multiple subtypes stay visible.
Search matches those labels as well as the existing names and model details.
The list reads the building directives during the existing name lookup and
leaves connection-specific type fields alone.

Published Debug, installed in `gameDev/WorldOverhaul` and relaunched the
standalone editor. Read installed definition examples. No automated tests
or live visual checks were run.

## Illustrated start and Escape menu (2026-12-19)

The seven buttons now use Sofia Morozova’s 256 px artwork from
`specialAgents/Design/Projects/launcher-start-menu-r01/exports/256`.
The editor embeds the illustrations under `assets/icons/building-menu`.
Each 300 × 72 row has a 60 px illustration and a live label. Short screens
use 60 or 48 px rows. All available actions use an olive face with a cream
illustration panel, a raised edge and a gold hover state. Pressing the button
darkens the gold. Disabled actions stay neutral. Save and Save as have distinct
illustrations. Share keeps its Coming soon caption and stays disabled.

Published Debug, installed in `gameDev/WorldOverhaul` and relaunched the
standalone editor. Reviewed the designer’s layout proof. No automated tests
or live visual checks were run.

One entry per phase, newest first. Each says what exists, how it was verified, and what is still
missing so the next phase knows where it starts.

## Saving, reopening and local copies (2026-12-19)

The editor remembers each building's map, site origin and size, era, season
and clock in versioned JSON under `WorldOverhaul/state/building_editor`.
The first interactive open asks for the map and site. The chosen site anchors
the authored origin. Environment changes save independently of the definition.

The menu, toolbar, shortcuts and unsaved changes prompt use the same save
rules. New buildings start with Save. Saved local and Workshop WIP objects
also have Save as. Native and subscribed buildings only have Save as. The name
is prefilled and Disable original starts checked. Only a complete local copy
can trigger the backup and addition of `$DISABLED` to the original INI.
Share remains disabled.

Edits, asset imports and legacy routing use a private working directory.
In-place saves check the project snapshot for conflicts. New copies package
models, materials, textures and sidecars in a four-digit numbered folder.
Incomplete copies stay under `buildingeditor/drafts` until ready to move to
`userbuildings`. See [Open and save a building](../building-editor.md#open-and-save-a-building).

Published Debug, installed the standalone editor and shared editor DLL into
`gameDev/WorldOverhaul` and relaunched the editor. Martijn requested rapid
iteration without tests. No save round trip or game launch was performed.

## Building site placement (2026-12-19)

Create new building now goes from the map picker to a vertical C3D view of
the whole 4 km square. The grid follows the pointer. The wheel zooms around
the pointer and a click places the site at the ground surface or waterline.
Building site opens the same map to move the site or resize the square
in place. Escape cancels. The initial square is 100 m across.

Site placement is local to the editing session. The renderer translates the
building, guides and camera together. The saved model and definition keep
their local coordinates. Debug build only, tests skipped for rapid iteration.

## Map menu and building browser (2026-12-19)

The standalone editor starts on its main screen with the menu open. Escape
brings it back. Create new building opens the map picker. Open building goes
straight to the browser. Cancelling either returns to the menu. Settings adjusts
view and snapping options for this session. Direct launches still open their
specified building.

The browser replaces the viewport while choosing a building. Sofia's four
source illustrations are embedded. The list uses packaged imagegui pictures
or native tool icons and reads building names from definitions and game text
tables. Native game alone offers multiple name languages. The initial selection
includes the game language and English. Search also matches internal IDs.

Native definitions now save in place with a first-save backup. Confirmed
model replacements update the selected type in the shared catalogue.
The Debug application and shared editor DLL were built on main and installed
in `gameDev`. The standalone editor was restarted. Tests and checks were
skipped. No game assets were edited during development.

## WorldLight selection and placement (2026-12-18)

Lights now appear as grouped icons. Each selected light has a numbered marker
on the building, a preview row and its own model picker. Placement uses the
building surface. Beam handles aim a group together. The sliders use the
installed WorldLight artwork and calculate strength per fixture and placement
era. A selection can be edited or removed in a single undo step.

The isolated win-x64 Release publication passed 47 offline checks with 32
fixture skips. The WorldLight UI check covered the modal picker, mixed beam
types, group selection, placement, aiming, undo and save/reopen. The same 17
unrelated failures remain in the 44 UI checks. A separate C3D run used the
installed viewer and a temporary copy of a substation. Screenshots are in
`build/building-editor/lamps-panel-1218/roof`. The current shader cache was
rejected, so the captures show beam guides without verified lamp illumination.
The installed EXE and DLL match the publication (`1B66F49F3979` and
`DE70F77E3FC0`). No game launch, shader change or building content edit.

## Rejected shader warning and lamp options (2026-12-18)

The editor shows a dismissible warning with recovery instructions when
NativeViewer reports a rejected world-light shader. The tooltip lists the
files. The lamp editor now reads and writes eleven fields including `$ROTATE`
and the bare `$NO_SHADOWS` flag. It previews the starting swivel and passes
the shadow choice to NativeViewer.

The isolated win-x64 Release build passed 47 offline checks with 32 fixture
skips. The WorldLight UI check passed including dismissal and the new fields.
The other 17 failures in the 44 UI checks matched the previous run. A separate
C3D check on a temporary substation copy showed one warning for the eight
rejected gameDev shaders. Capture in
`build/building-editor/contract3-1218/roof/pair.png`. Installed EXE and DLL
hashes match the publication (`0962D108ACBB` and `E0731FD19227`). No game
launch, cache rewrite or installed content edit. Contract 3 lighting still
needs a refreshed game cache for visual verification.

## WorldLight mounting, controls and era settings (2026-12-18)

The [WorldLight panel](../building-editor.md#worldlight) reads the installed
panel PNGs and reloads all six strength settings on entry. The preview can
carry the original placement percentage across eras. Selecting one lamp
automatically aims its group, by handle or typed turn. The group tiles edit
membership only. Drag the fixture image or mount marker to fit the base to
the building, including slopes. Placement checks the contact outline of the
preview variant against the model with 1 mm plane tolerance. Existing authored
mounts are checked when the mount or fixture changes. All nine lamp fields are
supported. Standalone `$TYPE_WORLDLIGHT.LIGHT` still uses **Edit ini**.

The isolated Windows x64 Release publication passed 47 offline checks with 32
fixture skips. The WorldLight UI check passed placement, rejected drops, undo,
era selection, grouping and aiming. The same 17 unrelated UI checks failed
as in the previous run on these fixtures (27 of 44 passed). A separate C3D
check using gameDev’s NativeViewer and a temporary copy of the small combined
substation loaded 15 fixtures and 60 variants. Both the thumbnail and marker
moved a lamp onto the roof. Captures are under
`build/building-editor/mounts-1218/roof`. The installed gameDev EXE and hosted
DLL match the publication (SHA-256 prefixes `BA3CD8C72FC6` and `3FEA81BA1F4D`).
NativeViewer stayed at `9FB8FA4B2E89`. No game launch or installed content
or settings changes.

## WorldLight beams and groups (2026-12-18)

The [WorldLight panel](../building-editor.md#aim-a-beam) draws the installed beam
and handle meshes over the displayed C3D frame. A drag previews the light and
turns the selected fixtures together, with mirrored swivel and per-fixture era
limits. The editor records one undo step for the changed `$TURN` fields and
leaves the mounts intact. **Groups** assigns or removes `$GROUP` for checked
lamps. The mounting update above supersedes temporary aim selections.

An isolated Windows x64 Release publication passed 47 offline checks with 32
fixture skips, including the beam placement examples and block edits. The
headless WorldLight check passed grouping, mirrored aiming, tilt, draft edits,
Escape, undo and ungrouping. The full UI run passed 27 of 44 checks. Its 17
failure messages matched the previous publication on the same fixtures.

A separate headless integration check used gameDev's NativeViewer, installed
fixture catalogue and a temporary copy of the small combined substation.
Day, night, spot, flood, point and 55° limit captures are under
`build/building-editor/beams-1218/substation`. The installed gameDev EXE and
hosted DLL matched the tested publication (SHA-256 prefixes `D5A175EAACD2`
and `38A925AC98FD`). NativeViewer stayed at `9FB8FA4B2E89`. No game launch
or changes to installed buildings, settings, shaders or catalogue data.

## Mounted WorldLight fixtures in the viewport (2026-12-17)

The [WorldLight panel](../building-editor.md#worldlight) previews valid drafts
as articulated models and lights attached to the staged building. The viewport
keeps other lamps in place during editing and tracks the selected era, clock,
undo, redo and removal. Day and Night use the same time control as Lighting &
season. The preview assumes power and applies the current size and era cap at
placement. A missing compatible building effect leaves the model visible and
reports the problem in the status bar.

The clean isolated Release publication passed 47 self-tests with 32 skips.
The headless suite passed 27 of 44 checks including the expanded WorldLight
check. The 17 failure messages exactly matched the previous publication on the
same test data. A separate headless run connected the editor to the hidden
C3D viewer using gameDev assets. A temporary copy of the electrical substation
showed a wall light and an unsaved roof spotlight. Day, Night, swivel, leaving
the panel, undo and redo frames are in
`build/building-editor/worldlight-1217-01/fixture-editor-native/ui`.

The installed gameDev EXE and hosted DLL matched the tested publication
(SHA-256 prefixes `BC153DAFFC22` and `CE2B389639D7`). The matching viewer is
described in [NativeViewer status](NativeViewer.md). No game launch or edits
to installed definitions, settings, catalogue entries or shaders.

## WorldLight authoring (2026-12-17)

**WorldLight** appears on the WorldOverhaul mode dock when the selected installation has
`bin/wo_worldlight.dll`. The shared editor reads local settings and per-era fixture metadata,
shows an image and a mount marker, and edits fixture-based lamp blocks in the building INI.
The [editor guide](../building-editor.md#worldlight) covers placement, limits, drafts and saving.
This feature does not render a mounted fixture or simulate illumination in NativeViewer.

An isolated Windows x64 Release publication passed 47 offline checks, with 32 fixture skips.
The headless editor read a copy of the gameDev catalogue and settings with 15 fixtures, 60 era
variants and no warnings. The new UI check exercised component visibility, shape-specific fields,
a mouse pick on a test mesh, era scaling, undo, redo, validation, Save, reopening and removal.
The suite passed 27 of 44 checks. Its 17 failures matched the unchanged 304a843 run on the same
isolated test data, including older control assumptions, unavailable game content and OBJ reload.
Logs and screenshots are under `build/building-editor/worldlight-1217-01`.

The `gameDev/WorldOverhaul` standalone EXE and hosted editor DLL match the publication by SHA-256
(`D3827C5CF16A` and `8A97FE016659` prefixes). The viewer, component files and game content
were unchanged. No interactive editor session or game launch was used for this check.

## Building lamp previews (2026-12-14)

The editor supplies the saved building INI path alongside its temporary
above-ground model so NativeViewer can find local world lights. This includes
named native definitions and custom `building.ini` files. Unsaved INI edits
are outside this preview path. The standalone EXE and hosted editor DLL were
built from an isolated snapshot and installed in `gameDev/WorldOverhaul`.
The offline self-test passed 45 checks with 32 fixture skips. The viewer
frame stream produced identical captures for a staged model with an explicit
definition, a sibling INI and the equivalent world coordinates. No interactive
editor session or game launch was used for this check.

## Infrastructure owns buildingGraph.dll (2026-12-13)

The shared editor loads graph API 3 from the selected game's `WorldOverhaul/include` on demand.
The standalone and hosted publications contain no graph DLL. The former API 1 binary and its
provenance have been removed from the launcher. Infrastructure reads and checks current XML,
converts the in-memory INI preview and supplies lane geometry. The editor retains document
support for older place-based XML and raw legacy records, including paired INI/XML saves.

The scoped Release builds passed the offline launcher and editor self-tests before sync
(45 editor checks passed, 32 fixture skips). The updater passed 176 checks. All 11 routing
checks passed with the Stable and Beta payloads and all three routing UI checks passed.
Compared with the previous editor, the same nine core checks on the two-floor fixture, eleven
on the DLL-only fixture and fifteen headless UI checks still fail outside routing.
The scoped build-script suite passed 22 checks. Logs are in
`_WODEV/build/building-editor/infra-api3-1213`.

Updated just `buildingEditor.exe` and `include/WorldOverhaul.BuildingEditor.dll` in gameDev.
The installed assembly read the two-floor example with 11 bays and seven lanes. The existing
Infrastructure DLL retained SHA-256 `867A3DC2629A334AF8A0A7283608BAFB50866B70552B184571F2A05257F78C75`.
No game launch or release publication.

## Editing legacy components in the viewer (2026-12-02)

The legacy viewer draws the loaded XML and lets users place road connections, vehicle bays
and route points on the building. The inspector moves endpoints, sets their heights, changes
types and waypoint scope, and removes individual components or selected bays. A selected
bay shows its assigned waypoints by number. Its numbered labels can be clicked even where
two points share coordinates.

On a writable copy of the 32-bay garage, the native editor placed a connection and a service
bay, moved the turn to 1.125 m, cancelled an unfinished placement and saved and reopened both
files. Selecting waypoint 6 from personal bay 5 exercised coincident-point picking.
The screenshot is in `WorldOverhaul_build/building-legacy-components/verification/run04`.
All routing checks passed. The full suites had the same six core and eleven UI failures as
the preceding build. The standalone editor and its managed assembly are deployed in Dev.

## Legacy graph creation on the Routing button (2026-12-02)

Clicking Routing reads an existing companion XML in place or creates `wo_legacy_graph.xml`
beside the saved definition. Opening a building alone performs discovery. The garage check
covered writable and read-only definitions, both filenames, and repeated clicks. The generated
XML matched the reference file and all four original INIs retained their hashes and timestamps.
Evidence is in `WorldOverhaul_build/building-routing-autograph/verification/run01`.
The routing checks passed in the Dev build. The full suites retained the previous six core
and eleven UI failures.

## Legacy building routing (2026-12-02)

The Routing workspace reads the native INI and the building's legacy XML, edits both vehicle
rules, doors, bays and ordered points, and saves the two files through the normal building
save. Record edits and source choices use the document's undo history. Disagreeing files
require an explicit INI or XML choice. Enhanced XML and older format-1 graphs have a separate
inspection view. The editor uses the shared buildingGraph DLL for both formats.

All 15 published legacy samples round-tripped. A native garage session saved and reopened a
reordered parking approach in an INI-only building, an INI/XML pair, and a package containing
both XML formats. The enhanced file retained its hash. See
`WorldOverhaul_build/building-legacy-routing/verification/run04` for the working copies and
screenshots. The bus end station viewport check is in the same build folder under `render-proof`.

## Routing multi-selection (2026-12-02)

The Routing viewport supports click and box selection across service stations
and parking bays. Shift adds and Ctrl toggles. The sidebar counts selected
bays and can trace their combined arrivals or departures. The mixed station
and garage UI check passed. A native capture from the 32-bay garage verifies
a three-bay selection in `WorldOverhaul_build/building-routing-multiselect`.
The full suites retain their previous 6 core and 17 UI failures.

## Paired garage aisles (2026-12-02)

The garage overview now shows two full-width one-way aisles with arrows from the
entry port at one end to the exit port at the other. The editor recognises a
straight through aisle when its paired ports and shared lane records cover the
whole length at a consistent width and elevation. Selecting a bay still shows
the graph's original arrival or departure path. The garage's 76 shared segments
cover two 48.5 m runs, each 3 m wide. The top-down comparison is in
`WorldOverhaul_build/building-shared-aisles`. The paired-aisle and routing UI checks passed.

## Routing visibility (2026-12-02)

Shared roads in the overview use red for incoming traffic and green for outgoing
traffic, at 82% opacity. Where both flows occupy the same pavement, longitudinal
bands keep each visible. The 32-bay garage has 38 shared segments for each flow.
Native screenshots of the garage are in `WorldOverhaul_build/building-lane-directions`.
The directional-surface, lane-classification, ramp and routing UI checks passed.

The Routing sidebar has four independent layer switches for lanes, routes, vehicle
bays, and entrances and exits. The master visibility switch preserves the current
combination. Bay selection and camera framing are retained while changing layers.
The installed build's garage fixture was used to verify the overview, routes hidden,
and a single arrival trace in the native viewer. Captures are in
`WorldOverhaul_build/building-graph-layers`. The expanded bay-inspection UI check
passed, with the full UI suite reproducing the previous 17 failures.

## Vehicle graph viewing (2026-12-01)

Shared roads appear in charcoal with ivory dashes. Terracotta lines show single-bay
approaches, and amber vehicle silhouettes show the parked heading. Clicking a bay or
choosing its number in Routing traces its permitted arriving or leaving routes and dims
the other bays. This uses the graph's directed segments and each bay's allowed entrances.
The 32-bay garages3 sample has 76 shared road segments and 128 bay-specific segments.
The overview and both directions for Parking 1 are captured in
`WorldOverhaul_build/building-graph-clarity/garage-*.png`.

The shared Building Editor discovers format 1 road-vehicle graphs beside the active INI.
Routing shows a read-only overlay on the native scene, with floor and ramp heights,
lane widths and direction, entry/exit ports, parked facing, a visibility toggle and Fit graph.
A valid graph can also frame a model-free building on the grid. A graph diagnostic
leaves a loadable building and its legacy road tools available.

The Dev standalone editor and launcher's shared editor assembly use the pinned x64 buildingGraph
DLL in `WorldOverhaul/include`. All 15 supplied XML files passed the reader and validator.
Both new self-tests passed. The full core and headless UI suites reproduced the previous
Dev build's 6 and 17 failures respectively. Native viewport captures of busstop, garages3, a
two-level ramp and a model-free graph are in `WorldOverhaul_build/building-graph-view-20261201/installed-captures`.

## Straight border island (2026-11-24)

**Start new building** and the **Terrain** selector offer a fourth site. Its
editable grassy plateau sits 50 m above the sea. The native border stripe
runs through the building origin to both shores, with eastern red-star emblems
on one side. The viewer uses the installed `border` and `border_east` materials
and meshes. The markings are preview scenery and follow excavations.

The Dev standalone chooser displayed all four photographs. Selecting Straight
border in the shared editor opened a blank draft and returned a native frame.
Native checks covered excavation, switching between sites, resizing and reset.
Screenshots and scene state are under
`WorldOverhaul_build/building-border-20261124`.

## Start new building (2026-11-19)

Standalone startup and the editor menu offer three clickable island photographs
captured in the native viewer. Choosing a site opens a model-free building with
the selected terrain. Explicit building paths still open directly. Draft imports
keep document edits and undo history, and the first save publishes the package
under `buildingeditor/userbuildings`.

Windows UI and native scene checks covered all three sites, keyboard selection,
existing buildings and cancellation with pending edits. The GLB import check also
saved and reopened a draft. Evidence is in
`WorldOverhaul_build/building-start-20261119/screen-validation` and
`WorldOverhaul_build/building-start-20261119/draft-import-check`.

## Four-kilometre island ocean (2026-11-19)

All three islands have a 4 × 4 km ocean. Water stays visible near the beach and
fades into the sky offshore. The plain, coastal and mountain building sites
retain their original elevations and editable terrain. The updated Dev editor
opened `two_floor_test` and displayed a native C3D frame. Shoreline and overview
captures are in `WorldOverhaul_build/building-ocean-20261119/run-114229-527334`.

## Island building sites (2026-11-19)

The three landscape options each have a 500 × 500 m level building area surrounded by
a bank, natural shoreline and sea. Water spans a 2 × 2 km square. The plain and mountain
sites are 50 m above sea level. The low coastal site is 4 m above water with a 300 m
straight beach. The mountain ridge rises southwest of the building, within the initial
camera view. The level area extends northeast to accommodate it.

The editor uses the building viewer's 6 km projection and screen rays for overlays and
picking. The standalone editor check retained the building, grid and selected roof from
the initial camera through a 2,850 m overview. A real click lowered the coastal ground
by 2.5 m and Reset restored it. Captures are under
`WorldOverhaul_build/building-islands-20261119/live-editor-harness/run-111915`.

## Landscape elevations and preview excavation (2026-11-19)

Grassy plain and Mountains place the building 50 m above sea level. Coastline places
it 4 m above water. All four edges show the terrain cross-section. The camera, building
meshes, grid and guides share the native building-site elevation for each preset.

Dig terrain lowers the working heightmap with a radius and depth in metres. Each preset
retains its edits during the preview session. Reset terrain restores the active preset.
Opening a new editor restores all three authored landscapes. Excavation is independent of
the building's definition, undo history and saved model.

The live editor test kept the selected mesh and camera framing through four preset switches.
A 2.5 m dig in the coastal site lowered the ground by 2.5 m, and Reset restored the 4 m site.
The document stayed clean. See `WorldOverhaul_build/building-terrain-edges-20261119/live-editor-harness/run-110240`.

## Initial selectable building landscapes (2026-11-19)

The toolbar beside Lighting & season selects Grassy plain, Coastline or Mountains. Each
landscape covers 500 × 500 m. The initial version placed all three building sites at 50 m.
Switching updates the existing native scene and preserves the active building, camera and
unsaved edits. Spring is the initial season.

The RelWithDebInfo standalone editor and shared helper are installed in the Dev copy. The
installed hashes match the staged pair. The editor selector was checked at window widths of
1100 and 1500 pixels. With the process-name startup block removed, the installed editor
opened two_floor_test and displayed a C3D frame while the retail game was running. Each
process loaded C3DDLL64.dll from its own game directory. Terrain captures and measurements are in
`WorldOverhaul_build/building-terrain-20261119/run-103403-919738`.

## Single C3D building viewport (2026-11-19)

Every interactive EditorWindow workspace uses the same native game renderer. The editor camera
drives C3D and picking. The helper publishes requested frames into a process-local named mapping.
Mesh edits, cuts, underground models, lighting, seasons and filled ground guides render in C3D.
Avalonia draws the authoring handles, wire guides, labels and controls over the captured frame.
Unrelated launcher asset thumbnails retain their OpenGL export path.

RelWithDebInfo editor and helper built, deployed and opened on two_floor_test in the Dev install.
Live checks selected upper_slab by clicking the roof, switched between Mesh and Connections,
lowered and restored the cut, and orbited the camera. Both solid and wireframe screenshot exports
succeeded. Hidden native checks exercised model replacement, rollback, resize and underground mode.
The headless UI suite returned the same 22 passes and 17 failures as the previous build.

Evidence under WorldOverhaul_build/building-native-editor-20261119: live-editor-harness/run-101145,
unified/solid.png, unified/wireframe.png. Previous installed binaries in backup/20261119-101334.

## Shared model import flow (2026-11-18)

- `Ui/ModelImportDialog` is the common NMF/OBJ/GLB picker and review window.
  OBJ explicitly asks for its Wavefront MTL; textures resolve beside that selected
  library. GLB uses included materials. Results are disposable temporary files.
- `Formats/Convert/ModelImportSession` owns inspection and conversion. Existing
  ModelConverter entry points delegate to it; building renderconfig installation
  stays separate. No Blender/Python/external source-tree runtime dependencies.
- OBJ material/group handling and shared MeshPreparation preserve seams, repair
  absent normals, deduplicate complete vertices and split at 65,534 vertices or
  72 skin bones per node. Source vertex mappings retain animation weights.
  Authored GLB tangents/handedness are retained; generated frames use the shared
  tangent implementation. OBJ explicit normal-map green follows its V flip.
- ImportMaterials uses one MtlWriter and DdsWriter: all-local diffuse/specular/
  normal DDS, full mip chains, selected MTL library, GLB factors and approximate
  metallic/roughness conversion. One final MTL $END follows all submaterials.
  Unsupported material features and generated-tangent approximation are listed.
- Rigid/skinned GLB TRS clips export matching NMF bindings and sampled NAF tracks.
  Morph/pointer/irrelevant-node channels, invalid binds and >4 influences reject
  affected clips with reasons. Dialog explicitly omits whole unsupported clips;
  static-only hosts explicitly import without animations. Game actions and
  playback timing are not inferred or wired into definitions automatically.
- Main/underground building import and launcher asset editors use the shared
  flow. Existing noninteractive conversion refuses unsupported animation instead
  of silently discarding it. OBJ fan triangulation remains unchanged.
- Optimized managed build: zero warnings/errors. Both managed DLL/PDB pairs
  deployed to tester/include; Stone tee road editor restarted. No tests/checks,
  UI import, native animation playback or rendering validation performed.
  Previous binaries: WorldOverhaul_build/shared-model-import-20261118/20261118-115422.

## Building description token silence (2026-09-24)

- `Problems.SilentInWorldOverhaul` now lists `$TOOLTIP_STR` beside `$CATEGORY_*`,
  `$VEHICLE_ROAD`, `$VEHICLE_GRAPH_NODE` and `$VEHICLE_GRAPH_EDGE`. The token is
  a WorldOverhaul building directive, so a converted building no longer shows an
  `unknown` Info finding for it; plain native mode still reports it as an
  unrecognised token, and no other rule, message or mode behaviour changed.
- `ProblemsTests.Problems` gained the matching pair of assertions (silent in
  WorldOverhaul mode, Info in Native mode) modelled on the existing
  `$VEHICLE_ROAD` case. Debug build of `WorldOverhaul.BuildingEditor` and
  `buildingEditor` is clean (0 warnings, 0 errors) and `--self-test` reports
  63/63 checks, 0 failed, 0 skipped, including `problems`.
- No deployment, launcher republish or live window check was performed by this
  change. Known adjacent gap, not touched here: `SilentInWorldOverhaul` covers
  the `$CATEGORY_` prefix but not the `$SUBCATEGORY_` / `$SUB_CATEGORY_` prefixes
  the Buildings scanner also accepts, so those still report `unknown` in
  WorldOverhaul mode.

## Fixes after phase 7 (2026-09-23)

- The camera did nothing in the real window: Avalonia's `OpenGlControlBase` draws through a child
  composition visual that hit-testing ignores, so `BuildingViewport` had no hit-testable area of
  its own. Presses, drags and wheel events fell through to the window, the control never took
  focus, and the movement keys never reached it; every headless check had raised events on the
  control directly, which bypasses hit-testing. `BuildingViewport.Render` now fills the control
  with a transparent rectangle (re-drawn on resize), so the orbit / pan / zoom gestures and the
  focus click work through the normal input path. `ui.viewport.input` drives the wheel, a
  right-button drag, a middle-button drag and a focusing click through the window's real input
  pipeline (`HeadlessWindowExtensions`); it failed before the fix and passes after it.
- `ViewportCamera.AllowBelowGround` suspends the ground rule; the viewport sets it with
  `ShowUnderground`, so the underground view lets the camera dive under the building (Q / pan
  down) and leaving the view lifts it back above ground. `camera` self-test covers both.
- Buttons swapped at the user's request: the right button (or left + Alt) orbits, the middle
  button pans; `ui.viewport.input` asserts the new assignment.
- Grass terrain: `BuildingViewport` draws an 8,000 m ground plane at y = 0 with the mesh program,
  textured with the game's grass tile (`EditorWindow.LoadGroundTextureAsync` decodes
  `media_soviet\tiles_normal\grass2.dds` on a worker thread into `BuildingViewport.GroundTexture`;
  flat green when the file is missing), repeated every 12 m and pushed back by a polygon offset
  so a floor lying on the ground (the fixture's slab, the grid) never flickers. Above ground it is
  drawn opaque before everything; in the underground view it is drawn after the model, blended at
  45 % without depth writes, so the soil is see-through and the underground model shows through
  it. The mesh shader gained `uAlpha` (1 for meshes). `--screenshot --underground` switches the
  view on and waits for the underground model, which is how the see-through soil was checked.
- Evidence (Debug build, 12:50): `--self-test` 59/59, `--ui-smoke-test` 32/32 including the
  swapped `ui.viewport.input`; `--screenshot` of the fixture shows the building on the tiled grass
  with the grid over it; `--screenshot --underground` of a temporary WIP copy of the fixture with a
  20x20x8 m box buried from -10 m to -2 m (`$UNDERGROUND_MESH_WORKSHOP box.nmf box.nmf.mtl`) shows
  the box through the soil. The copy was moved out of `media_soviet` afterwards. The launcher
  was redeployed with these changes at 12:55 (`build.ps1 -Deploy`, editor 59/59 inside) and
  `build.ps1` went green from the published single-file exe at 13:14 (95,248,403 bytes; 59/59,
  32/32, screenshot 819 colours).
- Layout round from the user's annotated screenshots (2026-09-23 afternoon): the Wire / Grid /
  Labels toggles and the Cut slider left the tool bar for small controls floating over the
  top-left corner of the 3D view (`EditorWindow.BuildViewStrip`, placed by
  `BuildingViewportHost.SetControls`, named `ViewStrip`; no background of their own so clicks
  beside them reach the viewport; 60 % of the view's height): the vertical Cut slider with its
  readout (∞ at the top) and the Wire / Grid / Labels toggles under it. A first version as a
  strip docked beside the viewport was rejected by the user ("inside the viewer, with a
  transparent background, and smaller"). The tools row lost the Connect
  underground toggle, the Import underground model… and Import model… buttons and the Rail:
  Direction / End of line controls at the user's request ("remove those controls"); Snap and the
  Underground toggle stay. `EditorWindow.ImportModel` and `ImportUndergroundAsync` remain as
  internal actions without a control (`ui.import.obj` calls the former directly); rail direction
  cycling, end-of-line mode and connect-underground have no UI entry point now (`ToolState` keeps
  the API). `ui.toggles` asserts the vertical slider and the strip's placement.
- Same afternoon, the user's third sketch: a second floating row along the top edge of the view
  (`EditorWindow.BuildViewTopRow`, named `ViewTopRow`): a **Snap** checkbox with a step dropdown
  (0.25 / 0.5 / 1 m, default 0.5 m; unchecked places freely, which replaces the old "0 m" entry;
  a reload or another building keeps the setting, which the old tools row lost), the Underground
  toggle and the toggle now labelled **Wireframe**. The palette strip's tools row is gone.
  Wireframe is a real wireframe now: the building is drawn as its edge lines only, so the ground
  and its far side show through (before, the solids were drawn under the edges and the toggle
  only added outlines). `--screenshot --wireframe` captures it (`EditorWindow.ShowWireframe`).
  `ui.toggles` asserts the row's placement, the label and the snap semantics; `ui.layout` the
  row's bounds. Evidence: 59/59, 32/32, the wireframe screenshot of the fixture (1552x1135 / 787
  colours, lines over grass), `build.ps1` green from the published exe at 13:54 (95,253,011
  bytes; 837 colours), the launcher redeployed 13:54 (`build.ps1 -Deploy`, editor 59/59 inside);
  the published editor was launched for the user afterwards.
- Fifth user round (2026-09-23, "the slider has to be much smaller and give it a transparent
  black background; the buttons in the top right are completely unreadable, use better colour
  schemes"), built by a DeepSeek worker under the fable-orchestrate loop (UI-R5, brief and report
  in `docs\agent-work\ui-rounds\`): both floating panels are `Border` cards now, translucent black
  (`#A0000000`, radius 4), themed by the new `Editor\Ui\OverlayTheme.cs`, which shadows the Fluent
  state-brush resource keys inside each card (ToggleButton, CheckBox and ComboBox in every state:
  translucent white controls with white text, the checked state in the palette accent `#C8D98A`
  with dark text, disabled dimmed) — the only way to reach the checked and disabled states, which
  a local Background / Foreground never colours. The left card takes 32 % of the view's height
  (`BuildingViewportHost.ControlsHeightShare`, clamped 150..320 px). `ui.toggles` asserts both
  cards' background (black, alpha 96..224) and the left card's height. Evidence: 59/59, 32/32
  (rerun by Fable), a capture of the live Debug window with the cards over the grass (scratchpad
  `ui5-review\live.png`), `build.ps1` green from the published exe at 14:35 (95,519,763 bytes; 837
  colours), the launcher redeployed 14:36 (`build.ps1 -Deploy`, editor 59/59 inside); the
  published editor launched for the user afterwards.
- Sixth user round, in progress (2026-09-23: "Remove all those controls" — the building name,
  Open ▾, Reload, Fit and the palette tabs — "Change the title to a bigger and better padded
  'WorldOverhaul Building Editor'. Start creating a number of icons / buttons for the top bar for
  mesh, building, connections, assembly, routing", then "Add Construction and menu as buttons, and
  have two same style but smaller buttons for undo and redo", "You can use openart to create the
  buttons, make sure they match the overall view of the editor, rectangular in form"). The nine
  button images come from OpenArt (GPT Image 2.5 Sunburst, 21:9 sheets at 2k; the second sheet
  image-to-image with the first as its style reference; three sheets at 210 credits each, one
  discarded for its wider buttons) and were cropped with `tools\topbar_icons\crop_buttons.py`
  (the white outside the rounded border flood-filled to transparent, the widest button scaled to
  192 px) into `Editor\assets\icons\topbar\*.png`: menu, mesh, building, connections, assembly,
  routing, construction (about 191x167 and 192x151) and undo, redo (112x105); the source sheets
  and the scripts sit in `tools\topbar_icons\` at the game root. The brief
  `docs\agent-work\ui-rounds\UI-R6-topbar-modes.md` (the title; a Menu image button whose flyout
  holds Open building…, Reload, Fit view and the WorldOverhaul / Native choice, which leaves the
  bar so it fits the 1100 px minimum width, with a `StatusMode` cell in the status bar; six image
  mode buttons with the palettes shown by mode and Construction scrolling the Outline to its
  category; image Undo / Redo; `ui.modes` + `ui.menu`, 34 checks) was built by the UI-R6 worker
  and accepted by Fable at 15:05: new `Editor\Ui\WorkspaceMode.cs` and `Editor\Ui\ImageButtons.cs`
  (transparent Button / ToggleButton faces with the PNG and a state overlay; the Fluent state
  brushes shadowed to transparent as `OverlayTheme` does), `EditorWindow.SetMode` /
  `SetEditorMode` / `MainMenu`, `PaletteRow` instead of the tabs, `ScrollOutlineToCategory`,
  `StatusMode`; `ui.fit` sends F through `KeyPressQwerty` (the three-argument `KeyPress` is
  obsolete in Avalonia 11.3.21). Evidence: build 0 warnings, 59/59, 34/34 (rerun by Fable), the
  smoke captures at both sizes and a live capture of the Debug window (scratchpad
  `ui6-review\live.png`). Published together with UI-R7 (below).
- Seventh user round, in progress (2026-09-23 14:50 and 15:1x: "Snap doesn't fit and underground
  doesn't work"; "F1 -> when grid is disabled -> enable grid; F1 -> when grid is enabled, but
  snapping disabled -> keep grid enabled, enable snapping; F1 -> disable grid; F3 -> toggle
  underground mode"): the Fluent CheckBox theme keeps its 20 px box in a 32 px top-aligned grid,
  so the 22 px checkbox cut the box's bottom off; the Underground toggle was disabled whenever the
  building had no `$UNDERGROUND_MESH_WORKSHOP`. Brief `docs\agent-work\ui-rounds\UI-R7-snap-underground.md`
  (checkbox 26 px with the label centred on the box, the toggle enabled for every loaded
  building and its state kept across loads, F1 as a three-state cycle grid -> grid + snap -> off,
  F3 for the underground view, both window-wide; `ui.keys`) was built by the UI-R7 worker and
  accepted at 15:18: the checkbox is 26 px with `VerticalContentAlignment = Top` and a 7 px top
  padding (the theme's box grid is now cut only in its empty margin), `UpdateUnderground` enables
  the toggle for every session and keeps its state (the load path re-applies it after `SnapStep`),
  `CycleGridAndSnap` and F3 sit in `OnKeyDown` before the viewport-focus guard; `ui.toggles`
  asserts the box lies inside the checkbox and the label centres on it, `ui.spatial.underground`
  the always-enabled toggle, `ui.keys` both keys through the headless window. Evidence: build 0
  warnings, 59/59, 35/35 (rerun by Fable), a zoomed live capture of the card (scratchpad
  `ui7-review\live-card-zoom.png`). UI-R6 and UI-R7 went out together: `build.ps1` green from
  the published exe at 15:19 (95,543,315 bytes; 879 colours), the launcher redeployed 15:19
  (`build.ps1 -Deploy`, editor 59/59 inside); the published editor launched for the user.
- Eighth user round (2026-09-23 15:1x: "Start already on the mesh controls. Add ability to
  click the model, displaying sizes along all three axis and give the ability to rotate the
  model and to scale the model", then "everything should be converted to nmf when it is opened
  and kept as nmf in the editor. So the scaling / rotation controls should work on any model"):
  brief `docs\agent-work\ui-rounds\UI-R8-mesh-controls.md`, built by the UI-R8 worker and
  accepted at 16:36. Mesh mode now picks a mesh with a left click (or a row of `MeshList`),
  draws its bounding box with the three axis sizes as labels, and the Mesh card (`MeshCard`)
  shows the mesh and model sizes along X, Y and Z, the vertex and triangle counts, and the
  whole-model transforms: rotate about a chosen axis by a given angle (`Rotate -` / `Rotate +`),
  uniform scale by a factor, "Fit size" (scale so one axis reaches a target length) and "Reset
  model". Transforms are about the model origin, previewed in memory (`SceneTransform`,
  `ModelEdit`, `BuildingScene.WithModel`) and never move building.ini objects; they dirty the
  window (title star, Save enabled). Save then writes the model back over the building's NMF
  through `NmfWriter.Write(SceneModel)` after copying the old file to `<name>.nmf.bak` (latest
  backup only; read-only native buildings refuse). The writer keeps every material range as its
  own sub-group and accepts odd triangle counts (always the `fromObj` layout), so any loaded
  model, converted or native-style, can be transformed and written. Evidence: build 0 warnings,
  63/63 (`transform.rotate/scale/writer/ranges`), 37/37 (`ui.mesh.select`, `ui.mesh.transform`),
  rerun by Fable; live captures of the Debug build (scratchpad `ui8-live-3..6.png`): clicking
  the upper slab selects it with the box and labels, Rotate + about Y swaps the model's X/Z
  extents to 44.80 / 36.00 m and dirties the title, Reset restores it. Publishing waits for the
  game to be closed (it was running at acceptance). Known: repeated rotations compound on the
  rotated model (each click rebuilds the current model, rounding included); the status bar's pick
  coordinates follow the user's locale (fixed in UI-R9). A launcher follow-up
  `L1-nmfdimensions.md` (the launcher's `NmfDimensions` must stop aligning the `fromObj`
  position stream to 4 bytes, which misreads odd triangle counts) stays queued.
- Ninth round (2026-09-23 15:25-18:50), from the user's messages "Snapping is not aligned
  correctly", "Move the routing button to the end of the row", "Add an Effects button", "Add an
  edit ini button", "Remove those tab controls", the Menu window ("open a new window on top with
  the usual controls"), "fix the labels button", "add an effects toggle under labels", then at
  18:15 "put the row of top buttons in the center of the viewer on the bottom" and at 18:24
  "put the undo / redo button aligned with the viewer, and make sure they are wired to ctrl z
  and ctrl y". Built as UI-R9 (DeepSeek worker, brief
  `docs\agent-work\ui-rounds\UI-R9-panels-by-mode.md`, one finishing resume after the turn
  cap) and UI-R9b (an Opus subagent, `UI-R9b-bottom-mode-bar.md`; the user moved coding from
  DeepSeek to Claude subagents at 18:13). What changed: the Snap checkbox's box is centred on
  its row (the Fluent template's 32 px box grid is re-centred on `TemplateApplied`); the Labels
  toggle acts at once and hides the world labels too; an Effects toggle (on by default) under
  Labels hides the particle-style markers (`ToolState.ShowEffects`, the switch for the later
  particle preview); `WorkspaceMode` gains Effects and EditIni; the Menu button and the eight
  mode buttons (Mesh, Building, Connections, Assembly, Construction, Effects, Edit ini, Routing)
  float in a translucent dock (`ModeDock`) at the bottom centre of the 3D view; the tool bar
  keeps the title, Undo / Redo aligned with the view's right edge and Save at the far right;
  Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z undo and redo from anywhere except inside a text box, which
  keeps its own undo; the side panel has no tab strip: one panel per mode (Meshes for Mesh,
  Text for Edit ini, Roads for Routing, the Outline over the Inspector for the rest, scrolled so
  the mode's category header is the first row) with the Problems dock ("Problems (n)") under
  every panel; the Menu button opens `MenuWindow` (380 px wide, sized to its content): Building
  (Create new building… disabled; Open saved / native / workshop building… open the Open dialog
  with that source preselected), Save (Save building; Save building as… and Upload to
  workshop… disabled, tooltip "Not available yet"), Editor (WorldOverhaul / Native mode radios,
  Reload, Fit view, Quit); a mode switch cancels an armed tool but keeps the selected directive
  (`ToolState.CancelTool`); the status bar's pick coordinates use the invariant culture.
  Evidence: build 0 warnings, 63/63, 37/37 (`ui.modes` over eight modes, `ui.layout` at
  1500x950 and 1100x700 with the dock and the Undo / Redo alignment, the rewritten `ui.menu`
  with a bounds check, `ui.toggles` with the alignment, Labels and Effects assertions,
  `ui.keys` with Ctrl+Z / Ctrl+Y from the viewport, a button and text boxes, `ui.open.dialog`
  with the initial source), rerun by Fable; live captures of the Debug build (scratchpad
  `ui9-live-*.png`, `ui9b-live-*.png`: the dock, the Menu window with every control visible,
  Effects mode with the header on top, Labels off and on at once, the Snap row zoomed).
  Published 18:50: `build.ps1` green from the published single-file exe (95,669,267 bytes;
  63/63, 37/37, screenshot 871 colours) and the editor launched for the user. The launcher was
  NOT redeployed yet (the game was running, and `build.ps1 -Deploy` copies the loader DLL and
  `bin\`): its embedded editor is still the UI-R7 build until the next `-Deploy`.
- Ninth round, addendum UI-R9c (2026-09-23 18:56-19:09), from the user's message "please make
  all buttons have the same amount of padding" (with a crop of the dock): the button faces are
  painted inside PNGs of different aspect ratios (1.144 to 1.297), so at 56 px tall the nine
  dock buttons were 64 to 73 px wide, with an extra 8 px gap after Menu. Now
  `ImageButtons.Button` / `Toggle` take an optional width (the image is then exactly
  width x height with `Stretch.Fill`; without it the aspect-derived width and `Stretch.Uniform`
  stay, as for Undo / Redo) and `BuildModeDock` builds all nine buttons as 68 x 56 boxes with
  one 4 px gap between every pair (the dock is 656 px wide and keeps at least 8 px inside the 3D
  view at the 1100 px minimum). Built by a Sonnet subagent in 6 min (brief
  `docs\agent-work\ui-rounds\UI-R9c-uniform-dock-buttons.md`, report `UI-R9c-report.md`).
  Evidence: build 0 warnings, 63/63, 37/37 (`ui.layout` now asserts equal widths, heights and
  eight equal gaps at both window sizes), rerun by Fable; live capture of the Debug build
  (scratchpad `ui9c-live-1.png`, `ui9c-dock-zoom.png`: nine equal boxes, no visible distortion
  of the faces). Published 19:09: `build.ps1` green from the published single-file exe
  (95,671,315 bytes; 63/63, 37/37, screenshot 871 colours) and the editor relaunched for the
  user. The launcher was rebuilt from this tree at 19:18 (`src_launcher\GuiInjector\build.ps1`, its
  self-test green) but not redeployed: `bin\workshopManager.dll` is locked by the running game
  and the hand copy of the launcher's own files was refused by the tool permission layer, so
  its embedded editor stays the UI-R7 build until `build.ps1 -Deploy` runs with the game closed.
- Tenth round, UI-R13 (2026-09-23 19:25-22:35), from the user's message "Can you make the
  overall look of the buildingeditor match the worldoverhaul gui?" (with a screenshot of the
  launcher). The launcher's design tokens now live in `Editor\Ui\EditorTheme.cs` (copied from
  `src_launcher\GuiInjector`: charcoal band #272B28, cream window #EFE8D8, cream panels #F8F3E8 with
  #CEC4AD borders, dark-red accent #9C352A / #FFF0D6, beige buttons #DFD8C6 / #353D30 /
  #B4AD96, dark olive #454C3C, inputs #FFFCF5 / #AAA18C, Segoe UI 14, Georgia for the title),
  and the editor sets its whole look itself (`EditorTheme.Apply(Window)` on every editor
  window; `EditorTheme.AppStyles()` in the standalone app) so it is identical standalone and
  inside the launcher. What changed: a 52 px charcoal tool bar with the WorldOverhaul logo
  (`Editor\assets\icons\brand\`, also the window icon), "Building Editor" in Georgia cream,
  Undo / Redo unchanged and an accent-red Save; a cream footer status bar with a top line; a
  cream side panel with each mode panel and the Problems dock on cream cards, section-header
  bands and the dark-olive selected row in the Outline, dark Add… / danger Remove, cream
  inputs with a red focus ring, the ini box in Consolas, error rows in the launcher's warning
  box; the Menu window, the Open dialog (source tab strip), the Add picker, the replace-model
  dialog and the unsaved-changes dialog (now Save / Discard / Cancel) themed; over the 3D view
  the floating cards keep the dark band colour at 90 % with beige toggles, red checked states
  and a red Cut slider, the mode dock's active button gets a red tint, armed palette buttons
  turn red, and the viewport labels sit on cream cards. Built by two subagents in parallel:
  UI-R13a (Opus, the real tree: shell, panels, dialogs, EditorControls helpers, `ui.theme`,
  README; 39 min) and UI-R13b (Sonnet, a tree copy merged by file copy: OverlayTheme,
  ImageButtons, the palette row, ViewportOverlay; 26 min); briefs and reports in
  `docs\agent-work\ui-rounds\UI-R13*.md`. Evidence: build 0 warnings, 63/63, 38/38
  (`ui.theme`: the window, tool bar, status bar and side panel brushes, the accent Save, the
  Menu window and Open dialog backgrounds, pixel checks of the band, a Problems card and the
  selected Outline row in the headless screenshots), rerun by Fable; live captures of the
  Debug build (scratchpad `ui13-live-1.png`, `ui13-live-menu.png`, `ui13-live-effects.png`).
  Published 22:35: `build.ps1` green from the published single-file exe (95,989,779 bytes;
  63/63, 38/38, screenshot 882 colours) and the editor relaunched for the user. Lessons: the
  headless Skia framebuffer is RGBA (read `locked.Format` before comparing pixels); the Fluent
  `ListBoxItem*` resource keys do not drive the row states, window-level styles on
  `ListBoxItem:selected` (the template's ContentPresenter) do; `TextBlock.Render` is sealed,
  so a label's card is a `Border` sibling at ZIndex -1; `--ui-smoke-test` has no `--game-root`
  and discovers the game root from the exe or the working directory, so a relocated tree copy
  must run it with the shell at the game root (follow-up: add the option). The launcher was
  rebuilt and redeployed at 22:38 (`src_launcher\GuiInjector\build.ps1 -Deploy` with the game and the
  launcher closed; its self-test green including the editor's 63/63; the previous launcher
  files are in the session scratchpad `UI13-launcher-backup\`), so the launcher-hosted editor
  has the new look too.
- Eleventh round, UI-R14 (2026-09-24 09:55-10:16), from the user's message "Add a "Storage"
  button to the bottom bar, same theme". A ninth mode, Storage, sits between Construction and
  Effects in the dock (Routing stays last); its icon `Editor\assets\icons\topbar\storage.png`
  (192x170: a warehouse shelf with three crates and an oil drum, caption "Storage") was
  generated on OpenArt from the same reference sheet as the other buttons
  (`tools\topbar_icons\sheet8.png`; the README there records the sheet and the crop command)
  and cropped with `crop_buttons.py`; all ten dock buttons are now 60 x 50 with 4 px gaps
  (648 px), so the dock still keeps 8 px inside the 3D view at the 1100 px minimum;
  `SetMode(Storage)` cancels the tool, shows the Building panel, hides the palette row and
  scrolls the Outline so the "Storage" category header (schema id `storage`) is the first row.
  Built by a Sonnet subagent in 13 min (brief `docs\agent-work\ui-rounds\UI-R14-storage-mode.md`,
  report `UI-R14-report.md`). Evidence: build 0 warnings, 63/63, 38/38 (`ui.modes` over nine
  modes with the Storage category at the top, `ui.layout` with ten uniform dock buttons),
  rerun by Fable; live captures of the Debug build (scratchpad `ui14-live-1.png`,
  `ui14-dock-zoom.png`, `ui14-live-storage.png`: Storage mode with the Outline scrolled to
  Storage). Published 10:16: `build.ps1` green from the published single-file exe (96,030,227
  bytes; 63/63, 38/38, screenshot 882 colours) and the editor relaunched for the user. The
  launcher was not redeployed (the game or the launcher was running), so its embedded editor
  is the UI-R13 build until the next `src_launcher\GuiInjector\build.ps1 -Deploy`.
- Twelfth round, UI-R15 (2026-09-24 10:25-11:10), from the user's crossed-out Mesh panel:
  "Two rows, one for a main mesh, one for a underground mesh. Both either have a "import
  model" when there is no mesh yet, and a "Replace model" when there is. Show the name of the
  mesh when loaded and the amount of nodes. If there is more then 1 node, offer a "Edit node"
  button. A simple information panel for the length / width / height of the mesh in meters,
  and the amount of polygons. Red when above 15000", corrected twice while the round ran
  ("Edit nodes. One button"; "when edit nodes is pressed, the labels turn on, and the nodes
  can be individually selected. Nothing else yet"). The Mesh panel is now two model rows and
  one info card (`Editor\Ui\EditorWindow.Mesh.cs`): "Main model" with the NMF file name, the
  node count and a dark "Import model…" / "Replace model…" button (the convert-on-open flow of
  phase 7), plus one "Edit nodes" toggle shown when the model has more than one node: on, the
  view labels turn on and a click in the view selects that node (highlight and size labels);
  off, or leaving Mesh mode, clears the selection. "Underground model" shows the file name,
  "N nodes" or "not found" in red, and its own Import / Replace button, which now also
  accepts .obj / .gltf / .glb and converts them beside the building
  (`EditorWindow.Underground.cs`; the node count is read from the declared NMF even when the
  view refuses the model). "Model size" lists Length (Z), Width (X), Height (Y) in metres to
  two decimals and the polygon count, red and bold above 15 000. The mesh list, the texture
  lines and the rotate / scale / reset controls are gone from the UI; `RotateModel`,
  `ScaleModel`, `ResetModel` and `SelectMesh` stay as code driven by `ui.mesh.transform` and
  `ui.mesh.select`. Built by an Opus subagent in about 40 min (brief
  `docs\agent-work\ui-rounds\UI-R15-model-rows.md` with its "Corrections" section, report
  `UI-R15-report.md`). Evidence: build 0 warnings, 63/63, 38/38 (TotalChecks unchanged),
  rerun by Fable (`scratchpad\ui15-review-verify.txt`); live captures of the Debug build
  (`ui15-mesh-panel.png`: Main model two_floor_test.nmf, 4 nodes, Replace model…, Edit nodes;
  Underground model, no model, Import model…; Model size 44.80 / 36.00 / 5.00 m, 360
  polygons; `ui15-nodes-view.png`: Edit nodes checked, labels on, upper_slab selected with its
  size labels after one posted click). Published 11:10: `build.ps1` green from the published
  single-file exe (96,040,467 bytes; 63/63, 38/38, screenshot 882 colours) and the editor
  relaunched for the user. The launcher was not redeployed (SOVIET64 was running), so its
  embedded editor is still the UI-R13 build. Not covered by a smoke check: the OBJ / glTF
  underground conversion branch (only the NMF path is exercised).
- Thirteenth round, UI-R16 (2026-09-24 11:15-11:43), from the user's message "Make main model
  and underground model two much more distinct blocks. Add an "Edit model" if there is a model
  loaded between replace model and edit nodes. Put the size per model, and add a smaller "Total
  polygons" counter under both panels", corrected once while the round ran ("NO. Replace model
  — Edit model — Edit nodes. 3 different buttons, the edit nodes button only visible when there
  are more then 1 nodes" — Fable had designed Edit model as a toggle that selects the whole
  model). The Mesh panel (`Editor\Ui\EditorWindow.Mesh.cs`) is now two of the launcher's
  dark-titled cards, "Main model" and "Underground model" (the Border names `MainModelRow` /
  `UndergroundModelRow` stay), each holding the file name, the node count, its own Length (Z) /
  Width (X) / Height (Y) row and polygon line (red + bold above 15 000), then its buttons: the
  main card `Replace model…` (dark) / `Edit model` (a plain cream button with NO action yet,
  shown whenever a model is loaded) / `Edit nodes` (unchanged from UI-R15, shown above one
  node); the underground card `Import model…` / `Replace model…`. The underground numbers come
  from the declared NMF through a small `ModelStats` record (`DeclaredModelStats` in
  `EditorWindow.Underground.cs`; the loaded model's numbers when the view accepted it). Under
  both cards a smaller muted line `Total polygons: N` (main + underground, red + bold above
  15 000). The old "Model size" card and the `Model*` control names are gone. Fable's own
  addition after the review: a card hides its node, size and polygon lines while it has no
  numbers, so the empty Underground card is just "no model" over its Import button. Built by an
  Opus subagent in about 18 min (brief `docs\agent-work\ui-rounds\UI-R16-model-blocks.md` with
  its "Corrections" section, report `UI-R16-report.md`). Evidence: build 0 warnings, 63/63,
  38/38 (TotalChecks unchanged), rerun by Fable (`scratchpad\ui16-review-verify.txt`), the
  Debug build captured live in Mesh mode (`ui16-mesh-panel.png`) and the published exe again
  after the collapse edit (`ui16-published-panel.png`). Published 11:42: `build.ps1` green from
  the published single-file exe (96,047,635 bytes; 63/63, 38/38, screenshot 882 colours) and
  the editor relaunched for the user. The publish also carries a change from another session
  that landed at 11:33 (`Problems.SilentInWorldOverhaul` lists `$TOOLTIP_STR`, see the entry at
  the top of this file). The launcher was not redeployed (SOVIET64 was running), so its
  embedded editor is still the UI-R13 build.
- Fourteenth round, UI-R17 (2026-09-24 11:40-11:56), from the user's message "remove those top
  submenu's" with the Connections and Assembly palette strips crossed out. The palette strip
  above the 3D view is gone in every mode: `BuildPaletteStrip`, `ShowPaletteRow`,
  `PopulateMarkerPalette`, `RefreshArmedHighlight`, `PaletteButton`, `IconImage` and their
  fields left `Editor\Ui\EditorWindow.Palettes.cs` (which keeps the Snap / Underground /
  Wireframe card), the viewport host now fills the whole column in `EditorWindow.cs`, and
  `OnToolChanged` only rebuilds the Roads panel. No replacement was added: the connection, bay
  and marker tools are armed only through `ToolState` (`ArmConnection` / `ArmAssembly` /
  `ArmMarker`, as the smoke tests do) until the user designs their new entry point; the icon
  assets and `ConnectionModel` / `AssemblyModel` stay. Built by an Opus subagent in 8 min
  (brief `docs\agent-work\ui-rounds\UI-R17-remove-palette-strip.md`, report
  `UI-R17-report.md`; its report records the marker-palette filtering rule the code no longer
  holds). Evidence: build 0 warnings, 63/63, 38/38 (TotalChecks unchanged: `ui.layout`,
  `ui.modes` and `ui.spatial.fixture` lost their palette assertions; `ui.modes` asserts no
  `PaletteRow` exists), rerun by Fable (`scratchpad\ui17-review-verify.txt`); live captures of
  the Debug build in Connections and Assembly mode (`ui17-top-connections.png`,
  `ui17-top-assembly.png`: nothing between the tool bar and the grass). Published 11:55:
  `build.ps1` green from the published single-file exe (96,145,939 bytes; 63/63, 38/38,
  screenshot 882 colours) and the editor relaunched for the user. Known leftovers: the
  `WorkspaceMode.cs` class comment still mentions a palette above the view;
  `PARKED-effects-content.md` planned an Effects palette in the removed row. The launcher was
  not redeployed (SOVIET64 was running), so its embedded editor is still the UI-R13 build.
- Fifteenth round, UI-R18 (2026-09-24 11:50-12:20), from the user's message "Generate buttons
  for move, scale and rotate. Make them appear at the center top of the viewer when edit nodes
  or edit model is clicked. Also, set labels off by default". The three button images were
  generated on OpenArt from the same reference sheet as the mode buttons
  (`tools\topbar_icons\sheet9.png`, cropped with `crop_buttons.py`; assets
  `Editor\assets\icons\topbar\move.png`, `scale.png`, `rotate.png`, 191-192 x 172). A new
  floating card `EditDock` (`EditorWindow.cs`, `BuildEditDock`, the same `OverlayTheme` card
  and 60 x 50 image-button boxes as the mode dock) sits 12 px below the top edge of the 3D
  view, horizontally centred, holding `ToolMove` / `ToolScale` / `ToolRotate` with empty
  click handlers; it is visible exactly while Edit nodes or Edit model is pressed
  (`RefreshEditDock`), and at the 1100 px minimum width `PlaceEditDock` drops it under the
  top-right Snap / Underground / Wireframe card instead of overlapping it. `EditModel` became
  a choice toggle like Edit nodes (`ModelEditing`, `SetModelEditing(bool)`) whose only effect
  is that dock (not exclusive with Edit nodes in this round; both go off when leaving Mesh
  mode or loading a building). The Labels toggle and `ViewportOverlay.ShowLabels` start off
  — which also hides the marker names until Labels or Edit nodes is pressed, since one flag
  gates every world label. Built by an Opus subagent in 21 min (brief
  `docs\agent-work\ui-rounds\UI-R18-edit-dock.md`, report `UI-R18-report.md`). Evidence:
  build 0 warnings, 63/63, 38/38 (TotalChecks unchanged: `ui.layout` checks the dock's bounds
  and the no-overlap rule at both window sizes, `ui.mesh.select` the toggle and the dock,
  `ui.open` / `ui.toggles` the Labels default), rerun by Fable
  (`scratchpad\ui18-review-verify.txt`); live captures of the Debug build
  (`ui18-top-mesh.png`: Labels off, no dock; `ui18-top-editmodel.png` /
  `ui18-panel-editmodel.png`: Edit model pressed, the dock with Move / Scale / Rotate at the
  top centre). Published 12:19: `build.ps1` green from the published single-file exe
  (96,153,619 bytes; 63/63, 38/38, screenshot 882 colours) and the editor relaunched for the
  user. The launcher was not redeployed (SOVIET64 was running), so its embedded editor is
  still the UI-R13 build.
- Sixteenth round, UI-R19 (2026-09-24 12:05-12:58), from the user's message with three
  Blender gizmo screenshots: "When edit model is selected, the three buttons should be used to
  be able to move, rotate or scale the entire mesh, using markers like blender uses (see
  examples). When edit nodes is selected, I want to be able to do the same with individual
  nodes. Always select move as default". The edit dock's Move / Scale / Rotate are exclusive
  image toggles now (`ActiveTool`, `SetTransformTool`), Move whenever Edit model or Edit
  nodes is switched on; those two toggles are exclusive too. The gizmo's target is the whole
  model about the world origin (the game's anchor, as `RotateModel` / `ScaleModel` assume)
  while Edit model is on, or the selected node about its bounds centre while Edit nodes is on
  and a node is selected. `ToolState` owns the gizmo (`Editor\Ui\ToolState.Gizmo.cs`, pure
  maths in `Editor\Viewport\GizmoMath.cs`): Blender-style shapes drawn as triangle ribbons in
  a new `OverlayBatch.Gizmo` layer with the depth test off (ANGLE ignores line widths), 100 px
  radius kept constant on screen, colours by role (X red, up blue, depth green, white view
  handles): Move = three arrows, three plane squares, a centre circle; Rotate = three axis
  rings inside a white view ring; Scale = three axis cubes, the plane squares, a white ring.
  Screen-space hover and hit test; a drag reports the whole transform relative to its start
  through `GizmoChanged(GizmoEdit)` (Preview / Commit / Cancel; a click that never moved is a
  Cancel), and the window applies it with the new
  `SceneTransform.Transform(model, matrix, meshIndex)` (one mesh or all; normals through the
  inverse transpose, so a non-uniform scale keeps them perpendicular) without refitting the
  camera; release commits and marks the building dirty (Save writes the NMF as before),
  Escape or a right press cancels, the Snap card snaps moves to its step, rotation to 5° and
  scale to 0.1. Sign rule the tests fixed: a counter-clockwise drag while looking down an axis
  that points toward the viewer is a positive right-handed rotation about it. Built by one
  Opus subagent in 35 min (brief `docs\agent-work\ui-rounds\UI-R19-transform-gizmo.md`,
  report `UI-R19-report.md` with eight small named deviations, e.g. the centre circle tested
  as a disc and the plane squares fixed on the positive side of their axes). Evidence: the
  subagent's build 0 warnings, 65/65 (new `transform.node` and `gizmo.math`) and 38/38
  (`ui.mesh.transform` drives every tool through the window's real input pipeline) — not
  rerun by Fable (user rule 12:40); live captures of the Debug build with Edit model on
  (`scratchpad\ui19-view-move.png`, `ui19-view-rotate.png`, `ui19-view-scale.png`: the three
  gizmos on the model's origin, the matching dock toggle lit). Published 12:58: `build.ps1`
  green from the published single-file exe (96,202,259 bytes; 65/65, 38/38, screenshot 882
  colours) and the editor relaunched for the user. Known gaps, on purpose: no undo of a
  transform (Reset stays API-only; Escape works only during a drag); every preview rebuilds the
  transformed meshes (a 15 000-triangle model may feel sticky); a whole-model move leaves the
  building.ini markers, connections and roads where they were; presses under the two docks
  never reach a handle. The launcher is a separate program now and is not redeployed (user
  12:50).
- Seventeenth round, UI-R20 (2026-09-24 13:10-14:11), from the user's message with a
  screenshot of the dead-square plate left behind by a whole-model move: "Make edit model move
  the building.ini objects along too. Also, let's add a transparant background little menu
  there that gives the option to manually change center coordinates when moving, length, width
  and height when scaling and degrees per axis when rotating. Also, when scaling, do scale
  "structural" things on the model, but do not scale game objects like connections, vehicle
  stations, routing points etc." The first round built by two Opus subagents at once, split by
  file ownership (UI-R20a, the pure half, in a scratchpad copy of the tree; UI-R20b, the UI
  half, in the real tree; the same contract block in both briefs; merged by copying seven
  files). What exists now: `Editor\Objects\SpatialTransform.cs` applies a whole-model matrix
  to the building.ini objects through the existing line writers — one rule table: a Move and a
  Rotate carry connections, dead squares and strips, every marker kind and the `$VEHICLE_ROAD`
  points (the graph block is regenerated); a Scale carries only the dead squares and strips
  (the user's sentence taken literally); rotations that are not multiples of 90° write the
  enclosing rectangle for squares and rect markers; a box marker's rotation field turns with
  the building in the overlay's own convention. `EditHistory` entries carry the model before
  and after (`UndoStep` / `RedoStep`), `EditorSession.Preview` / `EndPreview` show a transient
  document while a drag runs, and every committed transform — gizmo drag or typed field, model
  or node — is ONE undo entry that puts the model and the ini objects back together (Undo /
  Redo restore the model without re-framing the camera). The translucent `TransformPanel`
  (`Editor\Ui\EditorWindow.Transform.cs`, `EditorTheme.OverlayCardTranslucent`) sits 12 px right
  of the Cut column while the gizmo has a target: Center X / Y / Z for Move, Size Length /
  Width / Height for Scale, Rotation X° / Y° / Z° for Rotate; Enter or focus loss commits, an
  invalid value gets a red border, a focused field is never overwritten by a preview. The
  rotation fields are ABSOLUTE per the user's correction of 13:35 ("keep those values
  absolute, only reset them after saving the file"): Euler XYZ degrees of an orientation kept
  per model / mesh instance in `Editor\Ui\ModelOrientation.cs`, restored by undo / redo /
  Reset by instance, zeroed only by a save. Briefs `docs\agent-work\ui-rounds\UI-R20a-spatial-transform.md`
  and `UI-R20b-transform-panel.md` (with the correction), reports `UI-R20a-report.md` and
  `UI-R20b-report.md`. Evidence: R20a's build 0 warnings and 66/66 (new `spatial.transform`,
  `history` extended); R20b's build 0 warnings, 66/66 and 39/39 (new `ui.mesh.panel`,
  `ui.mesh.transform` and `ui.layout` extended; one smoke fix — `AimAt` keeps the gizmo clear
  of the headless "no 3D preview" banner, which swallows presses over the view centre); Fable's
  one review fix on R20a (the box yaw sign); live captures of the Debug build
  (`scratchpad\ui20-panel-move.png`, `ui20-panel-scale.png`, `ui20-view-rotated.png` — the
  plate and the road decal turned with the building after a typed Y° of 90, `ui20-view-undone2.png`
  — two undos put the model, the plate, the decal and the fields back). Published 14:11:
  `build.ps1` green from the published single-file exe (96,280,595 bytes; 66/66, 39/39,
  screenshot 882 colours) and the editor relaunched for the user (a dirty editor is closed
  too since the user's instruction of 13:35). Known gaps, on purpose: the document preview
  runs `SpatialTransform.Apply` (graph regeneration included) on every pointer move, no
  throttle; the enclosing-rectangle rule is lossy for odd angles; a Scale leaves connections,
  stations and roads where they were; `ResetModel` stays outside the history and leaves the
  ini objects where they are; `RotateModel` / `ScaleModel` bypass `CommitTransform`; the
  headless banner is still hit-testable.
- Eighteenth round, UI-R21 (2026-09-24 14:20-15:40), from the user's message "Swap building and
  mesh buttons from place / Set the origin on bottom, so 0,0,0 means the building is both
  centered and on the floor / Make up the last of the three coordinates" and, sent to the running
  subagent ten minutes later, "Also, when moving, make sure that a building mesh cannot be moved
  underground, and when scaling z, only scale the upwards direction". One Opus subagent in the
  real tree (brief `docs\agent-work\ui-rounds\UI-R21-origin-and-axes.md` with its Addition
  section, report `UI-R21-report.md`). What exists now: the dock reads Menu, Building, Mesh,
  Connections, … (one insertion swap in `BuildModeDock`). A target's ORIGIN is the bottom centre
  of its bounding box (`EditorWindow.Transform.cs` `OriginOf`): the gizmo sits on it, Rotate turns
  and Scale scales about it, for the whole model and for a node alike, so a scaled building keeps
  standing on its floor with its footprint centred. The transform panel's Move row is "Origin"
  X / Y / Z in Blender's order — X across, Y depth (file Z), Z up (file Y) LAST — through
  `ToShown` / `ToFile`, which swap the last two components and flip no sign, so 0 / 0 / 0 reads
  "centred on the world origin and standing on the floor" and typing Z = 0 lifts a sunken model
  onto the floor. The Rotation fields are the Euler triple in that shown order, applied about X,
  then the depth axis, then the vertical last (`ModelOrientation.FromEuler` =
  Concatenate(Rx, R_fileZ, R_fileY); `ToEuler` is its exact inverse with the derivation in the
  file; the gimbal case is a ±90° roll about the depth axis, so a quarter turn about the vertical
  reads back exactly). The node highlight's three size labels are named X / Y / Z in the shown
  order, and Fable put them on the edges they measure (`ToolState.BuildLabels`). The floor rule:
  `GizmoTarget.MaxDown` = max(0, min Y of the target's box) clamps every Move drag's vertical
  after the snap (`MoveGizmoDrag`), so a drag stops exactly on the floor (a fully clamped drag is
  a Cancel: no entry, no dirty flag) and a model the file already has partly underground cannot
  go down at all; a typed Origin Z below the floor is refused with the red border; scaling needed
  no rule — with the pivot at the bottom every vertical scale grows upward. Fable's own fix after
  the live capture: the panel's numbers are right-aligned by the text layout
  (`TextAlignment.Right`) instead of `HorizontalContentAlignment`, because the text presenter
  kept the width measured for a narrower value and a wider one set later ("0.00" → "44.80" on a
  Move → Scale switch) was clipped by the box's right border — present since R20. Evidence: the
  subagent's Debug build 0 warnings and 39/39 (`ui.modes` order; `ui.mesh.transform` bottom-centre
  pivot, floor clamps on the model and on node 2, upward white-ring scale; `ui.mesh.panel` Origin
  row, Z = 0 lift, Y along file Z, the Euler round trip, the refused −1, the upward Height); live
  captures of the Debug build (`scratchpad\ui21-dock.png` — Building before Mesh;
  `ui21-view-move.png` / `ui21-view-rotate.png` / `ui21-view-scale.png` — the gizmos on the
  fixture's bottom centre, the Origin row 0.00 / −1.90 / −0.40 with −0.40 the file's sunken
  bottom; `ui21-view-nodes.png` — upper_slab's labels X 36.00 m along its X edge, Y 34.30 m along
  its depth edge, Z 0.40 m up its corner, Origin Z 3.60 = the slab's bottom;
  `ui21-zoom-scale-fixed.png` — "44.80" no longer clipped). Published 15:39: `build.ps1` green
  from the published single-file exe (96,291,859 bytes; 66/66, 39/39, screenshot 882 colours),
  the user's dirty editor closed per the 13:35 rule and the editor relaunched for the user
  (`scratchpad\ui21-publish.txt`). Known gaps, on purpose: the floor
  rule is about the bounding box, not the geometry (a foundation stub holds the whole building
  up; a turned model's box is larger); rotations are not clamped, so a roll can push a corner
  below zero and the model then cannot be dragged down (undo or a typed Origin Z gets it back);
  a fully clamped drag gives no feedback; a depth or X turn moves the origin, so retyping 0
  restores the extents but not the position; a whole-model Scale now grows the dead squares
  about the model's footprint centre; `RotateModel` / `ScaleModel` (API-only) keep the world
  origin.
- Nineteenth round, UI-R22 (2026-09-24 16:25-16:50), from the user's message "Let's allow
  rotating the entire mesh only on the floor plane". One Opus subagent (brief
  `docs\agent-work\ui-rounds\UI-R22-floor-plane-rotation.md`, report `UI-R22-report.md`; 16 min,
  green first time). What exists now: `GizmoTarget.YawOnly`, set for the whole-model target
  only. The model's Rotate gizmo is the one horizontal blue ring about the vertical through its
  origin — `AddRotateShapes` adds only the file-Y ring and no white view ring, so the hover, the
  hit test and `GizmoHandles` offer exactly "Y" and nothing can tilt the building; a node keeps
  its three rings and the white ring ("the entire mesh" read as the whole model). The panel's
  Rotation row shows Z° alone for the model (its X° and Y° are 0 by construction; the two rows are
  hidden, label and field, and Move / Scale show all three again; `CommitTransformField` refuses
  the hidden rows) and X° / Y° / Z° for a node. Fable's own fix after the live capture: the panel
  body's grid drops to two row definitions while a single row shows, because a collapsed row
  still counts for `RowSpacing` and left the lone Z° row 8 px lower under its caption than a
  first row sits. Evidence: build 0 warnings, 39/39 (`ui.mesh.transform`: exactly one model
  handle "Y", four on a node; `ui.mesh.panel`: the Z°-only row, the hidden rows reading 0.0
  through every turn, Move / Scale restoring the rows, the Euler round trip moved to node 2);
  live captures of the Debug build (`scratchpad\ui22-view-model.png` — the single blue ring on
  the fixture's bottom centre with the Z° row; `ui22-view-node.png` — upper_slab with four rings
  and three fields; `ui22-panel-model.png` after the row fix — Z° at the height of a first row).
  Published 16:49: `build.ps1` green from the published single-file exe (96,296,467 bytes; 66/66,
  39/39, screenshot 882 colours) and the editor relaunched for the user
  (`scratchpad\ui22-publish.txt`).
  Known gaps, on purpose: a node can still be rolled about X or the depth axis, which can dip a
  corner below zero; the model's ring degenerates edge-on and the white fallback ring is gone for
  it (orbit up, or type Z°); a press where the removed rings used to be falls through to the
  viewport.

## Phase 7: model import by conversion (2026-09-23)

The editor now imports a model file — a Wavefront OBJ, or a glTF `.gltf` / binary `.glb` — by
converting it into the building's own NMF format, so the file loads through the one NMF reader.
P7-T1 ported `obj_to_nmf.py` into `Editor\Formats\Convert` and wired it into the open flow and the
command line; P7-T2 added a glTF/GLB reader on top of the same writer and converter.

What exists:

- `Editor\Formats\Convert` — `ObjReader` (one vertex per corner, fan from the last corner, V-flip,
  negative indices, UTF-8-with-replacement, a default `Object` name), `GltfReader` (SharpGLTF.Core
  1.0.7: one mesh per node primitive, world transforms baked into vertices with inverse-transpose
  normals, node name → mesh name → `Node{index}` with `_2`/`_3` for duplicates, triangle strips and
  fans expanded to lists, points/lines skipped, a base-colour texture decoded via the caller's
  `decodeBytes`/`decodeImage` seams, else the base-colour factor), `NmfWriter` (a `fromObj`
  NMF with vertex flags 0x4013A, double math throughout and float casts only at write), `DdsWriter`
  (DXT1/DXT5 with a full mip chain), `MtlWriter` and `ModelConverter` (NMF + MTL + DDS + a
  rewritten `renderconfig.ini`; `ConvertGltf` mirrors `ConvertObj` and writes a solid-colour DDS
  when a material has no texture).
- `Editor\Sources\BuildingSources.cs` — a writable folder with no `renderconfig.ini` but exactly
  one OBJ is listed as openable and tagged "converts on open".
- `Editor\Sources\BuildingStore.cs` — `LoadCore` converts that OBJ before the load; `LocationOf`
  marks such a folder openable.
- `Editor\Ui\EditorWindow.cs` / `EditorWindow.Palettes.cs` — the **Import model…** tools-row
  button (disabled for native buildings), the `PickModelFile` seam, and a `DecodeImage` /
  `DecodeBytes` pair that feeds the converter via Avalonia's PNG/JPG/BMP decode.
- `App\Program.cs` — `--convert <model> <folder>` accepting `.obj`/`.gltf`/`.glb`, which converts
  and prints the NMF's SHA-256 (no image decoder here, so glTF textures fall back to the
  base-colour factor with a warning).

How it was verified:

- `dotnet build` of both projects (Debug and Release): 0 warnings, 0 errors.
- `--self-test`: 57/57 checks pass, including `convert.python-identity` (12/12 byte-identical to
  the Python writer), `convert.official-tolerance` (matching=9, known-stale plaza=1,
  unexplained=0) and `convert.dds` (DXT1 round-trip MAE 0.30/255, DXT5 alpha MAE 3.41/255, both
  under the 8/255 limit).
- `--ui-smoke-test`: 31/31 checks pass, the new `ui.import.obj` writing a quad OBJ and converting
  it through the Import model… button (NMF/MTL/renderconfig appear in the folder).
- `--convert <fixture obj> <temp folder>` exits 0 and prints the NMF SHA-256
  50e41c1b8e61a9fab3a4f34c9d854035a9a5198a4f7d21706d54fa2ae9c9a65c (matching the fixture).
- Worker (P7-T2): `dotnet build` of both projects (Debug and Release) 0 warnings, 0 errors;
  `--self-test` 59/59 with the new `convert.gltf` (a synthetic GLB with a translated+rotated node
  and a two-primitive node bakes positions within 1e-5, warns "has 2 primitives", round-trips
  through `NmfReader`; a textured glTF writes `<stem>_texmat.dds` and a solid-colour
  `<stem>_solid.dds` plus an MTL naming both) and `convert.gltf-vs-obj` (the fixture GLB and OBJ
  agree on the same four node names and bounds within 1e-4, matched by name because the glTF
  exporter orders nodes differently from the OBJ); `dotnet restore --locked-mode` succeeds on both
  projects with `SharpGLTF.Core 1.0.7` in each `packages.lock.json`; the single-file publish
  still produces exactly one file (`buildingEditor.exe`).
- Review fixes (Fable, after P7-T2): convert-on-open still called `ConvertObj` on the folder's
  lone model, so a folder holding a GLB failed with "contains no faces"; `BuildingStore.Load` /
  `LoadCore` gained the `decodeBytes` seam and dispatch through `ModelConverter.Convert`
  (`EditorWindow` passes both decoders). `GltfReader` flips the triangle winding of a node whose
  world transform mirrors (negative determinant) so the writer's per-triangle planes keep
  agreeing with the baked normals, and re-normalises baked normals (a stretched node); the
  solid-colour DDS for a texture-less material stores the linear base-colour factor sRGB-encoded
  (what a glTF viewer shows and what a diffuse DDS holds); the per-material DDS name goes through
  `SafeFileStem` (invalid characters and whitespace become `_`); `DecodeTexture` prefers the
  bytes SharpGLTF already holds over the recorded source path. `convert.gltf` covers the mirrored
  node, the unit normal, the sRGB block and the safe stem.
- Gate (Fable, 2026-09-23 10:20-10:27): locked restores of both projects succeed; `build.ps1`
  green from the published exe (95,241,235 bytes; 59/59 with `convert.gltf`, `convert.gltf-vs-obj`
  and `convert.python-identity` 12/12; 31/31; screenshot 93 colours); `--convert` of
  `Editor\Tests\fixtures\two_floor_test_src.glb` yields the same four mesh names, vertex and
  triangle counts and bounds (difference 0) as the OBJ conversion, every sampled vertex
  coinciding; a `workshop_wip` folder holding only `building.ini` + the GLB converts on open
  (identical NMF) and renders through `--screenshot`; a GLB with an embedded 16x16 PNG (red and
  blue halves, built with SharpGLTF) converts on open through the editor's Avalonia decoder into
  a 16x16 DXT1 whose pixels read back (222,28,33) and (33,28,222) and shows on the slab. The
  launcher was rebuilt and redeployed afterwards (`src_launcher\GuiInjector\build.ps1 -Deploy`, 10:24;
  `include\SharpGLTF.Core.dll` shipped; deployed `--self-test` and `--ui-smoke-test` green).
- Review fixes (Fable, after P7-T1): the DXT1 encoder inverted every block whose principal-axis
  high end packed below its low end (the endpoint-swap path XOR-ed indices that were already
  found against the swapped palette: MAE 67/255 on such blocks, invisible on the near-uniform
  fixture texture); the indices are now taken as found and equal endpoints map every pixel to
  index 0; `convert.dds` gained a swap-path checkerboard. The game material is written as
  `<stem>.nmf.mtl` (`ModelConverter.GameMaterialName`) so it never replaces Blender's Wavefront
  `<stem>.mtl` beside the OBJ (convert-on-open used to overwrite it, and a later re-export would
  have handed the game a Wavefront file). `map_Kd` paths resolve like exporters write them
  (relative to the OBJ, absolute, or by file name beside the OBJ: `FindTexture`) instead of
  failing the whole conversion through `PathGuard`; a DDS already in the building folder is
  referenced in place (repeated imports stay idempotent); a folder outside media_soviet (a
  subscribed workshop item) gets `$TEXTURE_MTL 0 <file>` instead of a `..` path
  (`TextureReference`, `MtlWriter` `BesideMtl`); an OBJ without any `usemtl` gets one material
  named after the stem so the NMF's material table is never empty. Tests cover each.
- Gate (Fable, 2026-09-23 09:15-09:20): `build.ps1` green from the published exe (94,617,530
  bytes; 57/57 with `convert.python-identity` 12/12, `convert.official-tolerance` 9 + 1 stale +
  0 unexplained, `convert.launcher` 12/12, `convert.dds` MAE 0.30 / 3.41; 31/31; screenshot 93
  colours); `buildingEditor.exe --convert` of `WorldOverhaul\assets\two_floor_test\two_floor_test_src.obj`
  is byte-identical to the reference `two_floor_test.nmf` (58,052 bytes) and to the deployed
  fixture's NMF; a `workshop_wip` folder holding only `building.ini` + the OBJ/MTL opens through
  `--building … --screenshot` (convert-on-open: the NMF, `.nmf.mtl` and `renderconfig.ini` appear,
  the Wavefront MTL survives, the NMF is identical, the screenshot shows the untextured building
  with its road decal).

Known limits:

- The known-stale plaza sample pair stays excluded (its NMF was written by an older converter, so
  byte identity against it would be wrong); `nmf.samples` documents it.
- Blender's OBJ export writes no `map_Kd` unless the material carries an image texture, so the
  fixture converts with `blankdiffuse.dds`; the textured look needs the texture assigned in
  Blender (or the DDS placed in the folder and named in the Wavefront MTL).
- `--convert` from the command line has no image decoder (no Avalonia platform), so PNG/JPG
  textures fall back to `blankdiffuse.dds` there with a warning; the editor window decodes them.
- DDS re-encoding is lossy by design (DXT block compression), so image bytes are compared with a
  mean-absolute-error tolerance, not byte identity.
- glTF: `--convert` decodes no images, so a textured glTF gets its base-colour factor there (the
  editor window decodes embedded and external PNG/JPG/BMP); a glTF without a NORMAL stream writes
  zero normals, like an OBJ without `vn`; animations, skins, morph targets and glTF tangents are
  ignored; the fixture GLB carries no texture (the Blender material has no image), so the
  embedded-texture path is proven by synthetic GLBs, not by the fixture.

## Phase 6: launcher integration (2026-09-23)

The launcher now owns a Building editor page and opens the editor as a separate resizable window.
P6-T1 added the launcher page, the environment hand-off and the closing guard.

What exists:

- `Editor\Ui\EditorWindow.cs` — the `EditorWindow(EditorEnvironment environment, BuildingLocation
  initial)` constructor (the `initial` location is required), the `Location` accessor, the
  `EditorLog.Sink` override when the environment supplies a log, and `TryCloseAsync()`: a clean
  session closes immediately; a dirty session shows the discard dialog and only closes on
  confirmation.
- `Editor\Sources\BuildingSources.cs` — `BuildingSources(EditorEnvironment environment,
  string? workshopContentRoot = null)` honours a non-null `WorkshopItems` result (the launcher's
  live Steam list) over the cache read, with a hint naming the launcher's list.
- The launcher's `GuiInjector` project references `WorldOverhaul.BuildingEditor.csproj`; its
  Building editor page builds the `EditorEnvironment` from the game root, the live-or-cached Steam
  inventory and the session log, then shows the Open dialog and reuses the one editor window.
- The web tool is retired. Everything the editor or the mod needs has moved out of
  `tools\nmf_viewer` into this workspace: the building.ini schema generators and their research
  inputs to `tools\building_schema` (they write the two JSONs that
  `Editor\assets\building_editor\` embeds; `tools\building_schema\README.md` records how to run
  them and how to check the embedded copy), the vehicle graph contract to
  `VEHICLE_GRAPH_FORMAT.md` beside `Editor\Roads`, and the OBJ + official-NMF sample pairs to
  `Editor\Tests\fixtures\samples\samples` and `...\samples_material`, where `nmf.samples` walks
  them and pairs each NMF with the OBJ beside it (the phase 7 writer's byte-identity oracle).
  The folder itself was moved to `tools\_retired\nmf_viewer` after this bundle, never deleted;
  the only mentions left outside it are historical ones in `docs\agent-work` and this file.

How it was verified:

- Worker (P6-T1): `dotnet build` of both projects with 0 warnings and 0 errors; injector
  `--self-test` running `BuildingEditorTests.Run(gameRoot)` (48/48) and the 16-entry menu check;
  `--ui-smoke-test` with six native UI pages and the editor-window reuse check.
- Review fixes (Fable, after P6-T1): the launcher posts its second `Close()` through the
  dispatcher instead of re-entering it from inside its own `Closing` handler (a clean editor
  closes synchronously); the editor window gets `Name = "BuildingEditorWindow"` and its `Closed`
  event clears the launcher's field and records `Location` as the last opened building;
  `EditorEnvironment`'s `WorkshopItems` and `Log` default to null; the editor's
  `packages.lock.json` keeps its `net8.0/win-x64` section (the worker's RID-less build had
  dropped it); the launcher page test also checks the window name, the cleared field after a
  close, and that closing the launcher closes a clean editor first.
- Gate (Fable, 2026-09-23 07:28-07:33): the editor's `build.ps1` green from the published
  single file (94,541,754 bytes; 48/48, 30/30, screenshot 93 colours); the launcher's `build.ps1`
  (Debug) publishes `include\WorldOverhaul.BuildingEditor.dll` and its published `--self-test`
  passes (the editor's 48/48 inside, then the launcher's 13-check line); the published
  `--ui-smoke-test` passes against the dev root (older `navigation.ini`: the entry is inserted
  in memory between Workshop and Settings) and against a temp root carrying the shipped release
  `navigation.ini` (same sidebar order); through the built library a launcher item list of 15
  items lists 20 workshop buildings with the "from the launcher's Steam list" hint, one item
  lists that item's 6, an empty list 0, and a null result falls back to the cache file (20);
  `build.ps1 -Deploy` then put the launcher in `WorldOverhaul\` (the previous files are backed
  up in the session scratchpad) and the deployed `worldOverhaul.exe --self-test` passes.
- Worker (P6-T2): both generators run from `tools\building_schema` and `compare_embedded.py`
  reports the re-embedded JSONs identical (23,410 / 16,333 lines); `--self-test` 48/48 with
  `nmf.samples` parsing 12 sample NMFs (10 against their OBJ twins) from the fixtures, and
  47/48 + 1 skipped with the fixtures absent; `verify_samples.py` unchanged (9 matching, 1
  known stale).
- Gate (Fable, after P6-T2, 2026-09-23 07:53-07:56): `tools\nmf_viewer` moved to
  `tools\_retired\nmf_viewer` (106 files, nothing deleted); own generator runs and
  `compare_embedded.py` identical; `build.ps1` green from the published exe after the move
  (48/48, 30/30, screenshot 93 colours); the `nmf_viewer` grep over the game root finds only the
  retirement notes, the launch configs and the historical agent-work documents. The 13 sample
  DDS textures (10 MB, read by no check) were not kept in the fixtures; the retired folder
  still holds them. The Editor csproj now sets `RuntimeIdentifiers` win-x64 so a RID-less
  `dotnet run` no longer drops the `net8.0/win-x64` target from `Editor\packages.lock.json`.
  The regenerated schema differs from the 2026-09-18 embed only in four `usage` counts (one
  building fewer on disk), the `generated` date and the two research paths; the deployed
  launcher keeps the 2026-09-18 copy until the phase 7 rebuild.

Known limits:

- The launcher-close path with a dirty editor (discard dialog first) is covered by review and
  by the editor's own dirty-close checks, not by a headless launcher check (the page test opens
  a building that cannot load, so its session is never dirty).
- `EditorLog.Sink` stays pointed at the launcher's session log for the rest of the launcher
  process; the standalone log file is not written in integrated mode.
- Closing the launcher while it is busy still asks the editor first; a confirmed discard closes
  the editor before the "wait for the current operation" status appears (the brief's order).
- The workshop list stays read-only from the launcher's inventory; import is phase 7.

## Phase 5: opening any building (2026-09-23)

The editor can now open any building from four sources through an Open dialog, and directly from
the command line. P5-T1 added the listing sources, the dialog and the open path.

What exists:

- `Editor\Sources\BuildingSources.cs` — the four-source lister with the web tool's rules: natural
  sort, 60 per page, substring search over name and detail, newest first for editor/WIP, and a
  five-minute cache for native/workshop. `NaturalComparer`/`NaturalKey` split on digit runs with a
  `long` fallback (workshop item IDs exceed `int.MaxValue`).
- `Editor\Sources\WorkshopInventory.cs` — reads the launcher's Steam inventory cache (AppId
  784150) with `IsInstalled` (state bit 4 set, 8/16/32 clear) and a 32 MiB cap.
- `Editor\Sources\WorkshopConfig.cs` — the `workshopconfig.ini` parser (`$ITEM_*`,
  `$OBJECT_BUILDING`, `$TYPE_BUILDING`), ported from the launcher's tokeniser (quotes, comments,
  NUL and 1 MiB cap).
- `Editor\Ui\OpenBuildingDialog.cs` — the Open dialog: four source buttons, a 150 ms debounced
  search, a `${shown} of ${total}` count, paged list rows with "read-only"/"no model" tags and a
  "Show N more" button; listing runs on `Task.Run` with per-request cancellation.
- `Editor\Ui\EditorWindow.cs` — the `EditorWindow(BuildingLocation, gameRoot, workshopCachePath)`
  constructor, the **Open ▾** tool-bar button, the title/status showing name + source, and
  `OpenLocationAsync` (dirty check then swap). Native buildings load via
  `BuildingStore.Load(location)` from the synthesised `$TYPE` block and are read-only.
- `App\Program.cs` — `--native <name>` and `--workshop-cache <file>`.

How it was verified:

- `dotnet build` of both projects (Debug): 0 warnings, 0 errors.
- `--self-test`: 48/48 checks pass (six `sources.*` suites added over the phase-4 42).
- `--ui-smoke-test`: 30/30 checks pass (four `ui.open.*` checks added over the phase-4 26).
- Fable's phase 5 gate (2026-09-23 06:51): `build.ps1` green from the published exe (48/48,
  30/30, screenshot 1552x1056 / 93 colours); `--native bus_endstation_big --screenshot` exits 0
  (1552x1056, 123 colours: the textured station, its road decal, bays and markers); on this
  machine the sources list 488 native (0 disabled), 20 workshop entries from the cache (five
  building items: 1 + 1 + 3 + 6 + 9 objects) and the same 20 through the scan fallback with its
  hint, 8 editor and 2 WIP entries.

Review fixes (Fable, after P5-T1): the Open dialog highlights the active source button (the
Roads tab's armed colours) and exposes `CurrentSource`; the workshopconfig parser no longer
swallows the next key when a `$OBJECT_BUILDING` line has no value.

Known limits (later phases):

- The workshop list comes from the launcher's cache; launcher integration (phase 6) and import
  (phase 7) are out of scope.
- A failed open (an unreadable model behind an openable row) leaves the previous session active
  under the new building's title; the status bar names the failure.
- The dialog's buttons are exercised by code review only; the smoke test drives `LoadPageAsync`
  and the window's open path.

## Phase 4: vehicle roads (2026-09-23)

WorldOverhaul mode can now draw, select and edit vehicle roads. P4-T1 built the roads/graph layer
as pure code; P4-T2 wired it into the viewport with road tools, snapping, an overlay, a Roads tab
and a HUD.

What exists:

- `Editor\Roads` — `RoadModel` (`$VEHICLE_ROAD` parse/write, geometry, crossings, junctions),
  `GraphModel` (generated graph block, validation), `RoadsAnalysis` (problems adapter + `Commit`
  that resolves crossings and rewrites the graph).
- `Editor\Ui\ToolState.Roads.cs` — the road tools over the document: `ArmRoadTool(Select/Road/
  Curve)`, `SnapAt` (junction/connection/bay/split/free with the 14 px/9 px radii and the
  reachability gate), `SketchClick` (start/corner/end), `CommitRoadRow`, `FlipSelectedRoad`,
  `StraightenSelectedRoad`, `RemoveSelectedRoad`, `RegenerateGraph`, drags and the wheel lift with
  a 350 ms commit flush.
- `Editor\Viewport\OverlayBatch` road content — road ribbons, lane edges with chevrons, node discs
  with port rings and drop lines, selected-road handles, the sketch preview and the snap ring, plus
  road/node/edge labels.
- `Editor\Ui\EditorWindow.Roads.cs` — the Roads side-panel tab (tool buttons, options row, editable
  road cards, problems list, generated-graph note + rewrite button), visible in WorldOverhaul mode
  only.
- `Editor\Tests\UiSmokeTests.cs` — eight `ui.roads.*` checks (tools, draw, curve, snap, edit,
  panel, remove, save) alongside the existing `ui.*` / `ui.spatial.*` / `ui.edit.*` checks.

How it was verified:

- `dotnet build` of both projects (Debug and Release): 0 warnings, 0 errors.
- `--self-test`: 42/42 checks pass (the seven `roads.*` suites added over the phase-3 35).
- `--ui-smoke-test artifacts\ui`: 26/26 checks pass.
- `--screenshot artifacts\phase4.png --building artifacts\road-fixture`: exits 0 (1552x1056, 100
  distinct colours), showing the road ribbon, the two lanes with chevrons, the port discs and the
  U-turn over the fixture.

Review fixes (Fable, after P4-T2): the first road and the graph block used to be inserted right
before the file's closing `end`, which in a file that closes a last `$TEXT_CAPTION` with that same
`end` (the fixture, and the shipped files) put them inside the caption's block, so the caption
reported "must end with end" and Save was refused; `GraphModel.AppendIndex` now inserts before
such a directive, so the caption and the `end` stay last (`roads.block` and `ui.roads.save` assert
it, and `ui.roads.save` no longer splices the fixture by hand). The Roads tab's Select button now
returns to the ordinary pick/drag tool instead of leaving the sketch tool armed, and `ui.roads.edit`
drags a road's end handle through the pointer path (the end moves, the graph is rewritten on
release).

Known limits:

- A drag of a road end is two undo steps (the move, then the graph rewrite on release).
- No roads for other buildings (phase 5).

## Phase 3: spatial objects and viewport tools (2026-09-23)

The viewport now shows and edits the building's spatial objects. P3-T1 built the spatial layer as
pure code over the document; P3-T2 wired it into the viewport with a tool state, overlay layers,
palettes and an underground view.

What exists:

- `Editor\Objects` — `SpatialSpec`, `MarkerModel` (markers, bays, caption polylines), `ConnectionModel`
  (roads and rail pairing with spacing/crossing rules), `AssemblyModel` (dead squares and strips),
  `SnapRules`, `UndergroundMesh` and `BuildingStore.LoadUnderground`/`ImportModelFiles`.
- `Editor\Ui\ToolState.cs` — the `IViewportInputHandler` that arms a palette button and turns
  clicks into placement, drags into edits, and holds the selection; arm/disarm, copy sideways,
  wheel lift, Delete/Escape and the rail direction/end-of-line controls.
- `Editor\Viewport\OverlayBatch.cs` (plus the render pass) — ground quads, decals, lines and drag
  handles drawn over the model.
- `Editor\Ui\EditorWindow.Palettes.cs` — the palette strip between the tool bar and the viewport:
  a tools row (snap, Underground, Connect underground, Import underground model…, rail controls)
  over a tabbed row of the connection, bay/strip and marker palettes, each a wrapping row of icon
  buttons.
- `Editor\Ui\EditorWindow.Underground.cs` — the Underground view toggle (enabled only when the
  document holds `$UNDERGROUND_MESH_WORKSHOP`) and the import button, which copies a chosen
  NMF/MTL into the building folder (asking before replacing) and rewrites the declaration; a
  missing model file is reported in the status bar.
- `Editor\Tests\UiSmokeTests.cs` — six `ui.spatial.*` checks (fixture census, place + copy + drag
  + lift + delete + undo, connection spacing, assembly edit, save, underground) alongside the
  existing `ui.*` and `ui.edit.*` checks.

How it was verified:

- `dotnet build` of both projects: 0 warnings, 0 errors.
- `--self-test`: 35/35 checks pass (the seven `objects.*` suites added over the phase-2 28).
- `--ui-smoke-test artifacts\ui`: 18/18 checks pass and write four captures
  (`building-editor.png`, `building-editor-1100x700.png`, `spatial-after-place.png`,
  `spatial-after-copy.png`).
- `--screenshot artifacts\phase3.png`: exits 0 (1552x1056, 93 distinct colours), showing the road
  decal and the dead square over the fixture.

Known limits (later phases):

- No roads (phase 4), no other buildings (phase 5), no model export (phase 7).
- Only `building.ini` and the imported underground NMF/MTL are written into the building folder,
  and only for writable buildings.
- The Markers palette (43 buttons over 14 styles) wraps tall, so at the 1100x700 minimum size it
  shrinks the viewport below 350 px; the viewport floor is asserted against the default Connections
  tab.

## Phase 2: editing (2026-09-22)

The fixed building can now be edited and saved from the window. P2-T1 built the pure document
layer; P2-T2 wired it to the UI.

What exists:

- `Editor\Document` — the `building.ini` model (text, document, schema, typed values, edit
  history, problems) and the atomic save, ported behaviour-for-behaviour from the web tool.
- `Editor\Ui\EditorSession.cs` — the editing session: document/history/schema/mode/problems/
  selection, dirty/writable state, `Apply`/`Undo`/`Redo`/`Save`/`ReplaceText`.
- `Editor\Ui\EditorWindow.Outline.cs` — a searchable Outline grouped by schema category with
  required (★) / typical (·) hints, an error marker, an add picker and Remove.
- `Editor\Ui\EditorWindow.Inspector.cs` — typed field and block-row editors for the selected
  directive (bool01 → checkbox, node → node-name combo, int/float → validated text, enum →
  editable combo, else text; repeat blocks get Add/Remove rows).
- `Editor\Ui\EditorWindow.Problems.cs` — the Problems tab, ordered Error/Warning/Info then line,
  with a click-to-select.
- `Editor\Ui\EditorWindow.Text.cs` — the Text tab is editable when writable and re-parses after a
  300 ms debounce.
- `Editor\Ui\EditorWindow.cs` — tool-bar Undo/Redo/Save (Ctrl+Z/Y/S), a `*` dirty marker in the
  title, `Save` enabled only when dirty + writable + no errors, a read-only status note, the
  Native | WorldOverhaul mode switch, and an unsaved-changes dialog on close.

How it was verified:

- `dotnet build` of both projects: 0 warnings, 0 errors.
- `--self-test`: 28/28 checks pass (the document layer's 10 suites plus the 17 phase-1 checks).
- `--ui-smoke-test artifacts\ui`: 12/12 checks pass — the six phase-1 `ui.*` checks plus six new
  `ui.edit.*` checks (name edit in Inspector, add `$WORKERS_NEEDED`, Text-tab re-parse, Problems +
  Save disable on error, save-touches-one-line / no-op / conflict, close-asks-before-discarding).
  The smoke test copies the fixture into a throwaway temp game root and edits/saves there, so it
  never writes into the game.

Known limits (later phases):

- No spatial objects in the viewport yet (phase 3), no roads (phase 4), no other buildings
  (phase 5).

## Phase 1: one building on screen (2026-09-22)

A native (C#/Avalonia) replacement for the browser `nmf_viewer`. Phase 1 loads one building from
disk and shows everything it found on screen; nothing writes to the game.

What exists:

- `Editor\Formats` — the NMF reader (both `fromObj` and native `B3DMH` layouts, one walk, no size
  word trusted), MTL materials, DDS decoding and `renderconfig.ini`.
- `Editor\Sources` — game-root discovery, `PathGuard` and the `BuildingStore`.
- `Editor\Viewport` — `Bounds3`, ray picking, screen projection, the OpenGL `BuildingViewport`
  with its overlay and `ViewportCamera`.
- `Editor\Ui` — shared `EditorControls` (buttons/toggles/sliders/cards) and the `EditorWindow`
  shell: tool bar (name, Reload, Fit, Wire/Grid/Labels toggles, Cut slider, Native/WorldOverhaul
  radio pair), viewport host left, tabbed side panel right (Outline, Inspector, Problems, Text,
  Meshes), status bar underneath.
- `App` — the Avalonia host and the `--screenshot` / `--ui-smoke-test` entry points.
- `build.ps1` — publishes a single-file `buildingEditor.exe` into the launcher's folder, runs the
  published binary's `--self-test`, its `--ui-smoke-test`, and a screenshot, and fails on any
  failure.

How it was verified:

- `dotnet build` of both projects: 0 warnings, 0 errors.
- `--self-test`: 17/17 checks pass, including a walk of all 612 native NMF files under
  `media_soviet\buildings` (none fail to parse).
- `--ui-smoke-test`: 6/6 UI checks pass headlessly with real Skia drawing and write two real
  screenshots (`building-editor.png` at 1500x950 and `building-editor-1100x700.png` at 1100x700).
- `--screenshot`: captures one OpenGL frame of the fixture.

Known limits:

- Read-only: no editing, saving, palettes, Open dialog, decals or markers yet.
- The side panel's Outline, Inspector and Problems tabs are placeholders; Text and Meshes are
  populated but read-only.
- The Native/WorldOverhaul radio pair has no behaviour yet (phase 2 wires it to the editor mode;
  phase 4 uses the mode for the road tools).
- The viewport's "no 3D preview" banner is armed by a `DispatcherTimer`, which cannot be observed
  in a raw headless session (timers never fire there); the smoke test asserts the armed state
  rather than the banner text.
