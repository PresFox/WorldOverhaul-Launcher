# WorldOverhaul installer

The Windows installer and Linux helper use the same x64 MSI. Release Studio can ask GitHub Actions to bundle that MSI and its matching helper into a Linux `.run` download.

## Build

For a complete release, build the shared launcher package in Release Studio and choose **Build an installer**. Studio copies the verified `Release/launcher/payload` tree into the release job's private `installer/payload` folder, adds the bundled updater and the selected prebuilt x64 Loader, and writes the installer baseline. **Open installer input** shows this folder. The MSI builder supplies its own [launcher defaults](../distribution/config/launcher/settings.ini) and Steam artwork.

For a standalone build on Windows, use the .NET 8 SDK, CMake, Visual Studio 2022 C++ tools and Windows SDK. The first command publishes the launcher, updater and Loader without the CMake preset's asset trees. The second packages the files supplied in that directory with WiX 6.0.2 and generates a Linux helper bound to the MSI.

```powershell
./GuiInjector/build.ps1 -Configuration Release -OutputRoot D:/packages/launcher -LoaderPath D:/packages/core/WorldOverhaulLoader.dll
./GuiInjector/installer/build-installer.ps1 -Payload D:/packages/launcher -AllowUnsigned
```

For a signed release, supply `-CertificateThumbprint` and `-TimestampUrl`. The builder signs the staged first-party binaries, custom actions and MSI. The input publication and its third-party binaries keep their original bytes. The MSI version defaults to the version in the payload's baseline marker. An explicit `-Version` must match that marker. Use a new version for a distributed upgrade.

The default output is `artifacts/Installer/packages`. `-BuildRoot`, `-ToolsRoot` and `-OutputDirectory` select alternative locations. Output includes `WorldOverhaul-<version>-win-x64.msi`, its file inventory and SHA-256, and `install-linux.sh`. A separate GitHub Actions workflow creates the public Linux bundle.

## Launcher payload

| Path under WorldOverhaul | Purpose |
| --- | --- |
| `worldOverhaul.exe`, `worldoverhaul_updater.exe` | Launcher apphost and standalone updater |
| `WorldOverhaulLoader.dll` | Prebuilt x64 Loader, installed at the root beside the launcher |
| `launcher-baseline.json` | Installer baseline with schema 1 and the three-part MSI version |
| `navigation.ini`, `README.txt` | Launcher navigation and player instructions |
| `config/launcher/` | Repository `settings.ini` and any other launcher defaults in the release |
| `vfx/launcher/`, `tutorials/launcher/` | All launcher assets and lessons present in the release, retaining their subfolders |
| `include/` | Windows x64 launcher DLL and its deps/runtimeconfig, hosted building editor, SharpGLTF, native viewer, both validators, NativeSupport license and bundled .NET/Avalonia dependencies |
| `steam-artwork/` | Five installer-supplied PNGs for Steam library integration |

Infrastructure supplies `include/buildingGraph.dll` for the selected branch. The MSI builder skips any copy left in an older launcher input before staging and signing. The Linux helper uses the same MSI. Launcher Workshop updates must leave this file in place.

The MSI checks the Loader file identity, version resource, x64 machine type and DLL header before signing or building. During preparation, the launcher verifies the selected branch’s Loader against the Core Workshop package. Core, Infrastructure, Diagnostics, Dronecam and component settings are delivered through Workshop. After Workshop preparation the launcher scans `WorldOverhaul/bin` and creates `wo_packages.ini` from the installed components.

Only the `launcher` subfolder of each asset tree belongs in this payload. The builder rejects component folders, linked paths, debug symbols and generated `.state` files or subtrees. Release Studio compares the paths and SHA-256 hashes of the three launcher trees with the MSI inventory before marking the installer prepared. To check a built MSI offline, run `python test_installer.py --tables-only <msi> <installer-input>` from this directory.

Stable and Beta share one launcher Workshop package. Its manifest records the minimum installer baseline needed for that update. The launcher checks that the baseline record and updater are present. The standalone updater checks the minimum version before signalling readiness. Installer publication is independent of the public `version.json` catalogue. [Feed contract](../../website/README.md)

## Windows installation

### Clean releases

Standalone Windows builds opt into clean-release behavior with `build-installer.ps1 -CleanRelease`. The default MSI preserves player settings.

A clean MSI permanently deletes the complete `WorldOverhaul` directory beside
the selected `SOVIET64.exe` before creating folders and installing its payload.
This includes installed components, unknown files, configuration, logs, dumps,
cache and state. Setup then seeds the release defaults in `config/launcher/settings.ini`. There is no retained backup, and MSI rollback cannot recover
deleted user files. Both Windows setup and the Linux review display this policy.
Game files and game saves outside `WorldOverhaul` are not removed.

Cleaning runs only during a fresh install/adoption or newer-version upgrade,
never on uninstall, repair, administrative extraction or same-version maintenance.
The native deferred action derives the destination from the validated game path,
opens and validates the whole tree before deleting, refuses reparse points and
locked/inaccessible files, and never follows links outside it. Keep the MSI outside
the target folder. Matching-version payload files are forcibly installed after
cleaning; subsequent ordinary releases resume preserving user settings.

Older clean installers can report a `directory_iterator` sharing violation on
Wine even with the launcher closed. Once setup exits, close the game and launcher,
rename the existing `WorldOverhaul` folder beside `SOVIET64.exe` to an unused
backup name, then retry. Keep the backup outside the new `WorldOverhaul` folder.
The corrected action lists each directory through the handle it already holds.
It still stops before removal if it cannot open an entry for deletion.

The manifest records `cleanRelease`. The generated Linux helper reads this flag
from the actual MSI database and binds it to that MSI's checksum, including when
regenerated separately. `--msi` can relocate/rename the matching package but cannot
substitute a different release with a different deletion policy. GitHub's `.run`
bundles that same MSI/helper; no workflow change is needed.

As with ordinary updates, distribute a new MSI version. Rebuilding an already
installed version with the flag does not turn maintenance into a clean upgrade.

### Setup

Setup is a two-step wizard. Windows Installer formats control text only while it
creates a dialog, and `NewDialog` removes the present dialog before creating the
named one, so a self-targeted `NewDialog` makes the installer create a second
copy of an active dialog and fail with error 2856. The wizard therefore keeps
selection and the validated result on two distinct dialogs:

- `GameDlg` edits `GAMEEXE`. Browse runs the file picker and, only when a file was
  returned (`BROWSESELECTED`), validates and opens the review page. A canceled
  picker changes nothing, keeps the previous path and message, and stays on the
  page. A typed path is validated before the review page renders it.
- `SetupDlg` is created after `ValidateSelection` ran, so it displays the selected
  full executable path and the derived `<game folder>\WorldOverhaul` destination
  immediately. The destination is hidden and **Install / update** is disabled
  until validation succeeds; an invalid selection shows its validation message
  there, and pressing Install revalidates and returns to the selection page with
  the refreshed message when the selection no longer holds. Back returns to the
  selection page. Both pages keep their Cancel action.

A registry-prefilled game path from a previous installation seeds `GameDlg` the
same way it seeded the single-page setup, and shortcut choices and the Wine/helper
paths are unchanged.

Open the MSI, browse to `SOVIET64.exe`, review the destination and choose desktop/Start menu shortcuts (both checked initially for new installations; updates retain prior choices). Standard Windows Installer elevation applies when necessary. On successful completion, the checked-by-default **Launch WorldOverhaul** option opens the launcher when Finish is clicked. Uncheck it to finish without launching. It never starts the game automatically. Uninstall, failure, cancellation and silent installation never launch the application. If Setup itself was explicitly started as administrator, it asks you to use the shortcut instead of propagating elevated privileges. Unattended installation requires an absolute executable path:

```powershell
msiexec /i WorldOverhaul-0.1.0-win-x64.msi GAMEEXE="D:\SteamLibrary\steamapps\common\SovietRepublic\SOVIET64.exe" /qn /L*v install.log
```

One registered installation per Windows installation/Wine prefix. A newer MSI upgrades the existing registered path. Relocation requires uninstall first. Downgrades are rejected. The same version offers uninstall; use a newer version to update. Existing manually copied installations can be adopted: declared payload binaries are replaced, unknown files remain untouched. Only files tracked by MSI components are subsequently removed. Ordinary upgrades preserve existing player data.

The MSI always takes `config/launcher/settings.ini` from `GuiInjector/distribution/config/launcher/settings.ini`, ignoring any input copy. Keep installation identity, Discord name and optional settings blank. Omit `is_dev`. The launcher generates its own identity on first use. Supply root `navigation.ini` in the input payload.

- Ordinary installs seed files under `config/launcher/` only where missing. Their file-keyed components are permanent and never overwritten, so existing settings survive adoption, upgrades and uninstall/reinstall. Only `settings.ini` waits for migration when legacy `injector.ini` or `config/gui_injector` preferences exist. Clean releases install fresh defaults.
- The MSI owns the supplied VFX and tutorial files and removes them on uninstall.
- `navigation.ini`: replaced during installation/upgrade, including an edited existing copy. It is a companion file of the versioned launcher in the launcher's existing component, so MSI applies launcher versioning instead of preserving it as modified unversioned user data. It is removed with the launcher on uninstall.

Other user settings, caches, reports and state are not payload files and remain unowned. Empty cache/dumps/logs/state folders are created explicitly and removed on uninstall only if empty. Upgrade removes the old MSI within the installation transaction so rollback can restore it. Keep the game and injector closed during installation; locked/inaccessible destinations fail rather than terminating applications. The game, Workshop items and Steam client are not bundled.

### Steam library integration

Setup can add the installed launcher to the player's Steam library as a non-Steam
shortcut. The choice is optional, preselected and never required for a
successful installation: when anything about Steam is unavailable setup reports
it and the installation stays complete and usable. On the review page **Add
WorldOverhaul to the Steam library** is checked when a Steam client was detected;
without one the checkbox is replaced by a note and setup simply continues.

Detection (`DetectSteam`, UI only) reads the registered Steam client roots from
the registry plus the standard install locations, then the registered library
folders and their app manifests, for `SOVIET64.exe`. A previously registered game
path is honoured first. This is a bounded lookup, never a whole-disk scan. A
single resolved path is reviewed directly on the setup page, which keeps an
explicit **Change...** button back to the search page; a list is only shown when
more than one candidate exists, and Browse remains available when none is found.
At most eight candidates are listed, with a notice when further ones were found.
The same detection lists the per-account registration targets
(`userdata/<account>`): one is preselected, several are offered on a dedicated
account page (again capped at eight, with a notice), and that client root and
account is what setup later writes to. When more clients or accounts exist than
the page can list, the same page also accepts a Steam folder and account id
entered directly, so a client the list cannot reach is still chosen
deliberately; a click on a detected row always wins over the typed values.

Steam has to be closed while `shortcuts.vdf` is written, because Steam rewrites
that file from memory. Setup first asks the client to shut itself down with its
own `-shutdown` command and waits a bounded time. If it is still running, the
wizard shows a page with **Retry close**, **Force close Steam** and **Skip**:

- **Retry close** repeats the graceful request with the same bounded wait and
  never terminates anything by itself.
- **Force close Steam** terminates only `steam.exe` processes that are both
  inside the selected client root and owned by the current user. It is never
  automatic, and it warns that downloads and any running Steam game are
  interrupted.
- **Skip** clears the Steam choice and installs without touching the library.

On Windows Steam is closed before the files are installed, and the shortcut is
added afterwards from the successful exit dialog (`RegisterSteamShortcut`), so a
failed or rolled-back installation registers nothing. Registration runs only in
the full interactive UI, only for the unelevated interactive user, and refuses
SYSTEM and the service accounts instead of guessing a profile. It is never part
of the execute sequence, so a silent or administrative install never writes
another user's Steam configuration. If the account cannot be determined, or
Steam starts again before the write, setup reports the reason and leaves the
installation complete. The Linux helper explains the same choice early but
closes Steam only after the Steam-dependent install step.

Closing Steam would otherwise leave the player without a running client, so
after the write setup starts the selected client again from the recorded root and
waits a bounded time for its process to come back. A running process is not
treated as signed in: the account profile directory it leaves behind survives an
earlier session too, so setup never infers the sign-in from either one. The
finish page instead asks the player to confirm that Steam shows the selected
account signed in, and only that confirmation lets the optional launcher start.
If Steam cannot be started at all the installation still succeeds, the launcher
is not started automatically, and the message explains how to start Steam and
open WorldOverhaul from its shortcut. The gate is unconditional for a selected
integration, so a failed registration still blocks the automatic launch, and it
also covers a skipped integration that had already closed Steam. On Linux the
helper repeats the selected client's previous launch route (native or Flatpak)
and applies the same gate.

The write itself is transactional and conservative:

- The catalogue is parsed as binary KeyValues. Only the four encodings Steam uses
  are accepted and any unfamiliar type marker aborts the parse, so an unknown
  file is never rewritten in a different shape. Unrelated entries and fields keep
  their position, order and value.
- The owned id is collision-safe and derived from the launcher identity; entries
  are never matched or de-duplicated by name alone.
- An entry is treated as WorldOverhaul's only when it carries our recorded
  shortcut id **and** still points at our launcher. There is no name-based
  fallback: a shortcut the player created by hand - whatever it is called,
  including our own default name or no name at all - is left alone, and a fresh
  entry is appended beside it. A shortcut that merely reuses our numeric id for
  another program is refused instead of being overwritten.
- `icon`, `LaunchOptions` and `StartDir` are replaced only while they still
  match what this installer last wrote; a value the player edited is preserved.
- Artwork is written only when the destination is absent or still matches the
  hash this installer recorded; a grid image the player replaced stays. Steam
  can serve the same slot under the `.png` or `.jpg` spelling, so a `.jpg` the
  player supplied is respected too, and a recorded image is recognised and
  removed under either name.
- The plan is journalled, existing files are backed up, every original hash is
  rechecked immediately before the swap, files are replaced atomically, and the
  result is re-read and verified before ownership is recorded. A failure leaves
  the previous files and a usable installation.

Durable identity lives per user in
`%LOCALAPPDATA%\WorldOverhaul\steam-integration.json` (backups in
`steam-backups/`), outside the `WorldOverhaul` runtime tree, so a clean release
does not destroy the record of what setup wrote to Steam. The next run finishes
or reports an interrupted earlier write before doing anything else.

Uninstall removes only the entries this installer positively owns for this user:
only a shortcut recorded against this installation's own launcher
(`REGISTEREDGAME`, `GAMEEXE` or the installed `worldOverhaul.exe`) is touched, so
a second WorldOverhaul installation on the same Windows account keeps its entry.
Steam is asked to close first, and if it is still running after the bounded wait
nothing is written at all: the entry stays and the maintenance page offers
**Retry Steam cleanup**. The removal itself runs on the successful exit dialog,
after the product transaction, so a failed or cancelled uninstall keeps the
entry, and an upgrade's uninstall of the previous product is excluded so the new
install never deletes its own shortcut. Nothing here runs in the execute
sequence. The maintenance page can also add the shortcut later with **Add Steam
shortcut**, which repeats the close, write and restart sequence.

### Steam artwork

Five PNG slots ship inside the MSI and are installed into
`<InstallFolder>\steam-artwork\`. The Windows actions and the Linux helper both
read them from there, so the MSI is the single source of truth:

| file | Steam grid file written next to the shortcut |
| --- | --- |
| `cover.png` | `<id>p.png` |
| `landscape.png` | `<id>.png` |
| `hero.png` | `<id>_hero.png` |
| `logo.png` | `<id>_logo.png` |
| `icon.png` | `<id>_icon.png` |

`<id>` is the unsigned decimal shortcut id from the state file. `build-installer.ps1`
stages exactly these five PNGs privately into the MSI (they are deliberately kept
out of the launcher payload and its allowlist) and refuses a missing slot or a
file that is not a PNG. The bundled PNGs are the final artwork supplied from
`C:/projects/BlenderAssets/Artwork/steam/*/final.png`, copied without re-encoding.
Their mapping and dimensions are documented in `steam-artwork/README.md`.

## Linux installation

Download `WorldOverhaul-<version>-linux.run` from the release. It contains the matching MSI and helper. Keep Steam running and logged in. Run as your normal desktop user, never sudo (replace `<version>` with the downloaded version):

```bash
bash WorldOverhaul-<version>-linux.run
```

The guided installer detects Steam libraries (including Flatpak Steam and external libraries), the game executable, Wine, and native/pipx/Flatpak Protontricks installations and versions. Choose **Steam / Proton** for a Linux Steam installation, or **Plain Wine** and an existing Wine prefix for an established Wine setup. Multiple game installations and tools are presented as choices. Undetected game paths have a file picker. Zenity or KDialog provides dialogs; otherwise prompts run in the terminal. `--terminal` forces text prompts.

Python 3.8+ is required. Proton mode requires Protontricks 1.14.0+ because that version added explicit compatibility-prefix selection. Old/broken installations produce an explanation and the [official setup instructions](https://github.com/Matoking/protontricks#installation). The helper checks `~/.local/bin` even when an older distro package shadows a pipx installation. Flatpak works directly, without aliases or PATH wrappers. Proton itself does not need to be on PATH. Start the game once through Steam using Proton to initialize its prefix, then close the game before installing. Plain Wine requires working `wine`/`winepath` and an initialized prefix; it does not inherit the native Linux Steam client's integration automatically.

Review the selected MSI, game, destination, runner, Steam root and prefix before starting. Desktop/application-menu shortcuts default to Yes. The helper verifies the actual runner prefix before invoking MSI, then uses MSI's basic progress UI rather than the custom Windows setup dialogs. Native MSI validation and update handling remain active; user-data preservation applies to ordinary releases, with the explicit clean-release exception above. Successful installation offers to launch WorldOverhaul; failed or canceled installation creates no shortcuts and launches nothing. This does not start the game automatically.

Shortcuts use the exact selected runner, Steam installation and prefix. Proton's version still follows Steam's game setting unless `PROTON_VERSION` was explicitly set. `STEAM_DIR` and `STEAM_COMPAT_DATA_PATH` overrides are shown and retained. Flatpak receives access to the selected folders for the invocation; no persistent Flatpak overrides or shortcut trust attributes are set. Desktop environments may still ask the user to allow launching a downloaded shortcut. Rerunning the helper updates its owned shortcuts; unchecking an option removes that owned shortcut.

Steam library integration is optional and preselected here too
(`--steam yes|no|ask`). It adds a non-Steam shortcut for the helper's own
wrapper, using the exact selected runner and prefix, and never forces a Proton
compatibility mapping of its own. As on Windows, Steam is asked to close after
the files are installed and immediately before the shortcut is written, and the
helper continues if the library cannot be reached. The same five artwork files
installed into `<InstallFolder>/steam-artwork/` are copied into the selected
account's `config/grid/` under the shortcut id. Afterwards Steam is started
again with the route that was used before (native or Flatpak) and the same
bounded readiness check as Windows decides whether the launcher may start;
guided retries cover a slow sign-in, and skipping leaves the installation
complete. Uninstall and `--remove-shortcuts` remove only shortcuts the helper
recorded as its own, and `--cleanup-steam` retries just that cleanup, for example
after Steam was running and the entry was deliberately left in place.

Diagnostics are overwritten, not accumulated, under `$XDG_STATE_HOME/worldoverhaul` (normally `~/.local/state/worldoverhaul`): `install-linux.log`, `install-msi.log`, and `launch-linux.log`. The launch log also covers shortcut failures before the GUI starts. Nothing is uploaded. The launcher keeps its separate `WorldOverhaul/logs/gui_injector.log`.

For a `.run`, pass helper options after `--`, for example `bash WorldOverhaul-<version>-linux.run -- --help` or `-- --terminal`. Advanced overrides include `--msi`, `--game`, `--proton`, `--wine-prefix`, `--appid`, `--steam`, shortcut choices and `--launch`. Normal installation needs none of them. `--uninstall` uses the MSI for the **installed version**; use that version's bundle. `--remove-shortcuts` removes only helper-owned shortcuts without running MSI. The separate `install-linux.sh` plus matching MSI remains usable for local build testing and earlier releases.

The Windows build embeds the exact MSI filename and SHA256 into a self-contained shell script. It needs no companion `.py` file on Linux. Its checksum detects mismatched/damaged downloads, not publisher authenticity. To regenerate just the helper for an existing local MSI without rebuilding or publishing binaries:

```powershell
.\write-linux-helper.ps1 -Msi <versioned-msi-path> -Destination <output-folder>\install-linux.sh
```

`install-linux.sh` in the source folder is a template; distribute the generated release copy. The Python source is `linux_installer.py`. Offline helper checks run with `python test_linux_installer.py --bash <bash-path>`; these use fake Steam/Wine/MSI fixtures and do not install anything.

## Validation boundary

Build the installer CMake target `CleanReleaseTests` and give its executable an
existing test-output parent. It creates its own fake game directory. Run the
default suite on Windows for NTFS junction and read-only coverage. Under Wine,
run `wine CleanReleaseTests.exe . --portable` from a disposable directory.
Also check the clean MSI in a private Wine prefix with a Linux directory symlink
inside the fake runtime pointing to a sibling fixture. Setup must reject the link
and preserve both trees. Repeat with a writable tree and no links to check removal.

Build/ICE database validation and isolated administrative extraction do not prove live installation, rollback, game initialization, Steam functionality or Wine/Proton compatibility. Acceptance testing must cover fresh install, manual-install adoption, newer-version upgrade with modified INIs/state, obsolete-owned-file removal, downgrade rejection, uninstall, blocked files, spaces/non-ASCII paths, canceled file picker and install rollback. Test on Windows and the chosen Wine/Proton versions. Do not test by installing into the development runtime or clean tester installation without a separately scoped deployment task.
