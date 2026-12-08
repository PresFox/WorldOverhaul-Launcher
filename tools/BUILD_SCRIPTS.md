# Launcher build and packaging entry points

The source checkout is sufficient for compilation. No game installation or
sibling mod checkout is inferred or compiled. Install .NET 8 SDK, CMake 3.25+,
Visual Studio 2022 C++/Windows SDK and Python 3 for the offline tests. NuGet
packages are restored using the projects' lock files.

From the checkout root, build the launcher and its local native helpers with:

```powershell
./GuiInjector/build.ps1 -Configuration RelWithDebInfo
./GuiInjector/build.ps1 -Configuration Release -BuildRoot D:/build/launcher -OutputRoot D:/packages/launcher
./BuildingEditor/build.ps1 -Configuration RelWithDebInfo
./InjectorUpdater/build-updater.ps1 -Configuration RelWithDebInfo
```

Generated output defaults to `artifacts/` within this repository. Each script
accepts explicit build/output paths. The launcher script passes its chosen
native build paths to MSBuild and puts .NET intermediates under its build root.
Use a short explicit build path if MSVC's generated tracking filenames exceed
Windows path limits; changing the build path does not move or copy source code.
Release and RelWithDebInfo use optimized managed code; RelWithDebInfo retains
symbols. The launcher script tests the published apphost, builds/tests the
updater locally, and promotes the completed publication while retaining the
previous publication for rollback. Failed builds do not replace it.

`GuiInjector/distribution/` holds authored package defaults. The launcher
baseline supplies the default version; `-Version` overrides only generated
package metadata and build resources. Builds never rewrite these source files.
`cmake/import-provenance.json` records the source and SHA-256 of the initial
default/helper imports; these are now independently maintained launcher files.

No build deploys or opens the game. `-Deploy -GameRoot <installation>` explicitly
copies launcher/editor output to that installation. Existing INI settings are
preserved. BuildingEditor `-Run -GameRoot <installation>` explicitly opens the
editor; supplying GameRoot also enables its asset-dependent screenshot check.
Ordinary synthetic/headless build checks do not need game assets. Native viewer
integration requires runtime game assets and `C3DDLL64.dll` separately.

## Installer and component packages

Use `GuiInjector/build.ps1 -Configuration Release -LoaderPath <prebuilt-WorldOverhaulLoader.dll>` to prepare a complete MSI input. Package it on Windows with `GuiInjector/installer/build-installer.ps1 -Payload <published-directory>`. For local verification add `-AllowUnsigned`. Release builds use a signing certificate and timestamp. The script emits the MSI, its inventory and the Linux helper. The installer contains the launcher, updater and root Loader. The selected Workshop packages supply the components. [Installer payload contract](../GuiInjector/installer/README.md#launcher-payload)

Component Workshop preparation is prebuilt-only:

```powershell
python GuiInjector/tools/release_component.py --config <releaser.ini> --prebuilt --branch stable
```

`$SOURCE_ROOT` and `$BUILD_DIRECTORY` in the supplied recipe identify prebuilt
input files. No CMake cache or mod source is read or compiled. The caller must
supply the correctly versioned/branched DLL; packaging does not stamp or verify
its embedded version. Manifest hashing, staging, rollback and backup retention
remain in effect.

`debugInjector/prepare_debug.ps1` is a separate, explicit runtime preparation
command. It requires both `-GameRoot` and `-ModBuildRoot`; the latter must contain
the selected configuration's prebuilt Loader/package/components and PDBs. All
required artifacts are checked before installation/process/dump-setting changes.
Only a missing local DebugInjector may be compiled. It never builds mod source,
and process stopping is restricted to the selected installation's paths.

## Focused script checks

```powershell
./tools/test_build_scripts.ps1
python -m unittest discover -s GuiInjector/tools -p test_release_component.py
python tools/test_source_boundary.py
python tools/audit_source_boundary.py
```

The PowerShell suite uses a temporary checkout with no game ancestor and mocked
compilers/processes. It does not deploy, modify registry settings, or launch the
game. The source-boundary tests also run through top-level CTest when
`BUILD_TESTING` is enabled. Full clean-room compilation and dependency-read
inspection are a separate verification step.
