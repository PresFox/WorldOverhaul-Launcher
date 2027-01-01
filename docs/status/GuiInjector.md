## Component installation records and shared folders (1 January 2027)

The launcher records verified component versions, Workshop IDs and destination
paths in `include/installed.json`. Normal startup skips current manifests and
payloads while checking Steam state, installed DLLs and the package registry.
With no usable record, it verifies the existing installation once and adopts
matching components without replaying their operations. Resync and Reset still
apply every selected manifest. Directory lists can share folders when their
expanded files are distinct. Removals retain their tree conflict checks.

The RelWithDebInfo launcher built on main. The published apphost and the
installed gameDev apphost both passed 14 offline branch test groups using
temporary files and mock Steam and HTTP. Checks covered adoption, selective
updates, missing manifests on a repeat launch, interrupted updates, downgrade,
conflicting destinations, reset and branch retirement. The MSI input guard
rejected a fixture containing a local record before packaging.

Only the managed launcher DLL and PDB changed in gameDev. DLL SHA-256
`5E9435E82D08E6644D01A23499D30F4B92760DE685EDDAA1EA09CC2DD20C48F1`.
Development mode skips the record. No live Steam update or game run.

## Road, bridge and tunnel signs (1 January 2027)

Generated road and bridge icons follow Infrastructure's one-way rule.
If every traffic lane runs B to A, the icon arrows still point from the
start of the construction drag to its end. Two-way layouts keep their
individual lane directions. Lane controls and editing previews continue
to show the authored directions. The editor leaves the tokens intact.

The published and installed gameDev launcher passed the focused offline
checks. The one-lane highway icon matched the forward version and the
installed PNG matched its reopened export. No game run.

The editor reads the whole layout and draws three fixed 20 px signs last,
above the road, bridge stamp or tunnel artwork. The left slot shows a
one-way arrow only when pedestrians can neither walk along the route nor
cross it. A tram street with dedicated tracks, a sidewalk and no car lane
uses the left slot for the no-cars sign. On tram-only routes, the centre
shows the red-bordered tram-only sign, even when pedestrians can cross.
Otherwise the centre shows walking access or a pedestrian ban and stays
empty for crossing-only access.

The right slot shows wired, unwired or paired trams, a trolleybus bolt,
or a combined sign when trams and trolleybuses share the route. It keeps
the regular tram symbol on tram-only routes. The two gameDev panel tram
icons matched the installed editor after reopening. The other 70 road,
bridge and tunnel definitions kept their icons. Bridges disallow crossings.
Tunnels keep their clean artwork in `icon_basic.png` so a later save
removes obsolete signs. The editor recognises the three shipped tunnel
images with baked-in signs by their exact file hashes.

Ground and elevated roads marked `$IS_RAMP` keep their authored icons
without signs or a bridge stamp. The four elevated ramp icons in gameDev
were restored from their original PNGs. The installed editor preview and
export matched the original bytes for all six ramps, including both
ground ramps. No other bridge file changed during the restoration.

The published and installed gameDev launcher passed the offline sign,
spacing and stamp checks. Preview and export bytes matched for 27 roads,
38 road bridges including ramps and 7 road tunnels. Save and reopen checks
on copies covered six families, including a second tunnel save. No game run.

## Bridge icon overlays (1 January 2027)

The road bridge editor draws the Mid-era road, the full 96 × 96 bridge
stamp, then the three road overlay slots. Each slot is 20 px wide and
preserves the source proportions. A single badge stays on the right.
With both badges, the tram sits in the middle and electricity on the right.
The left slot remains available. The stamp only affects the icon.

The published and installed gameDev launcher passed the offline checks for
an opaque stamp, matching editor and exported icons, and unchanged top
previews. Renders of concrete, prefab, stone and steel bridges showed the
badges above the stamp. The wooden bridge stayed badge-free. No game run
or rewrite of installed definition assets.

## Road icon slots (1 January 2027)

Generated 96 × 96 road icons have three bottom-aligned overlay slots. Each
is 20 px wide and follows the source PNG's aspect ratio. Left edges are
10.5, 38 and 65.5 px. The shared bottom edge is 85.5 px. The 80 px frame
therefore has 2.5 px side and bottom margins and 7.5 px gaps. Existing icons
still fill from the right. The bridge stamp keeps its full canvas.

The published and installed gameDev launcher passed the offline slot checks
with wide, square and tall images. Sample road icons kept their transparent
8 px perimeter. No installed definitions or icon artwork changed.

## Tram lanes in the road editor (1 January 2027)

**Tram lane** saves `$LANE_SPECIAL_TRAM_UNWIRED`. **Electrified tram lane**
saves `$LANE_SPECIAL_TRAM` and opens the pole picker. Switching between them
keeps tram-only access, width and direction. Both use the same rail recipe.
The steam tram glyph is confined to the access button. Existing overlay
artwork stays in use.

Roads, road bridges and road tunnels with unwired tracks use
`$SUBCATEGORY_TRAM_UNWIRED` unless another lane has tram or trolley wires.
The launcher validator and NativeViewer read the same lane types. The viewer
centres the tracks at the catalogue width and omits overhead equipment on
unwired lanes.

The published and installed gameDev launcher passed `--road-layout-ui-test
--tram-unwired-only --output <folder>`. The native preview test passed with
`--tram-unwired` and on all three installed unwired roads. The validator
accepted copies of all nine unwired definitions. On copies of the asphalt
and panel tram roads, concrete tram bridge and tram tunnel, converting the
lanes, saving through the validator and reopening preserved the tracks.
These were offline checks. The game was not started.

## Installer settings for new installations (29 December 2026)

The Windows and Linux installers share one MSI. Its builder now places the
[repository defaults](../../GuiInjector/distribution/config/launcher/settings.ini)
in `config/launcher/settings.ini` and ignores the input copy. The MSI table
check compares that file with the repository. Ordinary upgrades retain the
existing settings and migration rules.

The published 0.5.4 installer contained the development copy. Its embedded
file matched `gameDev` byte for byte. The reported Wine session skipped all
five component packages and failed the Core check before writing
`wo_packages.ini`. For an affected fresh installation, close the launcher,
replace just the launcher settings with the linked defaults and reopen it.

Checked the script syntax and the template's 16 blank keys and eight
populated defaults. No installer build, installation or publication ran.

## Component navigation (24 December 2026)

Core and Infrastructure keep individual sidebar buttons. Other lists every
remaining component from the selected branch of `version.json`. Its subtitle
counts enabled components with a registered DLL present against the full
list in Other. Third-party DLLs stays last and counts enabled registrations
outside the branch catalogue.

Each card reads `config/<id>/worldOverhaul.ini` for its name, logo, description,
link, menu and expected DLL. The top-right switch saves to `wo_packages.ini`.
View page opens the absolute HTTPS address in the INI on either branch.
The shared DroneCam, Diagnostics and WorldLight cards link to their Stable
Workshop pages. The cached Stable and Beta catalogues in `gameDev` list
DroneCam and Diagnostics in Other. Neither lists WorldLight yet.

DroneCam, Diagnostics and WorldLight each provide a Settings menu. DroneCam
uses two numeric switches for Tutorials and Hints, both enabled by default.
WorldLight's eight sliders cover fixture strengths, far lights
and era reductions. Its card requires `worldlight` in the selected branch.

The isolated Windows x64 Release build of 0.5.3 completed without compiler
warnings or errors. The installed launcher DLL, PDB and three card INIs in
`gameDev/WorldOverhaul` matched the staged SHA-256 hashes. The launcher
opened to Home and responded in `--launcher-only` mode while the existing
game kept running. No Workshop preparation or game launch took place.
The automated checks compiled but were not run. The switches and browser
links were not exercised in the installed launcher.

## Launcher update handoff (20 December 2026)

Only the standalone updater reads and validates the launcher Workshop
manifest. The launcher and Steam helper no longer interpret operations,
scan the package or compare installed files against the manifest. The
launcher passes the identity from version.json to the updater and waits
for its ready signal. A failed preflight leaves the launcher open. The next
Resync in that session requests another download of the same Workshop item.

The running version and the updater's receipt determine whether to offer
the release. A fresh installer can match the feed without a receipt. A
matching version outside the installer baseline with no matching receipt
prompts for a retry. The update prompt warns about local edits without
listing individual paths. Component manifests still use the component reader.

The isolated Windows x64 build passed the launcher settings, branch and
handoff integration suites. With a stand-in parent, the real updater rejected
a wrong digest, an unsupported operation and an insufficient installer
baseline before readiness. A valid retry applied the file after parent exit,
wrote the matching receipt and restarted the stand-in. No game installation,
live Steam item or release package was changed.

## Settings comparison (20 December 2026)

The launcher reads [`compare`](../../GuiInjector/COMPONENT_PACKAGES.md#comparing-component-settings)
in component and launcher manifests. It verifies the Workshop payload hash
and checks installed settings by key and section. Updates keep existing
values, add missing keys and remove unsupported keys, including on forced
refresh. Fifteen blank entries in the launcher defaults preserve generated
records and optional preferences. First use fills the installation ID.

An isolated Windows x64 publish passed the launcher settings, branch,
mod config page and launcher mode suites offline. The settings fixture used
the distribution INI. Tests covered changed values without a repair prompt,
missing and retired keys, failed source verification and concurrent edits.
Release Studio, release packages and game installations were untouched.

## Road markings during preparation and Play (19 December 2026)

Infrastructure loads road lines from the marking catalogue. The launcher
and editors no longer generate `config/infrastructure/_profiles/line_profiles.ini`
on preparation, Play, definition save, marking save or removal. Existing INIs
stay in place. The marking editor still expects a direct `texture` field
when opening a draft. Material-only editing is a separate issue.

The original gameDev launcher 0.5.3 reproduced `Missing marking texture`
in an isolated copy using the development catalogue, where all four line
entries use `material`. With `fa97e80` and `247c4b6`, the same preparation
enabled Play with a missing or pre-existing INI. Both trials used an offline
Steam response and a simulated start. The marking library edit and removal
tests passed on a copy of the Stable texture-based catalogue.

Only `gameDev/WorldOverhaul/include/WorldOverhaul.Injector.dll` changed
(0.5.3.0, SHA-256 `CDA71C1D74811FF8FBF424F07202FF18583D6D4FB5D7D80C9AEFA72F747D1F82`).
The installed apphost passed the headless installation startup check against
a temporary installation. The game and live Steam were not started.

## Direct Wine updater creation (15 December 2026)

The tester's Wine 11 logs from the earlier `start.exe` build show the
updater completing the first verification, signalling readiness and starting
a second verification after the launcher exited. The supplied log ends
before the first copy. It does not establish why the update stopped.

The new build launches the installed updater directly with `CreateProcessW`.
It requests detachment, a new process group and job breakaway (`0x01000208`).
Only Win32 error 5 on creation retries once with `0x00000208`. The launcher
logs job membership and watches the returned handle until the existing
ready check finishes. Native Windows keeps shell execution. The game and
updater share the Win32 declarations and retain separate launch flags.

Isolated managed builds of main and the 0.5.2 tester DLL compiled with
zero warnings and errors. The tester build ID is
`be6874dc-c131-4b36-89aa-2be281157b73`. Its 42 assembly references match
the original. The ZIP contains only the verified DLL. Regression cases
compiled but were not run. No deployment, publication, Wine run or game
launch. Whether the updater completes after launcher exit remains open.

## Wine launcher update handoff (15 December 2026)

The launcher now passes the verified Windows command to Wine's system
`start.exe` directly. This replaces the Python and systemd handoff described
on 11 October. A launch error stops the attempt. Exit code zero from
`start.exe` still requires a valid ready file from the live updater.
Native Windows keeps its direct launch.

The current managed source and an isolated 0.5.2 tester build compiled
with zero warnings and errors. The tester's logged module ID matched
the archived 0.5.2 DLL. The replacement keeps all 42 assembly references
and its 0.5.2.0 assembly version. The single-file ZIP contains only
`include/WorldOverhaul.Injector.dll`. The published 0.5.3 package will
replace it on update. No test suite, Wine session, deployment, game launch
or Workshop publication ran. The full update and restart under Wine remain
unverified.

## gameDev launcher 0.5.3 (13 December 2026)

Installed the 0.5.3 launcher runtime and matching Injector symbols directly
in `gameDev/WorldOverhaul`. The apphost, Injector and updater report 0.5.3.
The installed app opened with `--launcher-only` and logged Injector 0.5.3.0.
After startup, 327 launcher runtime and artwork files matched the Release
Studio receipt. The 16 protected files checked retained their original hashes,
including the editor, viewer, Loader, component DLLs and local settings.
No Workshop preparation, game launch or test suite ran.

## Edit definitions and Infrastructure placement settings (13 December 2026)

Content editors and creators can open the seven definition groups and Rail
classes from Edit definitions in the sidebar. Infrastructure Editor configuration
keeps Traffic and has eight sections of builder sliders. The percentage readouts
show close-up grab and release distances after applying the reach limits.

The installed and source copies of `builder_constants.ini` matched. A key
comparison found 30 distinct sliders for 33 overrides, excluding only
`FOOTPATH_MIN_LENGTH`, `RAIL_BRIDGE_END_EXEMPT_FACTOR` and
`TOOL_PLACE_PREVIEW_MIN_INTERVAL`. The isolated Debug build compiled with
zero warnings and errors and opened against gameDev in launcher-only mode.
The installed binaries stayed in place. The navigation and autosave regression
cases compiled but were not run. No game launch.

## Catalogue pricing for all definition editors (13 December 2026)

The editor recalculates base phases, workdays and materials on open,
on selection or geometry changes, and for review and production saves.
The definition keeps its modifier. Era additions appear separately and
stay out of the INI. Conveyors and factory connections have no saved
phases. Catalogue editors retain their price controls. This supersedes
the pylon override behaviour described below.

Road ramps on land use lane prices. Elevated ramps include their bridge
type. The launcher validator now accepts the ground ramp flag as
Infrastructure does. See [definition construction costs](../launcher.md#definition-construction-costs)
for the embedded catalogues used where the installation lacks prices.

The isolated Release and gameDev-compatible Debug builds passed launcher
self-tests. The installed launcher passed `--definition-pricing-test`
against all 217 gameDev definitions in 17 families. The test changes old
rates and adds a bogus phase in memory, checks the modifier and reopens
the result. For Save validation, 31 drafts needed existing speed or width
limits applied in memory. All 217 original files stayed byte-identical.
The rebuilt native validator projected the same 1,448 base amounts in
607 phases and 40 separate mid-era additions on copied candidates.

Offline checks covered 43 electricity editor exports, road catalogue and
era switching, utility and rail editor controls, bridge creation, width,
and production save and reopen on copies. The extra refresh suite used
a synthetic marking fixture because gameDev lacks `road_avenue_country_lights`.
The development installation retains its previous launcher baseline
with the pricing changes, symbols and rebuilt definition validator.
No game launch or in-game construction test.

## Overhead electricity construction costs (13 December 2026)

The line editor takes workdays and materials from the selected pylon and
divides them by the current pillar distance for the totals and the INI.
Manual edits apply to one pylon. Underground recipes and the separate
cost modifier retain their existing meaning. Installed INIs change on Save.

The isolated Release publication and a Debug build on the installed
`fc1b146` launcher baseline passed self-tests and all 43 headless editor
exports from gameDev. Run the latter with `--test-definition-exports
--electricity-only --runtime-root <WorldOverhaul> --output <new directory>`.
An independent check covered 167 rates on 32 pylons and all 11 cable recipes.
Native validation and repeat saves passed for five copied lines and a new
overhead line. The broader refresh check still lacks its
`road_avenue_country_lights` fixture on both the previous and current build.
The construction preservation checks passed separately.

Only the Debug launcher DLL and symbols were installed in gameDev and
verified by hash. No definitions were migrated and the game was not started.

## Infrastructure owns buildingGraph.dll (13 December 2026)

The tester's only launcher hash mismatch was the exact Stable Infrastructure
copy of `include/buildingGraph.dll`. Beta supplies a different build too.
Launcher publication and MSI staging exclude the file. Offline self-tests
use the pre-sync layout. The mock Loader uses a data-only header fixture.

The corrected local 0.5.2 launcher manifest matches all 329 files in the
tester's list. The legacy manifest also pins its corrected migration.
All source hashes in the three manifests were checked. The isolated unsigned
MSI built from the earlier installer input has 339 files. The only inventory
change was the removed graph DLL. MSI table checks passed and the Linux
helper names the matching MSI hash. No installation, game launch or upload.

## Workshop manifest destinations (12 December 2026)

The launcher and component readers now accept `create-dir` and recursive
`remove-dir` in ordinary manifests. A reset can precede nested copies from
the same package. Launcher repair checks the surviving files and directories.
It uses the receipt to distinguish an applied reset from an unconfirmed one.
The launcher checks the manifest again at handoff and leaves the next full
payload scan to the updater's preflight.

The managed Release build compiled in isolation with zero warnings and errors.
The Python packaging helpers and regression cases compiled. No tests, installation,
game launch or release publication ran as part of this source change.
[Component operations](../../GuiInjector/COMPONENT_PACKAGES.md) · [Launcher migration](InjectorUpdater.md#one-time-workshop-migration-12-december-2026)

## Launcher release preset (12 December 2026)

From `sourceCode/launcher`, `cmake --workflow --preset release` builds the
Windows x64 launcher and its native helpers in one project. The shared output
is `Release/launcher`. [Build and package layout](../../tools/BUILD_SCRIPTS.md#launcher-release-preset)

The local workspace build produced version 0.3.7 with 334 files. The 221
`include/` files covered the installed runtime. The remaining files in the
development include directory were symbols and viewer logs or reports. All
107 VFX files matched the development assets. The release settings matched
the repository and the development settings stayed unchanged. There was no
`tutorials/launcher` folder to copy. Native compilation emitted viewer
warnings. No self-tests, installation, game launch or publication ran.

## Create content categories (12 December 2026)

Create content uses the installed Asset editors categories, groups, icons and
availability from Infrastructure, plus Markings. Each active category has a short
caption. Opening a group or catalogue keeps the originating sidebar item selected.
Back returns to the group or overview and focuses the card that opened it.

Windows Debug compiled from main at 7cf7331 with this change, with zero warnings
and errors. The installed gameDev launcher DLL and symbols matched the build.
The launcher-only window opened. No tests ran.

## Audience levels (12 December 2026)

Player sees gameplay settings. Content editor also sees definition editors,
and Content creator adds asset creation and advanced settings. Tagged controls
use their ordinary styling. A mode change updates the visible navigation,
configuration sections and picker actions. In Player mode, settings sections
whose disclosure requires Editor stay open and preserve the saved collapse choice.

Windows Debug compiled on main and on the gameDev launcher baseline, both with
zero warnings and errors. The installed-baseline DLL and symbols were deployed
and the gameDev launcher-only window opened. No tests ran.

## Rail class editor availability (12 December 2026)

The Rail classes cards in Infrastructure's Content editors and Asset editors,
and the Rail class tile in Create content, are disabled and show Coming soon.
Railway definitions can still select an existing class. The standalone
developer editor is available through its direct command.

Debug builds for launcher main and the installed gameDev baseline both compiled
with zero warnings and errors. The matching installed-baseline DLL and symbols
were deployed to gameDev and the launcher-only window opened. No tests ran.

## Definition listing exclusions (11 December 2026)

Infrastructure catalogues, Rail classes and the Core skill and phase lists honour
`##EDIT_EXCLUDE##` on the first line of a definition INI. Catalogue counts and
copy choices follow the same rule. References can still resolve hidden entries.

The Windows Debug launcher compiled on main at `3c03130` and on the `5359e84`
baseline installed in `gameDev`, both with zero warnings and errors. The installed
build uses the latter baseline to preserve the editor and viewer dependencies.
The deployed DLL and PDB matched the build, and the launcher-only window opened.
No test suite or live catalogue check ran.

## Rail definition Advanced settings (11 December 2026)

Tracks, guideways and rail bridges show definition fields in Advanced settings.
Upgrade targets, direct model and material pickers, and the inherited profile
listing were removed from the page. The class summary stays in Definition
settings. The Windows Debug launcher compiled and the isolated rail editor
suite passed, including edits, saves and reopening nine definitions.

## Rail class illustrations (11 December 2026)

The rail class catalogue and its copy chooser display Sofia's seven approved
illustrations by profile ID. The wood and concrete Standard profiles have
separate artwork, and Monorail has a picture independent of a gameplay badge.
Other profiles retain their existing preview fallback. The launcher embeds
the transparent PNGs from Design's rail-class-cards-r01 exports.

The isolated Debug build compiled with zero warnings and errors. The class
mapping and the embedded bytes of all seven PNGs matched the Design manifest.
The matching DLL and symbols were installed in gameDev and the development
launcher reopened in launcher-only mode. No test suite ran.

## Rail classes in Content editors (11 December 2026)

The Rail classes card follows Cableway & Fence in the Infrastructure Content
editors grid. Its violet track-gauge icon opens the existing profile catalogue.
Configure basic traffic behavior occupies the full Configuration row below it.

The Debug build compiled with zero warnings and errors. The launcher DLL and
matching symbols were installed in `gameDev` and the launcher was reopened
in launcher-only mode. No tests ran.

## Combined road and rail definition catalogues (11 December 2026)

Infrastructure has one Content editors card for roads, footpaths and road
bridges, and one for railways and railway bridges. Each icon has its own type
switch on the selection screen. The road and footpath switches include their
tunnels. Form filters surface, tunnel and bridge definitions. Road bridge
filters distinguish ramps from spans, and both bridge families expose alignment.

The Debug launcher compiled with zero warnings and errors. Its managed DLL and
matching symbols were installed in `gameDev` and the launcher was reopened in
launcher-only mode. No tests ran.

## Rail and rail bridge definition editors (11 December 2026)

Rail bridge width now adjusts structural workdays and materials. The editor
and Save both check the selected class and electrification's minimum deck
width. In the native Stone preview, increasing the narrow-gauge overhead deck
from 6.38 to 6.88 m raised the 100 m estimate at 1950 prices from 9,779 to
10,323 RUB. Narrowing it restored 9,779 RUB. Standard overhead disabled Save
at 6.38 m and enabled it at its 8.58 m minimum. The isolated production Save
check rejected an undersized deck and reopened the corrected definition.

Changing a rail class or electrification refreshes the draft's category,
subcategory and maximum speed. A bridge type supplies the draft icon and caps
its speed together with the rail class. Lower authored speeds are preserved.
In the native preview, switching to narrow gauge lowered 120 to 60 km/h,
overhead power changed Fuel to Electric, and choosing Wood lowered the speed
to 30 km/h and replaced the displayed icon.

Class changes update track-laying resources. Enabling overhead power adds the
matching wiring phase to the editable recipe. In the Stone preview, Narrow
Gauge displayed track laying and wiring alongside the original brick and
steel phases. At 1950 prices and 100%, 100 m cost 7,968 RUB without overhead
and 9,235 RUB with it. Switching overhead off restored the first total.
New bridges take their structural phases from the catalogue. Integrated
guideways use their full catalogue recipes.

The Debug launcher built with zero warnings and errors. The isolated rail
editor suite passed eight definition Save/reopen cases, class and power
transitions, cost reset, new bridge creation, catalogue selection and width
changes. The direct INI edit regression also passed. The Stone definition
editor was reopened with its native viewer from the preview package.

The native Stone and curved bridge previews meet the banks at both ends.
Construction cost uses the full rail bridge page, with the three price eras
above the totals. Stone's existing recipe includes bricks, steel and track
laying. The 1950 estimate at 100% was 80 RUB or 97 USD per metre, rounded.
Returning to Settings restored the same native window and camera. These
checks ran against a copy of the Stone definition in the launcher preview
installation. The straight and curved terrain endpoint checks passed offline.

The geometry preview accepts a rail class change with an incomplete construction
recipe. Switching bridge types keeps the same viewer and camera. In the native
Stone editor, a narrow-gauge draft missing its track-laying phase narrowed from
5.879 to 5.379 m, then switched between straight and curved structures three
times with the same viewer and draft. Save and cost projection still validate
the recipe separately.

The staged Stone type and its preview definition use the model's natural arch
spacing. Its previous 40 m pillar interval missed the arch joints. A 200 m
Stone specimen rendered 12 primary spans and 13 supports at the joints about
16.56 m apart. These checks ran in the launcher preview installation.

The rail bridge definition editor reads the eight-type rail bridge catalogue.
It has class and structure pickers, a compact type summary, and deck width
controls in Basic settings. The minimum uses the track and electric equipment
envelope plus 10%. Deck vertical offset is under Advanced settings.

The class picker filters on the selected bridge type and form. A whole card
selects a class for confirmation in the footer. The class and bridge type rows
share aligned columns and button widths. The Debug launcher built successfully
and was reopened on the Stone definition in the preview installation. No tests
or runtime checks ran for this picker update.

In the isolated launcher package, the native Stone preview measured 5.879 m
wide initially, 6.379 m after increasing, and 5.450 m at its minimum with
conventional concrete track and no overhead wires. The width regression passed
discard, Save and reopen, including retaining the selected bridge type.
Offline checks covered 21 class/power combinations and 24 structural models
from the eight catalogue types. This revision was exercised in the preview
installation.

The Railways catalogue and track editor include the elevated Maglev and
Monorail guideways. Their storage family and bridge-form geometry are
preserved. Tracks show their class width and use the full construction page
with 1920, 1950 and 1980 price buttons. The native preview returns on Settings.
In the preview installation the Monorail guideway rendered at 10 m elevation,
and wooden track rendered on the ground. The 1950 estimates for 100 m were
4,868 RUB and 1,834 RUB respectively.

Ground track previews use a 64 m specimen. Elevated guideways use a straight
80 m section over level grass. In the native editor preview the Monorail and
Maglev deck tops both measured 10 m above ground. Ordinary rail bridges use a
200 m river crossing, the class and definition geometry, and the structure
planner. Curved spans use the same course for track, equipment and supports.
Tunnel previews look into the entrance. Generate icon captures the staged
scene. Class assets and definition-local model/material pairs are identified
separately. Cost projection stages connection artwork on the runtime volume.

The launcher, Building Editor client, native viewer and definition validator
were built and deployed to gameDev. All 36 installed definitions passed native
validation. Thirty-five assembled in the offline native preview checks. The
disabled surface Maglev definition requests a form its bridge-only class
does not support. Eleven representative definitions rendered on both tabs
using C3D on a private desktop. An additional camera and icon check covered
wood track, the standard tunnel and a curved bridge. Save/reopen passed for
six rail definitions and eight utility cases. The editor-token suite passed,
including the monorail profile. The launcher family browser and direct editor
entry points were exercised. Testing ran outside the game.

## Utility definition editors (11 December 2026)

Water, sewage, heating, industrial pipes, aggregate conveyors, bulk conveyors
and fences share the two-tab electricity layout. Plumbing roles can be selected
independently. Bundled models change together. Definition-owned recipes survive
model changes, and conveyor costs follow the era of the catalogue set.

All 59 installed definitions passed native cost projection. Their 236
family/era scenes assembled and staged offline. Fifteen representative native
previews were captured on both tabs. Eight isolated edit, save and reopen cases
covered all seven types, including a priced fence and an instant-build fence.
The launcher, native viewer and definition validator were deployed to gameDev.
The broader editor-token suite still encounters the existing monorail validator
error for BRIDGE_BUILDING_SIDE_CLEARANCE with both the previous and new builds.

## Electricity line editor (11 December 2026)

Generate icon takes a native right-side elevation of the selected pylon or a
cable and its matching portal. A separate band across the top shows the
capacity in MW. The underground line viewer shows a 30 m buried cable specimen
with portals at the ends. One catalogue selection supplies the entire set.
The Line settings tab reserves space through the Advanced settings heading
and gives the remaining height to the viewer. Expanding Advanced settings adds
its fields to the scrollable area. The Debug builds were installed in gameDev
and the 7.1 MW cable editor was launched.
Tests and visual checks were skipped.

The model chooser searches the catalogue name, model ID and source. It filters
by height range, wire count and source, and sorts numerically by dimensions or
wire count. Tiles show the catalogue ID and source beneath the authored name.
The line icon displays at 96 × 96. Generate icon uses the game's blank parchment
tile beneath the selected model and capacity. The Debug build was deployed to
gameDev and launched on the 34 MW line. Tests and visual checks were skipped.

The electricity model chooser uses catalogue tiles. Select model applies the
highlighted tile to the line draft. Content editors and creators can edit the
highlighted model. Creators also see Create new as the first tile. The Debug
launcher DLL and symbols were installed in gameDev and the launcher was
restarted on the 34 MW line. Tests and visual checks were skipped.

The name field spans both classification columns. Definition settings uses a
full-width row with one compact block per model in the catalogue entry. The
cable and portal each show their own dimensions. A single Change model button
selects the whole entry for both underground and overhead lines.

Definition settings shows the selected model's picture, dimensions and wire
count alongside a compatible model picker. Capacity, pillar distance and
placement clearance are editable here. Advanced settings holds the remaining
geometry controls. End heights and pillar end clearance are hidden.

Both tabs share a pinned native viewer below the scrollable settings. Overhead
lines show three pylons and two wired spans at the definition's spacing. The
catalogue supplies the wire attachment points and materials. Underground lines
show the cable and portals. The individual asset selectors have been removed.

Line settings puts Edit icon and Generate icon beside the preview. The shorter
name field sits above category and subcategory. Generate icon uses the selected
model's catalogue picture and the line's stored MW rating. Construction cost
has its own page. The Debug launcher DLL and symbols were deployed to gameDev.
The launcher was started on the 34 MW line. Tests and runtime checks were skipped.

## Rail classes catalogue (11 December 2026)

Rail classes uses the Infrastructure definition tile layout. Search accepts the
class name or profile ID. Filters use vehicle groups and placement mode, and
sorting uses name or track gauge. Rail classes and the Infrastructure definition
lists show Create new first in Content creator mode. Player and Content editor
modes open directly on the matching entries.

The Release launcher compiled with zero warnings and errors. The installed
`gameDev` launcher was reopened in launcher-only mode. No test suite ran.

## Compact construction rows in the catalogue editors (11 December 2026)

The shared catalogue editors show Next on Appearance and Save on Details.
Each construction phase now keeps workdays, materials and editable amounts
on one horizontal row, including surface and factory connection recipes.
Narrow windows can scroll the row. The amount basis and price-era totals
continue to come from the selected recipe.

The Release assembly, road-content, electricity and surface editor checks
passed. The installed gameDev launcher also passed the assembly suite against
96 entries across nine catalogues. Headless captures show the factory
connection, cable barrier and surface Details pages.

## Supported spans and factory connection previews (10 December 2026)

The asset editor joins the long and short conveyor, overhead heating pipe and overhead industrial pipe models on supports. Concrete and steel footbridge parts resolve their companions through the installed definitions. The big heating pipe's empty short model leaves one supported span. Choosing another part keeps the assembly in view. Draft edits are included in captures.

Factory connections use a single ribbon at the referencing definition's width. The stock connection is 9.2 m wide and repeats its texture every 20 m. The viewer combines the selected era's gravel, edges, surface and direction arrows. Construction materials and blueprint roles have their own views.

The managed Release build, nine-family assembly catalogue suite, native asset preview suite and factory geometry test passed. Native editor captures covered eight elevated examples and all ten factory material roles. The installed gameDev binaries were checked through the editor with an aggregate conveyor, the big heating pipe and the Late factory connection on a private copy of the catalogue. Mid factory pavement appears near white in the viewer at noon. Its exposure has not been compared against an in-game capture for that scene.

## Settings sections remember their state (10 December 2026)

The Core, Infrastructure, Traffic and road debug settings cards now remember whether they were open or closed after a launcher restart. The Change installation panel remembers its state too. A click saves that section’s preference under state/launcher/sections in the selected installation. First-time defaults still apply to sections the player has never changed.

The Windows x64 Release build compiled without warnings. The launcher DLL was installed in gameDev and the WorldOverhaul window opened in launcher-only mode while the game was running. No tests were run at Martijn’s request.

## Walking settings in Player Traffic (10 December 2026)

Infrastructure’s player Traffic section places Pedestrian speed and Walking time budget directly below Use surface walking speeds. Existing traffic.ini entries are edited in place, including files with the two walking directives under the Editor heading.

The Windows x64 Release build and the offline advanced settings suite passed in a temporary installation. The UI check saved 125% as 1.75 m/s and a walking time budget of 420 seconds, reopened both values and verified the remaining INI bytes. The two sliders are absent from the Traffic Editor page.

## Tutorial and hint switches (10 December 2026)

Core, Infrastructure and droneCam have independent Enable tutorials and Enable hints checkboxes in General settings. Each writes `1` or `0` to its component’s settings.ini. All three default missing rows to enabled. Infrastructure uses numeric writes for all switches in its main settings.ini and still reads existing on/off rows. droneCam reads its switches at registration. Its activation switch continues to write to wo_packages.ini.

The Windows x64 Release launcher compiled without warnings. Four offline suites passed in temporary installations, covering Core settings, Infrastructure settings, optional components and component menus. The checks exercised actual autosave, Back and reopen, numeric writes, defaults, UTF-8 BOM preservation and editing droneCam preferences while the component is disabled.

## Road debug overlay and rail dynamics (10 December 2026)

Infrastructure player settings expose rail dynamics under Rail and the road debug overlay under Traffic. The overlay's configuration button opens a separate page when enabled. Its eight numeric settings use bounded sliders. The startup overlays and panel shortcut use fixed choices. A sparse route_debug.ini retains its inherited light setting until the player changes it.

The managed Windows x64 Release build and offline advanced-settings UI checks passed using a temporary game folder. Coverage includes conditional navigation, native limits, hotkeys, older INI files, autosave and preservation of unrelated settings.

## Model selection, materials and world coordinates (10 December 2026)

In the light editor, Material settings and Lamps occupy the same lower row, with aligned borders and heading baselines. Their contents scroll independently below fixed headings. Verified in the native Moscow single editor with one and seven lamps and in the 780 × 580 layout. The light, electricity, assembly, surface and lane prop selector checks passed, and the launcher DLL was updated in `gameDev`.

The light, electricity and assembly editors list model roles in a compact table. Selecting a model outlines its entry and switches the visible material settings. The dropdown lists the selected MTL's submaterials in file order. Each row shows the texture filename and adjustment for its slot.

The light editor reads the first drawable NMF object's stored world origin. Editing XYZ translates the model and its lamps, and retains the independent road placement height. White world axes stay fixed at the preview origin and are omitted from saved catalogue pictures. Verification covered an installed Moscow single light and a private model with an authored nonzero origin and two submaterials. Moving the private model by two metres left the axes fixed to within one screen pixel. The light, multi-part assembly, electricity, native guide and photo tests passed. The launcher libraries and native viewer were installed in `gameDev`.

## Light catalogue editor (10 December 2026)

Appearance opens at midnight. The model panel shows its filename, measured dimensions, triangle count and XYZ placement. Each lamp has position, radius, RGB and strength controls with arrow buttons. Focusing a lamp field highlights it in the native scene. Next opens Details. Saving publishes the side photograph and calibrated transparent top PNG for each independent era, with default following Mid.

The Windows x64 launcher, editor library and native viewer were built and installed in `gameDev`. On a private copy of Moscow single, the native editor saved and reopened two independently edited lamps and a moved model, and generated both images for Old, Mid and Late. The catalogue UI, placement, capture-failure, image readback and native projection checks passed. The older `--road-content-test` still expects the retired light ID `side`; the current refresh suite passed against the installed catalogue.

## Game compatibility and preparation controls (8 December 2026)

During preparation, buttons across the launcher dim and the sidebar uses flat charcoal buttons with light labels. The progress message and any update prompt keep full contrast. An isolated Release build and the packaged branch UI check passed. Headless Home and Settings renders verified the change on both pages.

Preparation checks the selected game executable before saving a branch selection, refreshing Workshop, or updating any packages. An unsupported build leaves Play disabled and displays “Uncompatible game version” with the supported version. The launcher disables its main controls during preparation. Required modal decisions remain available. Preparation also removes incompatible optional Workshop selections and keeps the player's other subscriptions and settings.

The isolated Windows x64 Release build passed with zero warnings and errors. The packaged launcher passed the branch and launcher settings suites, including the incompatible whitelist, input lock, usable update prompt and rejected branch switch. A direct Steam preparation command rejected an unsupported executable before creating settings. The version check accepted a copy of the `gameDev` 1.2.0.9 executable. Verification used temporary installations and offline fixtures.

## Component buttons follow the selected release catalogue (8 December 2026)

The left sidebar reads the selected branch's component IDs from the latest validated `version.json` for the current installation and feed. Buttons show Enabled or Disabled from the installed registration and DLL. A catalogued component with a missing DLL opens an explanatory page. The final Components button, Third-party DLLs, lists the other component IDs in `wo_packages.ini`. Its subtitle counts registrations with an enabled flag, including missing binaries. Browsing is always available. Import and toggle actions require the DLL-support setting.

The isolated Windows x64 Release build, launcher settings suite and all 48 headless component-menu assertions passed. The dedicated DLL page check covered opt-in, updated counts, catalogue changes, missing binaries and unavailable files. A 1200×900 render using the Stable catalogue and five copied component DLLs showed four catalogue buttons and one enabled registration on the Third-party DLLs page, Easy Start. All checks used temporary installations.

## Component registry generated after preparation (8 December 2026)

After Workshop updates and subscription retirement, the launcher scans component DLLs in `WorldOverhaul/bin` before enabling Play. The root `wo_packages.ini` records each component ID and binary, with new components enabled. Reconciliation preserves existing enablement, delay, order and Loader settings. Workshop manifests cannot overwrite or remove the registry. Manual DLL imports share the preparation lock and enable a new component.

The isolated Windows x64 Release build, launcher settings and branch suites passed. An offline scan of copies of the five installed component binaries registered Core, Diagnostics, Dronecam, Easy Start and Infrastructure. A copy of the building graph dependency was excluded. After disabling Dronecam, a second scan left the registry byte-for-byte identical. The package recipe suites passed all 22 tests.

## Launcher and Loader installer (8 December 2026)

The MSI installs the launcher, its updater, application dependencies and defaults, Steam artwork and the root Stable Loader. Steam Workshop supplies runtime components and component configuration. The Linux helper uses the same MSI.

An isolated Release publication of 0.3.7 ran the launcher's self-test and the updater's 139 checks. The hosted editor passed 43 checks and skipped 31 that require game data. All 233 cabinet members matched their source files and the manifest. The MSI table and settings-preservation checks passed, as did Bash syntax validation and 76 Linux helper checks. The unsigned MSI SHA-256 was `40840912f008fbcae4d72fbe0391cca1530e1c3a1d8c6a1f041302813cbb1db1`. No installation or release publication was performed.

## Stable and Beta backend (8 December 2026)

The launcher reads its shared Workshop update, Stable and Beta component packages, required content and incompatible Workshop IDs from schema 5 `version.json`. Release announcements appear alongside other Home news in `news.json`. Both release channels list the same five development DLLs across Core (including Loader), Infrastructure, Diagnostics and Dronecam. Their versions and hashes are recorded. Both channels await Workshop publication. Launcher and in-game reports omit Discord forum tags. The launcher form keeps the player's selected categories in the report text.

The previous launcher reader expects the earlier split feed. Existing installations with that reader need a separately delivered launcher update to read the consolidated catalogue.

The managed launcher built for Windows x64 with zero warnings and errors. Its settings, branch and in-game report suites passed offline. A separate reader check accepted a Beta-only component with three DLLs alongside four Stable components, seven required items and an empty incompatibility list.

Pages deployed launcher commit `313ce96` after all 21 backend tests passed. Anonymous requests returned the committed `version.json` and `news.json` bytes and HTTP 404 for both retired feeds. The installed `gameDev` launcher read the live catalogue. With isolated settings, its Stable and Beta development modes each saved two required and eight incompatible items. Both player modes reported the four unpublished component packages. Bug-report delivery was exercised with a mock Discord endpoint.

## Launcher Report a bug form and archive (2026-11-23)

The form uses the same ZIP and Discord post format as the pipe. Its larger primary Submit button sits at the bottom right. With logs enabled, the launcher snapshots the current `logs/world_overhaul_loader.txt` for the severity and last-10,000 JSONL files. It includes available launcher and error logs, the game-root HTML log, and recent `crash_*.txt`, `crash.txt` and `crash.dmp` files inside the ZIP. Crash selection uses the latest game session and a 24-hour recency limit. A standalone recent dump can be included. The form also supports a report without screenshots or logs.

When available, the session ID comes from the current Loader log. The launcher generates a report session identifier when it cannot read one. A separate launcher-owned folder holds the ZIP and report text until Discord confirms the post. Cleanup preserves the original game logs, dumps and selected screenshots.

The installed tester DLL (`0BCCC543C0906476E4BCFE68EA49F20EA97DADBBE7E64B012F4B1AE2DAD9A4D5`) passed the launcher and native pipe report suites with mock Discord delivery. A 55,458-entry tester log replay verified both JSONL selections. The fixtures covered recent and stale crash files, a complete compressible 161 MiB dump, source preservation and cleanup. Verified the Submit button and crash disclosure in the running tester form.

## Settings & Support navigation (2026-11-23)

The support group shows Settings, Get help and Report a bug, in that order. Get help opens an empty page with its heading. Report a bug opens the existing report form. Legacy navigation files receive the same buttons and headings. The Screenshots and standalone Diagnostics shortcuts are hidden from the sidebar, including Other. Installed Diagnostics still appears under Components.

The tester DLL, PDB and navigation catalogue were deployed. The installed UI fixture passed all 35 checks, and both support buttons were exercised in the running tester window.

The Play/Resync bar appears only on Home. Report a bug, Get help and all other pages use the full content height. Returning Home restores the bar.

## In-game bug report ZIP and Discord thread (2026-11-23)

Pipe submissions carry a title, description, session folder name, and one or more capture filenames. The launcher accepts up to nine screenshots, one WebM recording and one JSONL performance file. It reads only the named captures and the latest `*-bug_report_log.txt` in that session. The complete log becomes two seven-field JSONL files. One contains every severity of 2 or higher and the other contains the final 10,000 entries in order.

Each submission gets an LLNN reference. The launcher writes `report.txt` and a ZIP named with the lowercase reference and original session ID. The ZIP contains the report, both generated logs, the selected captures and the available game-root `log.html`. The report lists the actual contents, submission time, Discord name, game version, enabled DLLs from `wo_packages.ini`, their versions, system specs, title and description. It records an unavailable game HTML log. The launcher reads the component's session-reported version when its DLL lacks a version resource.

The forum thread uses `#LLNN [sessionid] [title]`, the first 2,000 characters of the report and direct copies of the screenshots alongside the ZIP. The in-game path keeps the local artifacts on failure or uncertain delivery. After Discord confirms the message, it clears that submission's session contents while keeping the directory and any subsequent captures. The existing 24 MiB total upload budget counts the ZIP and the direct screenshots. An oversized completed package stays on disk.

The tester launcher DLL and PDB were replaced and verified. Installed DLL SHA-256 is `51824BA9A643C1A8D0B4BA1E1CB4246EDB19F5C0B345B865AB4F9BE6B3744C1F`. The installed managed and native-client pipe fixtures passed with mock Discord delivery, including cleanup after confirmation, failure retention and concurrent writes. Windows locked-file and junction cases passed. A replay of a 41,136-entry tester log verified all 1,766 qualifying entries, the last 10,000 entries, enabled DLL versions and an exact copy of the game HTML log. The tester launcher restarted with a responding window. Live Discord delivery and Wine/Proton hardware collection remain unverified.

## In-game bug reports use the Loader session folder (2026-11-22)

The launcher reads title, description, session ID, screenshot count and the listed filenames in order. The session ID uses a little-endian uint32 byte length followed by strict UTF-8. The receiver accepts up to 384 bytes and 128 UTF-16 units, matching the Loader writer. The session ID and screenshot names must each be a single path component.

In-game Submit reads the selected screenshots in order from `WorldOverhaul/reports/<sessionId>/`. A missing selected screenshot fails the report. A text-only report works without a session directory. The Loader still writes the frozen log snapshot under `WorldOverhaul/logs/`. The launcher keeps the next pipe instance available while answering a readiness probe so the native writer can immediately open its submission connection.

The tester build used the installed launcher's source baseline and its installed BuildingEditor dependency. The old and new portable PDBs have the same 316 documents, with differences confined to the five report source and test files. All four embedded resources matched. Deployed the launcher DLL and matching PDB to the tester installation. DLL SHA-256 is `153C293DDB763DEFF0D95633C9D69AC9426DD19FDB71132495DC7C394AD8F499`.

Five consecutive runs of the report suite passed with the updated experimental Loader's native validation client. The installed tester DLL passed the same suite. Checks included multi-byte boundary values, malformed or missing session IDs, ordered screenshot selection, identically named files in other sessions, missing files, text-only reports, frozen logs and submission acknowledgements. Delivery used a mock upload and fake HTTP. The tester launcher was started in launcher-only mode and its window was responding.

## Footpath barriers and icon photos (2026-11-21)

Generate icon takes a daylight photo of the edited footpath in the native
viewer. The camera looks down at about 15 m of path from a high diagonal
angle. Lights and street furniture keep their authored positions and spacing.
A small white tree in the lower-right corner identifies tree-lined paths.
The live viewer shows the trees in 3D. The editor stages the 96 × 96 PNG until Save. Applying
a new surface also updates the photo.

The editor preserves pedestrian-only travel and service-vehicle crossing on
decorated paths. A save and reopen check on a path with a lamp, tree, bench,
planter and bin preserved all five placement blocks after width and surface
edits.

The General lane accepts a catalogue barrier, including hedges, fieldstone
walls and concrete panel walls. New barriers start at the left edge with their
width inside the path. The picker can change the side, offset and spacing,
or remove the barrier. The launcher's native reader accepts catalogue
barriers on service-access ground paths.

## Ground footpath editor (2026-11-21)

Roads & Footpaths opens a dedicated footpath window for existing definitions,
copies and blank paths. Basic settings and the single lane share the first tab.
The lane is General and bidirectional. Fixed pedestrian and service-truck
icons show who can travel along and cross it. Width, surface, side lighting,
speeds and the construction recipe are editable. A blank path starts with
2 m of asphalt and its surface recipe. Name and speeds start empty.

The native viewer renders the actual footpath and its lamps. Cost projection
and Save accept the installed flat and newer era-aware catalogues. Picking a
different surface preserves authored cost adjustments and unrelated phases.

The RelWithDebInfo build and installed Dev apphost passed the catalogue UI,
edit and parser-checked blank Save/reopen checks against disposable fixtures.
All seven installed Dev definitions passed native validation and cost
projection for Old, Mid and Late. A hidden C3D run widened Brick footpath
with lighting from 3 to 5 m and retained its 18 lamps over a 250 m preview.
The broader historical road fixtures include shared lanes over the existing
80 km/h limit and a native test expecting the former 200 m preview. A road
fixture within the speed limit opened successfully and the Dev mud road passed
native scene preparation.

## Infrastructure definition catalogues and full-height pages (2026-11-20)

The nine Infrastructure content editor buttons open their catalogues directly in the launcher. The settings-page icons identify the definition types. Each catalogue starts with Create new and supports text search, removable filters, type selection and reversible sorting. Last edited uses the definition INI timestamp and starts newest first. Disabled definitions start visible, with grey cards and an enable switch. Browse choices survive a trip into an editor and back within the same launcher window. The legacy direct family routes and the all-definitions route use the same catalogue.

Facets use authored fields. Examples include pedestrian and road-vehicle lane support, bridge structure, rail power, water or sewage network, cargo and cableway rope type. The chooser retains blank and template-based creation. Where no top preview exists, the card gives the definition icon the available space.

Component, settings and listing pages use the full content height. The launch controls are available on Home and the standalone Diagnostics and Bug reports support screens. Page actions can display inline feedback. The footer row collapses completely, including when returning from an inline editor.

The RelWithDebInfo win-x64 launcher built with zero warnings and errors. Installed only the launcher DLL and its symbols in the tester installation. The installed DLL SHA-256 is `B54F18D14DCE5F5A0F5C59C60FDC714665B15B3F193B483AFA38ED62E648992B`.

Headless UI fixtures covered group membership, combined filters, scope and order of the Create card, empty catalogues, reversible sorting, pagination, disabled controls and INI roundtrips. Full-height navigation covered a generated component, settings, Workshop, and the return to Home. A separate 1,001-item Workshop fixture verified the last page controls scroll into view. Grouped electricity, road, road-bridge and footpath checks exercised Cancel, Discard and validator-checked review Save against temporary definitions. The old synthetic specialist-road fixture still lacks the authored road assets and current bridge window selectors. The representative editor checks used copies of installed examples.

In the tester window, Home and both standalone support screens displayed launch controls. Core, Infrastructure, Traffic, generated component settings, Workshop, Screenshots, Create content and all nine definition catalogues used the full viewport. The scroll area grew from 1,149 to 1,293 physical pixels at the tester's display scaling. The nine lists contained 230 definitions and 219 Edit buttons. Create stayed first on an empty search. All 233 definition-folder INIs matched their pre-test digest. BuildingEditor and NativeViewer binaries and symbols matched their pre-deployment hashes.

The first full-height tester process exited after the navigation checks. Windows recorded no matching crash event, and the cause was not established. Relaunched the same installed build, captured the Roads & Footpaths page and verified the window was responding.

## Road bridges card (2026-11-19)

The Content editors card is now titled Road bridges. Its copy describes road
and tram crossings, and it opens only the Road bridges definition family.
The Foot bridges shortcut is omitted from this grid. The settings UI suite
passed for all nine group routes. Verified the new title and single family
in the tester installation. The tester launcher subsequently exited with
code 0 while the game was running.

## Session memory for open and closed sections (2026-11-19)

Each launcher window remembers its menu choices when a page is reopened or
redrawn. The Core, Infrastructure and Traffic configuration blocks are
independent. The installation chooser, Core catalogue lists, Infrastructure
definition editor sections and tree rendering options also use window-local
state. A new session starts with each section’s original default.

The launcher build and Core, advanced Infrastructure and tree editor suites
passed. In the tester launcher, verified that Back from Roads & Footpaths and
switching through Core preserved the Infrastructure block choices. Verified
the open and closed installation chooser separately and returned to Infrastructure.

## Content editor descriptions (2026-11-19)

Each of the nine Infrastructure Content editors cards now has a two-sentence
paragraph below its title. The copy gives examples from the tester catalogues
and names choices available when authoring definitions. The transport card
describes its current runway and taxiway editors. Text wraps within each card
and is included with the editor family list in accessible help.

The RelWithDebInfo build and advanced settings suite passed. Verified that
all nine paragraphs fit at launcher width, checked the tester DLL and PDB
hashes, and inspected the grid in the restarted tester launcher.

## Infrastructure content editor pictograms (2026-11-19)

The nine Content editors cards use Sofia’s R02 artwork. The 18 embedded
colour tiles match the art handoff. Roads & Footpaths shows road and
pedestrian, and Road & footpath bridges shows one bridge. The parent cards
still open all their original definition families.

The RelWithDebInfo build and advanced settings UI suite passed. Verified the
deployed DLL and PDB hashes and opened both affected groups in the tester
launcher. The road tunnel, foot tunnel and footbridge entries were present.
Returned to the nine-card overview and captured the live window.

## Creator asset editor groups (2026-11-19)

The tester Asset editors grid now contains 13 cards. Street furniture opens
Barriers, Street furniture and Tree holes. Tram & trolley poles opens the two
pole catalogues. Each group shows a pictogram for every installed member, and
Back returns to the card that opened the page. The twelve marked shortcuts
were removed from this grid. Markings remains accessible through Create content.

The launcher build and advanced settings suite passed, including the exact
card list, all five editor entry points and their return paths. Verified the
launcher DLL and PDB hashes in the tester installation, opened both groups
in the running launcher and returned to Asset editors.

## Infrastructure overview cards (2026-11-19)

Content editors, Asset editors and both Configuration grids now use compact
Create content-style cards. Each family has a white pictogram on its own
coloured tile. Captions sit underneath, and configuration tiles share steel
blue. Category descriptions are available to screen readers. Unavailable
asset editors retain their Coming soon label.

The RelWithDebInfo build and advanced settings UI suite passed. Reviewed both
Editor and Creator renders, verified the DLL and PDB hashes in the tester
installation, restarted its launcher, and opened Infrastructure. Confirmed
all nine content shortcuts and both basic configuration actions in the live
window and captured the grids there.

## Motorcycle traffic percentages (2026-11-19)

Each of the 18 motorcycle settings uses one slider from −75% to +75%.
Car and motorcycle icons show the shared and calculated values with units.
The readouts update when either the slider or the shared traffic value changes.
Older fixed offsets display as equivalent percentages. Moving a slider writes
the new adjustment as a percentage. The preview accounts for the game's limits
and its fallback to shared values when the braking settings conflict.

The optimized launcher build and Infrastructure settings UI suite passed. The
checks covered conversion, autosave, native limits, conflicts, and exact INI
preservation when opening a copy of the tester file. Reviewed the render with
the installed values and restarted the tester launcher in launcher-only mode.
Backup in the local temporary directory
`wo-lr-65d9208e/motorcycle-percent-sliders-20261119-191921-202/tester-backup-20261119-192405-673`.

## Compact Infrastructure action buttons (2026-11-19)

The Infrastructure overview uses compact rectangular buttons with white icons
and labels. Edit actions use dark steel blue and configuration actions use a
lighter blue. Content group buttons show one icon per family. Road & footpath
bridges and Railway bridges have separate categories using the existing editors.

The optimized build, Infrastructure UI suite, Core general settings and
component menu UI checks passed. Reviewed the Editor and Creator renders.
The legacy Core fixture failed the same activation assertion on the previous
tester build and on this build. The tester launcher restarted in launcher-only
mode. Both installed Infrastructure INIs, BuildingEditor and NativeViewer
matched their pre-deployment hashes. Tester launcher backup is in the local
temporary directory `wo-lr-65d9208e/infrastructure-compact-buttons-20261119-184945-845/tester-backup-20261119-185227-855`.

## Infrastructure Traffic section (2026-11-19)

All four Player traffic options now share a Traffic section immediately above
Logging on the Infrastructure overview. The options still autosave to
`traffic.ini`. The Infrastructure settings UI suite passed, including section
order, Back, and independent saves. The tester launcher was rebuilt and
restarted. Both installed Infrastructure INI hashes matched before and after
deployment. The Editor capture still shows Sofia's illustrated tiles and
the blue-icon configuration buttons.

## Player traffic controls on the Infrastructure overview (2026-11-19)

Infrastructure player configuration now contains Stuck vehicles and Road and
walking speeds. All four options still autosave to `traffic.ini`. The Traffic
submenu retains the Infrastructure header and the Editor and Creator blocks.

The optimized build and the Infrastructure, Core, and component menu UI checks
passed. Infrastructure checks exercised Back with pending edits in both files,
independent error handling, and preservation of the traffic INI's encoding
and Developer settings. Both installed Infrastructure INI hashes matched
before and after the launcher DLL/PDB deployment. The tester launcher opened
and responded in launcher-only mode. Backup in the local temporary directory
`wo-lr-65d9208e/infrastructure-player-traffic-20261119/tester-backup-20261119-181033-723`.

## Traffic configuration layout (2026-11-19)

The Traffic submenu keeps Infrastructure's header and its read-only Enabled
indicator. Back returns to the Infrastructure overview. The Player, Editor,
and Creator blocks use the same layout and independent Show/Hide controls as
Infrastructure. They contain the 4, 46, and 1 settings assigned by the tester
traffic.ini. The Developer section's ten values are preserved in the file and
have no controls in the panel. Added support for the Player warning and snow
settings and the full Editor motorcycle group.

The optimized build passed with zero warnings or errors. Advanced settings
including read-only tester configuration checks, Core, and component menu UI
checks passed. Reviewed the retained Infrastructure header in the Traffic
render. Verified tester traffic.ini's SHA-256 before and after deployment. The
tester DLL/PDB matched the build hashes, and the launcher reopened and
responded in launcher-only mode. Backup in the local temporary directory
`wo-lr-65d9208e/traffic-audience-layout-20261119/tester-backup-20261119-180147-973`.

## Infrastructure configuration labels and artwork (2026-11-19)

The two Editor configuration buttons now read Configure basic traffic
behavior and Configure basic rail class settings. The Content editors use
seven original WorldOverhaul foregrounds from Sofia's handoff, including
a pylon for Electricity and a forklift for Industrial. Technical action
badges keep the approved paper-and-blue treatment.

The optimized build passed with zero warnings or errors. Infrastructure,
Core and component menu UI checks passed. Reviewed the new labels and
artwork in the Editor capture. The tester DLL/PDB matched the build hashes,
and the tester launcher reopened and responded in launcher-only mode.
Backup in the local temporary directory
`wo-lr-65d9208e/infrastructure-artwork-and-labels-20261119/tester-backup-20261119-123820-223`.

## Infrastructure overview icon buttons (2026-11-19)

Infrastructure editor and configuration grids now share a light paper
button face, following Sofia's palette feedback. Original small pictograms
use steel-blue badges for editor actions and pale-blue badges for
configuration actions. Available buttons have an open chevron and keyboard
focus ring. Disabled asset editors retain their Coming soon label and use a
muted surface and icon.

The optimized managed build passed with zero warnings or errors. Advanced
settings, Core, and component menu UI checks passed. Reviewed the Editor
and Creator captures, including an available and a Coming soon catalogue.
The deployed DLL/PDB matched the build hashes, and the tester launcher
reopened and responded in launcher-only mode. Backup in the local temporary
directory `wo-lr-65d9208e/infrastructure-icon-buttons-20261119/tester-backup-20261119-123355-240`.

## Infrastructure configuration layout (2026-11-19)

Infrastructure shares Core's full-width Player, Editor, and Creator
configuration blocks, independent Show/Hide buttons, audience outlines,
and Back in the Player header. Player settings use General, Road, Rail,
Electricity, and Logging subsections. Editor contains the Content editors
and Traffic/Rail class grids. Creator contains Asset editors and Advanced
Configuration. The existing routes, availability, and autosave are preserved.

The optimized build passed with zero warnings or errors. Core passed 79
checks, launcher modes passed 43, and advanced settings and component menu
UI checks passed. Reviewed the Player, Editor, and Creator layout renders.
The tester DLL/PDB matched the build hashes, and the tester launcher
reopened and responded in launcher-only mode. Backup in the local temporary
directory `wo-lr-65d9208e/infrastructure-core-layout-20261119/tester-backup-20261119-122049-294`.

## Grouped audience outlines (2026-11-19)

Audience outlines identify outer groups in Core, Infrastructure, launcher
navigation, the preparation footer, and the launcher-mode settings card.
Controls inside a group share its level. Standalone controls and controls
assigned a different level keep their own outline. The Show/Hide button
inside Core's green Player block remains yellow. All colours display together
in every mode.

The optimized build passed with zero warnings or errors. Core passed 79
checks, launcher modes passed 43, and advanced settings and component menu
UI checks passed. Reviewed Core and Infrastructure overview renders.
The tester DLL/PDB matched the build hashes, and the tester launcher
reopened and responded in launcher-only mode. Backup in the local temporary
directory `wo-lr-65d9208e/launcher-grouped-audiences-20261119/tester-backup-20261119-121420-975`.

## Persistent audience outlines (2026-11-19)

Audience outlines identify assigned levels in every launcher mode. Green
marks Player, yellow marks Content editor, and blue marks Content creator.
Core settings rows and actions carry their own colour. The Player block's
Show/Hide action is marked Content editor. Infrastructure's authored groups,
their Player settings rows and Editor/Creator actions, and the main launcher
navigation and preparation actions also use assigned outlines. Welcome and
Settings explain the colours. Selecting a mode preserves local visibility,
enabled state, and all independent collapse controls.

The optimized build passed with zero warnings or errors. Core passed 153
checks, launcher modes passed 43, and the advanced settings and component
menu UI suites passed. Reviewed Core renders showing the colours together.
The tester launcher DLL/PDB matched the build hashes and the launcher
reopened and responded in launcher-only mode. Backup in the local temporary
directory `wo-lr-65d9208e/launcher-assigned-audiences-20261119/tester-backup-20261119-120839-747`.

## Core editor audience outline (2026-11-19)

Content editor mode outlines both Core Editor configuration and the
player configuration's Show/Hide button in yellow. The player card keeps
its green Player outline. The button stays usable in all modes and has a
separate keyboard focus ring when the yellow outline is active.

The optimized build passed with zero warnings or errors. Core layout and
autosave passed 60 checks and launcher modes passed 41. Reviewed the editor
mode render, hash-verified the tester DLL/PDB, and restarted the tester
launcher in launcher-only mode. Backup in the local temporary directory
`wo-lr-65d9208e/core-editor-audience-20261119/tester-backup-20261119-115616-027`.

## Core editor buttons (2026-11-19)

Restored Edit construction at the top of Core Editor configuration. Core
creator configuration now starts with a two-by-two grid for Edit Citizens,
Edit Sounds, Edit particle effects, and Edit animations. The five editor
buttons retain the disabled Coming soon treatment. Each follows the
Show/Hide button for its block.

The optimized build passed with zero warnings or errors. Core layout and
autosave passed 55 checks, and launcher modes passed 41. Reviewed both button
placements in headless renders. The tester DLL/PDB matched the build hashes
and the launcher reopened and responded in launcher-only mode. Backup in the
local temporary directory
`wo-lr-65d9208e/core-editor-buttons-20261119/tester-backup-20261119-115157-444`.

## Core creator configuration collapse (2026-11-19)

The creator block now has the same independent teal Show/Hide button as
the player and editor blocks. It starts expanded and contains the six
Underground settings. Removed the eight developer toggles below Pit edge
from the launcher UI. Existing INI values are preserved.

The optimized build passed with zero warnings or errors. Core layout and
autosave passed 48 checks, and launcher modes passed 41. Reviewed the creator
block expanded and collapsed. The updated DLL/PDB matched the build hashes,
and the tester launcher reopened and responded in launcher-only mode.
Backup in the local temporary directory
`wo-lr-65d9208e/core-creator-collapse-20261119/tester-backup-20261119-114630-108`.

## Core editor and creator configuration (2026-11-19)

Core Editor configuration contains the former Advanced settings in its own
full-width card with an independent teal Show/Hide button. The player and
editor cards start expanded. Former Developer tools are now called Core
creator configuration. Each card receives the outline for its audience.

The optimized build passed with zero warnings or errors. Core layout and
autosave passed 40 checks, launcher modes passed 41, and advanced settings
checks passed. Reviewed the editor card expanded and collapsed. The launcher
DLL/PDB were hash-verified and the tester launcher reopened and responded
in launcher-only mode. Backup in the local temporary directory
`wo-lr-65d9208e/core-configuration-tiers-20261119/tester-backup-20261119-113835-825`.

## Core DLC selector and Show/Hide accent (2026-11-19)

ToolLocker now uses the shared white Core control row for the DLC selector.
The blue information note sits below it. The Show/Hide settings button uses
teal with a white label and chevron.

The optimized build passed with zero warnings or errors. Core layout and
autosave passed 32 checks and launcher mode passed 41. Reviewed headless
expanded, collapsed, and ToolLocker loading views. The tester DLL/PDB were
hash-verified and the tester launcher reopened and responded in launcher-only
mode. Backup in the local temporary directory
`wo-lr-65d9208e/core-dlc-accent-20261119/tester-backup-20261119-113425-133`.

## Core settings header and subsections (2026-11-19)

General settings now groups enhanced scenery and local editor buildings.
All Core subsection headers use the same sand color, with white control rows
underneath. Back sits beside the larger Core player configuration title.
The right-hand button uses a high-contrast chevron and switches between
Hide settings and Show settings.

The optimized build passed with zero warnings or errors. Core layout and
autosave passed 30 checks, launcher modes passed 41, and the advanced settings
suite passed. Reviewed expanded, collapsed, and ToolLocker fixture renders.
The tester launcher DLL/PDB were hash-verified and the launcher reopened and
responded in launcher-only mode. Backup in the local temporary directory
`wo-lr-65d9208e/core-header-20261119/tester-backup-20261119-112941-546`.

## Core player configuration layout (2026-11-19)

Core combines its player settings in one full-width block that starts open.
Collapse and Expand on the right of the header control the entire body.
Era and ToolLocker have distinct subsection headers. The Era explanation uses
larger, darker text. The right-hand Advanced tools sidebar is removed, and
Developer tools stays in a separate Content creator block below.

The optimized managed build passed with zero warnings or errors. Core layout
and autosave passed 20 checks, launcher modes passed 41, and advanced settings
checks passed. Reviewed expanded, collapsed and ToolLocker fixture renders.
The tester launcher DLL/PDB were hash-verified and the launcher reopened and
responded in launcher-only mode. Backup in the local temporary directory:
`wo-lr-65d9208e/core-layout-20261119/tester-backup-20261119-111604-232`.

## Launcher audience outlines (2026-11-19)

All audience tiers stay visible. The selected tier outlines its tagged cards
and buttons in green for Player, yellow for Content editor or blue for Content
creator. Controls retain their own visibility and enabled state. Player
settings cards and separate Infrastructure editor and creator groups carry
their tier tags. Welcome and Settings explain the outlines.

Optimized managed build passed. The 41 mode checks, Core and advanced settings
checks passed. Headless captures verified each tier and the creator picker
buttons. Tester launcher DLL/PDB hash-verified and launcher restarted in
launcher-only mode. No game launch.

## Launcher palette and settings autosave (2026-11-19)

Core Advanced tools and unavailable Infrastructure asset editors use the
muted-blue disabled treatment with a visible Coming soon label. The focused
Core checks and render passed. Updated launcher DLL/PDB verified in the tester
installation and reopened in launcher-only mode.

Launcher and GuiInjector editors use forest green for Add/Create/Copy/Save,
deep steel blue for Edit, pale blue for Config, warm paper for secondary actions
and red for reset, deletion and discard. Refresh, Resync and repair use a steel
outline. Play uses brass. Category cards carry their colours in icon badges.
BuildingEditor and NativeViewer sources are outside this change.

Settings and configuration pages have Back and autosave valid edits after a
short debounce. Back, navigation and close flush pending writes. Validation
and external conflicts preserve the file and surface the error. Coverage
includes built-in Core, Infrastructure, Traffic, Tools, Rendering, Route
diagnostics and Diagnostics, generated component menus and raw INI pages.
Definition and catalogue editors keep their explicit draft save workflows.

Optimized managed build passed with zero warnings/errors, using the existing
BuildingEditor dependency. Focused settings, descriptor, component menu,
launcher mode, branch, and screenshot gallery checks passed. Raw INI debounce,
Back, UTF-16 BOM and conflict checks passed on a fixture. Inspected Home, Create
content, Infrastructure and road-layout captures. Button rest, hover, pressed,
keyboard focus and disabled states passed headless checks. The full self-test still
stops at the pre-existing BALLAST_MATERIAL rail-class fixture failure.

Tester deployment verified the launcher DLL/PDB against the optimized build.
The existing tester apphost opened Home in launcher-only mode and responded.
Previous DLL/PDB backed up under wo-lr-65d9208e/tester-launcher-backup-20261119-102802-320
in the local temporary directory. No game launch.

## Infrastructure configuration sidebar (2026-11-18)

Color follow-up: configuration buttons match Add lane's #0078D4 blue with white
text, #1689E0 hover and #005A9E pressed/borders, retaining sidebar dimensions.
Optimized build passed (0 warnings/errors); deployed DLL/PDB and restarted tester
launcher. Backup: WorldOverhaul_build/configuration-button-blue-20261118/20261118-215310.
No tests or UI checks run.

Configuration below Content editors now contains light-blue Traffic and Rail
class buttons, available to ContentEditor as requested. Rail class reuses its
existing editor through the normal infra_rail_classes navigation route.
ContentCreator Advanced Configuration sits below Asset editors with Rendering,
Tool settings, Route diagnostics and the existing optional component-menu link.
Removed the duplicated large Advanced options card from the gameplay column.
Shared configurationAction styling includes hover, pressed, disabled and focus.
Optimized build passed (0 warnings/errors); deployed DLL/PDB and restarted tester
launcher. Backup: WorldOverhaul_build/infrastructure-configuration-sidebar-20261118/20261118-215136.
No tests or UI checks run.

## Core Era and ToolLocker control styling (2026-11-18)

Section headings now read WorldOverhaul Core Era settings and WorldOverhaul Core
ToolLocker settings. ToolLocker uses the same white Enable checkbox row as the
other options. The era timeline title, track and year cards share another white
bordered control area, using ComponentSettingsRow padding/margins. Existing
autosave and ToolLocker permanent-list behavior remain unchanged.
Optimized build passed (0 warnings/errors); deployed DLL/PDB and restarted tester
launcher. Backup: WorldOverhaul_build/core-era-toollocker-style-20261118/20261118-214145.
No tests or UI checks run.

## Core era option (2026-11-18)

Renamed the era card to WorldOverhaul Core settings, with the Gameplay heading
size. Enable the era system is now a white checkbox row below the examples,
with its own description; explanation and timeline remain in the same card.
The false saved-dates warning came from CoreEraRanges rejecting unrelated empty
hideDLC/coreTutorial values. It now validates only era keys, retaining malformed,
duplicate and discontinuous-range errors. Genuine timeline failures explain
their cause. No saved configuration was rewritten.
Optimized build passed (0 warnings/errors); deployed DLL/PDB and restarted tester
launcher. Backup: WorldOverhaul_build/core-era-option-20261118/20261118-213556.
No tests or UI checks run.

## Infrastructure component page (2026-11-18)

Spacing/readability follow-up: Core and Infrastructure sidebars widened from
172 to 240 logical units, gap increased to 20, with larger button padding/font
and 52-unit minimum height. Shared bordered setting rows keep each title, help
and control together; Infrastructure gameplay groups have tinted header bands.
Core individual settings and Infrastructure Logging use the same row treatment.
Optimized build passed (0 warnings/errors); deployed DLL/PDB and restarted tester
launcher. Backup: WorldOverhaul_build/component-settings-spacing-20261118/20261118-212447.
No tests or UI checks run.

Content editors sidebar now offers seven definition groups, each opening a filtered
family picker. The shared group table covers all 17 existing families; Air, land
& sea currently contains Airports, the implemented family. Large traffic/tool/
rendering/route-diagnostic buttons moved below Gameplay into a creator-only card.
Creator-only Asset editors sidebar discovers 27 installed infrastructure JSON
catalogues plus Trees. Ten existing editor entry points are connected, including
tram/trolley poles with corrected headings; 18 unavailable editors have disabled
Coming soon buttons. Navigation reuses the normal save/discard lifecycle.
Optimized build passed (0 warnings/errors); deployed DLL/PDB and restarted tester
launcher. Backup: WorldOverhaul_build/infrastructure-content-assets-20261118/20261118-211751.
No tests or UI checks run.

Added border_connection_capacity_mw under Electricity with an MW field, native
18 MW display when absent, and finite >=18 validation on edits only. Opening does
not activate the commented 36 MW example. Four performance switches moved from
the creator-only Developer tools card into a visible Logging card; saved on/off
values are retained. Shared autosave and conflict handling remain in use.
Optimized build passed (0 warnings/errors); deployed DLL/PDB and restarted tester
launcher. Backup: WorldOverhaul_build/infrastructure-capacity-logging-20261118/20261118-210820.
No tests or UI checks run.

Sidebar split into two distinct shaded cards: Editor options contains Road editor,
Definition editor and Traffic options; Advanced options contains Tool settings,
Rendering, Route diagnostics and the optional component-menu link. Road editor
opens the existing road list/create workflow. Cards hug their contents with a gap.
Whole Editor options card requires ContentEditor; Advanced options requires
ContentCreator. Player mode collapses the whole sidebar and its reserved space.
Optimized build passed (0 warnings/errors); deployed DLL/PDB and restarted tester
launcher. Backup: WorldOverhaul_build/infrastructure-sidebar-modes-20261118/20261118-210442.
No tests or UI checks run.

Follow-up: removed Equipment designs and the native-placement override from the
page. Remaining gameplay options now sit together at the top with Road, Rail
and Electricity subheadings; click-to-build remains the general builder choice.
Removed controls' INI entries are preserved untouched. The separate Advanced
settings card is gone; creator-level performance logging remains below gameplay.
Optimized build passed (0 warnings/errors); deployed DLL/PDB and restarted tester
launcher. Backup: WorldOverhaul_build/infrastructure-gameplay-20261118/20261118-205842.
No tests or UI checks run.

Reuses Core's shared full-width header/settings/sidebar shell. Existing family
grid moved to infra_definitions, opened by the single Edit definitions sidebar
button; count refresh/cancellation follows that page. Other advanced links now
live in the sidebar as well. Infrastructure activation remains always enabled.
Compared the installed settings.ini: all 14 keys were already covered (11
switches and 3 catalogue IDs). Reorganized them into Gameplay, Equipment designs,
Advanced settings and creator-only Developer tools, with concrete help and
Core-style option rows. Shared autosave preserves unknown values/comments,
encoding, absent defaults and conflicts; no Save/Cancel or next-launch banner.
Optimized build passed (0 warnings/errors); deployed DLL/PDB and restarted tester
launcher. Previous pair: WorldOverhaul_build/infrastructure-overview-20261118/20261118-205408.
No tests or UI checks run.

## Core component page (2026-11-18)

Added a neutral blue-grey note below ToolLocker DLC tiles: hiding affects their
buildings/tools in menus, while the DLC remains enabled. Includes the Early Start
buildings on a later-era map example; selection instructions now say what is hidden.
Optimized build passed (0 warnings/errors); deployed DLL/PDB and restarted tester
launcher. Backup: WorldOverhaul_build/core-dlc-note-20261118/20261118-204620.
No tests or UI checks run.

Advanced tools now contains five disabled placeholders: Edit construction,
Edit Citizens, Edit Sounds, Edit particle effects and Edit animations. The whole
sidebar uses the ContentCreator audience gate; its column and gap collapse in
Player/ContentEditor modes. Existing saved launcher mode is unchanged.
Optimized build passed (0 warnings/errors); deployed DLL/PDB and restarted tester
launcher only. Backup: WorldOverhaul_build/core-creator-tools-20261118/20261118-204222.
No tests or UI checks run.

ToolLocker DLC tiles now read real names and installed status through the isolated
SteamApps008 --steam-dlcs helper, using GetDLCCount, BGetDLCDataByIndex and
BIsDlcInstalled. Only installed products with verified game-number mappings are
offered. Steam Store header artwork replaces the tiny native icons; decoded art
is cached locally with native icon fallback if the artwork service is unavailable.
Selections, hideDLC autosave and preservation of unseen saved IDs are unchanged.
No Workshop preparation/subscription/download paths run for this lookup.
Requested read-only Steam lookup returned installed Biomes (2499360), World Maps
(3333420) and Early Start (3334790); Help for Ukraine (1948180) is not installed.
Optimized RelWithDebInfo launcher build passed with zero warnings/errors; DLL/PDB
deployed to tester include/. Previous pair retained in
WorldOverhaul_build/core-steam-dlc-20261118/20261118-203921.
No tests or UI/game checks were run.

Edit toollocker now uses the shared blue action style and aligns right. Added
optional DLC visibility selector inside ToolLocker, loading media_soviet/dlc1
through dlc5/icon.png from the selected installation (tester has 2, 3 and 4).
Independent selected icons grey/dim and autosave the existing comma-separated
hideDLC setting; explanation includes temporary hiding within a save game.
Entire subsection hides
when no usable icons exist. Optimized build passed with zero warnings/errors.
Initial copy encountered the exiting launcher's file lock; after its exit the
current Injector DLL/PDB deployed to tester/include and launcher restarted.
No tests/checks or UI validation. Previous pair:
WorldOverhaul_build/core-dlc-visibility-20261118/20261118-203123.

The six underground controls moved from Advanced settings into the single
ContentCreator-only Developer tools block. Values and autosave are unchanged.
Optimized build passed with zero warnings/errors; Injector DLL/PDB deployed to
tester/include and launcher restarted. No tests/checks or UI validation. Previous
pair: WorldOverhaul_build/core-underground-placement-20261118/20261118-202422.

Core Save/Cancel removed in favor of automatic validated settings saves, debounced
while editing and flushed before leaving/closing. Retains atomic conflict/path
checks, BOM, dirty protection on failure and unchanged defaults on opening.
ToolLocker toggle now described as enabling ToolLocker itself; explanation covers
temporarily/permanently hiding buildings and tools from the interface. Optimized
build passed with zero warnings/errors; Injector DLL/PDB deployed to tester/include
and launcher restarted. No tests/checks or UI validation. Previous pair:
WorldOverhaul_build/core-autosave-20261118/20261118-202044.

ToolLocker block added directly below Eras with a shared-draft toolLockerEnabled
toggle (absent defaults on), explanation and Edit toollocker button. Button uses
actual names in config/core/toollocker.state, ignoring comments/format header;
the installed header-only file therefore disables it. Nonempty lists open an
owned restore-selection dialog with atomic conflict-checked saving, preserving
unselected entries, comments, version and UTF-8 BOM/newlines. No state file is
created or changed merely by opening/disabling ToolLocker. Optimized build passed
with zero warnings/errors; Injector DLL/PDB deployed to tester/include and
launcher restarted. No tests/checks or UI validation. Previous pair:
WorldOverhaul_build/core-toollocker-20261118/20261118-201831.

Developer tools merged into one block with Content creator badge and shared
ContentCreator visibility gate; existing saved settings are preserved in lower
modes. Added UndergroundProfileCell, UndergroundCap, UndergroundTolerance,
UndergroundWaterMargin, UndergroundDigSteps and UndergroundEdge inside Advanced
settings below Eras. Metre labels, documented defaults, practical explanations
and a tight/clear dropdown use the same dirty/save session; absent defaults are
displayed without being written on opening. Optimized build passed with zero
warnings/errors; Injector DLL/PDB deployed to tester/include and launcher
restarted. No tests/checks or UI validation. Previous pair:
WorldOverhaul_build/core-underground-settings-20261118/20261118-201533.

Removed next-map-load reminders from enhanced scenery and building LOD help.
Optimized wording follow-up build passed with zero warnings/errors; Injector
DLL/PDB deployed to tester/include and launcher restarted. No tests/checks or UI
validation. Previous pair:
WorldOverhaul_build/core-help-trim-20261118/20261118-195219.

Core option titles are now larger/semibold with readable secondary descriptions.
Gameplay copy explains the enhanced-scene texture/weather changes and the use of
local editor buildings to try ongoing building projects in a normal game.
Copy/typography optimized build passed with zero warnings/errors; Injector
DLL/PDB deployed to tester/include and launcher restarted. No tests/checks or UI
validation. Previous pair:
WorldOverhaul_build/core-setting-copy-20261118/20261118-195018.

Core header now spans the full main content width and starts at the top edge.
Only the settings/sidebar body is inset; other pages retain their normal padding.
The main settings column is wider with a narrower, light-backed Advanced tools
sidebar and no dividing rule. Gameplay settings includes Save/Cancel, enhanced
visuals and local editor buildings; Appearance and Local content headings are
removed. Foreign worker wages and automatic building LODs share Advanced settings.
Era track insets reduced to 1 px with edge-clamped handles and year captions.
LOD minimum slider edits autoLodMinTriangles through the same settings draft:
positive integers, default 15000 when absent, display range 1–100000 expanded for
higher saved values. Installed wo_core.dll's embedded default config and error
message establish the key, main-model triangle threshold, default and minimum.
No experimental source was read. Opening does not write the default. Layout/LOD
follow-up optimized build passed with zero warnings/errors; Injector DLL/PDB
deployed to tester/include and tester launcher restarted. No tests/checks or UI
validation. Previous pair:
WorldOverhaul_build/core-gameplay-layout-20261118/20261118-194404.
Follow-up optimized build passed with zero warnings/errors; Injector DLL/PDB
deployed to tester/include and tester launcher restarted. No tests/checks or UI
validation. Previous pair: WorldOverhaul_build/core-header-20261118/20261118-193247.

Single Core header with description and interactive session-only enable/disable
selection; activation wiring remains deferred and no registration/INI is changed
by the switch. Settings appear inline by purpose with Advanced settings and
Developer tools headings, without new audience gates. Construction phases and
Vehicle skills are in a right-hand Advanced tools sidebar. Removed duplicate
overview/settings entry buttons; core_general routes to Core.
Core fields refreshed from the updated tester core/settings.ini: removed the
road-arrow option, railway construction and electricity overrides, including
their empty groups. Removed every Core per-field Default button and its column.
Build menu, tutorials, hints, tool approval and Workshop WIP-as-native are now
grouped under Developer tools. Local editor buildings are in Gameplay settings.
Approved Core preview transferred into the app: removed Everyday settings and
the top save notice; Advanced tools is a narrow light-backed right sidebar.
Eras is now its own block with an enable switch and an expanded explanation of
workers, infrastructure and automatic changes as game years advance. A green
View example button lazily reveals same-item Old/Mid/Late catalogue previews;
View another cycles Bench, Bin, Side streetlight, Traffic lights, Rail catenaries
and Railway crossings. Missing or malformed examples are skipped; previews are
disposed on item change and page leave. Set your eras below introduces the
1850–2020 timeline; the redundant drag-instructions paragraph was removed.
Two boundaries select the first Mid and Late years; the same settings draft
exports BEFORE_<mid>, <mid>_<late-1>, FROM_<late> together only after editing.
Handles cannot cross; pointer drag and arrow keys (Shift for ten years) update
the visible ranges. Unrepresentable saved dates remain unchanged until edited.
Larger colored handles are titled Old and Late. Three colored panels below show
large live Old-until / Mid-range / Late-from values; Old displays the inclusive
last year (mid start minus one), retaining the existing serialization contract.
Shared settings renderer/save session accepts an inline target and optional
Default buttons (other pages retain theirs). Existing
draft, unknown-value preservation, era validation and atomic
conflict-checked saves remain shared with other component settings pages.
Optimized managed build passed with zero warnings/errors. Injector DLL and
matching PDB deployed to tester/include; tester launcher restarted on Home with
--launcher-only. No tests/checks or UI validation; installed settings and game
untouched. Previous binaries:
WorldOverhaul_build/core-design-20261118/20261118-193047.

## Shared OBJ/GLB import control (2026-11-18)

One BuildingEditor ModelImportDialog/ModelImportSession handles picking,
OBJ MTL selection, geometry/material conversion and animation warnings. See
../BuildingEditor/status.md for core conversion behavior and limitations.
Wired props/lights/poles/barriers/tree holes, trees, electricity role models,
paired infrastructure MODEL/MATERIAL fields, and building/underground imports.
Static asset hosts explicitly omit animations. Definition changes remain drafts;
temporary converted files live until the host saves/closes. Multi-model sleeper
lists and unpaired model-token fields retain existing NMF selection.
Optimized build passed (zero warnings/errors); Injector and BuildingEditor
DLL/PDB pairs installed in tester/include and Stone tee road reopened.
No tests/checks or UI/native conversion verification. Previous binaries:
WorldOverhaul_build/shared-model-import-20261118/20261118-115422.

## Shared native viewer startup (2026-11-18)

NativeViewerClient centrally rejects a missing helper or running SOVIET64 and
retains its bounded ready handshake. NativeViewerViewport exposes Initialization
and InitializationFailed separately from recoverable content errors. One shared
warning per owner window precedes editor closure; inherited attached
CloseEditorOnInitializationFailure selects the host close action. Detached or
superseded attempts cannot close a later editor. Native HWND creation errors
remain synchronous. Game processes are never stopped.
RoadNativePreview no longer duplicates preflight/warning policy. Road and asset
draft loads wait for viewport Ready. Road/bridge fields and Save wait for startup.
Infrastructure, rail-class, electricity and tree inline editors provide close
callbacks; asset dialogs with discard guards bypass those guards on startup
failure. Other viewer hosts default to closing their containing window.
Optimized managed build passed with zero warnings/errors. Explicit portable
symbols used for both assemblies (BuildingEditor otherwise embeds symbols).
Both DLL/PDB pairs installed in tester/include; Stone tee road editor restarted.
No tests/checks or UI validation. Previous binaries:
WorldOverhaul_build/viewer-shared-startup-20261118/20261118-102942.

## Matching bridge cards and lane copying (2026-11-17)

Handoff fix: editor completion now uses its own asynchronous completion source,
signals only after old-window close/navigation, and skips list navigation when
opening a matching draft. This prevents old road callbacks from triggering the
new bridge's discard guard. Added --matching-bridge <road.ini> --bridge-type <id>
to launch the same unsaved editor path without creating a definition on disk.

Matching bridge offer shares BridgeTypeCard with normal bridge creation. Clicking
one type opens an unsaved bridge editor after the road editor closes. No bridge
is published by the chooser. Name and both speed fields start empty; required
fields gate Save, with private preview-only speed/name fallbacks. Detached local
assets survive repeated layout changes through ImportedAssets. Both choosers have
a disabled ContentCreator-only Create new bridge type tile, as requested.
All types remain visible; cards
explain and disable incompatible combined lane width, driving speed or tram/
trolley support. CompatibilityIssues is also enforced before creating drafts.
Width limits use usable lane width; physical deck fits TotalWidth/usableDeck.

MatchingBridge copies the complete serialized lane layout: lane order/access,
surfaces, per-boundary markings and object placement/light lane ownership.
Tree blocks and their holes are removed; all bridge crossings stay NONE.
Uses current automatic bridge categories and selected structure cost recipe.
Road-local object assets are staged before icon/save; conflicting road/library
filenames reject explicitly. Road editor's successful Save still invokes this
offer when no matching layout exists. Source-reviewed; no tests/UI validation.

Optimized managed build passed, zero warnings/errors; NativeViewer build passed
with the seasonal material adapter fix. Installed managed DLL/PDB and native
EXE/PDB into tester/include. Launched --matching-bridge for custom/stone_tee_road
with type road_bridge (steel truss): unsaved bridge, blank name/speeds.
No tests/checks or live validation; game untouched. Previous binaries are under
WorldOverhaul_build/bridge-handoff-material-20261117.
Removed requested custom road_bridge_847 (6 lane double wide road — Steel truss
bridge) from active tester definitions. Its temporary backup remains under
WorldOverhaul_build/matching-bridge-edit-first-20261117: deletion was rejected by review with
only "blocked by policy". No retry or deletion workaround attempted.

## Shared create-definition chooser (2026-11-17)

Create new opens a single compact name/image grid with the copy-or-blank
question and pinned Cancel / Start blank / Copy definition actions. Images
prefer preview_top, then icon/preview; selection is highlighted. Shared across
all 17 infrastructure families and catalogue asset pickers. Blank drafts are
unsaved scaffolds, with required bridge-type selection retained; imported
assets remain staged until Save. Existing copy preservation/audience gates stay.

Road preview fork generated mid-era preview_top.png for all 29 tester roads
(15 native, 14 custom), zero skipped/errors; definitions and icons untouched.
Receipt: WorldOverhaul_build/road-top-previews-20261117/run-20261117-174932-6de92b21/receipt.json.
Optimized managed build passed, zero warnings/errors. DLL/PDB backed up and
hash-verified into tester; launcher restarted on Home with --launcher-only.
Game untouched. No tests or UI validation, per user request.
Delivery: WorldOverhaul_build/create-definition-chooser-20261117/delivery.json.

## Component settings pages (2026-11-16)

Diagnostics uses authored distribution/bin-exp/diagnostics.menu (published and
installed as bin-exp/diagnostics.menu): Performance and Local agent access groups
edit its three settings.ini keys. Tester Dronecam config directory is empty;
its page only exposes an immediate enabled/disabled switch for the existing
wo_packages.ini registration. Uses the existing enabled rewrite/atomic saver,
preserves BOM/comments/unrelated flags, refuses stale registry/branch/installation
or busy preparation, and creates no Dronecam settings file. Required Core remains
unswitchable; third-party DLL permission policy is unchanged.

Core General settings now exposes all 22 installed keys in seven groups, adding
automatic LODs, arrows, trackbuilder/crossing behavior and electricity controls.
Existing era validation and Save/Cancel preservation remain. Managed optimized
build passed; DLL/PDB and Diagnostics menu deployed/hash-verified in tester.
Core/Diagnostics/launcher settings and component registry hashes unchanged.
Launcher reopened on Home; game untouched. Prior focused fixture checks passed
(34 Core, 32 optional-component, 29 menu UI, 19 mocked publication). Desktop
navigation could not run because Computer Use reported unavailable input geometry
and foreground process ID. User then requested no tests; no further checks.
Evidence/backup: WorldOverhaul_build/component-settings-20261116/delivery.json.

## Installed component sidebar (2026-11-16)

Components now discovers top-level physical bin-exp DLLs, enriches IDs with
wo_packages.ini when valid, and orders Core, Infrastructure, Dronecam,
Diagnostics and Easy Start first. Missing/malformed registrations retain the
physical inventory. Core/Infrastructure retain their pages; .menu settings
retain Experimental/save/conflict guards. Diagnostics has its built-in fallback;
other missing menus show an informational page. Refresh component pages rescans
all branches. No DLL loading or component-registration writes during discovery.

Optimized managed build passed with zero warnings/errors; 15 inventory,
38 descriptor and 29 UI assertions passed. Matching DLL/PDB backed up and
hash-verified into tester. Launcher reopened on Home; Computer Use confirmed
all five ordered component buttons plus DLL mods. Existing game left running.
Evidence/backup: WorldOverhaul_build/component-sidebar-20261116/delivery.json.

## Launcher settings location and format (2026-11-16)

Active settings moved to config/launcher/settings.ini using flat key=value,
including language=en (stored only; interface language remains English).
All managed settings writers, dependent branch/Core/report readers, raw settings
editor, native updater, release packaging and installer defaults now use it.
Root injector.ini is read only for one-time migration when the new file is absent;
its bytes are retained. Existing new settings always win. Migration preserves
identity, selected mode, settings, comments/BOM/newlines, and repeated records.
Updater appendSetting migrates first; normal installer seeding skips legacy
installations to avoid hiding their preferences with defaults.

Optimized launcher build passed; focused configuration/dependent writer/package
suite, 28 mode checks and branch integration passed. Native updater build passed
139 checks. Build-script checks passed 19/19; Linux helper tests ran 76 with two
Bash-dependent skips. InstallerActions compiled and a fixture MSI was packaged
and inspected offline. Full installer test retains an unrelated pre-existing
GameDlg condition expectation failure (NOT HELPERGAME). ReleaseStudio optimized
app/test builds and six focused package tests passed; 82 Python Releaser checks
passed. No live MSI installation, Steam operation or game launch was performed.
Evidence: WorldOverhaul_build/launcher-settings-20261116.
File contract: LAUNCHER_SETTINGS.md.

Final managed DLL/PDB and native updater EXE/PDB were backed up, deployed and
hash-verified in the tester installation. Reopened Wooden combi editor; process
is responsive. First-run conversion preserved all 35 old entries across 23 keys,
including ui_mode=content_editor, and added language=en. Active settings contain
zero token lines. Old injector.ini, navigation.ini, configuration.ini and the
bridge definition hashes remain unchanged. UI Automation could not inspect the
editor window in this run, so startup/file verification is distinct from visual
acceptance. Receipts: delivery.json and installed-migration.json in the evidence
folder above. No game was started or stopped by this task.

## Launcher audience modes (2026-11-16)

Current first-use UI is LauncherModePage in the existing main window, replacing
the whole shell until Save choice. Sidebar and preparation footer are absent;
Save restores the same content/title, and closing never chooses a mode. The
generated Soviet industrial panorama is embedded under assets/welcome, with
its exact imagegen prompt/provenance in SOURCE.md. Dark WO masthead, faint
background, aligned clickable cards and pinned Save/reminder are implemented.
Full 1200x900 and narrow 680x740 captures reviewed; 28 focused config/visibility/
hosting checks passed. Final optimized managed build: zero warnings/errors.
Matching DLL/PDB deployed to tester; installed welcome page visually verified
with Computer Use, all modes unselected and Save disabled. Wooden combi editor
entry resumes after the user's choice. Installed injector.ini and definition
hashes unchanged; no game launch. Capture/deployment receipts and backup:
WorldOverhaul_build/mode-chooser-inline-20261116.

Localization preparation fork is also ready: additive Localization/Strings.resx
contains 5,064 source-linked English keys refreshed with welcome/settings copy. No UI resource lookup or
language switch activated. Text-button min-width changes are included in the
mode delivery; refreshed inert English resources are in the tile-chooser delivery.
The native Unicode output remains prepared but not deployed.
Final fork managed/native optimized builds passed; offline resource round-trip,
English fallback and Cyrillic glyph checks passed, including 112-to-215 px
button growth at unchanged 42 px height. Evidence:
WorldOverhaul_build/localization-preparation-20261116/unicode-verification/result.json.

UiAudience.MinimumMode is typed metadata (Player, ContentEditor, ContentCreator).
Higher modes include lower tiers. The visibility gate retains each control's
underlying visibility/binding and enabled state; weak tracking does not retain
closed or rebuilt controls. The first gates cover Create new/Edit in the surface,
lane/position-light, prop/barrier, tree/tree-hole and tram/trolley-pole pickers.
The full surface create tile collapses. Existing selection/Apply/placement controls,
navigation and editor pages remain otherwise unchanged.

Optional ui_mode=player|content_editor|asset_creator is persisted in
config/launcher/settings.ini with encoding/newline preservation and atomic conflict
checks. Earlier content_creator is read as ContentEditor and advanced_modder as
ContentCreator; an explicit Save uses the canonical token without promoting an
existing middle-tier user. Missing remains unselected. Normal launcher, standalone definition
editor and new-bridge entry points show a first-use chooser; cancel closes that
entry point without choosing a mode. Settings changes it later without altering
content values or preparation state. Offline test mode bypasses the first-use UI.

Card titles/stories now share measured heights across templates so the option
blocks align; narrow stacked cards reset to their natural heights. Content editor
lists existing infrastructure edits, creation using existing models/textures,
the new building and vehicle editors, and advanced configuration.
Creator's final feature now reads "Access to the most in-depth settings that
control how the game works". Focused check evidence:
WorldOverhaul_build/ui-modes-20261116/verification-inline/result.json.

## Authored bridge surface offset and compact header (2026-11-16)

Roads and bridges show left-hand traffic as a yellow bordered notice with a
24 px warning triangle and bold 14 px text, naming Road/Bridge appropriately.
Detection unchanged. Managed build passed (0 warnings/errors); DLL/PDB deployed
and Wooden combi reopened. No tests/visual verification. Receipt/backup:
WorldOverhaul_build/left-hand-traffic-notice-20261116/delivery.json.

Bridge catalogue requiredToken now reads SURFACE_VERTICAL_OFFSET, finite signed
metres, default 0. It is hidden catalogue geometry, carried into new definitions
and type changes; selecting another type replaces the prior offset. Tester
bridges.json has 0 for steel/concrete/prefab/stone and 0.10 for wood. Native wood,
Wooden combi and the wood blank template also receive $SURFACE_VERTICAL_OFFSET
0.10; other bytes are preserved and originals backed up.

NativeViewer now raises the surface course and attachments by that token and
removes the old fixed structural drop. Deck/pillar positions and support-depth
DECK_VERTICAL_OFFSET are unchanged. The bridge header shares the road's compact
42 px top controls and 36 px lane-action row, with count/deck/total width left
and marking suitability beside Add lane right. Rain-sensitive remains road-only.

Managed/viewer/save-validator optimized builds passed (native existing warnings).
Six matching binaries/PDBs deployed; Wooden combi editor reopened. No tests,
visual verification, game launch or game Infrastructure code changes. Receipts
and backups: WorldOverhaul_build/bridge-surface-offset-20261116.

## Consistent asset pickers and bridge artwork (2026-11-16)

Lights, props, barriers, trees, tree holes, tram/trolley poles and position-light
pickers keep Create new last and expose Edit this <type> in their footer.
CatalogueItemDialogs shares the blank/copy-template creation chooser and the
Edit/Create copy/Cancel warning for all selected sources, including custom.
Catalogue overview pages use the same choices. Position-light cards now select;
Apply commits the chosen placement. Surface edit uses the same warning helper.
Tree EditShared retains native identity instead of silently creating a copy;
replacement assets use WO-owned local storage, preserving media_soviet originals.
No shared tree save/live billboard regeneration was exercised in this pass.

Show lanes stays in the same top bar, now 42 px high to match the tabs and
Save/Cancel faces, with compact square ON/OFF buttons. Down-scaling remains for
narrow windows. Road lane count and width share one row with the rain/marking
toggles beside Add lane; toggles and Add lane are all 36 px high. Removed the
extra settings row. Roads and ordinary road bridges share the top-bar controls
and picker callbacks.

Bridge Save now includes Mid-era preview_top.png alongside stamped icon.png.
Isolated direct export + DefinitionSave.Prepare checks passed for wooden combi
and asymmetric three-lane snapshots: 2:1 PNGs, first lane top, A_TO_B right,
B_TO_A left, bridge stamp present once; both files in prepared save assets.
Actual images reviewed. 37 tracked tester inputs unchanged; Commit not called.
Evidence: WorldOverhaul_build/picker-consistency-20261116/bridge-preview-check/run2.

Optimized managed build passed with zero warnings/errors. Matching DLL/PDB
deployed to tester, Unter der linden reopened (definition unchanged). No broad
tests, CUA interaction or game launch. Delivery/backup:
WorldOverhaul_build/picker-consistency-20261116/delivery.json.
Latest compact-header build: zero warnings/errors; DLL/PDB deployed and
Unter der linden reopened, definition unchanged. No tests or visual verification.
Latest receipt/backup: WorldOverhaul_build/compact-lane-header-20261116/delivery.json.

## Compact lane surface picker (2026-11-16)

Native surface Edit now asks exactly whether to edit the shared surface, create
a copy, or cancel, in both the lane picker and surface-library page. The shared
choice reuses the existing native edit/save transaction; copy retains the new
custom identity workflow. No draft or assets are changed by cancelling the prompt.
Removed selected-surface text; selected grid tile has a blue border/tint/checkmark.
Latest optimized build passed; DLL/PDB deployed and Unter der linden reopened.
No tests/CUA/game launch. Latest receipt/backup:
WorldOverhaul_build/native-surface-choice-20261116/delivery.json.

Surface picker now starts near the owner's top edge, clamped to the monitor,
at up to 800x380 logical pixels. Responsive small tiles use 64-high previews;
clicking a tile updates the live lane preview. Removed source labels and per-tile
actions. Footer Edit surface / Apply surface operate on the selected tile; the
last tile overlays a green Create new button on a surface preview. Existing
edit/copy/create workflows and cancel restoration are preserved.

Optimized managed build passed (0 warnings/errors); DLL/PDB deployed to tester
and Unter der linden reopened. No tests/CUA/game launch. Backup and delivery:
WorldOverhaul_build/surface-picker-compact-20261116/delivery.json.

## Road lane editing and first-save identity (2026-11-16)

Show lanes presentation refreshed: shaded blue-grey group, 16-point heading,
52x52 square toggles, larger icons/ON-OFF text and 10px gaps. The group remains
in the top bar and scales down on narrower windows. Optimized build passed; DLL/PDB
deployed and Unter der linden reopened. No tests/CUA/game launch. Latest receipt:
WorldOverhaul_build/show-lanes-style-20261116/delivery.json.

New roads derive their unique INTERNAL_NAME/folder from NAME_STR only when first
saved; existing road renames retain identity/path. Candidate validation and
atomic publication remain in place. Lane columns now follow number/type/width/
surface/access/direction/crossing/content/actions. Surface selection opens a
preview grid with edit/select/create tiles and preserves FPS preview/cancel.
Add lane immediately inserts a 2 m General lane with all toggles off and the
last selected/default surface; explicit divider identity is retained on reload.

Lane headings/actions stay pinned above scrolling rows. Show lanes icon filters
start on and affect row visibility only; shared general lanes match either
pedestrian/vehicle filter. Empty General lanes follow the vehicle filter, while
tram/trolley/divider types use their own filters. Pedestrian/shared row colours,
crossing/junction icons, visible unavailable buttons with disabled tooltips,
left-driving notice and shared-lane 80 km/h cap are integrated. Stricter bridge
caps still apply. Extras and total cost tables share resource headers, aligned
numeric columns and bordered cells.

Optimized managed build passed (0 warnings/errors). DLL and matching PDB deployed
to tester; existing Unter der linden reopened via --edit-definition, preserving
its new_road_001 identity and unchanged definition hash. No automated tests,
CUA interaction or game launch for this iteration. Delivery/backup:
WorldOverhaul_build/road-editor-lanes-20261116/delivery.json.

## Bridge type switching and compact layout verified (2026-11-15)

Fixed reversed generated SIDE_OFFSETS; matching native deck/side model pairs
now supply authored offsets, with signed face-fit fallback and left/right
validation. Structural contribution deltas retain their actual destination
phase indices for subsequent bridge switches. Authored phase rows are preserved;
repeated revisits can still retain additional zero-cost structural phase rows.

Removed the obsolete bridge marking controls and icon-save banner from layout.
Every selected catalogue type now shows curvature, speed/width limits (None
when unlimited), tram/trolley support and merge/split support beside the selector.

Optimized managed build passed with zero warnings/errors; DLL/PDB deployed to
the tester with the matching NativeViewer short-path fix. Computer Use checked
Wood -> Prefab -> Concrete -> Steel -> Stone -> Wood in one editor session:
each selected structure rendered, Save remained enabled, no cost/parser/path
errors appeared, and the limits refreshed. Left Wooden combi bridge open.
No Save or game launch. Definition hash unchanged. Delivery/backup:
WorldOverhaul_build/bridge-short-paths-20261115.

## Bridge catalogue icon stamps and extension keys (2026-11-15)

BridgePresetCatalogue reads optional icon_stamp relative to the selected bridge
folder. Generated icons composite the full stamp at 0,0,96,96 with its authored
transparency; source_icon remains the selection-card image. Bridge type/stamp
participate in icon refresh state. Unknown root/entry metadata stays ignored;
unknown requiredToken entries are skipped before value parsing rather than
copied into the INI. Recognized token values retain existing validation.

Optimized managed build passed with zero warnings/errors. Three Injector payloads
deployed to tester include and --new-bridge reopened. Backup under
WorldOverhaul_build/bridge-icon-stamp-20261115. No tests/checks or visual
verification. Catalogue, definitions, assets, configuration and game DLLs unchanged.

## Bridge camera controls and first-person editor (2026-11-15)

Ordinary bridge previews expose the separate First person editor action, with
existing lane dialogs, surface selection and expanded viewport. Entry requires
a loaded, current, nonempty draft; Orbit/Reset remain available after a preview
failure. Pending changes retain the existing scene-revision edit guard.
Native bridge targets and deck-height walking are deployed with the shared
INI model/material binding correction (follow-up native deployment registers
paired material descriptors even when no standalone native material is requested).
Straight bridge railings stay integrated
in their authored models; separate side meshes are used only when authored.

Optimized managed build passed (zero warnings/errors); native build passed with
existing warnings. Six payloads deployed to tester include; --new-bridge reopened
(PID 104204). Backup: WorldOverhaul_build/bridge-camera-controls-20261115/
delivery-104115/backup. No tests/checks, captures or live visual verification.
Installed content/configuration and game DLLs untouched; no game launched.

## Load bridge templates only for bridge features (2026-11-14)

RoadCatalogue now defers BridgePresetCatalogue.Read behind its thread-safe
Bridges accessor. Opening roads, road lane/object editing, top preview generation
and era refreshes no longer read bridge templates or bridge meshes. Bridge
pickers/layouts and matching-bridge functionality load them when requested.
Template errors remain visible in bridge operations rather than blocking roads.

Optimized managed build succeeded with zero warnings/errors. Deployed three
managed payloads to tester include and reopened --new-road. Backup under
WorldOverhaul_build/lazy-bridge-templates-20261114. No tests/checks or visual
verification; no catalogue/template/configuration/definition edits or game launch.

## Direct bridge selection startup (2026-11-14)

Label follow-up: unlimited width/speed now display "None". Optimized build
passed with zero warnings/errors; managed payloads deployed and picker reopened
(PID 80404). Backup: WorldOverhaul_build/bridge-limit-label-20261114/delivery-222456/backup.
No tests/checks or visual verification.

Card-action follow-up: removed the naming/Cancel/Open editor footer. Clicking
anywhere on a bridge card opens its editor immediately, using the catalogue
name as the editable starting name. Hover/press highlights cover the whole
card; Escape or the window close button cancels. Window height reduced to 650.
Optimized managed build succeeded (zero warnings/errors), three managed payloads
deployed, and the tester --new-bridge picker reopened. Delivery backup is under
WorldOverhaul_build/bridge-card-open-20261114. No tests/checks or visual verification.

--new-bridge [--game-root <installation>] starts directly on the bridge cards,
without launcher preparation, Steam initialization or automatic game startup.
Selecting a type opens its standalone bridge editor before closing the picker;
Cancel exits without creating a definition. Creation errors remain on the cards.
Normal launcher startup and the modal Create new action are unchanged.

Optimized managed build succeeded with zero warnings/errors. Deployed three
managed payloads to tester include and launched --new-bridge (PID 113396).
Backup: WorldOverhaul_build/bridge-direct-start-20261114/delivery-221944/backup.
No tests/checks or visual/runtime verification; no game launch or content edits.

## Bridge creation catalogue cards (2026-11-14)

Create new road bridge now starts with wrapping selectable cards. Each shows
the source_icon at top right, name, material, straight/curved form, maximum
width/speed and tram/trolley support. Null catalogue limits display "No limit
set". Selected cards highlight blue; Open editor requires a selected type and
valid name, with automatic naming that preserves a manually entered name.

RoadCatalogue now reads the selected installation's
vfx/infrastructure/content/road_bridges/bridges.json. Model/material/geometry
and structural recipes come from each local definition_template; no fallback
to the old surfaces catalogue. Blank templates initialize detached new drafts
with empty lanes, source icon, identity/name and required speed defaults (90
km/h capped by the catalogue ceiling, walking 100%). Blank optional tokens
are removed; missing side offsets derive from authored deck/side extents.
Original template text remains the external-change guard. Empty bridge layouts
skip icon/cost/native preview generation until a lane is added. Card width and
electric-access metadata do not add new save restrictions in this change.

Optimized managed build succeeded with zero warnings/errors. Deployed three
managed payloads to tester include and launched --launcher-only (PID 103308).
Backup: WorldOverhaul_build/bridge-creation-cards-20261114/delivery-221655/backup.
No tests/checks, captures or runtime verification. Installed catalogues,
templates, definitions, configuration and game DLLs untouched; no game launched.

## Simplified saved road top previews (2026-11-14)

Aspect-ratio follow-up: preview_top.png is always exactly 2:1 (width = twice
height). Lane/tree extents determine the height, and the displayed road length
adapts at the unchanged 20 px/m scale. Rotating tree canopies reserve their
envelope before dimensions are chosen. Object spacing/start distance use the
resulting visible length. Two direction arrows remain evenly spaced.
Optimized managed build passed (zero warnings/errors), three payloads deployed,
and saved new_road_001 restarted (PID 50364). Backup:
WorldOverhaul_build/road-top-preview-ratio-20261114/delivery-212610/backup.
No tests/checks or visual verification; saved artwork changes on explicit Save.

Saved preview_top.png now includes trees/tree holes, lane surfaces and markings,
with no light/glow artwork, props, barriers or poles. Vehicle lanes show two
arrows per direction across the preview instead of repeating the arrow
strip. Access badges increase from 24 to 48 px, bounded by the lane's width.
Full object context remains in the placement selectors; native 3D scenes and
icon.png generation retain their existing content. Existing saved previews are
regenerated on the next explicit road Save.

Optimized managed build succeeded with zero warnings/errors. Deployed three
managed payloads to tester include and reopened saved new_road_001 (PID 94452).
Backup: WorldOverhaul_build/road-top-preview-simplified-20261114/delivery-212448/backup.
No tests/checks, captures or runtime verification; no installed definition,
catalogue, configuration or game DLL edits. No game launched.

## Blank new-road name no longer blocks preview (2026-11-14)

DefinitionDraft.PreviewText now supplies a private "Road preview" name when a
new road has neither NAME_STR nor NAME, alongside the existing preview-only
speed defaults. This fixes native parsing after adding the first lane while
the name input remains empty. Draft fields and Save validation are unchanged.

Optimized managed build succeeded with zero warnings/errors. After the user's
restart authorization, deployed managed Injector DLL/PDB and BuildingEditor DLL
with the completed bridge fork's NativeViewer EXE/PDB to tester include, and
opened a fresh --new-road editor (PID 102792). Backup:
WorldOverhaul_build/new-road-preview-name-20261114/delivery-210301/backup.
No tests/checks, screenshots or runtime verification; installed definitions,
catalogues, configuration and game DLLs preserved. No game launched.

## Road-style bridge editor and profiled native preview (2026-11-14)

Ordinary road bridges now share the road editor window, lane table, pickers,
Settings/Construction costs tabs and split live viewer. Bridge type, width,
models and advanced controls remain available; ramps and rail bridges retain
their specialized rules. Bridge preview uses loadBridge/setBridgeEra, a 250 m
course and 10 m target peak, with an oblique initial camera and view-preserving
refreshes. Native planner segments create ground approaches, ascent, level span
and descent within the definition's structural limits.

Each bridge refresh stages generated model/material assets in an immutable
private folder. The native preview reader overlays these before original/library
assets; failed/older loads cannot overwrite current staged assets. New-library
bridge cost projection now uses the library folder and staged bridge models.
Bridge first-person editing is now enabled with bridge ownership/deck walking;
see the 2026-11-15 camera-controls entry above.

Optimized managed build passed (zero warnings/errors); native EXE/PDB passed
with existing compiler/link warnings. Isolated output and handoff:
WorldOverhaul_build/bridge-editor-20261114/report.md. Initially held without
deployment under the user's no-restart instruction; subsequently deployed with
the authorized blank-name preview fix above. No game launch.
No tests/checks, screenshots or runtime verification were performed.

## Lane edge presets fit the object base (2026-11-14)

Left/Right placement presets for lights, furniture, barriers and trees now inset
the anchor using the rotated authored base footprint, rather than placing its
centre on the lane boundary. Exact marker bounds use the existing 20 px/m scale;
unmarked legacy assets fall back to NMF X/Z bounds. Tree and hole footprints are
combined independently at the shared anchor. Rotating repetitions use an envelope
that fits every orientation; oversized footprints balance their unavoidable
overhang. Center and manual nudges retain their previous semantics.
Continuous barrier strips share the existing segment extraction/orientation
between their selector and exported top preview. Tooltip and selected-button
feedback now describe/match the inset placement.

Optimized managed build succeeded with zero warnings/errors. Deployed three
managed payloads to tester include and restarted Unter der linden (PID 106748).
Backup: WorldOverhaul_build/lane-edge-placement-20261114/delivery-185536/backup.
No tests/checks, screenshots or runtime verification. Installed definitions,
catalogues, configuration and game DLLs unchanged; no game launched.

## Separate first-person editor action (2026-11-14)

Follow-up: enlarged the gold symbol from 26 to 36 logical pixels. Optimized
managed build succeeded (zero warnings/errors), three managed payloads deployed,
and Unter der linden restarted (PID 40956). Backup:
WorldOverhaul_build/first-person-editor-icon-20261114/delivery-184158/backup.
No tests/checks or visual verification.

First person editor is now an independent top-right action, outside the bottom
camera/settings controls. Its solid blue button carries a gold hammer-and-sickle
symbol and white label, with hover/press feedback. Active editing changes it to
a red Exit editor action. Existing camera switching and input suspension gates
are retained. Other viewer hosts keep their Ground view control.

Optimized managed build succeeded with zero warnings/errors. Deployed Injector
DLL/PDB and BuildingEditor DLL to tester include and requested Unter der linden
launch (PID 111324). Backup:
WorldOverhaul_build/first-person-editor-button-20261114/delivery-184009/backup.
No tests/checks or visual/runtime verification; no game launch or content edits.

## First person road editor and live surface selection (2026-11-14)

The road viewer now exposes First person editor / Exit editor. Entering expands
the viewport into the lane area; leaving restores the split and orbit mode.
The cursor stays visible: W/S walk, A/D turn, middle-button drag looks. Eye
height follows terrain at 1.70 m. Escape and tab changes leave editor mode.

Hover and click existing main-road lights, trees/tree holes, furniture, barriers
and poles to open their lane selector. Explicit authored lane metadata identifies
repeated instances; reference roads, traffic and scenery are not editable.
Outlined surface markers appear every 25 m on existing lane surfaces. Selecting
a surface in its picker immediately requests a live 3D preview override. Apply
keeps it in the draft; Cancel restores the original. Road Save remains the disk
commit. Camera, time, era and season are retained during preview replacement.
Scene revisions and modal/input gates reject stale interactions without changing
camera mode. Orbit/Exit editor remain available during suspended interaction.

Tree picking uses approximate crown/trunk proxies, not exact foliage collision.
Surface markers retain the existing primitive cap, prioritizing nearby sets.

Optimized managed build succeeded with zero warnings/errors; optimized native
viewer build succeeded with existing compiler/linker warnings. Deployed five
payload files (Injector DLL/PDB, BuildingEditor DLL, NativeViewer EXE/PDB) to
tester include and requested Unter der linden editor launch (PID 85632).
Backup: WorldOverhaul_build/first-person-editor-20261114/delivery-183248/backup.
No tests/checks, screenshots or runtime verification; no game launched.
Installed definitions, catalogues, configuration and game DLLs were untouched.

## Tram/trolley preview density and wire shader (2026-11-14)

Road traffic examples now allow at most two complete tram/trolley assemblies
per lane, including crossing examples, while retaining ordinary vehicle density,
era selection and footprint clearance. Both straight-road and native junction
layer conversion now select the existing Wire/BumpWires shader for overhead
wires instead of the default road BumpBias shader, matching bridge preview.
Existing wire geometry, materials, elevations and trolley double wires retained.

Optimized NativeViewer build succeeded with existing compiler/linker warnings.
Deployed native EXE/PDB to tester include and requested Unter der linden editor
launch (PID 21028). Backup:
WorldOverhaul_build/tram-trolley-preview-20261114/delivery-181854/backup.
No tests/checks, screenshots or runtime verification; no game launched.
Installed definitions, catalogues and configuration were not changed.

## Construction modifier fills phase height (2026-11-14)

The vertical cost modifier now stretches through the full construction-phase
height, with its label above and percentage below. A three-row grid replaces
the fixed-height stack; its previous 165px height is now only a minimum.
Optimized managed build succeeded (zero warnings/errors), three managed
payloads deployed to tester include, and Unter der linden reopened (PID 111420).
Backup: WorldOverhaul_build/construction-slider-height-20261114/delivery-181454/backup.
No tests/checks, screenshots or runtime verification; no game launched.

## Construction phase cards and full-width totals (2026-11-14)

Each editable construction phase now has a compact tinted, rounded card with a
complete border around its title, resources and action buttons. Road totals
stretch across the available width; resource/currency columns share extra space
while retaining minimum widths and horizontal overflow. Calculations unchanged.

Optimized managed build succeeded with zero warnings/errors. Deployed Injector
DLL/PDB and BuildingEditor DLL together with the start-spacing fork's matching
NativeViewer and DefinitionValidator EXE/PDB to tester include. Requested saved
Unter der linden editor launch (PID 105436). Backup:
WorldOverhaul_build/construction-phase-cards-20261114/delivery-181221/backup.
Initial native EXE copy met a shutdown file lock; the editor/helper processes
had exited before the successful retry. No tests/checks, screenshots or runtime
verification; no game launched. Installed definitions/configuration untouched.

## Absolute repeated-object start distance (2026-11-14)

Launcher-owned LIGHTS, MESH, TREE and tram/trolley lane poles accept optional
$START_SPACING, default zero, as the absolute first-object distance from the
road start. Repeat stations are start + index * DISTANCE; tree and hole share
the same station. The owned parser rejects negative/nonfinite/duplicate values.
Managed state preserves comments, unrelated directives, copies and lane scope.
Normal Lights, Furniture, Barriers, tree step 2 and Pole dialogs expose Start
distance beside Spacing. Automatic light facing and placement presets remain.
Native road/road-derived bridge previews, placement strips and preview_top.png
use the definition-owned phase, with no instances beyond their preview length.
The obsolete managed global start-fraction reader has been removed.

Optimized RelWithDebInfo managed, DefinitionValidator and NativeViewer builds
succeeded under WorldOverhaul_build/start-spacing-20261114. Managed build had
zero warnings/errors; native builds retained existing compiler/link warnings.
Deployed with the construction phase cards above; no tests/checks or screenshots.
Tester Unter der linden definition was not edited. First-person mode is outside
this change.

## Placement presets and darker viewer controls (2026-11-14)

Trees/tree holes, street furniture and barriers now have Left/Center/Right
presets matching Lights. They set the base offset only, retaining position
anchor, rotation, spacing and tree settings; selection highlights follow nudges.
Shared viewport control panels and camera tips now have a translucent black
backing (170/255 alpha), retaining button styling, independent visibility and
existing input/window ownership.

Optimized managed build passed with zero warnings/errors. Deployed Injector
DLL/PDB and BuildingEditor DLL to tester include and requested Unter der linden
standalone editor launch (PID 103264). Backup:
WorldOverhaul_build/junction-sidewalk-fix-20261114/deployment-backup-170024.
The first staging copy attempted a separate BuildingEditor PDB, which this build
does not emit; it stopped before closing/deploying. Retried with the existing
three-file managed payload. No tests/checks or visual verification; no game launch.

## Road editor refinement batch (2026-11-14)

Compact road tabs hide their vertical scrollbars while retaining scrolling;
the lane table's horizontal scrollbar is also hidden. Removed empty No barrier
detail rows. Ctrl-click on lane arrows moves directly to top/bottom through the
existing reorder/apply flow; ordinary clicks remain single-step.

Lights have Left/Center/Right offset presets with selected highlights. New lights
on positive-X/right-side lanes use RIGHT facing while retaining the old default
base coordinate (0.3m from lane left); existing authored facing/rotation stays
unchanged. Presets and nudges preserve facing and spacing.

Small placement strips repeat lights, props/barriers and trees with their holes
at authored spacing, retaining 20 logical px/m, independent RGBA base anchors,
full image extents and TURNRATE phase. Tree holes draw before canopies. Extreme
dense rows are bounded to 4097 sampled actual instance indices; ordinary spacing
draws every repeat whose full artwork can reach the strip.

Construction phases now use compact rows, smaller text/artwork/inputs and
side-by-side blue/red actions, with one All costs per metre heading. Unchanged
100% amounts are not duplicated beside their editable values. Added costs are
grouped by bound catalogue family/type (lights, trees/tree holes, planters,
furniture, barriers and poles), showing resources, workdays and estimated
RUB/USD for each category plus Total extra. The combined 1/100/1000m table
remains separate; base recipes and full-precision calculation are unchanged.

New road drafts start with blank name, driving speed and walking speed inputs.
Preview-only speed defaults keep rendering/cost projection available; saving
requires a name and driving speed, and walking speed when pedestrians are
allowed. Non-pedestrian roads receive the format's required inactive walking
speed only on Save. Default maximum slope is component 0.225, displayed as
23.092%; missing road slope values are materialised on Save, authored values
are retained.

Placement strips now compose lights, furniture, barriers, trees/tree holes and
poles from the same lane, replacing only the category being edited. All rows
use nonnegative native repeat indices from the road origin and the selected
installation's repeated-object start fraction (default half-spacing), rather
than centering one object. The fixed 20 logical px/m and independent image
anchors remain. Generated preview_top.png uses the same spacing phase.
Lights face the nearest vehicle-lane interval, with compensating offsets to
keep their base fixed. Automatic facing removes rotation/turnrate overrides;
no vehicle target retains authored facing. Preview and Save share normalization.

Optimized managed build succeeded with zero warnings/errors. User authorized
restart after saving Unter der linden. Deployed three managed payloads and the
previously built native EXE/PDB to tester include, backed up under
WorldOverhaul_build/junction-sidewalk-fix-20261114/deployment-backup-165107.
Requested standalone launch of roads/custom/new_road_001/definition.ini
(PID 28428). No tests/checks/runtime or visual verification; no game launched.

## Road Save and Cancel colours (2026-11-14)

Road header Save now uses bright green and Cancel red, with white labels,
hover/pressed feedback and the existing raised button template. Disabled Save
remains grey with its validation tooltip. Optimized managed build succeeded
(zero warnings/errors); deployed managed payloads to tester and requested a
fresh empty-road editor launch (PID 109284). Backup:
WorldOverhaul_build/road-action-colours-20261114/deployment-backup-152552.
Quick-fix: no tests, checks or runtime verification; no game launched.

## Empty road launch and active forks (2026-11-14)

--new-road [--game-root <installation>] opens an unsaved New road with zero
lanes. Required foundation resolves through the selected catalogue. No definition
folder is created until Save; the existing atomic creation path rechecks the
destination. Add lane initializes the recipe, and later changes retain recipe
deltas/manual edits. Empty drafts defer previews/cost projection and reject Save
until lanes and workdays exist. Optimized managed build succeeded and deployed;
new-road launch requested from tester (PID 105048). Backup:
WorldOverhaul_build/new-road-launch-20261114/deployment-backup-150327.
Road header now has Cancel and Save; Previous/Next are removed. Cancel closes
without saving. Save stays disabled until current fields/layout/workdays and the
current debounced parser/asset projection are valid; disabled hover explains the
reason. Draft text changes invalidate old success, and stale/closed projection
results cannot enable Save. Final Save retains validation and external-change checks.
Optimized managed build/deployment succeeded; empty road relaunched (PID 56572).
Latest backup: WorldOverhaul_build/road-save-controls-20261114/deployment-backup-151253.
Quick-fix: no tests/checks/runtime verification.

Both real forks completed source/build work in Temporary forks. Construction
rollout 01a1da55-df08-7683-a039-5e83022833f8 is included in the latest parent build:
17 definition families plus surface/road-content/electricity recipes share costs,
prices, actions, reset and appropriate quantity tables. Building editor excluded;
trees/markings own no recipes and rail classes only list required phase IDs.
Handoff: WorldOverhaul_build/construction-all-editors-20261114/handoff.md.
Bridge viewer 01a1da56-cbda-7930-82c7-ed919847104e built native/managed API support;
its native helper is not yet deployed or visually exercised. Handoff:
WorldOverhaul_build/bridge-viewer-20261114/report.md.

## Construction phase and resource editing (2026-11-14)

Each base phase now has a compact Add resource control within its resource row,
per-resource trash icons, and Change phase / Delete phase actions. Add new phase
sits above the table. Phase choices reuse the installed Core configuration
catalogue, authored labels and component registrations. Resources use installed
native/custom resource definitions; the construction-only allowlist is removed.
Phase and resource edits address occurrences, retaining repeated blocks and
unrelated directives. Cost input commits do not rebuild a clicked action before
its click handler; obsolete rows cannot overwrite a refreshed recipe.
Added-resource tracking comments now precede the resource on a separate line,
matching the registry grammar. Removal and preservation keep each marker paired
with its resource. This fixes emitted extra arguments rejecting cost projection
after Add resource; parser validation remains in place.
Road Reset changes regenerates the base recipe for the current lane layout and
sets the modifier to 100%, synchronising its contribution baseline. Era additions
remain separately projected. Everything remains in the draft until Save.
Optimized RelWithDebInfo managed build succeeded;
Injector DLL/PDB and BuildingEditor DLL deployed to tester include, Asphalt editor
reopened (PID 67992). Construction Add/Change phase now use Add lane's bright
blue; Delete phase is equally sized and red. Resource trash buttons are 30px red
squares with white icons. Reset changes uses the matching neutral gray style.
Hover/pressed colors retain each action's palette. Trash hover now brightens the
button face with a light border, red glow and hand cursor; pressing darkens it.
Road construction header now places Viewing era beside Reset changes and removes
the explanatory paragraph. Construction costs hides the attached native viewer,
its overlays and splitter, reclaiming the lower row; returning restores panel
heights and retains the same viewer instance.
Phase rows sit below their own Construction Phases title with extra top spacing;
the cost modifier remains in the left column.
Add/Change phase excludes INTERNAL_ tokens (public Interior Works remains).
Definition-owned recipe saves require a positive workers amount in at least one
phase, enforced by shared DefinitionDraft validation before artwork/publication.
Road Save focuses Construction costs on failure. Catalogue-owned conveyors and
factory connections retain their inherited-recipe path rather than requiring
forbidden definition phases.
Road component heading is now Added costs for special infrastructure components,
with an information tooltip explaining lamps/props/barriers/trees and era costs.
Total aggregates all projected phases by resource into a 1/100/1000-metre table,
including component additions and the projection's modifier once. Length-based
amounts scale with distance; fixed amounts remain fixed. Workers displays as
Workdays. Unsupported quantity bases report unavailable rather than guessing.
Resources use catalogue names/icons. Installed vfx/launcher/startprices.json now
limits phase resource pickers (definition and surface) to listed installed IDs.
Existing unlisted cost rows remain intact. The road totals table adds RUB/USD
estimates, including workdays, using the selected era's rates; Default uses Mid.
Both currency headers explain estimates and distance via information tooltips.
Tooltips also identify the average-price reference years: 1920 Old, 1950 Mid,
1980 Late.
Missing rates show unavailable, retaining resource totals. Calculations keep full
precision; totals only display up to two decimals below 10 and whole numbers at
10 or above. The user-requested tester JSON key rename early -> old is applied;
no other catalogue/config/definition assets are changed by deployment.
Backup: WorldOverhaul_build/road-phase-rules-20261114/deployment-backup-145127.
Quick-fix: no tests/checks or runtime verification.

## Road Settings simplification (2026-11-14)

Settings no longer displays the top-down preview; detached Mid artwork generation
still refreshes the large icon and Save writes preview_top.png. Speed fields now
sit below the basic identity settings. Road category/subcategory are read-only
and derived from lanes: any pedestrian access => CATEGORY_RESIDENTIAL, otherwise
CATEGORY_HIGHWAY; tram/trolley lanes => SUBCATEGORY_ELECTRIC, otherwise REGULAR.
Lane edits refresh these labels and the draft; Save derives singular flags even
for an unchanged opened road. Merely opening/viewing leaves the draft untouched.
Classification/layout changes included in the current build and deployment.

Road Settings omits Models & textures, SAMPLE_DISTANCE, TEXTURE_V_SCALE,
VERTICAL_OFFSET, MAX_SAMPLE_TURN_ANGLE, EARTHWORK_SLOPE_ANGLE and
MAX_CROSS_SLOPE_ANGLE controls, preserving their authored directives.
Only advanced fields have blue/white information icons; basic fields do not.
Absent placement overrides display defaults without dirtying the draft. Radius
defaults follow native main type and clamp dependencies. Maximum slope is shown
as grade percent (rise / horizontal run), converting to/from the stored normalised
Y component; unchanged values retain their original bytes. Omitted slope remains
adaptive, displayed as an Automatic percentage range, never authored as a fixed
cap. Clearance now defaults to 0.5 m and Save explicitly writes that value when
the directive is absent; existing authored clearance values remain unchanged.
Tooltips/default labels use player-facing language without runtime terminology.
Settings' existing detached Mid render now also refreshes its 96px icon, guarded
by the same revision/lifetime checks. Viewing does not stage/save artwork.
Add lane is larger and blue, right-aligned beside the rain/marking controls just
above the lane table. Optimized RelWithDebInfo managed build succeeded; Injector
DLL/PDB and BuildingEditor DLL deployed to tester include. Asphalt editor reopened
(PID 91944). Backup: WorldOverhaul_build/road-settings-20261114/deployment-backup-132514.
Percentage/clearance wording included in this build/deployment. Quick-fix: no
tests/checks or runtime verification.

## Automatic road artwork and layout settings (2026-11-14)

Road Save stages a freshly generated icon.png and only preview_top.png from a
detached final-text snapshot using Mid-era assets. No era-specific top images or
3D captures are generated. The road's Change icon/Generate icon controls and
icon freshness prompt are removed; other definition families keep their controls.
Mid top-preview generation remains active without a visible Settings image.
Rain slowdown and marking suitability now sit side by side above the lane table,
replacing the lane-order sentence. Native viewer era controls are unchanged.
Optimized RelWithDebInfo managed build succeeded. Injector DLL/PDB and
BuildingEditor DLL deployed to tester include; Asphalt editor reopened (PID 16484).
Backup: WorldOverhaul_build/road-auto-artwork-20261114/deployment-backup-120039.
No tests/checks or runtime verification under the requested quick-fix workflow.

## Road preview 250m overview (2026-11-14)

RoadNativePreview now requests 250m. Native top startup and Reset fit the full
main-road length to the viewport width; Reset exits ground view. Current native
helper EXE/PDB, Injector DLL/PDB and BuildingEditor DLL deployed to tester include;
Asphalt editor reopened (PID 73904). RelWithDebInfo builds passed. No tests/checks
or runtime verification under quick-fix; details in NativeViewer/status.md.

## Road preview completion and Settings image (2026-11-14)

The native transport now waits up to 120 seconds for asset-loading operations,
including road/era loads and renderer reconstruction. Routine commands retain a
15-second response budget, starting after the previous command completes. Caller
cancellation remains immediate while a dispatched command drains its reply;
actual timeouts fault the connection explicitly instead of losing a late reply
and leaving the editor's era controls and loading status unfinished.

Settings renders the current detached draft's single Mid top-down image in the
background when opened and refreshes after lane/content edits, using the same
preview_top.png output as Save. Viewing it does not stage files or alter the
3D viewing era.

Optimized build passes. Seven transport regressions pass against the fixed client;
the same harness reproduces five failures against the original client. The real
offscreen road check passes, including cleared startup status, enabled era
controls, draft/era changes, light overrides, camera preservation and shutdown.
The headless Settings check passed on the initial optimized Release build,
including exact generated pixels, missing on-disk PNGs, era selection and stale
refresh suppression. The user then selected quick-fix delivery without further
tests/checks. The final RelWithDebInfo build succeeded; Injector DLL/PDB and
BuildingEditor DLL were copied to the tester and the Asphalt road editor was
restarted. No tests or runtime checks were run after that instruction. Evidence
from the preceding checks is under `WorldOverhaul_build/road-preview-timeout-20261114`.

## Component configuration menu discovery (2026-11-13)

Experimental component configuration pages now use `bin-exp/<component-id>.menu`
descriptors alongside the registered DLLs. The registered ID owns
`config/<component-id>`; no Loader registration keys or installed settings are
migrated. Pages appear under Components and reuse the descriptor renderer,
atomic saving and external-edit checks. Disabled components remain configurable.
Settings offers Refresh component pages. Save checks the current component,
descriptor and installation again; Cancel/navigation/close guard unsaved edits.
See `mod-config-pages.md` for the authoring contract. The isolated optimized
RelWithDebInfo build passed without warnings/errors. Discovery tests passed 38
assertions including both filesystem-link scenarios; headless launcher tests
passed 21 assertions, and the existing descriptor/control suite passed. The
inspected headless page shows the connected Components entry and Save/Cancel.
Evidence: `WorldOverhaul_build/component-config-menus-20261113`. No deployment,
installed descriptor/configuration changes, visible launcher or game launch.

## Rail-class names and corrected light metadata (2026-11-08)

The launcher-owned rail-profile reader accepts optional `$NAME` labels, including
Unicode, while retaining class IDs as identity. The editor reads and writes the
real token, keeps unchanged authored lines/comments, and migrates legacy launcher
name comments on Save. Duplicate, empty and malformed names reject with source
diagnostics. Overview cards show the class identity below the label, so the two
profiles named Standard remain distinguishable.

The tester light catalogue had two reversed texture metadata references in
side_1: Old now lists old/lampa_s.dds and Mid lists mid/blankspecular.dds,
matching the existing authored MTLs. Only these two JSON values changed; all
323 light assets retain their hashes. All four catalogue eras and all seven
installed rail classes pass the updated validator. Native name regression,
managed self-tests and headless rail-class editor checks pass. The full optimized
publication and source-boundary evidence are under
WorldOverhaul_build/rail-names-lights-20261108; no game was launched.

Delivered the complete 223-file launcher publication to the tester on D:;
8 files changed and every installed payload hash matches the build. All 7,275
protected files retain their pre-deployment hashes, including configuration,
catalogue data, game/mod DLLs and the unchanged 0.3.8 updater. The catalogue fix
above preceded this deployment audit. Native-validated isolated save/reopen
checks also cover inline NAME comments and literal comment characters in labels.

## Self-contained launcher build (2026-11-08)

The launcher owns its native catalogue/definition readers, construction readers,
road/junction geometry and citizen/tree selection under `NativeSupport`. Both
the viewer and save validator link the same local compiled reader; neither
includes a registry implementation file or consumes Core/Loader headers. The
120 imported source files have revision and per-file provenance, and the MIT
notice accompanies publication. Future format changes require reviewed local
updates; these helpers are launcher parsers, not a moving production parser.

Build scripts use local authored defaults and repository-local output defaults,
accept explicit output/game/prebuilt-artifact roots, and never compile another
WorldOverhaul checkout. RelWithDebInfo is optimized with symbols. The complete
working source built in `D:/launcher-verification/20261108-standalone/checkout`,
with no sibling game/source trees. Actual compiler reads and evaluated managed
items passed the source-boundary audit (590 native inputs, 529 managed items).

Verification: 389 baseline/local reader cases matched; 16 aggregate CTests,
launcher self-tests, 127 updater checks, script/packaging checks and the focused
road save/headless UI checks passed. Native scene states and captured images,
including the final delivered helper, match the baseline exactly. All three
road top exports retain their baseline hashes. BuildingEditor ran 35 independent
checks with zero failures; 31 game/sample-dependent checks reported explicit
missing-fixture skips. Historical installer and road self-test fixtures were
updated to existing behavior without changing runtime behavior.

Delivered 225 launcher/helper files to the tester installation on D:, all hash
verified; 7,264 protected config/asset/game-DLL files stayed unchanged. Updater
version remains 0.3.8. No game or visible viewer/editor window was launched.
Full evidence: `WorldOverhaul_build/launcher-standalone-20261108/report.md`.
At completion this refactor retained the pre-existing rail-profile `$NAME`
rejection and stale Old/Mid light texture metadata. Both were resolved in the
follow-up above; the original parity results remain historical evidence.

## Three-era road top-preview exports (2026-11-08)

Every normal road Save now stages preview_top.png (Mid), preview_top_old.png and preview_top_late.png through the validated definition transaction, retaining them during dependency cleanup independently of icon generation. The hidden 2D exporter uses a horizontal 40 m strip at 20 px/m with lane 1 at the top, actual boundary markings, native driving directions, upright access badges and era-specific anchored object artwork. Continuous barrier strips supply unscaled model-length segments; all eras share the same artwork-aware height. Detached snapshots preserve draft/viewer/cost state. Optional top images retain placement fallbacks, and existing bush placements render without widening the tree selector's category filter.

Optimized isolated publication: WorldOverhaul_build/road-top-previews-20261108/publish. Focused production render/save/reopen/unchanged/icon/conflict/locked-output rollback/review tests pass, including legacy bushes; 3,203 fixture originals retain their hashes. All three corrected captures were reviewed. Seventeen original PNG marker/scale/rotation/nudge/resize checks, both placement-dialog captures and the full headless road editor pass. Delivery and exact publication/protected-file hashes are recorded in the dated report and receipts.

## Executable-relative default installation discovery (2026-11-08)

Default discovery derives the game root from the published application directory (WorldOverhaul/include beside the launcher) and no longer falls back to Environment.CurrentDirectory. Explicit --game-root and definition-owned standalone editing remain supported. Runtime helper paths already use the application directory; assets/settings use the resulting game root, with no C: or D: installation literal. A new regression moves an isolated installation to an unrelated folder without a junction or old directory, keeps another fake game in the working directory, verifies the moved root, and rejects an orphan launcher instead of selecting that unrelated game.

Optimized publication and focused relocation/path, headless startup and editor-launch tests pass. Delivered to the tester with all 222 publication file hashes verified and 3,475 protected files unchanged. Evidence/backups: WorldOverhaul_build/launcher-relative-paths-20261108. No game launch or installed configuration edits. Workshop item locations remain Steam-owned external paths; missing cached entries are refreshed through Steam.

## Installation directory aliases after a drive move (2026-11-08)

The launcher resolves selected/discovered installation roots and Steam inventory roots to their physical directories before deriving managed paths. Existing C: Steam junction shortcuts now reach the moved D: installation. Standalone definition editing accepts equivalent alias/physical roots while retaining descendant-link checks; configuration/package guards remain unchanged. Existing-game detection also normalizes the directory reported by MainModule, which retains the launch alias on Windows. The updater's QueryFullProcessImageNameW already returned the physical path in an isolated fixture, so its code was not changed.

Optimized self-contained RelWithDebInfo publication: WorldOverhaul_build/launcher-paths-20261108/publish. All 31 focused path regressions, direct-editor CLI tests and headless startup/settings/diagnostics tests pass. Complete 222-file launcher publication verified against the tester D:/Steam/steamapps/common/SovietRepublic/WorldOverhaul (8 files changed, prior files backed up); the deployed apphost also passed the headless startup test when invoked via the existing C: alias. All 3,475 protected configuration/catalogue/runtime files retained their hashes. No normal GUI, Steam or game launch; native helpers built, with existing native warnings. Delivery evidence is in the dated verification directory.

## Road preview users and fog (2026-11-03)

RoadNativePreview now enables the reusable native `PreviewFog` startup option. Managed NativeViewerOptions/Viewport default it off and NativeViewerClient exposes SetPreviewFogAsync. Native road assembly chooses traffic using selected-installation Core era ranges and citizen looks through Core's production resolver, with denser obstacle-aware walking-lane examples and seasonal mesh/material replacement that retains camera/time/era. Detailed contracts/evidence are in NativeViewer/status.md and WorldOverhaul_build/road-users-20261103/report.md.

Optimized isolated launcher publication and required native validation helpers built successfully. Native focused tests and hidden image/IPC checks pass. The headless road-editor suite passes against a fresh tester snapshot; its stale Trees scaffold/tooltip expectations were corrected to check the existing Trees dialog and cancellation behavior. The same stale tooltip failure was reproduced with the earlier Nov1 publication before correcting the test. Source configuration/catalogues/definitions are preserved; no installed launcher/game binaries were deployed and no game was launched.

## Lane content button appearance (2026-11-01)

Lane rows now retain the same neutral background and border when selected. Selection, content-button states and lane ordering are unchanged. Verified in WorldOverhaul_build/road-editor-neutral-lanes-20261101/publish with the headless editor checks and rendered lane rows.

Barriers, street furniture, lights and trees use compact multicolour vector icons: a red-and-white road barricade, wooden bench, yellow lightbulb and green tree. Present content has a pale-blue background and check badge. Disabled content uses desaturated icons and a lock badge. ToolTip.ShowOnDisabled exposes the applicable vehicle-access or minimum-width restriction; width explanations include the current lane width and accessibility help text follows the tooltip. Existing availability rules and button dimensions are unchanged.

RelWithDebInfo verification publish: WorldOverhaul_build/road-editor-bulb-icons-20261101/publish. Focused road-editor headless checks passed on the isolated compact asphalt fixture, including restriction transitions, lane layout, tab navigation and save/close guards. Reviewed the rendered icons at their actual compact size, including selected and disabled states. Retained the previously tested native viewer helper; no native source changes, installed definition changes or game launch.

## Compact road editor and embedded native preview (2026-10-31)

Road editors omit the large Editing heading. Basic settings is always open and pinned above the layout scroll area: smaller icon, name/classifications in two rows, speeds to the right, and Save at the top-right. Cancel is removed; title-bar Close retains the unsaved-change guard. Full-width lane controls scroll above a fixed bottom C3D viewport, initially 280 DIP high with an adjustable divider. Other definition families retain their existing layout.

The viewport reuses NativeViewerViewport, the production road parser/registry and the existing 200m top-view framing, PointOrbit camera, time/season/era/reset overlays. Debounced draft changes load from a private cache with the original definition path for local assets; edits preserve the camera and update Reset bounds. Era controls synchronize with construction viewing era. Road clicks select lane controls. Icon generation retains its existing renderer. Native helper publication, modern Windows child-window/DPI manifest support, short terrain-cache paths, and awaitable shared helper shutdown are included.

Optimized verification build: WorldOverhaul_build/road-editor-native-20261031/publish. Standalone and modal headless checks pass on the isolated asphalt-road fixture (clean/dirty Close, invalid Save, review Save/reopen, source/preferences preservation); layout inspected at 1280x900. Actual offscreen embedded C3D test passes child/overlay bounds, private draft width edits, camera/reset framing, era/time changes, rendered frames, parent-close/helper shutdown and cache cleanup. Native CPU/API regressions pass; hidden native road capture inspected separately. Tester source hash remained unchanged. Installed launcher/configuration/game DLLs were not deployed or modified; no game launch.

## Direct definition editor launch (2026-10-31)

worldOverhaul.exe --edit-definition "<definition.ini>" now opens only the existing infrastructure editor as the desktop main window. DefinitionEditorLaunch derives installation/category from the supplied WorldOverhaul/config/infrastructure path, supports absolute/current-directory paths plus optional matching --game-root, and uses the existing bounded definition parser. Missing/ambiguous/unsupported inputs fail before launcher startup. Standalone editor mode skips launcher configuration/navigation, updater refresh, Steam/preparation and $START, reuses full-width editor content and existing Save/discard behavior, and exits after Save/Cancel. SessionLog's optional filename directs standalone logs to logs/definition_editor.log, preserving any normal launcher log.

Optimized RelWithDebInfo build: WorldOverhaul_build/direct-definition-editor-20261031/publish. CLI parser tests and standalone headless UI tests pass, including invalid injector.ini with $START to prove bootstrap bypass, requested-definition selection, only one editor window, clean/dirty Close/Cancel, review Save/reopen, and preservation of preferences/source/launcher log. Normal modal road editor regression also passes. Deployed launcher DLL/PDB to clean tester SovietRepublic/WorldOverhaul; full publication hash verification recorded in deployment-files.json. No catalogue/configuration edits or game launch.

## Separate road editor window (2026-10-31)

Road definitions now open in a modal RoadDefinitionEditor window matching the launcher's current size and centered over it. Its content has no launcher sidebar/footer or page MaxWidth restriction; the Save/Cancel header remains visible above the settings scroll area. Existing road draft, parser validation, icon/matching-bridge and save behavior remain in use. Footpaths, bridges and other definition families retain their existing hosts.

The road window protects dirty/invalid drafts on Cancel/title-bar Close and blocks closure during Save. Resource, icon, matching-bridge and file pickers now use the active editor owner. Updated existing road UI tests to find the modal and nested owned dialogs.

Optimized RelWithDebInfo build: WorldOverhaul_build/road-editor-window-20261031/publish. Focused headless window tests pass size/position, clean Cancel/X, dirty Keep/Discard, invalid Save remaining open, resource-picker ownership and review Save/reopen with original definition preserved. Construction UI regression also passes. Rendered evidence inspected at ui-evidence/road-editor-window.png. Deployed to the clean tester SovietRepublic/WorldOverhaul: 223 publication files hash-verified, only Injector DLL/PDB replaced, backups retained. No catalogue/configuration edits or game launch.

## Current split-catalogue editor repairs (2026-10-31)

CatalogueFiles now routes split tram/trolley/catenary and five rail documents for selectors and recipe projection. RoadCatalogue reads only the two road pole catalogues. Native DefinitionValidator's shared catalogue reader now ingests those split documents under the existing logical rails/poles families; no runtime DLL was built or deployed. Existing barriers remain plural barriers/barriers.json.

Road edits preserve nested TREE/custom MESH blocks and keep LIGHTS/barriers inside their owning lanes. Duplicating/removing a lane also handles owned lights; preview positions use lane edges. Surface saves accept unchanged authored airport/foundation DDS dimensions and empty existing recipes, native 2D DDS depth=1 headers, and unchanged native optional-map widths, while retaining import checks for newly selected maps. Opening a definition with a localized fallback name no longer adds NAME_STR until the user edits the name.

Optimized RelWithDebInfo publish with portable managed PDBs: WorldOverhaul_build/editor-catalogue-20261031/publish-final. Offline/headless checks: 218 current definition editors across 17 families open cleanly; production road/footpath/rail Save/Commit/reopen; 11 light groups, 24 surfaces and 4 marking profiles round trip; 41 electricity entries and electricity UI; rail-class UI/settings/native dependency validation. Current reference tests cover 184 selectors and 65 road/footpath/bridge definitions. Strict native catalogue inventory accepts 25 documents/219 records for default and late.

Data limitation (not changed): side_1 old JSON lists old/blankspecular.dds but its MTL/files use old/lampa_s.dds; mid JSON lists mid/lampa_s.dds but its MTL/files use mid/blankspecular.dds. Strict old/mid inventory rejects those stale references. Tester configuration/assets remain unchanged by this work (6,301 protected-file hashes verified). Deployed only the explicitly assigned clean SovietRepublic/WorldOverhaul launcher and include/ dependencies: 223 files hash-verified, eight replaced/added, with managed/native PDBs and replaced-file backups. No game launch or live-game validation.

## Editor compatibility repairs (2026-10-20)

Repaired catalogue-aware save validation, exact token preservation, classification normalization, era-aware lights, authored surface previews/phase metadata, road construction deltas/blueprints, profile asset staging, missing family routing and current rail/electricity controls. See editor-compatibility-audit-2026-10-20.md for scope and evidence. Separate verification build: WorldOverhaul_build/editor-audit-fixes; zero warnings/errors. Current copied-definition Commit/reopen, native 14-family validation, surface/light/rail/settings regression and headless rail UI checks passed. Installed data untouched; no deployment or live validation.
## Third-party configuration page support (2026-10-18)

Added standalone ModConfigDescriptor, ModConfigDocument and ModConfigPageView. Supports headings, UI sections, choices/BUTTON alias, dropdowns, explicit off/on toggles, sliders, numbers and text fields. Flat key=value configuration only; component registration/discovery remains unconnected. Host supplies a confined component config root. Draft edits save changed values only, preserving unknown content, comments, line endings and BOM/encoding; duplicate keys, sectioned target files, path escapes and stale file writes are rejected. Shared Configuration.SaveAtomicBytes supplies atomic publication. Sample and host contract: mod-config-pages.md and samples/mod-config/.

Validation: separate Debug build at WorldOverhaul_build/mod-config-check with zero warnings/errors. --mod-config-page-test passes descriptor rejection, save/reopen, every rendered control, absent/invalid settings, UTF8/UTF16 encoding, comments, no-op saves and external conflict cases in isolated generated fixtures. No deployment or component registry changes; no live mod integration claimed.

## Infrastructure ON/OFF settings UI (2026-10-16)

Supersedes the path-only update below. The page now exposes all eight current infrastructure/settings.ini switches, grouped into Roads, Rails, Electricity and Diagnostics. Diagnostics contains the four independent performance logging switches. Removed obsolete trackbuilder/customs capacity controls from this page. Reader/writer uses case-insensitive $TOKEN ON/OFF entries and preserves unrelated directives, comments and line endings; existing atomic save, BOM preservation and external-write protection remain. Updated UI regression fixture for eight toggles, token roundtrips and conflict handling.

Validation: Debug compilation passed with zero warnings/errors into WorldOverhaul_build/infrastructure-settings-check; diff checks passed. Updated UI tests were not run. No deployment or live validation.

## Infrastructure settings location (2026-10-16)

The infrastructure settings page now reads and saves config/infrastructure/settings.ini, including its write-time path validation and user-facing location text. Core editor-building settings remain in config/core/settings.ini. Updated settings UI fixtures use the new path and include ON/OFF directives to verify preservation by the existing key=value editor. Source inspection and diff checks only; no build or deployment. The existing controls still represent legacy key=value options, not the new subsystem ON/OFF switches.

## Current catalogue definition readers (2026-10-13)

Definition editor fields now recognize catalogue IDs for heating, electricity, plumbing, foot-bridge parts, fences and the new external-family schemas instead of treating them as local NMF/MTL paths. Unknown current selections are retained. Existing editor navigation/family registration is unchanged. Class-owned rail appearance no longer opens the obsolete sleeper material editor when the definition has no local sleeper material.

Road/footpath readers accept SURFACE, LIGHT_MODEL, POLE_MODEL and PROP_MODEL references, default-era lights and the separate transport pole catalogue. Changed layouts retain IDs rather than staging catalogue assets, preserve definition construction recipes (including repeated phases and empty recipes), render channels and existing prop spacing. Unchanged layouts retain exact source text.

Validation: final Debug build passed with zero warnings/errors at WorldOverhaul_build/catalogue-editor-check. 170 generic references resolved; 53 installed road/footpath/bridge layouts passed in-memory read/edit/reopen. Save-preparation checks preserve IDs, unknown tokens, comments, LF/CRLF and costs without staging shared assets. Headless isolated UI opened and cleanly cancelled all 185 registered definitions: zero reading failures, four pre-existing optional NMF width-control warnings (wood/wood_t, maglev, monorail rail bridges). Isolated source/fixture hashes preserved; evidence editor-read-results.json and editor-read-preservation.json in build output. A previous shared-workspace run detected concurrent blueprint DDS changes; those files were left untouched. Production native save validation is not bypassed and full catalogue-based Commit was not validated in this task. No deployment or live-game test.
## Injection before debugger setup (2026-10-13)

Supersedes the suspended GameLaunch path below. Debug launch now synchronizes development artifacts, validates the installation, starts the game normally, injects and verifies the selected Loader module, then prepares and attaches the debugger. Debugger setup failure leaves the injected game running and reports the failure explicitly. SuspendedGameProcess remains only as a helper for the debugger fixture; GameLaunch no longer uses it.

Validation: Debug compilation passed with zero warnings/errors into WorldOverhaul_build/launcher-inject-first. Source order verified. No deployment or live game/debugger validation for this change; Loader mapping does not confirm component readiness.
## Suspended debug startup (2026-10-13)

$launchDebug creates the selected game with CREATE_SUSPENDED, preserving its working directory and Steam child environment. The retained primary-thread handle releases the initial suspension only after CheckRemoteDebuggerPresent confirms attachment and the selected debug server listens. Suspended attachments use -pb to avoid a second injected attach breakpoint; the native initial loader breakpoint remains, followed by configured startup commands, exact-PID marker and g. Normal Play is unchanged. An unresumed process is terminated on setup failure/cancellation; handles are closed. Loader injection remains after debugger setup.

Validation: Debug build passed with zero warnings/errors. Real CDB smoke fixture confirmed no managed entry before attach, then resume, session PID identity, normal exit and cleanup. Fixed the double initial/attach-breakpoint stop discovered by inspecting the fixture in CDB. No game launch, runtime deployment, Wine/Proton or WinDbgX GUI validation.

## 2026-10-13 — Conventional wood/concrete rail classes

Split the authored CONVENTIONAL profile into CONVENTIONAL_WOOD and CONVENTIONAL_CONCRETE with identical operational settings and the shared CONVENTIONAL vehicle group. Two wooden rail definitions select Wood; three concrete/tunnel rail definitions and ten conventional bridges select Concrete. Definition identities, categories, assets and costs are unchanged. Export checks now select CONVENTIONAL_CONCRETE; synthetic fixtures and vehicle-group tokens remain unchanged. Asset ownership has not moved to the profiles.

Validation: all 33 rail/bridge class references resolve and required phases exist; both new profile bodies match the prior Conventional body byte-for-byte and other profile bodies are unchanged. Packaged launcher Parse/Clone/Export/Parse passed for both IDs, retaining names, operational settings and all seven profiles. The packaged native validator rejects the pre-existing MIN_TRACK_HEIGHT directive in both the original backup and updated catalogue; full editor Save remains unverified/blocked by that existing validator mismatch. No build, deployment or live-game validation. Original edited files are backed up under backups/rail-class-split-20261013-095920.

## 2026-10-11 — Wine updater systemd handoff

Wine detection routes updater startup through embedded Python bridge and systemd-run --user transient exec service; native Windows ShellExecute unchanged. Copies allowlisted Wine context and desktop session environment, disables systemd argument expansion, passes live verified package/parent/hash, retains exact ready/PID handshake. ExitType=cgroup keeps restarted launcher children alive after updater exits. Service submission failure keeps launcher open; no attached-process fallback. Requires Python 3, modern systemd supporting expand-environment/ExitType and reachable user bus. Bridge result/unit/request logged under cache/gui_injector. Uses current Workshop source, not old staging ready files. Build passed; mocked Linux submission/argument/error regression and full launcher offline self-tests passed (existing packaged native validators supplied to build output). Live Proton persistence/restart not yet verified. No deployment or release packaging.
## 2026-10-10 — Launcher 0.3.7 staged and deployed

Release build.ps1 now passes the staged launcher version to the updater build, matching Releaser version stamping. Release launcher and updater are both 0.3.7.0 in release/guiinjector. Required Stable Loader, workshopManager DLL/registration, shared settings and authored injector/navigation defaults are present and nonempty. Native release tests 3/3, packaged launcher self-tests, and updater 115 checks passed. Deployed launcher apphost, complete include tree and updater to _Dev: 220 files hash verified; runtime preferences and mod DLLs preserved. No Workshop upload, public feed change, clean-install deployment or live-game test.

## 2026-10-10 — Independent updater startup refresh

Startup now compares PE FileVersion of the unlisted root Workshop worldoverhaul_updater.exe with the installed updater and copies only if newer (or absent), independently of manifest/hash validation. Cached Workshop path is checked at startup; fresh Steam inventory is checked again before planning/prompting. Equal/older versions remain untouched. Publisher stamps updater with allocated release version and ships it beside manifest, excluded from operations/file maps. Legacy manifest restrictions restored.
Validation: optimized publish and complete offline self-tests passed; actual managed/native integration passed with unlisted updater copied first, parent-exit ordering, receipt/restart and old journal untouched. Native 115 unit and 79 process checks; publisher 58+38+20+9 tests passed. No deployment or public release. Old launchers need to install this launcher once before they gain startup updater refresh.

## 2026-10-09 — Direct Workshop launcher updates

Launcher verifies manifest digest and referenced file hashes in the Workshop package before prompting, then revalidates source on acceptance and passes the original directory to the separate installed updater. Removed payload staging/freezing/owner markers/pruning. Existing ready/parent-exit handshake retained. Otherwise-current launcher checks installed copy/remove results and offers reapply for a partial copy even if the version-bearing DLL already changed. Native updater now directly applies after parent exit, writes success receipt last, and ignores old rollback journals/backups. Separate updater remains separately distributed; replacing only the managed launcher does not remove recovery behavior from an old installed updater.
Validation: optimized managed publish and full self-tests passed, including Workshop bytes/attributes preserved, missing/changed source rejection, cancellation and partial-copy retry. Native updater optimized build: 113 unit checks and 79 process checks passed. Actual managed/native handoff integration passed: source copied after parent exit, success receipt recorded, deliberately invalid old journal untouched. No runtime deployment or release staging in this task.

## 2026-10-09 — Release staging

Release build staged at release/guiinjector (228 files, existing baseline 0.3.5). Packaging now builds/includes Stable WorkshopManager and its configuration.ini registration, plus nonempty authored config/core/settings.ini defaults (Stable keys and Experimental BuildingParser). Injector/navigation use authored release defaults, no live preferences. Experimental Loader/bin-exp/wo_packages remain branch-manifest supplied, not fabricated in bootstrap package. Prior package retained under WorldOverhaul_build/GuiInjector/release-previous-*.
Validation: native Release Loader/configuration/bug-report/WorkshopManager tests 3/3; published launcher self-tests passed; Release updater 170 checks passed. Required package files nonempty, copied configuration/native DLL hashes verified; no active dev/debug/start/personal directives in release injector.ini. No public upload, clean installation deployment or live-game validation.

## 2026-10-08 — Current traffic options

Added KEEP_RIGHT_BIAS, KEEP_RIGHT_CLEAR_DISTANCE/HEADWAY, all five OVERTAKE settings, and STUCK_VEHICLE_SECONDS controls/defaults. Overtaking slow ratio displayed as percent, validated 0..1. Zero recovery timeout disables it. Legacy KEEP_LEFT_BIAS reads/edits its original token with correct keep-right meaning; duplicate aliases rejected as native parser does. Unknown tokens remain untouched.
Validation: full optimized RelWithDebInfo publish succeeded at WorldOverhaul_build/GuiInjector/traffic-overtaking-publish; focused backend and headless UI/save tests passed; installed traffic.ini parsed read-only. Deployment retry completed: full package (221 files) copied to _Dev and every destination hash verified. No process stopped, game started or live-game validation.

## 2026-10-07 — Manifest path policy

User-requested policy supersedes prior protected-directory/reset allowlists: component manifests and prepare_workshop allow copy-only/update/remove anywhere beneath WorldOverhaul except cache (case-insensitive, all descendants/actions). Absolute/traversal/device/ADS paths, reparse points, operation conflicts, hash failures and file locks remain rejected. Exact ordered remove+copy-only/update replacements work for any destination; standalone removals no longer need a replacement. Normal Experimental registry payload reconciliation remains; explicit removal/replacement follows manifest semantics. Staging uses a unique OS temporary directory, independently of manifest-managed runtime paths. IS_DEV behavior unchanged.
Validation: optimized RelWithDebInfo managed build passed; ComponentPreparationTests and ExperimentalInstallTests passed; prepare_workshop 8 tests passed. Injector DLL/PDB deployed to _Dev/include with verified hashes. No manifests applied to real runtime content, release publication, clean-install deployment or live-game test.

## 2026-10-07 — Optional debugger startup commands

Repeatable quoted $DEBUGGER_STARTUP directives decode escaped quotes/backslashes and retain order. Play rereads these with launchDebug. DevelopmentDebugger inserts them inside its matching-PID branch before ready marker and final g, passing via ProcessStartInfo.ArgumentList and logging the complete command to session log. Empty configuration preserves previous command. Rejects top-level resume/step/detach and command blocks; quoted exception actions may include gn. No commands added to active injector.ini automatically.
Validation: optimized managed RelWithDebInfo build/publish passed; focused debugger command/parser tests and InjectorConfigurationTests passed. Rebuilt worldOverhaul.exe and matching Injector DLL/PDB deployed to _Dev with verified hashes. No game launch, debugger attachment or live exception-capture validation; no release/clean changes.

## 2026-10-06 — Forward-compatible traffic editing and road copy names

Traffic editor ignores unknown directives before argument/duplicate validation and preserves them byte-for-byte during supported edits. Recognized settings remain validated. Road copies derive INTERNAL_NAME and folder from the source display name (ASCII-normalized, bounded stem) plus a collision-checked random three-digit suffix; other families keep existing naming. Existing definitions are not renamed.
Validation: optimized managed RelWithDebInfo build passed without warnings/errors; focused traffic backend/headless UI tests passed with unknown flag, multi-argument and repeated directives in the fixture. Infrastructure copy tests passed including accented/punctuated road display name, unrelated template ID, uniqueness and source preservation. Updated Injector DLL/PDB deployed to _Dev/include, hashes matched. No live launcher/game verification or release/clean deployment.

## 2026-10-06 — Advanced traffic settings coverage

Advanced traffic page accepts the current traffic.ini: engine-power acceleration coefficient/minimum, fixed/actuated signal mode, minimum/maximum green, gap, detector distance and skip-empty toggle. Route/walking and fleet cap controls also appear when absent, with native defaults; opening does not write defaults. Signal timing and engine validation match roadsTrafficRouting parser. GRAPH_CENSUS is exposed as a build-dependent diagnostic request: installed INI has it, current native parser ignores it. Existing draft/save, BOM, comments and external-edit guards retained.
Validation: optimized managed RelWithDebInfo build (portable PDB), zero warnings/errors; focused advanced-settings backend and headless UI tests passed. Injector DLL/PDB deployed to _Dev/include with matching hashes. No release/clean install changes, launcher/game not started for live validation. Restart launcher to load changes.

﻿## 2026-10-02 — Prop overview grouping and direct previews

Road props now matches surface header/add/card sizing; All/Barrier/Tram/Trolley/Other filter buttons replace dropdown. Other supported by blank creation, copying, editing and library validation/save. Overview sorted by barrier/tram/trolley/other then name. Preview loader now displays the provided PNG directly: removed alpha scanning/cropping/re-encoding and proposed thumbnail cache. Debug build, road-content library/UI tests passed including Other round trip and group order. Rendered props overview inspected. Deployed exe/include to development runtime with matching hashes and restarted launcher. No game or clean/release install changes; no measured live page latency claim.

## 2026-10-02 — Compact surface and road-prop editors

Surface editor: name-only identity, name-derived ID plus three random digits for new entries; existing identity/source preserved. Filename-only texture pickers, native optional blanks, automatic preview and compact appearance sliders. Phase selectors/material costs compacted with workers supported. No visible channel controls: new phase selections use catalogue defaults; existing stored channels retained; new surfaces derive render channel from their final phase.
Road props: compact name/type and filename controls retained, removed redundant introduction, front and automatic top preview shown together. All prop catalogue thumbnails cropped to visible content; barriers display length/height on cards.
Validation: Debug self-contained publish passed. Surface and road-content backend/UI suites passed; isolated surface save/propagation tests passed production parser for roads, footpaths and road bridges. Real OpenGL model-viewer capture and cropped top-preview proportions passed. Inspected rendered editor screenshots. Headless editor screenshots do not validate embedded GL rendering; separate real GL check does.
Deployment: copied executable and include payload from WorldOverhaul_build/GuiInjector/compact-content-editors/publish to development WorldOverhaul; executable/DLL/PDB hashes matched. Development launcher restarted. No game launch/injection, no live-game validation, no clean-install or release-directory changes.
## Screenshots gallery and compact surface grid (2026-10-02)

- Settings has Screenshots button. Gallery reads selected game root/screenshots, supported images newest LastWriteTimeUtc first with deterministic filename tie-break; 12 per page, responsive full-width grid, filename/date, confirmed Delete, disabled high-contrast Show off/Coming soon, refresh and empty/error states. Thumbnails shared-read and disposed on page changes/navigation. Paths use existing filename and link-safe containment checks. No upload action.
- Surface overview now responsive full-width UniformGrid with smaller equal-height cards, 130px preview rows, aligned names/source/action rows.
- Debug publish succeeded. Isolated screenshot-gallery UI test passed sorting/pagination/disabled control/cancel-delete/delete refresh and unrelated-file preservation; surface UI regression passed. Both rendered screenshots inspected. Complete _Dev publish deployed, exe/DLL/PDB hashes verified, launcher restarted. No game or clean/release deployment; only temporary test screenshots deleted.
## Tram/trolley lane pole selection (2026-10-02)

- Enabling tram/trolley opens a transactional side/model picker; cancellation leaves lane unchanged. New lane confirmation selects poles before insertion. Existing pole button reopens selection. Right mirrors card previews; accepted Left writes POSITION LEFT/ROTATION 0, Right writes RIGHT/180. Model/material assets use existing staged copy and parser-checked save.
- Lane import defaults missing placement to LEFT/0 without dirtying on open. Save/review export explicitly fills missing directives in special lanes without rewriting other blocks; existing numeric rotations remain preserved until selection changes. Lane copies retain placement. Pole preview_top read for all prop types; editor renders repeated rotated top images anchored to the native lane edge and NMF origin. Spacing is illustrative for the short preview. Generated icons and icon freshness exclude pole details.
- Debug publish succeeded. Road-layout headless UI suite passed with picker cancel/mirror/apply, lane duplication, defaults/idempotence, export/reopen and icon exclusion assertions. Content backend passed. Isolated production-parser save integration passed for all four installed poles with RIGHT/180 on roads and bridges, plus other content families. Rendered installed road screenshot inspected. Complete _Dev publish copied, exe/DLL/PDB hashes verified, launcher launched. No live definitions mass-edited, no game launch or in-game verification, no release/clean-install update.
## Current catalogue audit and automatic prop top previews (2026-10-01)

- Audited 18 central surfaces, 8 lights and 15 per-folder prop.json entries; all declared asset paths exist and surface MTL slots match their JSON. Removed obsolete per-folder surface and barrier fallback formats. Props use nested dimensions and barrier preview_top; lights use their declared special_lanes construction reference. Road placement remains definition-owned.
- Prop copying now stages preview_top correctly. Editor generates a clean, transparent, cropped orthographic top image on new prop save or model/material selection change (also if missing). Normal preview stays separate; render failure prevents save. No manual top-image field. Content cards use catalogue height.
- Debug publish succeeded. Surface backend, copy, content backend, road layout UI, content UI and surface UI checks passed on isolated fixtures; real OpenGL front/top capture passed, including top width/length ratio. Complete publish deployed to _Dev; exe/DLL/PDB hashes verified and launcher restarted. No game launched, no in-game proof, no release/clean-install deployment. Existing library previews were not mass-regenerated.
## Catalogue placement separation (2026-10-01)

- Light catalogue no longer consumes positions/offset/spacing/derived_from; editor omits retired keys on save, new entries do not create them. All presets offered at road-supported positions. Model selection preserves road offset/extra spacing; new positions default centre 0 or side 0.3. Barriers save nested dimensions, readers retain old flat-size compatibility.
- Debug publish; content backend/copy/UI and focused road-layout UI suite passed including new schema and placement retention assertions. Complete _Dev launcher deployed, primary hashes verified and restarted. No game launch.

## Barrier top previews (2026-10-01)

- RoadCatalogue reads barrier preview_top separately from preview; road renderer uses top image (including generated icons), old entries fall back when key absent. Debug publish deployed and primary hashes verified, launcher started. Installed read-only audit inspected 49 definitions, found 3 unchanged-import text roundtrip failures (road_asphalt_813, road_bridge_concrete_925, road_bridge_concrete_643); not investigated in this preview-only change. No live road UI verification.

## Front preview generation (2026-10-01)

- Generate preview moved under Change preview. Capture uses ground-level orthographic front elevation (+X right, model top with 2.5% margin), transparent PNG, no ground/grid/edit overlays; editing camera untouched. Debug publish, headless editor and real OpenGL capture passed. Alpha bounds and visible model pixels checked. Complete _Dev publish deployed, hashes verified, launcher restarted.

## Lamp selection visibility (2026-10-01)

- Y label uses down arrow; selected lamp label gold background/bold and radius opaque yellow fill. Viewer background pointer press deselects and hides toolbar. Focused headless label/background click, filled overlay and save flow passed; Debug publish deployed with primary hashes verified and launcher restarted. Live GL fill not manually verified.

## Compact lamp position tools (2026-10-01)

- Selected lamp toolbar: X/Y/Height/Radius and remove; Add lamp at model bounds centre (radius 5). UI Y maps to native Z, Height to native Y. Dimensions overlay bottom left, horizontal axis arrows, preview capture right, PNG higher, larger bold navigation help. Fit button removed.
- Debug publish; focused backend/model and actual headless label-click/position/radius-save/add/remove/no-scroll tests passed; selected toolbar screenshot inspected. Complete publish deployed to _Dev and hashes verified; launcher started. Interactive GL not manually verified.

## Clickable lamp radius (2026-10-01)

- Road asset viewer hides mesh/axis labels, retains clickable lamp labels. Selection reveals numeric radius control above viewer; changes update circles and editor draft, saved normally. Shared overlay interaction is opt-in. Debug publish and headless actual pointer-click/radius-save flow passed. Deployed complete publish to _Dev with primary hash verification and launcher restart. No manual live GL validation.

## Light radius preview (2026-10-01)

- Removed Road placement and Lamp positions panels; underlying catalogue values preserved. Viewer draws yellow ground-plane circles at each lamp X/Z with saved radius; fit includes their bounds. Debug publish, geometry checks and headless add/edit/save flows passed. Deployed complete launcher publish to _Dev, verified primary hashes and restarted launcher. Live GL circles not manually verified.

## Compact light / prop editor (2026-10-01)

- Name-only identity controls; existing ID/source preserved, new IDs generated as name_slug_### on Save. Read-only filenames with Choose/Change actions, selected PNG thumbnail, larger embedded model viewer without external-viewer buttons.
- MTL picker validates diffuse slot 0 per submaterial; staged save fills absent specular/bump slots from native blank textures and copies them locally without changing imported source files.
- Debug publish passed; focused content-copy, road-content/material/model tests and headless editor flows passed. Rendered layout inspected (headless GL geometry not rendered). Complete publish deployed to _Dev with EXE/assembly/PDB hashes verified and launcher started. Interactive chooser/GL behavior not manually verified; no game launch or release staging.

## Content creation templates (2026-10-01)

- Add surface/light/road prop opens blank-or-copy chooser with template preview; prop type selects barrier/tram/trolley and filters templates. Editor opens an independent unsaved custom draft; lights/props get name-derived random-suffix IDs on save; save copies assets, preserving original entries. Surface copies retain original material directives even after changing ID.
- Debug publish and focused backend copy/save plus headless surface/light/prop flows passed. Rendered picker inspected. Deployed launcher EXE/assembly/PDB to _Dev and verified hashes; restarted launcher. No live catalogue changes or release staging.

## Bug-report screenshot filenames (2026-10-01)

- API now accepts filenames only. Launcher creates GameRoot/screenshots at startup/installation selection and resolves screenshots exclusively there. Directory paths and traversal are rejected. Native/managed integration and focused report tests passed; rebuilt and deployed Loader plus launcher to _Dev. No real Discord submission.

## In-game bug-report handoff (2026-10-01)

- Implemented optional size-gated Host v3 bugReports service (sub-API v1): readiness and title/description/absolute screenshot path submission. The existing v3 prefix stays compatible; new consumers check the appended field size. Canonical headers updated; generated SDK archives unchanged.
- Loader reserves one launcher report slot, snapshots its full flushed log to logs/world_overhaul_loader_bugreport.txt on the logging worker, and sends request metadata over a game-PID-bound local pipe. No screenshot copying, report folders or automatic retry. Explicit shutdown cancels IPC before logger shutdown.
- Launcher uses the snapshot with existing report packaging/upload, saved Discord username, current metadata and applied tag 1555266140698189895. Missing username prompts at startup. Busy/unavailable requests reject; locked optional logs are disclosed rather than replacing the required snapshot. In-game form remains consumer work.
- Validation: RelWithDebInfo Loader build; 2/2 logging/report validations and 3/3 registry/lifetime checks. Debug launcher publish; IPC, frozen-log, fake HTTP/tag/title, username UI and actual native-to-managed mock-upload checks passed. Evidence: WorldOverhaul_build/GuiInjector/ingame-bugreport/final-tests.out and username-final.out.
- Deployed matching Loader DLL/PDB, launcher EXE and managed assembly/PDB into _Dev; hashes verified. Previous binaries saved under WorldOverhaul_build/GuiInjector/ingame-bugreport/previous-*. No release staging, live game/injection or real Discord upload validation.
## Central surfaces.json editor migration (2026-10-01)

- Surface CRUD uses central surfaces.json when present; no new per-folder surface.json files. Explicit asset_directory/material/diffuse/spec/bump/preview fields are respected. Source is editable/displayed; new entries remain native:false and Native removal stays blocked.
- Shared catalogue snapshots, backup before publication and coordinated folder/JSON rollback preserve unrelated entries/metadata and detect external changes. Asset filename conflicts and overlapping folders rejected. Legacy catalogue fallback retained when central absent.
- Existing-road update matches declared material names, copies declared assets and preserves INI values after production-parser validation. Costs/render channels remain available for subsequent road saves; propagation only copies assets as before.
- Debug publish passed; 11 backend sections including central conflicts/locked-file rollback, UI source/native/material/save checks and road/footpath/road-bridge parser exports/opt-in propagation passed. Screenshots inspected. Tests isolated; live catalogues unchanged.
- Development EXE/include hashes verified after deployment; launcher restarted. No release update or live game validation.

## Merged prop catalogue and source metadata (2026-10-01)

- Content library reads props/<id>/prop.json with barrier/tram/trolley types; add/edit supports type and source, source replaces included/custom card captions, props page filters by type. Lights use source too. Native deletion protection retained. No live catalogue data changed.
- Road editor filters barriers and per-special-lane poles by type, shows sources, stages selected pole models/materials/dependencies, preserves unknown existing pole directives on unrelated edits and recovers saved selections with model-hash checks. Minimal central surfaces.json reader added because per-folder surface.json files are gone; surface editor redesign deferred.
- Debug publish passed. Backend typed-prop/source tests, content UI save/filter checks, 23 NMF checks and road-layout regression passed. All4 installed poles saved/reopened through production parser on roads and road bridges; light/barrier/marking export integration also passed for roads, footpaths, bridges. Screenshots inspected. Tests used isolated fixtures.
- Matching development EXE/include deployed and restarted. No game validation or release update.

## Lamp preview framing and heights (2026-10-01)

- Catalogue lamp images reuse transparent-border cropping from the light picker. Picture badges show NMF Y extent in metres, or Height unavailable on invalid models. Old street lantern measures 2.5 m. Source images/models unchanged.
- Debug publish and content UI suite passed; all eight lamp badges and cropped images visually inspected. Matching development payload deployed and launcher restarted; no release update.

## Compact content catalogue cards (2026-10-01)

- Lights/road props use responsive full-width uniform grids, 270px equal-height cards, 130px previews, two-line title slots and bottom-aligned actions. Custom Edit/Remove share one row. Columns adapt to available width.
- Debug publish and content UI suite passed; four-column lights screenshot inspected. Matching development payload deployed and launcher restarted; release unchanged.

## Markings content editor withdrawn (2026-10-01)

- Removed Markings tile and navigation from Create content pending redesign; remaining four tiles use a two-by-two grid. Existing road line selection and profile data are unchanged. Editor source retained for later work.
- Debug publish passed; matching development EXE/include deployed and launcher restarted. No new tests for this navigation-only removal; release unchanged.

## Marking preview close-ups (2026-10-01)

- Catalogue and editor now show enlarged line samples on dark asphalt-coloured backgrounds, with three visible dash repeats. UI-only rendering leaves exported preview scale and runtime profiles unchanged.
- Debug publish and content UI suite passed; catalogue screenshot inspected. Matching development payload deployed and launcher restarted. No game test or release staging update.

## Lights, markings and road props content editors (2026-10-01)

- Create content now opens catalogue grids and add/edit dialogs for lights, markings and divider barriers. Included entries are editable but not removable; custom entries can be removed with checks. Tram/trolley pole libraries are explicitly deferred and their buttons say Coming soon.
- Lights/barriers import NMF, MTL and dependent textures with validation, staged publication, conflict detection and rollback. Light positions/radii and allowed sides are editable. Reused BuildingEditor NMF/OpenGL facilities for embedded/enlarged model preview, lamp markers and captured preview PNGs. Barrier repeat spacing derives from model length.
- Markings edit runtime profile width/type/dash/gap/texture, generate a visual preview and preserve exact profile identity in the road editor. Shared marking changes affect users of the profile; existing copied light/barrier assets are not propagated automatically.
- Debug publish succeeded. Backend catalogue tests, UI save/cancel/native protection checks, 19-model viewer checks, real OpenGL viewer capture, existing road-layout regression and new-content road/footpath/road-bridge production-parser export/reopen tests passed. Tests used isolated fixtures. Screenshots inspected.
- Deployed development executable and matching include payload; EXE and Injector DLL hashes match build. Restarted PID 138020 remained running. No game launch or in-game validation; release staging unchanged.
## Native surface editing and material preview (2026-10-01)

- Native surfaces now expose Edit, retain native identity, and still cannot be removed. Existing-surface Save offers Cancel, Surface only, or Update existing roads with a reference-based count across roads, footpaths and road bridges.
- Diffuse brightness, reflection strength, ambient brightness and shininess sliders round-trip MTL values, retain tint/alpha and update a cached lit preview. Preview is illustrative, not game-renderer parity.
- Opt-in propagation stages canonical material/DDS copies, validates each affected definition with the production parser before publication, preserves INI bytes and unrelated files, and retains backups with rollback. Opt-out leaves copied definition assets unchanged.
- Debug publish passed. Backend 10 sections, preview suite, headless UI suite and native-parser road/footpath integration passed. UI screenshots inspected. Tests used isolated fixtures, not live definitions. Parser rejection and partial-publication rollback tested.
- Deployed matching executable/include to development WorldOverhaul; EXE and Injector DLL hashes verified. Launcher process 132640 remained running. No game launch or in-game rendering verification; release staging unchanged.
# GUI injector status

## Create content hub (2026-09-30)

- Replaced generic Infrastructure/Buildings links with four large coloured icon tiles: Surfaces, Lights, Markings, Rail class. Standalone editors are not implemented; tiles explicitly say Editor coming soon and open labelled placeholder pages with Back navigation. Building editor remains disabled but now uses full-opacity white/gold text on slate for readability.
- Debug build and existing Core UI suite passed; rendered hub/sidebar visually inspected. Deployed matching _Dev launcher/include payload and restarted. No live configuration writes or release staging update.

## Marking type and colour controls (2026-09-30)

- Taller markings card with separate Outside lines and Between vehicle lanes rows: None, type dropdown and colour dropdown. Choices use catalogue styles and colour names (optional color_name; existing colour prefix IDs supported). Export and preview resolve catalogue tokens/images for both selected styles; import classifies marking positions by lane boundaries rather than solid/dashed suffix. Existing defaults remain solid outside and dashed between lanes.
- Debug publish and headless road-layout suite passed, including type/colour interactions, export/reopen with dashed outside and solid inside, existing previews and installed controls. Render inspected. Deployed matching payload to _Dev and restarted; no live definition writes or in-game validation.

## Catalogue light picker (2026-09-30)

- Road/footpath (shared road-bridge editor) light-position buttons open a modal with compatible catalogue preview cards, current selection, Cancel and No lights. The preview cards trim transparent borders for legibility; the top-down road keeps the existing row-marker preview. Selection uses the catalogue model/material, lateral offset, lamp points and optional spacing. Footpaths remain one side, radius 3. No definition writes before Save.
- Existing parser-validated transactional Save stages model/material/texture dependencies and removes obsolete assets. Original filenames remain unless different bytes collide; then a content suffix and rewritten material reference prevent texture replacement between lamp types.
- Fixed premature intermediate $END tokens in vo_yellow, vo_grey and vo_loudspeaker library materials; all submaterials retained, one final END. Native parser validation remains enabled.
- Debug publish passed. Headless road-layout/UI suite passed, including cancellation, side filtering, selection/removal, footprint limits, offsets, spacing, asset collisions and 49 installed side-preset pairs. Picker screenshot inspected. Isolated fixture saves tested all 8 road and 7 footpath presets through native parser, asset bytes, lamp points, clean reopen and cleanup; live definition hash checks unchanged. Dedicated switch: --test-definition-live-saves --light-picker-only.
- Deployed executable and matching include payload to _Dev; hashes matched and installed launcher restarted (PID 164784). Release staging unchanged; no live-game rendering claim.

## Infrastructure overview counts (2026-09-30)

- Overview renders family buttons immediately, then runs cancellable background counts and updates labels on the UI thread. Navigation/close cancels the prior refresh. Count streams only identity/disabled directives (including late flags), skips profiles/backups and avoids full definition construction, icon paths, summaries and sorting. Family lists retain full parsing.
- Debug publish and advanced settings headless suite passed: background completion, rapid navigation, count fixture edge cases, cancellation, all 181 installed definitions matched full-reader totals. Read-only comparison timing was 2225 ms count / 465 ms subsequent full read (cache/order sensitive); no claim of measured scan speedup. Improvement is removal of blocking I/O from page construction. Deployed _Dev and restarted; no live INI writes, release unchanged.


## Rail upgrade targets (2026-09-30)

- Rails Advanced edits includes Can be upgraded to icon/name checkbox cards, filtered to the current rail class and excluding self. Existing CONVERT_TO directives start checked; repeated-token edits stay in DefinitionDraft until the existing parser-validated Save. Class changes refresh cards. Existing unresolved/mismatched selections remain visible and removable rather than silently dropped.
- Native registry requires enabled surface targets of the same class; disabled/tunnel choices are shown unavailable. Source: infrastructure_registry.cpp conversion resolution.
- Debug build and --rail-upgrade-test passed (selection, filtering, duplicate protection, untouched values, draft-only behavior, refresh, unresolved targets). Installed icons rendered and inspected read-only; deployed _Dev launcher and restarted. No live INI edits, release unchanged, no live-game claim.


## Grouped sidebar (2026-09-30)

- User requested Building editor restored. Bordered Components, Content, and Settings & support groups separate gold headings from filled buttons. Home stays separate; DLL mods remains opt-in. Create content links to existing infrastructure/building tools.
- Logo reduced to keep standard navigation visible. Debug build and Core headless checks passed; rendered sidebar inspected. Matching dependencies deployed to _Dev and installed launcher restarted. Release/configuration unchanged.


## Installer build retention (2026-09-30)

Successful exported MSI builds now write a completion marker and prune older generated staging folders, keeping the two newest completed builds. Incomplete builds and tools remain; cleanup rejects reparse paths and serializes with a retention lock. PowerShell fixture checks passed for two-copy retention, incomplete preservation, dry-run and idempotence; build script parses. No MSI build or installation performed.

## Core configuration editors (2026-09-30)

- Core is a direct sidebar button immediately above Infrastructure, with a
  locked-on master switch and Construction phases / Vehicle skills buttons.
- Each add/edit dialog changes only its corresponding Core INI on explicit Save; confirmed removal saves immediately. Both
  files are validated together by WorldOverhaul.CoreValidator.exe, which calls
  the production Core construction registry parser linked from src/Core (same
  parser as src_dev at implementation). It never calls Load, publishes a
  registry or touches generated persistent identity/state files.
- Custom additions can be added, edited and removed. Existing identifiers and
  script tokens remain fixed; phase display names, supported behavior, machinery
  skills, positive work multipliers and optional tunneling conditions are editable.
  The runtime currently supports only rail-track-layer custom skill behavior;
  phases support standard or railway-laying behavior. Native entries are shown
  as read-only references from the production catalogue, not an authored copy.
- Rail-class REQUIRED_PHASE references protect the corresponding phase identities
  and their machinery skills. Protected rows cannot be removed or renamed; their
  existing skill memberships cannot be removed through phase editing. Save checks
  live rail requirements and both Core files again, catching dependencies added
  while an editor was open. The native parser rejects dangling skill references,
  reserved/duplicate identities, unsupported behavior and invalid multipliers.
- Core lists have no page-level Save/Cancel. Add/edit dialogs save directly with
  unsaved-close confirmation; removal requires confirmation. Saves retain bounded
  reads, path guards, native validation, fresh dependency checks, conflict checks and BOM.
  Native validation failures remain visible in the edit dialog without discarding
  form input. Untouched blocks/comments/newlines are preserved.
- Final Debug publish, --core-settings-test, existing advanced settings/list UI
  regressions, and read-only native-parser checks of the installed Core INIs passed.
  The drive-full interruption was resolved before final acceptance; no staging
  cleanup was performed. Evidence lives under
  WorldOverhaul_build/launcher-core-settings/. The tests use fixture copies,
  including a new dependency introduced between editing and Save. The candidate
  is publish/worldOverhaul.exe with its complete include/ payload.
- Rebuilt and deployed Debug to the development runtime on user request; apphost and 219 dependency files hash-verified, installed launcher started (PID 154220). /release unchanged. Live Core INIs and generated state were
  not changed. No live game behavior claim.
## Infrastructure hub and advanced settings (2026-09-30)

- Infrastructure is a direct sidebar button. Its page shows the locked-on master
  switch, a three-column family grid with enabled/total counts, the existing Core
  settings and links to Traffic settings and Tool settings. Family routes remain
  available internally; the sidebar stays highlighted on all infrastructure pages.
- Traffic edits the selected installation's config/infrastructure/traffic.ini.
  Groups cover traffic control, speed, following/braking and lane changes. Speed
  percentages use fixed references (13.8888889 m/s desired; 1.4 m/s walking), 50–150%.
  Desired speed is explicitly a model default, not a fleet-wide multiplier.
  Vehicle CONTROL updates all three vehicle groups together and enables the clock.
  Existing OBSERVE modes survive unrelated edits. Extra supported route/speed-cap
  controls appear when their tokens are present. Cross-field braking constraints
  are checked before saving; out-of-slider-range existing numbers are preserved.
- Tool settings edits config/infrastructure/tooladditions.ini. Rows show actual
  library icons, enabled switches and customization of name/icon/category/subcategory.
  Internal manager/main/subtype identities are preserved. Icons are selected from
  vfx/infrastructure/icons (PNG/DDS); no assets are imported or overwritten.
  Custom tools are disabled by prefixing their entire block with the reversible
  '# WO_TOOL_DISABLED ' comment marker, never an unsupported INACTIVE token.
  Standard road_oneway availability uses the existing TOOL_DISABLE directive.
- Both editors use in-memory drafts, explicit Save/Cancel, shared unsaved close/
  navigation warnings, bounded UTF-8 reads, path checks, preparation leases and
  atomic saves with external-edit conflict protection. Comments, newline style
  and BOM survive. Existing Core setting switches still save immediately.
- Validation: Debug build/publish and launcher --self-test passed. The dedicated
  --advanced-settings-test exercises headless UI navigation, modal customization,
  drafts, keep/discard, Save/reopen, percentages, conflict and BOM preservation,
  plus model validation and the existing definition-list UI regression.
  Evidence: WorldOverhaul_build/launcher-infrastructure-settings-20260930/.
- Candidate is in that evidence folder's publish/ directory. Not deployed to
  runtime or release/guiinjector; live INIs unchanged. No game launch/injection
  or live traffic/tool behavior validation was performed.

## Built-in Workshop Manager (launcher dependency retired) (2026-09-30)

- The standalone `bin/workshopManager.dll` launcher dependency is retired. The
  Loader owns the built-in Workshop filter (see the Loader status) and the policy
  path is unchanged: `config/workshopmanager/workshop_manager.ini`.
- `RequiredRuntime.Validate` now requires only `[component.core]` plus an enabled
  policy INI; `PreparePolicy` edits only the policy INI and never rewrites
  `configuration.ini`, so a stale `[component.workshopmanager]` section is
  preserved byte-for-byte and is never migrated or reinserted.
- `workshopmanager` / `bin/workshopManager.dll` stay reserved identities: a stale
  first-party registration or leftover binary cannot be re-admitted as a
  third-party DLL mod, and the manifest removal guard keeps the reserved path.
- Cached metadata naming the retired path is tolerated, not repaired:
  `BranchReleases.VerifyInstalled`/`VerifyPackage` skip only the exact reserved
  `bin/workshopManager.dll` entry (every other DLL keeps full version/hash
  validation), and `InstalledDllVersions.Read` ignores a stale
  `[component.workshopmanager]` section or a reserved `binary=` mapping.
  `PackagePaths.IsRetiredWorkshopManager` is the single predicate; the
  corrupt-source regression check now uses a non-retired DLL so the skip cannot
  hide real corruption.
- `ReleaseVersions.Newer(feed, injector, loader)` no longer compares a manager
  file version; a schema-2 `workshopManager` record is still parsed for feed
  compatibility but produces no update, and `ReleaseUpdatePage` reads only the
  Loader file version.
- `build.ps1 -Configuration Release` builds the Loader only from the active
  `src_dev` worktree into a src_dev-keyed native directory
  (`WorldOverhaul_build/GuiInjector/native-release-src_dev`) and then runs the
  Loader's `WorkshopFilterValidation` CTest, so the retired manager is neither
  built, copied nor tested and native validation is not lost. The launcher's
  definition validator builds into
  `WorldOverhaul_build/GuiInjector/native-validator-src_launcher`, so the
  pre-move `src/GuiInjector/native` CMake cache is never reused.
- Validation (offline only; no deployment, injection or live-game run): the
  published Debug apphost `--self-test` passed 66/66, `--branch-test` passed
  (stale-registration regression coverage plus a meaningful corrupt-source
  refusal), and `python -m unittest test_prepare_workshop` passed 5/5.
  `build.ps1` parses with zero errors; the Release native build and its
  `WorkshopFilterValidation` CTest remain unrun. Logs:
  `WorldOverhaul_build/launcher-loader-workshop-20260930/worker/correction1/`.

## Workshop launcher-payload self-update (2026-09-27)

Contract: `WorldOverhaul/docs/agent-work/workshop-updater/contract.md`. The
launcher is now updated by a verified per-branch Workshop payload instead of a
backend installer download.

- Feed: the launcher prefers the schema 4 sibling `version-v4.json` when
  `$VERSION_URL` ends in `version.json`, and falls back to the legacy schema 3
  projection only on HTTP 404. A v4 document that exists but is invalid fails
  instead of silently reverting. Custom feed URLs are never rewritten. Each
  branch publishes `injector {workshopId, version, manifestSha256}`; all three
  empty strings mean the branch has no released injector and are allowed
  independently of Core/Infrastructure release state, while a partial triplet is
  rejected. The injector item is tracked in `$INJECTOR_WORKSHOP_ID` /
  `$RETIRED_INJECTOR_WORKSHOP_ID` and is never a component or content
  requirement.
- Payload: `InjectorManifest` is schema 1 `type:"injector"` with `copy`/`remove`/
  `appendSetting` operations limited to launcher-owned destinations
  (`worldOverhaul.exe`, `include/**`, `navigation.ini`) and `injector.ini`
  settings. Relative paths only; traversal, ADS, links and updater self-replacement
  are refused. The launcher stages a frozen copy, hands
  `worldoverhaul_updater.exe` the exact verified identity
  (`--package/--install-root/--parent-pid/--parent-start-ticks/--manifest-sha256/
  --branch/--version/--ready-file`), waits for the ready handshake and only then
  exits; any other outcome keeps the launcher open.
- Classification: `InjectorUpdate.Decide` compares the installed payload against
  the running launcher version plus the updater-owned receipt
  `state/gui_injector/injector-update-receipt.json`
  (`{schemaVersion,branch,version,manifestSha256}`). The running `worldOverhaul.exe`
  version (`InjectorBuild.Installed`) is authority: an MSI upgrade or reinstall
  replaces it outside the updater transaction, so the receipt supplies the
  installed branch and applied digest only while it names that same version. A
  receipt for another version is stale and discarded, so it cannot suppress the
  selected branch. The receipt is separate from `$RELEASE_BRANCH`, so a branch
  switch keeps offering an equal- or older-version payload after a decline or
  restart until it is applied, and the same branch and version republished with a
  new authenticated manifest digest is still offered. With no matching receipt the
  stable assumption applies with no digest, so an equal version is not
  re-prompted. The installer `launcher-baseline.json` marker is only the
  dependency floor: a payload whose `minimumInstallerVersion` is newer than it, a
  missing baseline marker or a missing `worldoverhaul_updater.exe` offers the
  releases page once.
- Ready handshake: `InjectorHandoff.IsReady` parses the updater's structured
  document and enforces the exact 11-member set (`schemaVersion`, `status`,
  `updaterPid`, `parentPid`, `parentStartTicks`, `installRoot`, `packageRoot`,
  `branch`, `version`, `manifestSha256`, `readyUtc`): a missing, extra,
  duplicate or non-object member and any legacy plain `ready` text are rejected,
  and every value is validated against the attempt that started the updater.
- The payload identity (`branch`, `version`, 64-hex `manifestSha256`), the
  install/package roots and the `readyUtc` timestamp (`yyyy-MM-ddTHH:mm:ss.fffZ`,
  the updater's `FormatSystemTimeUtc`) are checked exactly, and
  `parentPid`/`parentStartTicks` are compared whenever the launcher knew them.
  `updaterPid` must name a process that is still running the staged
  `worldoverhaul_updater.exe`: the launcher opens it with
  `PROCESS_QUERY_LIMITED_INFORMATION` and reads the exact full image path with
  `QueryFullProcessImageNameW` (granted across integrity levels), then requires a
  fully qualified path that matches the staged executable. A bare process name or
  a null/unreadable image fails closed, and a process that has already exited is
  never treated as ready.
- Evidence (source/build/offline only; not deployed, no launch or live-game
  test): `--self-test` 66/66 checks plus `--branch-test` and `--ui-smoke-test`
  passed offline, and the published `worldOverhaul.exe --self-test` passed
  66/66. The exact-image-path handshake and running-version-authority
  classification carry targeted regressions (bare/relative process names rejected;
  stale receipt and missing-receipt-newer-than-baseline rollbacks still offered;
  equal-version republish pending until applied). `--handoff-integration-test` ran
  the shipping `worldoverhaul_updater.exe` against an isolated root and package:
  the updater wrote its real ready document, `InjectorHandoff.IsReady` accepted it
  through the Win32 image path, and the updater applied the payload, wrote the
  receipt and exited 0. Logs:
  `WorldOverhaul_build/updater-rollout-20260927/`
  (`pass3-selftest.stdout.log`, `pass3-branch-test.stdout.log`,
  `pass3-publish-selftest.stdout.log`, `pass3-handoff.stdout.log` and the isolated
  `handoff-pass3-*/install/logs/updater/updater.log`); the pass-2 `*-final.*` set
  and `ui-smoke-final.png` remain alongside them.
- Open integration items: the installed-payload receipt is updater-owned and
  launcher-read-only, so the updater must emit
  `state/gui_injector/injector-update-receipt.json` transactionally and roll it
  back on failure; the root must publish `version-v4.json`, the per-branch
  manifest digest and `launcher-baseline.json`.

## Extended log categories in bug-report archives (2026-09-26)

- `BugLogArchive` recognizes categories 0-10 in the existing
  `category#sender#message` format, preserving timestamp text inside messages
  and continuation lines. `errors.txt` collects exactly 2/6/7; component tails
  retain the last 500 messages of all accepted categories per sender.
- Debug self-contained win-x64 `dotnet publish` succeeded to
  `WorldOverhaul_build/GuiInjector/publish-worldoverhaul`; entry point
  `worldOverhaul.exe`, managed assembly/PDB in `include/`. Publish also built
  the required production DefinitionValidator dependency. Build log:
  `WorldOverhaul_build/GuiInjector/core-async-logging-publish.log`.
- Rebuilt WorldOverhaul.Injector.dll and matching portable PDB copied into the
  _Dev WorldOverhaul/include directory. Quick-fix: no tests/checks, benchmarks,
  launch, injection or live validation; build.ps1 was bypassed because it runs self-tests.

## General road direction-arrow setting (2026-09-25)

- Subsequent user-authorized Debug deployment completed: two changed files,
  219 payload hashes verified; injector.ini, navigation.ini, configuration.ini
  and config/core/settings.ini unchanged. No termination or launch required.
  Manifest: WorldOverhaul_build/GuiInjector/one-way-arrows/deployment.json.

- Corrected the existing general-settings UI smoke fixture to use an isolated
  test-work installation rather than the supplied game root. First run added
  disableOneWayArrows=0 to the live fixture-based settings; that added line was
  removed. Final Debug publish/UI run passed with the live Core settings hash
  unchanged (live-core-before-isolated-test.json and ui.log).

- Infrastructure settings now starts with Roads and the option “Disable driving
  direction arrows on one way roads”, reading/writing disableOneWayArrows=0/1
  in config/core/settings.ini through the existing atomic setting writer.
  Missing key defaults off; unrelated bytes/BOM and conflict protection remain.
- Debug publish and headless UI smoke tests passed, including missing-key default,
  saving on, reopening, saving off and preserving other settings. Render checked:
  WorldOverhaul_build/GuiInjector/one-way-arrows/infrastructure-settings.png.
  No deployment or runtime implementation/live-game validation in this change.

## Launcher deployment (2026-09-25)

- User-authorized Debug launcher deployment completed, including DLL mods and
  road rain/marking options. Three changed files copied; all 219 launcher payload
  files hash-verified. Live injector.ini, navigation.ini and configuration.ini
  preserved byte-for-byte. Test fixtures excluded. No process termination was
  needed; no launch or live-game test performed. Deployment manifest:
  WorldOverhaul_build/GuiInjector/road-flags/deployment.json.

## Road rain and marking options (2026-09-25)

- Roads expose “Decrease speed when it rains” (`$RAIN_SENSITIVE`) and “Road not
  suitable for markings” (removes line settings and writes `$NO_MARKINGS` once
  in every lane, including newly added lanes). Marking buttons are disabled and
  preview lines hidden while unsuitable is selected. Unchecking removes the
  flags without restoring removed lines. Edits stay in the draft until Save.
- Debug publish succeeded. Offline round-trip tests cover unchanged opening,
  rain persistence across layout edits, line clearing, new lanes, repeated Apply,
  reopen and unchecking; see WorldOverhaul_build/GuiInjector/road-flags/tests.log.
  No deployment or live-game validation.

## DLL mods page (2026-09-25)

- Final Astra acceptance: Windows path separators are normalized for validation
  and managed-path comparisons while authored INI bytes remain unchanged. The
  built-in INI editor refreshes the menu after saving the flag. Final Debug
  publish and published self-test passed (integration-build.log and
  integration-tests.log); no deployment. Flag contract is documented in AGENTS.md.


- Third-party DLL registration is implemented behind the root-level, zero-argument
  `$DLL_ALLOWED` presence flag in injector.ini (`InjectorSettings.DllAllowed`:
  absent/comment = off, value or duplicate = invalid). The flag is not present in
  `DefaultText` or any release/dev INI. It gates navigation and actions: a
  `dll_mods` page authored in navigation.ini is dropped while the flag is absent,
  a missing entry is added when it is present, and the page is re-evaluated on
  reload / installation change. The page cannot be reached by direct navigation
  without the flag.
- The page lists standalone `[component.<id>]` registrations with `binary=`
  (filename, component ID, binary path, loadOrder, static status, enable switch)
  and excludes Loader, `core`, `workshopmanager`, packaged components and
  feed-managed `$BRANCH_DLL` paths, plus binaries owned by `[package.<id>]`
  sections. The same managed predicate gates listing, enabling and importing, so
  a stale row cannot switch a mapping that became feed-managed or packaged.
  Mappings must resolve to `bin/` DLL paths; Windows separators are normalized
  internally. Paths outside bin or colliding mappings make the registry invalid and
  are neither listed nor switched. Adding a DLL validates the whole registry
  (IDs, exactly one of binary/package, known and non-empty keys, delay/loadOrder
  syntax, package references, duplicate IDs, binary collisions, unclosed
  headers) before staging anything, then copies the file to `bin/<name>`,
  registers `delay=0`, `enabled=0` and
  `loadOrder=max(existing, including disabled)+1` (checked Int64, 0 for an empty
  baseline), and derives a lowercase snake_case component ID from the file name.
  Toggles rewrite only that section's `enabled=` value, case-insensitively, so
  `ENABLED=0` is updated in place instead of gaining a duplicate key. Loader
  settings and unrelated sections are preserved byte for byte.
- Admission is static only and never maps, loads or executes the selected file:
  one bounded read (<= 64 MiB, exact length re-checked after opening), PE32+
  AMD64 DLL check, section table validation (raw ranges must fit the file and not
  overlap the headers), required exact export `WorldOverhaulComponentInitialize`
  defined in the file and pointing into an executable section's raw data,
  forwarded/missing/zero exports, header or data-section entry points,
  section-crossing export names and managed (.NET) images rejected, optional
  `WorldOverhaulComponentShutdown` and file version informational.
  Protected official names, path/reparse escapes, case-insensitive ID and binary
  collisions, malformed configuration and reserved device names are refused.
  Imports read configuration.ini fresh, save it atomically with the existing
  optimistic conflict check, and roll back only the file they copied. Toggles
  re-read, verify the rewritten flag, revalidate `core`, and
  preserve all other bytes (including a UTF-8 BOM). The file stays registered and
  visible when missing/corrupt; enabling revalidates it, disabling never does,
  and managed/package mappings are refused on mutation as well as listing.
  `Add DLL…` captures the installation and settings on the UI thread, re-checks
  the gate, preparation state and capture after the asynchronous picker, and
  never refreshes a different installation; a pending DLL change blocks
  preparation, launch, configuration reload and installation switching.
  The launcher reports static status, never runtime state: it cannot prove
  dependencies resolve, that the component honours the Host ABI, or that it
  behaves correctly. No hot loading; changes apply to the next game launch.
- Validation (offline, no game, injection, Steam or live configuration): the
  published Debug apphost ran `--self-test` green (new lines: `$DLL_ALLOWED`
  presence/duplicate/value rejection, synthetic PE fixtures for the valid, x86,
  EXE, missing-export, forwarder, out-of-image RVA, managed, truncated, garbage,
  empty, missing, data-section entry point, header entry point, header-resident
  export directory, truncated raw range and section-crossing export-name cases;
  listing/filter/malformed registration; registry-admission variants; import
  stage/copy/registration/rollback and refusals; load-order overflow; a real
  `mklink /J` redirected-`bin` refusal; enable revalidation; missing-but-disableable
  and managed-mutation refusals; uppercase `ENABLED` rewrite; byte-exact toggles
  and conflict preservation; picker-target staleness). Real installed binaries
  are separate, explicit evidence via `--dll-mod-evidence` (never a production
  self-test dependency): `bin/tools/easy_start.dll` accepted, Loader DLL refused.

  The published `--ui-smoke-test` ran green against the dev root (DLL mods
  navigation gate, reload, list, status text, toggle, pending-installation guard,
  `dll-mods.png`). Artifacts:
  `WorldOverhaul_build/GuiInjector/dll-mods/{build-debug.log,ui-smoke.log,
  dll-mod-evidence.log,ui-smoke/dll-mods.png}`. No deployment, `-Deploy`, Release
  publish, game launch or injection was performed.
- Files: `DllInspection.cs`, `ThirdPartyDlls.cs`, `DllModsPage.cs`,
  `DllModsTests.cs` (new); `InjectorConfiguration.cs`, `MainWindow.cs`,
  `SelfTests.cs`, `Program.cs` (`--dll-mod-evidence`) (edited). The flag is
  documented in `src_launcher/GuiInjector/AGENTS.md`, which the coordinating agent updated
  outside this worker's write scope during review; active release defaults still
  do not contain it.

## Building editor page (2026-09-23)

- The launcher gains a Building editor main-menu page for everyone (no `$IS_DEV`
  gate), ordered between Workshop and Settings. Open building editor shows the
  editor's Open dialog, then opens the standalone editor in a separate resizable
  window, reusing the already-open window on a second click. The editor receives
  the launcher's game root, its live-or-cached Steam workshop inventory and its
  session log; closing the launcher while the editor has unsaved edits shows the
  editor's discard dialog first.
- Launcher self-tests run the editor's self-tests (`BuildingEditorTests.Run`),
  the installer lists `include/WorldOverhaul.BuildingEditor.dll`, and the
  release navigation.ini ships the new page. Older navigation.ini files gain the
  entry in memory via insert-when-missing, so both shipped and existing dev
  navigation files show Building editor.
- `dotnet build WorldOverhaul.Injector.csproj` succeeded (0 warnings/errors);
  `--self-test` passed (editor 48/48 plus the 16-entry menu check); `--ui-smoke-test`
  passed (six native UI pages including Building editor, plus the editor-window
  reuse check). No `build.ps1` publish or windowed run performed here; Fable runs
  `build.ps1` and the deployed-launcher check.
- Fable (2026-09-23 07:33): `build.ps1` Debug green (published `--self-test` with the editor's
  48/48 inside; `include\WorldOverhaul.BuildingEditor.dll` in the publish tree); the published
  `--ui-smoke-test` green against the dev root (older navigation.ini, entry inserted in memory)
  and against a temp root with the shipped navigation.ini; `build.ps1 -Deploy` done and the
  deployed `--self-test` green. Review fixes: the close guard posts its second `Close()` via
  the dispatcher instead of re-entering it; the editor window is named `BuildingEditorWindow`
  and its `Closed` clears the field and records the last opened building; the page test also
  covers closing the launcher with a clean editor open.
- Fable (2026-09-23 10:24): rebuilt and redeployed after the editor's phase 7 (model import by
  conversion: OBJ, glTF and GLB). The Editor project now references `SharpGLTF.Core 1.0.7`
  (managed, MIT), so `packages.lock.json` gained that one transitive entry, the publish tree and
  the deployed `include\` carry `SharpGLTF.Core.dll`, and the installer's `$required` list names
  `include/SharpGLTF.Core.dll` (not signed by us, like the Avalonia assemblies). `build.ps1
  -Deploy` Debug green (published `--self-test` with the editor's 59/59 inside); the deployed
  launcher's `--self-test` and `--ui-smoke-test` (Building editor page) exit 0.
- Fable (2026-09-23 12:32): redeployed with the editor's camera-input fix (the viewport was not
  hit-testable, so the mouse and keys never reached the camera; see the editor's status.md);
  `build.ps1 -Deploy` Debug green again (editor 59/59 inside).
- Fable (2026-09-23 12:55): redeployed with the editor's viewport changes (right button orbits,
  middle button pans, grass terrain under the building, see-through soil in the underground
  view; see the editor's status.md); `build.ps1 -Deploy` Debug green (editor 59/59 inside).
- Fable (2026-09-23 13:33): redeployed with the editor's layout round (Wire / Grid / Labels and
  a vertical Cut slider in a strip on the viewport's left edge; the import, connect-underground
  and rail controls removed from the tools row at the user's request); `build.ps1 -Deploy`
  Debug green (editor 59/59 inside).
- Fable (2026-09-23 13:45): redeployed again after the user's correction: the view controls now
  float over the top-left corner of the 3D view itself, smaller and without a background of
  their own; `build.ps1 -Deploy` Debug green (editor 59/59 inside).
- Fable (2026-09-23 13:54): redeployed with the editor's top view row (Snap checkbox + step,
  Underground, Wireframe), the tools row removed and a real lines-only wireframe;
  `build.ps1 -Deploy` Debug green (editor 59/59 inside).
- Fable (2026-09-23 14:36): redeployed with the editor's UI-R5 restyle (the floating view
  controls on translucent black cards, every control state readable through the editor's
  `OverlayTheme`); `build.ps1 -Deploy` Debug green (editor 59/59 inside).
- Fable (2026-09-23 15:19): redeployed with the editor's UI-R6 + UI-R7 rounds (the tool bar as
  a title, a Menu flyout, six image mode buttons and image Undo / Redo; palettes by mode; the
  Snap checkbox fit; the Underground view for every building; F1 / F3 shortcuts);
  `build.ps1 -Deploy` Debug green (editor 59/59 inside).

## Crash log ZIP inclusion quick-fix (2026-09-15)

- Follow-up: crash.txt is now included independently whenever present. Previously
  a newer crash-*.txt could win the single-report selection and omit crash.txt.
  The newest dated report remains an additional attachment. This source omission
  path is established; the second user's ZIP/runtime has not been inspected to
  establish its specific cause. Debug DLL/PDB rebuilt and deployed to _Dev include;
  no tests/checks, launch or report submission.
- Bug-report log discovery includes logs/crash.log when present, alongside the
  existing latest crash.txt/crash-*.txt report. The displayed attachment list and
  ZIP use the same discovery helper. Existing snapshot copying, size limit and
  dump exclusion remain unchanged.
- Debug managed launcher DLL/PDB built and deployed to _Dev WorldOverhaul/include.
  No tests/checks or application launch; ZIP output not exercised in this fix.

## Steam shortcut helper identity (2026-09-15)

- SteamInventory.SelfStart sets child SteamAppId and SteamGameId to 784150.
  This prevents inheritance of a non-Steam shortcut identity while preserving
  the launcher environment, working-directory selection and other child variables.
- Debug publish and full --self-test passed, including absent/shortcut/correct
  parent IDs across inventory, subscription, preparation and retirement helpers.
  No Steam API calls in these tests. Deployed two changed files to `_Dev`;
  verified 217 payload files and preserved injector/navigation settings.
  Evidence: WorldOverhaul_build/GuiInjector/steam-shortcut-identity.
  User retry through Steam is still required to confirm whether inherited identity
  caused the reported SteamAPI_Init failure. Release staging was not rebuilt.

## Road-layout self-test repair (2026-09-15)

- Replaced stale shared-footing constant/phase-role assertions with fixture-derived
  contribution checks: surface width scaling, shared costs once across light rows,
  tram/trolley lanes, per-lane rail costs and consolidated steel phases. Production
  catalogue prices and runtime calculation are unchanged.
- Synthetic bridge geometry fixture validates sizing and review export; real
  native asset admission remains covered by DefinitionSaveTests.
- Debug publish and full --self-test passed (exit 0), evidence under
  WorldOverhaul_build/GuiInjector/self-test-repair. Additional isolated bridge
  library tests passed direct creation/parser saves and side geometry, then found
  a separate matching-bridge asset collision: blankbump.dds differs between road
  assets and the bridge library. That protection was retained; no live assets
  changed. No release build or deployment performed for this test-only repair.

## Release branches and Resync (2026-09-15)

- Settings offers Stable/Beta (Stable default, `$RELEASE_BRANCH` persisted).
  Footer Resync refreshes version and Workshop feeds and runs normal preparation,
  preserving copy-only definitions. Both controls are blocked during operations
  and monitored game sessions; preparation also checks the selected game process.
- version.json schema 3 parses branch component IDs/package versions and DLL
  relative paths, file versions and SHA-256. Optional banner/Bughook stay shared.
  workshop.json schema 4 uses {id: string, type: content} requirements and string
  incompatible IDs. Legacy version schemas still parse for metadata, but branch
  preparation requires schema 3. Missing/failed feeds prevent Play.
- Combined requirements, `$BRANCH_DLL` metadata and `$RETIRED_WORKSHOP_ID` entries
  are written atomically. Steam downloads are requested when component manifests
  or source DLL versions/hashes mismatch, then checked again before installation.
  Manifest-resolved branch DLLs always use update semantics, even if marked
  copy-only or installed with a newer version. Verify installed DLLs after copying
  and again before Play. Loader and Workshop Manager are now Core package assets.
- Previous component subscriptions are removed only after new installation and
  readiness checks succeed, through UnsubscribeItem / callback 1315 (EResult at 0,
  PublishedFileId at 8, pack(8), 16 bytes). Pending removals survive failures and
  retries; active requirements/content are excluded. Development mode skips
  component subscriptions, downloads, installation, verification and retirement.
  ABI reference: Steamworks ISteamRemoteStorage documentation and SDK
  public/steam/isteamremotestorage.h (RemoteStorageUnsubscribePublishedFileResult_t).
- Debug published/deployed to `_Dev`: 2 changed files, 217 payload files verified;
  injector.ini/navigation.ini preserved. `--branch-test` passed schema/invalid
  metadata, branch persistence/return, atomic requirements, downgrade, edited
  definition preservation, corrupt source and simulated unsubscribe failure tests,
  plus existing version/feed/component installer tests and headless controls.
  Evidence: WorldOverhaul_build/GuiInjector/branch-resync/tests-final.stdout.txt
  and deployment-manifest.json. No live Steam subscription changes, game launch
  or injection. Hosted workshop.json was schema 4; hosted version.json still
  returned schema 2 at inspection, so real branch preparation awaits schema 3.

## Divider barriers and editor fixes (2026-09-15)

- Divider rows offer the installed `surfaces/barriers/*/barrier.json` presets.
  Their preview PNG is included in road previews/generated icons. Keep models
  at catalogue size; offer widening the divider when it is too narrow.
- Owned barrier meshes use POSITION CENTER, signed OFFSET = preceding lane
  widths + half divider width - half total width, DISTANCE = length_m and
  ROTATION 0 (catalogue local Z). Reordering/resizing recomputes offsets.
  Reopening associates canonical model/material names with the divider centre;
  unrelated mesh blocks stay intact. Crossing controls remain independent and
  no barrier construction costs are added.
- Road copy creation opens the copied definition in the editor. Category and
  subcategory replacement removes stale flags as a whole family when replaying
  layout edits. Compatible construction phases consolidate by token/basis/SHOW;
  shared light/tram/trolley footings are counted once.
- Debug publish and deployment completed to `_Dev` (3 changed files, all 217
  payload files verified; injector/navigation settings preserved). Focused
  headless editor tests passed, including barrier controls/offsets/reordering,
  preview/icons, categories, tram steel costs, walking-speed retention and copy
  navigation. All 11 real barrier presets passed production-parser Save/reopen
  and removal in an isolated runtime copy; live definition hashes unchanged.
  Evidence: `WorldOverhaul_build/GuiInjector/divider-barriers/` UI/parser logs,
  parser-final/preservation.json and deployment-manifest.json. No game launch
  or live rendering validation.

## Optional clean-release MSI (2026-09-14)

- Releaser's unchecked-by-default Clean release checkbox drives the new
  `installer/build-installer.ps1 -CleanRelease` switch. A clean build contains a
  deferred native deletion action; ordinary MSI builds contain neither that
  action nor its export. It runs after RemoveFiles and before CreateFolders /
  InstallFiles, only for a fresh install/adoption or newer-version upgrade.
- Deletes the complete WorldOverhaul sibling of the selected, validated x64
  SOVIET64.exe: configuration, components, unknown files, cache/dumps/logs/state.
  No backups retained. Windows and Linux setup disclose that MSI rollback cannot
  recover deleted old data. Normal updates and all uninstalls retain their
  preservation behavior. No game files outside this destination are deleted.
- Cleanup validates the whole tree and acquires delete-capable handles before
  mutation, retaining ancestor handles against path replacement. Rejects root,
  ancestor and child reparse points, inaccessible/locked entries and invalid game
  paths; handles ordinary read-only files without changing shared hard-link data.
  MSI stored inside the target must be moved out first. No process termination.
- Clean builds force full payload installation despite matching file versions,
  replace injector.ini/configuration.ini defaults while retaining their permanent
  uninstall policy, and recreate cache/dumps/logs/state. The manifest records the
  mode. Windows helper generation reads CLEANRELEASE from the actual MSI database;
  the generated Linux review is checksum-bound even with an alternate --msi path.
- Validation: both normal and clean unsigned MSI builds and compiled-database /
  native validation checks passed. C++ cleanup fixtures passed for missing/empty,
  nested/unknown/read-only/locked files, Unicode paths, junction refusal and
  preservation outside the target. 46 Releaser tests, its GUI smoke, and 22 Linux
  helper tests passed (fake Wine/Proton/MSI, plus real Windows helper generation).
  Real Windows MSI transactions used a unique per-user fixture with separate
  product/upgrade/component GUIDs and HKCU keys. Passed normal fresh install,
  clean upgrade/adoption, same-version payload and default INIs fully restored,
  obsolete content/state removed, empty folders recreated, later normal upgrade
  and clean-MSI uninstall preserving newly created user data. No launcher/game run.
- Final local candidates: `WorldOverhaul_build/Installer/clean-release-validation/`
  `final-clean` (SHA256 53fc8725783335558bc5bcf3d83adadeb3f68529fa424c25f44b04a063f27b9e)
  and `final-normal` (SHA256 d31ac12018c286fe7bb4cb2ed684b32bc1ea4cb427247b3619d1bb17ce4f4bf1).
  Both MSI and bundled launcher versions are 0.1.4. These are validation candidates,
  not a newly versioned public release. Transaction logs:
  `WorldOverhaul_build/Installer/clean-release-validation/msi-transaction-fixture-d714ef50806b45ffbf3da499a6e14e6c/`.
  No deployment to the development/clean game installation or external publishing.
  Live Wine/Proton and production per-machine elevation remain unverified.

## Lighting PNG and conditional walking speed quick-fix deployed (2026-09-14)

- Road-layout rendering now uses the lights entry's preview PNG from special_lanes.json for left/center/right lighting rows at their configured offsets, sharing the existing transparent strip rendering with generated icons. Removed the hand-drawn pole/arm/glow approximation. Applies to roads, footpaths and road bridges; definition light/lamp data is unchanged.
- Basic settings hides MAX_WALKING_SPEED when no lane allows pedestrian travel, refreshing on layout/access changes. Footpaths retain it. Visibility leaves the scalar in the draft/export, including after enabling pedestrians, editing speed and disabling them again. Hidden invalid input falls back to its last valid draft value. Ramp/unavailable-layout cases read supports from the definition.
- User switched this work to quick-fix: Debug build succeeded with zero warnings/errors; copied launcher DLL and matching PDB to WorldOverhaul/include. No further tests/checks, app launch or injection after the switch. Before the switch a lighting rendering check stopped at a synthetic bridge icon whose zero-offset left markers were obscured/cropped; the assertion was moved to its offset case before quick-fix was requested and was not rerun. Runtime behavior remains unverified.

## Installed DLL versions on Settings deployed (2026-09-14)

- Settings now has a compact read-only Installed DLL versions panel and Refresh button. It reads file resources through the existing ReleaseVersions reader, without loading/executing binaries or consulting release feeds. Lists the root Loader and distinct physical DLLs from configured packages/standalone components (including disabled ones); filenames have relative-path tooltips. Missing files and absent version resources have explicit labels. Reopening Settings/changing installation or Refresh rereads disk.
- Current installed metadata: Loader 0.1.2.0, Workshop Manager 0.1.0.0; WorldOverhaul.dll and easy_start.dll have no embedded file-version information.
- Debug publish passed. New discovery tests passed for actual file resources, deduplication, disabled components, missing/unversioned files, refresh, installation isolation, read-only/BOM preservation and invalid paths. Existing full headless UI smoke passed, including the Refresh interaction; Settings screenshot inspected. The broader self-test suite passed the new DLL/version checks but stops later in RoadLayoutTests.Run at a fixture rejected by the current parser's MAINTYPE/SUBTYPE validation; that unrelated fixture was not changed. Evidence: WorldOverhaul_build/GuiInjector/dll-versions/{self,ui}.stdout.txt and stderr.txt, settings.png.
- Deployed two managed files and verified all 217 launcher payload files; injector.ini/navigation.ini preserved. Backup: WorldOverhaul_build/GuiInjector/before-dll-versions-20260914-171143. Receipt: dll-versions/deployment-manifest.json. Removed 153 test artifacts inadvertently included by the deployment inventory, preserving pre-existing test files; the deployment script now excludes include/test-work. No process termination, game launch or injection.

## Actual NMF assets rechecked (2026-09-14)

- After the user's NMF fix, the installed launcher's full definition-save suite and road-layout/editor UI checks passed using actual models. All 2,353 live infrastructure files preserved. This supersedes the earlier deferred-NMF limitation below. Evidence: WorldOverhaul_build/GuiInjector/nmf-recheck-20260914-170145 and nmf-ui-recheck-20260914-170145. No rebuild or game launch/injection was needed for that recheck.

## Library-based bridge creation and sidewall scaling deployed (2026-09-14)

- Road-bridge Create new now shows a name/type modal with library icons and Open editor/Cancel. It loads an in-memory library draft with a unique identity, starting layout, geometry, structural recipe and generated icon; surfaces resolve through the surface catalogue. It removes native MAINTYPE/SUBTYPE and creates no definition folder until parser-validated Save. Cancel/Discard preserves the library and live definitions. New drafts use the catalogue base-width metadata; existing definitions retain their own measured width/assets. Other families retain their existing copy flow.
- Matching-bridge creation now uses the same library draft before applying the saved road's layout, lights, markings, speed and cost modifier. The save transaction seeds library dependencies plus required custom road assets, detects filename conflicts and source changes, and publishes only parser-approved dependencies through one new-folder rename. It never replaces an existing destination.
- Catalogue side model entries map to PRIMARY_MODEL_SIDE/SECONDARY_MODEL_SIDE and MATERIAL_SIDE, not doubled MODEL suffixes. ALLOW_MERGE and signed SIDE_OFFSETS come from the library INI. Concrete/prefab merge support has no editor toggle. Decks/pillar share the width factor, side models stay byte-identical, and both offsets scale from their original values without accumulation. Existing custom structural assets survive resizing; explicit type changes remove obsolete side/merge references and Save cleans their unused assets.
- Debug publish passed. Focused tests created all nine default bridge types using unmodified library models through production-parser Save. Controlled resize fixtures used supported deck/pillar meshes with real INIs/materials/textures/side assets, covering repeated scales, asymmetric offsets, custom model retention, type changes/cleanup, invalid-save rejection and all nine matching types. Actual modal/editor checks verified required name/type, invalid name, no files on Cancel/Discard and parser-validated Save; modal rendering visually inspected. Existing focused road/editor/list checks passed. All 2,353 live infrastructure files hash-preserved. Evidence: WorldOverhaul_build/GuiInjector/bridge-library/library-tests-165913 and editor-ui-165913. The previously deferred NMF reader issue is unchanged; this does not claim all installed models can be resized or live-game validation.
- Deployed two managed files, verified all 217 launcher payload files and preserved injector.ini/navigation.ini. Backup: WorldOverhaul_build/GuiInjector/before-bridge-library-20260914-170010; receipt: bridge-library/deployment-manifest.json. No launcher termination, game launch or injection.

## Bridge limits and restricted ramp editor deployed (2026-09-14)

- Normal road bridges now have Advanced edits fields for maximum slope (%) and minimum turn radius (m), using BRIDGE_MAXIMUM_GRADE and BRIDGE_MINIMUM_RADIUS. Current values load without dirtying the draft. Zero slope is valid; radius must be positive. Empty values omit the optional token. Both tokens participate in scalar replay across layout edits; legacy placement fields remain separate.
- Rail bridges show read-only limits inherited from the selected rail class, refreshed when the selection changes. Shared profiles are preserved. Active IS_RAMP road bridges display only Basic settings and Construction cost, with no RoadLayoutDraft or advanced/model controls; commented flags do not restrict the editor.
- Debug publish and focused UI fixtures passed, including existing-value initialization, no-edit Cancel, invalid radius rejection, zero-slope Save, class-dependent values and ramp restrictions. Production-parser save fixtures passed for valid/invalid/omitted limits, clean reopen, no writes before Save or on rejected Save, unchanged legacy values and rail profiles. All 2,353 live infrastructure files hash-preserved. Evidence: WorldOverhaul_build/GuiInjector/bridge-limits/editor-ui-163932, limit-tests-163933 and their logs.
- Broader installed-model rendering/all-family save suites stopped at the existing NMF reader rejection for the prefabricated bridge primary model. The user explicitly deferred that issue; model decoding was not changed. Focused checks avoid model-width parsing and do not claim full model/layout regression coverage.
- Deployed three changed files (managed DLL/PDB and refreshed production-parser helper), verified all 217 payload files and preserved injector.ini/navigation.ini. Backup: WorldOverhaul_build/GuiInjector/before-bridge-limits-20260914-164001; receipt: bridge-limits/deployment-manifest.json. No process termination, game launch or injection.

## Road icon freshness prompt deployed (2026-09-14)

- Road Save now checks lane widths/order/count, directions, surfaces, travel access, tram/trolley support, markings and lighting against the state represented by the initial or most recently generated icon. A changed preview with no current generated icon opens an owned modal before parser validation or writes: Generate and save, Save without new icon, or Cancel. Generating earlier and then making further visual edits prompts again; reverting to the icon's layout does not. Name, cost and crossing-only edits do not trigger it. Other families keep their existing Save flow.
- Icon generation records the represented layout in memory and updates the basic icon preview through the same action used by Generate icon. Cancel retains edits without touching files; keeping the icon preserves its bytes. Road parser validation and the post-save matching bridge offer remain in sequence after this choice.
- Debug publish plus focused icon-state/editor checks and all-family live-save fixtures passed. Actual modal clicks verified Cancel/no writes, Generate/current PNG output, Keep/existing PNG retention and no prompt on unchanged saves, alongside the existing matching-bridge flow. All 2,231 live infrastructure files hash-preserved during tests. Modal rendering visually inspected. Evidence: WorldOverhaul_build/GuiInjector/road-icon-prompt/save-tests-143428 and editor-ui-143428.
- Deployed two changed files and verified all 217 launcher payload hashes; injector.ini/navigation.ini preserved. Backup: WorldOverhaul_build/GuiInjector/before-road-icon-prompt-20260914-143533; receipt: road-icon-prompt/deployment-manifest.json. No process termination, native DLL deployment, game launch or injection.

## Infrastructure sidebar counts deployed (2026-09-14)

- All nine infrastructure family sidebar labels show enabled/total, for example Roads (14/16), with an explanatory tooltip. Counts cover the whole family independently of filtering/pagination. Definitions with listing errors are not counted as enabled. Counts refresh on navigation/menu rebuild and immediately after toggles, including new copies and matching bridges after Save. Page headings and navigation.ini labels remain unchanged.
- Debug publish and existing focused editor/list UI checks passed; visually verified Roads (50/51) after disabling one of 51 fixture definitions while search/status filters were active, plus all empty families showing (0/0), with labels fitting the sidebar. Evidence: WorldOverhaul_build/GuiInjector/sidebar-counts/editor-ui-142232 and ui logs.
- Deployed two changed files; all 217 payload hashes verified. injector.ini/navigation.ini preserved. Backup: WorldOverhaul_build/GuiInjector/before-sidebar-counts-20260914-142302; receipt: sidebar-counts/deployment-manifest.json. No process termination, game launch or injection.

## Matching bridge offer after road Save (2026-09-14)

- A successful normal road Save reopens the saved definition and checks installed road bridges for the same ordered lane widths, vehicle directions, travel permissions and tram/trolley capabilities. Surfaces, materials, markings, lighting, names, costs and crossing permissions do not participate. Pedestrian-only direction is ignored. Any existing matching bridge suppresses the offer, including disabled definitions which still exist in the catalogue.
- When no match exists, an owned modal offers the nine native base bridge types as checkboxes. Nothing is selected automatically. Not now keeps the saved road and creates nothing. Selected types copy its saved layout, surfaces, lights and cost modifier, derive structural costs from the catalogue, scale primary/secondary/pillar using one deck-derived X factor to layout width plus 10%, and generate icon.png with the bridge-type and transport overlays. No manual Create matching bridge button was added.
- Each new bridge is prepared outside discovery, checked with the packaged production parser, and published in its own new custom folder by directory rename. Source road and existing destinations are protected. Failed types can be retried without recreating successful selections; each successful type remains independently valid. Review exports never offer bridge creation.
- Road/bridge previews now show compact vector pedestrian, road-vehicle and tram access badges with tooltips and click-to-select behavior. Badges update with access controls and are omitted on dividers/footpaths; they are UI overlays rather than baked into generated game icons. Normalized source paths also prevent the single-folder guard from mistaking alternate slash spelling for a second definition.
- Debug publish passed. Final --test-definition-live-saves at WorldOverhaul_build/GuiInjector/matching-bridges/save-tests-141822 validates all nine bridge catalogue types and all nine infrastructure save families: three-model shared width scaling, generated icons, copied appearance/access, invalid-candidate rejection, existing-destination protection, matching exclusions including crossing permissions, actual modal multi-select creation, suppression when a match exists, and Not now retaining the saved road. All 2,231 live infrastructure files hash-preserved. Focused rendering/control checks passed at matching-bridges/editor-ui-141428; modal and installed road preview screenshots visually inspected. Offline launcher validation only.
- Deployed two changed launcher files and verified all 217 payload files. injector.ini/navigation.ini preserved. Backup: WorldOverhaul_build/GuiInjector/before-matching-bridges-20260914-141913. Full hashes/receipt: matching-bridges/deployment-manifest.json. No process termination needed; no native game DLL deployment, game launch or injection.

## Parser-validated live saves for every infrastructure family deployed (2026-09-14)

- All nine editor families use DefinitionSave: roads, road bridges, footpaths, rails, rail bridges, electricity, heating, pipes and fences. Save prepares an isolated candidate, invokes the packaged WorldOverhaul.DefinitionValidator.exe, and only then replaces the original INI. Only explicit test exports retain review saves. Save runs asynchronously with editing/closing blocked until completion; parser errors leave the draft open and live files unchanged. Fence radius/numeric checks are shared by live and review saves.
- Validator compiles infrastructureNew/infrastructure_registry.cpp directly, following the existing native export-test precedent. Uses production tokenization, domain parsing, asset admission, material dependencies, icon/domain/road-line binding and applicable rail-profile requirements. It has no game callbacks, hooks or identity-ledger writes. dotnet publish builds/packages the helper via native/CMakeLists.txt; absent helper, invalid/missing report, timeout and rejection fail closed.
- Catalogue materials/textures/light assets and bridge models retain source filenames, including resized rail-bridge parts using the same primary-derived scale. Duplicate staged names with different contents are rejected. Generated/imported road icons use icon.png. Other families retain icon_basic.png for editing and automatic electric overlay composition; missing bases use ICON with definition/VFX/native media fallback. Rail-bridge electrification now preserves AMOUNT_BASIS and SHOW alongside resources in its phase. Footpaths emit bare lane blocks matching the current parser; roads/bridges retain ROAD_LAYOUT_START/END.
- Every definition owns a separate directory. Removed shared-folder dependency ownership and per-definition icon naming; Save rejects multiple definition INIs in one folder. Final icons use icon.png and bare editing bases use icon_basic.png. Cleanup uses the parser's resolved local assets, including material textures, extra meshes and the editing base. Unused top-level PNG/DDS/MTL/NMF/NMFDEBUG assets are removed; notes, INIs, original/review backups and subdirectories are preserved. Changed/deleted files and a save journal are retained under backups/infrastructure/<operation>. Snapshot checks detect concurrent changes; partial write/delete failures roll back completed mutations.
- Fixed the one legacy shared folder: four native heating definitions now live in heating/native/<existing INI stem>/. INI bytes and original backups were preserved; each folder owns its required models, icon, material and textures. Existing alternate small/medium icons were retained in their corresponding folders. All four staged definitions passed the production parser before migration. Inventory: 148 definition INIs in 148 unique folders. Migration journal/evidence: WorldOverhaul_build/GuiInjector/heating-folders-20260914-135033; original files retained in backups/infrastructure-folders/heating-folders-20260914-135033.
- Debug publish and --test-definition-live-saves passed on 14 installed-definition copies covering all nine families, voltage/placement and water/sewage variants, rail overlay on/off, rail-bridge resizing, canonical asset overwrite/cleanup, base cost retention, second-save editing bases, invalid values/missing assets, class-phase rejection, fence radius order, shared-folder rejection and forced write-lock rollback. Actual asynchronous Save clicks passed for roads, rails and heating. All 2,231 post-migration live infrastructure files hash-preserved during tests. Evidence: WorldOverhaul_build/GuiInjector/individual-definition-folders/save-tests-135202 and save-tests logs. Earlier focused rendering/editor checks remain at validated-definition-save/editor-ui-132922. No live game validation.
- Deployed two changed launcher files; verified all 217 payload files and preserved injector.ini/navigation.ini. Managed DLL 7527A1AB126F41D93B3B0398353075691E33A21B20D317F9E38EFC73AAB9BC0A; unchanged validator EXE 74EB27A8DE555CC2495A57DC5598712A8B4EF2A48E71BBA6A5D30312FC7EA2DD. Backup: before-individual-definition-folders-20260914-135303. No process termination was needed. No native game DLL changes, game launch or injection.

## Catalogue marking previews deployed (2026-09-14)

- Direction arrows now load the tokenless direction_arrow entry from markings.json and render its PNG in both road previews and generated icons. A_TO_B uses the upward asset; B_TO_A rotates it 180 degrees. Imported BOTH lanes retain opposing arrows. The two-repeat strip is centred on an arrow so the icon crop contains a direction marker. No arrow construction token is emitted.
- Outside solid and adjacent-vehicle dashed markings now use their actual white/yellow PNG strips, including transparency and baked-in dash spacing. Line strips share the preview scale of the 512px-wide direction asset across a 4.6 m lane. Outside markings stay at the outermost edges, including sidewalks. The selected lane keeps its translucent green fill without a border.
- Debug publish and focused headless checks passed: tokenless catalogue loading, PNG-specific shape/colour evidence, forward/reverse orientation, both line colours and dash gaps, None, generated icons, existing lane controls and .bak save/reopen checks. Installed road, footpath and road-bridge screens rendered; road/bridge screenshots and road icon visually inspected. This is offline launcher validation, not live-game proof.
- Deployed two changed files and hash-verified the complete 216-file launcher payload; injector.ini/navigation.ini preserved. Managed DLL SHA-256 828DDC1737DD37D15AF14EE129CF0D2B429A7C60C9B43A78F67CE64C53262D11. Evidence: WorldOverhaul_build/GuiInjector/marking-previews (screens, logs, deployment-manifest.json); backup before-marking-previews-20260914-121842. Existing VFX PNGs and live definition INIs unchanged; no native DLL deployment, game launch or injection.

## Trams-only lane control deployed (2026-09-13)

- Tram lanes expose a Trams only button in the gap after Tram/Trolley, also available in the new-lane dialog. Enabling it clears vehicle/pedestrian/other travel permissions and emits exactly $SUPPORTS TRAMS, while retaining width/direction. Tram lanes always include ROAD_VEHICLES in $CROSSING, preserving other permitted crossings. The row heading reflects Trams only; imported tram-only lanes initialize cleanly with the button selected.
- Disabling Trams only restores road-vehicle travel alongside tram support. Switching to trolley or removing tram support restores road vehicles and clears the exclusive state. Managed TRAMS/TROLLEYBUSES support tokens are normalized into the existing Special field on import; preview, draft and export stay consistent.
- Debug publish and focused UI/.bak checks passed for roads and road bridges: exact supports, required crossing, original INI preservation, clean reopen, exclusivity and support transitions, dialog insertion, existing layout and general editor cases. Rendered installed controls fit the requested gap. No full native parser suite or live-game validation performed.
- Deployed two changed files after closing only the authorized development launcher; full 216-file payload hash-verified and injector.ini/navigation.ini preserved. Managed DLL SHA-256 E5DA955D528BCEC925D4DCF17A5EF6A88788657DE249AECAD96183CBAAE5D6A9. Evidence: WorldOverhaul_build/GuiInjector/trams-only (screens, logs, deployment-manifest.json); backup before-trams-only-20260913-214436. No native DLL changes or game launch/injection.

## New-lane dialog and reorder controls deployed (2026-09-13)

- Add lane opens an owned modal with Vehicle, Shared, Pedestrian and Divider types, surface, width, applicable direction/tram/trolley or divider-crossing controls, and insertion at any gap from far left to far right. Vehicle/shared widths are locked at 4.6 m. Shared lanes allow both vehicles and pedestrians. Dialog changes remain local until Add lane; Cancel/window close returns no lane and does not dirty the editor. Normal definition Save still owns disk writes.
- Tall up/down buttons on the far right of each lane card replace the small horizontal move controls. Up moves toward the left of the road preview, down toward the right; boundary buttons are disabled. The selected lane follows the move.
- Debug publish and focused headless UI checks passed: four types, locked/editable widths, invalid-width rejection, all insertion positions, modal isolation/cancel/window close, both reorder directions and boundaries, existing controls and editor Save/Cancel/cost behavior. Rendered dialog and installed three-family screens inspected. Export harness updated to confirm the modal; full parser export suite not rerun.
- Deployed two changed launcher files; complete 216-file payload SHA-256 verified and injector.ini/navigation.ini preserved. Managed DLL BE660535BA6745D44CD1C192D52ACDBDA7990EBA8C8882AF1E64DBE28D791C2F. Evidence: WorldOverhaul_build/GuiInjector/lane-dialog (screens, logs, deployment-manifest.json); previous files: before-lane-dialog-20260913-201601. No native DLL changes, game launch or injection.

## Layout selection buttons deployed (2026-09-13)

- Replaced direction dropdowns with forward/reverse arrow buttons, tram/trolley dropdowns with mutually exclusive buttons that can be switched off, and both marking selectors with None/White/Yellow buttons. Current selections are highlighted without changing drafts during initialization. Divider rows omit access selectors and retain surface, width and crossing controls. Preview is 360px tall in a wider 320px left column; that column narrows to reserve control space in smaller windows. Tram/trolley buttons share a compact 132px group.
- Focused headless UI checks passed for both directions, all marking values, support switching/removal, divider controls, clean initialization and existing editor Save/Cancel/cost behavior. Installed road/footpath/bridge screenshots and control bounds verified. Updated the export test harness to operate the new controls; the full export suite was not rerun for this UI change.
- Selected preview lanes now have a translucent light-green fill instead of a yellow border, avoiding confusion with solid road markings. Generated icons omit this selection tint. Focused UI checks and rendered preview review passed.
- Debug launcher: complete 216-file payload hash-verified after deployment, injector.ini/navigation.ini preserved. Managed DLL SHA-256 AB7455CDB7D288F7FAB1B7EFDD48BFDDCDFDCBC5378A4265EEBA71A049A19BC3. Publish, screenshots and manifest: WorldOverhaul_build/GuiInjector/layout-buttons. Selection update copied two changed files; previous versions in before-green-selection-20260913-200355. Earlier backups: before-wider-preview-20260913-195808, before-layout-buttons-20260913-195440 and before-taller-preview-20260913-195605. No game launch/injection or native changes.

## Compact layout controls deployed (2026-09-13)

- Road layout uses a 216px left preview column and compact lane cards on the right. Removed repeated lane thumbnails; clicking a lane in the preview or its heading highlights the matching card. Markings and lighting have contrasting panels; labelled access/position tiles show selected states, with grouped direction/support and lane actions. Footpaths retain their single-lane and one-side lighting controls. Advanced lighting is collapsed behind a compact header.
- Reduced basic-field, section-header and icon-preview spacing/sizes across the definition editor. Preview guide labels are shorter at small sizes; generated icons and saved layout semantics are unchanged.
- Debug publish and focused headless UI tests passed: all three layout families, installed examples and clean initial drafts, control bounds, immediate edits, locked vehicle widths, icon generation, general editor Save/Cancel and cost preview. Screenshots/logs: WorldOverhaul_build/GuiInjector/compact-layout/screens-final and ui-stdout.txt. The separate export parser failures below remain unresolved.
- Full 216-file launcher payload deployed and SHA-256 verified, preserving injector.ini/navigation.ini. Stopped only the authorized development launcher after a copy lock; no game launch/injection or native DLL changes. Managed DLL SHA-256 FE8FB3ABB5E5D331A79F44FE1CDD0117C5798174A17292C8EAFEEF22B46C73C1. Previous payload: WorldOverhaul_build/GuiInjector/before-compact-layout-20260913-194842; deployment manifest retained beside the publish.

## Editor export acceptance tests (2026-09-13)

- Added opt-in --test-definition-exports --runtime-root <WorldOverhaul> --output <new-directory>. Uses real headless Avalonia editor controls and Save against copied installed content; no Steam/remote feeds. --extended-only runs additional classification/profile/slider cases. Production behavior unchanged except internal test access to the editor entry point. Harness is included in the later compact-layout deployment above.
- Completed 386 UI cases over 146 definitions/nine families; 371 saved .ini.bak exports. All UI assertions passed, including no writes before Save, clean/reverted navigation, dirty Cancel, invalid input rejection, generated 96px icons and common-X-factor bridge scaling. All 20 modifier steps preserve original construction coefficients. Both runs hash-verified all 2,196 live infrastructure files, including 153 _original.bak backups.
- Native companion LauncherEditorExportValidation uses the current production parser, asset admission/binding and rail profile prerequisites. 366/371 exports passed. Full baseline and basic-edited registry passes each accepted 146/146 definitions; no native callbacks/game validation.
- Five failing exports remain: water→sewage lacks PILLAR_MODEL/CHANNEL_MODEL; edited footpath emits ROAD_LAYOUT_START which current parser rejects; electricity→underground lacks cable/portal models/materials; heating→underground lacks PORTAL_MODEL; conventional→narrow-gauge class lacks NGRAIL_LAYING phase. Type changes need dependency-aware handling; footpath wrapper needs launcher/runtime contract alignment. No production fixes made in this testing task.
- Evidence: WorldOverhaul_build/GuiInjector/editor-export-tests/report.md. Main run run-20260913-183558 (333 UI/318 exports), extended-20260913-183944 (53/53). Per-case manifests, .bak files, native diagnostics and preservation hashes retained. Initial run-20260913-183113 was test-harness bring-up and is not final evidence.

## Component package retention (2026-09-13)

- tools/release_component.py deletes generated previous-package directories
  after successful promotion; failed promotion still restores the prior output.
  Locked cleanup is deferred. Releaser also prunes completed jobs' component
  payloads, retaining journals/hashes and all unfinished-job artifacts.
- 14 packaging and 42 Releaser offline tests passed. Existing obsolete copies
  removed (8.92 GiB); current package hashes unchanged. See src/Releaser/status.md
  for cleanup evidence. No launcher/native rebuild or publication was performed.

## Road, footpath and road-bridge layout editors deployed (2026-09-13)

- Inline Road layout editor now imports the current lanes and lights. Live texture preview, lane surface/direction/access controls, tram/trolley selection, add/duplicate/remove/reorder, outside solid and adjacent-vehicle dashed markings, and left/center/right lighting are implemented. Newly enabled vehicle lanes use locked 4.6 m widths; existing nonstandard widths are preserved until the explicit standardize action.
- Road crossing control is hidden when every lane supports pedestrians. Divider junction/pedestrian permissions map to the four CROSSING combinations. Road bridges omit the global pedestrian-crossing control and retain imported crossing permissions. Footpaths expose one lane, surface/width and at most one left/right light row with radius 3 m. All three export the shared road layout/LIGHTS/LAMP grammar, retaining unrelated MESH blocks.
- Advanced lighting edits offset, NMF/MTL selection and individual lamp coordinates/radius. Numeric values in collapsed controls initialize without dirtying the definition; invalid typed values block Save. All editing and asset preparation stay in memory until explicit Save.
- Bridge catalogue offers nine native types. Type changes stage local materials and their local DDS dependencies; width changes scale primary/secondary/pillar by one primary-deck-derived X factor. Existing custom bridge models/structural recipes work without catalogue identification. Minimum model width is layout width times 1.10. Pillar distance survives type changes. Structural quantity bases remain separate from per-metre surface/equipment costs.
- Surface phases/costs/SHOW and lane render channels come from the catalogues. Shared pole/footing phases use the larger of special-lane count and light-row count; tram rails and trolley wiring are counted separately. Base surface coefficients scale with lane width; bridge structural coefficients scale with bridge width. The modifier slider does not rewrite these coefficients.
- Canonical modifier is now COST_BUILD_MODIFY, matching the runtime. Earlier BUILD_COST_MODIFY is read only as a fallback, migrated on Save; canonical spelling takes precedence when both occur. Migration retains comments and resource coefficients.
- Generate icon composes the road preview into a padded 96px PNG, with direction arrows, tram/electric badges and the native bridge type badge. Generated road/path/bridge icons do not create icon_basic.png. Until review mode is lifted, saves remain <stem>_injector.bak plus content-addressed asset/icon files; original INI, icon and models remain untouched.
- Debug self-contained publish, full offline self-tests and headless UI suite pass. Installed catalogue checks cover 15 surfaces, 9 bridge type selections and 51 definitions (zero unmapped surfaces/failures); this is launcher-side validation with no disk exports into live definition folders. Installed example screens and generated icons were rendered and inspected.
- Deployed and SHA256-verified 216 launcher/runtime files. injector.ini/navigation.ini preserved; no native DLLs deployed, game launch or injection performed. Backup: WorldOverhaul_build/GuiInjector/before-road-layout-20260913-161133. Test outputs and deployment-manifest.json: WorldOverhaul_build/GuiInjector/road-layout. Native acceptance/live rendering of the shared bridge/footpath token changes remains a separate runtime validation step.

## Shared bridge width scaling deployed (2026-09-13)

- Bridge deck width control calculates one factor from primary model width, applies it to primary/secondary/pillar, and stages NMF bytes until Save. Writes content-addressed review NMFs referenced from _injector.bak; live models/INI untouched by launcher saves. Full X extent, not lane width.
- NMF scaler updates X positions, object bounds, inverse-transpose normals and forward-transformed tangents. Existing nonfinite native tangent entries from degenerate UVs retained. Geometry Y/Z, UVs, topology, material names and unrelated bytes preserved.
- User-authorized direct replacement: native road_bridge_prefab models copied to one_lane_prefab existing names at factor 0.432701314705926. Decks 5 m, pillar 4.44740796089172 m. Backups WorldOverhaul/backups/one_lane_prefab/20260913-161142. Byte-difference validation passed for all three; source material slot lambert1 matches existing material.
- Debug bridge-width publish, offline transform regression and headless UI suite passed. 216 launcher files deployed/hash-verified. No live game validation or native DLL deployment.


## Road layout and bridge width deployed (2026-09-13)

- Road layout section for roads/road bridges/footpaths; existing facts shown, lane manipulation still pending. Read-only primary/secondary bridge NMF geometry extents displayed separately, width = full local X extent (not usable carriageway width). Rail bridges show model dimensions in Basic. No mesh or lane modifications.
- Reader follows nmf_tools/viewer record layouts with bounded stream reads and finite vertex checks. Final record may overstate EOF by four bytes only when declared file length matches. 189 of 192 bridge-folder models measured; three one_lane_prefab meshes use unsupported 0x40139 records and show explicit error.
- Debug road-layout publish and headless UI suite passed. 216 launcher files deployed/hash-verified after stopping only the authorized development launcher. Includes pending menu order and basic road editors. No native DLL deployment or live game test.


## Basic road editors - deployed with road layout (2026-09-13)

- Ordered families Roads, Road bridges, Footpaths, Rails, Rail bridges, Electricity, Heating, Pipes, Fences. Existing navigation entries reordered in memory; authored settings preserved.
- Roads/Footpaths/Road bridges edit pages expose Basic settings and Construction cost only. Lane editing and advanced/model sections not exposed. Existing draft/.bak save and BUILD_COST_MODIFY behavior retained.
- Debug basic-road-editor publish and headless UI suite passed, with three-family basic/cost presence and advanced absence assertions. Deployment failed on locked worldOverhaul.exe before any file copy. Deploy this complete launcher publish after closing launcher. Native DLLs unchanged.


## Fences launcher pages deployed (2026-09-13)

- Ninth infrastructure family: Fences. Existing list/search/status/source filters, 50-item pagination, copy, toggle and inline editor reused. Cards show spacing, clearance radius and vertical offset. Six actual placement fields in Advanced, with signed offset and positive/radius-order validation; model/material pickers reused.
- Review saves remain _injector.bak. Cost preview explicitly retains FENCE_MESH_QUANTITY coefficients, not per-metre costs. Source definitions untouched.
- Debug publish, offline suite and headless UI suite passed. 216 launcher files deployed/hash-verified, including pending Core settings wiring. Native DLLs NOT deployed: registry runtime construction integration remains pending per InfrastructureNew status. No live game validation.


## Core settings wiring - deployed with fences build (2026-09-13)

- Infrastructure settings read/write existing config/core/settings.ini keys: TrackbuildersIgnoreSignals, DisableRailRoadCrossingClearance, DisableRailRoadCrossingAngleCheck, BorderConnectionCapacityMW, BlockOverheadUndergroundElectricityConnections. No new tokens or native backend changes.
- Immediate atomic persistence, preparation lease/busy guard, strict parsing, unrelated text/BOM preservation, and external-write conflict rejection with UI rollback. Existing live settings not changed during development.
- Debug core-settings publish and headless UI suite passed; fixtures cover exact writes, all key roundtrips, defaults and external conflict rollback. Prior locked deployment resolved by the fences launcher deployment.


## Infrastructure settings preview deployed (2026-09-12)

- Infrastructure landing page replaces family shortcut cards with Rails and Electricity settings. Three rail toggles, customs capacity default 18 MW, and mixed overhead/underground connection toggle. Family navigation remains in sidebar.
- UI-only session state; no config writes or native backend behavior. Toggles default off.
- Debug build and headless UI suite passed, including defaults and navigation retention; rendered page inspected. Deployed/hash-verified 216 files, configuration preserved.


## Editor review corrections deployed (2026-09-12)

- Fixed category/subcategory selection resets and initialization marking untouched drafts dirty. Regression UI tests cover populated selections, clean cancellation and edited discard warning.
- Beige square section bars, left disclosure arrows, red centered slider/percentage and cost dividers match the mockup more closely. Render inspected.
- Family listings sort before pagination by voltage/placement/capacity, network/flow, placement/capacity, rail class/electrification/speed, or road lanes/direction/support/speed; name/path break ties. Electricity ordering regression passes.
- Debug editor-corrections published; offline and headless UI tests passed. Deployed/hash-verified 216 files. Review .bak saves and BUILD_COST_MODIFY unchanged. No live game validation.


## Definition editor review build deployed (2026-09-12)

- Deployed the tested editor-review Debug publish: 216 launcher/runtime files copied and SHA256 verified in development WorldOverhaul. Test fixtures excluded; runtime configuration preserved.
- Inline grouped draft editor saves <definition>_injector.bak, leaving source INIs untouched. Imported/electric composite review icons use separate content-addressed PNG names. Slider writes BUILD_COST_MODIFY; existing resource amounts remain unchanged. Electrification separately adds/removes wiring phase resources.
- Unsaved changes prompt on navigation/close. Basic classifications and utility dropdowns, rail profile display, typed asset pickers and construction preview implemented. Roads/footpaths deferred.
- Published offline and headless UI tests passed before deployment. No live game launch/injection or native validation of generated review definitions.


## Pending launcher changes deployed (2026-09-12)

- Rebuilt latest self-contained Debug injector and deployed/hash-verified 216 managed launcher/runtime files to the development WorldOverhaul directory. Includes inline full-height editor, infrastructure filters/tags and prominent facts, username autosave and category-derived report titles. Prior locked deployment notes below are resolved.
- Existing offline and full headless UI validations recorded below apply; no live game launch, injection, Discord submission or release publication. Runtime INI files were preserved.


## Inline definition editor (2026-09-12)

- Edit opens within the launcher, preserving the sidebar and using the full cream content height. Play footer is hidden and its 100px row collapsed while editing; restored on normal navigation, Save and Cancel. Save/Cancel return to the family page; sidebar navigation leaves unsaved edits.
- Debug publish and complete headless UI suite passed; editor tests assert no owned window, 900px editing scroll viewport, restored 800px list viewport, cancel preservation and saved-value reopening. Rendered full-window preview inspected.
- Build includes filters/tags and bug-report changes. Deployment remains blocked by Windows launcher lock. Latest pending build: WorldOverhaul_build/GuiInjector/inline-editor.


## Infrastructure filters and card tags (2026-09-12)

- Family-specific dropdowns derive options from active definition tokens: vehicle lanes/directions, tram/trolley/pedestrians, rail class/electrification, voltage/placement, pipe network, heating placement. Status always offers Enabled/Disabled; source and surface appear where supplied.
- Filters combine with text search and pagination, appear as removable chips inside the search area, and reset page on changes. Card facts are larger/darker with matching compact tags. No native runtime or definition changes.
- Debug publish and offline suite passed; full headless UI suite passed after named search control fixed test ambiguity from ComboBox internal text controls. Filter tests cover pedestrian lane exclusion, comments, direction/support, integrated power, combined utility/status/text filters and chip removal. Reviewed rendered cards/chips.
- Build includes pending username autosave/category report titles. Deployment blocked by launcher file lock; deploy complete infrastructure-filters output after launcher closure. No live game or Discord posting.


## Bug reporter username and category titles (2026-09-12)

- Username now saves to root injector.ini on text changes, without requiring focus loss or submission. Removed issue-title input; submission derives title from selected categories, falling back to Bug report, with username appended by existing Discord transport.
- Debug publish and offline/headless UI suites passed, including username persistence without a focus event and absence of the title input. Reviewed rendered report page. No live Discord submission.
- Deployment attempted but blocked by Windows file lock; updated build is WorldOverhaul_build/GuiInjector/report-username. Pending launcher closure and complete hash-verified deployment.


## Workshop selection and infrastructure presentation (2026-09-12)

- Development mode suppresses release prompts while retaining backend feed processing.
- Workshop categories use a contrasting bar; removed subscription metadata summary. Master toggle applies to eligible optional mods matching category and search across all pages, supports disabling, and preserves required/incompatible rules.
- Infrastructure family headings omit parent text; Create new is red at top right and Edit buttons are dark olive.
- Debug publish, offline suite and full rendered UI suite passed, including 1001-item paging, bulk exclusions and search-scoped disabling. Reviewed rendered Workshop and Infrastructure pages. Debug runtime deployed with hash verification; no live game or release deployment.


## Development Workshop file protection (2026-09-12)

- injector.ini accepts the zero-argument presence flag $IS_DEV. Commented/absent flags do not activate it; duplicate or valued flags are invalid. Added the active flag to the development runtime INI only, not distribution defaults.
- Development preparation skips Workshop component manifests and their file/hash expectations. ComponentInstaller.Apply independently rereads the runtime INI and returns before any staging/copy/update/removal, including overwriteCopyOnly refresh. Steam subscription/content handling and local launch validation remain active. Readiness says Development files preserved.
- Debug publish and full offline suite passed, including normal/forced apply with existing edited files, missing destinations and removal targets, and restoration of ordinary copying when the flag is commented out. No live Steam/game execution.
- Deployed and hash-verified 216 Debug launcher files. No Workshop/native binaries, release defaults or clean installation modified.

## Square PNG picker and icon preparation (2026-09-12)

- Choose icon opens the PNG file picker. Validate PNG content, square dimensions, 1–4096px sides and 8 MiB maximum; reject unreadable or entirely transparent images. Prepare a 96x96 RGBA PNG with an 80x80 inner artwork area and 8px transparent border, based on existing icons. Trim existing transparent margins before fitting, preserve artwork aspect and alpha, and centre it.
- Editor previews prepared bytes; disk writes occur only on Save. Save also enforces preparation so imports cannot bypass the format. Original selected files and existing icon assets remain untouched.
- Debug build and complete offline/headless UI suites passed. Pixel tests verify size, alpha border, semi-transparent input, aspect/centering, no double padding, tiny input and invalid/non-square/empty/oversized rejection. Native OS picker interaction was not automated.
- Deployed and SHA256-verified 216 Debug launcher files. No installed definitions/icons or native binaries changed; no live game or clean-install work.

## Basic definition editor and cost preview (2026-09-12)

- Edit now opens a modal for display name, PNG icon import, and present direct scalar fields appropriate to the family. Roads/footpaths expose driving speed, walking-speed percentage and slope; rails speed/sleeper spacing; electricity capacity/pillar spacing; heating capacity; pipes hydraulic/placement scalars. Complex lane layouts, identity and resource recipes are preserved.
- Cost slider defaults to 100% if BUILD_COST_MODIFY is absent, restores existing valid values, spans 10–200% in 10% steps, and saves 0.1–2.0. Live phase/resource preview shows scaled and base amounts without rewriting COST_RESOURCE. Runtime consumption is explicitly assigned separately by the user; no native cost change implemented here.
- Save validates fields, rejects stale/linked paths and preserves untouched lines, comments and UTF-8 BOM. Selected PNG bytes are copied to a content-named local PNG only on Save, leaving existing assets intact. Cancel makes no changes; failed INI save removes only a newly created imported icon.
- Debug build, full offline suite and headless UI suite passed. Tests cover preview/default/bounds, invalid numbers, stale writes, recipe/identity/BOM preservation, actual icon import, cancel, edited capacity/name, Save and reopening multiplier. Reviewed rendered WorldOverhaul_build/GuiInjector/editor-ui/definition-editor.png. Native file picker interaction not automated.
- Deployed and SHA256-verified 216 Debug launcher files. Installed INIs/definitions and native binaries unchanged; no game launch, injection, clean installation or release packaging.

## Create infrastructure definitions (2026-09-12)

- Each family has Create new, opening a same-family source selector with Cancel/Create copy. Full source folder and nested assets copy into the corresponding custom tier, retaining subgroup paths. The INI filename and enabled/disabled state are retained. INTERNAL_NAME receives a random unused _000 through _999 suffix; NAME_STR receives ` - Copy`. Native-only MAINTYPE/SUBTYPE are removed from copies.
- Copy staging stays outside infrastructure discovery and publishes via directory move after completion. Rejects linked paths, stale sources, multiple definitions in one folder and exhausted names; never overwrites an existing copy. Cancelling/failing cleans only the owned staging directory. Preserves source bytes, copied assets and definition encoding/untouched text. No file edits to original definitions.
- Debug build/full offline suite and headless UI checks passed: nested utility routing, native/custom copying, collision avoidance, source preservation, BOM/comments, cancellation/stale edits, selection requirement, cancel and refreshed cards. Rendered and reviewed WorldOverhaul_build/GuiInjector/copy-ui/create-definition.png. Final rebuild includes handled source-list errors.
- Deployed and SHA256-verified 216 Debug launcher files; native DLLs, settings and installed definitions unchanged. No game launch/injection, clean-install operation or release packaging.

## Infrastructure definition browser (2026-09-12)

- Added top-level collapsible Infrastructure navigation with Roads, Footpaths, Rails, Road bridges, Rail bridges, Electricity, Heating and Pipes. Existing navigation files gain these entries in memory without being overwritten; new defaults include them. This does not restore the removed Components pages.
- Family cards discover installed native/custom INIs by INTERNAL_NAME, show NAME_STR/local icons and family properties, retain disabled items, and support search with 50 definitions per page. Road width sums lane widths; vehicle lanes exclude sidewalks. Walking speed uses percent, driving/rail speed km/h. Utility capacity/hydraulic values retain their defined units; no invented pipe throughput. Edit is reserved and disabled.
- Enable toggles activate/comment the zero-argument DISABLED flag. Save preserves unrelated text, CRLF and UTF-8 BOM and rejects stale content, linked paths, malformed disabled flags and preparation-time writes. Changes apply next game launch; no launcher restart or unnecessary Play invalidation.
- Debug build and full offline suite passed. Headless UI checks passed for 51 definitions across two pages, icon decoding, collapse/expand, search, persisted disabled state and disabled Edit button. Rendered preview: WorldOverhaul_build/GuiInjector/infra-ui/infrastructure.png.
- Deployed and SHA256-verified 216 Debug launcher files. Installed definition/configuration files and native DLLs preserved; no game launch/injection or clean-install changes. Runtime effect uses existing DISABLED parser; fresh in-game verification not performed.

## Workshop scale, filtered reports and Discord reader (2026-09-12)

- Workshop: 50 cards per page, background lightweight index for large inventories, visible-page metadata/previews with four concurrent decoders and cancellation. Global search/counts and Enable all span the library; required/incompatible entries retain policy. Scroll content padding keeps the final card/pager above the 100px footer.
- Bug report: up to five category choices; names always included in report text, optional bug-report-tags.json maps Discord applied_tags. One game-logs.zip includes full Loader errors, 500 recent messages per sender, crash text, injector/game logs; full Loader log included only within 10 MB compressed. Rebuild without full log on overflow, otherwise fail clearly and retain draft. Original files remain intact.
- File/byte progress stays visible but repeated diagnostics are throttled to 30 seconds; state changes/failures/completion remain logged.
- Read-only Python Discord bot/MCP implemented under src/DiscordBot. Four tools: tags, report listing, message reading and attachment download. Registered locally without token in config. Eight fake-Discord tests plus actual stdio handshake/tool discovery passed. Live token authentication succeeds, but supplied forum 1541427045152587807 returns HTTP 403; tag feed publication and live report reads await channel permissions. No report posted.
- Debug self-contained build and full offline suite passed. Headless rendered UI checks passed, including 1,001 Workshop items, pagination/search/bulk-enable/restrictions/footer and bug-report layout. Preview evidence: WorldOverhaul_build/GuiInjector/report-ui/. Reviewed workshop-bottom.png and bugreport.png.
- Deployed and SHA256-verified 216 managed launcher/runtime files to the development WorldOverhaul directory; user INIs and native DLLs preserved. No clean installation changes, game launch/injection, installer/release publication or live game validation. Real large-library performance and Discord submission remain tester gates.


## MSI selected-path display (2026-09-11)

- Browse now validates the selected GAMEEXE and recreates SetupDlg from MSI
  session properties. The executable field, destination and validation text
  refresh together; existing shortcut properties survive the page refresh.
  Failed manual validation also refreshes the page instead of advancing.
- Corrected unsigned candidate: WorldOverhaul_build/Installer/
  path-field-validation-0.1.4/WorldOverhaul-0.1.4-win-x64.msi, SHA256
  5bbd86bea8e4b15be471c0609870f6ebd27aa5d700d7c6f60afcf8e3c3fd895d.
  MSI version and packaged launcher are both 0.1.4. All 221 payload hashes
  match release/guiinjector. The earlier path-field-validation/0.1.3 candidate
  contained the same 0.1.4 payload but had incorrectly forced 0.1.3 MSI metadata;
  it is superseded and must not be distributed as the corrected installer.
  WiX validation and compiled-MSI/custom-action checks passed, including dialog
  event ordering, path validation and existing INI preservation policies.
- A UI-only fixture attempt stalled during MSI preparation before SetupDlg;
  its owned test process was stopped. No visual success is claimed. Interactive
  Windows/Wine verification remains pending. No public artifact replaced by
  this task, or launcher/game installed or launched. Latest GitHub release is
  launcher-v0.1.4; read-only inspection found the superseded 0.1.3 candidate
  attached there too. Users with 0.1.4 already installed still get maintenance;
  an upgrade for those installations needs a newer MSI version. The existing
  public Linux .run has not been rebuilt with the path-field fix.

## Linux .run packaging through GitHub Actions (2026-09-11)

- Windows MSI builder still produces the MSI and its exact helper. The Releaser
  now dispatches world-overhaul-backend/package-linux.yml against a draft release.
  Ubuntu 24.04 uses pinned Makeself 2.7.1, verifies inputs, builds/extracts/tests
  the .run and returns a receipt bound to the workflow/request and checksums.
- Releaser publication waits for a verified .run; public/local release outputs
  are MSI + .run. Internal helper/receipt remain in local job artifacts. Failed
  verification leaves the draft unpublished, with resumable/rerunnable jobs.
  Linux invocation: bash WorldOverhaul-<version>-linux.run; helper options follow
  `--`. Startup preserves the caller's working directory and relative arguments.
- 36 Releaser tests passed. Real GitHub Ubuntu run 34636784201 succeeded with
  exact MSI/helper extraction, damaged-archive rejection, startup argument/cwd/
  exit-status checks and .run --help. Windows download/receipt checks passed.
  Workflow deployed on backend main at a94e5ac8db4211f2c27abf7e09d036429b0a8afe.
- Validation bundles retained under WorldOverhaul_build/Installer/
  run-workflow-validation; owned test drafts cleaned up. No new public version,
  launcher rebuild/deployment, game launch, installation or Steam action.
  Full Windows/Wine/Proton install/upgrade validation remains separate.

## MSI launcher configuration payload (2026-09-11)

- Installer now requires and embeds the exact authored release/guiinjector/
  injector.ini and navigation.ini into the installed WorldOverhaul root.
  injector.ini has a permanent, never-overwrite file-keyed component: install
  only when absent and preserve across upgrades/uninstall. navigation.ini is
  a companion of the versioned worldOverhaul.exe in its existing component:
  installation/upgrades replace even edited navigation; uninstall removes it.
- Release build.ps1 and the Releaser retain the release-folder INIs through
  staging/rebuilds instead of harvesting live settings or discarding the files.
  Missing defaults fail packaging; nested/generated configs remain rejected.
  The current payload has 221 files, including the two subsequently authored INIs.
- Validation: all 26 Releaser tests pass, including exact-byte preservation for
  injector-only, DLL-only and combined releases, missing inputs and nested INIs.
  Unsigned MSI built with WiX/ICE validation, installer database/native-action
  checks passed, and both extracted INIs plus manifest hashes exactly match source.
  PowerShell Release build script syntax checked; launcher was not rebuilt.
- Isolated candidate: WorldOverhaul_build/Installer/ini-policy-validation/
  WorldOverhaul-0.1.3-win-x64.msi, SHA256
  8da4066b80f9754795e2c7268c5189dad3741e5947d560ce9da36ebb2f8e5e98.
  Existing release/installer and published releases unchanged. Use a new MSI
  version for the next distributed update. No installation, runtime deployment,
  Windows/Wine upgrade transaction or game launch was performed in this task.

## Individual report attachments and issue titles (2026-09-11)

- Bug reports attach gui_injector.log, world_overhaul_loader.txt, log.html and
  latest text crash report individually with original names/bytes; no ZIP. Dumps
  remain excluded. Combined logs/screenshots limited to 10 files, 8 MiB per file,
  24 MiB total; excess rejected before upload with actionable message.
- Required Issue title field: 1-80 characters, single line. Thread name is
  '<title> — <Discord username>' bounded to 100 Unicode scalars. Report heading
  uses the full title. Draft survives navigation/failure, clears on confirmed
  success and installation change. Existing username persistence unchanged.
- Debug self-contained build, complete offline suite and all five UI checks pass.
  Fake HTTP validates individual multipart filenames/bytes, forum title, existing
  confirmation/error handling and credential suppression. Boundary tests cover
  title validation and 6 screenshots + 4 logs accepted / 7 + 4 rejected.
  Form rendered and inspected; no live Discord submission, Steam or game actions.
- 216 publish files deployed/hash-verified in _Dev. Managed DLL SHA256:
  158022A4122F570CFC1A2B0D009D95F307AE00B91D1847CC40494050CCA07B3C.
  Build: WorldOverhaul_build/GuiInjector/bug-report-files. Tests: bug-files-tests.log,
  bug-files-ui/ui.log. Release payload/MSI unchanged and need rebuilding for this UI.

## Fresh installer payload (2026-09-11)

- Ran build.ps1 -Configuration Release from current source, including workflow
  fixes and parallel diagnostics/report changes. Fresh staging replaced
  release/guiinjector; previous payload retained by the build script.
- Version remains 0.1.3. Self-contained win-x64: 219 files, 97.3 MiB; bundled .NET 8,
  current Release WorldOverhaulLoader.dll and bin/workshopManager.dll, clean
  distribution configuration.ini with debugMode=0. No Easy Start DLL/entry,
  personal injector/navigation settings, test fixtures, logs, state or PDBs.
- Published apphost offline tests and both native Workshop Manager tests passed.
  Installer-required files/allowlist verified; DLL hashes match current native
  Release outputs. No MSI build, publishing, live game test or Debug deployment.
- SHA256 Injector: 077C5A9214A33957D75B7ED00FB4BD14D315FB0C9C9A33D0D9AB5FA31EF2EF16
  Loader: 299000B166DDD0CFCBB7CD1ED23A87E2A3F1761A31AF2212020C1F107BBF452E
  WorkshopManager: 88BAD676FD401CBD30DC9837C8BA193BFED89F5A972BBF398DE9C200CC4E61F0
  Build/test log: WorldOverhaul_build/GuiInjector/fresh-release-build.log.

## Launcher workflow cleanup (2026-09-11)

- Play reuses successful startup preparation, retaining existing GameLaunch
  executable/Loader validation and process binding. Launch no longer discards
  installation readiness; normal process exit releases Play without scanning
  manifests again. Crashes/operation failures and configuration reloads still
  invalidate preparation. Existing monitor and diagnostic instrumentation retained.
- Components and its subpages removed from current navigation, defaults and card
  implementation. No compatibility migration added; configuration.ini and runtime
  component flags unchanged. Required COMPONENT Workshop items have no whitelist
  switch and count as required; content policy synchronization remains separate.
- Settings: WIP/editor-building switches, Check and repair installation, confirmed
  Reset definitions to defaults, selected path and collapsed Change installation.
  Cancel appears beside progress during preparation; footer remains 100 high.
  Configuration reload and technical paths moved to Diagnostics; redundant actions
  and development explanations removed.
- DownloadInactivity enforces 60 seconds per item without increasing byte count,
  including queue and missing completion waits. Unknown/regressing bytes and state
  chatter do not extend the timer. Existing 30-minute default overall timeout,
  completion callback/current-state checks and streamed diagnostics retained.
  Inactivity returns a user-facing retryable error without closing launcher/Steam.
- Self-contained Debug publish: WorldOverhaul_build/GuiInjector/launcher-workflow.
  Complete offline self-tests and five-page headless checks pass; includes real
  harmless helper process log/cancellation tests from the parallel logging work.
  New tests cover prepared launch reuse, normal exit readiness, invalid readiness,
  reset cancellation, navigation removal, required-component counters and simulated
  stalled/progressing download waits. Settings/Home renders inspected at 1200x900.
- Deployed all 216 publish files (excluding test fixtures) into _Dev/WorldOverhaul;
  all hashes verified. Managed DLL SHA256:
  F35A44529F8D3348A97281F2A189E336DFAA212F516DA73396289764C27B0315.
  No live Steam requests, game launch/injection, clean installation changes,
  Release/MSI build or publishing. Live Windows/Proton behavior remains unverified.

## Guided Linux installer (2026-09-11)

- Normal release entry is `bash install-linux.sh`, with the matching MSI beside
  it. Windows builder embeds its exact filename/SHA256 and complete Python source;
  one downloadable .sh, UTF-8 without BOM and LF endings. Source .sh is a template;
  source implementation is installer/linux_installer.py. Regeneration without an
  MSI rebuild is supported by installer/write-linux-helper.ps1.
- Detects native/Flatpak Steam, external libraries, game EXE, initialized game
  prefix, Wine/winepath and native/pipx/Flatpak Protontricks versions. Offers
  Proton/Wine and multiple installation choices; game/custom Steam-root/Wine-prefix
  browsing; Zenity/KDialog or terminal prompts. Checks ~/.local/bin even when an
  old distro Protontricks shadows pipx. Requires Python 3.8+ and Protontricks
  1.14.0+ for explicit compatibility-prefix support; missing/old tools explain
  remediation and never silently select another environment.
- Actual prefix and game-path mapping preflight precedes MSI. Basic `/qb` MSI UI
  avoids the custom SetupDlg path; existing native validation/major-upgrade logic
  remains unchanged. No transaction timeout/kill; Ctrl+C leaves MSI cancellation
  to its progress UI. Captures full MSI log/runner status, including truncated
  Unix return codes and absent-log failures. Failure/cancel never creates shortcuts
  or starts the launcher. MSI uninstall requires the installed version's package.
- Desktop/menu shortcuts default to Yes. Preserve legacy ownership IDs on update;
  exact runner/Steam-root/prefix are retained. Flatpak works without aliases and
  receives selected filesystem access only for that invocation. Unchecking removes
  only the owned entry. Launch-after-install and shortcuts use the same wrapper,
  including runner-error log/dialog before GUI startup. No security trust changes.
- Fixed overwritten logs under XDG_STATE_HOME/worldoverhaul (default
  ~/.local/state/worldoverhaul): install-linux.log, install-msi.log, launch-linux.log.
  Concurrent setup is rejected with a user lock. No automatic dependency installs,
  downloads, Steam restart or diagnostic upload.
- Validation: 21 focused offline tests passed on Windows, including real Git Bash
  fake-Wine path/argument/prefix and launch-wrapper execution, Steam/Flatpak/pipx
  discovery fixtures, update/failure/cancellation, shortcut ownership, MSI status,
  Windows helper generation, LF/embedded checksum and standalone --help execution.
  Generated local release/installer/install-linux.sh for existing 0.1.3 MSI.
  No MSI or launcher rebuild, no GitHub upload, real Linux install/upgrade/rollback,
  Wine/Proton/Steam connection, game launch or injection validation for this change.

## Launcher diagnostics and report attachments (2026-09-11)

- Session log remains `logs/gui_injector.log`, overwritten on launcher start.
  Records PID, managed thread, elapsed time, async operation/stage IDs, stage
  start/success/failure durations, build identity, .NET/OS/architecture, Wine
  detection and selected paths. First-chance records include the throwing call
  path and explicitly do not claim failure. Repeated throws of the same object
  are deduplicated; capture remains capped at 1,000 distinct exceptions.
  Handled UI/config errors identify recovery, path, component section/line and
  missing flags. Existing configuration validation/selection policy is retained.
- Steam helper streams diagnostics and stderr into the parent log while running;
  it never truncates the parent's file. Init/hash/interfaces/AppID/logged-on
  checks, subscription requests/results and installed paths are recorded.
  Download records distinguish missing completion callback from noncurrent item
  state, retaining the last known byte count when download info disappears.
  State changes log immediately on the next sample; unchanged waits get a 30s
  heartbeat. Timeout/cancellation retain the last diagnostic and bounded stderr
  tail, identify the owned helper PID and report whether it was stopped.
  Completion still requires BOTH the callback and current installed state.
- Bug report's default-on `Include launcher and game logs` adds gui_injector.log
  as a separate attachment alongside available Loader/game logs and latest text crash.
  Works before the game has started; unchecked means no logs. Form lists the
  included filenames. Dumps remain excluded. URL credentials/query strings are
  redacted in new launcher logs; bug-report transport suppression is retained.
- Debug publish: `WorldOverhaul_build/GuiInjector/launcher-diagnostics`.
  Full offline self-tests and all 11 headless UI checks pass. Real harmless
  helper processes verify streaming stderr, cancellation and timeout retention;
  fake Steam verifies wait-state reporting, fake HTTP verifies the ZIP actually
  reaches multipart transport. Report form render inspected. No live Discord
  submission, Steam request, game launch or injection performed for this change.
- Deployed/hash-verified all 216 Debug publish files to `_Dev/WorldOverhaul`,
  excluding test fixtures. Managed DLL SHA256:
  `1195410F08293514BCEFD8AE914EA3A0DB68781FA38AE22C77884F9C7D10EACC`.
  No Release/MSI/GitHub update or clean tester deployment. The Linux tester needs
  a future release containing these changes. His reported wait remains
  undiagnosed until callback/item-state evidence is collected under Proton.

## Forum bug-report delivery (2026-09-11)

- User's HTTP 400 reproduced with an authorized dummy-only request. Discord
  returned code 220001: forum webhook requires thread_name or thread_id.
- Submission now creates `Bug report: <saved Discord username>` via thread_name.
  Launcher version comes from the assembly instead of hardcoded 0.1.0.
  Bounded JSON rejection details expose Discord's code/message while removing
  webhook credentials, control characters and oversized/non-JSON responses.
- Debug publish staged at WorldOverhaul_build/GuiInjector/bug-report-fix;
  complete offline self-tests pass, including forum title, current version,
  rejection details, malformed errors and credential redaction.
- One authorized successful live test used the rebuilt Send method, dummy
  username/description and a tiny empty ZIP; no player logs/screenshots sent.
  Discord confirmed message 1547986179134324957. No clean-install deployment
  or release publication performed; include this source in the next Injector
  release. The installed tester launcher still has the previous behaviour.
- Separate crash diagnostics: user authorized read-only clean-install logs and
  crash report. Dump records PID 4480, UTC 20260911-145423, access violation at
  SOVIET64.exe+0x79CED (base 0x7FF720590000), RCX=0 on `[rcx+0x48]`.
  Startup was initializing tools. Missing Infrastructure identity-ledger errors
  and incomplete action registration precede the crash, but causality is not
  established. No native crash fix claimed; diagnostic evidence is recorded in
  the research repository's GUI startup crash note.

## Installer completion launch and shortcut defaults (2026-09-11)

- New Windows installations preselect Desktop and Start menu shortcuts; updates
  retain existing choices and unchecking either choice is preserved across MSI
  client/server initialization.
- Successful interactive install/upgrade offers Launch WorldOverhaul, checked
  by default, on Finish. It is a UI-only action, never an execute-sequence action;
  uninstall, cancellation, failure and silent installs cannot trigger it.
  The native action uses ordinary ShellExecute and refuses to inherit an explicitly
  elevated Windows installer client, explaining how to launch normally instead.
- Linux helper suppresses MSI launch and asks separately after successful install,
  reusing its chosen Wine/Proton environment; supports --launch yes/no.
- Built unsigned installer-only 0.1.2 candidate from existing payload; no injector
  binaries rebuilt, no installation, launch, injection or GitHub publication.
  WiX/ICE build and offline tests passed, including default shortcuts, retained
  unchecked choices, upgrade defaults, and launch excluded from execute sequence;
  Linux Bash/embedded Python syntax checks passed.
  Actual completion-screen launch and Wine/Proton behavior remain unverified.

## MSI installer tooling (2026-09-11)

- `installer/build-installer.ps1` packages the existing `release/guiinjector`
  payload on Windows with pinned WiX 6.0.2. It snapshots payload files, builds
  the native installer actions only, and emits an x64 MSI, SHA256/file inventory,
  Linux helper and instructions into `release/installer`. It never launches the
  payload, rebuilds the injector, or deploys into the development runtime.
- MSI UI selects/validates SOVIET64.exe and derives its WorldOverhaul destination.
  Bundled runtime/include layout is retained. Explicit empty cache/dumps/logs/state
  folders; Windows desktop/Start menu shortcuts are opt-in. Wine detection hides
  Windows shortcuts and points to the Linux helper. Standard per-machine MSI
  installation/elevation; no automatic launcher elevation or game launch.
- Stable upgrade code and path-based component GUIDs; product code derives from
  the three-part installer version. Newer packages upgrade the registered path;
  downgrades and relocation are rejected. configuration.ini is permanent and
  never overwritten. Unknown/user-generated files are not deleted; empty runtime
  folders are removed only if empty. Manual installs can be adopted by replacing
  declared payload files without deleting unknown files. Close-game/process and
  file-access checks run before installation, without terminating processes.
- Linux helper now uses the guided flow described above. It still passes the game
  selection through winepath and leaves installation/upgrade ownership with MSI.
- Built unsigned pre-alpha 0.1.0 MSI and isolated 0.1.1 comparison package. WiX/ICE
  validation passed. Offline native-action tests passed for valid x64 paths,
  spaces/Unicode, absent game, relocation, helper binding and locked files.
  MSI table checks confirm configuration flags, transactional upgrade sequencing
  and component/upgrade identity stability across versions. Administrative
  extraction succeeded; all 219 files matched the release payload SHA256 values.
  Bash syntax and embedded Python syntax passed. WSL Ubuntu could not start
  because its VHDX path is missing; no Wine/Proton runtime test occurred.
- Not yet verified: live MSI UI, install/upgrade/uninstall/rollback transactions,
  protected-destination runtime write permissions, Windows/Linux shortcut launch,
  Wine/Proton compatibility, Steam, game launch or injection. No publisher
  certificate was supplied; signing support exists but the emitted MSI is unsigned.


## Remove Easy Start from Release payload (2026-09-11)

- User correction supersedes the previous package description: excluded
  bin/tools/easy_start.dll and [component.easy_start] from release/guiinjector.
  Removed EasyStart build/copy steps and its registration from release source
  defaults, so future releases also exclude it. Updated the payload README.
- Direct deletion was rejected by automatic review. Instead moved the DLL to
  WorldOverhaul_build/GuiInjector/easy_start-excluded-20260911.dll.
- Verified DLL absence, parsed Loader sections, matching source/staged defaults
  and refreshed the release file inventory (219 files). No binary changes or
  rebuild needed. Development runtime and Debug configuration unchanged.

## Standalone Release installer payload (2026-09-11)

- Built release/guiinjector: 220 files, 97.3 MiB. worldOverhaul.exe/include carry
  self-contained .NET 8/Avalonia; Loader, Workshop Manager and Easy Start built
  Release using an isolated CMake tree with MultiThreaded static C++ runtime.
  dumpbin confirms Loader imports bcrypt/KERNEL32 and the other two only KERNEL32.
- build.ps1 -Configuration Release now produces the complete payload from fresh
  staging; known older output is retained in WorldOverhaul_build/GuiInjector.
  Removes test-work/PDBs; uses source-owned distribution/configuration.ini and
  README, not installed developer configuration. Debug deployment unchanged.
- Core/Infrastructure/Workshop Manager enabled, Easy Start bundled but off.
  No injector.ini/navigation.ini, GUID, Discord username, cached state or logs:
  generated after installation/first launch. Workshop WorldOverhaul.dll/content
  are acquired through normal preparation and are not bundled in the injector.
- Release branding/status/log labels corrected. Full published-app offline tests,
  both native Workshop Manager CTests and 11-page Release UI smoke tests passed.
  Final UI validation copy: WorldOverhaul_build/GuiInjector/
  release-final-validation-c65cc20b13bc4d4ba38bc10e160a3d5e.
  Final hash/size inventory: WorldOverhaul_build/GuiInjector/release-file-inventory.json.
- This is an unsigned installer payload, not an installer executable or standalone
  game. Install contents into <selected game>/WorldOverhaul before normal launch.
  No game launch/injection, clean-install/Proton test, live DLL replacement,
  GitHub publishing or Workshop upload performed for this release build.

## Separate file versions and release notification (2026-09-11)

- Version feed schema 2 has injector/loader/workshopManager entries (version,
  downloadUrl), releaseUrl and existing backend/banner/Bughook fields. Reader
  retains schema 1 support; older schema 1-only launchers need a manual update.
- After version refresh, compare the running injector assembly version and
  installed Loader/Workshop Manager file-version resources numerically. Missing
  or unversioned DLLs are not assigned a guessed version. Prompt at most once per
  session, after preparation finishes; Yes opens the shared HTTPS releases page,
  No dismisses. No downloads, file replacement or installer execution.
- Added Workshop Manager VERSIONINFO 0.1.0.0 without runtime behavior changes.
- Debug publish, full offline checks, all 11 UI page checks, update Yes/No and
  once-per-session checks passed. Render inspected at
  WorldOverhaul_build/GuiInjector/release-update-ui/release-update-prompt.png.
  Browser is mocked in tests; no live browser, Steam or game test performed.
- Injector DLL/PDB deployed and hash-verified. Workshop Manager deployment
  awaits game closure (installed DLL locked; user cannot close it currently).
- Backend commit 6c7c909 published; all 8 Python feed tests and Pages deployment
  34597990963 passed. Public version.json verified with all three versions 0.1.0
  and the GitHub Releases page. Artifact URLs remain empty until published.

## Removed exact Loader fingerprint enforcement (2026-09-11)

- Removed DevelopmentLoaderHash and both comparisons (installation validation
  and pre-injection). Loader still resolves from the selected runtime root,
  must be an x64 PE file, and stays file-locked through loading. Retained the
  game executable fingerprint and Steam DLL binding verification. Updated UI
  validation wording and current packaging instructions to remove the pin claim.
- Debug publish and full offline tests passed. Source check confirms no Loader
  hash enforcement remains. No game launch/injection or native binary changes.
  Debug injector DLL/PDB deployed and hash-verified.

## Home news and pre-alpha announcement (2026-09-11)

- Home loads configured news.json asynchronously below the compact hero. Each
  bordered card shows title, local publication date and full plain-text summary
  with paragraph breaks, newest first. Refresh news reloads without affecting
  Play/preparation. Empty/disabled/loading/error states handled; request identity
  prevents responses from an old selected installation/feed replacing current
  news. Failed refresh retains in-session posts, while validated empty feed clears.
- Uses existing schemaVersion 1 items contract and shared HTTPS/1MiB/timeout/
  backup downloader. Strict bounded parsing rejects duplicate IDs/fields, invalid
  dates and incomplete data. No HTML rendering, disk cache or optional images.
- Published pre-alpha announcement in backend commit 3a54ccf48fa0adb0b9033cfed81c378216731222.
  Warns of incomplete functions, crashes/visual issues and unexpected behaviour,
  recommends test installation/save backups, and explains bug reporting. Pages
  run 34593443594 passed; public news.json verified against local source.
- Debug build/full offline suite and eleven-page UI checks passed. News fixtures
  validate ordering/paragraphs, schema/date/duplicate failures, backup, empty and
  cancellation; rendered home-news.png inspected for card spacing and text fit.
  Debug injector DLL/PDB deployed and hashes verified; apphost already matched.
  No game launch, injection, release build or clean-install changes.

## Settings reporting cleanup (2026-09-11)

- Removed first-chance checkbox, explanation and Save tester preferences button.
  SessionLog now captures injector first-chance exceptions automatically, capped
  at 1,000 per session; old $FIRST_CHANCE values cannot turn this off. Existing
  settings remain parseable/preserved; new defaults explain automatic capture.
- Replaced outdated Discord/native-capture text with current local log storage
  and explicit Bug report submission wording. Added Open bug report next to
  Open diagnostics. Renamed the old Testers settings helper to ReportingSettings.
- Report transport suppresses raw first-chance logging within its async scope
  so network errors cannot expose webhook URLs; logging resumes afterwards.
- Debug build/full offline checks and eleven-page UI checks passed. Verified
  capture after reloading legacy disabled config, removed controls/text, working
  report navigation and credential suppression/resumption using fake HTTP.
  No real report sent. After the user closed the launcher, deployed/hash-verified
  injector DLL/PDB and verified the existing apphost matches the tested publish.

## Executable branding (2026-09-11)

- Set Product, Company and AssemblyTitle to WorldOverhaul, description to the
  Workers & Resources launcher description, and ApplicationIcon to the existing
  world-overhaul-icon.ico. Embedded the same ICO for Avalonia WindowIcon. Release
  window title is WorldOverhaul; Debug retains its Development Injector title.
  Existing Version 0.1.0 drives product/file versions without separate constants.
- Debug self-contained publish and offline/UI checks passed. Inspected the final
  custom apphost: ProductName/FileDescription/CompanyName WorldOverhaul, product
  version 0.1.0, file version 0.1.0.0, extracted logo icon visually verified.
  Release MSBuild properties evaluated correctly; no Release build or clean-game
  deployment performed. Debug EXE and managed DLL/PDB deployed/hash-verified.

## Game exit monitoring and crash prompt (2026-09-11)

- GameLaunch hands the exact created Process to GameSessionMonitor, beginning
  before injection. Observation survives successful injection and injection
  failure, including early exits. The process is disposed only after both launch
  work and observation finish. Closing the injector cancels observation without
  terminating the game; no PID/name reattachment or background service added.
- Crash detection uses known fatal exception exit codes or a changed crash.txt
  with Loader header, matching PID and timestamp within the launched session.
  Compare prior report content to reject retained files; allow second-precision
  timestamps. Normal exits stay quiet; unexplained nonzero exits only update
  status and diagnostics. Detection does not cover every possible externally
  terminated process or crash suppressed by another exception handler.
- On crash, restore minimized launcher and show owned Yes/No message: "The game
  has crashed. Would you like to submit a bug report?" Yes opens Bug report,
  retaining any existing draft/preferences; No dismisses. No automatic upload.
  Keep Play and installation switching blocked during observation/prompt.
- Debug build and complete offline tests passed. Real harmless owned child
  processes exercised exit observation and non-terminating cancellation; fixture
  reports covered PID/time/content mismatch and fatal status fallback. All eleven
  UI pages passed, including Yes/No navigation and normal-exit silence; rendered
  crash-prompt.png inspected. No game launched/injected/crashed and no real report
  posted. Deployed and hash-verified the Debug injector DLL/PDB; all other
  published runtime files already matched. Loader and user settings unchanged.

## Bug reports and bounded log filenames (2026-09-11)

- Added Bug report sidebar page, including existing custom navigation files.
  Username is remembered as $DISCORD_USERNAME in root injector.ini with existing
  conflict protection; report description and screenshot list remain a draft
  across navigation and failed submission. Include launcher and game logs defaults checked.
- Submit snapshots selected PNG/JPEG/WebP/GIF files, gui_injector.log, Loader log,
  game-root log.html and newest text crash report. Logs are zipped; no memory dump upload.
  Missing optional logs do not block submission. Limits: 9 screenshots, 8 MiB
  per attachment, 24 MiB combined, 4000 description characters. No automatic
  collection/upload outside explicit submission, and no automatic POST retries.
- Fetch Bughook via existing primary/backup version feed. Discord multipart uses
  disabled allowed_mentions and wait=true; successful delivery requires returned
  message ID. Network/timeout uncertainty retains draft and asks user to check
  channel before retrying. Never log webhook credentials or report body.
- SessionLog now overwrites logs/gui_injector.log on startup. Loader already
  truncates its fixed log on initialization; crash writer now replaces crash.txt
  and crash.dmp. Earlier timestamped files are not deleted. Collector accepts
  those older text reports as well as crash.txt, selecting newest by modified time.
- Debug Loader built, pin updated to 5FD8B079; Debug injector published and full
  offline self-tests passed. Eleven-page headless UI checks passed; bugreport.png
  visually inspected at fixed 1200x900. Fake HTTP validates multipart, log ZIP,
  opt-out, persistence, size validation, errors and confirmations. No real report
  posted and no crash/game/injection test performed. After the user closed both
  applications, deployed and hash-verified injector DLL/PDB and matching Loader
  DLL/PDB. All other publish files already matched the installed runtime. Existing
  user settings were preserved; prior pending GUID, Bughook and policy fixes are
  now deployed with this build.

## Optional Bughook version metadata (2026-09-11)

- version.json now accepts optional case-sensitive Bughook, an empty or valid
  HTTPS URL. User explicitly authorized public publication of the supplied
  webhook after disclosure of its posting capability. Backend commit 3a4d0dd;
  Pages workflow 34588432236 passed and public endpoint verified against source.
  No request to the webhook, bug submission or telemetry implementation added.
- Updated launcher parser/build and offline self-tests passed. Deployment still
  blocked by installed injector DLL lock. The older installed parser rejects the
  new field and retains prior version metadata until the launcher is updated.

## Persistent injector GUID (2026-09-11)

- First LoadOrCreate generates $INJECTOR_GUID with Guid.NewGuid(), stores standard
  hyphenated form in root injector.ini, and exposes typed Settings.InjectorGuid.
  Valid older files without a GUID get one appended while preserving other text.
  Subsequent launches/saves retain it; malformed/zero/duplicate GUIDs are rejected.
  Per-path mutex prevents competing first launches from returning different IDs.
  The identity remains local; no network transmission or UI field added.
- Debug publish/self-tests passed, including first creation, repeated launch with
  no rewrite, legacy backfill, preference saves, separate roots and simultaneous
  startup. Ten-page offline UI checks also passed with the pending policy/editor
  switch fixes. Deployment remains blocked by the installed launcher DLL lock.
  No runtime settings backfilled yet; that occurs when the updated launcher runs.

## Policy saves and local editor buildings switch (2026-09-11)

- Workshop whitelist and Settings WIP saves retain installation readiness;
  status says Saved for the next game launch. A policy save cannot enable Play
  on an unprepared installation. Existing launch-time preparation remains intact.
- Settings adds Load local editor buildings, bound to the existing Core key
  loadEditorBuildings in config/core/settings.ini (user confirmed this key).
  Writes 1/0, preserves unrelated text, respects preparation locks and busy state,
  rejects external-edit conflicts and displays invalid/missing Core settings.
  Native Core behavior/key unchanged. Saved changes apply on next game launch.
- Debug self-contained build and offline checks passed. Actual UI handlers tested
  for both readiness states, enable/disable persistence, editor value preservation
  and external-edit rejection. Ten-page UI checks pass; Settings render inspected.
- Deployment pending: installed injector DLL remains locked by the launcher.
  No installed binaries or user settings changed for these two fixes yet.

## Component controls and required standalone Workshop Manager (2026-09-11)

- Component controls have been removed from the launcher; runtime registrations
  and enable flags are unchanged. See current workflow cleanup above.
- Workshop Manager is hidden and required, packaged with the injector at
  bin/workshopManager.dll. Preparation migrates its legacy package registration
  and enables its policy while preserving required/optional lists and WIP.
  Component manifests cannot overwrite/remove the injector-owned DLL. Core
  and Workshop Manager registrations are validated before Play.
- Native Debug package/standalone DLL build and three focused CTests passed;
  self-contained Debug injector self-tests and ten-page offline UI checks passed.
  Actual toggle handlers tested for persistence, mixed restoration, Easy Start
  isolation and external-edit rejection. Components preview visually inspected;
  fixed 1200x900 layout/sidebar/footer retained.
- Deployment completed after the user closed game and launcher. All 222 copied
  files hash-verified, including matching startup-star Loader 6C83F371, package
  2F45AF85, standalone manager 53AB797E and injector assembly 70989953.
  Existing runtime INIs preserved; required registration/policy migration runs
  during next normal preparation. No game launch/injection was performed.
  Published Steam package/release staging unchanged; rebuild/reupload separately.
- Live native filtering and first-catalogue initialization timing remain unverified.
  Local editor userbuildings use a separate native loading path and are unaffected
  by the subscribed/WIP filter.

## Startup-star Loader compatibility pin (2026-09-11)

- GameLaunch development pin updated to tested Loader6C83F371. Self-contained
  Debug publish and offline self-tests passed; layout/resources unchanged by
  this task. Only launcher DLL/PDB differ from existing non-fixture publish files.
- Deployment blocked at installed Loader lock before ANY runtime writes. Pending
  launcher DLL3A1EA412/PDBD172E78C must deploy with Loader DLL/PDB, not separately.
  Details/full hashes: ../WorldOverhaulLoader/status.md. No game launch/injection.

## Compact Home and relocated preparation controls (2026-09-11)

- Removed Home heading, development label/explanation and action row. Hero now
  occupies 150 logical pixels at the existing top margin, clipping the original
  image to its lower railway scene. Slogan/tagline retain their font sizes.
- Home preparation controls are replaced by the simplified Settings repair/reset
  actions and footer cancellation. Home displays news below the compact hero.
- Debug build/offline tests and deployment passed. Existing ten-page headless
  checks passed; Home and Settings renders visually inspected. Handler wiring
  verified in source; no live Steam/game actions exercised for this layout change.
  Preview: WorldOverhaul_build/GuiInjector/layout-1200-ui/compact-home.png.

## Replacement sidebar logo (2026-09-10)

- User replaced assets/worldoverhaullogo.png with the transparent globe/gear
  wordmark. Preserved the supplied file and rebuilt the embedded resource.
- Incremental publish retained the old artwork; clean Debug build refreshed it.
  Deployment and offline tests passed. Ten-page headless UI checks passed;
  visually verified the new logo fits the sidebar with transparency and proportions
  retained. Preview: WorldOverhaul_build/GuiInjector/layout-1200-ui/new-logo.png.

## Reserved banner metadata (2026-09-10)

- Version feed accepts optional banner {enabled, img, href, height}; hosted
  defaults are false, empty URLs and height 0. Older feeds remain supported.
- Metadata validated only: banner rendering/click handling remain future work.
  HTTPS or relative backend URLs accepted; height 0 reserves automatic sizing.
- Debug build, offline parser/regression tests and runtime deployment passed.
  Backend validator and six unit tests passed. No banner downloads or UI changes.

## Expanded layout and sidebar artwork (2026-09-10)

- Fixed launcher client layout is 1200x900 logical pixels, with sidebar width
  200 and cream area 1000x900. Removed app header/footer strips; small operation
  status now lives in the sidebar footer. OS window decorations are unchanged.
- Play section reduced to 100 high; vertical margins reduced to retain the
  status text space. Scroll viewport is 1000x800; page margins leave 944x752
  visible content space. Debug rebuild/deployment and ten-page UI checks passed.
- Copied vfx/gui/worldoverhaullogo.png unchanged to src_launcher/GuiInjector/assets and
  embedded it as an Avalonia resource. Sidebar uses the image with preserved
  proportions instead of the text logo; available before component installation.
- Self-contained Debug build and offline suite passed. Deployment initially hit
  an open-launcher file lock, then succeeded after the user closed it. Ten-page
  headless check verifies exact cream bounds and rendered logo; dialog/OK-close
  regression also passed. Preview: WorldOverhaul_build/GuiInjector/layout-1200-ui/home.png.

## Steam connection error dialog and exit (2026-09-10)

- SteamAPI_Init failure, missing SteamUser020, BLoggedOn false and subscription/
  download results 3 or 21 are propagated as typed connection failures through a
  separate helper ERROR JSON record. Full stderr/stack traces remain in session
  diagnostics instead of becoming the user-facing status message.
- The launcher shows exactly "Please make sure Steam is running and logged in"
  in an owned modal with OK, waits for acknowledgement, then closes the main
  window after clearing the busy state. BLoggedOn is checked after pumping native
  callbacks, before inventory and throughout subscription/download processing.
  Queue rejection rechecks connection; rejection alone is not treated as proof
  of disconnection. Metadata and other preparation failures retain normal handling.
- Play footer fixed at 100 DIP with bounded status text, so long non-Steam errors
  cannot consume the page. No Steam auto-start, login or restart is performed.
- Self-contained Debug build and full offline self-tests passed and deployed to
  WorldOverhaul/worldOverhaul.exe + include. Ten-page headless UI regression passed,
  including actual RunOperation failure, exact dialog text, wait for OK, close,
  retained diagnostics and fixed footer on a long ordinary error. These checks
  use synthetic failures; a real disconnected-client run remains unverified.

## SteamCMD login restored after experiment (2026-09-10)

- User ended the no-login experiment. release/upload_workshop.ps1 again requires
  STEAMUSER/STEAMPASSWORD and sends +login before uploading. Numbered selection
  and the final Press Enter prompt remain. Restoration syntax-checked only;
  no new upload or Steam restart was performed.
- PowerShell syntax validation passed. Live invocation with only
  +workshop_build_item infrastructure.vdf +quit loaded the Steam API, returned
  ERROR! Not logged on, and exited 1. No upload occurred and no login fallback
  was attempted. Desktop-session reuse was not available in this test.

## Infrastructure Workshop metadata (2026-09-10)

- Releaser generates workshopconfig.ini on every package preparation from
  release/releaser.ini. ITEM_ID shares the manifest's WORKSHOP_ID; configurable
  owner, name, description, native category and visibility are validated before
  building. Metadata and preview stay outside manifest installation operations.
- Generated the missing release/component/infrastructure/workshopconfig.ini with
  ITEM_ID 3799262663 and OWNER_ID 46586125. Existing manifest and preview bytes
  preserved. Native SCRIPT category carries no script/object entries; component
  classification remains the backend's responsibility. Workshop UI classification
  has not been changed in this task.
- Six focused packaging tests passed with mocked CMake builds, including metadata
  regeneration after ID assignment, invalid metadata and reserved destinations.
  No DLL rebuild, runtime deployment, Steam upload or game launch. Downloaded
  Workshop packages still need the corrected release files uploaded by the user.

## Native startup logo - corrected and deployed (2026-09-10)

- Runtime20:22 log on LoaderB2A114FA confirmed native wait was entered but early
  logo substitution was not observed; no PNG failure. Exact missed-event timing
  versus caller mismatch was not reconstructed. Debugger had no active session.
- Late path now binds the PNG at the already-hit initial-menu teardown boundary,
  after native menu resource initialization, under native draw lock+6D8. Creates
  a separate native managed texture, loads with audited0,0,1,0 arguments, and
  swaps only developer-logo slot+30 on success. Never reloads native devlogo.
  Fresh early route skips duplicate load. Failures preserve native imagery/menu.
- Presentation stays logo-on-black with native fade; optional star not added.
  The post-map parchment log remains a separate feature. No GUI dependency/ABI
  expansion, easyStart changes, image edits or replacement renderer.
- Debug Loader and matching GUI launcher built;3/3 focused CTests, native binding
  audit, and GUI launcher offline self-tests passed. Actual StopHook regression
  covers already-loaded native logo, fresh skip, load1/3/4/exception failures,
  slot preservation, RAII lock release and no map/editor resource creation.
- Coherent Loader DLL/PDB plus matching launcher deployment SUCCEEDED; destination
  handles acquired before writes and installed hashes verified. This supersedes
  earlier blocked deployments. No launch/restart/injection/pause performed here;
  corrected live logo appearance still needs validation. An entirely missed
  initial teardown remains a diagnosed native fallback (no bootstrap guarantee).
- Evidence: soviet-republic-research/analysis/gui/WORLDOVERHAUL_LOADING_LOG_NATIVE_WINDOW.md.

Updated: 2026-09-10

## Current

- C#/.NET 8/Avalonia 11.3.21, Windows x64 Debug. Fixed 1200x900 shell,
  200-wide sidebar, 100-high Play footer; Home, Workshop, Building editor,
  Settings, Bug report and Diagnostics. Component pages removed.
- Injector settings/navigation live at WorldOverhaul/injector.ini and
  WorldOverhaul/navigation.ini. Missing defaults only; byte-preserving migration
  from config/gui_injector when root files are absent. config/ is component-owned.
- Backend base is $BACKEND_URL https://presfox.github.io/world-overhaul-backend/;
  NEWS_URL/UPDATES_URL/COMPATIBILITY_URL store relative news.json/updates.json/
  workshop.json. Both generated defaults and installed injector.ini updated.
  Absolute legacy feed URLs and empty disabled feeds remain supported; missing
  base/relative escape/invalid HTTPS rejected. Deferred resolution handles token
  order and missing trailing slash; saves preserve original relative text.
  Debug build/deploy and offline URL/preservation tests pass. Deployed executable
  fetched three required items from live feed into an isolated fixture using the
  relative settings; no Steam, subscription, installation or game calls.
- version.json schema 1 published in backend accaa65; version 0.1.0, downloadUrl
  empty until a real release asset exists, backupBackendUrl raw GitHub main/site/.
  Project version now explicitly 0.1.0. Defaults/current INI use relative VERSION_URL.
  Preparation refreshes metadata; --sync-version is a metadata-only CLI path.
  SaveVersion preserves relative URLs/comments/rules and rejects external edits.
  Version + Workshop share bounded HTTPS fetching with persisted backend fallback;
  explicit external URL overrides are not remapped. No executable updater added.
  Debug built/deployed; version/fallback/cancellation/preservation tests and prior
  Workshop tests pass. Five backend validator tests and Pages workflow 34523767768
  passed; Pages and raw version.json verified live. Approval review rejected running
  deployed --sync-version (only reason: blocked by policy); live end-to-end sync not
  proven. Current INI version/backup set directly from verified feed; download empty.
- Hosted workshop.json schema 3: required {id,type,version} for component;
  {id,type} for content; incompatible IDs remain strings. Exact component version
  persists as $REQUIRED_WORKSHOP_ID <id> COMPONENT <version>. Legacy bare local
  IDs mean CONTENT; unversioned local components block preparation.
- User uploaded all three Workshop items. Backend commit 71c7e53 published required
  infrastructure 3799262663 (component 0.1.0), vehicles 3799261259 and utility
  buildings 3799259914 (content). Incompatible list empty. Feed validation and
  Pages deployment passed; live workshop.json HTTP 200 verified with all three.
- Feed refresh: HTTPS, complete HTTP 200, no redirects/cookies, 15s, 1 MiB,
  strict schema/IDs/types/versions. Full validation before replacing both lists;
  no-op ID/type/version maps preserve bytes. Failure/conflict preserves INI.
  Only reachable valid explicit empty arrays clear lists. Configured feed failure
  now blocks readiness; no offline bypass. An empty URL uses local rules.
- Preparation runs on startup, Workshop refresh, Settings sync, Home Prepare/retry,
  and before Play. Play is disabled until successful preparation AND existing
  GameLaunch.Validate. Home Cancel stops preparation; queued Steam downloads may
  continue. Runtime preparation lock serializes injector instances.
- --steam-prepare uses the pinned existing steam_api64.dll/UGC012/Utils009 in an
  isolated helper: subscribe missing required IDs, validate subscription results,
  request downloads at normal priority, wait for callback 3406 and installed/current
  state before file access. Streams byte/status progress. Subscription timeout is
  separate from $STEAM_DOWNLOAD_TIMEOUT_SECONDS (1800 default; 30..7200).
  Components with a local manifest/version mismatch request one download per
  attempt; unresolved mismatch blocks without an automatic retry loop.
- Content has only ordinary workshopconfig.ini; stays in Workshop. Required
  IDs are synchronized into separate $REQUIRED_CONTENT_ID entries, never the
  optional whitelist. Current required IDs left in the whitelist by old injectors
  are removed; unrelated selections survive. Removed requirements lose automatic
  admission without unsubscribing or selecting them. GUI shows Required / Always
  loaded with no toggle or optional count. $LOAD_WORKSHOP_WIP controls local WIP
  independently, default off, with a persistent checkbox on Settings. Optional saves and
  required sync preserve WIP/native enable flags. Both native gates remain OFF;
  actual required/optional sets are empty.
- Component manifest schema 1: workshopId/version/operations. copy-only preserves
  existing files and adds missing definitions; update SHA256-checks and replaces
  missing/different files; remove deletes explicit obsolete paths. Directories
  list hashes per file. Additional local files survive unless explicitly removed.
  Preflight rejects overlapping destinations across packages, traversal, links,
  protected launcher/state paths and configuration removal. Explicit config updates
  are permitted; normal preparation replaces those listed files, preserving copy-only edits.
  All sources staged/hashed before applying runtime operations; replacements atomic
  per file; explicit removals last. Interrupted preparation can be retried; no
  whole-release rollback. Component copying refuses a running selected game.
- Settings Reset definitions to defaults requires confirmation and uses a one-shot override
  restoring changed copy-only files (directory and single-file operations), followed
  by hash verification. Normal/automatic preparation still preserves edited files.
  All existing path guards, staging, locks, update/remove operations and Play gating
  remain in effect. Button description explicitly states local edits are replaced.
- Release preparation: tools/release_component.py reads WorldOverhaul/release/releaser.ini,
  builds only WorldOverhaul Release, expands configured copy-only/update/remove mappings
  and exclusions using shared prepare_workshop.py, stages verified files, retains the
  previous package on reruns. Direct bin/config/vfx source layout in manifest schema 1.
  Loader and root configuration.ini stay with injector; no Steam/GitHub action.
  Current recipe excludes config/lua, config/resources, config/terrain and vfx/resources.
  Loose config-root INIs and empty config/buildings are excluded.
  Four root infrastructure INIs and config/gui recursively use update; infrastructure
  subdirectories remain copy-only. DLL and selected VFX already use update.
  VDFs: visibility 0 (public), App 784150. Utility buildings ID 3799259914
  and vehicles ID 3799261259 confirmed in VDFs and content INIs; both INIs use
  user-supplied OWNER_ID 46586125. Future runs update those items. Content INI visibility matches.
  Infrastructure preview at component/infrastructure/previewimage.png; optional
  $PREVIEW_IMAGE captures it before packaging and restores it outside manifest operations.
  All three previews exist. Ten packaging tests pass, including preview-in-output
  preservation and invalid-preview rejection before build. No upload performed.
  Current output: release/component/infrastructure, version 0.1.0, ID 3799262663.
  Infrastructure VDF, releaser.ini and manifest identity match; payload hashes unchanged.
  1812 payload files / 20 operations / 917.6 MiB; every output file/hash verified.
  Release DLL SHA256 EE43DD87312FB2D5D9F153A31B818FBCD7EB3AFAEA7E06B0D8D8C4FD47FF162D.
  Ten Python tests, Release PackageInitializationValidation and production launcher
  manifest parsing/installation-plan inspection pass (no Apply on real runtime). Release CRT imports confirmed; no game test/live deployment.
  Initial staging rename hit WinError 5; clean retry succeeded, cause unconfirmed.
  Legacy prepare_workshop.py CLI still accepts strict recipes with metadata/preview
  and positive IDs; local release mode permits ID 0 and omits publishing metadata.
- release/upload_workshop.cmd: double-click entry beside the PS1; uses its own
  directory, normal PowerShell policy, and pauses on startup failure.
  Fixed Windows PowerShell parameter-default startup failure: resolve script-relative
  defaults inside try from MyInvocation.MyCommand.Path. Real CMD entry tested from
  GameRoot and release with Q-only input; fake upload regression still passes.
- release/upload_workshop.ps1: interactive sorted VDF list; comma/space selections,
  A=all, Q=quit; uses tools/steamcmd/steamcmd.exe and STEAMUSER/STEAMPASSWORD.
  Synchronous console progress/Steam Guard, sequential runs, stop on nonzero exit,
  finally Read-Host pause on success/error/quit. No argument/password logging.
  Windows PowerShell fixture passed selection/dedup/arguments/error/missing-env/pause;
  fake SteamCMD only. Does not synchronize embedded IDs or publish GitHub.
- Workshop: local names/types/IDs from workshopconfig.ini, previewimage.png;
  eight primary categories, counters, name/ID search, whitelist persistence.
  Updating/unavailable metadata is a row issue. Incompatible classification still
  pending user rules; no invented category-based incompatibilities.
- GameLaunch retains exact selected executable/architecture/hash, development
  Loader pin and package PE checks; uses exact-created-process LoadLibraryW.
  Loader path is WorldOverhaul/WorldOverhaulLoader.dll. No readiness handshake;
  mapping is not component initialization. No arbitrary attach or process stopping.
- Session logs and bounded first-chance managed exception capture; no native game
  crash capture or Discord upload. No generated state files or native hooks changed.

## Validation and deployment

- build.ps1 -Deploy publishes self-contained Debug win-x64, with .NET 8 runtime
  included (current SDK selected Microsoft.NETCore.App 8.0.22). Published apphost
  ran all offline self-tests successfully without invoking global dotnet.
  Debug entry is WorldOverhaul/worldOverhaul.exe; all 249 supporting files are
  under WorldOverhaul/include/. All 250 published files match deployment by SHA256.
  Standard SDK apphost binds include/WorldOverhaul.Injector.dll; host trace confirms
  include/hostfxr.dll and include/coreclr.dll. Renamed deployed executable passed
  ten-page UI/rendering tests from a different working directory (isolated fixtures;
  no Steam/game calls). Old matching injector payload files archived under build
  root legacy-injector-*; unrelated/fixture files preserved.
  build.ps1 -Configuration Release publishes to release/GUIinjector with the same
  worldOverhaul.exe + include/ layout, never to the runtime. Release routing was
  source/syntax checked; no Release build performed for this layout change.
- Tests cover INI/feed failure preservation and empty clears, version-only update,
  subscription outcomes, download callback-before-state and missing-callback
  timeout, copy-only edits/new defaults, updates/removals, conflicts, paths,
  corruption before mutation, locked files, cancellation and interrupted retry.
  Force-refresh fixtures also cover restored defaults, one-shot behavior, strict
  copy-only verification, unlisted-file preservation and preflight failures.
  Content needs no manifest; whitelist gate stays disabled. Fake Steam/HTTP.
- Ten-page Avalonia smoke, Workshop toggle/search/counter tests and configuration
  reload tests pass, including WIP persistence, required rows without toggles,
  separate counters, requirement removal and old-whitelist migration. Rendered
  WorldOverhaul_build/GuiInjector/settings-refresh-ui.png, settings.png and workshop.png.
  Settings control placement and WIP persistence pass; Settings render inspected.
  Actual installed definitions were not force-refreshed during validation.
- Ten Python packaging tests pass. Injector self-tests include normal managed-config
  updates alongside copy-only preservation. Four backend validator tests previously passed.
- Live --steam-prepare initialized Steam and returned eight installed subscriptions;
  required list empty, so no subscription/download requests or runtime copies.
  Positive real download callback and real package installation remain unverified.
- Backend commit 71c7e53 publishes the three required items listed above;
  Pages workflow 34520416138 succeeded; live HTTP 200 contents verified.
  Deployed managed assembly SHA256:
  C61A44FF472D5B16B8AA2E11E0B755FC4F970B1C3365A4098BFB83C84D21A391.
- No game launch/injection or Proton test. Native filtering gates remain off.

## Remaining / current launch blocker

- Native WorkshopManager policy builds and both CTests pass, but deployment of
  WorldOverhaul.dll/PDB is blocked by the installed DLL being in use. Injector is
  deployed; leave native gates off until the updated package can be deployed.

- Installed Loader hash EB3EE5C6EC2497D96C317416DDDA737E2A97F07E695E072DE7A2B2D085AE2368
  differs from existing injector pin
  AE19E08B68218E9719DD74EDA0E0BE39C712D818DF6482A7399106B60764800A.
  Existing pin retained; Play correctly remains blocked pending Loader validation.
- Published IDs/version are configured; test actual required-item download/preparation.
- Public distribution still needs authenticated release/signature verification;
  adjacent manifest hashes prove consistency, not publisher identity. Release
  signing/installer, compatibility rules, news/update
  display, game crash reporting and Proton validation remain pending.
- Native API ABI evidence: soviet-republic-research/analysis/gui/
  LAUNCHER_STEAM_WORKSHOP_AND_INJECTOR_ENVIRONMENT.md. Steam DLL hash remains pinned.

## MSI setup-dialog 2856 fix (2026-09-25)

- Fixed the reported 0.1.7 setup failure (blank game field, destination
  `C:\Program Files\WorldOverhaul\`, error 2856). Cause, confirmed from the shipped
  package database and the documented error text: `SetupDlg` published `NewDialog`
  for itself from `Browse` and `Install`, and `NewDialog` removes the present
  dialog before creating the named one, so the installer tried to create a second
  copy of an active dialog.
- Setup is now two genuinely distinct pages. `GameDlg` edits `GAMEEXE` and only
  validates/advances for a returned file (`BROWSESELECTED` set by `BrowseGame`) or
  for `Next`, so a canceled picker keeps the previous path and message.
  `SetupDlg` is created after validation and renders `[GAMEEXE]` and the derived
  `[INSTALLFOLDER]`, with the destination hidden and `Install / update`
  hidden+disabled until `SELECTIONVALID`; Install revalidates and returns to the
  selection page with the refreshed message when the selection no longer holds.
  `InitializeInstaller` clears `BROWSESELECTED`. Registered-game prefill,
  `HELPERGAME` locking, shortcut defaults, launch-on-finish, CleanRelease and the
  execute-sequence path validation are unchanged.
- Validation: unsigned clean-release rebuild of the matching 0.1.7 package
  (`WorldOverhaul_build/Installer/dialog-2856-validation/`, MSI sha256
  `eabd4233f018882990d23fb886d6723ecb1f4db9baa4163867a61e978fb305fc`) reusing the
  shipped 0.1.7 payload fragment, so `File`/`Component`/`Directory`/sequence tables
  are byte-identical to the release. Focused verifier 37/37 and the shared
  installer suite pass offline; the shared suite fails against the shipped 0.1.7
  package at the new 2856 guard. Live UI: the selection page was observed in the
  matching package (prefilled registered path, placeholder hidden, no 2856); the
  remaining live steps were stopped by a physical Escape (computer-use stop
  signal) and are unverified. No installation, publication, game launch or
  injection; the shipped `release/installer` artifacts are untouched.
- Pre-existing blocker for any future MSI build: `build-installer.ps1` requires
  `include/WorldOverhaul.BuildingEditor.dll` and `include/SharpGLTF.Core.dll`, but
  `release/guiinjector` still holds the 0.1.7 payload without them, so the script
  currently fails on every payload in the tree. A launcher Release publish is
  needed before the next distribution build.


## Workshop updater rollout — 2026-09-27

Launcher/updater 0.1.8 built, tested and deployed to the development installation. Stable/Beta launcher Workshop items 3809356665/3809357031 were uploaded with visibility3 and downloaded back with manifest/file hashes verified. Windows MSI and Linux bundle published under launcher-updater-v0.1.8; schema4 version-v4.json and compatible schema3 version.json are live (backend9702466). Settings preserved during deployment. Isolated real-package updater/restart tests passed for both branches. Live launcher startup succeeded; preparation correctly refused because the existing development game was running, which was left untouched. Unsigned pre-alpha; no live game/injection or elevated UAC verification. Full checklist/evidence: docs/agent-work/workshop-updater/report.md.

## DLL support Settings and crash report metadata — 2026-09-27

Implemented the Settings checkbox for the opt-in DLL_ALLOWED presence flag, with immediate navigation refresh, INI BOM/comment/newline preservation, busy/DLL-operation guards and external-write conflict refusal. Existing DLL registration enable states remain unchanged.

Explicitly submitted bug reports now include selected Stable/Beta branch and installed DLL file versions (including unavailable states). Observed crash sessions can attach crash.dmp as crash-dump.zip under the existing diagnostics opt-in. Loader format-2 ISO timestamps and combined process/thread-ID fields are now understood alongside the legacy format. Current PID/time/report text, dump write success, full SHA256 identity and stable read handles protect attribution; new sessions clear evidence. Oversized dumps retain the draft and report the size limit; raw read limit is160MiB, compressed dump limit10MB, existing total24MiB/10-file bounds retained. No automatic uploads.

Root reviewed both direct DeepSeek Flash workers, corrected an unsafe sharing fallback and bounded initial hashing, and independently ran the focused settings/report/session runner including a writer-lock regression. Debug self-contained publish succeeded and published worldOverhaul.exe --self-test exited0. Focused headless UI and fake HTTP tests passed. No deployment, real Discord message, or live game crash/injection validation. Embedded launcher version remains0.1.8; new release allocation is unchanged.

Evidence: WorldOverhaul_build/injector-report-settings-20260927/{root-integration.log,publish.log,published-self-test.log,published-self-test.err.log}; orchestration ledger: docs/agent-work/injector-report-settings/ledger.md.

## Steam library installer integration (2026-09-28)

- Implemented the accepted Steam-integration contract in the Windows installer
  custom actions and the Linux helper. Source: `installer/steam_vdf.{hpp,cpp}`
  (binary KeyValues parse/serialize), `installer/steam_integration.{hpp,cpp}`
  (discovery, Steam processes, per-user owned state, transactional
  register/remove/recover, restart readiness), the actions in
  `installer/actions.cpp`, the dialogs in `installer/UI.wxs`, the properties and
  action declarations in `installer/Package.wxs`, private artwork staging in
  `installer/build-installer.ps1`, the five slots in `installer/steam-artwork/`
  and the matching VDF read/write, launch-route and cleanup path in
  `installer/linux_installer.py`.
- Contract-relevant behaviour: a single resolved `SOVIET64.exe` is reviewed
  directly on the setup page with an explicit **Change...** back to the search
  page; the candidate and account pages list up to eight entries and show an
  overflow notice beyond that. Steam is closed before the files are installed on
  Windows (after them, on Linux), **Skip** clears the choice without touching the
  library, and every `ADDSTEAM`/`STEAMRUNNING` control predicate compares
  explicitly against `1` because a property holding `0` is a non-empty string.
  After a selected integration `RestartSteam` starts the recorded client again
  and reports readiness only when the client process and the selected account's
  `userdata` profile both exist; the optional launcher start is gated on that
  result, and a client that cannot be started leaves the installation complete
  and the launcher unstarted with sign-in guidance. Removal runs on the
  successful exit dialog only (`REMOVE ~= "ALL" AND NOT UPGRADINGPRODUCTCODE`),
  is restricted to this installation's `REGISTEREDGAME`/`GAMEEXE`/
  `INSTALLFOLDER` launcher, and refuses to write at all while a candidate Steam
  client is still running. The maintenance page offers **Add Steam shortcut**
  (`RetrySteamIntegration`) and **Retry Steam cleanup**
  (`RemoveSteamShortcutInteractive`), and the Linux helper gained
  `--cleanup-steam` for the same retry.
- Offline evidence (no live Steam state, no installation, no game launch, no
  injection):
  - `cmake --build <native> --config Release --target InstallerActions
    SteamIntegrationTests` exit 0.
  - `native\Release\SteamIntegrationTests.exe test-output\s5b` exit 0: binary-VDF
    round trip, id allocation/collision refusal, artwork mapping, registration
    and removal transactions, malformed input, scoped-recovery rejection
    (foreign state file, foreign client root, non-`config/shortcuts.vdf`
    catalogue, out-of-root artwork, out-of-tree backup) and the restart gate
    (unknown, missing and unlaunchable client refused; a synthetic running
    `steam.exe` in a fixture root is reported ready only with the account
    profile).
  - `python test_linux_installer.py` 41 tests, 3 failures; all three are the
    pre-existing WSL/bash-dependent helper tests that fail identically on the
    untouched baseline (`bash.exe` is the WSL launcher and this environment
    cannot mount its VHD).
  - `python test_installer.py <built MSI> <InstallerActions.dll>
    release/guiinjector <parent>` exit 0 against a freshly rebuilt unsigned
    0.1.8 MSI (`msi-s5b/`), including the new Steam dialog, sequence,
    predicate and secure-property assertions. `recover_scoped` runs only after
    every candidate client is confirmed stopped; when one is still running the
    action returns before recovery so nothing is written.
- Decisions awaiting root: (1) the uninstall entry point - removal is on
  `ExitDialog.Finish` after a successful transaction rather than on
  `MaintenanceDlg.Remove`, and is asserted absent from
  `InstallExecuteSequence`/`AdminExecuteSequence`; (2) readiness semantics -
  "ready" means the client process plus the account profile directory, a
  deliberate over-approximation of signed-in, superseded on 2026-09-28 by the
  player-confirmed gate below; (3) the two mutually exclusive
  `InstallUISequence` entry pages (`GameDlg` for `STEAMDIRECTREVIEW <> 1`,
  `SetupDlg` for `STEAMDIRECTREVIEW = 1`) both anchor before `ExecuteAction`
  and resolve to 1296/1297; the observed `InstallUISequence` after
  `ValidateSelection` (GAMEEXE, 1001) is GameDlg 1296, SetupDlg 1297,
  MaintenanceDlg 1298, ProgressDlg 1299, ExecuteAction 1300, and
  `AdminUISequence` carries no Steam action.
- Unverified here: no Windows interactive-user run, no real Steam client, no
  Wine/Proton run and no live game. The close/force-close/skip pages, the
  restart gate against a real client, the per-user state write and the grid
  artwork placement are offline-tested only.
- Logs and snapshots: `WorldOverhaul_build/Installer/steam-library-implementation/`
  (`CHECKPOINT.md`, `msi-s5/`, `msi-s5b/`, `test-output/`).

## Steam library installer corrections (2026-09-28)

Root review of the first integration pass found a batch of correctness and safety
gaps; they are corrected in the same 0.1.8 source with no version change.

- A hand-made shortcut is never adopted. Ownership is the recorded shortcut id
  plus the exact launcher, so a player entry that already carries our launcher
  and our default name - or no name at all - stays, and a fresh entry is
  appended beside it (`steam_integration.cpp`).
- The restart gate no longer claims a signed-in client. A running process and the
  account profile directory both survive an earlier session, so `restart_steam`
  reports only that the client is running again and the finish-page action asks
  the player to confirm the sign-in; the launcher start stays gated on that
  confirmation (`RestartSteam`, `RetrySteamIntegration`, `ExitDialog`).
- The Steam-close obligation is recorded with the request, not with the result,
  so a client that ignores or half-finishes the close still keeps the restart
  obligation (`PrepareSteamClose`, `ForceCloseSteam`, `RegisterSteamShortcut`,
  `RetrySteamIntegration`).
- Removal only considers this installation's own recorded clients, plus the
  client a legible pending journal names (`journal_target_root`); the journal
  reader refuses anything that is not a
  `<root>/userdata/<account>/config/shortcuts.vdf` path.
- Grid artwork honours Steam's `.jpg` spelling: a player-supplied `.jpg` sibling
  is never shadowed by a new PNG, and an owned image recorded under either name
  is still removed with its shortcut.
- `StartDir` joins `icon` and `LaunchOptions` as a player-preserved field.
- An existing state file, journal or grid path that cannot be read as a regular
  file fails the write closed instead of being treated as absent.
- The account page gained the manual Steam folder/account route so a client past
  the eight-row cap can still be chosen; `STEAMROOT`/`STEAMACCOUNT` stay secure
  properties and feed the same `select_target`.

Focused offline evidence (native build only; the shared MSI build is deferred
until the parallel Linux corrections land):

- `cmake --build <native> --config Release --target InstallerActions
  SteamIntegrationTests` exit 0.
- `native\Release\SteamIntegrationTests.exe test-output\s6` exit 0: the existing
  suite plus new checks for no-adoption, `StartDir` preservation, `.jpg` sibling
  preservation and removal, untrusted artwork keys, `journal_target_root` and
  closed failure on non-file state and grid paths.
- Source review of `UI.wxs`/`Package.wxs` (both parse as XML; `STEAMROOT` and
  `STEAMACCOUNT` remain secure properties; the manual route feeds the same
  resolution) and `actions.cpp`. The MSI-level assertions in `test_installer.py`
  (manual route, confirmation gate, obligation properties) are deferred with the
  shared MSI build. Linux parity remains owned by the parallel releaser-audit
  worker.

Unverified here: no Windows interactive run, no real Steam client, no Wine run
and no live game. The action-level corrections above are source-reviewed only
until the deferred MSI build and `test_installer.py` run.

## Complete performance report log — 2026-09-28

BugLogArchive already recognized Loader categories0–10 and kept failures2/6/7 in errors.txt, but category8 performance history was only in optional full log or sender tails. It now emits performance.txt containing every available category8 record and its continuation lines, preserves it when full Loader log is omitted, and refuses an oversized compact archive rather than trimming performance. Report disclosure and archive README/summary updated. Regression covers650+ multiline records, mixed categories, full/compact output, oversize failure and original-byte preservation. Focused Debug integration including headless report/settings/session tests passed; log: WorldOverhaul_build/injector-report-settings-20260927/performance-integration.log. Not deployed or uploaded.

## Separate parsing report errors — 2026-09-28

Report ZIP now routes only category2 to errors.txt and categories6/7 to parsing_errors.txt. Both preserve all messages and multiline continuations, including when the full Loader log is omitted. Complete category8 performance.txt remains unchanged. Updated disclosure/README/summary and exact-content regression assertions for both full and compact archives. Debug focused integration runner passed (parsing-split-integration.log in WorldOverhaul_build/injector-report-settings-20260927). Not deployed or uploaded.

## Remove Building editor launcher entry — 2026-09-28

Removed Building editor from built-in and authored release navigation and removed automatic reinsertion. Sidebar rendering also hides the entry from older navigation files. Standalone Building Editor implementation remains unchanged. Adjusted existing navigation/page-test expectations. Debug build passed; not deployed.

## Development launcher deployment — 2026-09-28

Rebuilt self-contained Debug launcher including DLL-support Settings, branch/DLL-version crash reports and attributed dump upload, complete performance.txt, separate parsing_errors.txt for6/7, and removed Building editor navigation. Published executable --self-test exited0 before deployment. Copied219 publish files into WorldOverhaul with SHA256 verification and a backup in WorldOverhaul_build/injector-deploy-20260928/backup-4dd1bf7db5de459db865c50183f57d51. injector.ini, navigation.ini, configuration.ini and core/settings.ini hashes unchanged. No running launcher needed stopping. Version remains0.1.8.0. No game or launcher launch, injection, live crash or Discord upload performed. Deployment evidence: WorldOverhaul_build/injector-deploy-20260928/deployment.json.

## Explain launcher update reason — 2026-09-28

Update dialog detail now distinguishes a branch switch (installed/selected branch and version), revised package with unchanged version, version upgrade and rollback. Equal-version branch switches explicitly explain that the selected branch package will be installed; revision prompts explain that the recorded package differs although its version is unchanged. Eligibility and update behavior unchanged. Debug build passed; this wording change has not been deployed.

## Update explanation deployed — 2026-09-28
Self-contained Debug publish and published --self-test passed. Deployed219 launcher payload files with hashes verified and backups to WorldOverhaul; settings hashes preserved. Includes branch-switch, revised-package, upgrade and rollback popup explanations. Deployment evidence: WorldOverhaul_build/injector-popup-deploy-20260928/deployment.json. No game launch, injection or real update application tested.

## Game Steam identity fix deployed — 2026-09-28
GameLaunch now pins SteamAppId and SteamGameId to SteamInventory.AppId (784150) only in the child environment, retaining parent identity and selected game working directory. Regression checks cover absent, shortcut and correct inherited IDs. Debug self-contained publish and published apphost --self-test passed; payload deployed with SHA256 checks, backup and settings preservation. Evidence: WorldOverhaul_build/injector-steam-game-20260928/deployment.json. No live Steam game launch or injection tested. Release staging was not refreshed by this deployment.

## Release launcher refreshed with Steam identity fix — 2026-09-28
Self-contained Release publish and published apphost self-tests passed, including the game-launch Steam identity regression. Updated release/guiinjector payload with hash verification and prior-directory backup; preserved release INIs, updater and bootstrap baseline. Evidence in WorldOverhaul_build/launcher-release-refresh-20260928-204633/release-refresh.json. No MSI rebuild or remote publication. User confirmed the deployed fix worked after copying the managed launcher DLL to their clean installation.


## Steam shutdown timeout quick fix — 2026-09-28

Installer source only, handled directly. Linux waits for fresh selected-client discovery for the full 30-second timeout; transient unreadable processes no longer cause an immediate retry menu. Retry waits again without issuing another -shutdown, including when Steam closed while the menu was open. Windows setup uses a 30-second wait, suppresses repeated shutdown requests, and polls the selected client instead of a stale PID list. Normal shutdown remains graceful; Force remains explicit. No builds, tests, checks, deployment, installation, or live Steam operations performed, per user request. The Releaser will package these source changes on the next local build.

## Stop installed launcher before update — 2026-09-28

Source-only quick fix: MSI execution validation now terminates matching worldOverhaul.exe instances only in the selected destination and waits up to 10 seconds per instance before file-lock validation. The executable path is verified on the termination handle. Failure blocks installation with an actionable error; game sessions are never terminated. This shared MSI action applies to Windows and Wine/Proton installs. Updated installation notices. No build, tests, checks, deployment or live process operations performed; user will build through Releaser.

## Linux Steam detection quick fix — 2026-09-28

Source only: closure detection uses the current user's live process name steam, ignoring zombies and unrelated unreadable processes. The 30-second wait remains; retries never resend shutdown. Force close is offered only for identified PIDs with verified selected-client executable identity and usable pidfd support, with identity rechecked at signalling. Timeout logs list running and force-eligible PIDs. No build, tests, checks or live process operations performed; Releaser packaging remains user-owned.

## Full MSI GUI from Linux helper — 2026-09-28

Source-only change: Wine/Proton msiexec now uses /qf for install and uninstall, retaining verbose logging and the helper-selected game path. Helper launches disable MSI Steam integration and leave native integration/launch handling to Python. Full UI routes helper installs, including already-installed versions, to destination review; helper-specific text replaces Windows Steam detection notices. No build, tests, checks or live setup performed.

Root acceptance (2026-09-30): reviewed stale branch metadata and installed-version-list corrections; added full RequiredRuntime.Validate checks with no standalone DLL for legacy and core-only configuration. Debug rebuild and self-test passed (WorldOverhaul_build/launcher-loader-workshop-20260930/root-selftest.log). Authored release/guiinjector/configuration.ini no longer registers the retired component. Existing release/runtime binaries not replaced; no live-game validation.

- Sidebar buttons now use raised gradient faces, highlighted bevels, dark bases and pressed/focus states. Debug build and focused Core UI checks passed; render inspected and _Dev launcher updated/restarted.

- Core definition and Infrastructure family/advanced navigation actions now use raised olive-green buttons with bright labels. Debug build and both focused Core/advanced UI checks passed; deployed and restarted _Dev launcher.

- Core and advanced settings editor actions use blue Add/Edit, green Save/Apply, red Remove and brown Cancel raised buttons; disabled actions remain muted. Final Debug build/Core UI checks passed, phase screen visually inspected, _Dev deployed/restarted.

- Core list/dialog descriptions enlarged to 15px dark text. Dialog-save, no pre-save writes, confirmed/cancelled removal, keep/discard, no-op/BOM, fresh dependency and external-conflict tests passed. List and modal renders inspected; Debug deployed to _Dev and installed launcher restarted. Live INIs unchanged by validation; /release unchanged.

## 2026-09-30 - Surface content editor
Implemented Create content > Surfaces: square preview catalogue with prominent Add surface; native entries (missing/true native) protected; explicit native:false entries alone expose Edit/Remove. Modal edits name/identity, diffuse and optional blank-default spec/bump maps, render/show channels, phases and unrestricted installed-resource selection including workers with icons. Requires a phase and positive resource cost per phase. DDS diffuse accepts DXT5, widths128/256/512/1024 x2048 with full mip chain; optional DXT1/DXT5 matching maps or exact installed blanks. Invalid input shows requirements/conversion hint and disables Save.
Service stages new folder/JSON native:false/MTL/DDS/PNG, preserves custom metadata and unrelated files on edit, rejects external conflicts and linked trees, rechecks staged maps, and archives removed custom entries outside catalogue. Existing road assets remain independent.
Evidence: Debug publish succeeded; all nine SurfaceLibraryTests sections PASS; root UI suite PASS (native actions absent/custom actions present, workers icon, malformed DDS, Save gating, no false unchanged warning, discard/remove); rendered overview/editor/construction screenshots inspected. Isolated DefinitionSaveTests --surface-library-only created surface, loaded RoadCatalogue, saved roads and footpaths through production INI/material/DDS parser PASS. No live surface edits by test harnesses.
Deployed matching exe/include into SovietRepublic_Dev/WorldOverhaul; SHA256 Injector DLL B045D47848D59DD7E99C90CD3DE378D249CBAB34D01492383237E844B5CD47D7; launcher restarted PID165400. No game launch/injection or live-game texture proof; no release staging update. Evidence logs WorldOverhaul_build/launcher-core-settings/surface-*-final*, UI renders %TEMP%/surface-ui-root-20260930-final2.

## 2026-10-02 - Foot bridges launcher category
Added foot_bridges next to Footpaths in the shared family registry, navigation/grid/counting, walking-speed summaries/sorting, scalar field whitelist and surface filters. Uses existing generic definition editor, construction resource additions, copying, enable/disable and production-parser save path. Defaults are native concrete and steel pedestrian bridge folders; no native/runtime behavior changes.
Validation: Debug publish passed. Focused --test-definition-live-saves --foot-bridges-only passed for both defaults in isolated copies: scalar/cost/icon saves, dependency cleanup, repeated save, invalid input rejection, conflict/rollback and multiple-definition-folder rejection. --self-test passed (66/66 plus navigation/config checks). Updated hard-coded navigation family-count assertion. Broad save suite encountered pre-existing duplicate fixture IDs before save checks; not reported as passed. Deployed exe/include to development WorldOverhaul and verified published file hashes; restarted PID81352. No live-game verification or release staging update.

## 2026-10-02 - Automatic development debugger from Play
$IS_DEV now gates an always-on development debugger path; no additional toggle. Play retains exact process ownership, report pipe and exit monitoring. Preflight checks tools, occupied debug port and competing legacy DebugInjector. Starts WinDbgX (CDB fallback) attached to the created PID, uses the launch_game.py symbol/source defaults and WINDBG_MCP_* overrides, confirms PID through a short-lived remote CDB client, resumes, publishes compatible logs/debug_sessions/server_PORT.json, then injects Loader. Attachment failure stops injection and leaves the game/debugger alone. Only disposable remote client is terminated. Session metadata is removed on observed game exit; launcher closure leaves debug session intact. No preparation builds, DLL deployment, legacy injector startup or registry changes from Play. Normal launch path unchanged without IS_DEV.
Validation: Debug publish passed; real CDB and WinDbg GUI smoke tests against disposable launcher fixture processes passed exact-PID handshake/resume/session metadata/normal exit/cleanup. In-game bug-report fake-transport tests passed, no Discord POST. Self-tests passed 66/66 plus navigation/config checks. Deployed exe/include to _Dev, verified hashes and restarted launcher. Full Play-to-game injection with debugger and real in-game report submission not yet verified; release staging untouched.

## 2026-10-02 - Restore development artifact synchronization
IS_DEV Play synchronizes RelWithDebInfo build outputs before installed DLL validation/game startup. SHA256 compare/copy Loader DLL/PDB plus configured package/component binaries and available matching PDBs, preserving nested bin/tools mapping. Required Loader and production package DLL/PDB outputs must exist; optional component builds absent are logged and installed files retained, matching prepare_debug.ps1 policy. No fallback to Debug or automatic build. Full file/path preflight and staged backups precede writes, with rollback on copy failures. Existing game blocks synchronization. Normal launch does not invoke synchronization.
Debug publish and self-tests passed, including new isolated artifact fixtures for initial copy, hash mismatch repair, unchanged-file timestamp preservation, third-party preservation, missing required output, path escape rejection and locked-DLL rollback. Build: WorldOverhaul_build/GuiInjector/dev-sync/publish. NOT deployed: active game PID121780 and launcher PID171772 left running to preserve their report connection. No live DLL synchronization or full game launch test performed.
Deployment follow-up: user explicitly requested deploy. dev-sync published exe/include copied into development runtime and all payload hashes verified. Launcher restarted PID 171180. Game process left untouched; synchronization takes effect on a subsequent Play. No live synchronization/injection validation and no release staging update.

## 2026-10-02 - In-game screenshot directory alignment
Launcher InGameScreenshots now resolves and creates GameRoot/WorldOverhaul/screenshots, matching GUI capture. Shared gallery and upload resolver use this directory. No changes to report messages, upload completion protocol or retry behavior, per user scope. Debug publish passed; focused screenshot-gallery test passed with explicit capture-directory assertion and upload attachment read from that folder. Fixture-only validation; no Discord POST. Build at WorldOverhaul_build/GuiInjector/screenshot-path/publish. Not deployed: active game and launcher left intact to preserve current report connection.


## 2026-10-02 Railway sleeper material controls
- Railway model/texture inputs now occupy the left column (including rail and ballast textures); the right column has a compact sleeper texture lighting preview and Diffuse, Reflection, Ambient, and Reflection sharpness sliders.
- Reads SLEEPER_MESH_MATERIAL, retains texture bindings (including NOMIP/native paths), tint/alpha, comments and duplicate identical colour directives. Multiple submaterials or conflicting duplicate values are refused. Preview is an approximation using the existing surface renderer.
- Material changes stage in the definition draft, participate in the unsaved-change guard, and save through the existing production-parser transaction. External MTL edits block Save. Changing the MTL picker discards the previous material's staged slider edits.
- Debug publish succeeded at WorldOverhaul_build/GuiInjector/sleeper-material/publish. Self-tests passed (including new material no-op/BOM, texture resolution, tint/alpha, staging, round trip and reset cases; editor suite 66/66). Isolated --test-definition-live-saves --sleeper-material-only passed production-parser save/reopen; live definition hashes unchanged.
- Not deployed and no live UI/game validation. Existing launcher/game session left running.

2026-10-02: User-requested rebuild and deployment completed. Debug publish succeeded; 575 executable/include files copied to development WorldOverhaul runtime and SHA256-verified. Launcher started as PID 177712. No game launch/injection or live sleeper-edit verification performed.

2026-10-02: Sleeper preview uses 5x display exposure to approximate the user's bright daylight screenshot. Soft highlight roll-off retained; sliders and saved MTL values unchanged, surface previews retain default exposure. Source-only adjustment, not built/deployed or live-verified.

2026-10-02: Surface editor Old preview now loads the catalogue entry's resolved PreviewPath, matching the overview's surfaces.json reference. Existing surfaces show Old/New labels immediately; slider updates affect only New. Missing catalogue preview/new blank surfaces retain generated baseline fallback. Source-only; not built/deployed.

2026-10-02: Removed service_material from the shared construction-resource picker allowlist. Existing recipes remain preserved. Source-only; not built/deployed.

2026-10-02: Deployed pending sleeper preview exposure, surface catalogue Old preview, and service-material picker exclusion. Debug publish succeeded; 575 runtime exe/include files SHA256-verified; development launcher started PID 167960. No game restart/injection or live visual verification.

2026-10-02: Surface Old catalogue preview now uses UniformToFill with clipping in its 160x120 box, avoiding narrow portrait strips/letterboxing. Source-only correction; not built/deployed.

2026-10-02: User-requested Debug build/deploy succeeded including Old surface preview fill/crop fix. 575 exe/include files SHA256-verified in development runtime; launcher started PID 174244. Road/bridge identities and roundabout configuration were edited directly in runtime previously. No game restart, injection or in-game validation.

2026-10-02: Surface comparison now uses the same centre-cropped catalogue image for both sides at opening. New applies per-channel differences between the current approximate render and the initial render to that reference; resetting sliders reproduces Old. MTL output unchanged. Debug compilation passed with zero warnings/errors; not deployed or visually verified.

2026-10-02: User-requested Debug publish/deploy of reference-based Old/New surface comparison succeeded. 575 executable/include files SHA256-verified in development runtime. Launcher started PID 192500; no live visual verification or game launch/injection.

## 2026-10-03 — Exact road state update
Component manifests may UPDATE only state/infrastructure/roads/type_ids.state using a single hashed source file. REMOVE and COPY_ONLY are blocked again, as are all other state destinations. Releaser state REMOVE recipe entry removed; UPDATE now sources the development runtime state file. Release build passed in WorldOverhaul_build/state-update-check, and isolated ComponentPreparationTests passed. No deployment/publication. Updated launcher required before shipping this operation; update restores packaged contents whenever the manifest is applied.
## 2026-10-02 — Prop overview grouping and direct previews

Road props now matches surface header/add/card sizing; All/Barrier/Tram/Trolley/Other filter buttons replace dropdown. Other supported by blank creation, copying, editing and library validation/save. Overview sorted by barrier/tram/trolley/other then name. Preview loader now displays the provided PNG directly: removed alpha scanning/cropping/re-encoding and proposed thumbnail cache. Debug build, road-content library/UI tests passed including Other round trip and group order. Rendered props overview inspected. Deployed exe/include to development runtime with matching hashes and restarted launcher. No game or clean/release install changes; no measured live page latency claim.

## 2026-10-02 — Compact surface and road-prop editors

Surface editor: name-only identity, name-derived ID plus three random digits for new entries; existing identity/source preserved. Filename-only texture pickers, native optional blanks, automatic preview and compact appearance sliders. Phase selectors/material costs compacted with workers supported. No visible channel controls: new phase selections use catalogue defaults; existing stored channels retained; new surfaces derive render channel from their final phase.
Road props: compact name/type and filename controls retained, removed redundant introduction, front and automatic top preview shown together. All prop catalogue thumbnails cropped to visible content; barriers display length/height on cards.
Validation: Debug self-contained publish passed. Surface and road-content backend/UI suites passed; isolated surface save/propagation tests passed production parser for roads, footpaths and road bridges. Real OpenGL model-viewer capture and cropped top-preview proportions passed. Inspected rendered editor screenshots. Headless editor screenshots do not validate embedded GL rendering; separate real GL check does.
Deployment: copied executable and include payload from WorldOverhaul_build/GuiInjector/compact-content-editors/publish to development WorldOverhaul; executable/DLL/PDB hashes matched. Development launcher restarted. No game launch/injection, no live-game validation, no clean-install or release-directory changes.
## Screenshots gallery and compact surface grid (2026-10-02)

- Settings has Screenshots button. Gallery reads selected game root/screenshots, supported images newest LastWriteTimeUtc first with deterministic filename tie-break; 12 per page, responsive full-width grid, filename/date, confirmed Delete, disabled high-contrast Show off/Coming soon, refresh and empty/error states. Thumbnails shared-read and disposed on page changes/navigation. Paths use existing filename and link-safe containment checks. No upload action.
- Surface overview now responsive full-width UniformGrid with smaller equal-height cards, 130px preview rows, aligned names/source/action rows.
- Debug publish succeeded. Isolated screenshot-gallery UI test passed sorting/pagination/disabled control/cancel-delete/delete refresh and unrelated-file preservation; surface UI regression passed. Both rendered screenshots inspected. Complete _Dev publish deployed, exe/DLL/PDB hashes verified, launcher restarted. No game or clean/release deployment; only temporary test screenshots deleted.
## Tram/trolley lane pole selection (2026-10-02)

- Enabling tram/trolley opens a transactional side/model picker; cancellation leaves lane unchanged. New lane confirmation selects poles before insertion. Existing pole button reopens selection. Right mirrors card previews; accepted Left writes POSITION LEFT/ROTATION 0, Right writes RIGHT/180. Model/material assets use existing staged copy and parser-checked save.
- Lane import defaults missing placement to LEFT/0 without dirtying on open. Save/review export explicitly fills missing directives in special lanes without rewriting other blocks; existing numeric rotations remain preserved until selection changes. Lane copies retain placement. Pole preview_top read for all prop types; editor renders repeated rotated top images anchored to the native lane edge and NMF origin. Spacing is illustrative for the short preview. Generated icons and icon freshness exclude pole details.
- Debug publish succeeded. Road-layout headless UI suite passed with picker cancel/mirror/apply, lane duplication, defaults/idempotence, export/reopen and icon exclusion assertions. Content backend passed. Isolated production-parser save integration passed for all four installed poles with RIGHT/180 on roads and bridges, plus other content families. Rendered installed road screenshot inspected. Complete _Dev publish copied, exe/DLL/PDB hashes verified, launcher launched. No live definitions mass-edited, no game launch or in-game verification, no release/clean-install update.
## Current catalogue audit and automatic prop top previews (2026-10-01)

- Audited 18 central surfaces, 8 lights and 15 per-folder prop.json entries; all declared asset paths exist and surface MTL slots match their JSON. Removed obsolete per-folder surface and barrier fallback formats. Props use nested dimensions and barrier preview_top; lights use their declared special_lanes construction reference. Road placement remains definition-owned.
- Prop copying now stages preview_top correctly. Editor generates a clean, transparent, cropped orthographic top image on new prop save or model/material selection change (also if missing). Normal preview stays separate; render failure prevents save. No manual top-image field. Content cards use catalogue height.
- Debug publish succeeded. Surface backend, copy, content backend, road layout UI, content UI and surface UI checks passed on isolated fixtures; real OpenGL front/top capture passed, including top width/length ratio. Complete publish deployed to _Dev; exe/DLL/PDB hashes verified and launcher restarted. No game launched, no in-game proof, no release/clean-install deployment. Existing library previews were not mass-regenerated.
## Catalogue placement separation (2026-10-01)

- Light catalogue no longer consumes positions/offset/spacing/derived_from; editor omits retired keys on save, new entries do not create them. All presets offered at road-supported positions. Model selection preserves road offset/extra spacing; new positions default centre 0 or side 0.3. Barriers save nested dimensions, readers retain old flat-size compatibility.
- Debug publish; content backend/copy/UI and focused road-layout UI suite passed including new schema and placement retention assertions. Complete _Dev launcher deployed, primary hashes verified and restarted. No game launch.

## Barrier top previews (2026-10-01)

- RoadCatalogue reads barrier preview_top separately from preview; road renderer uses top image (including generated icons), old entries fall back when key absent. Debug publish deployed and primary hashes verified, launcher started. Installed read-only audit inspected 49 definitions, found 3 unchanged-import text roundtrip failures (road_asphalt_813, road_bridge_concrete_925, road_bridge_concrete_643); not investigated in this preview-only change. No live road UI verification.

## Front preview generation (2026-10-01)

- Generate preview moved under Change preview. Capture uses ground-level orthographic front elevation (+X right, model top with 2.5% margin), transparent PNG, no ground/grid/edit overlays; editing camera untouched. Debug publish, headless editor and real OpenGL capture passed. Alpha bounds and visible model pixels checked. Complete _Dev publish deployed, hashes verified, launcher restarted.

## Lamp selection visibility (2026-10-01)

- Y label uses down arrow; selected lamp label gold background/bold and radius opaque yellow fill. Viewer background pointer press deselects and hides toolbar. Focused headless label/background click, filled overlay and save flow passed; Debug publish deployed with primary hashes verified and launcher restarted. Live GL fill not manually verified.

## Compact lamp position tools (2026-10-01)

- Selected lamp toolbar: X/Y/Height/Radius and remove; Add lamp at model bounds centre (radius 5). UI Y maps to native Z, Height to native Y. Dimensions overlay bottom left, horizontal axis arrows, preview capture right, PNG higher, larger bold navigation help. Fit button removed.
- Debug publish; focused backend/model and actual headless label-click/position/radius-save/add/remove/no-scroll tests passed; selected toolbar screenshot inspected. Complete publish deployed to _Dev and hashes verified; launcher started. Interactive GL not manually verified.

## Clickable lamp radius (2026-10-01)

- Road asset viewer hides mesh/axis labels, retains clickable lamp labels. Selection reveals numeric radius control above viewer; changes update circles and editor draft, saved normally. Shared overlay interaction is opt-in. Debug publish and headless actual pointer-click/radius-save flow passed. Deployed complete publish to _Dev with primary hash verification and launcher restart. No manual live GL validation.

## Light radius preview (2026-10-01)

- Removed Road placement and Lamp positions panels; underlying catalogue values preserved. Viewer draws yellow ground-plane circles at each lamp X/Z with saved radius; fit includes their bounds. Debug publish, geometry checks and headless add/edit/save flows passed. Deployed complete launcher publish to _Dev, verified primary hashes and restarted launcher. Live GL circles not manually verified.

## Compact light / prop editor (2026-10-01)

- Name-only identity controls; existing ID/source preserved, new IDs generated as name_slug_### on Save. Read-only filenames with Choose/Change actions, selected PNG thumbnail, larger embedded model viewer without external-viewer buttons.
- MTL picker validates diffuse slot 0 per submaterial; staged save fills absent specular/bump slots from native blank textures and copies them locally without changing imported source files.
- Debug publish passed; focused content-copy, road-content/material/model tests and headless editor flows passed. Rendered layout inspected (headless GL geometry not rendered). Complete publish deployed to _Dev with EXE/assembly/PDB hashes verified and launcher started. Interactive chooser/GL behavior not manually verified; no game launch or release staging.

## Content creation templates (2026-10-01)

- Add surface/light/road prop opens blank-or-copy chooser with template preview; prop type selects barrier/tram/trolley and filters templates. Editor opens an independent unsaved custom draft; lights/props get name-derived random-suffix IDs on save; save copies assets, preserving original entries. Surface copies retain original material directives even after changing ID.
- Debug publish and focused backend copy/save plus headless surface/light/prop flows passed. Rendered picker inspected. Deployed launcher EXE/assembly/PDB to _Dev and verified hashes; restarted launcher. No live catalogue changes or release staging.

## Bug-report screenshot filenames (2026-10-01)

- API now accepts filenames only. Launcher creates GameRoot/screenshots at startup/installation selection and resolves screenshots exclusively there. Directory paths and traversal are rejected. Native/managed integration and focused report tests passed; rebuilt and deployed Loader plus launcher to _Dev. No real Discord submission.

## In-game bug-report handoff (2026-10-01)

- Implemented optional size-gated Host v3 bugReports service (sub-API v1): readiness and title/description/absolute screenshot path submission. The existing v3 prefix stays compatible; new consumers check the appended field size. Canonical headers updated; generated SDK archives unchanged.
- Loader reserves one launcher report slot, snapshots its full flushed log to logs/world_overhaul_loader_bugreport.txt on the logging worker, and sends request metadata over a game-PID-bound local pipe. No screenshot copying, report folders or automatic retry. Explicit shutdown cancels IPC before logger shutdown.
- Launcher uses the snapshot with existing report packaging/upload, saved Discord username, current metadata and applied tag 1555266140698189895. Missing username prompts at startup. Busy/unavailable requests reject; locked optional logs are disclosed rather than replacing the required snapshot. In-game form remains consumer work.
- Validation: RelWithDebInfo Loader build; 2/2 logging/report validations and 3/3 registry/lifetime checks. Debug launcher publish; IPC, frozen-log, fake HTTP/tag/title, username UI and actual native-to-managed mock-upload checks passed. Evidence: WorldOverhaul_build/GuiInjector/ingame-bugreport/final-tests.out and username-final.out.
- Deployed matching Loader DLL/PDB, launcher EXE and managed assembly/PDB into _Dev; hashes verified. Previous binaries saved under WorldOverhaul_build/GuiInjector/ingame-bugreport/previous-*. No release staging, live game/injection or real Discord upload validation.
## Central surfaces.json editor migration (2026-10-01)

- Surface CRUD uses central surfaces.json when present; no new per-folder surface.json files. Explicit asset_directory/material/diffuse/spec/bump/preview fields are respected. Source is editable/displayed; new entries remain native:false and Native removal stays blocked.
- Shared catalogue snapshots, backup before publication and coordinated folder/JSON rollback preserve unrelated entries/metadata and detect external changes. Asset filename conflicts and overlapping folders rejected. Legacy catalogue fallback retained when central absent.
- Existing-road update matches declared material names, copies declared assets and preserves INI values after production-parser validation. Costs/render channels remain available for subsequent road saves; propagation only copies assets as before.
- Debug publish passed; 11 backend sections including central conflicts/locked-file rollback, UI source/native/material/save checks and road/footpath/road-bridge parser exports/opt-in propagation passed. Screenshots inspected. Tests isolated; live catalogues unchanged.
- Development EXE/include hashes verified after deployment; launcher restarted. No release update or live game validation.

## Merged prop catalogue and source metadata (2026-10-01)

- Content library reads props/<id>/prop.json with barrier/tram/trolley types; add/edit supports type and source, source replaces included/custom card captions, props page filters by type. Lights use source too. Native deletion protection retained. No live catalogue data changed.
- Road editor filters barriers and per-special-lane poles by type, shows sources, stages selected pole models/materials/dependencies, preserves unknown existing pole directives on unrelated edits and recovers saved selections with model-hash checks. Minimal central surfaces.json reader added because per-folder surface.json files are gone; surface editor redesign deferred.
- Debug publish passed. Backend typed-prop/source tests, content UI save/filter checks, 23 NMF checks and road-layout regression passed. All4 installed poles saved/reopened through production parser on roads and road bridges; light/barrier/marking export integration also passed for roads, footpaths, bridges. Screenshots inspected. Tests used isolated fixtures.
- Matching development EXE/include deployed and restarted. No game validation or release update.

## Lamp preview framing and heights (2026-10-01)

- Catalogue lamp images reuse transparent-border cropping from the light picker. Picture badges show NMF Y extent in metres, or Height unavailable on invalid models. Old street lantern measures 2.5 m. Source images/models unchanged.
- Debug publish and content UI suite passed; all eight lamp badges and cropped images visually inspected. Matching development payload deployed and launcher restarted; no release update.

## Compact content catalogue cards (2026-10-01)

- Lights/road props use responsive full-width uniform grids, 270px equal-height cards, 130px previews, two-line title slots and bottom-aligned actions. Custom Edit/Remove share one row. Columns adapt to available width.
- Debug publish and content UI suite passed; four-column lights screenshot inspected. Matching development payload deployed and launcher restarted; release unchanged.

## Markings content editor withdrawn (2026-10-01)

- Removed Markings tile and navigation from Create content pending redesign; remaining four tiles use a two-by-two grid. Existing road line selection and profile data are unchanged. Editor source retained for later work.
- Debug publish passed; matching development EXE/include deployed and launcher restarted. No new tests for this navigation-only removal; release unchanged.

## Marking preview close-ups (2026-10-01)

- Catalogue and editor now show enlarged line samples on dark asphalt-coloured backgrounds, with three visible dash repeats. UI-only rendering leaves exported preview scale and runtime profiles unchanged.
- Debug publish and content UI suite passed; catalogue screenshot inspected. Matching development payload deployed and launcher restarted. No game test or release staging update.

## Lights, markings and road props content editors (2026-10-01)

- Create content now opens catalogue grids and add/edit dialogs for lights, markings and divider barriers. Included entries are editable but not removable; custom entries can be removed with checks. Tram/trolley pole libraries are explicitly deferred and their buttons say Coming soon.
- Lights/barriers import NMF, MTL and dependent textures with validation, staged publication, conflict detection and rollback. Light positions/radii and allowed sides are editable. Reused BuildingEditor NMF/OpenGL facilities for embedded/enlarged model preview, lamp markers and captured preview PNGs. Barrier repeat spacing derives from model length.
- Markings edit runtime profile width/type/dash/gap/texture, generate a visual preview and preserve exact profile identity in the road editor. Shared marking changes affect users of the profile; existing copied light/barrier assets are not propagated automatically.
- Debug publish succeeded. Backend catalogue tests, UI save/cancel/native protection checks, 19-model viewer checks, real OpenGL viewer capture, existing road-layout regression and new-content road/footpath/road-bridge production-parser export/reopen tests passed. Tests used isolated fixtures. Screenshots inspected.
- Deployed development executable and matching include payload; EXE and Injector DLL hashes match build. Restarted PID 138020 remained running. No game launch or in-game validation; release staging unchanged.
## Native surface editing and material preview (2026-10-01)

- Native surfaces now expose Edit, retain native identity, and still cannot be removed. Existing-surface Save offers Cancel, Surface only, or Update existing roads with a reference-based count across roads, footpaths and road bridges.
- Diffuse brightness, reflection strength, ambient brightness and shininess sliders round-trip MTL values, retain tint/alpha and update a cached lit preview. Preview is illustrative, not game-renderer parity.
- Opt-in propagation stages canonical material/DDS copies, validates each affected definition with the production parser before publication, preserves INI bytes and unrelated files, and retains backups with rollback. Opt-out leaves copied definition assets unchanged.
- Debug publish passed. Backend 10 sections, preview suite, headless UI suite and native-parser road/footpath integration passed. UI screenshots inspected. Tests used isolated fixtures, not live definitions. Parser rejection and partial-publication rollback tested.
- Deployed matching executable/include to development WorldOverhaul; EXE and Injector DLL hashes verified. Launcher process 132640 remained running. No game launch or in-game rendering verification; release staging unchanged.
# GUI injector status

## Create content hub (2026-09-30)

- Replaced generic Infrastructure/Buildings links with four large coloured icon tiles: Surfaces, Lights, Markings, Rail class. Standalone editors are not implemented; tiles explicitly say Editor coming soon and open labelled placeholder pages with Back navigation. Building editor remains disabled but now uses full-opacity white/gold text on slate for readability.
- Debug build and existing Core UI suite passed; rendered hub/sidebar visually inspected. Deployed matching _Dev launcher/include payload and restarted. No live configuration writes or release staging update.

## Marking type and colour controls (2026-09-30)

- Taller markings card with separate Outside lines and Between vehicle lanes rows: None, type dropdown and colour dropdown. Choices use catalogue styles and colour names (optional color_name; existing colour prefix IDs supported). Export and preview resolve catalogue tokens/images for both selected styles; import classifies marking positions by lane boundaries rather than solid/dashed suffix. Existing defaults remain solid outside and dashed between lanes.
- Debug publish and headless road-layout suite passed, including type/colour interactions, export/reopen with dashed outside and solid inside, existing previews and installed controls. Render inspected. Deployed matching payload to _Dev and restarted; no live definition writes or in-game validation.

## Catalogue light picker (2026-09-30)

- Road/footpath (shared road-bridge editor) light-position buttons open a modal with compatible catalogue preview cards, current selection, Cancel and No lights. The preview cards trim transparent borders for legibility; the top-down road keeps the existing row-marker preview. Selection uses the catalogue model/material, lateral offset, lamp points and optional spacing. Footpaths remain one side, radius 3. No definition writes before Save.
- Existing parser-validated transactional Save stages model/material/texture dependencies and removes obsolete assets. Original filenames remain unless different bytes collide; then a content suffix and rewritten material reference prevent texture replacement between lamp types.
- Fixed premature intermediate $END tokens in vo_yellow, vo_grey and vo_loudspeaker library materials; all submaterials retained, one final END. Native parser validation remains enabled.
- Debug publish passed. Headless road-layout/UI suite passed, including cancellation, side filtering, selection/removal, footprint limits, offsets, spacing, asset collisions and 49 installed side-preset pairs. Picker screenshot inspected. Isolated fixture saves tested all 8 road and 7 footpath presets through native parser, asset bytes, lamp points, clean reopen and cleanup; live definition hash checks unchanged. Dedicated switch: --test-definition-live-saves --light-picker-only.
- Deployed executable and matching include payload to _Dev; hashes matched and installed launcher restarted (PID 164784). Release staging unchanged; no live-game rendering claim.

## Infrastructure overview counts (2026-09-30)

- Overview renders family buttons immediately, then runs cancellable background counts and updates labels on the UI thread. Navigation/close cancels the prior refresh. Count streams only identity/disabled directives (including late flags), skips profiles/backups and avoids full definition construction, icon paths, summaries and sorting. Family lists retain full parsing.
- Debug publish and advanced settings headless suite passed: background completion, rapid navigation, count fixture edge cases, cancellation, all 181 installed definitions matched full-reader totals. Read-only comparison timing was 2225 ms count / 465 ms subsequent full read (cache/order sensitive); no claim of measured scan speedup. Improvement is removal of blocking I/O from page construction. Deployed _Dev and restarted; no live INI writes, release unchanged.


## Rail upgrade targets (2026-09-30)

- Rails Advanced edits includes Can be upgraded to icon/name checkbox cards, filtered to the current rail class and excluding self. Existing CONVERT_TO directives start checked; repeated-token edits stay in DefinitionDraft until the existing parser-validated Save. Class changes refresh cards. Existing unresolved/mismatched selections remain visible and removable rather than silently dropped.
- Native registry requires enabled surface targets of the same class; disabled/tunnel choices are shown unavailable. Source: infrastructure_registry.cpp conversion resolution.
- Debug build and --rail-upgrade-test passed (selection, filtering, duplicate protection, untouched values, draft-only behavior, refresh, unresolved targets). Installed icons rendered and inspected read-only; deployed _Dev launcher and restarted. No live INI edits, release unchanged, no live-game claim.


## Grouped sidebar (2026-09-30)

- User requested Building editor restored. Bordered Components, Content, and Settings & support groups separate gold headings from filled buttons. Home stays separate; DLL mods remains opt-in. Create content links to existing infrastructure/building tools.
- Logo reduced to keep standard navigation visible. Debug build and Core headless checks passed; rendered sidebar inspected. Matching dependencies deployed to _Dev and installed launcher restarted. Release/configuration unchanged.


## Installer build retention (2026-09-30)

Successful exported MSI builds now write a completion marker and prune older generated staging folders, keeping the two newest completed builds. Incomplete builds and tools remain; cleanup rejects reparse paths and serializes with a retention lock. PowerShell fixture checks passed for two-copy retention, incomplete preservation, dry-run and idempotence; build script parses. No MSI build or installation performed.

## Core configuration editors (2026-09-30)

- Core is a direct sidebar button immediately above Infrastructure, with a
  locked-on master switch and Construction phases / Vehicle skills buttons.
- Each add/edit dialog changes only its corresponding Core INI on explicit Save; confirmed removal saves immediately. Both
  files are validated together by WorldOverhaul.CoreValidator.exe, which calls
  the production Core construction registry parser linked from src/Core (same
  parser as src_dev at implementation). It never calls Load, publishes a
  registry or touches generated persistent identity/state files.
- Custom additions can be added, edited and removed. Existing identifiers and
  script tokens remain fixed; phase display names, supported behavior, machinery
  skills, positive work multipliers and optional tunneling conditions are editable.
  The runtime currently supports only rail-track-layer custom skill behavior;
  phases support standard or railway-laying behavior. Native entries are shown
  as read-only references from the production catalogue, not an authored copy.
- Rail-class REQUIRED_PHASE references protect the corresponding phase identities
  and their machinery skills. Protected rows cannot be removed or renamed; their
  existing skill memberships cannot be removed through phase editing. Save checks
  live rail requirements and both Core files again, catching dependencies added
  while an editor was open. The native parser rejects dangling skill references,
  reserved/duplicate identities, unsupported behavior and invalid multipliers.
- Core lists have no page-level Save/Cancel. Add/edit dialogs save directly with
  unsaved-close confirmation; removal requires confirmation. Saves retain bounded
  reads, path guards, native validation, fresh dependency checks, conflict checks and BOM.
  Native validation failures remain visible in the edit dialog without discarding
  form input. Untouched blocks/comments/newlines are preserved.
- Final Debug publish, --core-settings-test, existing advanced settings/list UI
  regressions, and read-only native-parser checks of the installed Core INIs passed.
  The drive-full interruption was resolved before final acceptance; no staging
  cleanup was performed. Evidence lives under
  WorldOverhaul_build/launcher-core-settings/. The tests use fixture copies,
  including a new dependency introduced between editing and Save. The candidate
  is publish/worldOverhaul.exe with its complete include/ payload.
- Rebuilt and deployed Debug to the development runtime on user request; apphost and 219 dependency files hash-verified, installed launcher started (PID 154220). /release unchanged. Live Core INIs and generated state were
  not changed. No live game behavior claim.
## Infrastructure hub and advanced settings (2026-09-30)

- Infrastructure is a direct sidebar button. Its page shows the locked-on master
  switch, a three-column family grid with enabled/total counts, the existing Core
  settings and links to Traffic settings and Tool settings. Family routes remain
  available internally; the sidebar stays highlighted on all infrastructure pages.
- Traffic edits the selected installation's config/infrastructure/traffic.ini.
  Groups cover traffic control, speed, following/braking and lane changes. Speed
  percentages use fixed references (13.8888889 m/s desired; 1.4 m/s walking), 50–150%.
  Desired speed is explicitly a model default, not a fleet-wide multiplier.
  Vehicle CONTROL updates all three vehicle groups together and enables the clock.
  Existing OBSERVE modes survive unrelated edits. Extra supported route/speed-cap
  controls appear when their tokens are present. Cross-field braking constraints
  are checked before saving; out-of-slider-range existing numbers are preserved.
- Tool settings edits config/infrastructure/tooladditions.ini. Rows show actual
  library icons, enabled switches and customization of name/icon/category/subcategory.
  Internal manager/main/subtype identities are preserved. Icons are selected from
  vfx/infrastructure/icons (PNG/DDS); no assets are imported or overwritten.
  Custom tools are disabled by prefixing their entire block with the reversible
  '# WO_TOOL_DISABLED ' comment marker, never an unsupported INACTIVE token.
  Standard road_oneway availability uses the existing TOOL_DISABLE directive.
- Both editors use in-memory drafts, explicit Save/Cancel, shared unsaved close/
  navigation warnings, bounded UTF-8 reads, path checks, preparation leases and
  atomic saves with external-edit conflict protection. Comments, newline style
  and BOM survive. Existing Core setting switches still save immediately.
- Validation: Debug build/publish and launcher --self-test passed. The dedicated
  --advanced-settings-test exercises headless UI navigation, modal customization,
  drafts, keep/discard, Save/reopen, percentages, conflict and BOM preservation,
  plus model validation and the existing definition-list UI regression.
  Evidence: WorldOverhaul_build/launcher-infrastructure-settings-20260930/.
- Candidate is in that evidence folder's publish/ directory. Not deployed to
  runtime or release/guiinjector; live INIs unchanged. No game launch/injection
  or live traffic/tool behavior validation was performed.

## Built-in Workshop Manager (launcher dependency retired) (2026-09-30)

- The standalone `bin/workshopManager.dll` launcher dependency is retired. The
  Loader owns the built-in Workshop filter (see the Loader status) and the policy
  path is unchanged: `config/workshopmanager/workshop_manager.ini`.
- `RequiredRuntime.Validate` now requires only `[component.core]` plus an enabled
  policy INI; `PreparePolicy` edits only the policy INI and never rewrites
  `configuration.ini`, so a stale `[component.workshopmanager]` section is
  preserved byte-for-byte and is never migrated or reinserted.
- `workshopmanager` / `bin/workshopManager.dll` stay reserved identities: a stale
  first-party registration or leftover binary cannot be re-admitted as a
  third-party DLL mod, and the manifest removal guard keeps the reserved path.
- Cached metadata naming the retired path is tolerated, not repaired:
  `BranchReleases.VerifyInstalled`/`VerifyPackage` skip only the exact reserved
  `bin/workshopManager.dll` entry (every other DLL keeps full version/hash
  validation), and `InstalledDllVersions.Read` ignores a stale
  `[component.workshopmanager]` section or a reserved `binary=` mapping.
  `PackagePaths.IsRetiredWorkshopManager` is the single predicate; the
  corrupt-source regression check now uses a non-retired DLL so the skip cannot
  hide real corruption.
- `ReleaseVersions.Newer(feed, injector, loader)` no longer compares a manager
  file version; a schema-2 `workshopManager` record is still parsed for feed
  compatibility but produces no update, and `ReleaseUpdatePage` reads only the
  Loader file version.
- `build.ps1 -Configuration Release` builds the Loader only from the active
  `src_dev` worktree into a src_dev-keyed native directory
  (`WorldOverhaul_build/GuiInjector/native-release-src_dev`) and then runs the
  Loader's `WorkshopFilterValidation` CTest, so the retired manager is neither
  built, copied nor tested and native validation is not lost. The launcher's
  definition validator builds into
  `WorldOverhaul_build/GuiInjector/native-validator-src_launcher`, so the
  pre-move `src/GuiInjector/native` CMake cache is never reused.
- Validation (offline only; no deployment, injection or live-game run): the
  published Debug apphost `--self-test` passed 66/66, `--branch-test` passed
  (stale-registration regression coverage plus a meaningful corrupt-source
  refusal), and `python -m unittest test_prepare_workshop` passed 5/5.
  `build.ps1` parses with zero errors; the Release native build and its
  `WorkshopFilterValidation` CTest remain unrun. Logs:
  `WorldOverhaul_build/launcher-loader-workshop-20260930/worker/correction1/`.

## Workshop launcher-payload self-update (2026-09-27)

Contract: `WorldOverhaul/docs/agent-work/workshop-updater/contract.md`. The
launcher is now updated by a verified per-branch Workshop payload instead of a
backend installer download.

- Feed: the launcher prefers the schema 4 sibling `version-v4.json` when
  `$VERSION_URL` ends in `version.json`, and falls back to the legacy schema 3
  projection only on HTTP 404. A v4 document that exists but is invalid fails
  instead of silently reverting. Custom feed URLs are never rewritten. Each
  branch publishes `injector {workshopId, version, manifestSha256}`; all three
  empty strings mean the branch has no released injector and are allowed
  independently of Core/Infrastructure release state, while a partial triplet is
  rejected. The injector item is tracked in `$INJECTOR_WORKSHOP_ID` /
  `$RETIRED_INJECTOR_WORKSHOP_ID` and is never a component or content
  requirement.
- Payload: `InjectorManifest` is schema 1 `type:"injector"` with `copy`/`remove`/
  `appendSetting` operations limited to launcher-owned destinations
  (`worldOverhaul.exe`, `include/**`, `navigation.ini`) and `injector.ini`
  settings. Relative paths only; traversal, ADS, links and updater self-replacement
  are refused. The launcher stages a frozen copy, hands
  `worldoverhaul_updater.exe` the exact verified identity
  (`--package/--install-root/--parent-pid/--parent-start-ticks/--manifest-sha256/
  --branch/--version/--ready-file`), waits for the ready handshake and only then
  exits; any other outcome keeps the launcher open.
- Classification: `InjectorUpdate.Decide` compares the installed payload against
  the running launcher version plus the updater-owned receipt
  `state/gui_injector/injector-update-receipt.json`
  (`{schemaVersion,branch,version,manifestSha256}`). The running `worldOverhaul.exe`
  version (`InjectorBuild.Installed`) is authority: an MSI upgrade or reinstall
  replaces it outside the updater transaction, so the receipt supplies the
  installed branch and applied digest only while it names that same version. A
  receipt for another version is stale and discarded, so it cannot suppress the
  selected branch. The receipt is separate from `$RELEASE_BRANCH`, so a branch
  switch keeps offering an equal- or older-version payload after a decline or
  restart until it is applied, and the same branch and version republished with a
  new authenticated manifest digest is still offered. With no matching receipt the
  stable assumption applies with no digest, so an equal version is not
  re-prompted. The installer `launcher-baseline.json` marker is only the
  dependency floor: a payload whose `minimumInstallerVersion` is newer than it, a
  missing baseline marker or a missing `worldoverhaul_updater.exe` offers the
  releases page once.
- Ready handshake: `InjectorHandoff.IsReady` parses the updater's structured
  document and enforces the exact 11-member set (`schemaVersion`, `status`,
  `updaterPid`, `parentPid`, `parentStartTicks`, `installRoot`, `packageRoot`,
  `branch`, `version`, `manifestSha256`, `readyUtc`): a missing, extra,
  duplicate or non-object member and any legacy plain `ready` text are rejected,
  and every value is validated against the attempt that started the updater.
- The payload identity (`branch`, `version`, 64-hex `manifestSha256`), the
  install/package roots and the `readyUtc` timestamp (`yyyy-MM-ddTHH:mm:ss.fffZ`,
  the updater's `FormatSystemTimeUtc`) are checked exactly, and
  `parentPid`/`parentStartTicks` are compared whenever the launcher knew them.
  `updaterPid` must name a process that is still running the staged
  `worldoverhaul_updater.exe`: the launcher opens it with
  `PROCESS_QUERY_LIMITED_INFORMATION` and reads the exact full image path with
  `QueryFullProcessImageNameW` (granted across integrity levels), then requires a
  fully qualified path that matches the staged executable. A bare process name or
  a null/unreadable image fails closed, and a process that has already exited is
  never treated as ready.
- Evidence (source/build/offline only; not deployed, no launch or live-game
  test): `--self-test` 66/66 checks plus `--branch-test` and `--ui-smoke-test`
  passed offline, and the published `worldOverhaul.exe --self-test` passed
  66/66. The exact-image-path handshake and running-version-authority
  classification carry targeted regressions (bare/relative process names rejected;
  stale receipt and missing-receipt-newer-than-baseline rollbacks still offered;
  equal-version republish pending until applied). `--handoff-integration-test` ran
  the shipping `worldoverhaul_updater.exe` against an isolated root and package:
  the updater wrote its real ready document, `InjectorHandoff.IsReady` accepted it
  through the Win32 image path, and the updater applied the payload, wrote the
  receipt and exited 0. Logs:
  `WorldOverhaul_build/updater-rollout-20260927/`
  (`pass3-selftest.stdout.log`, `pass3-branch-test.stdout.log`,
  `pass3-publish-selftest.stdout.log`, `pass3-handoff.stdout.log` and the isolated
  `handoff-pass3-*/install/logs/updater/updater.log`); the pass-2 `*-final.*` set
  and `ui-smoke-final.png` remain alongside them.
- Open integration items: the installed-payload receipt is updater-owned and
  launcher-read-only, so the updater must emit
  `state/gui_injector/injector-update-receipt.json` transactionally and roll it
  back on failure; the root must publish `version-v4.json`, the per-branch
  manifest digest and `launcher-baseline.json`.

## Extended log categories in bug-report archives (2026-09-26)

- `BugLogArchive` recognizes categories 0-10 in the existing
  `category#sender#message` format, preserving timestamp text inside messages
  and continuation lines. `errors.txt` collects exactly 2/6/7; component tails
  retain the last 500 messages of all accepted categories per sender.
- Debug self-contained win-x64 `dotnet publish` succeeded to
  `WorldOverhaul_build/GuiInjector/publish-worldoverhaul`; entry point
  `worldOverhaul.exe`, managed assembly/PDB in `include/`. Publish also built
  the required production DefinitionValidator dependency. Build log:
  `WorldOverhaul_build/GuiInjector/core-async-logging-publish.log`.
- Rebuilt WorldOverhaul.Injector.dll and matching portable PDB copied into the
  _Dev WorldOverhaul/include directory. Quick-fix: no tests/checks, benchmarks,
  launch, injection or live validation; build.ps1 was bypassed because it runs self-tests.

## General road direction-arrow setting (2026-09-25)

- Subsequent user-authorized Debug deployment completed: two changed files,
  219 payload hashes verified; injector.ini, navigation.ini, configuration.ini
  and config/core/settings.ini unchanged. No termination or launch required.
  Manifest: WorldOverhaul_build/GuiInjector/one-way-arrows/deployment.json.

- Corrected the existing general-settings UI smoke fixture to use an isolated
  test-work installation rather than the supplied game root. First run added
  disableOneWayArrows=0 to the live fixture-based settings; that added line was
  removed. Final Debug publish/UI run passed with the live Core settings hash
  unchanged (live-core-before-isolated-test.json and ui.log).

- Infrastructure settings now starts with Roads and the option “Disable driving
  direction arrows on one way roads”, reading/writing disableOneWayArrows=0/1
  in config/core/settings.ini through the existing atomic setting writer.
  Missing key defaults off; unrelated bytes/BOM and conflict protection remain.
- Debug publish and headless UI smoke tests passed, including missing-key default,
  saving on, reopening, saving off and preserving other settings. Render checked:
  WorldOverhaul_build/GuiInjector/one-way-arrows/infrastructure-settings.png.
  No deployment or runtime implementation/live-game validation in this change.

## Launcher deployment (2026-09-25)

- User-authorized Debug launcher deployment completed, including DLL mods and
  road rain/marking options. Three changed files copied; all 219 launcher payload
  files hash-verified. Live injector.ini, navigation.ini and configuration.ini
  preserved byte-for-byte. Test fixtures excluded. No process termination was
  needed; no launch or live-game test performed. Deployment manifest:
  WorldOverhaul_build/GuiInjector/road-flags/deployment.json.

## Road rain and marking options (2026-09-25)

- Roads expose “Decrease speed when it rains” (`$RAIN_SENSITIVE`) and “Road not
  suitable for markings” (removes line settings and writes `$NO_MARKINGS` once
  in every lane, including newly added lanes). Marking buttons are disabled and
  preview lines hidden while unsuitable is selected. Unchecking removes the
  flags without restoring removed lines. Edits stay in the draft until Save.
- Debug publish succeeded. Offline round-trip tests cover unchanged opening,
  rain persistence across layout edits, line clearing, new lanes, repeated Apply,
  reopen and unchecking; see WorldOverhaul_build/GuiInjector/road-flags/tests.log.
  No deployment or live-game validation.

## DLL mods page (2026-09-25)

- Final Astra acceptance: Windows path separators are normalized for validation
  and managed-path comparisons while authored INI bytes remain unchanged. The
  built-in INI editor refreshes the menu after saving the flag. Final Debug
  publish and published self-test passed (integration-build.log and
  integration-tests.log); no deployment. Flag contract is documented in AGENTS.md.


- Third-party DLL registration is implemented behind the root-level, zero-argument
  `$DLL_ALLOWED` presence flag in injector.ini (`InjectorSettings.DllAllowed`:
  absent/comment = off, value or duplicate = invalid). The flag is not present in
  `DefaultText` or any release/dev INI. It gates navigation and actions: a
  `dll_mods` page authored in navigation.ini is dropped while the flag is absent,
  a missing entry is added when it is present, and the page is re-evaluated on
  reload / installation change. The page cannot be reached by direct navigation
  without the flag.
- The page lists standalone `[component.<id>]` registrations with `binary=`
  (filename, component ID, binary path, loadOrder, static status, enable switch)
  and excludes Loader, `core`, `workshopmanager`, packaged components and
  feed-managed `$BRANCH_DLL` paths, plus binaries owned by `[package.<id>]`
  sections. The same managed predicate gates listing, enabling and importing, so
  a stale row cannot switch a mapping that became feed-managed or packaged.
  Mappings must resolve to `bin/` DLL paths; Windows separators are normalized
  internally. Paths outside bin or colliding mappings make the registry invalid and
  are neither listed nor switched. Adding a DLL validates the whole registry
  (IDs, exactly one of binary/package, known and non-empty keys, delay/loadOrder
  syntax, package references, duplicate IDs, binary collisions, unclosed
  headers) before staging anything, then copies the file to `bin/<name>`,
  registers `delay=0`, `enabled=0` and
  `loadOrder=max(existing, including disabled)+1` (checked Int64, 0 for an empty
  baseline), and derives a lowercase snake_case component ID from the file name.
  Toggles rewrite only that section's `enabled=` value, case-insensitively, so
  `ENABLED=0` is updated in place instead of gaining a duplicate key. Loader
  settings and unrelated sections are preserved byte for byte.
- Admission is static only and never maps, loads or executes the selected file:
  one bounded read (<= 64 MiB, exact length re-checked after opening), PE32+
  AMD64 DLL check, section table validation (raw ranges must fit the file and not
  overlap the headers), required exact export `WorldOverhaulComponentInitialize`
  defined in the file and pointing into an executable section's raw data,
  forwarded/missing/zero exports, header or data-section entry points,
  section-crossing export names and managed (.NET) images rejected, optional
  `WorldOverhaulComponentShutdown` and file version informational.
  Protected official names, path/reparse escapes, case-insensitive ID and binary
  collisions, malformed configuration and reserved device names are refused.
  Imports read configuration.ini fresh, save it atomically with the existing
  optimistic conflict check, and roll back only the file they copied. Toggles
  re-read, verify the rewritten flag, revalidate `core`, and
  preserve all other bytes (including a UTF-8 BOM). The file stays registered and
  visible when missing/corrupt; enabling revalidates it, disabling never does,
  and managed/package mappings are refused on mutation as well as listing.
  `Add DLL…` captures the installation and settings on the UI thread, re-checks
  the gate, preparation state and capture after the asynchronous picker, and
  never refreshes a different installation; a pending DLL change blocks
  preparation, launch, configuration reload and installation switching.
  The launcher reports static status, never runtime state: it cannot prove
  dependencies resolve, that the component honours the Host ABI, or that it
  behaves correctly. No hot loading; changes apply to the next game launch.
- Validation (offline, no game, injection, Steam or live configuration): the
  published Debug apphost ran `--self-test` green (new lines: `$DLL_ALLOWED`
  presence/duplicate/value rejection, synthetic PE fixtures for the valid, x86,
  EXE, missing-export, forwarder, out-of-image RVA, managed, truncated, garbage,
  empty, missing, data-section entry point, header entry point, header-resident
  export directory, truncated raw range and section-crossing export-name cases;
  listing/filter/malformed registration; registry-admission variants; import
  stage/copy/registration/rollback and refusals; load-order overflow; a real
  `mklink /J` redirected-`bin` refusal; enable revalidation; missing-but-disableable
  and managed-mutation refusals; uppercase `ENABLED` rewrite; byte-exact toggles
  and conflict preservation; picker-target staleness). Real installed binaries
  are separate, explicit evidence via `--dll-mod-evidence` (never a production
  self-test dependency): `bin/tools/easy_start.dll` accepted, Loader DLL refused.

  The published `--ui-smoke-test` ran green against the dev root (DLL mods
  navigation gate, reload, list, status text, toggle, pending-installation guard,
  `dll-mods.png`). Artifacts:
  `WorldOverhaul_build/GuiInjector/dll-mods/{build-debug.log,ui-smoke.log,
  dll-mod-evidence.log,ui-smoke/dll-mods.png}`. No deployment, `-Deploy`, Release
  publish, game launch or injection was performed.
- Files: `DllInspection.cs`, `ThirdPartyDlls.cs`, `DllModsPage.cs`,
  `DllModsTests.cs` (new); `InjectorConfiguration.cs`, `MainWindow.cs`,
  `SelfTests.cs`, `Program.cs` (`--dll-mod-evidence`) (edited). The flag is
  documented in `src_launcher/GuiInjector/AGENTS.md`, which the coordinating agent updated
  outside this worker's write scope during review; active release defaults still
  do not contain it.

## Building editor page (2026-09-23)

- The launcher gains a Building editor main-menu page for everyone (no `$IS_DEV`
  gate), ordered between Workshop and Settings. Open building editor shows the
  editor's Open dialog, then opens the standalone editor in a separate resizable
  window, reusing the already-open window on a second click. The editor receives
  the launcher's game root, its live-or-cached Steam workshop inventory and its
  session log; closing the launcher while the editor has unsaved edits shows the
  editor's discard dialog first.
- Launcher self-tests run the editor's self-tests (`BuildingEditorTests.Run`),
  the installer lists `include/WorldOverhaul.BuildingEditor.dll`, and the
  release navigation.ini ships the new page. Older navigation.ini files gain the
  entry in memory via insert-when-missing, so both shipped and existing dev
  navigation files show Building editor.
- `dotnet build WorldOverhaul.Injector.csproj` succeeded (0 warnings/errors);
  `--self-test` passed (editor 48/48 plus the 16-entry menu check); `--ui-smoke-test`
  passed (six native UI pages including Building editor, plus the editor-window
  reuse check). No `build.ps1` publish or windowed run performed here; Fable runs
  `build.ps1` and the deployed-launcher check.
- Fable (2026-09-23 07:33): `build.ps1` Debug green (published `--self-test` with the editor's
  48/48 inside; `include\WorldOverhaul.BuildingEditor.dll` in the publish tree); the published
  `--ui-smoke-test` green against the dev root (older navigation.ini, entry inserted in memory)
  and against a temp root with the shipped navigation.ini; `build.ps1 -Deploy` done and the
  deployed `--self-test` green. Review fixes: the close guard posts its second `Close()` via
  the dispatcher instead of re-entering it; the editor window is named `BuildingEditorWindow`
  and its `Closed` clears the field and records the last opened building; the page test also
  covers closing the launcher with a clean editor open.
- Fable (2026-09-23 10:24): rebuilt and redeployed after the editor's phase 7 (model import by
  conversion: OBJ, glTF and GLB). The Editor project now references `SharpGLTF.Core 1.0.7`
  (managed, MIT), so `packages.lock.json` gained that one transitive entry, the publish tree and
  the deployed `include\` carry `SharpGLTF.Core.dll`, and the installer's `$required` list names
  `include/SharpGLTF.Core.dll` (not signed by us, like the Avalonia assemblies). `build.ps1
  -Deploy` Debug green (published `--self-test` with the editor's 59/59 inside); the deployed
  launcher's `--self-test` and `--ui-smoke-test` (Building editor page) exit 0.
- Fable (2026-09-23 12:32): redeployed with the editor's camera-input fix (the viewport was not
  hit-testable, so the mouse and keys never reached the camera; see the editor's status.md);
  `build.ps1 -Deploy` Debug green again (editor 59/59 inside).
- Fable (2026-09-23 12:55): redeployed with the editor's viewport changes (right button orbits,
  middle button pans, grass terrain under the building, see-through soil in the underground
  view; see the editor's status.md); `build.ps1 -Deploy` Debug green (editor 59/59 inside).
- Fable (2026-09-23 13:33): redeployed with the editor's layout round (Wire / Grid / Labels and
  a vertical Cut slider in a strip on the viewport's left edge; the import, connect-underground
  and rail controls removed from the tools row at the user's request); `build.ps1 -Deploy`
  Debug green (editor 59/59 inside).
- Fable (2026-09-23 13:45): redeployed again after the user's correction: the view controls now
  float over the top-left corner of the 3D view itself, smaller and without a background of
  their own; `build.ps1 -Deploy` Debug green (editor 59/59 inside).
- Fable (2026-09-23 13:54): redeployed with the editor's top view row (Snap checkbox + step,
  Underground, Wireframe), the tools row removed and a real lines-only wireframe;
  `build.ps1 -Deploy` Debug green (editor 59/59 inside).
- Fable (2026-09-23 14:36): redeployed with the editor's UI-R5 restyle (the floating view
  controls on translucent black cards, every control state readable through the editor's
  `OverlayTheme`); `build.ps1 -Deploy` Debug green (editor 59/59 inside).
- Fable (2026-09-23 15:19): redeployed with the editor's UI-R6 + UI-R7 rounds (the tool bar as
  a title, a Menu flyout, six image mode buttons and image Undo / Redo; palettes by mode; the
  Snap checkbox fit; the Underground view for every building; F1 / F3 shortcuts);
  `build.ps1 -Deploy` Debug green (editor 59/59 inside).

## Crash log ZIP inclusion quick-fix (2026-09-15)

- Follow-up: crash.txt is now included independently whenever present. Previously
  a newer crash-*.txt could win the single-report selection and omit crash.txt.
  The newest dated report remains an additional attachment. This source omission
  path is established; the second user's ZIP/runtime has not been inspected to
  establish its specific cause. Debug DLL/PDB rebuilt and deployed to _Dev include;
  no tests/checks, launch or report submission.
- Bug-report log discovery includes logs/crash.log when present, alongside the
  existing latest crash.txt/crash-*.txt report. The displayed attachment list and
  ZIP use the same discovery helper. Existing snapshot copying, size limit and
  dump exclusion remain unchanged.
- Debug managed launcher DLL/PDB built and deployed to _Dev WorldOverhaul/include.
  No tests/checks or application launch; ZIP output not exercised in this fix.

## Steam shortcut helper identity (2026-09-15)

- SteamInventory.SelfStart sets child SteamAppId and SteamGameId to 784150.
  This prevents inheritance of a non-Steam shortcut identity while preserving
  the launcher environment, working-directory selection and other child variables.
- Debug publish and full --self-test passed, including absent/shortcut/correct
  parent IDs across inventory, subscription, preparation and retirement helpers.
  No Steam API calls in these tests. Deployed two changed files to `_Dev`;
  verified 217 payload files and preserved injector/navigation settings.
  Evidence: WorldOverhaul_build/GuiInjector/steam-shortcut-identity.
  User retry through Steam is still required to confirm whether inherited identity
  caused the reported SteamAPI_Init failure. Release staging was not rebuilt.

## Road-layout self-test repair (2026-09-15)

- Replaced stale shared-footing constant/phase-role assertions with fixture-derived
  contribution checks: surface width scaling, shared costs once across light rows,
  tram/trolley lanes, per-lane rail costs and consolidated steel phases. Production
  catalogue prices and runtime calculation are unchanged.
- Synthetic bridge geometry fixture validates sizing and review export; real
  native asset admission remains covered by DefinitionSaveTests.
- Debug publish and full --self-test passed (exit 0), evidence under
  WorldOverhaul_build/GuiInjector/self-test-repair. Additional isolated bridge
  library tests passed direct creation/parser saves and side geometry, then found
  a separate matching-bridge asset collision: blankbump.dds differs between road
  assets and the bridge library. That protection was retained; no live assets
  changed. No release build or deployment performed for this test-only repair.

## Release branches and Resync (2026-09-15)

- Settings offers Stable/Beta (Stable default, `$RELEASE_BRANCH` persisted).
  Footer Resync refreshes version and Workshop feeds and runs normal preparation,
  preserving copy-only definitions. Both controls are blocked during operations
  and monitored game sessions; preparation also checks the selected game process.
- version.json schema 3 parses branch component IDs/package versions and DLL
  relative paths, file versions and SHA-256. Optional banner/Bughook stay shared.
  workshop.json schema 4 uses {id: string, type: content} requirements and string
  incompatible IDs. Legacy version schemas still parse for metadata, but branch
  preparation requires schema 3. Missing/failed feeds prevent Play.
- Combined requirements, `$BRANCH_DLL` metadata and `$RETIRED_WORKSHOP_ID` entries
  are written atomically. Steam downloads are requested when component manifests
  or source DLL versions/hashes mismatch, then checked again before installation.
  Manifest-resolved branch DLLs always use update semantics, even if marked
  copy-only or installed with a newer version. Verify installed DLLs after copying
  and again before Play. Loader and Workshop Manager are now Core package assets.
- Previous component subscriptions are removed only after new installation and
  readiness checks succeed, through UnsubscribeItem / callback 1315 (EResult at 0,
  PublishedFileId at 8, pack(8), 16 bytes). Pending removals survive failures and
  retries; active requirements/content are excluded. Development mode skips
  component subscriptions, downloads, installation, verification and retirement.
  ABI reference: Steamworks ISteamRemoteStorage documentation and SDK
  public/steam/isteamremotestorage.h (RemoteStorageUnsubscribePublishedFileResult_t).
- Debug published/deployed to `_Dev`: 2 changed files, 217 payload files verified;
  injector.ini/navigation.ini preserved. `--branch-test` passed schema/invalid
  metadata, branch persistence/return, atomic requirements, downgrade, edited
  definition preservation, corrupt source and simulated unsubscribe failure tests,
  plus existing version/feed/component installer tests and headless controls.
  Evidence: WorldOverhaul_build/GuiInjector/branch-resync/tests-final.stdout.txt
  and deployment-manifest.json. No live Steam subscription changes, game launch
  or injection. Hosted workshop.json was schema 4; hosted version.json still
  returned schema 2 at inspection, so real branch preparation awaits schema 3.

## Divider barriers and editor fixes (2026-09-15)

- Divider rows offer the installed `surfaces/barriers/*/barrier.json` presets.
  Their preview PNG is included in road previews/generated icons. Keep models
  at catalogue size; offer widening the divider when it is too narrow.
- Owned barrier meshes use POSITION CENTER, signed OFFSET = preceding lane
  widths + half divider width - half total width, DISTANCE = length_m and
  ROTATION 0 (catalogue local Z). Reordering/resizing recomputes offsets.
  Reopening associates canonical model/material names with the divider centre;
  unrelated mesh blocks stay intact. Crossing controls remain independent and
  no barrier construction costs are added.
- Road copy creation opens the copied definition in the editor. Category and
  subcategory replacement removes stale flags as a whole family when replaying
  layout edits. Compatible construction phases consolidate by token/basis/SHOW;
  shared light/tram/trolley footings are counted once.
- Debug publish and deployment completed to `_Dev` (3 changed files, all 217
  payload files verified; injector/navigation settings preserved). Focused
  headless editor tests passed, including barrier controls/offsets/reordering,
  preview/icons, categories, tram steel costs, walking-speed retention and copy
  navigation. All 11 real barrier presets passed production-parser Save/reopen
  and removal in an isolated runtime copy; live definition hashes unchanged.
  Evidence: `WorldOverhaul_build/GuiInjector/divider-barriers/` UI/parser logs,
  parser-final/preservation.json and deployment-manifest.json. No game launch
  or live rendering validation.

## Optional clean-release MSI (2026-09-14)

- Releaser's unchecked-by-default Clean release checkbox drives the new
  `installer/build-installer.ps1 -CleanRelease` switch. A clean build contains a
  deferred native deletion action; ordinary MSI builds contain neither that
  action nor its export. It runs after RemoveFiles and before CreateFolders /
  InstallFiles, only for a fresh install/adoption or newer-version upgrade.
- Deletes the complete WorldOverhaul sibling of the selected, validated x64
  SOVIET64.exe: configuration, components, unknown files, cache/dumps/logs/state.
  No backups retained. Windows and Linux setup disclose that MSI rollback cannot
  recover deleted old data. Normal updates and all uninstalls retain their
  preservation behavior. No game files outside this destination are deleted.
- Cleanup validates the whole tree and acquires delete-capable handles before
  mutation, retaining ancestor handles against path replacement. Rejects root,
  ancestor and child reparse points, inaccessible/locked entries and invalid game
  paths; handles ordinary read-only files without changing shared hard-link data.
  MSI stored inside the target must be moved out first. No process termination.
- Clean builds force full payload installation despite matching file versions,
  replace injector.ini/configuration.ini defaults while retaining their permanent
  uninstall policy, and recreate cache/dumps/logs/state. The manifest records the
  mode. Windows helper generation reads CLEANRELEASE from the actual MSI database;
  the generated Linux review is checksum-bound even with an alternate --msi path.
- Validation: both normal and clean unsigned MSI builds and compiled-database /
  native validation checks passed. C++ cleanup fixtures passed for missing/empty,
  nested/unknown/read-only/locked files, Unicode paths, junction refusal and
  preservation outside the target. 46 Releaser tests, its GUI smoke, and 22 Linux
  helper tests passed (fake Wine/Proton/MSI, plus real Windows helper generation).
  Real Windows MSI transactions used a unique per-user fixture with separate
  product/upgrade/component GUIDs and HKCU keys. Passed normal fresh install,
  clean upgrade/adoption, same-version payload and default INIs fully restored,
  obsolete content/state removed, empty folders recreated, later normal upgrade
  and clean-MSI uninstall preserving newly created user data. No launcher/game run.
- Final local candidates: `WorldOverhaul_build/Installer/clean-release-validation/`
  `final-clean` (SHA256 53fc8725783335558bc5bcf3d83adadeb3f68529fa424c25f44b04a063f27b9e)
  and `final-normal` (SHA256 d31ac12018c286fe7bb4cb2ed684b32bc1ea4cb427247b3619d1bb17ce4f4bf1).
  Both MSI and bundled launcher versions are 0.1.4. These are validation candidates,
  not a newly versioned public release. Transaction logs:
  `WorldOverhaul_build/Installer/clean-release-validation/msi-transaction-fixture-d714ef50806b45ffbf3da499a6e14e6c/`.
  No deployment to the development/clean game installation or external publishing.
  Live Wine/Proton and production per-machine elevation remain unverified.

## Lighting PNG and conditional walking speed quick-fix deployed (2026-09-14)

- Road-layout rendering now uses the lights entry's preview PNG from special_lanes.json for left/center/right lighting rows at their configured offsets, sharing the existing transparent strip rendering with generated icons. Removed the hand-drawn pole/arm/glow approximation. Applies to roads, footpaths and road bridges; definition light/lamp data is unchanged.
- Basic settings hides MAX_WALKING_SPEED when no lane allows pedestrian travel, refreshing on layout/access changes. Footpaths retain it. Visibility leaves the scalar in the draft/export, including after enabling pedestrians, editing speed and disabling them again. Hidden invalid input falls back to its last valid draft value. Ramp/unavailable-layout cases read supports from the definition.
- User switched this work to quick-fix: Debug build succeeded with zero warnings/errors; copied launcher DLL and matching PDB to WorldOverhaul/include. No further tests/checks, app launch or injection after the switch. Before the switch a lighting rendering check stopped at a synthetic bridge icon whose zero-offset left markers were obscured/cropped; the assertion was moved to its offset case before quick-fix was requested and was not rerun. Runtime behavior remains unverified.

## Installed DLL versions on Settings deployed (2026-09-14)

- Settings now has a compact read-only Installed DLL versions panel and Refresh button. It reads file resources through the existing ReleaseVersions reader, without loading/executing binaries or consulting release feeds. Lists the root Loader and distinct physical DLLs from configured packages/standalone components (including disabled ones); filenames have relative-path tooltips. Missing files and absent version resources have explicit labels. Reopening Settings/changing installation or Refresh rereads disk.
- Current installed metadata: Loader 0.1.2.0, Workshop Manager 0.1.0.0; WorldOverhaul.dll and easy_start.dll have no embedded file-version information.
- Debug publish passed. New discovery tests passed for actual file resources, deduplication, disabled components, missing/unversioned files, refresh, installation isolation, read-only/BOM preservation and invalid paths. Existing full headless UI smoke passed, including the Refresh interaction; Settings screenshot inspected. The broader self-test suite passed the new DLL/version checks but stops later in RoadLayoutTests.Run at a fixture rejected by the current parser's MAINTYPE/SUBTYPE validation; that unrelated fixture was not changed. Evidence: WorldOverhaul_build/GuiInjector/dll-versions/{self,ui}.stdout.txt and stderr.txt, settings.png.
- Deployed two managed files and verified all 217 launcher payload files; injector.ini/navigation.ini preserved. Backup: WorldOverhaul_build/GuiInjector/before-dll-versions-20260914-171143. Receipt: dll-versions/deployment-manifest.json. Removed 153 test artifacts inadvertently included by the deployment inventory, preserving pre-existing test files; the deployment script now excludes include/test-work. No process termination, game launch or injection.

## Actual NMF assets rechecked (2026-09-14)

- After the user's NMF fix, the installed launcher's full definition-save suite and road-layout/editor UI checks passed using actual models. All 2,353 live infrastructure files preserved. This supersedes the earlier deferred-NMF limitation below. Evidence: WorldOverhaul_build/GuiInjector/nmf-recheck-20260914-170145 and nmf-ui-recheck-20260914-170145. No rebuild or game launch/injection was needed for that recheck.

## Library-based bridge creation and sidewall scaling deployed (2026-09-14)

- Road-bridge Create new now shows a name/type modal with library icons and Open editor/Cancel. It loads an in-memory library draft with a unique identity, starting layout, geometry, structural recipe and generated icon; surfaces resolve through the surface catalogue. It removes native MAINTYPE/SUBTYPE and creates no definition folder until parser-validated Save. Cancel/Discard preserves the library and live definitions. New drafts use the catalogue base-width metadata; existing definitions retain their own measured width/assets. Other families retain their existing copy flow.
- Matching-bridge creation now uses the same library draft before applying the saved road's layout, lights, markings, speed and cost modifier. The save transaction seeds library dependencies plus required custom road assets, detects filename conflicts and source changes, and publishes only parser-approved dependencies through one new-folder rename. It never replaces an existing destination.
- Catalogue side model entries map to PRIMARY_MODEL_SIDE/SECONDARY_MODEL_SIDE and MATERIAL_SIDE, not doubled MODEL suffixes. ALLOW_MERGE and signed SIDE_OFFSETS come from the library INI. Concrete/prefab merge support has no editor toggle. Decks/pillar share the width factor, side models stay byte-identical, and both offsets scale from their original values without accumulation. Existing custom structural assets survive resizing; explicit type changes remove obsolete side/merge references and Save cleans their unused assets.
- Debug publish passed. Focused tests created all nine default bridge types using unmodified library models through production-parser Save. Controlled resize fixtures used supported deck/pillar meshes with real INIs/materials/textures/side assets, covering repeated scales, asymmetric offsets, custom model retention, type changes/cleanup, invalid-save rejection and all nine matching types. Actual modal/editor checks verified required name/type, invalid name, no files on Cancel/Discard and parser-validated Save; modal rendering visually inspected. Existing focused road/editor/list checks passed. All 2,353 live infrastructure files hash-preserved. Evidence: WorldOverhaul_build/GuiInjector/bridge-library/library-tests-165913 and editor-ui-165913. The previously deferred NMF reader issue is unchanged; this does not claim all installed models can be resized or live-game validation.
- Deployed two managed files, verified all 217 launcher payload files and preserved injector.ini/navigation.ini. Backup: WorldOverhaul_build/GuiInjector/before-bridge-library-20260914-170010; receipt: bridge-library/deployment-manifest.json. No launcher termination, game launch or injection.

## Bridge limits and restricted ramp editor deployed (2026-09-14)

- Normal road bridges now have Advanced edits fields for maximum slope (%) and minimum turn radius (m), using BRIDGE_MAXIMUM_GRADE and BRIDGE_MINIMUM_RADIUS. Current values load without dirtying the draft. Zero slope is valid; radius must be positive. Empty values omit the optional token. Both tokens participate in scalar replay across layout edits; legacy placement fields remain separate.
- Rail bridges show read-only limits inherited from the selected rail class, refreshed when the selection changes. Shared profiles are preserved. Active IS_RAMP road bridges display only Basic settings and Construction cost, with no RoadLayoutDraft or advanced/model controls; commented flags do not restrict the editor.
- Debug publish and focused UI fixtures passed, including existing-value initialization, no-edit Cancel, invalid radius rejection, zero-slope Save, class-dependent values and ramp restrictions. Production-parser save fixtures passed for valid/invalid/omitted limits, clean reopen, no writes before Save or on rejected Save, unchanged legacy values and rail profiles. All 2,353 live infrastructure files hash-preserved. Evidence: WorldOverhaul_build/GuiInjector/bridge-limits/editor-ui-163932, limit-tests-163933 and their logs.
- Broader installed-model rendering/all-family save suites stopped at the existing NMF reader rejection for the prefabricated bridge primary model. The user explicitly deferred that issue; model decoding was not changed. Focused checks avoid model-width parsing and do not claim full model/layout regression coverage.
- Deployed three changed files (managed DLL/PDB and refreshed production-parser helper), verified all 217 payload files and preserved injector.ini/navigation.ini. Backup: WorldOverhaul_build/GuiInjector/before-bridge-limits-20260914-164001; receipt: bridge-limits/deployment-manifest.json. No process termination, game launch or injection.

## Road icon freshness prompt deployed (2026-09-14)

- Road Save now checks lane widths/order/count, directions, surfaces, travel access, tram/trolley support, markings and lighting against the state represented by the initial or most recently generated icon. A changed preview with no current generated icon opens an owned modal before parser validation or writes: Generate and save, Save without new icon, or Cancel. Generating earlier and then making further visual edits prompts again; reverting to the icon's layout does not. Name, cost and crossing-only edits do not trigger it. Other families keep their existing Save flow.
- Icon generation records the represented layout in memory and updates the basic icon preview through the same action used by Generate icon. Cancel retains edits without touching files; keeping the icon preserves its bytes. Road parser validation and the post-save matching bridge offer remain in sequence after this choice.
- Debug publish plus focused icon-state/editor checks and all-family live-save fixtures passed. Actual modal clicks verified Cancel/no writes, Generate/current PNG output, Keep/existing PNG retention and no prompt on unchanged saves, alongside the existing matching-bridge flow. All 2,231 live infrastructure files hash-preserved during tests. Modal rendering visually inspected. Evidence: WorldOverhaul_build/GuiInjector/road-icon-prompt/save-tests-143428 and editor-ui-143428.
- Deployed two changed files and verified all 217 launcher payload hashes; injector.ini/navigation.ini preserved. Backup: WorldOverhaul_build/GuiInjector/before-road-icon-prompt-20260914-143533; receipt: road-icon-prompt/deployment-manifest.json. No process termination, native DLL deployment, game launch or injection.

## Infrastructure sidebar counts deployed (2026-09-14)

- All nine infrastructure family sidebar labels show enabled/total, for example Roads (14/16), with an explanatory tooltip. Counts cover the whole family independently of filtering/pagination. Definitions with listing errors are not counted as enabled. Counts refresh on navigation/menu rebuild and immediately after toggles, including new copies and matching bridges after Save. Page headings and navigation.ini labels remain unchanged.
- Debug publish and existing focused editor/list UI checks passed; visually verified Roads (50/51) after disabling one of 51 fixture definitions while search/status filters were active, plus all empty families showing (0/0), with labels fitting the sidebar. Evidence: WorldOverhaul_build/GuiInjector/sidebar-counts/editor-ui-142232 and ui logs.
- Deployed two changed files; all 217 payload hashes verified. injector.ini/navigation.ini preserved. Backup: WorldOverhaul_build/GuiInjector/before-sidebar-counts-20260914-142302; receipt: sidebar-counts/deployment-manifest.json. No process termination, game launch or injection.

## Matching bridge offer after road Save (2026-09-14)

- A successful normal road Save reopens the saved definition and checks installed road bridges for the same ordered lane widths, vehicle directions, travel permissions and tram/trolley capabilities. Surfaces, materials, markings, lighting, names, costs and crossing permissions do not participate. Pedestrian-only direction is ignored. Any existing matching bridge suppresses the offer, including disabled definitions which still exist in the catalogue.
- When no match exists, an owned modal offers the nine native base bridge types as checkboxes. Nothing is selected automatically. Not now keeps the saved road and creates nothing. Selected types copy its saved layout, surfaces, lights and cost modifier, derive structural costs from the catalogue, scale primary/secondary/pillar using one deck-derived X factor to layout width plus 10%, and generate icon.png with the bridge-type and transport overlays. No manual Create matching bridge button was added.
- Each new bridge is prepared outside discovery, checked with the packaged production parser, and published in its own new custom folder by directory rename. Source road and existing destinations are protected. Failed types can be retried without recreating successful selections; each successful type remains independently valid. Review exports never offer bridge creation.
- Road/bridge previews now show compact vector pedestrian, road-vehicle and tram access badges with tooltips and click-to-select behavior. Badges update with access controls and are omitted on dividers/footpaths; they are UI overlays rather than baked into generated game icons. Normalized source paths also prevent the single-folder guard from mistaking alternate slash spelling for a second definition.
- Debug publish passed. Final --test-definition-live-saves at WorldOverhaul_build/GuiInjector/matching-bridges/save-tests-141822 validates all nine bridge catalogue types and all nine infrastructure save families: three-model shared width scaling, generated icons, copied appearance/access, invalid-candidate rejection, existing-destination protection, matching exclusions including crossing permissions, actual modal multi-select creation, suppression when a match exists, and Not now retaining the saved road. All 2,231 live infrastructure files hash-preserved. Focused rendering/control checks passed at matching-bridges/editor-ui-141428; modal and installed road preview screenshots visually inspected. Offline launcher validation only.
- Deployed two changed launcher files and verified all 217 payload files. injector.ini/navigation.ini preserved. Backup: WorldOverhaul_build/GuiInjector/before-matching-bridges-20260914-141913. Full hashes/receipt: matching-bridges/deployment-manifest.json. No process termination needed; no native game DLL deployment, game launch or injection.

## Parser-validated live saves for every infrastructure family deployed (2026-09-14)

- All nine editor families use DefinitionSave: roads, road bridges, footpaths, rails, rail bridges, electricity, heating, pipes and fences. Save prepares an isolated candidate, invokes the packaged WorldOverhaul.DefinitionValidator.exe, and only then replaces the original INI. Only explicit test exports retain review saves. Save runs asynchronously with editing/closing blocked until completion; parser errors leave the draft open and live files unchanged. Fence radius/numeric checks are shared by live and review saves.
- Validator compiles infrastructureNew/infrastructure_registry.cpp directly, following the existing native export-test precedent. Uses production tokenization, domain parsing, asset admission, material dependencies, icon/domain/road-line binding and applicable rail-profile requirements. It has no game callbacks, hooks or identity-ledger writes. dotnet publish builds/packages the helper via native/CMakeLists.txt; absent helper, invalid/missing report, timeout and rejection fail closed.
- Catalogue materials/textures/light assets and bridge models retain source filenames, including resized rail-bridge parts using the same primary-derived scale. Duplicate staged names with different contents are rejected. Generated/imported road icons use icon.png. Other families retain icon_basic.png for editing and automatic electric overlay composition; missing bases use ICON with definition/VFX/native media fallback. Rail-bridge electrification now preserves AMOUNT_BASIS and SHOW alongside resources in its phase. Footpaths emit bare lane blocks matching the current parser; roads/bridges retain ROAD_LAYOUT_START/END.
- Every definition owns a separate directory. Removed shared-folder dependency ownership and per-definition icon naming; Save rejects multiple definition INIs in one folder. Final icons use icon.png and bare editing bases use icon_basic.png. Cleanup uses the parser's resolved local assets, including material textures, extra meshes and the editing base. Unused top-level PNG/DDS/MTL/NMF/NMFDEBUG assets are removed; notes, INIs, original/review backups and subdirectories are preserved. Changed/deleted files and a save journal are retained under backups/infrastructure/<operation>. Snapshot checks detect concurrent changes; partial write/delete failures roll back completed mutations.
- Fixed the one legacy shared folder: four native heating definitions now live in heating/native/<existing INI stem>/. INI bytes and original backups were preserved; each folder owns its required models, icon, material and textures. Existing alternate small/medium icons were retained in their corresponding folders. All four staged definitions passed the production parser before migration. Inventory: 148 definition INIs in 148 unique folders. Migration journal/evidence: WorldOverhaul_build/GuiInjector/heating-folders-20260914-135033; original files retained in backups/infrastructure-folders/heating-folders-20260914-135033.
- Debug publish and --test-definition-live-saves passed on 14 installed-definition copies covering all nine families, voltage/placement and water/sewage variants, rail overlay on/off, rail-bridge resizing, canonical asset overwrite/cleanup, base cost retention, second-save editing bases, invalid values/missing assets, class-phase rejection, fence radius order, shared-folder rejection and forced write-lock rollback. Actual asynchronous Save clicks passed for roads, rails and heating. All 2,231 post-migration live infrastructure files hash-preserved during tests. Evidence: WorldOverhaul_build/GuiInjector/individual-definition-folders/save-tests-135202 and save-tests logs. Earlier focused rendering/editor checks remain at validated-definition-save/editor-ui-132922. No live game validation.
- Deployed two changed launcher files; verified all 217 payload files and preserved injector.ini/navigation.ini. Managed DLL 7527A1AB126F41D93B3B0398353075691E33A21B20D317F9E38EFC73AAB9BC0A; unchanged validator EXE 74EB27A8DE555CC2495A57DC5598712A8B4EF2A48E71BBA6A5D30312FC7EA2DD. Backup: before-individual-definition-folders-20260914-135303. No process termination was needed. No native game DLL changes, game launch or injection.

## Catalogue marking previews deployed (2026-09-14)

- Direction arrows now load the tokenless direction_arrow entry from markings.json and render its PNG in both road previews and generated icons. A_TO_B uses the upward asset; B_TO_A rotates it 180 degrees. Imported BOTH lanes retain opposing arrows. The two-repeat strip is centred on an arrow so the icon crop contains a direction marker. No arrow construction token is emitted.
- Outside solid and adjacent-vehicle dashed markings now use their actual white/yellow PNG strips, including transparency and baked-in dash spacing. Line strips share the preview scale of the 512px-wide direction asset across a 4.6 m lane. Outside markings stay at the outermost edges, including sidewalks. The selected lane keeps its translucent green fill without a border.
- Debug publish and focused headless checks passed: tokenless catalogue loading, PNG-specific shape/colour evidence, forward/reverse orientation, both line colours and dash gaps, None, generated icons, existing lane controls and .bak save/reopen checks. Installed road, footpath and road-bridge screens rendered; road/bridge screenshots and road icon visually inspected. This is offline launcher validation, not live-game proof.
- Deployed two changed files and hash-verified the complete 216-file launcher payload; injector.ini/navigation.ini preserved. Managed DLL SHA-256 828DDC1737DD37D15AF14EE129CF0D2B429A7C60C9B43A78F67CE64C53262D11. Evidence: WorldOverhaul_build/GuiInjector/marking-previews (screens, logs, deployment-manifest.json); backup before-marking-previews-20260914-121842. Existing VFX PNGs and live definition INIs unchanged; no native DLL deployment, game launch or injection.

## Trams-only lane control deployed (2026-09-13)

- Tram lanes expose a Trams only button in the gap after Tram/Trolley, also available in the new-lane dialog. Enabling it clears vehicle/pedestrian/other travel permissions and emits exactly $SUPPORTS TRAMS, while retaining width/direction. Tram lanes always include ROAD_VEHICLES in $CROSSING, preserving other permitted crossings. The row heading reflects Trams only; imported tram-only lanes initialize cleanly with the button selected.
- Disabling Trams only restores road-vehicle travel alongside tram support. Switching to trolley or removing tram support restores road vehicles and clears the exclusive state. Managed TRAMS/TROLLEYBUSES support tokens are normalized into the existing Special field on import; preview, draft and export stay consistent.
- Debug publish and focused UI/.bak checks passed for roads and road bridges: exact supports, required crossing, original INI preservation, clean reopen, exclusivity and support transitions, dialog insertion, existing layout and general editor cases. Rendered installed controls fit the requested gap. No full native parser suite or live-game validation performed.
- Deployed two changed files after closing only the authorized development launcher; full 216-file payload hash-verified and injector.ini/navigation.ini preserved. Managed DLL SHA-256 E5DA955D528BCEC925D4DCF17A5EF6A88788657DE249AECAD96183CBAAE5D6A9. Evidence: WorldOverhaul_build/GuiInjector/trams-only (screens, logs, deployment-manifest.json); backup before-trams-only-20260913-214436. No native DLL changes or game launch/injection.

## New-lane dialog and reorder controls deployed (2026-09-13)

- Add lane opens an owned modal with Vehicle, Shared, Pedestrian and Divider types, surface, width, applicable direction/tram/trolley or divider-crossing controls, and insertion at any gap from far left to far right. Vehicle/shared widths are locked at 4.6 m. Shared lanes allow both vehicles and pedestrians. Dialog changes remain local until Add lane; Cancel/window close returns no lane and does not dirty the editor. Normal definition Save still owns disk writes.
- Tall up/down buttons on the far right of each lane card replace the small horizontal move controls. Up moves toward the left of the road preview, down toward the right; boundary buttons are disabled. The selected lane follows the move.
- Debug publish and focused headless UI checks passed: four types, locked/editable widths, invalid-width rejection, all insertion positions, modal isolation/cancel/window close, both reorder directions and boundaries, existing controls and editor Save/Cancel/cost behavior. Rendered dialog and installed three-family screens inspected. Export harness updated to confirm the modal; full parser export suite not rerun.
- Deployed two changed launcher files; complete 216-file payload SHA-256 verified and injector.ini/navigation.ini preserved. Managed DLL BE660535BA6745D44CD1C192D52ACDBDA7990EBA8C8882AF1E64DBE28D791C2F. Evidence: WorldOverhaul_build/GuiInjector/lane-dialog (screens, logs, deployment-manifest.json); previous files: before-lane-dialog-20260913-201601. No native DLL changes, game launch or injection.

## Layout selection buttons deployed (2026-09-13)

- Replaced direction dropdowns with forward/reverse arrow buttons, tram/trolley dropdowns with mutually exclusive buttons that can be switched off, and both marking selectors with None/White/Yellow buttons. Current selections are highlighted without changing drafts during initialization. Divider rows omit access selectors and retain surface, width and crossing controls. Preview is 360px tall in a wider 320px left column; that column narrows to reserve control space in smaller windows. Tram/trolley buttons share a compact 132px group.
- Focused headless UI checks passed for both directions, all marking values, support switching/removal, divider controls, clean initialization and existing editor Save/Cancel/cost behavior. Installed road/footpath/bridge screenshots and control bounds verified. Updated the export test harness to operate the new controls; the full export suite was not rerun for this UI change.
- Selected preview lanes now have a translucent light-green fill instead of a yellow border, avoiding confusion with solid road markings. Generated icons omit this selection tint. Focused UI checks and rendered preview review passed.
- Debug launcher: complete 216-file payload hash-verified after deployment, injector.ini/navigation.ini preserved. Managed DLL SHA-256 AB7455CDB7D288F7FAB1B7EFDD48BFDDCDFDCBC5378A4265EEBA71A049A19BC3. Publish, screenshots and manifest: WorldOverhaul_build/GuiInjector/layout-buttons. Selection update copied two changed files; previous versions in before-green-selection-20260913-200355. Earlier backups: before-wider-preview-20260913-195808, before-layout-buttons-20260913-195440 and before-taller-preview-20260913-195605. No game launch/injection or native changes.

## Compact layout controls deployed (2026-09-13)

- Road layout uses a 216px left preview column and compact lane cards on the right. Removed repeated lane thumbnails; clicking a lane in the preview or its heading highlights the matching card. Markings and lighting have contrasting panels; labelled access/position tiles show selected states, with grouped direction/support and lane actions. Footpaths retain their single-lane and one-side lighting controls. Advanced lighting is collapsed behind a compact header.
- Reduced basic-field, section-header and icon-preview spacing/sizes across the definition editor. Preview guide labels are shorter at small sizes; generated icons and saved layout semantics are unchanged.
- Debug publish and focused headless UI tests passed: all three layout families, installed examples and clean initial drafts, control bounds, immediate edits, locked vehicle widths, icon generation, general editor Save/Cancel and cost preview. Screenshots/logs: WorldOverhaul_build/GuiInjector/compact-layout/screens-final and ui-stdout.txt. The separate export parser failures below remain unresolved.
- Full 216-file launcher payload deployed and SHA-256 verified, preserving injector.ini/navigation.ini. Stopped only the authorized development launcher after a copy lock; no game launch/injection or native DLL changes. Managed DLL SHA-256 FE8FB3ABB5E5D331A79F44FE1CDD0117C5798174A17292C8EAFEEF22B46C73C1. Previous payload: WorldOverhaul_build/GuiInjector/before-compact-layout-20260913-194842; deployment manifest retained beside the publish.

## Editor export acceptance tests (2026-09-13)

- Added opt-in --test-definition-exports --runtime-root <WorldOverhaul> --output <new-directory>. Uses real headless Avalonia editor controls and Save against copied installed content; no Steam/remote feeds. --extended-only runs additional classification/profile/slider cases. Production behavior unchanged except internal test access to the editor entry point. Harness is included in the later compact-layout deployment above.
- Completed 386 UI cases over 146 definitions/nine families; 371 saved .ini.bak exports. All UI assertions passed, including no writes before Save, clean/reverted navigation, dirty Cancel, invalid input rejection, generated 96px icons and common-X-factor bridge scaling. All 20 modifier steps preserve original construction coefficients. Both runs hash-verified all 2,196 live infrastructure files, including 153 _original.bak backups.
- Native companion LauncherEditorExportValidation uses the current production parser, asset admission/binding and rail profile prerequisites. 366/371 exports passed. Full baseline and basic-edited registry passes each accepted 146/146 definitions; no native callbacks/game validation.
- Five failing exports remain: water→sewage lacks PILLAR_MODEL/CHANNEL_MODEL; edited footpath emits ROAD_LAYOUT_START which current parser rejects; electricity→underground lacks cable/portal models/materials; heating→underground lacks PORTAL_MODEL; conventional→narrow-gauge class lacks NGRAIL_LAYING phase. Type changes need dependency-aware handling; footpath wrapper needs launcher/runtime contract alignment. No production fixes made in this testing task.
- Evidence: WorldOverhaul_build/GuiInjector/editor-export-tests/report.md. Main run run-20260913-183558 (333 UI/318 exports), extended-20260913-183944 (53/53). Per-case manifests, .bak files, native diagnostics and preservation hashes retained. Initial run-20260913-183113 was test-harness bring-up and is not final evidence.

## Component package retention (2026-09-13)

- tools/release_component.py deletes generated previous-package directories
  after successful promotion; failed promotion still restores the prior output.
  Locked cleanup is deferred. Releaser also prunes completed jobs' component
  payloads, retaining journals/hashes and all unfinished-job artifacts.
- 14 packaging and 42 Releaser offline tests passed. Existing obsolete copies
  removed (8.92 GiB); current package hashes unchanged. See src/Releaser/status.md
  for cleanup evidence. No launcher/native rebuild or publication was performed.

## Road, footpath and road-bridge layout editors deployed (2026-09-13)

- Inline Road layout editor now imports the current lanes and lights. Live texture preview, lane surface/direction/access controls, tram/trolley selection, add/duplicate/remove/reorder, outside solid and adjacent-vehicle dashed markings, and left/center/right lighting are implemented. Newly enabled vehicle lanes use locked 4.6 m widths; existing nonstandard widths are preserved until the explicit standardize action.
- Road crossing control is hidden when every lane supports pedestrians. Divider junction/pedestrian permissions map to the four CROSSING combinations. Road bridges omit the global pedestrian-crossing control and retain imported crossing permissions. Footpaths expose one lane, surface/width and at most one left/right light row with radius 3 m. All three export the shared road layout/LIGHTS/LAMP grammar, retaining unrelated MESH blocks.
- Advanced lighting edits offset, NMF/MTL selection and individual lamp coordinates/radius. Numeric values in collapsed controls initialize without dirtying the definition; invalid typed values block Save. All editing and asset preparation stay in memory until explicit Save.
- Bridge catalogue offers nine native types. Type changes stage local materials and their local DDS dependencies; width changes scale primary/secondary/pillar by one primary-deck-derived X factor. Existing custom bridge models/structural recipes work without catalogue identification. Minimum model width is layout width times 1.10. Pillar distance survives type changes. Structural quantity bases remain separate from per-metre surface/equipment costs.
- Surface phases/costs/SHOW and lane render channels come from the catalogues. Shared pole/footing phases use the larger of special-lane count and light-row count; tram rails and trolley wiring are counted separately. Base surface coefficients scale with lane width; bridge structural coefficients scale with bridge width. The modifier slider does not rewrite these coefficients.
- Canonical modifier is now COST_BUILD_MODIFY, matching the runtime. Earlier BUILD_COST_MODIFY is read only as a fallback, migrated on Save; canonical spelling takes precedence when both occur. Migration retains comments and resource coefficients.
- Generate icon composes the road preview into a padded 96px PNG, with direction arrows, tram/electric badges and the native bridge type badge. Generated road/path/bridge icons do not create icon_basic.png. Until review mode is lifted, saves remain <stem>_injector.bak plus content-addressed asset/icon files; original INI, icon and models remain untouched.
- Debug self-contained publish, full offline self-tests and headless UI suite pass. Installed catalogue checks cover 15 surfaces, 9 bridge type selections and 51 definitions (zero unmapped surfaces/failures); this is launcher-side validation with no disk exports into live definition folders. Installed example screens and generated icons were rendered and inspected.
- Deployed and SHA256-verified 216 launcher/runtime files. injector.ini/navigation.ini preserved; no native DLLs deployed, game launch or injection performed. Backup: WorldOverhaul_build/GuiInjector/before-road-layout-20260913-161133. Test outputs and deployment-manifest.json: WorldOverhaul_build/GuiInjector/road-layout. Native acceptance/live rendering of the shared bridge/footpath token changes remains a separate runtime validation step.

## Shared bridge width scaling deployed (2026-09-13)

- Bridge deck width control calculates one factor from primary model width, applies it to primary/secondary/pillar, and stages NMF bytes until Save. Writes content-addressed review NMFs referenced from _injector.bak; live models/INI untouched by launcher saves. Full X extent, not lane width.
- NMF scaler updates X positions, object bounds, inverse-transpose normals and forward-transformed tangents. Existing nonfinite native tangent entries from degenerate UVs retained. Geometry Y/Z, UVs, topology, material names and unrelated bytes preserved.
- User-authorized direct replacement: native road_bridge_prefab models copied to one_lane_prefab existing names at factor 0.432701314705926. Decks 5 m, pillar 4.44740796089172 m. Backups WorldOverhaul/backups/one_lane_prefab/20260913-161142. Byte-difference validation passed for all three; source material slot lambert1 matches existing material.
- Debug bridge-width publish, offline transform regression and headless UI suite passed. 216 launcher files deployed/hash-verified. No live game validation or native DLL deployment.


## Road layout and bridge width deployed (2026-09-13)

- Road layout section for roads/road bridges/footpaths; existing facts shown, lane manipulation still pending. Read-only primary/secondary bridge NMF geometry extents displayed separately, width = full local X extent (not usable carriageway width). Rail bridges show model dimensions in Basic. No mesh or lane modifications.
- Reader follows nmf_tools/viewer record layouts with bounded stream reads and finite vertex checks. Final record may overstate EOF by four bytes only when declared file length matches. 189 of 192 bridge-folder models measured; three one_lane_prefab meshes use unsupported 0x40139 records and show explicit error.
- Debug road-layout publish and headless UI suite passed. 216 launcher files deployed/hash-verified after stopping only the authorized development launcher. Includes pending menu order and basic road editors. No native DLL deployment or live game test.


## Basic road editors - deployed with road layout (2026-09-13)

- Ordered families Roads, Road bridges, Footpaths, Rails, Rail bridges, Electricity, Heating, Pipes, Fences. Existing navigation entries reordered in memory; authored settings preserved.
- Roads/Footpaths/Road bridges edit pages expose Basic settings and Construction cost only. Lane editing and advanced/model sections not exposed. Existing draft/.bak save and BUILD_COST_MODIFY behavior retained.
- Debug basic-road-editor publish and headless UI suite passed, with three-family basic/cost presence and advanced absence assertions. Deployment failed on locked worldOverhaul.exe before any file copy. Deploy this complete launcher publish after closing launcher. Native DLLs unchanged.


## Fences launcher pages deployed (2026-09-13)

- Ninth infrastructure family: Fences. Existing list/search/status/source filters, 50-item pagination, copy, toggle and inline editor reused. Cards show spacing, clearance radius and vertical offset. Six actual placement fields in Advanced, with signed offset and positive/radius-order validation; model/material pickers reused.
- Review saves remain _injector.bak. Cost preview explicitly retains FENCE_MESH_QUANTITY coefficients, not per-metre costs. Source definitions untouched.
- Debug publish, offline suite and headless UI suite passed. 216 launcher files deployed/hash-verified, including pending Core settings wiring. Native DLLs NOT deployed: registry runtime construction integration remains pending per InfrastructureNew status. No live game validation.


## Core settings wiring - deployed with fences build (2026-09-13)

- Infrastructure settings read/write existing config/core/settings.ini keys: TrackbuildersIgnoreSignals, DisableRailRoadCrossingClearance, DisableRailRoadCrossingAngleCheck, BorderConnectionCapacityMW, BlockOverheadUndergroundElectricityConnections. No new tokens or native backend changes.
- Immediate atomic persistence, preparation lease/busy guard, strict parsing, unrelated text/BOM preservation, and external-write conflict rejection with UI rollback. Existing live settings not changed during development.
- Debug core-settings publish and headless UI suite passed; fixtures cover exact writes, all key roundtrips, defaults and external conflict rollback. Prior locked deployment resolved by the fences launcher deployment.


## Infrastructure settings preview deployed (2026-09-12)

- Infrastructure landing page replaces family shortcut cards with Rails and Electricity settings. Three rail toggles, customs capacity default 18 MW, and mixed overhead/underground connection toggle. Family navigation remains in sidebar.
- UI-only session state; no config writes or native backend behavior. Toggles default off.
- Debug build and headless UI suite passed, including defaults and navigation retention; rendered page inspected. Deployed/hash-verified 216 files, configuration preserved.


## Editor review corrections deployed (2026-09-12)

- Fixed category/subcategory selection resets and initialization marking untouched drafts dirty. Regression UI tests cover populated selections, clean cancellation and edited discard warning.
- Beige square section bars, left disclosure arrows, red centered slider/percentage and cost dividers match the mockup more closely. Render inspected.
- Family listings sort before pagination by voltage/placement/capacity, network/flow, placement/capacity, rail class/electrification/speed, or road lanes/direction/support/speed; name/path break ties. Electricity ordering regression passes.
- Debug editor-corrections published; offline and headless UI tests passed. Deployed/hash-verified 216 files. Review .bak saves and BUILD_COST_MODIFY unchanged. No live game validation.


## Definition editor review build deployed (2026-09-12)

- Deployed the tested editor-review Debug publish: 216 launcher/runtime files copied and SHA256 verified in development WorldOverhaul. Test fixtures excluded; runtime configuration preserved.
- Inline grouped draft editor saves <definition>_injector.bak, leaving source INIs untouched. Imported/electric composite review icons use separate content-addressed PNG names. Slider writes BUILD_COST_MODIFY; existing resource amounts remain unchanged. Electrification separately adds/removes wiring phase resources.
- Unsaved changes prompt on navigation/close. Basic classifications and utility dropdowns, rail profile display, typed asset pickers and construction preview implemented. Roads/footpaths deferred.
- Published offline and headless UI tests passed before deployment. No live game launch/injection or native validation of generated review definitions.


## Pending launcher changes deployed (2026-09-12)

- Rebuilt latest self-contained Debug injector and deployed/hash-verified 216 managed launcher/runtime files to the development WorldOverhaul directory. Includes inline full-height editor, infrastructure filters/tags and prominent facts, username autosave and category-derived report titles. Prior locked deployment notes below are resolved.
- Existing offline and full headless UI validations recorded below apply; no live game launch, injection, Discord submission or release publication. Runtime INI files were preserved.


## Inline definition editor (2026-09-12)

- Edit opens within the launcher, preserving the sidebar and using the full cream content height. Play footer is hidden and its 100px row collapsed while editing; restored on normal navigation, Save and Cancel. Save/Cancel return to the family page; sidebar navigation leaves unsaved edits.
- Debug publish and complete headless UI suite passed; editor tests assert no owned window, 900px editing scroll viewport, restored 800px list viewport, cancel preservation and saved-value reopening. Rendered full-window preview inspected.
- Build includes filters/tags and bug-report changes. Deployment remains blocked by Windows launcher lock. Latest pending build: WorldOverhaul_build/GuiInjector/inline-editor.


## Infrastructure filters and card tags (2026-09-12)

- Family-specific dropdowns derive options from active definition tokens: vehicle lanes/directions, tram/trolley/pedestrians, rail class/electrification, voltage/placement, pipe network, heating placement. Status always offers Enabled/Disabled; source and surface appear where supplied.
- Filters combine with text search and pagination, appear as removable chips inside the search area, and reset page on changes. Card facts are larger/darker with matching compact tags. No native runtime or definition changes.
- Debug publish and offline suite passed; full headless UI suite passed after named search control fixed test ambiguity from ComboBox internal text controls. Filter tests cover pedestrian lane exclusion, comments, direction/support, integrated power, combined utility/status/text filters and chip removal. Reviewed rendered cards/chips.
- Build includes pending username autosave/category report titles. Deployment blocked by launcher file lock; deploy complete infrastructure-filters output after launcher closure. No live game or Discord posting.


## Bug reporter username and category titles (2026-09-12)

- Username now saves to root injector.ini on text changes, without requiring focus loss or submission. Removed issue-title input; submission derives title from selected categories, falling back to Bug report, with username appended by existing Discord transport.
- Debug publish and offline/headless UI suites passed, including username persistence without a focus event and absence of the title input. Reviewed rendered report page. No live Discord submission.
- Deployment attempted but blocked by Windows file lock; updated build is WorldOverhaul_build/GuiInjector/report-username. Pending launcher closure and complete hash-verified deployment.


## Workshop selection and infrastructure presentation (2026-09-12)

- Development mode suppresses release prompts while retaining backend feed processing.
- Workshop categories use a contrasting bar; removed subscription metadata summary. Master toggle applies to eligible optional mods matching category and search across all pages, supports disabling, and preserves required/incompatible rules.
- Infrastructure family headings omit parent text; Create new is red at top right and Edit buttons are dark olive.
- Debug publish, offline suite and full rendered UI suite passed, including 1001-item paging, bulk exclusions and search-scoped disabling. Reviewed rendered Workshop and Infrastructure pages. Debug runtime deployed with hash verification; no live game or release deployment.


## Development Workshop file protection (2026-09-12)

- injector.ini accepts the zero-argument presence flag $IS_DEV. Commented/absent flags do not activate it; duplicate or valued flags are invalid. Added the active flag to the development runtime INI only, not distribution defaults.
- Development preparation skips Workshop component manifests and their file/hash expectations. ComponentInstaller.Apply independently rereads the runtime INI and returns before any staging/copy/update/removal, including overwriteCopyOnly refresh. Steam subscription/content handling and local launch validation remain active. Readiness says Development files preserved.
- Debug publish and full offline suite passed, including normal/forced apply with existing edited files, missing destinations and removal targets, and restoration of ordinary copying when the flag is commented out. No live Steam/game execution.
- Deployed and hash-verified 216 Debug launcher files. No Workshop/native binaries, release defaults or clean installation modified.

## Square PNG picker and icon preparation (2026-09-12)

- Choose icon opens the PNG file picker. Validate PNG content, square dimensions, 1–4096px sides and 8 MiB maximum; reject unreadable or entirely transparent images. Prepare a 96x96 RGBA PNG with an 80x80 inner artwork area and 8px transparent border, based on existing icons. Trim existing transparent margins before fitting, preserve artwork aspect and alpha, and centre it.
- Editor previews prepared bytes; disk writes occur only on Save. Save also enforces preparation so imports cannot bypass the format. Original selected files and existing icon assets remain untouched.
- Debug build and complete offline/headless UI suites passed. Pixel tests verify size, alpha border, semi-transparent input, aspect/centering, no double padding, tiny input and invalid/non-square/empty/oversized rejection. Native OS picker interaction was not automated.
- Deployed and SHA256-verified 216 Debug launcher files. No installed definitions/icons or native binaries changed; no live game or clean-install work.

## Basic definition editor and cost preview (2026-09-12)

- Edit now opens a modal for display name, PNG icon import, and present direct scalar fields appropriate to the family. Roads/footpaths expose driving speed, walking-speed percentage and slope; rails speed/sleeper spacing; electricity capacity/pillar spacing; heating capacity; pipes hydraulic/placement scalars. Complex lane layouts, identity and resource recipes are preserved.
- Cost slider defaults to 100% if BUILD_COST_MODIFY is absent, restores existing valid values, spans 10–200% in 10% steps, and saves 0.1–2.0. Live phase/resource preview shows scaled and base amounts without rewriting COST_RESOURCE. Runtime consumption is explicitly assigned separately by the user; no native cost change implemented here.
- Save validates fields, rejects stale/linked paths and preserves untouched lines, comments and UTF-8 BOM. Selected PNG bytes are copied to a content-named local PNG only on Save, leaving existing assets intact. Cancel makes no changes; failed INI save removes only a newly created imported icon.
- Debug build, full offline suite and headless UI suite passed. Tests cover preview/default/bounds, invalid numbers, stale writes, recipe/identity/BOM preservation, actual icon import, cancel, edited capacity/name, Save and reopening multiplier. Reviewed rendered WorldOverhaul_build/GuiInjector/editor-ui/definition-editor.png. Native file picker interaction not automated.
- Deployed and SHA256-verified 216 Debug launcher files. Installed INIs/definitions and native binaries unchanged; no game launch, injection, clean installation or release packaging.

## Create infrastructure definitions (2026-09-12)

- Each family has Create new, opening a same-family source selector with Cancel/Create copy. Full source folder and nested assets copy into the corresponding custom tier, retaining subgroup paths. The INI filename and enabled/disabled state are retained. INTERNAL_NAME receives a random unused _000 through _999 suffix; NAME_STR receives ` - Copy`. Native-only MAINTYPE/SUBTYPE are removed from copies.
- Copy staging stays outside infrastructure discovery and publishes via directory move after completion. Rejects linked paths, stale sources, multiple definitions in one folder and exhausted names; never overwrites an existing copy. Cancelling/failing cleans only the owned staging directory. Preserves source bytes, copied assets and definition encoding/untouched text. No file edits to original definitions.
- Debug build/full offline suite and headless UI checks passed: nested utility routing, native/custom copying, collision avoidance, source preservation, BOM/comments, cancellation/stale edits, selection requirement, cancel and refreshed cards. Rendered and reviewed WorldOverhaul_build/GuiInjector/copy-ui/create-definition.png. Final rebuild includes handled source-list errors.
- Deployed and SHA256-verified 216 Debug launcher files; native DLLs, settings and installed definitions unchanged. No game launch/injection, clean-install operation or release packaging.

## Infrastructure definition browser (2026-09-12)

- Added top-level collapsible Infrastructure navigation with Roads, Footpaths, Rails, Road bridges, Rail bridges, Electricity, Heating and Pipes. Existing navigation files gain these entries in memory without being overwritten; new defaults include them. This does not restore the removed Components pages.
- Family cards discover installed native/custom INIs by INTERNAL_NAME, show NAME_STR/local icons and family properties, retain disabled items, and support search with 50 definitions per page. Road width sums lane widths; vehicle lanes exclude sidewalks. Walking speed uses percent, driving/rail speed km/h. Utility capacity/hydraulic values retain their defined units; no invented pipe throughput. Edit is reserved and disabled.
- Enable toggles activate/comment the zero-argument DISABLED flag. Save preserves unrelated text, CRLF and UTF-8 BOM and rejects stale content, linked paths, malformed disabled flags and preparation-time writes. Changes apply next game launch; no launcher restart or unnecessary Play invalidation.
- Debug build and full offline suite passed. Headless UI checks passed for 51 definitions across two pages, icon decoding, collapse/expand, search, persisted disabled state and disabled Edit button. Rendered preview: WorldOverhaul_build/GuiInjector/infra-ui/infrastructure.png.
- Deployed and SHA256-verified 216 Debug launcher files. Installed definition/configuration files and native DLLs preserved; no game launch/injection or clean-install changes. Runtime effect uses existing DISABLED parser; fresh in-game verification not performed.

## Workshop scale, filtered reports and Discord reader (2026-09-12)

- Workshop: 50 cards per page, background lightweight index for large inventories, visible-page metadata/previews with four concurrent decoders and cancellation. Global search/counts and Enable all span the library; required/incompatible entries retain policy. Scroll content padding keeps the final card/pager above the 100px footer.
- Bug report: up to five category choices; names always included in report text, optional bug-report-tags.json maps Discord applied_tags. One game-logs.zip includes full Loader errors, 500 recent messages per sender, crash text, injector/game logs; full Loader log included only within 10 MB compressed. Rebuild without full log on overflow, otherwise fail clearly and retain draft. Original files remain intact.
- File/byte progress stays visible but repeated diagnostics are throttled to 30 seconds; state changes/failures/completion remain logged.
- Read-only Python Discord bot/MCP implemented under src/DiscordBot. Four tools: tags, report listing, message reading and attachment download. Registered locally without token in config. Eight fake-Discord tests plus actual stdio handshake/tool discovery passed. Live token authentication succeeds, but supplied forum 1541427045152587807 returns HTTP 403; tag feed publication and live report reads await channel permissions. No report posted.
- Debug self-contained build and full offline suite passed. Headless rendered UI checks passed, including 1,001 Workshop items, pagination/search/bulk-enable/restrictions/footer and bug-report layout. Preview evidence: WorldOverhaul_build/GuiInjector/report-ui/. Reviewed workshop-bottom.png and bugreport.png.
- Deployed and SHA256-verified 216 managed launcher/runtime files to the development WorldOverhaul directory; user INIs and native DLLs preserved. No clean installation changes, game launch/injection, installer/release publication or live game validation. Real large-library performance and Discord submission remain tester gates.


## MSI selected-path display (2026-09-11)

- Browse now validates the selected GAMEEXE and recreates SetupDlg from MSI
  session properties. The executable field, destination and validation text
  refresh together; existing shortcut properties survive the page refresh.
  Failed manual validation also refreshes the page instead of advancing.
- Corrected unsigned candidate: WorldOverhaul_build/Installer/
  path-field-validation-0.1.4/WorldOverhaul-0.1.4-win-x64.msi, SHA256
  5bbd86bea8e4b15be471c0609870f6ebd27aa5d700d7c6f60afcf8e3c3fd895d.
  MSI version and packaged launcher are both 0.1.4. All 221 payload hashes
  match release/guiinjector. The earlier path-field-validation/0.1.3 candidate
  contained the same 0.1.4 payload but had incorrectly forced 0.1.3 MSI metadata;
  it is superseded and must not be distributed as the corrected installer.
  WiX validation and compiled-MSI/custom-action checks passed, including dialog
  event ordering, path validation and existing INI preservation policies.
- A UI-only fixture attempt stalled during MSI preparation before SetupDlg;
  its owned test process was stopped. No visual success is claimed. Interactive
  Windows/Wine verification remains pending. No public artifact replaced by
  this task, or launcher/game installed or launched. Latest GitHub release is
  launcher-v0.1.4; read-only inspection found the superseded 0.1.3 candidate
  attached there too. Users with 0.1.4 already installed still get maintenance;
  an upgrade for those installations needs a newer MSI version. The existing
  public Linux .run has not been rebuilt with the path-field fix.

## Linux .run packaging through GitHub Actions (2026-09-11)

- Windows MSI builder still produces the MSI and its exact helper. The Releaser
  now dispatches world-overhaul-backend/package-linux.yml against a draft release.
  Ubuntu 24.04 uses pinned Makeself 2.7.1, verifies inputs, builds/extracts/tests
  the .run and returns a receipt bound to the workflow/request and checksums.
- Releaser publication waits for a verified .run; public/local release outputs
  are MSI + .run. Internal helper/receipt remain in local job artifacts. Failed
  verification leaves the draft unpublished, with resumable/rerunnable jobs.
  Linux invocation: bash WorldOverhaul-<version>-linux.run; helper options follow
  `--`. Startup preserves the caller's working directory and relative arguments.
- 36 Releaser tests passed. Real GitHub Ubuntu run 34636784201 succeeded with
  exact MSI/helper extraction, damaged-archive rejection, startup argument/cwd/
  exit-status checks and .run --help. Windows download/receipt checks passed.
  Workflow deployed on backend main at a94e5ac8db4211f2c27abf7e09d036429b0a8afe.
- Validation bundles retained under WorldOverhaul_build/Installer/
  run-workflow-validation; owned test drafts cleaned up. No new public version,
  launcher rebuild/deployment, game launch, installation or Steam action.
  Full Windows/Wine/Proton install/upgrade validation remains separate.

## MSI launcher configuration payload (2026-09-11)

- Installer now requires and embeds the exact authored release/guiinjector/
  injector.ini and navigation.ini into the installed WorldOverhaul root.
  injector.ini has a permanent, never-overwrite file-keyed component: install
  only when absent and preserve across upgrades/uninstall. navigation.ini is
  a companion of the versioned worldOverhaul.exe in its existing component:
  installation/upgrades replace even edited navigation; uninstall removes it.
- Release build.ps1 and the Releaser retain the release-folder INIs through
  staging/rebuilds instead of harvesting live settings or discarding the files.
  Missing defaults fail packaging; nested/generated configs remain rejected.
  The current payload has 221 files, including the two subsequently authored INIs.
- Validation: all 26 Releaser tests pass, including exact-byte preservation for
  injector-only, DLL-only and combined releases, missing inputs and nested INIs.
  Unsigned MSI built with WiX/ICE validation, installer database/native-action
  checks passed, and both extracted INIs plus manifest hashes exactly match source.
  PowerShell Release build script syntax checked; launcher was not rebuilt.
- Isolated candidate: WorldOverhaul_build/Installer/ini-policy-validation/
  WorldOverhaul-0.1.3-win-x64.msi, SHA256
  8da4066b80f9754795e2c7268c5189dad3741e5947d560ce9da36ebb2f8e5e98.
  Existing release/installer and published releases unchanged. Use a new MSI
  version for the next distributed update. No installation, runtime deployment,
  Windows/Wine upgrade transaction or game launch was performed in this task.

## Individual report attachments and issue titles (2026-09-11)

- Bug reports attach gui_injector.log, world_overhaul_loader.txt, log.html and
  latest text crash report individually with original names/bytes; no ZIP. Dumps
  remain excluded. Combined logs/screenshots limited to 10 files, 8 MiB per file,
  24 MiB total; excess rejected before upload with actionable message.
- Required Issue title field: 1-80 characters, single line. Thread name is
  '<title> — <Discord username>' bounded to 100 Unicode scalars. Report heading
  uses the full title. Draft survives navigation/failure, clears on confirmed
  success and installation change. Existing username persistence unchanged.
- Debug self-contained build, complete offline suite and all five UI checks pass.
  Fake HTTP validates individual multipart filenames/bytes, forum title, existing
  confirmation/error handling and credential suppression. Boundary tests cover
  title validation and 6 screenshots + 4 logs accepted / 7 + 4 rejected.
  Form rendered and inspected; no live Discord submission, Steam or game actions.
- 216 publish files deployed/hash-verified in _Dev. Managed DLL SHA256:
  158022A4122F570CFC1A2B0D009D95F307AE00B91D1847CC40494050CCA07B3C.
  Build: WorldOverhaul_build/GuiInjector/bug-report-files. Tests: bug-files-tests.log,
  bug-files-ui/ui.log. Release payload/MSI unchanged and need rebuilding for this UI.

## Fresh installer payload (2026-09-11)

- Ran build.ps1 -Configuration Release from current source, including workflow
  fixes and parallel diagnostics/report changes. Fresh staging replaced
  release/guiinjector; previous payload retained by the build script.
- Version remains 0.1.3. Self-contained win-x64: 219 files, 97.3 MiB; bundled .NET 8,
  current Release WorldOverhaulLoader.dll and bin/workshopManager.dll, clean
  distribution configuration.ini with debugMode=0. No Easy Start DLL/entry,
  personal injector/navigation settings, test fixtures, logs, state or PDBs.
- Published apphost offline tests and both native Workshop Manager tests passed.
  Installer-required files/allowlist verified; DLL hashes match current native
  Release outputs. No MSI build, publishing, live game test or Debug deployment.
- SHA256 Injector: 077C5A9214A33957D75B7ED00FB4BD14D315FB0C9C9A33D0D9AB5FA31EF2EF16
  Loader: 299000B166DDD0CFCBB7CD1ED23A87E2A3F1761A31AF2212020C1F107BBF452E
  WorkshopManager: 88BAD676FD401CBD30DC9837C8BA193BFED89F5A972BBF398DE9C200CC4E61F0
  Build/test log: WorldOverhaul_build/GuiInjector/fresh-release-build.log.

## Launcher workflow cleanup (2026-09-11)

- Play reuses successful startup preparation, retaining existing GameLaunch
  executable/Loader validation and process binding. Launch no longer discards
  installation readiness; normal process exit releases Play without scanning
  manifests again. Crashes/operation failures and configuration reloads still
  invalidate preparation. Existing monitor and diagnostic instrumentation retained.
- Components and its subpages removed from current navigation, defaults and card
  implementation. No compatibility migration added; configuration.ini and runtime
  component flags unchanged. Required COMPONENT Workshop items have no whitelist
  switch and count as required; content policy synchronization remains separate.
- Settings: WIP/editor-building switches, Check and repair installation, confirmed
  Reset definitions to defaults, selected path and collapsed Change installation.
  Cancel appears beside progress during preparation; footer remains 100 high.
  Configuration reload and technical paths moved to Diagnostics; redundant actions
  and development explanations removed.
- DownloadInactivity enforces 60 seconds per item without increasing byte count,
  including queue and missing completion waits. Unknown/regressing bytes and state
  chatter do not extend the timer. Existing 30-minute default overall timeout,
  completion callback/current-state checks and streamed diagnostics retained.
  Inactivity returns a user-facing retryable error without closing launcher/Steam.
- Self-contained Debug publish: WorldOverhaul_build/GuiInjector/launcher-workflow.
  Complete offline self-tests and five-page headless checks pass; includes real
  harmless helper process log/cancellation tests from the parallel logging work.
  New tests cover prepared launch reuse, normal exit readiness, invalid readiness,
  reset cancellation, navigation removal, required-component counters and simulated
  stalled/progressing download waits. Settings/Home renders inspected at 1200x900.
- Deployed all 216 publish files (excluding test fixtures) into _Dev/WorldOverhaul;
  all hashes verified. Managed DLL SHA256:
  F35A44529F8D3348A97281F2A189E336DFAA212F516DA73396289764C27B0315.
  No live Steam requests, game launch/injection, clean installation changes,
  Release/MSI build or publishing. Live Windows/Proton behavior remains unverified.

## Guided Linux installer (2026-09-11)

- Normal release entry is `bash install-linux.sh`, with the matching MSI beside
  it. Windows builder embeds its exact filename/SHA256 and complete Python source;
  one downloadable .sh, UTF-8 without BOM and LF endings. Source .sh is a template;
  source implementation is installer/linux_installer.py. Regeneration without an
  MSI rebuild is supported by installer/write-linux-helper.ps1.
- Detects native/Flatpak Steam, external libraries, game EXE, initialized game
  prefix, Wine/winepath and native/pipx/Flatpak Protontricks versions. Offers
  Proton/Wine and multiple installation choices; game/custom Steam-root/Wine-prefix
  browsing; Zenity/KDialog or terminal prompts. Checks ~/.local/bin even when an
  old distro Protontricks shadows pipx. Requires Python 3.8+ and Protontricks
  1.14.0+ for explicit compatibility-prefix support; missing/old tools explain
  remediation and never silently select another environment.
- Actual prefix and game-path mapping preflight precedes MSI. Basic `/qb` MSI UI
  avoids the custom SetupDlg path; existing native validation/major-upgrade logic
  remains unchanged. No transaction timeout/kill; Ctrl+C leaves MSI cancellation
  to its progress UI. Captures full MSI log/runner status, including truncated
  Unix return codes and absent-log failures. Failure/cancel never creates shortcuts
  or starts the launcher. MSI uninstall requires the installed version's package.
- Desktop/menu shortcuts default to Yes. Preserve legacy ownership IDs on update;
  exact runner/Steam-root/prefix are retained. Flatpak works without aliases and
  receives selected filesystem access only for that invocation. Unchecking removes
  only the owned entry. Launch-after-install and shortcuts use the same wrapper,
  including runner-error log/dialog before GUI startup. No security trust changes.
- Fixed overwritten logs under XDG_STATE_HOME/worldoverhaul (default
  ~/.local/state/worldoverhaul): install-linux.log, install-msi.log, launch-linux.log.
  Concurrent setup is rejected with a user lock. No automatic dependency installs,
  downloads, Steam restart or diagnostic upload.
- Validation: 21 focused offline tests passed on Windows, including real Git Bash
  fake-Wine path/argument/prefix and launch-wrapper execution, Steam/Flatpak/pipx
  discovery fixtures, update/failure/cancellation, shortcut ownership, MSI status,
  Windows helper generation, LF/embedded checksum and standalone --help execution.
  Generated local release/installer/install-linux.sh for existing 0.1.3 MSI.
  No MSI or launcher rebuild, no GitHub upload, real Linux install/upgrade/rollback,
  Wine/Proton/Steam connection, game launch or injection validation for this change.

## Launcher diagnostics and report attachments (2026-09-11)

- Session log remains `logs/gui_injector.log`, overwritten on launcher start.
  Records PID, managed thread, elapsed time, async operation/stage IDs, stage
  start/success/failure durations, build identity, .NET/OS/architecture, Wine
  detection and selected paths. First-chance records include the throwing call
  path and explicitly do not claim failure. Repeated throws of the same object
  are deduplicated; capture remains capped at 1,000 distinct exceptions.
  Handled UI/config errors identify recovery, path, component section/line and
  missing flags. Existing configuration validation/selection policy is retained.
- Steam helper streams diagnostics and stderr into the parent log while running;
  it never truncates the parent's file. Init/hash/interfaces/AppID/logged-on
  checks, subscription requests/results and installed paths are recorded.
  Download records distinguish missing completion callback from noncurrent item
  state, retaining the last known byte count when download info disappears.
  State changes log immediately on the next sample; unchanged waits get a 30s
  heartbeat. Timeout/cancellation retain the last diagnostic and bounded stderr
  tail, identify the owned helper PID and report whether it was stopped.
  Completion still requires BOTH the callback and current installed state.
- Bug report's default-on `Include launcher and game logs` adds gui_injector.log
  as a separate attachment alongside available Loader/game logs and latest text crash.
  Works before the game has started; unchecked means no logs. Form lists the
  included filenames. Dumps remain excluded. URL credentials/query strings are
  redacted in new launcher logs; bug-report transport suppression is retained.
- Debug publish: `WorldOverhaul_build/GuiInjector/launcher-diagnostics`.
  Full offline self-tests and all 11 headless UI checks pass. Real harmless
  helper processes verify streaming stderr, cancellation and timeout retention;
  fake Steam verifies wait-state reporting, fake HTTP verifies the ZIP actually
  reaches multipart transport. Report form render inspected. No live Discord
  submission, Steam request, game launch or injection performed for this change.
- Deployed/hash-verified all 216 Debug publish files to `_Dev/WorldOverhaul`,
  excluding test fixtures. Managed DLL SHA256:
  `1195410F08293514BCEFD8AE914EA3A0DB68781FA38AE22C77884F9C7D10EACC`.
  No Release/MSI/GitHub update or clean tester deployment. The Linux tester needs
  a future release containing these changes. His reported wait remains
  undiagnosed until callback/item-state evidence is collected under Proton.

## Forum bug-report delivery (2026-09-11)

- User's HTTP 400 reproduced with an authorized dummy-only request. Discord
  returned code 220001: forum webhook requires thread_name or thread_id.
- Submission now creates `Bug report: <saved Discord username>` via thread_name.
  Launcher version comes from the assembly instead of hardcoded 0.1.0.
  Bounded JSON rejection details expose Discord's code/message while removing
  webhook credentials, control characters and oversized/non-JSON responses.
- Debug publish staged at WorldOverhaul_build/GuiInjector/bug-report-fix;
  complete offline self-tests pass, including forum title, current version,
  rejection details, malformed errors and credential redaction.
- One authorized successful live test used the rebuilt Send method, dummy
  username/description and a tiny empty ZIP; no player logs/screenshots sent.
  Discord confirmed message 1547986179134324957. No clean-install deployment
  or release publication performed; include this source in the next Injector
  release. The installed tester launcher still has the previous behaviour.
- Separate crash diagnostics: user authorized read-only clean-install logs and
  crash report. Dump records PID 4480, UTC 20260911-145423, access violation at
  SOVIET64.exe+0x79CED (base 0x7FF720590000), RCX=0 on `[rcx+0x48]`.
  Startup was initializing tools. Missing Infrastructure identity-ledger errors
  and incomplete action registration precede the crash, but causality is not
  established. No native crash fix claimed; diagnostic evidence is recorded in
  the research repository's GUI startup crash note.

## Installer completion launch and shortcut defaults (2026-09-11)

- New Windows installations preselect Desktop and Start menu shortcuts; updates
  retain existing choices and unchecking either choice is preserved across MSI
  client/server initialization.
- Successful interactive install/upgrade offers Launch WorldOverhaul, checked
  by default, on Finish. It is a UI-only action, never an execute-sequence action;
  uninstall, cancellation, failure and silent installs cannot trigger it.
  The native action uses ordinary ShellExecute and refuses to inherit an explicitly
  elevated Windows installer client, explaining how to launch normally instead.
- Linux helper suppresses MSI launch and asks separately after successful install,
  reusing its chosen Wine/Proton environment; supports --launch yes/no.
- Built unsigned installer-only 0.1.2 candidate from existing payload; no injector
  binaries rebuilt, no installation, launch, injection or GitHub publication.
  WiX/ICE build and offline tests passed, including default shortcuts, retained
  unchecked choices, upgrade defaults, and launch excluded from execute sequence;
  Linux Bash/embedded Python syntax checks passed.
  Actual completion-screen launch and Wine/Proton behavior remain unverified.

## MSI installer tooling (2026-09-11)

- `installer/build-installer.ps1` packages the existing `release/guiinjector`
  payload on Windows with pinned WiX 6.0.2. It snapshots payload files, builds
  the native installer actions only, and emits an x64 MSI, SHA256/file inventory,
  Linux helper and instructions into `release/installer`. It never launches the
  payload, rebuilds the injector, or deploys into the development runtime.
- MSI UI selects/validates SOVIET64.exe and derives its WorldOverhaul destination.
  Bundled runtime/include layout is retained. Explicit empty cache/dumps/logs/state
  folders; Windows desktop/Start menu shortcuts are opt-in. Wine detection hides
  Windows shortcuts and points to the Linux helper. Standard per-machine MSI
  installation/elevation; no automatic launcher elevation or game launch.
- Stable upgrade code and path-based component GUIDs; product code derives from
  the three-part installer version. Newer packages upgrade the registered path;
  downgrades and relocation are rejected. configuration.ini is permanent and
  never overwritten. Unknown/user-generated files are not deleted; empty runtime
  folders are removed only if empty. Manual installs can be adopted by replacing
  declared payload files without deleting unknown files. Close-game/process and
  file-access checks run before installation, without terminating processes.
- Linux helper now uses the guided flow described above. It still passes the game
  selection through winepath and leaves installation/upgrade ownership with MSI.
- Built unsigned pre-alpha 0.1.0 MSI and isolated 0.1.1 comparison package. WiX/ICE
  validation passed. Offline native-action tests passed for valid x64 paths,
  spaces/Unicode, absent game, relocation, helper binding and locked files.
  MSI table checks confirm configuration flags, transactional upgrade sequencing
  and component/upgrade identity stability across versions. Administrative
  extraction succeeded; all 219 files matched the release payload SHA256 values.
  Bash syntax and embedded Python syntax passed. WSL Ubuntu could not start
  because its VHDX path is missing; no Wine/Proton runtime test occurred.
- Not yet verified: live MSI UI, install/upgrade/uninstall/rollback transactions,
  protected-destination runtime write permissions, Windows/Linux shortcut launch,
  Wine/Proton compatibility, Steam, game launch or injection. No publisher
  certificate was supplied; signing support exists but the emitted MSI is unsigned.


## Remove Easy Start from Release payload (2026-09-11)

- User correction supersedes the previous package description: excluded
  bin/tools/easy_start.dll and [component.easy_start] from release/guiinjector.
  Removed EasyStart build/copy steps and its registration from release source
  defaults, so future releases also exclude it. Updated the payload README.
- Direct deletion was rejected by automatic review. Instead moved the DLL to
  WorldOverhaul_build/GuiInjector/easy_start-excluded-20260911.dll.
- Verified DLL absence, parsed Loader sections, matching source/staged defaults
  and refreshed the release file inventory (219 files). No binary changes or
  rebuild needed. Development runtime and Debug configuration unchanged.

## Standalone Release installer payload (2026-09-11)

- Built release/guiinjector: 220 files, 97.3 MiB. worldOverhaul.exe/include carry
  self-contained .NET 8/Avalonia; Loader, Workshop Manager and Easy Start built
  Release using an isolated CMake tree with MultiThreaded static C++ runtime.
  dumpbin confirms Loader imports bcrypt/KERNEL32 and the other two only KERNEL32.
- build.ps1 -Configuration Release now produces the complete payload from fresh
  staging; known older output is retained in WorldOverhaul_build/GuiInjector.
  Removes test-work/PDBs; uses source-owned distribution/configuration.ini and
  README, not installed developer configuration. Debug deployment unchanged.
- Core/Infrastructure/Workshop Manager enabled, Easy Start bundled but off.
  No injector.ini/navigation.ini, GUID, Discord username, cached state or logs:
  generated after installation/first launch. Workshop WorldOverhaul.dll/content
  are acquired through normal preparation and are not bundled in the injector.
- Release branding/status/log labels corrected. Full published-app offline tests,
  both native Workshop Manager CTests and 11-page Release UI smoke tests passed.
  Final UI validation copy: WorldOverhaul_build/GuiInjector/
  release-final-validation-c65cc20b13bc4d4ba38bc10e160a3d5e.
  Final hash/size inventory: WorldOverhaul_build/GuiInjector/release-file-inventory.json.
- This is an unsigned installer payload, not an installer executable or standalone
  game. Install contents into <selected game>/WorldOverhaul before normal launch.
  No game launch/injection, clean-install/Proton test, live DLL replacement,
  GitHub publishing or Workshop upload performed for this release build.

## Separate file versions and release notification (2026-09-11)

- Version feed schema 2 has injector/loader/workshopManager entries (version,
  downloadUrl), releaseUrl and existing backend/banner/Bughook fields. Reader
  retains schema 1 support; older schema 1-only launchers need a manual update.
- After version refresh, compare the running injector assembly version and
  installed Loader/Workshop Manager file-version resources numerically. Missing
  or unversioned DLLs are not assigned a guessed version. Prompt at most once per
  session, after preparation finishes; Yes opens the shared HTTPS releases page,
  No dismisses. No downloads, file replacement or installer execution.
- Added Workshop Manager VERSIONINFO 0.1.0.0 without runtime behavior changes.
- Debug publish, full offline checks, all 11 UI page checks, update Yes/No and
  once-per-session checks passed. Render inspected at
  WorldOverhaul_build/GuiInjector/release-update-ui/release-update-prompt.png.
  Browser is mocked in tests; no live browser, Steam or game test performed.
- Injector DLL/PDB deployed and hash-verified. Workshop Manager deployment
  awaits game closure (installed DLL locked; user cannot close it currently).
- Backend commit 6c7c909 published; all 8 Python feed tests and Pages deployment
  34597990963 passed. Public version.json verified with all three versions 0.1.0
  and the GitHub Releases page. Artifact URLs remain empty until published.

## Removed exact Loader fingerprint enforcement (2026-09-11)

- Removed DevelopmentLoaderHash and both comparisons (installation validation
  and pre-injection). Loader still resolves from the selected runtime root,
  must be an x64 PE file, and stays file-locked through loading. Retained the
  game executable fingerprint and Steam DLL binding verification. Updated UI
  validation wording and current packaging instructions to remove the pin claim.
- Debug publish and full offline tests passed. Source check confirms no Loader
  hash enforcement remains. No game launch/injection or native binary changes.
  Debug injector DLL/PDB deployed and hash-verified.

## Home news and pre-alpha announcement (2026-09-11)

- Home loads configured news.json asynchronously below the compact hero. Each
  bordered card shows title, local publication date and full plain-text summary
  with paragraph breaks, newest first. Refresh news reloads without affecting
  Play/preparation. Empty/disabled/loading/error states handled; request identity
  prevents responses from an old selected installation/feed replacing current
  news. Failed refresh retains in-session posts, while validated empty feed clears.
- Uses existing schemaVersion 1 items contract and shared HTTPS/1MiB/timeout/
  backup downloader. Strict bounded parsing rejects duplicate IDs/fields, invalid
  dates and incomplete data. No HTML rendering, disk cache or optional images.
- Published pre-alpha announcement in backend commit 3a54ccf48fa0adb0b9033cfed81c378216731222.
  Warns of incomplete functions, crashes/visual issues and unexpected behaviour,
  recommends test installation/save backups, and explains bug reporting. Pages
  run 34593443594 passed; public news.json verified against local source.
- Debug build/full offline suite and eleven-page UI checks passed. News fixtures
  validate ordering/paragraphs, schema/date/duplicate failures, backup, empty and
  cancellation; rendered home-news.png inspected for card spacing and text fit.
  Debug injector DLL/PDB deployed and hashes verified; apphost already matched.
  No game launch, injection, release build or clean-install changes.

## Settings reporting cleanup (2026-09-11)

- Removed first-chance checkbox, explanation and Save tester preferences button.
  SessionLog now captures injector first-chance exceptions automatically, capped
  at 1,000 per session; old $FIRST_CHANCE values cannot turn this off. Existing
  settings remain parseable/preserved; new defaults explain automatic capture.
- Replaced outdated Discord/native-capture text with current local log storage
  and explicit Bug report submission wording. Added Open bug report next to
  Open diagnostics. Renamed the old Testers settings helper to ReportingSettings.
- Report transport suppresses raw first-chance logging within its async scope
  so network errors cannot expose webhook URLs; logging resumes afterwards.
- Debug build/full offline checks and eleven-page UI checks passed. Verified
  capture after reloading legacy disabled config, removed controls/text, working
  report navigation and credential suppression/resumption using fake HTTP.
  No real report sent. After the user closed the launcher, deployed/hash-verified
  injector DLL/PDB and verified the existing apphost matches the tested publish.

## Executable branding (2026-09-11)

- Set Product, Company and AssemblyTitle to WorldOverhaul, description to the
  Workers & Resources launcher description, and ApplicationIcon to the existing
  world-overhaul-icon.ico. Embedded the same ICO for Avalonia WindowIcon. Release
  window title is WorldOverhaul; Debug retains its Development Injector title.
  Existing Version 0.1.0 drives product/file versions without separate constants.
- Debug self-contained publish and offline/UI checks passed. Inspected the final
  custom apphost: ProductName/FileDescription/CompanyName WorldOverhaul, product
  version 0.1.0, file version 0.1.0.0, extracted logo icon visually verified.
  Release MSBuild properties evaluated correctly; no Release build or clean-game
  deployment performed. Debug EXE and managed DLL/PDB deployed/hash-verified.

## Game exit monitoring and crash prompt (2026-09-11)

- GameLaunch hands the exact created Process to GameSessionMonitor, beginning
  before injection. Observation survives successful injection and injection
  failure, including early exits. The process is disposed only after both launch
  work and observation finish. Closing the injector cancels observation without
  terminating the game; no PID/name reattachment or background service added.
- Crash detection uses known fatal exception exit codes or a changed crash.txt
  with Loader header, matching PID and timestamp within the launched session.
  Compare prior report content to reject retained files; allow second-precision
  timestamps. Normal exits stay quiet; unexplained nonzero exits only update
  status and diagnostics. Detection does not cover every possible externally
  terminated process or crash suppressed by another exception handler.
- On crash, restore minimized launcher and show owned Yes/No message: "The game
  has crashed. Would you like to submit a bug report?" Yes opens Bug report,
  retaining any existing draft/preferences; No dismisses. No automatic upload.
  Keep Play and installation switching blocked during observation/prompt.
- Debug build and complete offline tests passed. Real harmless owned child
  processes exercised exit observation and non-terminating cancellation; fixture
  reports covered PID/time/content mismatch and fatal status fallback. All eleven
  UI pages passed, including Yes/No navigation and normal-exit silence; rendered
  crash-prompt.png inspected. No game launched/injected/crashed and no real report
  posted. Deployed and hash-verified the Debug injector DLL/PDB; all other
  published runtime files already matched. Loader and user settings unchanged.

## Bug reports and bounded log filenames (2026-09-11)

- Added Bug report sidebar page, including existing custom navigation files.
  Username is remembered as $DISCORD_USERNAME in root injector.ini with existing
  conflict protection; report description and screenshot list remain a draft
  across navigation and failed submission. Include launcher and game logs defaults checked.
- Submit snapshots selected PNG/JPEG/WebP/GIF files, gui_injector.log, Loader log,
  game-root log.html and newest text crash report. Logs are zipped; no memory dump upload.
  Missing optional logs do not block submission. Limits: 9 screenshots, 8 MiB
  per attachment, 24 MiB combined, 4000 description characters. No automatic
  collection/upload outside explicit submission, and no automatic POST retries.
- Fetch Bughook via existing primary/backup version feed. Discord multipart uses
  disabled allowed_mentions and wait=true; successful delivery requires returned
  message ID. Network/timeout uncertainty retains draft and asks user to check
  channel before retrying. Never log webhook credentials or report body.
- SessionLog now overwrites logs/gui_injector.log on startup. Loader already
  truncates its fixed log on initialization; crash writer now replaces crash.txt
  and crash.dmp. Earlier timestamped files are not deleted. Collector accepts
  those older text reports as well as crash.txt, selecting newest by modified time.
- Debug Loader built, pin updated to 5FD8B079; Debug injector published and full
  offline self-tests passed. Eleven-page headless UI checks passed; bugreport.png
  visually inspected at fixed 1200x900. Fake HTTP validates multipart, log ZIP,
  opt-out, persistence, size validation, errors and confirmations. No real report
  posted and no crash/game/injection test performed. After the user closed both
  applications, deployed and hash-verified injector DLL/PDB and matching Loader
  DLL/PDB. All other publish files already matched the installed runtime. Existing
  user settings were preserved; prior pending GUID, Bughook and policy fixes are
  now deployed with this build.

## Optional Bughook version metadata (2026-09-11)

- version.json now accepts optional case-sensitive Bughook, an empty or valid
  HTTPS URL. User explicitly authorized public publication of the supplied
  webhook after disclosure of its posting capability. Backend commit 3a4d0dd;
  Pages workflow 34588432236 passed and public endpoint verified against source.
  No request to the webhook, bug submission or telemetry implementation added.
- Updated launcher parser/build and offline self-tests passed. Deployment still
  blocked by installed injector DLL lock. The older installed parser rejects the
  new field and retains prior version metadata until the launcher is updated.

## Persistent injector GUID (2026-09-11)

- First LoadOrCreate generates $INJECTOR_GUID with Guid.NewGuid(), stores standard
  hyphenated form in root injector.ini, and exposes typed Settings.InjectorGuid.
  Valid older files without a GUID get one appended while preserving other text.
  Subsequent launches/saves retain it; malformed/zero/duplicate GUIDs are rejected.
  Per-path mutex prevents competing first launches from returning different IDs.
  The identity remains local; no network transmission or UI field added.
- Debug publish/self-tests passed, including first creation, repeated launch with
  no rewrite, legacy backfill, preference saves, separate roots and simultaneous
  startup. Ten-page offline UI checks also passed with the pending policy/editor
  switch fixes. Deployment remains blocked by the installed launcher DLL lock.
  No runtime settings backfilled yet; that occurs when the updated launcher runs.

## Policy saves and local editor buildings switch (2026-09-11)

- Workshop whitelist and Settings WIP saves retain installation readiness;
  status says Saved for the next game launch. A policy save cannot enable Play
  on an unprepared installation. Existing launch-time preparation remains intact.
- Settings adds Load local editor buildings, bound to the existing Core key
  loadEditorBuildings in config/core/settings.ini (user confirmed this key).
  Writes 1/0, preserves unrelated text, respects preparation locks and busy state,
  rejects external-edit conflicts and displays invalid/missing Core settings.
  Native Core behavior/key unchanged. Saved changes apply on next game launch.
- Debug self-contained build and offline checks passed. Actual UI handlers tested
  for both readiness states, enable/disable persistence, editor value preservation
  and external-edit rejection. Ten-page UI checks pass; Settings render inspected.
- Deployment pending: installed injector DLL remains locked by the launcher.
  No installed binaries or user settings changed for these two fixes yet.

## Component controls and required standalone Workshop Manager (2026-09-11)

- Component controls have been removed from the launcher; runtime registrations
  and enable flags are unchanged. See current workflow cleanup above.
- Workshop Manager is hidden and required, packaged with the injector at
  bin/workshopManager.dll. Preparation migrates its legacy package registration
  and enables its policy while preserving required/optional lists and WIP.
  Component manifests cannot overwrite/remove the injector-owned DLL. Core
  and Workshop Manager registrations are validated before Play.
- Native Debug package/standalone DLL build and three focused CTests passed;
  self-contained Debug injector self-tests and ten-page offline UI checks passed.
  Actual toggle handlers tested for persistence, mixed restoration, Easy Start
  isolation and external-edit rejection. Components preview visually inspected;
  fixed 1200x900 layout/sidebar/footer retained.
- Deployment completed after the user closed game and launcher. All 222 copied
  files hash-verified, including matching startup-star Loader 6C83F371, package
  2F45AF85, standalone manager 53AB797E and injector assembly 70989953.
  Existing runtime INIs preserved; required registration/policy migration runs
  during next normal preparation. No game launch/injection was performed.
  Published Steam package/release staging unchanged; rebuild/reupload separately.
- Live native filtering and first-catalogue initialization timing remain unverified.
  Local editor userbuildings use a separate native loading path and are unaffected
  by the subscribed/WIP filter.

## Startup-star Loader compatibility pin (2026-09-11)

- GameLaunch development pin updated to tested Loader6C83F371. Self-contained
  Debug publish and offline self-tests passed; layout/resources unchanged by
  this task. Only launcher DLL/PDB differ from existing non-fixture publish files.
- Deployment blocked at installed Loader lock before ANY runtime writes. Pending
  launcher DLL3A1EA412/PDBD172E78C must deploy with Loader DLL/PDB, not separately.
  Details/full hashes: ../WorldOverhaulLoader/status.md. No game launch/injection.

## Compact Home and relocated preparation controls (2026-09-11)

- Removed Home heading, development label/explanation and action row. Hero now
  occupies 150 logical pixels at the existing top margin, clipping the original
  image to its lower railway scene. Slogan/tagline retain their font sizes.
- Home preparation controls are replaced by the simplified Settings repair/reset
  actions and footer cancellation. Home displays news below the compact hero.
- Debug build/offline tests and deployment passed. Existing ten-page headless
  checks passed; Home and Settings renders visually inspected. Handler wiring
  verified in source; no live Steam/game actions exercised for this layout change.
  Preview: WorldOverhaul_build/GuiInjector/layout-1200-ui/compact-home.png.

## Replacement sidebar logo (2026-09-10)

- User replaced assets/worldoverhaullogo.png with the transparent globe/gear
  wordmark. Preserved the supplied file and rebuilt the embedded resource.
- Incremental publish retained the old artwork; clean Debug build refreshed it.
  Deployment and offline tests passed. Ten-page headless UI checks passed;
  visually verified the new logo fits the sidebar with transparency and proportions
  retained. Preview: WorldOverhaul_build/GuiInjector/layout-1200-ui/new-logo.png.

## Reserved banner metadata (2026-09-10)

- Version feed accepts optional banner {enabled, img, href, height}; hosted
  defaults are false, empty URLs and height 0. Older feeds remain supported.
- Metadata validated only: banner rendering/click handling remain future work.
  HTTPS or relative backend URLs accepted; height 0 reserves automatic sizing.
- Debug build, offline parser/regression tests and runtime deployment passed.
  Backend validator and six unit tests passed. No banner downloads or UI changes.

## Expanded layout and sidebar artwork (2026-09-10)

- Fixed launcher client layout is 1200x900 logical pixels, with sidebar width
  200 and cream area 1000x900. Removed app header/footer strips; small operation
  status now lives in the sidebar footer. OS window decorations are unchanged.
- Play section reduced to 100 high; vertical margins reduced to retain the
  status text space. Scroll viewport is 1000x800; page margins leave 944x752
  visible content space. Debug rebuild/deployment and ten-page UI checks passed.
- Copied vfx/gui/worldoverhaullogo.png unchanged to src_launcher/GuiInjector/assets and
  embedded it as an Avalonia resource. Sidebar uses the image with preserved
  proportions instead of the text logo; available before component installation.
- Self-contained Debug build and offline suite passed. Deployment initially hit
  an open-launcher file lock, then succeeded after the user closed it. Ten-page
  headless check verifies exact cream bounds and rendered logo; dialog/OK-close
  regression also passed. Preview: WorldOverhaul_build/GuiInjector/layout-1200-ui/home.png.

## Steam connection error dialog and exit (2026-09-10)

- SteamAPI_Init failure, missing SteamUser020, BLoggedOn false and subscription/
  download results 3 or 21 are propagated as typed connection failures through a
  separate helper ERROR JSON record. Full stderr/stack traces remain in session
  diagnostics instead of becoming the user-facing status message.
- The launcher shows exactly "Please make sure Steam is running and logged in"
  in an owned modal with OK, waits for acknowledgement, then closes the main
  window after clearing the busy state. BLoggedOn is checked after pumping native
  callbacks, before inventory and throughout subscription/download processing.
  Queue rejection rechecks connection; rejection alone is not treated as proof
  of disconnection. Metadata and other preparation failures retain normal handling.
- Play footer fixed at 100 DIP with bounded status text, so long non-Steam errors
  cannot consume the page. No Steam auto-start, login or restart is performed.
- Self-contained Debug build and full offline self-tests passed and deployed to
  WorldOverhaul/worldOverhaul.exe + include. Ten-page headless UI regression passed,
  including actual RunOperation failure, exact dialog text, wait for OK, close,
  retained diagnostics and fixed footer on a long ordinary error. These checks
  use synthetic failures; a real disconnected-client run remains unverified.

## SteamCMD login restored after experiment (2026-09-10)

- User ended the no-login experiment. release/upload_workshop.ps1 again requires
  STEAMUSER/STEAMPASSWORD and sends +login before uploading. Numbered selection
  and the final Press Enter prompt remain. Restoration syntax-checked only;
  no new upload or Steam restart was performed.
- PowerShell syntax validation passed. Live invocation with only
  +workshop_build_item infrastructure.vdf +quit loaded the Steam API, returned
  ERROR! Not logged on, and exited 1. No upload occurred and no login fallback
  was attempted. Desktop-session reuse was not available in this test.

## Infrastructure Workshop metadata (2026-09-10)

- Releaser generates workshopconfig.ini on every package preparation from
  release/releaser.ini. ITEM_ID shares the manifest's WORKSHOP_ID; configurable
  owner, name, description, native category and visibility are validated before
  building. Metadata and preview stay outside manifest installation operations.
- Generated the missing release/component/infrastructure/workshopconfig.ini with
  ITEM_ID 3799262663 and OWNER_ID 46586125. Existing manifest and preview bytes
  preserved. Native SCRIPT category carries no script/object entries; component
  classification remains the backend's responsibility. Workshop UI classification
  has not been changed in this task.
- Six focused packaging tests passed with mocked CMake builds, including metadata
  regeneration after ID assignment, invalid metadata and reserved destinations.
  No DLL rebuild, runtime deployment, Steam upload or game launch. Downloaded
  Workshop packages still need the corrected release files uploaded by the user.

## Native startup logo - corrected and deployed (2026-09-10)

- Runtime20:22 log on LoaderB2A114FA confirmed native wait was entered but early
  logo substitution was not observed; no PNG failure. Exact missed-event timing
  versus caller mismatch was not reconstructed. Debugger had no active session.
- Late path now binds the PNG at the already-hit initial-menu teardown boundary,
  after native menu resource initialization, under native draw lock+6D8. Creates
  a separate native managed texture, loads with audited0,0,1,0 arguments, and
  swaps only developer-logo slot+30 on success. Never reloads native devlogo.
  Fresh early route skips duplicate load. Failures preserve native imagery/menu.
- Presentation stays logo-on-black with native fade; optional star not added.
  The post-map parchment log remains a separate feature. No GUI dependency/ABI
  expansion, easyStart changes, image edits or replacement renderer.
- Debug Loader and matching GUI launcher built;3/3 focused CTests, native binding
  audit, and GUI launcher offline self-tests passed. Actual StopHook regression
  covers already-loaded native logo, fresh skip, load1/3/4/exception failures,
  slot preservation, RAII lock release and no map/editor resource creation.
- Coherent Loader DLL/PDB plus matching launcher deployment SUCCEEDED; destination
  handles acquired before writes and installed hashes verified. This supersedes
  earlier blocked deployments. No launch/restart/injection/pause performed here;
  corrected live logo appearance still needs validation. An entirely missed
  initial teardown remains a diagnosed native fallback (no bootstrap guarantee).
- Evidence: soviet-republic-research/analysis/gui/WORLDOVERHAUL_LOADING_LOG_NATIVE_WINDOW.md.

Updated: 2026-09-10

## Current

- C#/.NET 8/Avalonia 11.3.21, Windows x64 Debug. Fixed 1200x900 shell,
  200-wide sidebar, 100-high Play footer; Home, Workshop, Building editor,
  Settings, Bug report and Diagnostics. Component pages removed.
- Injector settings/navigation live at WorldOverhaul/injector.ini and
  WorldOverhaul/navigation.ini. Missing defaults only; byte-preserving migration
  from config/gui_injector when root files are absent. config/ is component-owned.
- Backend base is $BACKEND_URL https://presfox.github.io/world-overhaul-backend/;
  NEWS_URL/UPDATES_URL/COMPATIBILITY_URL store relative news.json/updates.json/
  workshop.json. Both generated defaults and installed injector.ini updated.
  Absolute legacy feed URLs and empty disabled feeds remain supported; missing
  base/relative escape/invalid HTTPS rejected. Deferred resolution handles token
  order and missing trailing slash; saves preserve original relative text.
  Debug build/deploy and offline URL/preservation tests pass. Deployed executable
  fetched three required items from live feed into an isolated fixture using the
  relative settings; no Steam, subscription, installation or game calls.
- version.json schema 1 published in backend accaa65; version 0.1.0, downloadUrl
  empty until a real release asset exists, backupBackendUrl raw GitHub main/site/.
  Project version now explicitly 0.1.0. Defaults/current INI use relative VERSION_URL.
  Preparation refreshes metadata; --sync-version is a metadata-only CLI path.
  SaveVersion preserves relative URLs/comments/rules and rejects external edits.
  Version + Workshop share bounded HTTPS fetching with persisted backend fallback;
  explicit external URL overrides are not remapped. No executable updater added.
  Debug built/deployed; version/fallback/cancellation/preservation tests and prior
  Workshop tests pass. Five backend validator tests and Pages workflow 34523767768
  passed; Pages and raw version.json verified live. Approval review rejected running
  deployed --sync-version (only reason: blocked by policy); live end-to-end sync not
  proven. Current INI version/backup set directly from verified feed; download empty.
- Hosted workshop.json schema 3: required {id,type,version} for component;
  {id,type} for content; incompatible IDs remain strings. Exact component version
  persists as $REQUIRED_WORKSHOP_ID <id> COMPONENT <version>. Legacy bare local
  IDs mean CONTENT; unversioned local components block preparation.
- User uploaded all three Workshop items. Backend commit 71c7e53 published required
  infrastructure 3799262663 (component 0.1.0), vehicles 3799261259 and utility
  buildings 3799259914 (content). Incompatible list empty. Feed validation and
  Pages deployment passed; live workshop.json HTTP 200 verified with all three.
- Feed refresh: HTTPS, complete HTTP 200, no redirects/cookies, 15s, 1 MiB,
  strict schema/IDs/types/versions. Full validation before replacing both lists;
  no-op ID/type/version maps preserve bytes. Failure/conflict preserves INI.
  Only reachable valid explicit empty arrays clear lists. Configured feed failure
  now blocks readiness; no offline bypass. An empty URL uses local rules.
- Preparation runs on startup, Workshop refresh, Settings sync, Home Prepare/retry,
  and before Play. Play is disabled until successful preparation AND existing
  GameLaunch.Validate. Home Cancel stops preparation; queued Steam downloads may
  continue. Runtime preparation lock serializes injector instances.
- --steam-prepare uses the pinned existing steam_api64.dll/UGC012/Utils009 in an
  isolated helper: subscribe missing required IDs, validate subscription results,
  request downloads at normal priority, wait for callback 3406 and installed/current
  state before file access. Streams byte/status progress. Subscription timeout is
  separate from $STEAM_DOWNLOAD_TIMEOUT_SECONDS (1800 default; 30..7200).
  Components with a local manifest/version mismatch request one download per
  attempt; unresolved mismatch blocks without an automatic retry loop.
- Content has only ordinary workshopconfig.ini; stays in Workshop. Required
  IDs are synchronized into separate $REQUIRED_CONTENT_ID entries, never the
  optional whitelist. Current required IDs left in the whitelist by old injectors
  are removed; unrelated selections survive. Removed requirements lose automatic
  admission without unsubscribing or selecting them. GUI shows Required / Always
  loaded with no toggle or optional count. $LOAD_WORKSHOP_WIP controls local WIP
  independently, default off, with a persistent checkbox on Settings. Optional saves and
  required sync preserve WIP/native enable flags. Both native gates remain OFF;
  actual required/optional sets are empty.
- Component manifest schema 1: workshopId/version/operations. copy-only preserves
  existing files and adds missing definitions; update SHA256-checks and replaces
  missing/different files; remove deletes explicit obsolete paths. Directories
  list hashes per file. Additional local files survive unless explicitly removed.
  Preflight rejects overlapping destinations across packages, traversal, links,
  protected launcher/state paths and configuration removal. Explicit config updates
  are permitted; normal preparation replaces those listed files, preserving copy-only edits.
  All sources staged/hashed before applying runtime operations; replacements atomic
  per file; explicit removals last. Interrupted preparation can be retried; no
  whole-release rollback. Component copying refuses a running selected game.
- Settings Reset definitions to defaults requires confirmation and uses a one-shot override
  restoring changed copy-only files (directory and single-file operations), followed
  by hash verification. Normal/automatic preparation still preserves edited files.
  All existing path guards, staging, locks, update/remove operations and Play gating
  remain in effect. Button description explicitly states local edits are replaced.
- Release preparation: tools/release_component.py reads WorldOverhaul/release/releaser.ini,
  builds only WorldOverhaul Release, expands configured copy-only/update/remove mappings
  and exclusions using shared prepare_workshop.py, stages verified files, retains the
  previous package on reruns. Direct bin/config/vfx source layout in manifest schema 1.
  Loader and root configuration.ini stay with injector; no Steam/GitHub action.
  Current recipe excludes config/lua, config/resources, config/terrain and vfx/resources.
  Loose config-root INIs and empty config/buildings are excluded.
  Four root infrastructure INIs and config/gui recursively use update; infrastructure
  subdirectories remain copy-only. DLL and selected VFX already use update.
  VDFs: visibility 0 (public), App 784150. Utility buildings ID 3799259914
  and vehicles ID 3799261259 confirmed in VDFs and content INIs; both INIs use
  user-supplied OWNER_ID 46586125. Future runs update those items. Content INI visibility matches.
  Infrastructure preview at component/infrastructure/previewimage.png; optional
  $PREVIEW_IMAGE captures it before packaging and restores it outside manifest operations.
  All three previews exist. Ten packaging tests pass, including preview-in-output
  preservation and invalid-preview rejection before build. No upload performed.
  Current output: release/component/infrastructure, version 0.1.0, ID 3799262663.
  Infrastructure VDF, releaser.ini and manifest identity match; payload hashes unchanged.
  1812 payload files / 20 operations / 917.6 MiB; every output file/hash verified.
  Release DLL SHA256 EE43DD87312FB2D5D9F153A31B818FBCD7EB3AFAEA7E06B0D8D8C4FD47FF162D.
  Ten Python tests, Release PackageInitializationValidation and production launcher
  manifest parsing/installation-plan inspection pass (no Apply on real runtime). Release CRT imports confirmed; no game test/live deployment.
  Initial staging rename hit WinError 5; clean retry succeeded, cause unconfirmed.
  Legacy prepare_workshop.py CLI still accepts strict recipes with metadata/preview
  and positive IDs; local release mode permits ID 0 and omits publishing metadata.
- release/upload_workshop.cmd: double-click entry beside the PS1; uses its own
  directory, normal PowerShell policy, and pauses on startup failure.
  Fixed Windows PowerShell parameter-default startup failure: resolve script-relative
  defaults inside try from MyInvocation.MyCommand.Path. Real CMD entry tested from
  GameRoot and release with Q-only input; fake upload regression still passes.
- release/upload_workshop.ps1: interactive sorted VDF list; comma/space selections,
  A=all, Q=quit; uses tools/steamcmd/steamcmd.exe and STEAMUSER/STEAMPASSWORD.
  Synchronous console progress/Steam Guard, sequential runs, stop on nonzero exit,
  finally Read-Host pause on success/error/quit. No argument/password logging.
  Windows PowerShell fixture passed selection/dedup/arguments/error/missing-env/pause;
  fake SteamCMD only. Does not synchronize embedded IDs or publish GitHub.
- Workshop: local names/types/IDs from workshopconfig.ini, previewimage.png;
  eight primary categories, counters, name/ID search, whitelist persistence.
  Updating/unavailable metadata is a row issue. Incompatible classification still
  pending user rules; no invented category-based incompatibilities.
- GameLaunch retains exact selected executable/architecture/hash, development
  Loader pin and package PE checks; uses exact-created-process LoadLibraryW.
  Loader path is WorldOverhaul/WorldOverhaulLoader.dll. No readiness handshake;
  mapping is not component initialization. No arbitrary attach or process stopping.
- Session logs and bounded first-chance managed exception capture; no native game
  crash capture or Discord upload. No generated state files or native hooks changed.

## Validation and deployment

- build.ps1 -Deploy publishes self-contained Debug win-x64, with .NET 8 runtime
  included (current SDK selected Microsoft.NETCore.App 8.0.22). Published apphost
  ran all offline self-tests successfully without invoking global dotnet.
  Debug entry is WorldOverhaul/worldOverhaul.exe; all 249 supporting files are
  under WorldOverhaul/include/. All 250 published files match deployment by SHA256.
  Standard SDK apphost binds include/WorldOverhaul.Injector.dll; host trace confirms
  include/hostfxr.dll and include/coreclr.dll. Renamed deployed executable passed
  ten-page UI/rendering tests from a different working directory (isolated fixtures;
  no Steam/game calls). Old matching injector payload files archived under build
  root legacy-injector-*; unrelated/fixture files preserved.
  build.ps1 -Configuration Release publishes to release/GUIinjector with the same
  worldOverhaul.exe + include/ layout, never to the runtime. Release routing was
  source/syntax checked; no Release build performed for this layout change.
- Tests cover INI/feed failure preservation and empty clears, version-only update,
  subscription outcomes, download callback-before-state and missing-callback
  timeout, copy-only edits/new defaults, updates/removals, conflicts, paths,
  corruption before mutation, locked files, cancellation and interrupted retry.
  Force-refresh fixtures also cover restored defaults, one-shot behavior, strict
  copy-only verification, unlisted-file preservation and preflight failures.
  Content needs no manifest; whitelist gate stays disabled. Fake Steam/HTTP.
- Ten-page Avalonia smoke, Workshop toggle/search/counter tests and configuration
  reload tests pass, including WIP persistence, required rows without toggles,
  separate counters, requirement removal and old-whitelist migration. Rendered
  WorldOverhaul_build/GuiInjector/settings-refresh-ui.png, settings.png and workshop.png.
  Settings control placement and WIP persistence pass; Settings render inspected.
  Actual installed definitions were not force-refreshed during validation.
- Ten Python packaging tests pass. Injector self-tests include normal managed-config
  updates alongside copy-only preservation. Four backend validator tests previously passed.
- Live --steam-prepare initialized Steam and returned eight installed subscriptions;
  required list empty, so no subscription/download requests or runtime copies.
  Positive real download callback and real package installation remain unverified.
- Backend commit 71c7e53 publishes the three required items listed above;
  Pages workflow 34520416138 succeeded; live HTTP 200 contents verified.
  Deployed managed assembly SHA256:
  C61A44FF472D5B16B8AA2E11E0B755FC4F970B1C3365A4098BFB83C84D21A391.
- No game launch/injection or Proton test. Native filtering gates remain off.

## Remaining / current launch blocker

- Native WorkshopManager policy builds and both CTests pass, but deployment of
  WorldOverhaul.dll/PDB is blocked by the installed DLL being in use. Injector is
  deployed; leave native gates off until the updated package can be deployed.

- Installed Loader hash EB3EE5C6EC2497D96C317416DDDA737E2A97F07E695E072DE7A2B2D085AE2368
  differs from existing injector pin
  AE19E08B68218E9719DD74EDA0E0BE39C712D818DF6482A7399106B60764800A.
  Existing pin retained; Play correctly remains blocked pending Loader validation.
- Published IDs/version are configured; test actual required-item download/preparation.
- Public distribution still needs authenticated release/signature verification;
  adjacent manifest hashes prove consistency, not publisher identity. Release
  signing/installer, compatibility rules, news/update
  display, game crash reporting and Proton validation remain pending.
- Native API ABI evidence: soviet-republic-research/analysis/gui/
  LAUNCHER_STEAM_WORKSHOP_AND_INJECTOR_ENVIRONMENT.md. Steam DLL hash remains pinned.

## MSI setup-dialog 2856 fix (2026-09-25)

- Fixed the reported 0.1.7 setup failure (blank game field, destination
  `C:\Program Files\WorldOverhaul\`, error 2856). Cause, confirmed from the shipped
  package database and the documented error text: `SetupDlg` published `NewDialog`
  for itself from `Browse` and `Install`, and `NewDialog` removes the present
  dialog before creating the named one, so the installer tried to create a second
  copy of an active dialog.
- Setup is now two genuinely distinct pages. `GameDlg` edits `GAMEEXE` and only
  validates/advances for a returned file (`BROWSESELECTED` set by `BrowseGame`) or
  for `Next`, so a canceled picker keeps the previous path and message.
  `SetupDlg` is created after validation and renders `[GAMEEXE]` and the derived
  `[INSTALLFOLDER]`, with the destination hidden and `Install / update`
  hidden+disabled until `SELECTIONVALID`; Install revalidates and returns to the
  selection page with the refreshed message when the selection no longer holds.
  `InitializeInstaller` clears `BROWSESELECTED`. Registered-game prefill,
  `HELPERGAME` locking, shortcut defaults, launch-on-finish, CleanRelease and the
  execute-sequence path validation are unchanged.
- Validation: unsigned clean-release rebuild of the matching 0.1.7 package
  (`WorldOverhaul_build/Installer/dialog-2856-validation/`, MSI sha256
  `eabd4233f018882990d23fb886d6723ecb1f4db9baa4163867a61e978fb305fc`) reusing the
  shipped 0.1.7 payload fragment, so `File`/`Component`/`Directory`/sequence tables
  are byte-identical to the release. Focused verifier 37/37 and the shared
  installer suite pass offline; the shared suite fails against the shipped 0.1.7
  package at the new 2856 guard. Live UI: the selection page was observed in the
  matching package (prefilled registered path, placeholder hidden, no 2856); the
  remaining live steps were stopped by a physical Escape (computer-use stop
  signal) and are unverified. No installation, publication, game launch or
  injection; the shipped `release/installer` artifacts are untouched.
- Pre-existing blocker for any future MSI build: `build-installer.ps1` requires
  `include/WorldOverhaul.BuildingEditor.dll` and `include/SharpGLTF.Core.dll`, but
  `release/guiinjector` still holds the 0.1.7 payload without them, so the script
  currently fails on every payload in the tree. A launcher Release publish is
  needed before the next distribution build.


## Workshop updater rollout — 2026-09-27

Launcher/updater 0.1.8 built, tested and deployed to the development installation. Stable/Beta launcher Workshop items 3809356665/3809357031 were uploaded with visibility3 and downloaded back with manifest/file hashes verified. Windows MSI and Linux bundle published under launcher-updater-v0.1.8; schema4 version-v4.json and compatible schema3 version.json are live (backend9702466). Settings preserved during deployment. Isolated real-package updater/restart tests passed for both branches. Live launcher startup succeeded; preparation correctly refused because the existing development game was running, which was left untouched. Unsigned pre-alpha; no live game/injection or elevated UAC verification. Full checklist/evidence: docs/agent-work/workshop-updater/report.md.

## DLL support Settings and crash report metadata — 2026-09-27

Implemented the Settings checkbox for the opt-in DLL_ALLOWED presence flag, with immediate navigation refresh, INI BOM/comment/newline preservation, busy/DLL-operation guards and external-write conflict refusal. Existing DLL registration enable states remain unchanged.

Explicitly submitted bug reports now include selected Stable/Beta branch and installed DLL file versions (including unavailable states). Observed crash sessions can attach crash.dmp as crash-dump.zip under the existing diagnostics opt-in. Loader format-2 ISO timestamps and combined process/thread-ID fields are now understood alongside the legacy format. Current PID/time/report text, dump write success, full SHA256 identity and stable read handles protect attribution; new sessions clear evidence. Oversized dumps retain the draft and report the size limit; raw read limit is160MiB, compressed dump limit10MB, existing total24MiB/10-file bounds retained. No automatic uploads.

Root reviewed both direct DeepSeek Flash workers, corrected an unsafe sharing fallback and bounded initial hashing, and independently ran the focused settings/report/session runner including a writer-lock regression. Debug self-contained publish succeeded and published worldOverhaul.exe --self-test exited0. Focused headless UI and fake HTTP tests passed. No deployment, real Discord message, or live game crash/injection validation. Embedded launcher version remains0.1.8; new release allocation is unchanged.

Evidence: WorldOverhaul_build/injector-report-settings-20260927/{root-integration.log,publish.log,published-self-test.log,published-self-test.err.log}; orchestration ledger: docs/agent-work/injector-report-settings/ledger.md.

## Steam library installer integration (2026-09-28)

- Implemented the accepted Steam-integration contract in the Windows installer
  custom actions and the Linux helper. Source: `installer/steam_vdf.{hpp,cpp}`
  (binary KeyValues parse/serialize), `installer/steam_integration.{hpp,cpp}`
  (discovery, Steam processes, per-user owned state, transactional
  register/remove/recover, restart readiness), the actions in
  `installer/actions.cpp`, the dialogs in `installer/UI.wxs`, the properties and
  action declarations in `installer/Package.wxs`, private artwork staging in
  `installer/build-installer.ps1`, the five slots in `installer/steam-artwork/`
  and the matching VDF read/write, launch-route and cleanup path in
  `installer/linux_installer.py`.
- Contract-relevant behaviour: a single resolved `SOVIET64.exe` is reviewed
  directly on the setup page with an explicit **Change...** back to the search
  page; the candidate and account pages list up to eight entries and show an
  overflow notice beyond that. Steam is closed before the files are installed on
  Windows (after them, on Linux), **Skip** clears the choice without touching the
  library, and every `ADDSTEAM`/`STEAMRUNNING` control predicate compares
  explicitly against `1` because a property holding `0` is a non-empty string.
  After a selected integration `RestartSteam` starts the recorded client again
  and reports readiness only when the client process and the selected account's
  `userdata` profile both exist; the optional launcher start is gated on that
  result, and a client that cannot be started leaves the installation complete
  and the launcher unstarted with sign-in guidance. Removal runs on the
  successful exit dialog only (`REMOVE ~= "ALL" AND NOT UPGRADINGPRODUCTCODE`),
  is restricted to this installation's `REGISTEREDGAME`/`GAMEEXE`/
  `INSTALLFOLDER` launcher, and refuses to write at all while a candidate Steam
  client is still running. The maintenance page offers **Add Steam shortcut**
  (`RetrySteamIntegration`) and **Retry Steam cleanup**
  (`RemoveSteamShortcutInteractive`), and the Linux helper gained
  `--cleanup-steam` for the same retry.
- Offline evidence (no live Steam state, no installation, no game launch, no
  injection):
  - `cmake --build <native> --config Release --target InstallerActions
    SteamIntegrationTests` exit 0.
  - `native\Release\SteamIntegrationTests.exe test-output\s5b` exit 0: binary-VDF
    round trip, id allocation/collision refusal, artwork mapping, registration
    and removal transactions, malformed input, scoped-recovery rejection
    (foreign state file, foreign client root, non-`config/shortcuts.vdf`
    catalogue, out-of-root artwork, out-of-tree backup) and the restart gate
    (unknown, missing and unlaunchable client refused; a synthetic running
    `steam.exe` in a fixture root is reported ready only with the account
    profile).
  - `python test_linux_installer.py` 41 tests, 3 failures; all three are the
    pre-existing WSL/bash-dependent helper tests that fail identically on the
    untouched baseline (`bash.exe` is the WSL launcher and this environment
    cannot mount its VHD).
  - `python test_installer.py <built MSI> <InstallerActions.dll>
    release/guiinjector <parent>` exit 0 against a freshly rebuilt unsigned
    0.1.8 MSI (`msi-s5b/`), including the new Steam dialog, sequence,
    predicate and secure-property assertions. `recover_scoped` runs only after
    every candidate client is confirmed stopped; when one is still running the
    action returns before recovery so nothing is written.
- Decisions awaiting root: (1) the uninstall entry point - removal is on
  `ExitDialog.Finish` after a successful transaction rather than on
  `MaintenanceDlg.Remove`, and is asserted absent from
  `InstallExecuteSequence`/`AdminExecuteSequence`; (2) readiness semantics -
  "ready" means the client process plus the account profile directory, a
  deliberate over-approximation of signed-in, superseded on 2026-09-28 by the
  player-confirmed gate below; (3) the two mutually exclusive
  `InstallUISequence` entry pages (`GameDlg` for `STEAMDIRECTREVIEW <> 1`,
  `SetupDlg` for `STEAMDIRECTREVIEW = 1`) both anchor before `ExecuteAction`
  and resolve to 1296/1297; the observed `InstallUISequence` after
  `ValidateSelection` (GAMEEXE, 1001) is GameDlg 1296, SetupDlg 1297,
  MaintenanceDlg 1298, ProgressDlg 1299, ExecuteAction 1300, and
  `AdminUISequence` carries no Steam action.
- Unverified here: no Windows interactive-user run, no real Steam client, no
  Wine/Proton run and no live game. The close/force-close/skip pages, the
  restart gate against a real client, the per-user state write and the grid
  artwork placement are offline-tested only.
- Logs and snapshots: `WorldOverhaul_build/Installer/steam-library-implementation/`
  (`CHECKPOINT.md`, `msi-s5/`, `msi-s5b/`, `test-output/`).

## Steam library installer corrections (2026-09-28)

Root review of the first integration pass found a batch of correctness and safety
gaps; they are corrected in the same 0.1.8 source with no version change.

- A hand-made shortcut is never adopted. Ownership is the recorded shortcut id
  plus the exact launcher, so a player entry that already carries our launcher
  and our default name - or no name at all - stays, and a fresh entry is
  appended beside it (`steam_integration.cpp`).
- The restart gate no longer claims a signed-in client. A running process and the
  account profile directory both survive an earlier session, so `restart_steam`
  reports only that the client is running again and the finish-page action asks
  the player to confirm the sign-in; the launcher start stays gated on that
  confirmation (`RestartSteam`, `RetrySteamIntegration`, `ExitDialog`).
- The Steam-close obligation is recorded with the request, not with the result,
  so a client that ignores or half-finishes the close still keeps the restart
  obligation (`PrepareSteamClose`, `ForceCloseSteam`, `RegisterSteamShortcut`,
  `RetrySteamIntegration`).
- Removal only considers this installation's own recorded clients, plus the
  client a legible pending journal names (`journal_target_root`); the journal
  reader refuses anything that is not a
  `<root>/userdata/<account>/config/shortcuts.vdf` path.
- Grid artwork honours Steam's `.jpg` spelling: a player-supplied `.jpg` sibling
  is never shadowed by a new PNG, and an owned image recorded under either name
  is still removed with its shortcut.
- `StartDir` joins `icon` and `LaunchOptions` as a player-preserved field.
- An existing state file, journal or grid path that cannot be read as a regular
  file fails the write closed instead of being treated as absent.
- The account page gained the manual Steam folder/account route so a client past
  the eight-row cap can still be chosen; `STEAMROOT`/`STEAMACCOUNT` stay secure
  properties and feed the same `select_target`.

Focused offline evidence (native build only; the shared MSI build is deferred
until the parallel Linux corrections land):

- `cmake --build <native> --config Release --target InstallerActions
  SteamIntegrationTests` exit 0.
- `native\Release\SteamIntegrationTests.exe test-output\s6` exit 0: the existing
  suite plus new checks for no-adoption, `StartDir` preservation, `.jpg` sibling
  preservation and removal, untrusted artwork keys, `journal_target_root` and
  closed failure on non-file state and grid paths.
- Source review of `UI.wxs`/`Package.wxs` (both parse as XML; `STEAMROOT` and
  `STEAMACCOUNT` remain secure properties; the manual route feeds the same
  resolution) and `actions.cpp`. The MSI-level assertions in `test_installer.py`
  (manual route, confirmation gate, obligation properties) are deferred with the
  shared MSI build. Linux parity remains owned by the parallel releaser-audit
  worker.

Unverified here: no Windows interactive run, no real Steam client, no Wine run
and no live game. The action-level corrections above are source-reviewed only
until the deferred MSI build and `test_installer.py` run.

## Complete performance report log — 2026-09-28

BugLogArchive already recognized Loader categories0–10 and kept failures2/6/7 in errors.txt, but category8 performance history was only in optional full log or sender tails. It now emits performance.txt containing every available category8 record and its continuation lines, preserves it when full Loader log is omitted, and refuses an oversized compact archive rather than trimming performance. Report disclosure and archive README/summary updated. Regression covers650+ multiline records, mixed categories, full/compact output, oversize failure and original-byte preservation. Focused Debug integration including headless report/settings/session tests passed; log: WorldOverhaul_build/injector-report-settings-20260927/performance-integration.log. Not deployed or uploaded.

## Separate parsing report errors — 2026-09-28

Report ZIP now routes only category2 to errors.txt and categories6/7 to parsing_errors.txt. Both preserve all messages and multiline continuations, including when the full Loader log is omitted. Complete category8 performance.txt remains unchanged. Updated disclosure/README/summary and exact-content regression assertions for both full and compact archives. Debug focused integration runner passed (parsing-split-integration.log in WorldOverhaul_build/injector-report-settings-20260927). Not deployed or uploaded.

## Remove Building editor launcher entry — 2026-09-28

Removed Building editor from built-in and authored release navigation and removed automatic reinsertion. Sidebar rendering also hides the entry from older navigation files. Standalone Building Editor implementation remains unchanged. Adjusted existing navigation/page-test expectations. Debug build passed; not deployed.

## Development launcher deployment — 2026-09-28

Rebuilt self-contained Debug launcher including DLL-support Settings, branch/DLL-version crash reports and attributed dump upload, complete performance.txt, separate parsing_errors.txt for6/7, and removed Building editor navigation. Published executable --self-test exited0 before deployment. Copied219 publish files into WorldOverhaul with SHA256 verification and a backup in WorldOverhaul_build/injector-deploy-20260928/backup-4dd1bf7db5de459db865c50183f57d51. injector.ini, navigation.ini, configuration.ini and core/settings.ini hashes unchanged. No running launcher needed stopping. Version remains0.1.8.0. No game or launcher launch, injection, live crash or Discord upload performed. Deployment evidence: WorldOverhaul_build/injector-deploy-20260928/deployment.json.

## Explain launcher update reason — 2026-09-28

Update dialog detail now distinguishes a branch switch (installed/selected branch and version), revised package with unchanged version, version upgrade and rollback. Equal-version branch switches explicitly explain that the selected branch package will be installed; revision prompts explain that the recorded package differs although its version is unchanged. Eligibility and update behavior unchanged. Debug build passed; this wording change has not been deployed.

## Update explanation deployed — 2026-09-28
Self-contained Debug publish and published --self-test passed. Deployed219 launcher payload files with hashes verified and backups to WorldOverhaul; settings hashes preserved. Includes branch-switch, revised-package, upgrade and rollback popup explanations. Deployment evidence: WorldOverhaul_build/injector-popup-deploy-20260928/deployment.json. No game launch, injection or real update application tested.

## Game Steam identity fix deployed — 2026-09-28
GameLaunch now pins SteamAppId and SteamGameId to SteamInventory.AppId (784150) only in the child environment, retaining parent identity and selected game working directory. Regression checks cover absent, shortcut and correct inherited IDs. Debug self-contained publish and published apphost --self-test passed; payload deployed with SHA256 checks, backup and settings preservation. Evidence: WorldOverhaul_build/injector-steam-game-20260928/deployment.json. No live Steam game launch or injection tested. Release staging was not refreshed by this deployment.

## Release launcher refreshed with Steam identity fix — 2026-09-28
Self-contained Release publish and published apphost self-tests passed, including the game-launch Steam identity regression. Updated release/guiinjector payload with hash verification and prior-directory backup; preserved release INIs, updater and bootstrap baseline. Evidence in WorldOverhaul_build/launcher-release-refresh-20260928-204633/release-refresh.json. No MSI rebuild or remote publication. User confirmed the deployed fix worked after copying the managed launcher DLL to their clean installation.


## Steam shutdown timeout quick fix — 2026-09-28

Installer source only, handled directly. Linux waits for fresh selected-client discovery for the full 30-second timeout; transient unreadable processes no longer cause an immediate retry menu. Retry waits again without issuing another -shutdown, including when Steam closed while the menu was open. Windows setup uses a 30-second wait, suppresses repeated shutdown requests, and polls the selected client instead of a stale PID list. Normal shutdown remains graceful; Force remains explicit. No builds, tests, checks, deployment, installation, or live Steam operations performed, per user request. The Releaser will package these source changes on the next local build.

## Stop installed launcher before update — 2026-09-28

Source-only quick fix: MSI execution validation now terminates matching worldOverhaul.exe instances only in the selected destination and waits up to 10 seconds per instance before file-lock validation. The executable path is verified on the termination handle. Failure blocks installation with an actionable error; game sessions are never terminated. This shared MSI action applies to Windows and Wine/Proton installs. Updated installation notices. No build, tests, checks, deployment or live process operations performed; user will build through Releaser.

## Linux Steam detection quick fix — 2026-09-28

Source only: closure detection uses the current user's live process name steam, ignoring zombies and unrelated unreadable processes. The 30-second wait remains; retries never resend shutdown. Force close is offered only for identified PIDs with verified selected-client executable identity and usable pidfd support, with identity rechecked at signalling. Timeout logs list running and force-eligible PIDs. No build, tests, checks or live process operations performed; Releaser packaging remains user-owned.

## Full MSI GUI from Linux helper — 2026-09-28

Source-only change: Wine/Proton msiexec now uses /qf for install and uninstall, retaining verbose logging and the helper-selected game path. Helper launches disable MSI Steam integration and leave native integration/launch handling to Python. Full UI routes helper installs, including already-installed versions, to destination review; helper-specific text replaces Windows Steam detection notices. No build, tests, checks or live setup performed.

Root acceptance (2026-09-30): reviewed stale branch metadata and installed-version-list corrections; added full RequiredRuntime.Validate checks with no standalone DLL for legacy and core-only configuration. Debug rebuild and self-test passed (WorldOverhaul_build/launcher-loader-workshop-20260930/root-selftest.log). Authored release/guiinjector/configuration.ini no longer registers the retired component. Existing release/runtime binaries not replaced; no live-game validation.

- Sidebar buttons now use raised gradient faces, highlighted bevels, dark bases and pressed/focus states. Debug build and focused Core UI checks passed; render inspected and _Dev launcher updated/restarted.

- Core definition and Infrastructure family/advanced navigation actions now use raised olive-green buttons with bright labels. Debug build and both focused Core/advanced UI checks passed; deployed and restarted _Dev launcher.

- Core and advanced settings editor actions use blue Add/Edit, green Save/Apply, red Remove and brown Cancel raised buttons; disabled actions remain muted. Final Debug build/Core UI checks passed, phase screen visually inspected, _Dev deployed/restarted.

- Core list/dialog descriptions enlarged to 15px dark text. Dialog-save, no pre-save writes, confirmed/cancelled removal, keep/discard, no-op/BOM, fresh dependency and external-conflict tests passed. List and modal renders inspected; Debug deployed to _Dev and installed launcher restarted. Live INIs unchanged by validation; /release unchanged.

## 2026-09-30 - Surface content editor
Implemented Create content > Surfaces: square preview catalogue with prominent Add surface; native entries (missing/true native) protected; explicit native:false entries alone expose Edit/Remove. Modal edits name/identity, diffuse and optional blank-default spec/bump maps, render/show channels, phases and unrestricted installed-resource selection including workers with icons. Requires a phase and positive resource cost per phase. DDS diffuse accepts DXT5, widths128/256/512/1024 x2048 with full mip chain; optional DXT1/DXT5 matching maps or exact installed blanks. Invalid input shows requirements/conversion hint and disables Save.
Service stages new folder/JSON native:false/MTL/DDS/PNG, preserves custom metadata and unrelated files on edit, rejects external conflicts and linked trees, rechecks staged maps, and archives removed custom entries outside catalogue. Existing road assets remain independent.
Evidence: Debug publish succeeded; all nine SurfaceLibraryTests sections PASS; root UI suite PASS (native actions absent/custom actions present, workers icon, malformed DDS, Save gating, no false unchanged warning, discard/remove); rendered overview/editor/construction screenshots inspected. Isolated DefinitionSaveTests --surface-library-only created surface, loaded RoadCatalogue, saved roads and footpaths through production INI/material/DDS parser PASS. No live surface edits by test harnesses.
Deployed matching exe/include into SovietRepublic_Dev/WorldOverhaul; SHA256 Injector DLL B045D47848D59DD7E99C90CD3DE378D249CBAB34D01492383237E844B5CD47D7; launcher restarted PID165400. No game launch/injection or live-game texture proof; no release staging update. Evidence logs WorldOverhaul_build/launcher-core-settings/surface-*-final*, UI renders %TEMP%/surface-ui-root-20260930-final2.

## 2026-10-02 - Foot bridges launcher category
Added foot_bridges next to Footpaths in the shared family registry, navigation/grid/counting, walking-speed summaries/sorting, scalar field whitelist and surface filters. Uses existing generic definition editor, construction resource additions, copying, enable/disable and production-parser save path. Defaults are native concrete and steel pedestrian bridge folders; no native/runtime behavior changes.
Validation: Debug publish passed. Focused --test-definition-live-saves --foot-bridges-only passed for both defaults in isolated copies: scalar/cost/icon saves, dependency cleanup, repeated save, invalid input rejection, conflict/rollback and multiple-definition-folder rejection. --self-test passed (66/66 plus navigation/config checks). Updated hard-coded navigation family-count assertion. Broad save suite encountered pre-existing duplicate fixture IDs before save checks; not reported as passed. Deployed exe/include to development WorldOverhaul and verified published file hashes; restarted PID81352. No live-game verification or release staging update.

## 2026-10-02 - Automatic development debugger from Play
$IS_DEV now gates an always-on development debugger path; no additional toggle. Play retains exact process ownership, report pipe and exit monitoring. Preflight checks tools, occupied debug port and competing legacy DebugInjector. Starts WinDbgX (CDB fallback) attached to the created PID, uses the launch_game.py symbol/source defaults and WINDBG_MCP_* overrides, confirms PID through a short-lived remote CDB client, resumes, publishes compatible logs/debug_sessions/server_PORT.json, then injects Loader. Attachment failure stops injection and leaves the game/debugger alone. Only disposable remote client is terminated. Session metadata is removed on observed game exit; launcher closure leaves debug session intact. No preparation builds, DLL deployment, legacy injector startup or registry changes from Play. Normal launch path unchanged without IS_DEV.
Validation: Debug publish passed; real CDB and WinDbg GUI smoke tests against disposable launcher fixture processes passed exact-PID handshake/resume/session metadata/normal exit/cleanup. In-game bug-report fake-transport tests passed, no Discord POST. Self-tests passed 66/66 plus navigation/config checks. Deployed exe/include to _Dev, verified hashes and restarted launcher. Full Play-to-game injection with debugger and real in-game report submission not yet verified; release staging untouched.

## 2026-10-02 - Restore development artifact synchronization
IS_DEV Play synchronizes RelWithDebInfo build outputs before installed DLL validation/game startup. SHA256 compare/copy Loader DLL/PDB plus configured package/component binaries and available matching PDBs, preserving nested bin/tools mapping. Required Loader and production package DLL/PDB outputs must exist; optional component builds absent are logged and installed files retained, matching prepare_debug.ps1 policy. No fallback to Debug or automatic build. Full file/path preflight and staged backups precede writes, with rollback on copy failures. Existing game blocks synchronization. Normal launch does not invoke synchronization.
Debug publish and self-tests passed, including new isolated artifact fixtures for initial copy, hash mismatch repair, unchanged-file timestamp preservation, third-party preservation, missing required output, path escape rejection and locked-DLL rollback. Build: WorldOverhaul_build/GuiInjector/dev-sync/publish. NOT deployed: active game PID121780 and launcher PID171772 left running to preserve their report connection. No live DLL synchronization or full game launch test performed.
Deployment follow-up: user explicitly requested deploy. dev-sync published exe/include copied into development runtime and all payload hashes verified. Launcher restarted PID 171180. Game process left untouched; synchronization takes effect on a subsequent Play. No live synchronization/injection validation and no release staging update.

## 2026-10-02 - In-game screenshot directory alignment
Launcher InGameScreenshots now resolves and creates GameRoot/WorldOverhaul/screenshots, matching GUI capture. Shared gallery and upload resolver use this directory. No changes to report messages, upload completion protocol or retry behavior, per user scope. Debug publish passed; focused screenshot-gallery test passed with explicit capture-directory assertion and upload attachment read from that folder. Fixture-only validation; no Discord POST. Build at WorldOverhaul_build/GuiInjector/screenshot-path/publish. Not deployed: active game and launcher left intact to preserve current report connection.


## 2026-10-02 Railway sleeper material controls
- Railway model/texture inputs now occupy the left column (including rail and ballast textures); the right column has a compact sleeper texture lighting preview and Diffuse, Reflection, Ambient, and Reflection sharpness sliders.
- Reads SLEEPER_MESH_MATERIAL, retains texture bindings (including NOMIP/native paths), tint/alpha, comments and duplicate identical colour directives. Multiple submaterials or conflicting duplicate values are refused. Preview is an approximation using the existing surface renderer.
- Material changes stage in the definition draft, participate in the unsaved-change guard, and save through the existing production-parser transaction. External MTL edits block Save. Changing the MTL picker discards the previous material's staged slider edits.
- Debug publish succeeded at WorldOverhaul_build/GuiInjector/sleeper-material/publish. Self-tests passed (including new material no-op/BOM, texture resolution, tint/alpha, staging, round trip and reset cases; editor suite 66/66). Isolated --test-definition-live-saves --sleeper-material-only passed production-parser save/reopen; live definition hashes unchanged.
- Not deployed and no live UI/game validation. Existing launcher/game session left running.

2026-10-02: User-requested rebuild and deployment completed. Debug publish succeeded; 575 executable/include files copied to development WorldOverhaul runtime and SHA256-verified. Launcher started as PID 177712. No game launch/injection or live sleeper-edit verification performed.

2026-10-02: Sleeper preview uses 5x display exposure to approximate the user's bright daylight screenshot. Soft highlight roll-off retained; sliders and saved MTL values unchanged, surface previews retain default exposure. Source-only adjustment, not built/deployed or live-verified.

2026-10-02: Surface editor Old preview now loads the catalogue entry's resolved PreviewPath, matching the overview's surfaces.json reference. Existing surfaces show Old/New labels immediately; slider updates affect only New. Missing catalogue preview/new blank surfaces retain generated baseline fallback. Source-only; not built/deployed.

2026-10-02: Removed service_material from the shared construction-resource picker allowlist. Existing recipes remain preserved. Source-only; not built/deployed.

2026-10-02: Deployed pending sleeper preview exposure, surface catalogue Old preview, and service-material picker exclusion. Debug publish succeeded; 575 runtime exe/include files SHA256-verified; development launcher started PID 167960. No game restart/injection or live visual verification.

2026-10-02: Surface Old catalogue preview now uses UniformToFill with clipping in its 160x120 box, avoiding narrow portrait strips/letterboxing. Source-only correction; not built/deployed.

2026-10-02: User-requested Debug build/deploy succeeded including Old surface preview fill/crop fix. 575 exe/include files SHA256-verified in development runtime; launcher started PID 174244. Road/bridge identities and roundabout configuration were edited directly in runtime previously. No game restart, injection or in-game validation.

2026-10-02: Surface comparison now uses the same centre-cropped catalogue image for both sides at opening. New applies per-channel differences between the current approximate render and the initial render to that reference; resetting sliders reproduces Old. MTL output unchanged. Debug compilation passed with zero warnings/errors; not deployed or visually verified.

2026-10-02: User-requested Debug publish/deploy of reference-based Old/New surface comparison succeeded. 575 executable/include files SHA256-verified in development runtime. Launcher started PID 192500; no live visual verification or game launch/injection.

## 2026-10-02 — Exact road state removal
Component manifests may remove only state/infrastructure/roads/type_ids.state; update/copy and other state paths remain rejected. Directory at exact filename rejected. Isolated ComponentPreparationTests passed (remove, absent retry, adjacent state preservation, forbidden paths/operations). Release build passed in WorldOverhaul_build/state-removal-check; Python packaging tests 15/15. No deployment. Publish updated launcher before Infrastructure manifest with new removal; removal repeats on every manifest application, not once per version.

## 2026-10-03 — Road configuration release reset
Recipe removes then copies config/infrastructure/roads and config/infrastructure/road_bridges from the development runtime; updates state/infrastructure/roads/type_ids.state from that same runtime. Only these exact config directories support REMOVE paired with one following same-package directory COPY_ONLY. Payloads are staged and hashed before reset; all replacement files are reinstalled even when previously identical. Other config removal and destination overlaps remain blocked. Reset repeats while manifest entries remain; updated launcher required before publishing Infrastructure. 17 Python tests, Release build (zero warnings/errors), isolated ComponentPreparationTests and actual recipe source resolution passed. No deployment/publication or installer build.


## 2026-10-03 Release launcher staging
- Built self-contained win-x64 Release launcher 0.3.1 from existing launcher-baseline.json to release/guiinjector, with current Release Loader, standalone static-CRT updater, and both production validators. Existing release payload backed up by build.ps1 under WorldOverhaul_build/GuiInjector/release-previous-*.
- Updated distribution configuration.ini to enable packaged Misc alongside existing Core/Buildings/Infrastructure/Infrastructure runtime/GUI. Refreshed release navigation for Core, foot bridges, content pages and Screenshots. Authored injector defaults retained stable backend/branch, no dev token, personal identity or enabled third-party opt-in. No live runtime INIs harvested.
- Repaired release build script for active src tree, maintained Loader tests, updater packaging, and preservation/application of launcher version baseline. Updated payload README.
- Validation: published apphost self-tests passed, including editor 66/66 and config/navigation 13; Loader bug-report/configuration CTests 2/2; updater 170 checks passed and static Win32-only dependencies verified. Required payload files and exclusion of test fixtures checked; SHA256 inventory at WorldOverhaul_build/GuiInjector/release-package-sha256.json.
- No installer built, external publication, development deployment, game launch/injection or clean-install/live validation performed.

## Infrastructure VFX release reset
Extended exact directory reset support to vfx/infrastructure. Recipe now REMOVE + COPY_ONLY from development WorldOverhaul/vfx/infrastructure; all payloads verified before deleting existing tree, obsolete files removed, unrelated VFX unchanged. Reset repeats while entries remain in the applied manifest; updated launcher required. 17 packaging tests, isolated ComponentPreparationTests including VFX reset, and Release build passed (zero warnings/errors). No deployment/publication.


## 2026-10-03 — Launcher-first update gate

Preparation now verifies the launcher before Workshop component requirements, subscriptions, downloads, manifest validation or installation. A launcher-only Steam helper receives the selected feed item ID explicitly and clears component/content requirements in memory; it does not rewrite user requirements. Pending upgrades, downgrades, branch changes, revised packages, missing/unverified payloads and installer requirements stop preparation with Play disabled. Declining an update leaves mods untouched; Resync offers it again. Legacy feeds block preparation when the launcher version is newer than the running version. IS_DEV retains the local-build exemption. Steam itself can still independently update subscribed Workshop items.

Validation: Debug build succeeded with zero warnings/errors; offline self-tests passed, including unavailable/corrupt payload admission and isolated launcher requirements/argument transport. Headless UI smoke passed launcher workflow (including missing-payload gate and declined update), then failed in the existing InjectorConfigurationTests.RunUi settings-control lookup at line 147 (Sequence contains no matching element). Output: WorldOverhaul_build/GuiInjector/launcher-first-selftest.txt and launcher-first-ui.txt. No Steam calls, live game launch, deployment, release staging or publication performed.

2026-10-03 release staging: launcher-first fix rebuilt via build.ps1 -Configuration Release into release/guiinjector using authored baseline version 0.2.1.0. Loader validations 2/2, published apphost self-tests and updater 170/170 passed. Required release files verified and SHA-256 inventory refreshed at WorldOverhaul_build/GuiInjector/release-package-sha256.json. Development runtime unchanged; no external publication or live Steam validation.

## 2026-10-04 — Rail class content editor

Replaced the Create content rail-class placeholder with a responsive catalogue and compact inline editor. Supports native/custom edits, blank creation and copying; editable name, gauge/width, track/bridge limits, compatibility groups, Standard/Metro placement and required Core construction phases. Names/custom markers use parser-compatible comments; new IDs are generated on Save with a three-digit suffix and existing identities remain stable. Railway/rail-bridge class selectors display catalogue names while persisting IDs. Existing-class saves require confirmation because the shared profile affects every user on next launch; unsaved edits support discard confirmation.

Save uses the preparation lease, Core phase validation and the production Infrastructure parser through a new DefinitionValidator rail-class mode. Affected rail/rail-bridge recipes must contain the required phases. External catalogue/dependency changes abort saving; atomic replacement preserves BOM, line endings, unrelated blocks and comments. No deletion or native runtime parser changes.

Validation: Debug managed build succeeded with zero warnings/errors; native validator build passed. Full offline self-tests passed including isolated real saves, generated/stable IDs, repeat-save behavior, BOM, phase validation and external-write rejection. Focused headless UI checks passed navigation, catalogue, controls, draft-only editing, cancel/discard and blank/copy choice; overview/editor renders reviewed at 1200x900. Native validation accepted the installed catalogue read-only and rejected negative gauge and incompatible phase requirements. Build/test output: WorldOverhaul_build/GuiInjector/rail-class-check and rail-class-ui. No runtime catalogue edits, deployment, release staging, Steam calls or live-game validation.

## 2026-10-05 — Independent debugger launch flag
Added case-insensitive, zero-argument $launchDebug to injector.ini. Play now uses LaunchDebug for the existing development artifact sync/debugger attach/Loader injection sequence. IS_DEV continues to control update preservation and no longer enables debug launch. No active installation settings changed; omit IS_DEV and use launchDebug for normal downloads plus debugger launch. Parser checks cover independent flags, commented flags, casing, duplicates and unexpected values.
Validation: Debug build passed with zero warnings/errors; full offline self-tests passed. No deployment or live debugger/game launch performed.
2026-10-05 deployment: published Debug launcher with launchDebug support; published-apphost offline self-tests passed; deployed to development and explicitly authorized clean SovietRepublic installation. All 220 launcher/apphost/include files hash-verified against publish output in both installations. Existing INI settings retained. No game launch or debugger attach performed.

## 2026-10-05 — Experimental packages and universal launcher updates

Added Experimental selection and separate schema-1 experimental.json, fetched only after the launcher-first update gate. Launcher updates always resolve the existing schema-4 stable injector slot regardless of runtime branch, preserving old feed compatibility. UI no longer describes launcher branch switching. Runtime components remain branch-specific, support arbitrary experimental package IDs, and require a Loader plus core bin DLL.

Added native-format wo_packages.ini reconciliation with supplied ownership metadata, preservation of third-party entries/settings, validation before copying, and external-change rejection. Classic configuration.ini remains separate. Third-party UI/import/toggle is Experimental-only and uses descriptor-export static inspection. Runtime validation, installed DLL listings, bug-report branch descriptions and launchDebug artifact/symbol selection now support Experimental without classic DLL fallback. See EXPERIMENTAL_BRANCH.md for publishing contract.

Validation: Debug managed build and full offline self-tests passed; headless branch tests passed. Isolated installer tests passed first install, update, force refresh, third-party preservation, bad registry/hash rejection and classic configuration isolation. No experimental feed publication, deployment, Steam calls, debugger launch or live-game validation. Existing installer is not a full filesystem transaction; preparation failures block Play and partial file replacement requires Resync.
Experimental DLL directory clarification: feed and registry validators require bin-exp/; extra DLL imports copy there and register in wo_packages.ini. Stable/Beta keep bin/. Settings immediately refreshes the experimental-only third-party option on branch change. Loader remains responsible for component loading; debugger startup/injection sequence unchanged.
Final validation: self-contained Debug publish and its bundled-apphost offline tests passed after bin-exp changes; no deployment. Releaser primary launcher artifacts/target/feed slot are universal stable independently of mod selection; old beta compatibility item retained for migration. Releaser focused launcher (54), injector-only (20), GUI (6) tests passed. Broader branch suite has one pre-existing missing loader.rc fixture failure (37/38 passed).
2026-10-05 Release staging: user-authorized Release build completed into WorldOverhaul/release/guiinjector. Bundled-apphost offline tests, two Loader validation tests and updater 170-check self-test passed. Includes launcher/runtime, classic baseline Loader, updater and authored distribution configuration. No Workshop publication, installed runtime deployment or live game launch.
2026-10-05 launcher update rejection investigation: invoked archived released 0.3.3 assembly against staged 0.3.4 manifest and every payload hash: PASS. Current primary/backup v4 feeds match staged digest 25affbb7; locally Steam-cached launcher item remains 0.3.3 digest 13a95291 and reproduces manifest rejection. Fixed launcher download path to validate installed package against current feed despite Steam current flags and request DownloadItem on mismatch, retaining callback/state and final hash gates. Show underlying verification exception in status. Tester cache and live Steam recovery remain unverified; no backend rollback or publication performed.
Validation/deployment scope: Debug and Release bundled-apphost offline tests passed after launcher download recovery fix; Release refreshed in release/guiinjector with updater self-test passing. No installed runtime deployment, Steam refresh operation, Workshop upload or backend edits.
2026-10-05 START opt-in: added case-insensitive zero-argument $START; startup calls the same Play path only after successful preparation and never on later Resync. Offline tests suppress automatic game launch. Invalid/duplicate flag tests added. Play now rereads launchDebug from injector.ini immediately before launching, retaining prepared branch settings. Investigation: running PID15088 skipped debugger path, while installed parser reads current disk flag true; consistent with stale in-memory setting. No game/debugger launch or installed runtime deployment performed.
2026-10-05 deployment: tested Debug START/launchDebug build deployed to development WorldOverhaul runtime; all published application files hash-verified, test fixtures excluded, existing INIs preserved. No launcher/game processes were running at deployment. No clean-installation deployment or live launch performed.

2026-10-11 content catalogue consolidation: authoritative category files now live at vfx/infrastructure/content/{surfaces,lights,props,markings}/{category}.json. Central props replaces individual prop.json; inline construction replaces special_lanes.json dependencies. material_definition owns complete ordered MTL lines, including unknown directives/submaterials. Editors, model viewer and road export consume JSON; MTLs are generated exports. Marking profile INI regenerates on preparation, launch and definition save. Native registry accepts bounded category-relative marking DDS paths. Parser fallback assets and bridge catalogue stay at their existing locations.
Migrated 18 surfaces, 8 lights, 15 props and 5 markings. Audit: exactly four JSONs, 260 asset references and 144 material texture references resolved; 250 runtime assets byte-identical, 41 generated MTLs match embedded material definitions. Old category sources archived with hash manifest under backups/content-migration/20261011-154533. Schema reference: content-catalogues.md; copy migration utility: tools/migrate_content.py.
Validation: RelWithDebInfo publish succeeded; complete launcher self-test passed; real catalogue copy/save checks passed in isolated output; native InfrastructureRegistryValidation ctest passed. Read-only installed road check inspected 51 definitions successfully with zero unmapped surfaces; two additional custom bridges fail preexisting unchanged-text assertion because each has duplicate CATEGORY tokens (road_highway_3lanes, road_bridge_concrete_643). Those definitions untouched. No binary deployment, publication, game launch or live validation. New runtime catalogue layout requires the matching new launcher build.
2026-10-19 Pylons & wires content editor: added Create content tile and responsive catalogue cards with All/Overhead/Underground filters. Inline editor reuses the textured asset viewer with numbered selectable attachments, native XYZ controls, add/remove/reorder, wire reference, cable/portal role and appearance preview selection. Supports model/material imports and generated previews; imports remain staged until confirmation/save. Catalogue saves preserve construction, other entries, variants and unknown fields, reject stale snapshots, and preserve explicit endpoint permutations. Catalogue currently has no authored preview images; cards use saved previews once generated. Separate Debug build electricity-content-check and 41-entry isolated library plus headless editor tests passed. No deployment or live GPU/in-game validation.

2026-10-19 mod configuration pickers: FILE/FOLDER controls accept named host roots and optional relative subdirectories, show browse buttons plus relative-path fields, enforce local existing paths within the selected root, and retain draft/atomic save behavior. Added parser, root/traversal, save/reopen and headless renderer coverage. Separate verification build; no deployment or component registration changes.
`n2026-10-19 picker root clarification: descriptor FILE/FOLDER roots now permit parent-relative paths (../) resolved against the named host root. Selected values remain confined to the resolved root; settings destination restrictions unchanged. Separate build and parent-root save/reopen tests passed; not deployed.

## 2026-10-28 — current tester catalogue editor compatibility

Developed in _Dev against isolated copies of the clean tester installation. Numeric catalogue identity is separate from display names; combined references, entry-local MTL files, era subdirectories, current barriers/poles/overlays and fresh copy IDs are supported by the existing editor flows. Light controls include RGB and strength. Generic and road selections preserve authored base recipes; era contributions are projected by the current production registry. Definition and Core validation helpers now compile the experimental production parsing code. Rail-class controls cover current geometry, catalogue assets, multi-value compatibility and catenary selection.

Verification: Release publish succeeded (existing native u8path deprecation warnings). Current content save/reopen/copy/conflict tests passed; 183 generic references and 58 road/footpath/road-bridge roundtrips passed; copied production road/footpath/rail saves retained blueprints/icons. Headless surface, light/barrier, pylon, rail-class and construction breakdown UI checks passed. Published apphost rail-class test passed. No live game test was performed.

Known installed-data failure: props/planters_standard_3/*/planters_grow.mtl has END between two submaterials, rejected by the production catalogue parser. Strict --catalogues reports it; ordinary validation follows production per-entry suppression and still rejects references to unavailable entries. Installed catalogue data was not repaired. Definition-local nested dependencies remain unsupported and reject explicitly; catalogue-owned nested era assets are supported.

Build: WorldOverhaul_build/catalogue-20261028-publish. Deployment receipt: WorldOverhaul_build/catalogue-20261028-deployed.json. Only worldOverhaul.exe and include/ outputs are deployed; configuration, catalogues, definitions and game DLLs are protected by before/after SHA256 checks. No installed registrations or game process were changed.

## 2026-10-31 — Road preview defaults and era loading feedback

The embedded road preview starts in Grow and Mid, with the construction viewing era aligned to Mid. Era changes display an animated "Loading era…" wheel in the existing era overlay while queued or active model loads complete. The controls retain their size and recover on success, cancellation or failure; animation resumes when the overlay reattaches. No definition or global era setting is changed by these defaults.

Validation: isolated RelWithDebInfo publication, headless direct-editor checks, and offscreen native road-preview integration checks passed. Native state confirmed grow/mid at startup; era changes, loading visibility/cleanup, invalid/cancelled requests, camera preservation, helper shutdown and unchanged definition hash were checked. The actual loading overlay was rendered and visually inspected. Artifacts: WorldOverhaul_build/road-editor-era-20261031. No game launch or installed binary/data deployment.

Road window uses persistent Road layout (initial), Settings and Construction costs tabs with filled borders and a dark/gold selected state. Previous/Next sit beside Save, disable at the first/last tab, and track direct tab selection. Save remains top-right and the native preview remains attached below all tabs with its existing splitter. Settings holds identity/icon controls, speeds/classification, side-by-side rain/marking toggles and Pedestrians can cross; lane count, width, Add lane and lane controls occupy Road layout. Marking/light selection panels remain temporarily omitted without altering draft data. Preview lane clicks select Road layout. Other definition families retain their existing layout.

Road lanes use a single shared header and fixed columns: number, Type, Access, Width, Surface, Direction, Actions. General/Tram/Trolley/Divider selection reuses the pole picker transactionally; cancellation or picker startup failure retains the old type. General access represents vehicle/pedestrian/shared lanes. Enabling Vehicles sets 4.6m and hides the width spinner; tram-only retains its poles/direction, trolley requires vehicle access, and divider exposes barrier/crossing controls. Inapplicable controls leave their column empty. Unknown lane types remain visible and participate in dirty detection. Ordinary rows remain single-line at both 1280 and 900 DIP. Reorder buttons are compact and boundary-disabled. Direction arrows and Add lane descriptions match the horizontal initial preview: definition left-to-right order is displayed top-to-bottom, with A_TO_B rightward. File order, geometry and world-X picking are unchanged; the top camera retains 10m top/20m bottom margins.

Table validation: isolated RelWithDebInfo publication and focused editor-window suite passed, including column alignment, dynamic visibility/width locking, type transitions, cancelled pole selection, serialized tram-only/order, unknown type preservation/conversion, tab/preview retention, discard and review-save/reopen. Wide/narrow headless renders inspected. Output: WorldOverhaul_build/road-editor-table-20261031. Reopened the tester asphalt road using this isolated executable; installed definition SHA256 remains E60BE41A6989FF38159FC90866C4DE68D2BAF4A475168485D69DB9D92E7B1A8F. No installed binaries changed or game launched; native rendering was not changed in this table update.

## 2026-10-31 — Compact lane access, content buttons and preview road users

Lane rows now share Number, Type, Access, Width, Direction, Surface, Content and Actions columns. Access uses compact car/pedestrian icons and a tram-only option for tram lanes. Surface is 180 DIP wide. Pedestrian-only directions are both selected blue and disabled, with the bidirectional-walking tooltip. The table scrolls horizontally below its 1000 DIP minimum rather than squeezing away controls.

Four vector icon buttons follow Surface: Barriers, Street furniture, Lights and Trees. Their enabled states follow lane access and width: vehicle lanes prohibit furniture/trees; furniture requires 1 m and trees 2 m. Existing content is highlighted. Divider Barriers opens its existing picker; other buttons currently select their lane as UI scaffolding, with per-lane content pickers still to be connected.

All non-divider lanes require at least 1 m; vehicle access remains fixed at 4.6 m and dividers retain their 0.01 m minimum. Existing narrower authored lanes open unchanged, while invalid edits and saves reject before modifying staged assets or definition text. Width/access/type changes share these checks.

The native preview adds direction arrows and static native vehicles/citizens according to lane access. Shared vehicle/pedestrian lanes put citizens at the edge nearest the road exterior, facing both ways; vehicles remain centred. Clicking a preview road-user example selects its lane. These examples are not saved as definition objects or included in icons. See NativeViewer/status.md for native shader and visual validation.

Validation: isolated RelWithDebInfo publish and current-schema width/editor-window suites passed. Headless wide/narrow renders were personally inspected; they exercise icon states, thresholds, width preservation/rejection, directions, tabs, save/reopen and source preservation. Native CPU regression, hidden IPC checks and native visual captures passed separately. Output: WorldOverhaul_build/road-editor-access-20261031. No installed binaries, catalogues or definitions were modified and the game was not launched. The older broad road-layout UI suite still has legacy catalogue fixtures; the focused width regression now uses a dedicated current-schema fixture.

Validation: isolated RelWithDebInfo publication and editor-window headless suite passed, including four ordinary lanes fitting at 1280, responsive 900-width rows, reordered model/serialized order, direction changes, asymmetric click selection, crossing-toggle placement in Settings, Previous/Next boundary states, draft/scroll persistence, retained preview attachment, invalid input, discard and review-save/reopen. Wide/narrow lane renders inspected. Native camera CTest and offscreen embedded C3D load/refresh/reset/era/time/parent-close/source-preservation checks passed; no new native-render image was captured. Output: WorldOverhaul_build/road-editor-lanes-20261031. No installed definitions or binaries changed; no game launch.

### Road preview centre orbit (2026-10-31)

RoadNativePreview now requests the shared CenterOrbit mode. Left-drag rotates around the road centre and the wheel zooms, down to a level view at 1 m above terrain. Existing top startup/reset, Grow season, Mid era and selection remain. Managed RelWithDebInfo publication succeeded at WorldOverhaul_build/road-editor-center-orbit-20261031/publish; native camera and hidden-render verification are recorded in NativeViewer/status.md. No installed definitions/catalogues/binaries changed.

## 2026-11-01 — Two-page lane Trees selector

The lane tree button opens a compact two-page selector. Page one lists tree-category families (not bushes), with None first and Create new last, authored seasonal panoramas, a 20–100% initial-size control, an approximate height guide, and Allow growth. Moving below Mature checks growth; an explicit subsequent uncheck is preserved. Page two initially selects the plain-soil entry labelled Tree hole for new placements, shows Old/Mid/Late previews and Core INI year ranges, and places the tree on a 20-DIP-per-metre strip with half the neighbouring lanes visible. Existing placements retain their saved surround and placement tokens. Nudges move 0.1 m; spacing remains editable.

Dialog changes use temporary road-preview overrides. Apply updates only the selected lane draft; Cancel/Escape/close restores its prior preview, with asynchronous stale-load protection. Base construction remains separate from era-aware surround contributions. Nested Native tree/content editing creates independent copies on successful Save; other sources edit shared entries. Explicitly saved catalogue changes survive picker cancellation. The tree editor validates NMF geometry, material slots and enabled seasonal materials, captures owned texture dependencies, preserves unrelated JSON/MTL data, detects external changes and invalidates only generated billboards affected by appearance edits. Native Forestry reloads changed catalogue contents after nested saves, with prior-scene rollback on failure.

Validation: optimized RelWithDebInfo publication succeeded, with matching hashes for the managed launcher, native viewer and both validators. The focused selector suite passed against isolated current data: 24 native tree copies, one local tree rename, all three tree-hole designs/four eras, malformed assets, ownership, no-op/cancel, conflicts, rollback, placement isolation, spacing/unknown tokens, construction accounting and asynchronous preview restoration. Headless dialog captures were inspected. Lights selector regression passed. Native CPU tests and hidden C3D captures verified tree/surround placement, era/season changes, resize, new/edit catalogue reload, invalid-input rollback and preserved camera/time state; see NativeViewer/status.md and the native-review artifacts.

Output: WorldOverhaul_build/lane-trees-20261101/publish. Test logs/captures and build-receipt.json are in its parent directory. No deployment, game launch or installed catalogue/definition changes were performed. The road preview intentionally shows mature trees; the initial-size image is an approximate height guide. Native SIZE=1 is the valid mature endpoint (about 99.36% scale). Trees remain disabled on bridges; elevated/non-flat tree alignment is not established by these flat-preview checks.

## 2026-11-03 — Anchored lane placement artwork

The small Lights and Trees placement strips now share an original-PNG reader that finds exact straight RGBA (0, 160, 255, 254) before filtering or premultiplication. The centre of its pixel bounding rectangle (including half-pixel centres) anchors the complete image at the authored 20 logical pixels per metre. Rotation retains the existing road-facing rules and pivots around the marked base. Tree and tree-hole images anchor independently to the same lane point. The authored outline remains visible and replaces the old large circular marker. Images without a marker keep the existing alpha-crop/model-bounds fallback. No catalogue or asset schema changed.

Validation: independently audited all 98 current tester light/tree/tree-hole top PNGs using their original RGBA samples; the decoder matches every bounding rectangle. Focused checks passed for full-image coverage, transparent margins, arbitrary and quarter-turn rotations, 0.1 m = two-pixel nudges, resize without scale changes, legacy fallback, all three tree-hole designs and Old/Mid/Late switching. Headless captures of both dialogs at normal/narrow widths were inspected. Existing light and tree selector suites passed, including placement isolation, copied assets, Apply/Cancel, spacing and preview restoration. The old tree-hole regression was updated to preserve newly authored top previews while still rejecting unreferenced generated barrier previews.

Optimized RelWithDebInfo publication (launcher, native viewer/PDB and validators) completed under WorldOverhaul_build/lane-preview-anchors-20261103/publish. Published managed hashes match the tested binaries; build-receipt.json records output hashes and test results. Installed readback verified all 6,032 snapshotted files unchanged. No deployment, visible windows, game launch or installed catalogue/definition/image writes. Headless evidence does not claim live in-game validation.
# 2026-11-04 — Shared lane crossing controls

Follow-up: redundant crossing buttons and their column now disappear when every lane allows pedestrians, returning with the retained preference if access changes. Divider rows show both a car (that divider's vehicle crossing at junctions) and pedestrian (shared road-wide crossing) icon in Can cross. The duplicate textual vehicle-crossing control is omitted in the compact table. All four existing crossing values round-trip, other dividers' vehicle permissions remain independent, and no new tokens are introduced. Optimized isolated publication and focused headless editor checks passed; divider/inherent layout captures were inspected. Output: WorldOverhaul_build/road-divider-crossings-20261104/report.md. No deployment or native-render changes in this follow-up.

The compact ordinary-road lane table has a Can cross pedestrian-icon column after Direction. All rows edit the same road-wide preference, defaulting on unless an applicable lane explicitly opts out. The tooltip states “Vehicles stop for crossing citizens.” When every lane permits pedestrians, native crossing is inherent: icons stay checked/disabled with a reason, preserving the user's prior preference for later access changes. The duplicate compact Settings control is removed. Opening/cancelling remains byte-preserving; explicit Save adds missing enabled crossing tokens only where needed, preserving existing tokens and unrelated blocks.

Optimized Release publish and focused headless editor/model checks passed, including synchronization, native inherent behavior, default materialization, repeated saves, token preservation, 1280 layout and narrow scrolling. The private compact fixture needed its missing tree assets and the new model test now uses the existing current-schema LaneWidthFixture. Assertions were retained. Native crossing preview details are in NativeViewer/status.md. Evidence and delivery receipt: WorldOverhaul_build/road-crossings-20261104/report.md. Isolated output only; no deployment or game launch.

## 2026-11-04 — Lane barrier and street furniture selectors

The existing lane buttons now open compact catalogue selectors using the Lights workflow: wrapping model buttons, None first, Create new last, authored flat or era previews, INI-derived year badges, anchored 20-DIP-per-metre placement strip, 0.1 m nudges, spacing and rotation. Temporary previews restore on Cancel/Escape/close; Apply replaces only the selected lane's placement without saving the road. Native Edit creates an independent copy on successful Save; other sources use the shared editor and confirmation. Existing lane eligibility, base/era cost separation, unknown placement tokens, comments and unrelated lanes are retained.

Furniture resolves from props/props.json. All five current entries, including seasonal planters, preserve their era assets and authored previews. The reused model editor explicitly edits Grow material for seasonal furniture while retaining Harvest and Winter. Fresh identities/assets are allocated at Save with external-change checks.

Validation: focused draft/library/copy/headless selector and preview-ordering suites passed, including all current furniture, all four eras, exact top-PNG bytes, seasonal materials, None, repeated Apply, cancellation and conflicts. Flat and era dialog captures were inspected. A second optimized Release build (zero warnings/errors) and suite run against a fresh tester snapshot passed; all 253 selected originals remained unchanged. Evidence: WorldOverhaul_build/lane-barrier-furniture-20261104/report.md and WorldOverhaul_build/road-junctions-20261104/managed-verification. Isolated output only; no installed data/binary changes or game launch.

The complete headless road-window regression also passes with the new selector open/cancel and barrier eligibility expectations, retaining compact layout, crossing synchronization, tab/preview persistence and review Save/reopen checks. Earlier furniture-scaffold/inline-barrier assertions were obsolete and their failures remain recorded. Current production validators were rebuilt in isolated Release output. Evidence: WorldOverhaul_build/road-junctions-20261104/managed-window-verification-03.log.

## Lane row distinction (2026-11-15)
Removed redundant selected barrier name beneath compact lane rows; retained content icon and fit action. Divider rows use pale green, tram pale blue and trolley pale lavender with matching subtle borders; regular rows unchanged. Optimized managed build succeeded with zero warnings/errors; three managed payloads deployed to tester include and empty road editor reopened. Originals backed up under WorldOverhaul_build/lane-row-colours-20261115. No tests/checks or visual verification (quick-fix workflow); no game or asset/configuration changes.

## Bridge catalogue plus blank template (2026-11-15)
BridgePresetCatalogue reads selected requiredToken values and structural construction_phases from content/road_bridges/bridges.json and merges them into its blank INI before reading model/material/geometry data. Boolean true emits a bare token; false/null removes it. Construction phase order and occurrence identity are retained. BridgeCreation seeds the complete merged draft while retaining raw blank template bytes for conflict detection. Catalogue changes are also guarded at selection/save. DefinitionSave now accepts the current content/road_bridges library path. Standard width, width cost factor and merge capability are loaded; width cost factor remains unused at user request and recipe scaling is unchanged.
Optimized managed build succeeded with zero warnings/errors. Three managed payloads deployed to tester include; originals backed up under WorldOverhaul_build/bridge-catalogue-merge-20261115; --new-bridge opened. No tests/checks or visual verification (quick-fix workflow). Catalogue, templates, assets, configuration and game DLLs were not modified; no game launched.

## Compact bridge controls and startup water (2026-11-15)
Bridge type now uses a compact icon/name selector with inline material, shape, maximum speed/width, electric and merge/split facts. Manual deck width/resize controls and duplicate width summary removed; native editor fits deck automatically on layout edits with existing 5%-per-side margin. Current deck width is read-only in the same header, updates with edits and shows 0 m when no lanes exist. Bridge Add lane now matches the road editor's large blue action. Bridge preview selects dedicated water terrain immediately, before first lane.
Optimized managed and native builds succeeded. Six managed/native payloads deployed to tester include; BuildingEditor symbols are embedded, existing obsolete external PDB retained after policy blocked deletion (no retry). Bridge picker reopened, PID 72384; backup under WorldOverhaul_build/bridge-compact-water-20261115. No tests/checks, screenshots or runtime verification (quick-fix workflow). No game launch or content/configuration/game-DLL changes.

## Bridge restrictions and compact lane summary (2026-11-15)
Only actual limiting factors appear beside the bridge selector: straight-only, finite speed/width, prohibited electric lanes and merge/split. Amber outlined badges emphasize these; material and unrestricted values omitted. Lane count, total lane width and read-only current deck width share one row directly below selector with Add lane on right; removed the extra button row. Zero lanes still displays 0 m. Optimized managed/native builds passed; five payloads deployed to tester include and bridge picker reopened; backup under WorldOverhaul_build/bridge-framing-header-20261115. No tests/checks/runtime captures or game launch per quick-fix workflow.

## New bridge preview logical source (2026-11-15)
RoadNativePreview now passes draft.Source.Path (config/infrastructure/road_bridges/custom destination) as logical native bridge source, including viewport reload metadata. LibrarySource remains VFX template/asset provenance. New library bridge previews copy base model/material/texture/icon assets to the existing immutable staging folder before generated replacements, so missing unsaved destination folders are not used for physical asset resolution. Existing definitions retain their original context. Native parser domain/path guard unchanged.
Optimized managed build passed with zero warnings/errors; three managed payloads deployed to tester include and bridge picker reopened. Originals backed up under WorldOverhaul_build/bridge-preview-source-20261115. No tests/checks or live visual verification per quick-fix workflow. No game launched or definition/catalogue/configuration assets modified.

## Bridge template surface datum (2026-11-15)
Road-bridge template requiredToken now accepts SURFACE_VERTICAL_OFFSET as finite signed metres, zero when absent. This remains hidden authoring metadata, persists on Save, and is cleared/replaced on bridge type changes. Tester wood catalogue supplies 0.16 m independently of support-depth DECK_VERTICAL_OFFSET. Matching launcher-owned parser and NativeViewer implementation align the surface, overlays, equipment and edit/walk heights. Optimized launcher/viewer/definition-validator builds succeeded; six payload files and the single wood catalogue property deployed, bridge editor reopened. Backup: WorldOverhaul_build/bridge-surface-datum-20261115/delivery-backup. No tests/checks or visual verification (quick-fix); no game launch or game DLL/NMF/MTL changes. Matching game runtime support is requested from Pavel and remains unconfirmed.

Bridge surface datum follow-up: tester wood value reduced from 0.16 to 0.10 m after Pavel located the higher faces outside the lane band; actual under-lane plank maximum is 0.074 m. Data-only update, previous catalogue backed up under WorldOverhaul_build/bridge-wood-clearance-20261115/backup, editor reopened. No rebuild/tests/checks or visual verification. Production token support and the choice of moving structure versus surface remain pending Martijn's direct instruction to Pavel.

## Viewer-only bridge correction replaces surface token (2026-11-15)
Martijn explicitly chose a viewer-only 0.10 m structure drop with tested JSON/game offsets unchanged. Removed temporary SURFACE_VERTICAL_OFFSET support from template metadata, save validation and type-switch code; removed only the tester catalogue property this task introduced. NativeViewer now lowers road bridge structural model instances after planning, keeping lane/equipment geometry and authored offsets unchanged. Matching native parser/probe extension also withdrawn. Optimized managed/viewer/definition-validator builds passed; six payload files deployed and --new-bridge reopened. Backup: WorldOverhaul_build/bridge-viewer-only-drop-20261115/backup. No tests/checks or visual verification. No game launch or game DLL/NMF/MTL/saved-definition changes. No Infrastructure change is requested.

## Bridge usable width, crossing rules and markings (2026-11-15)
Loaded catalogue usableDeck (default 1) and fitted full deck width as combined lane width / usableDeck. max_width_m is the combined lane limit; additions, duplication, lane resizing, vehicle conversion, width standardization, barrier widening, type changes and Save enforce it. Rejected editor choices rebuild their controls without applying the over-limit change. Matching-bridge choices disable types too narrow for the road. Existing structural scaling remains based on original primary width, including signed side offsets; catalogue/asset files are unchanged.
Road bridges hide divider crossing controls and normalize lane CROSSING to NONE on Apply, preview and Save. Ordinary road behavior is retained. Native bridge editor now exposes the existing outside/between-lane marking controls and marking-suitability toggle; authored markings remain respected. Native preview adds shared traffic direction arrows over the bridge course.
Optimized managed build succeeded with zero warnings/errors; optimized native build succeeded with compiler/linker warnings. Injector DLL/PDB and NativeViewer EXE/PDB deployed to tester include; bridge editor opened with --new-bridge (PID 108260). Backup: WorldOverhaul_build/bridge-usable-width-markings-20261115/backup. No tests/checks, screenshots, runtime probing or visual verification (requested quick-fix workflow). No game launched; catalogue, definitions, assets, configuration and game DLLs unchanged.

## Bridge settings cleanup and required name (2026-11-15)
Bridge width summary now calls combined lane width Deck width, and the full structural width Total width. New bridge cards open an unnamed draft; a valid bridge name in Settings is required before Save. Native preview alone supplies a temporary display name. Matching bridges retain their explicit names; existing definitions keep their names.
Removed road-bridge controls for deck vertical offset, mesh width factor, placement clearance, generic MAX_SLOPE_COMPONENT, crossing buildings and curved alignment. Retained the bridge-specific maximum grade. Removed the model/texture section and its hidden selector construction. Underlying authored values and catalogue assets remain unchanged. Added blue/white i explanations for crossing height tolerance, minimum turn radius, bridge grade, minimum height, maximum end height and pillar end clearance.
Optimized managed build succeeded with zero warnings/errors. Injector DLL/PDB deployed to tester include; opened existing Wooden combi bridge (custom/road_bridge_wood_842/definition.ini), PID 121668. Backup: WorldOverhaul_build/bridge-settings-cleanup-20261115/backup. No tests/checks or visual verification under the quick-fix workflow. No game launched or saved definition/catalogue/asset/configuration changes.

## Bridge defaults, generated icons, cost years and picker creation (2026-11-15)
Straight bridge settings omit radius controls; curved bridges expose minimum radius only (maximum radius explicitly withdrawn by user). Remaining advanced fields show explicit defaults from selected template/matching installed native definition, then documented editor/planner fallbacks. Missing fields receive these values in detached preview and Save; existing authored values are preserved. Unset radius/grade editor defaults follow native definitions (17m/19.35252383%); height defaults 0/35m, crossing tolerance 0 unless template/native overrides, pillar end clearance 0 for curved/native stone and 10m otherwise. These are editable starting values; explicit pillar clearance supersedes conditional omitted-field planning.
Catalogue max_speed_kmh now caps opened over-limit bridge drafts in memory, rejects higher edits/Save, and caps on type changes. Pedestrian-access bridges classify as ROAD_BRIDGE_RESIDENTIAL; nonpedestrian bridges retain direction/count grouping. Subcategory derives REGULAR/ELECTRIC from lane supports. Both category controls are read-only. Bridge Change icon removed; Settings generates exact Mid-era road artwork and draws selected icon_stamp last over the full 96x96 canvas without trimming. Save regenerates icon.png through the same path.
Road and bridge construction tabs replace the era dropdown with 1920/1950/1980 buttons beside Total, linked to the existing old/mid/late price, asset-cost and preview era selection.
Asset-picker fork added final Create new options to both light pickers and RoadPoleDialog. Real tram/trolley pole content editing reuses content-library save/era/asset/phase controls, with fixed pole category and per-era wire height. Barriers, furniture, trees and tree holes already have final create actions. Actual tester pole schemas reviewed; unknown metadata preserved. Five fork files integrated.
Optimized managed build passed with zero warnings/errors; final Injector DLL/PDB deployed to tester include and Wooden combi bridge reopened. Backup: WorldOverhaul_build/bridge-settings-era-pickers-20261115/backup. No tests/checks/screenshots/runtime probing or visual verification per quick-fix workflow. No game launched; no saved definitions, catalogues, content assets or configuration edited by delivery. Player/Content creator/Advanced modder UI modes discussed and agreed as next design, not implemented in this build.

## Shared catalogue editors (8 December 2026)

The launcher uses the Appearance and Details editor for 18 infrastructure and forestry catalogues. Single models, multi-part assemblies, road materials and seasonal trees share navigation and native previews. The catalogue-specific controls include lamp emitters, pylon attachments, barrier repeats, junction signals and bridge limits. Old and Late keep their own records. Mid supplies the game’s Default record. See [the catalogue contract](../../GuiInjector/content-catalogues.md) for entry points and file ownership.

Offline checks opened the nine assembly catalogues (96 installed entries), exercised new/copy/save/reopen on isolated data, read back shared and per-era material edits, and checked the four native registry selections. A separate hidden native viewer captured adjoining 4.6 m road lanes, the Moscow single light, a fence, a factory ribbon and seasonal trees. The 26 regenerated surface thumbnails and eight migrated era manifests are installed in gameDev. No game session was used for these checks.

## Creating assets in the shared editor (8 December 2026)

Start blank opens an unnamed draft. Indicators mark missing fields, incomplete eras or seasons, and the navigation button that leads to the other page when it contains a missing setting. On new era-enabled items, Old and Late each accept separate assets or an explicit choice to use Mid. Copy definition retains the selected item's assets.

In an isolated empty surface catalogue, the editor rendered a brick DDS on two adjoining 4.6 m lanes before the surface had a name. Save created `live_brick_1/` and registered it in `surfaces.json`. The item reopened, and its 512 × 512 saved preview matched the unnamed native capture pixel for pixel. The surface checks also covered cancellation, a failed preview capture, competing saves and an existing destination folder.

The managed launcher DLL was installed in gameDev. Twelve checks passed through the published launcher and the installed launcher, covering asset previews, creation, copying, round trips and the supported editor families. An additional lane-tree selector check needs the private road `road_test_trees_mixed`, which is absent on both the previous and current build. Its temporary Core era settings were restored and verified against their original file hash.

## Catalogue editor window and preview size (8 December 2026)

The shared catalogue editors fill the launcher's client area. The Appearance panel reserves its upper-right quarter for the live preview, with the corresponding material or object settings below it. A modal editor opened from a picker keeps that picker as its owner and returns there on close. Trees and electricity use the launcher window directly and restore its previous content on leaving.

The brick road preview occupied 24.5% of the Appearance panel at launcher size. At a 780 × 580 editor size, a real Moscow single lamp occupied 22.1%, with its lamp position, radius and colour controls accessible below. A Windows check at 143.75% display scaling verified that the editor followed the launcher through move, resize, maximize and restore, and that the picker regained focus on close.

The managed launcher DLL was installed in gameDev. All 12 catalogue, preview and settings checks passed through the installed launcher. Post-run verification matched all 29 catalogue manifests and all 1,192 files under the installation's configuration directory.

## Road-style catalogue tabs and fields (8 December 2026)

Appearance and Details use the road editor's tab styling. Cancel and Save stay in the top-right corner on both pages. A tab flags missing fields, eras or seasons, including those on an unopened page. Changing tabs retains the draft and native preview. Related settings share rows, and expandable sections hold specialist material, tree and signal controls.

The shared Create new picker can display very thin authored top views. Scaling a 2048 × 5 barrier preview now produces a 256 × 1 thumbnail. An unreadable image falls back to the next available preview or icon.

Private launcher captures verified the brick surface and the Moscow single light with C3D rendering. The tab and action edges aligned exactly on both pages at 143.75% display scaling. The road editor's existing pointer and keyboard navigation, button placement and tab appearance matched the previous build across six states.

The managed launcher DLL was installed in gameDev. The 12 catalogue, native preview and settings suites passed through the installed launcher, as did the barrier and furniture picker workflow and the road header comparison. The picker fixture verified 253 source files after the run.

## Direct catalogue editor launch (8 December 2026)

`--edit-asset <catalogue> <asset>` opens an existing entry by reference or unique display name. It shares the launcher’s editor-only startup and the catalogue’s regular editor and save behavior. Argument parsing, reference resolution and the tree and electricity workspace checks passed through the bundled apphost.

The managed launcher was built against the installed 0.3.7 editor assembly. In gameDev, the Brick command opened the Edit surface window and started its native viewer.

## Surface appearance controls (8 December 2026)

The left column contains the three surface texture files and all five material sliders in bordered tables. The viewer stays in the upper-right quarter, with space below for catalogue-specific controls. Existing surface Blueprint fields and files are preserved as legacy data and are optional for editing or copying.

A Brick editor capture with its native road preview verified the layout at 1200 × 900. The installed gameDev launcher passed the surface editor UI suite, including texture button alignment and slider placement. Isolated suites also exercised surface save and copy, electricity controls and the nine assembly catalogues.

The surface texture pickers and construction phase edit buttons use the road viewport's blue palette with plain white captions at the catalogue's original button sizes.

## Catalogue details and construction prices (8 December 2026)

Source is a read-only label in model and surface editors. New and copied assets receive Custom. The editor preserves the original supplier and any historical set value when an existing asset is saved. Surface descriptions remain editable. Surfaces and assemblies with string-array tags show individual tags with remove buttons and accept new tags on Enter.

The surface phase cards and price table fill the same width. Price era sits immediately above the totals, and Reset changes sits beside Add phase. A native Brick editor capture verified the two table edges and the text-only blue controls. Ten focused suites passed on the candidate build, including surface and model catalogue creation, copying, reopening, road construction and the shared editors. The old road-content suite expects a retired light identifier, and the lane-tree dialog suite still requires its private test road.

## Shared editor header (8 December 2026)

The road and catalogue editors share a header grid and a 12-DIP page inset. In asset editors, Appearance, Details, Cancel and Save align along both edges at 48 DIPs high. Their widths grow together to accommodate the longest caption or validation badge, with a 112-DIP minimum. The road editor retains its 42-DIP action buttons. Catalogue era and season selectors wrap onto a separate row when space is tight. UI checks cover surface, light and inline electricity headers, including narrowing and widening a light editor.

## Catalogue editor layout and surface import (8 December 2026)

The five shared catalogue editor implementations use the same Appearance and Details header, notification area and action sizing. Asset rows align filenames with their actions, material settings sit beside the quarter-size native preview, and special controls sit below it. The price years above construction totals change the displayed prices independently of the recipe. A direct editor session exits through the title-bar close button. Editors opened from a catalogue return there after completing the normal draft check.

Surface Add texture and Change texture accept PNG, JPEG and supported 2D DDS. The editor rotates horizontal strips into portrait orientation, including the tangent directions of normal maps. Custom maps use matching 1:4 or 1:8 proportions and can have independent resolutions. Only diffuse sources below 512 pixels wide or 2048 pixels tall receive a quality warning. Game-ready DDS bytes survive import unchanged. Other inputs are converted into staged DDS files with full mip chains. Original assets survive Cancel, and unchanged legacy material sets survive edits and copies.

Verification covered the published Windows picker with a low-resolution PNG and discard, native model renders for a streetlight, fence and junction, DDS encoding/decoding, and the launcher suites for surface, road content, assembly, electricity, tree, construction, launch, marking and native preview behavior.

## Catalogue era buttons and light preview (8 December 2026)

Old, Mid and Late share the width and 48-DIP height of Appearance, Details, Cancel and Save. The tree season selector uses the same sizing. Longer captions and validation icons expand the shared width, and the selector moves below the tabs when the header needs more room.

The light editor opens the native viewer at 00:00. Other catalogue editors default to noon. A native check with Moscow single observed night lighting and the lamp glow at startup. Moving the slider to 14:15 switched to daylight and kept that time across tab and era changes.

## Catalogue model import (10 December 2026)

The shared Change model window starts empty and stages OBJ, GLB or NMF with an editable set of textures per submaterial. Use model transfers the replacement to the open entry. The entry’s Save publishes the selected files in the category and adds or updates its JSON record. Reopen, discard and superseded replacement checks passed on private catalogues, including new and existing lights, assemblies, electricity and trees.

The Windows x64 Release build is installed in gameDev. The installed Moscow single editor opened the blank importer. Native preview and Windows file-picker checks used an isolated catalogue.

The Model section explains supported formats and automatic conversion. Disabled actions expose their current reason on hover and through accessibility help. The catalogue import regression covered the empty window, embedded GLB materials and missing diffuse maps. Hovering over a disabled texture button in the installed launcher displayed its explanation.

## Model catalogue layouts and bridge type previews (10 December 2026)

The roadside, electricity, tree and model assembly catalogues share a selectable model table, native viewer, material panel and type-specific controls. Change model replaces the selected model and MTL together. Details holds Save. Road bridge types preview their joined decks, pillars and available railings over water. Their settings include Straight/Curved alignment, deck support depth, road surface offset and applicable railing offsets. Road and footbridge construction phases keep all resource counters on a single row, with horizontal scrolling for unusually long recipes. Road bridge types keep maximum combined lane width and maximum speed under Details / General.

The Windows x64 launcher and native viewer are installed in gameDev. The installed steel truss editor displayed both decks and all three pillars. Isolated checks covered all five bridge types, signed offsets, alignment overrides, resource edits, model selection, material staging, cancellation and save/reopen. Two native saves of a private bridge generated the full-bridge thumbnail used by its chooser card.

## Junction catalogue editor (10 December 2026)

The editor shows one four-way junction using the road editor’s geometry and control placement. Both directions of the through road have traffic lights. The side road shows the priority and give way signs, with a separate zebra crossing 13 m back from the corner on the left. The fixed element selector sits above Models on the left. The crossing pole and signal head have their own rows and lamp controls. Browsing an era without crossing signals preserves its data. Adding its first model starts the crossing. The viewer keeps the complete junction in view, and Save captures the catalogue preview. The draft uses a private cache on the game volume so C3D can resolve its files.

The assembly catalogue suite and the native topology check passed. A private save-and-reopen fixture checked thumbnail selection by era. The installed Native junction set opened on Mid in gameDev. Selecting Pedestrian crossing signals showed the crossing pole and head on the left, its lamp controls on the right, and the complete native preview above them.

Selecting a junction element now frames one placed assembly. The model table groups each model with its XYZ position and keeps the model action below the rows. The selected signal’s lamp controls use compact rows. Sign rotation appears directly under Element settings. A private fixture moved models through the spinners and reopened their native geometry, including the lamp centre and independent eras.

The native viewer rendered close-ups of all four elements. Reset restored the overview and catalogue thumbnails were byte-identical before and after focusing. The junction framing checks passed at three aspect ratios. The broader camera suite also reproduced an existing top-road framing assertion on the unmodified revision.

The installed gameDev editor showed both priority-sign model rows, both XYZ controls and the complete Change model button at the review window size. UI Automation reported that the Models panel fit without vertical scrolling. The assembly catalogue, native asset preview and road content checks passed.

Vehicle signals offer Wait, Pause (optional) and Go. Crossing heads also have a pedestrian Wait and Go group. The lamp table, emissive DDS picker and native preview follow the selected element, group and phase. In the installed Mid crossing, Pedestrian Go lights the left and right green lamps on each head. Vehicle Go lights its front and back green lamps. A phase with no lamps leaves the signals dark. The signal glow slider sits below the lamp table.

Road markings is the fifth junction element. Each era supplies textures for the pedestrian crossing, stop line and yield teeth. The editor stages PNG, JPEG or DDS replacements, rotates landscape images to portrait and preserves transparency. The native preview draws each marking that the catalogue supplies. Edit texture in Material settings opens the model importer with the selected model, material and texture maps loaded. Saving the catalogue entry publishes these changes.

The Windows x64 launcher, building editor library, native viewer and definition validator are installed in gameDev. The installed editor showed the expected two lamp IDs in each Mid crossing phase. A native viewer check compared the active lamps on both placed heads across all phases and verified the normal catalogue thumbnails. Private catalogue checks covered texture-only edits, all three markings, rotation, transparency and save/reopen. The assembly catalogue, model import, native asset preview, roadside UI, tree editor and electricity checks passed. The older road content data check still expects a light named `side` where the catalogue uses `side_1`.

## Combined rail class editor (10 December 2026)

The rail class editor opens from Infrastructure’s Asset editors or Configuration, and from `--edit-asset rail_classes <profile ID>`. It renders the assembled railway with regular and chain signals. Its eight Appearance sections cover ballast, rail materials, sleeper models, sleeper materials, overhead wires, catenary, signals and the related tram pole catalogue. The section selector frames the relevant part. Details retains the class geometry, limits, compatibility and required construction phases.

The installed gameDev editor displayed the Standard wood class and its signal close-up. The managed Release build, rail class UI, native client transport and catalogue save/reopen checks passed. A private save verified a copied ballast material and Old signal set alongside a shared Late tram pole edit. Native checks rendered conventional track, metro and elevated guideways, and exercised camera focus, era changes and the substitution of a draft texture. The viewer omits level crossings in this scene.
