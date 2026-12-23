# Component cards and configuration pages

## Workshop cards in Other

The selected branch of `version.json` supplies the list of components. Core and Infrastructure keep their own pages. Each remaining package can supply `config/<id>/worldOverhaul.ini` with its card details. A local file alone cannot add a card.

```ini
name="WorldLight"
icon="vfx/worldlight/worldlight_icon.png"
description="Light up buildings and adjust how bright lamps can shine in each era."
page="https://steamcommunity.com/sharedfiles/filedetails/?id={workshopId}"
menuFile="config/worldlight/worldlight.menu"
dllFile="bin/wo_worldlight.dll"
```

Use UTF-8, up to 64 KiB, one field per line. Field names ignore case. Quotes and whitespace around `=` are optional. Provide a name (up to 128 characters) and the component DLL path. The description can contain up to 1,024 characters. All file paths are relative to WorldOverhaul. Parent traversal, absolute paths and filesystem links are rejected. The launcher checks `dllFile` against the installed component. Only the registered component controls activation.

- `icon` can point to a PNG, JPEG or DDS image. A missing image uses the usual logo search below.
- `page` accepts an HTTPS website or Workshop URL. The launcher replaces `{workshopId}` with the selected branch's published item number. An empty page or an unassigned number for that placeholder hides the link. Links open only on click.
- `menuFile` selects the exact settings descriptor. Leave it empty for a card without **Settings**. A missing file also hides **Settings**. A change to this path while editing blocks a save.

The card sources are [DroneCam](distribution/config/dronecam/worldOverhaul.ini), [Diagnostics](distribution/config/diagnostics/worldOverhaul.ini) and [WorldLight](distribution/config/worldlight/worldOverhaul.ini). Keep each card and its matching `<id>.menu` in `gameDev/WorldOverhaul/config/<id>`. The component release presets collect those folders. Ship these files as package data, separately from player settings.

If the card file is missing or invalid, the launcher uses the component's usual name and menu discovery. On Stable and Beta, it looks for `<component-id>.menu` beside the DLL registered in `wo_packages.ini`. Both `WorldOverhaul/bin` and `WorldOverhaul/bin-exp` support these files.

## Launcher connection

For an existing `[component.easy_start]` registration with `binary=bin/wo_easystart.dll`, install `bin/easy_start.menu`. A registration pointing to `bin-exp/wo_easystart.dll` uses `bin-exp/easy_start.menu`. The filename uses the **registered component ID**. The host resolves `$FILE "settings.ini"` to `WorldOverhaul/config/easy_start/settings.ini`.

The **Components** group uses the selected branch of `version.json`. The launcher remembers the most recent catalogue for that installation and feed URL. Core and Infrastructure keep their own buttons. **Other** lists every remaining component in that branch. Its subtitle shows how many are enabled, for example **1 of 2 enabled**.

Each card shows the component's logo, name and current status. **Enable** and **Disable** change only that component's `enabled` flag in `wo_packages.ini`. Changes apply at the next game launch. A missing DLL or registration disables the action and counts as disabled in the total. **Settings** appears when the launcher discovers a `.menu`, including a bundled menu. Settings remain editable with the component disabled. Back returns to **Other**.

The launcher looks for the logo under `vfx/<id>/` in this order, using the lowercase component ID for `<id>`. It tries `<id>.png`, `<id>_icon.png`, `logo.png` and `worldoverhaulicon.png`. If none loads, the card uses the launcher's logo.

The last button in the group, **Third-party DLLs**, lists the components registered in `wo_packages.ini` whose IDs are absent from the selected branch. Its subtitle counts registrations with `enabled=1`, including a registered DLL that has gone missing. Browsing is available to everyone. Importing or switching a DLL requires third-party DLL support in Settings.

When a DLL exists in both folders, its registered path determines the active copy. Components with custom names can use their first `$HEADER` as their label. Registered `.menu` pages are editable on Stable and Beta, including for disabled components. Core and Infrastructure have a Component settings action if they supply a menu.

The launcher discovers menus when it builds navigation. After adding or removing a `.menu` file, restart the launcher to see the change under **Components**. A broken descriptor reports its error on that component's page. Opening a component page leaves configuration and registrations untouched.

Valid edits save automatically after a short pause. Each write revalidates the selected installation, branch, component mapping, descriptor and target path. Back from a nested settings page returns to its owning component. Back, other navigation and window close first flush pending edits. If saving fails, the launcher keeps the edits and offers a choice to keep editing or discard the unsaved changes when leaving. Named picker roots are `config` (this component's configuration directory), `mod` (WorldOverhaul), and `game` (the selected game installation).

Example `bin-exp/easy_start.menu`:

```ini
$HEADER "Easy start"
$FILE "settings.ini"

$SECTION "Starting conditions"
Select your start date
startDate=[CHOICE:1920:1930:1940]
```

Use keys and choices supported by the component. For packages without card metadata, a menu beside the registered DLL takes precedence over the embedded [dronecam.menu](distribution/bin-exp/dronecam.menu), [diagnostics.menu](distribution/bin-exp/diagnostics.menu) and [worldlight.menu](distribution/bin-exp/worldlight.menu). If the descriptor changes or the package adds or removes its override while the page is open, reopen the page before saving. Each menu edits the registered component's own configuration directory. The launcher never loads a component DLL to display its page.

WorldLight's sliders set the maximum lamp strength for tiny, small, medium and large fixtures (0–12,000), the far light maximum (0–300,000) and each era's reduction (0–100%). A reduction of 25% leaves 75% of the maximum strength. These reductions also affect far lights.

Open **Other → DroneCam → Settings** to change **Tutorials** and **Hints** independently. The menu saves `1` for enabled and `0` for disabled in `WorldOverhaul/config/dronecam/settings.ini`. DroneCam uses the first occurrence of each key and defaults missing or invalid values to enabled. Its two switches follow those rules. Resetting an existing value writes `1` on the active row and preserves later duplicates. Opening the page leaves the file untouched.

Host usage starts with `ModConfigDescriptor.Parse(text, descriptorFilename)`, then `ModConfigDocument(componentConfigDirectory, descriptor)` and `ModConfigPageView(document)`. The host supplies the assigned component config directory and owns navigation and discard handling. Flush the view's autosave before leaving and dispose it when leaving. Create a fresh document to reload after an external edit. Show open and parse errors on the affected page.

## Format

See `samples/mod-config/page.ini` and its `settings.ini`.

- Exactly one `$FILE "relative/path.ini"`; absolute paths, parent traversal and filesystem links are rejected.
- `$HEADER "Title"` adds a heading. `$SECTION "Title"` starts a bordered UI group, not an INI section. Groups are not nested.
- A plain label precedes `key=[CONTROL:arguments]`; without a label, the key is displayed.
- `CHOICE:a:b` (alias `BUTTON`), `DROPDOWN:a:b`, `TOGGLE:off:on`, `SLIDER:min:max[:step]`, `NUMBER:min:max[:step]`, `TEXTBOX`.
- Keywords are case-insensitive. Choice values are exact/case-sensitive; use distinct nonempty values. Colon is the argument delimiter; escaping and literal colons in choices are not supported in v1.
- Numeric values use invariant decimal notation; step defaults to 1. Bounds apply to all entered numbers; step controls increments and slider snapping.
- Blank lines and whole-line `#`/`;` comments are ignored. Descriptor errors include source filename and line.

## Target files and saving

Flat `key=value` only. Target keys compare case-insensitively; duplicate keys and INI section headers are rejected. Missing settings are shown unset. Unsupported saved choices and out-of-range numbers are shown explicitly, and remain unchanged unless edited. Toggles use a three-state checkbox so unset is distinct from off. Missing numeric values can be entered in the numeric box; the slider appears once a valid value is selected.

Only changed values are saved. Existing key spelling, unrelated text, comments, line endings and UTF-8/UTF-16/UTF-32 BOMs are preserved. BOM-less input must be valid UTF-8. Inline comments begin with whitespace followed by `#` or `;`; multiline text, surrounding text whitespace and inline-comment sequences in entered values are not supported. Missing keys append using the existing newline style; empty files use LF. Autosave creates an absent file on the first valid change. Byte-level external changes block saving. Atomic publication uses the launcher's shared temporary-file writer.

## Verification

Build the injector to a separate directory, then run:

```text
dotnet WorldOverhaul.Injector.dll --mod-config-page-test --output <test-output-directory>
dotnet WorldOverhaul.Injector.dll --component-config-menu-test --output <test-output-directory>
dotnet WorldOverhaul.Injector.dll --component-config-menu-ui-test --output <test-output-directory>
```

The command creates a unique isolated fixture and runs parser/document and Avalonia headless control tests. It does not inspect or modify installed component registrations or game settings. The sample is source documentation, not an automatically installed mod.

## File and folder controls

```ini
Select a texture
texture=[FILE:config:assets]

Select a data folder
dataDirectory=[FOLDER:config]

Select a model under the game directory
model=[FILE:game:media_soviet]
```

Syntax: `FILE:root-name[:subdirectory]` and `FOLDER:root-name[:subdirectory]`.
`config` defaults to the component configuration directory. The page host can pass an optional named root dictionary to `ModConfigDocument`, for example `game` or `mod`; these are not inferred. Unknown root names fail page loading. Root paths in descriptors may use `.` and `..` to reach sibling directories, but cannot be absolute paths. For example, `[FILE:config:../media_soviet]` resolves `media_soviet` next to the supplied configuration directory. Selections must remain inside that resolved root; this does not change the restriction on the settings destination `$FILE`.

The optional subdirectory becomes the selected control's relative base. Pickers open there; selections must be existing local files/folders within it. The value written is a relative path with forward slashes, or `.` for the base folder itself. The text box also accepts manual relative paths with the same validation. Existing invalid paths stay visible and unchanged until edited. Cancellation does not change the setting. Native picker dialogs themselves are not covered by headless tests.
