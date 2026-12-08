WorldOverhaul - Windows x64 release payload

Run setup and select the game directory containing SOVIET64.exe. Setup installs
the launcher in WorldOverhaul beside the game. Start worldOverhaul.exe there.

The installer includes the self-contained Windows launcher, its standalone
updater, the root WorldOverhaulLoader.dll and the launcher runtime under include/. Keep that directory beside the launcher.
The native helpers use the Release C++ runtime. The application includes .NET 8.

Direct infrastructure editor (for testing):
  worldOverhaul.exe --edit-definition "config\infrastructure\roads\native\road_brick\road_brick.ini"
Run that example from WorldOverhaul/, or supply an absolute definition path.
The definition selects its own installation and infrastructure category.
Only the editor opens; installation updates, Steam preparation and auto_start are
skipped. Save/Cancel closes the editor. Logs go to logs/definition_editor.log.

Direct catalogue asset editor:
  worldOverhaul.exe --edit-asset surfaces Brick
Supply a catalogue and a unique display name or catalogue reference. Quote names
containing spaces. Use --game-root <installation> to select another game folder.

Sign in to Steam before preparing the installation. Stable and Beta share the
launcher. Your selected branch determines which component packages the launcher
retrieves from Workshop. The release catalogue supplies the paths and hashes
used to verify the Loader and component DLLs during preparation.

Launcher preferences are saved in config/launcher/settings.ini. On first
launch, an installation with earlier launcher preferences can import them.
Ordinary installer upgrades preserve player settings and component data.
Close the launcher and the game before updating the installation.
