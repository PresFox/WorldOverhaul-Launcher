WorldOverhaul - Windows x64 release payload

Installer payload: install the contents of this directory into
<selected game directory>/WorldOverhaul/ and launch worldOverhaul.exe there.
The selected game directory must contain SOVIET64.exe.
This folder is not an installer and should not be launched from the release
staging directory.

Included: self-contained .NET 8/Avalonia launcher, WorldOverhaulLoader.dll,
worldoverhaul_updater.exe, Stable bin/workshopManager.dll, config/core/settings.ini
and clean Loader/launcher configuration. Keep the include/ directory beside worldOverhaul.exe.
The native support DLLs use the statically linked Release C++ runtime.
No separately installed .NET SDK/runtime or Visual Studio is needed.

Direct infrastructure editor (for testing):
  worldOverhaul.exe --edit-definition "config\infrastructure\roads\native\road_brick\road_brick.ini"
Run that example from WorldOverhaul/, or supply an absolute definition path.
The definition selects its own installation and infrastructure category.
Only the editor opens; installation updates, Steam preparation and auto_start are
skipped. Save/Cancel closes the editor. Logs go to logs/definition_editor.log.

Steam must be running and logged in. The game and Steam are not bundled.
WorldOverhaul.dll and component/content resources come from the required
Steam Workshop items during launcher preparation, not from this payload.

config/launcher/settings.ini and navigation.ini are supplied from the authored release folder.
Launcher settings use key=value and include language=en for future translations.
On first launch, old injector.ini settings are converted only if the new file is
absent; the old file is retained untouched.
Core, Infrastructure, content editors and Screenshots are available in navigation.
Experimental downloads its matching Loader, bin-exp DLLs and wo_packages.ini
from experimental.json when selected. Do not reuse Stable component mappings
in that registry. The launcher update channel is shared by all branches.
Third-party DLL support is available only on Experimental and remains opt-in. Discord username is
requested locally; screenshots are stored in WorldOverhaul/screenshots.
Missing launcher identity and runtime directories are created on first
launch/preparation. Cached Steam inventory, logs and Easy Start are not bundled.

Installer upgrades: preserve existing configuration.ini, config/launcher/settings.ini,
component settings and user state. Replace navigation.ini and program binaries
only while the launcher and game are closed. Do not run the launcher during
installer packaging; it would create first-launch settings in the selected game.

This is an unsigned pre-alpha build. Windows behavior has offline validation;
clean installation, live game initialization and Wine/Proton are not yet verified.
