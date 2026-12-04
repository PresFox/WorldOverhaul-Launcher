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

## Explicit prebuilt mod inputs

Ordinary launcher publication does not ship or require the retired standalone
Workshop Manager, nor compile Loader/components. For legacy payload preparation
only, `GuiInjector/build.ps1 -ModArtifactsRoot <folder>` copies the supplied
`WorldOverhaulLoader.dll` and `bin/workshopManager.dll` from that folder.

The legacy MSI command requires an explicit complete `-Payload`; it retains its
existing payload allowlist (including those two prebuilt DLLs). Supply a curated
legacy payload matching that allowlist, which excludes `config/core/settings.ini`
and PDBs present in ordinary development publications. It does not compile mod
binaries. `-BuildRoot`, `-ToolsRoot` and `-OutputDirectory` select its generated
locations; WiX remains pinned at 6.0.2. Signing options and MSI behavior are
unchanged. No installer is run by this build command.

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
