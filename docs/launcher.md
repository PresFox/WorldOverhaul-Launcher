# Player launcher

`GuiInjector` contains the player-facing WorldOverhaul launcher. It prepares the selected installation, hosts component settings and definition lists, starts the game on Play, and handles bug reports from both the launcher and the game. Leon owns the BuildingEditor and the game previewer, including NativeViewer. See the [build instructions](../README.md) for the development output layout.

## Project history

The new repository starts at `d771d6f` on 4 December 2026. The earlier development record is preserved in the [launcher status archive](status/GuiInjector.md). These milestones explain how the current interface and report format took shape.

| Period | Change |
| --- | --- |
| September 2026 | Branch preparation and Resync became launcher responsibilities. Core and Infrastructure gained configuration pages, and Create content brought the content editors together. [Branch preparation](status/GuiInjector.md#release-branches-and-resync-2026-09-15) |
| October 2026 | The launcher added the in-game report handoff, direct definition editor launch, and component-supplied configuration pages. [In-game reporting](status/GuiInjector.md#in-game-bug-report-handoff-2026-10-01) · [Component pages](status/GuiInjector.md#third-party-configuration-page-support-2026-10-18) |
| 16–20 November 2026 | Core and Infrastructure adopted collapsible settings, audience outlines, autosave, matching action colours, and definition lists in the launcher window. [Settings redesign](status/GuiInjector.md#launcher-palette-and-settings-autosave-2026-11-19) · [Definition catalogues](status/GuiInjector.md#infrastructure-definition-catalogues-and-full-height-pages-2026-11-20) |
| 22–23 November 2026 | Launcher and in-game reports converged on one archive and Discord thread format. Launcher Settings gained a version reader for experimental DLLs that carry their version in a component descriptor. [Report archive](status/GuiInjector.md#launcher-report-a-bug-form-and-archive-2026-11-23) · [DLL version reader](../GuiInjector/DllInspection.cs) |

## Current behavior and design direction

- **Launcher updates.** The launcher uses `version.json`, the running version and the updater's completion receipt to decide whether to offer an update. Steam supplies the package folder. The launcher passes the published branch, version and manifest SHA-256 to the standalone updater. Only the updater opens the launcher manifest, validates its commands and checks the files. The launcher waits for the updater's ready signal before closing. A failed preflight keeps it open. Resync then requests a fresh download of the same item.
- **Update recovery.** A matching receipt confirms completion. Without one, a running version different from the installer baseline prompts for a retry when it matches the feed. A fresh installation matching the baseline and feed needs no receipt. The launcher no longer compares installed files against the Workshop manifest, so changing a file after a successful update does not trigger an automatic launcher repair. Component verification is unchanged.
- **Settings updates.** Both component preparation and the standalone updater support [`compare`](../GuiInjector/COMPONENT_PACKAGES.md#comparing-component-settings). They verify the Workshop file's hash, preserve player values for supported keys, add missing keys and remove keys absent from the defaults. A blank `name=` keeps the key supported. Resync and Reset definitions to defaults follow the same rule.
- **Road lines.** Infrastructure reads `$ADD_LINES` entries directly from `vfx/infrastructure/content/markings/markings.json`. Preparation and Play leave any old `config/infrastructure/_profiles/line_profiles.ini` in place. Neither step requires a `texture` field on a marking that uses a material.
- **Launcher updates on Wine and Proton.** After the player accepts an update, the launcher calls `CreateProcessW` on `worldoverhaul_updater.exe` directly in the current Wine prefix. It requests a detached process in a new process group with job breakaway. Only access denied during creation triggers a single retry without breakaway. No retry follows a successful start. Native Windows keeps shell execution for elevation prompts. Both paths wait for the live updater to confirm the package and parent identity before closing. Check `logs/gui_injector.log` for the flags, Windows job membership and updater PID, then `logs/updater/updater.log` for application and restart.
- **Linux shortcut repair.** During a verified launcher update, the standalone updater [repairs the matching Protontricks script](status/InjectorUpdater.md#proton-shortcut-repair-19-december-2026) before the launcher exits. On the next start the shortcut runs WorldOverhaul directly through Wine and keeps Protontricks open until the Wine session ends. If the first update was interrupted, reopen the same shortcut and retry.
- **Graph library.** Infrastructure supplies the selected branch's `include/buildingGraph.dll` during component preparation. The hosted editor uses that copy. The launcher installer, Workshop manifest and migration must leave it out, including any removal commands. Otherwise the launcher and Infrastructure replace each other's DLL on successive starts.
- **Workshop updates.** Launcher and [component manifests](../GuiInjector/COMPONENT_PACKAGES.md) can name relative destinations throughout WorldOverhaul, including `vfx/launcher`, `config` and `cache`. Both accept `remove-dir` to recursively delete a folder and `create-dir` to create one. A component applies its commands on every preparation. Use the [launcher migration](status/InjectorUpdater.md#one-time-workshop-migration-12-december-2026) for a one-time reset. Earlier launchers require the directory commands and VFX copies to stay in that migration until they have upgraded.
- **Game compatibility.** Preparation first checks the selected Windows x64 `SOVIET64.exe` against the approved 1.2.0.9 build. A mismatch stops the operation before branch changes, updates or Steam preparation. Play validates the game again. [Game version check](../GuiInjector/GameLaunch.cs)
- **Preparation.** Buttons in the sidebar, page and footer dim while the launcher prepares the game. Progress messages stay at full contrast, and update prompts remain interactive. Preparation removes catalogued incompatible items from the optional Workshop whitelist and preserves other selections, required content and the WIP setting. After the Workshop steps it builds `wo_packages.ini` from installed component DLLs. New components start enabled. Debug Play uses the registered DLLs and looks beside them for symbols. [Preparation sequence](../GuiInjector/WorkshopRulesSync.cs) · [Runtime distribution](../GuiInjector/EXPERIMENTAL_BRANCH.md)
- **Navigation.** Home owns Play and Resync. Under Components, Core and Infrastructure show their individual status. **Other** counts enabled components among the remaining entries in the selected branch of `version.json`. The cards read their name, logo, description, page link and menu location from `config/<id>/worldOverhaul.ini`. Each has an activation button and, when a `.menu` is available, **Settings**. **Third-party DLLs** lists registrations from `wo_packages.ini` outside that branch's catalogue and shows how many are enabled. Settings & support contains launcher Settings, Get help and Report a bug. [Component card and menu contract](../GuiInjector/mod-config-pages.md)
- **Configuration.** Use Core as the pattern for component pages. Group related controls under Player, Content editor or Content creator. Apply the minimum level to each group. Editors also see Player settings, and Creators see all three levels. Changing the mode updates open controls and navigation immediately. Collapsible settings sections remember their open or closed state across launcher restarts for each installation. Valid settings save automatically, and Back flushes pending edits. Core, Infrastructure and droneCam each have independent tutorial and hint switches. Editing a switch writes `1` or `0` to that component’s settings.ini. Definition editors retain explicit draft saving. [Launcher settings](../GuiInjector/LAUNCHER_SETTINGS.md) · [Autosave](../GuiInjector/SettingsAutosave.cs)
- **Actions and lists.** Use green for Create and Add, deep blue for Edit, lighter blue for Configure, red for Reset or Delete, and brass for Play. Reuse the settings icons on catalogue cards. In Content creator mode, Create new is the first tile on Infrastructure definition lists. Content editors start with the matching entries. Rail classes opens the class catalogue. Roads, footpaths and road bridges share a catalogue with three type switches and filters for form and access. Railways and railway bridges share a second catalogue with two type switches and filters for form, rail class and power. Bridge definitions also expose alignment, and road bridges distinguish ramps from spans. Show disabled starts checked. Disabled cards are grey and offer an enable switch in place of Edit. [Catalogue cards](../GuiInjector/DefinitionCatalogueCards.cs) · [Filters](../GuiInjector/DefinitionCatalogueState.cs)
- **Catalogue assets.** Start blank and Copy definition open the same editor. Its Appearance and Details tabs show where a draft needs attention. The shared catalogue editors use Next on Appearance and Save on Details. Entries with construction costs show the workdays and materials for each phase on a single row. In a junction set, select an element above Models to edit its pole, head or sign while viewing the full junction. Saving a new road surface creates its asset folder and registers its name, material and native preview in the catalogue. [Creating catalogue assets](../GuiInjector/content-catalogues.md#start-a-new-item)
- **Reports.** Both entry points produce an LLNN report number, session ID, `report.txt` and a ZIP. With logs enabled, the launcher writes one JSONL for severity 2 and higher and another for the latest 10,000 entries. The in-game pipe names the session captures. The launcher form can collect current Loader logs and recent crash evidence. Discord receives the ZIP and the screenshots. Confirmed delivery clears submitted session artifacts. [Archive contents](../GuiInjector/InGameReportPackage.cs) · [Launcher log selection](../GuiInjector/LauncherReportLogs.cs)

**Edit definitions** is available to Content editors and Content creators above
**Create content**. It holds the seven Infrastructure definition groups and Rail
classes. Back returns to the card that opened the catalogue.

**Infrastructure Editor configuration** keeps the Traffic shortcut and groups
the placement controls from `config/infrastructure/builder_constants.ini`.
The four dot types show Grab and Release as percentages of the drawn dot size
and distances in metres at close zoom. Limiting grab also scales release.
Square sockets use double the socket size. Stepped ramp sockets release
0.25 m beyond grab. The sliders save only edited keys. Footpath minimum
length, the rail bridge end exemption and the preview interval stay file-only.
[Slider layout](../GuiInjector/BuilderSettingsPage.cs) · [Distance calculation](../GuiInjector/BuilderSettingsDraft.cs)

**Create content** shows the installed Infrastructure asset categories plus Markings.
Street furniture groups barriers, props and tree holes. Tram and trolley poles
share a category. Back returns to the group or overview that opened the catalogue.

To hide a definition from launcher editing lists, put `##EDIT_EXCLUDE##` alone
on the first line of its INI. The marker is case-sensitive and applies to all
entries in that file. They remain available to definitions that reference them.

## Definition construction costs

Opening a definition recalculates its base phases, workdays and materials
from the selected catalogue entries. Changing the selection, dimensions or
spacing updates the prices. Opening the editor leaves the original file alone.
Change the quantities in the catalogue editor. The definition editor shows
the calculated values and lets you adjust the cost modifier.

The era selector shows the catalogue additions for that era separately.
The total includes base and era costs with the modifier applied once. Save
writes only the base phases and the separate `$COST_BUILD_MODIFY` value.
Infrastructure supplies the era costs at build time. Conveyors and factory
connections take their entire recipe from the catalogue and save no phases.
**Reset changes** refreshes prices and returns the modifier to 100%.

Road lanes use the surface rate times lane width. Bridges and elevated
ramps also include the deck and supports. The launcher bundles
[structural rates](../GuiInjector/StructureConstructionPrices.json) for
tunnels and older decks without a selectable type. The
[rail price catalogue](../GuiInjector/RailConstructionPrices.json)
contains track, tunnel and wiring rates by class and form, plus the eight
bridge types for installations without a matching bridge catalogue.
These tables are versioned with the launcher. Editing a definition INI
does not change catalogue prices. If the editor cannot identify the required
recipe, resolve the selection before saving.

## Utility definition editors

The water, sewage, heating, industrial pipe, conveyor and fence definition
editors share the electricity editor layout. Line settings contains the name,
classification and icon, the selected catalogue models and common placement
or operating settings. Advanced settings shows additional authored values.
The native viewer renders a representative run beneath both tabs. Construction
cost contains the recipe and cost modifier. Aggregate and bulk conveyors take
their recipes from their catalogue entry for the selected era.

For an overhead electricity line, **Construction cost** starts with the
selected catalogue pylon's workdays and materials for one pylon. The totals
and saved definition divide each amount by the pillar distance in metres.
Save removes the old line-specific override marker. Underground lines use
the cable and trench recipe directly.

## Rail and rail bridge definitions

Open **Railways** to edit ground track, tunnels, and elevated Maglev and
Monorail guideways. The track editor shows the gauge and track width supplied
by the rail class. Regular tracks and guideways have no minimum-width Save
check. Guideways retain their elevated geometry, support settings and
construction recipes. Their INIs stay in the game's `rail_bridges` family.
To start a guideway, choose **Create new → Elevated guideway** under Railways.
The preview shows a straight 200 m beam. At maximum zoom-out, up to 185 m
is visible. Pan along the beam to inspect either end. With the Monorail
assets installed, a six-car EPS P30 sits between two 10 m towers, facing
the green regular signal selected by the rail class for the preview era.

Rail **Advanced settings** shows the definition's own fields, including
support and span rules where applicable. The rail class summary is in
**Definition settings**.

**Change rail class** opens a grid of classes that support the definition’s
form. For a bridge with a catalogue type, the grid shows only classes that
the type accepts. Click a card to highlight it, then use **Select rail class**
to apply it. The class summary shows gauge and maximum track speed. For a rail bridge,
**Change bridge type** opens the type grid, where you can check compatibility.
The definition shows the selected type's name, alignment and maximum speed when
specified. Bridge grade and turn radius come from the selected rail class.

**Bridge width** in Basic settings shows the deck's measured width. The arrows
resize the deck and pillars together in 0.5 m steps and update the preview.
The minimum fits the widest centred extent of the track and its electric
equipment across eras, with 10% clearance. The last downward step stops at
the displayed minimum. If the deck is too narrow when you open the definition,
change the rail class, or change electrification, Save is disabled. Use the
right arrow to widen the deck to at least the displayed minimum.
**Deck vertical offset** is in Advanced settings.

The rail bridge catalogue is `vfx/infrastructure/content/rail_bridges/bridges.json`.
Each entry points to a sanitized structural INI in its own asset folder. The
launcher identifies an existing structure from its primary deck, secondary
deck and pillar models. It uses a compatible rail class for the asset preview.
Selecting a type stages its decks, pillars, materials, textures and icon. A new
rail class or bridge type lowers the definition's speed if it exceeds the
applicable limit. Class and electrification changes update the definition's
category and subcategory. Save writes the chosen assets beside the individual
bridge’s INI. The definition records its rail class, power mode and calculated
base costs. Local model copies can retain their type through a recorded type
identifier, matching models or a known conversion group.

The rail bridge settings page renders the crossing between two banks that
meet the track at both ends. It keeps the camera when you change bridge type
or width. Changing rail class updates the track-laying phase and its resources
from the rail price catalogue for that class and form. Bridge track omits
the ground ballast charge. Overhead power
adds its wiring phase. Removing overhead power removes that phase. Integrated
guideways use their own construction recipes. The editor keeps the bridge's
separate deck and pillar phases. New bridges start with the structural recipe
from their catalogue entry. Save checks the phases required by the rail class.
**Generate icon** captures the assembled draft.

The **Construction cost** tab uses the full page for tracks and rail bridges.
Return to Settings to see the same native preview and camera. Use the three
era buttons above **Total** to see the estimate at the corresponding starting
prices. The total combines the current base phases and the era additions.
Widening the deck increases its structural workdays and materials in proportion
to the width. Separate track and electrification phases keep their per-metre
rates. Reset recalculates at the current width.

## Verification carried forward

On 5 December 2026 the new checkout's development build paths were checked for
Debug, RelWithDebInfo and Release. All three target `gameDev/WorldOverhaul`,
with separate staged publications under `build/launcher/publish`. The existing
launcher EXE, managed DLL and updater were found at their configured destinations.
Verification for the new workspace was limited to paths.

On 23 November the previous tester build passed the launcher settings, component menu UI, advanced settings and bug report suites. Its installed Loader displayed `0.1.2.0`, Core `0.1.0.0`, and Infrastructure, Diagnostics, Easy Start and Dronecam each `0.1.0`. These values identify that tester installation. The installed-DLL panel rereads the selected installation on Refresh. [Installed DLL versions](../GuiInjector/InstalledDllVersions.cs)

The report fixtures exercised the pipe and archive with simulated Discord delivery. Live forum delivery and Wine/Proton hardware collection remain open verification items. Record new `gameDev` results with the build configuration, deployed artifacts and checks actually run. [Earlier test evidence](status/GuiInjector.md#in-game-bug-report-zip-and-discord-thread-2026-11-23)
