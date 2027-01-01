# Component package contract

Content mods stay ordinary Workshop items with workshopconfig.ini. They have no
World Overhaul manifest. Preparation waits for Steam, validates their local
metadata, and synchronizes required IDs into the separate $REQUIRED_CONTENT_ID
list in config/workshopmanager/workshop_manager.ini. Required content bypasses
the optional $WORKSHOP_ID whitelist and has no GUI toggle. Current required IDs
inserted into the whitelist by older injectors are removed from it; unrelated
selections survive. Removed requirements lose automatic admission, without being
unsubscribed or automatically selected. $LOAD_WORKSHOP_WIP independently controls
all local WIP items (0 by default). Policy writes preserve both this setting and
the native $ENABLED flag, which remains off in development.

Component upload folders contain `workshopconfig.ini`, `previewimage.png`,
`manifest.json`, and the declared payload. Manifest schema 1:

```json
{
  "schemaVersion": 1,
  "workshopId": "123456789",
  "version": "1.0.0",
  "operations": [
    {"operation":"copy-only", "source":"payload/definitions", "destination":"config/example",
     "files":[{"path":"example.ini", "sha256":"<64 hex characters>"}]},
    {"operation":"compare", "source":"payload/defaults.ini", "destination":"config/example/settings.ini",
     "sha256":"<64 hex characters>"},
    {"operation":"update", "source":"payload/wo_infrastructure.dll", "destination":"bin/wo_infrastructure.dll",
     "sha256":"<64 hex characters>"},
    {"operation":"remove-dir", "destination":"vfx/example/obsolete"},
    {"operation":"create-dir", "destination":"cache/example"}
  ]
}
```

The IDs above are examples. The manifest accepts version identifiers of 1 to 64 characters.
Start with a letter or digit and use letters, digits, dots, underscores, plus signs or hyphens.
For a published component, use the same three-part package version in the manifest and the
release catalogue. Assign a new version when the payload changes.

Destinations are relative to **WorldOverhaul/**. Core supplies
`WorldOverhaulLoader.dll` at that root and its registered component DLL under
`bin/`. The launcher creates `wo_packages.ini` after Workshop preparation by
scanning the installed DLLs directly in `bin/`. Package recipes must omit
the registry. Older manifest operations naming that file are ignored.
Newly discovered components start enabled. Later scans preserve the player's
enabled, delay and load-order choices for each surviving component.
Use `/` between path segments. Destinations may include root files and nested
folders such as `cache`, `config`, `logs` and `vfx`. Paths cannot traverse
links or parents or target the installation root. The installer baseline,
updater executable, migration marker and launcher update receipt stay reserved.
Component packages cannot remove the receipt's parent directories.

- `copy-only`: copy missing files; retain existing files even when hashes differ.
  A directory lists every supplied file, so later releases can add definitions.
- `compare` installs a missing settings file in full. For an existing file it
  keeps player values, adds missing keys and removes unsupported keys, even
  during a definition reset. Supply one file or a directory with a `files` list.
- `update`: copy missing/different files, verified against SHA-256, including
  explicitly managed configuration files. Local edits to listed files are replaced
  during normal preparation. Additional local files in a directory are retained.
- `copy` is an alias for `update` in a component package.
- `remove` accepts an obsolete file or directory for compatibility.
- `remove-dir` deletes a directory and all its contents. A missing directory
  succeeds. A regular file at that path stops preparation.
- `create-dir` creates a directory and its missing parents. Copies also create
  their own parent directories.

**Shared directories.** The launcher expands each directory's `files` list
before checking writes for conflicts. `copy-only`, `update` and `compare` can
share the same directory or nested directories in either order, even across
packages. For example, `copy-only config/infrastructure` can run alongside
`update config/infrastructure/panels/roads.ini` if the directory list omits
`panels/roads.ini`. Each file can have only one destination rule, ignoring
case. A file cannot also serve as a directory or as a parent of another path.

**Directory resets.** A `remove-dir` followed by
`create-dir` or child copies in the same package clears the old tree before
installing the replacements. That also discards local edits under the reset
path, including files normally preserved by `copy-only`. Use a launcher
`migrate.json` for a one-time reset. Keep all other packages out of the
reset tree. Conflicting package destinations fail before installation.

### When a component installs

The launcher creates `WorldOverhaul/include/installed.json` locally. Keep this
file out of Workshop and installer payloads. Each component entry records its
Workshop ID, package version and the file, directory and removal paths needed
to detect conflicts with other packages. Cached paths never supply operations.

On startup and branch changes, the launcher checks Steam subscriptions and
downloads as usual. If the component name, Workshop ID and version match the
record, the launcher skips that package's manifest and payload. The installed
DLL checks and `bin` scan still run. **Bump the package version for every
manifest or payload change**, even when the DLL is unchanged.

If the record is missing or malformed, the launcher verifies the installation
against each selected manifest once. It accepts edited `copy-only` files,
checks `compare` keys, and checks hashes for `update` files and registered DLLs.
It records matching packages without executing their commands. Missing or
outdated packages run their full manifests, including any directory resets.
The required versions in `settings.ini` alone cannot establish installation.

Before replacing a package, the launcher removes its old entry atomically.
It records success after installation and installed DLL verification. A failed
update is retried on the next launch. Development mode skips this record.

### Comparing component settings

**Supply every supported key.** Omitting a key or commenting it out in the
defaults removes its active rows from the player's file. A blank entry such
as `discord_username=` declares a supported key and preserves a saved name.
There is no separate removal list.

The launcher verifies the Workshop file against its manifest SHA-256. It
checks the installed file by key and section only. A different local hash
never triggers a replacement or repair for `compare`. Normal preparation,
Resync and forced refresh all use this rule.

Names in active `key=value` and `$TOKEN value` rows match within each
`[section]`, ignoring case and whitespace around the name. For example, if
the player has `tutorials=0` and `old=1` and the package supplies `tutorials=1`
and `hints=1`, the result is `tutorials=0` and `hints=1`. Repeating the update
leaves this file untouched.

Existing supported rows retain their values, including blank values and
repeated local entries. Comments, formatting, encoding and line endings
survive the merge. Blank lines and comments from the defaults are skipped
when merging. Declare each key once per section in the defaults. Duplicate
declarations stop preparation.

Omit compared files from other lists. The launcher rejects any reset that
would delete the settings before comparison. Older launchers reject unknown operations, so
upgrade the launcher before distributing component manifests with `compare`.

### Refresh and verification

**Resync** and **Check and repair installation** reapply all selected manifests.
**Reset definitions to defaults** also restores existing `copy-only` files to
their package hashes for this run. All three actions repeat explicit removals
and directory resets. The game must be closed for copying and Play remains
disabled until verification.

All source files are staged and hashed first; individual replacements are atomic.
A failure can leave some operations completed. Play stays disabled; rerunning the
same manifest completes preparation. There is no whole-release rollback or hot
reload. A file lock, invalid hash, unsupported build or invalid package stops it.
Preparation is serialized per runtime directory and can be cancelled from Home.

The launcher reads `branches.stable.components` or `branches.beta.components`
from `version.json`. Each published component records its Workshop ID, package
version and the installed path, version and SHA-256 of each DLL. The shared
`requiredWorkshopIds` array lists content items. The launcher writes selected
requirements to `config/launcher/settings.ini`, for example
`required_workshop_id=123456789 COMPONENT 1.0.0` and
`required_workshop_id=234567890 CONTENT`.
The helper waits for download callback 3406 and current installed state before
reading an updated item. A version mismatch requests one download per preparation;
a mismatch after that stops with an error rather than looping.

`steam_download_timeout_seconds` defaults to 1800 (30 through 7200 allowed), separate
from the subscription connection timeout. Cancelling the helper does not cancel
downloads already queued in Steam. A configured feed that cannot be fetched
preserves the INI and blocks readiness; no offline bypass is currently defined.
Play rechecks preparation before launching. This is installation readiness, not
proof that the injected Loader has initialized its components.

## Preparing an upload directory

Use Python 3.11+ and `tools/prepare_workshop.py`. The recipe uses source paths
relative to `--input-root`; it generates the payload paths and hashes itself.
Example recipe (substitute the assigned Workshop ID and actual source paths):

```json
{
  "schemaVersion": 1,
  "workshopId": "123456789",
  "version": "1.0.0",
  "workshopConfig": "release/workshopconfig.ini",
  "previewImage": "release/previewimage.png",
  "operations": [
    {"operation":"copy-only", "source":"config/infrastructure", "destination":"config/infrastructure"},
    {"operation":"update", "source":"bin/wo_infrastructure.dll", "destination":"bin/wo_infrastructure.dll"},
    {"operation":"update", "source":"vfx", "destination":"vfx"}
  ]
}
```

Run the helper from the workspace root with a recipe saved in the development installation.

```powershell
python sourceCode/launcher/GuiInjector/tools/prepare_workshop.py --recipe gameDev/WorldOverhaul/release/recipe.json --input-root gameDev/WorldOverhaul --output Release/Workshop/1.0.0
```

Choose a new output directory outside the input tree. The helper prints the
path to the prepared `manifest.json`. Upload the complete directory to Steam
and confirm that Steam serves this package. Then update the component in the
selected branch of `version.json` using the confirmed Workshop ID, package
version and DLL metadata. [Release catalogue contract](../website/README.md)

This development implementation checks package consistency, the supported game
and the installed Loader's x64 PE format. The Loader has no fixed hash pin.
Manifest hashes beside payload files are not publisher identity;
signed release verification is still required before public distribution.

## Local Release component preparation

`release_component.py --config <releaser.ini> --prebuilt` packages explicitly
supplied prebuilt artifacts. It never invokes a compiler or reads a foreign
CMake/source tree. From the launcher checkout:

```powershell
python GuiInjector/tools/release_component.py --config <releaser.ini> --prebuilt
```

The INI accepts `$COPY_ONLY source destination`, `$UPDATE source destination`,
`$COPY source destination`, `$REMOVE destination`, `$REMOVE_DIR destination`,
`$CREATE_DIR destination` and repeated `$EXCLUDE glob`. Sources and the build
directory are relative to `$SOURCE_ROOT`. SOURCE_ROOT and OUTPUT are relative to the INI directory.
Use forward slashes and quote paths containing spaces. Singletons reject duplicates.
Directories expand recursively; hashes and file lists are generated automatically.
The DLL mapping to bin/WorldOverhaul.dll is mandatory and generated by the tool.
The existing `$BUILD_DIRECTORY` must contain `bin/Release/WorldOverhaul.dll`.
The caller supplies the correctly versioned/branched binary: this tool does not
stamp or validate its embedded version. `--branch` does not rebuild it.

Workshop metadata is generated on every run as `workshopconfig.ini`, using the
manifest's `$WORKSHOP_ID` and required `$WORKSHOP_OWNER_ID`, `$WORKSHOP_NAME`,
`$WORKSHOP_DESCRIPTION`, `$WORKSHOP_TYPE` and `$WORKSHOP_VISIBILITY` settings.
Name and description must be nonempty single-line text without embedded double
quotes. The current infrastructure package uses native SCRIPT metadata with no
script/object entries; the backend's COMPONENT classification and manifest govern
installation. The preview remains the separate fixed `previewimage.png` file.
Metadata and preview cannot be selected as installation operations. The upload
VDF has separate Steam title/description/visibility fields; keep those consistent
with the releaser settings when changing the package's public metadata.

This stage creates bin/, config/, vfx/, workshopconfig.ini and manifest.json directly inside the selected
output; manifest source paths match destination paths. Optional $PREVIEW_IMAGE selects
a PNG relative to SOURCE_ROOT; its bytes are captured before rebuilding and copied
to output/previewimage.png outside manifest operations. It may live in the output
folder and survives regeneration. It does not upload, update GitHub, install into the live runtime, or build the
Loader/injector. ID 0 explicitly denotes an unpublished local draft; set the actual
ID and rerun before distribution. Version defaults in the current recipe to 0.1.0.
All bytes are staged and checked before replacing the output. The previous package
is temporarily renamed to infrastructure.previous-<unique-id> for rollback if
promotion fails. After successful promotion, generated previous packages are
deleted, including backups accumulated by older tool versions. Cleanup requires
an exact generated name, a package manifest and a tree without links; unrelated
folders are retained. Locked backups are reported and retried on a later build.
The Releaser also removes component payload snapshots from completed jobs while
retaining journals, hashes and upload records. Failed/unfinished jobs retain their
payloads for Retry. Other content, launcher and installer artifacts are unaffected.

Current infrastructure recipe: bin/WorldOverhaul.dll, the four root infrastructure
INIs (rendering/settings/tooladditions/traffic), all config/gui files, and selected
VFX use update. Infrastructure subdirectories and core use copy-only.
The Workshop filter is built into WorldOverhaulLoader, not a launcher component.
Its policy configuration (config/workshopmanager/workshop_manager.ini) is
maintained by injector preparation, and the component
recipe excludes config/workshopmanager. The retired bin/workshopManager.dll path
stays reserved so a manifest cannot replace/remove a stale copy. Empty config/buildings, loose config-root INIs, Lua/resources/terrain
and vfx/resources are excluded. The legacy Python recipe tool requires separate
destination trees even though the launcher accepts shared directories.

release/infrastructure.vdf uploads only release/component/infrastructure for App
784150, infrastructure item 3799262663 (also in releaser.ini and manifest).
All three VDFs use public visibility 0. Utility buildings uses publishedfileid
3799259914; vehicles uses 3799261259. Both match their content INIs, which use
user-supplied OWNER_ID 46586125. Reuse these item IDs for updates.
Infrastructure preview is component/infrastructure/previewimage.png, configured
through $PREVIEW_IMAGE and retained during rebuilds. VDFs remain outside generated
output so assigned IDs survive regeneration. No Steam upload has been performed.

Interactive upload: run release/upload_workshop.ps1 from PowerShell. It lists sibling
VDFs, accepts numbers separated by spaces/commas, A for all or Q to quit, and invokes
tools/steamcmd/steamcmd.exe using +login with STEAMUSER/STEAMPASSWORD from the
process environment, followed by +workshop_build_item and +quit. The 2026-09-10
no-login experiment returned ERROR! Not logged on (exit 1), so explicit login
was restored at the user's request. If desktop Steam is disconnected after an
upload, reconnect it before retrying launcher preparation.
SteamCMD runs visibly in the same console; Enter closes after completion or error.
Uploads use each VDF unchanged, including public visibility/new ID settings. SteamCMD
updates the VDF ID; this script does not update manifest/INI IDs or the GitHub feed.


## Complete injector installer payload

Run `WorldOverhaul/src_launcher/GuiInjector/build.ps1 -Configuration Release` from the
Development game directory. Output is `WorldOverhaul/release/guiinjector` and
is installer input, destined for `<selected game>/WorldOverhaul/`.

Release uses a separate native build directory keyed to the active src_dev
worktree (WorldOverhaul_build/GuiInjector/native-release-src_dev) with the static
Release C++ runtime. It builds the Loader and runs its WorkshopFilterValidation
CTest, publishes self-contained .NET 8, runs the published apphost self-test,
removes test fixtures/PDBs, and supplies fresh Loader defaults. The standalone
Workshop Manager is retired and is neither built nor shipped. Existing generated
output is archived outside release/.
Injector/menu settings and the unique ID are generated at first launch; do not
copy developer INIs or initialized runtime folders into this package.

The payload README documents installation ownership and upgrade preservation.
Core/Infrastructure content still comes from Workshop; Easy Start is not bundled.
No installer construction, signing, uploading or live deployment happens here.

## Launcher settings

The standalone updater accepts a single file per `compare` operation in
`manifest.json` or an authenticated one-time `migrate.json`. It applies
the [same key rules](#comparing-component-settings) as component preparation.

```json
{"operation":"compare","source":"payload/defaults.ini","destination":"config/launcher/settings.ini","sha256":"<64 hex characters>"}
```

Use the [complete launcher defaults](distribution/config/launcher/settings.ini).
One blank declaration per collection preserves all local records for that key.
Launcher 0.5.3 rejects `compare` in a launcher manifest before handoff. Keep
the update that delivers the new launcher readable by 0.5.3. Users who skip
that update still need a compatible upgrade path. Bundle the standalone
updater with a higher file version so existing installations refresh it.
Once updated, the launcher passes the feed identity and Workshop folder to
the updater without reading the launcher's manifest. The updater must
understand each command. Component manifests still use the launcher's own
component reader.

The separate `appendSetting` operation still adds a single missing key
without removing any other settings.

```json
{"operation":"appendSetting","path":"config/launcher/settings.ini","section":"","key":"language","value":"en"}
```

The section must be empty. Keys begin with an ASCII letter and contain only
letters, digits and underscores (maximum 120 characters); the updater writes
lowercase and matches existing keys case-insensitively. Values must be explicit
strings, including an empty string if required, with at most 1024 characters and
no CR, LF or NUL. Token keys and null presence flags are not accepted. Existing
keys and user comments remain unchanged. `language=en` is reserved for language
selection; adding it does not activate translated UI text.
