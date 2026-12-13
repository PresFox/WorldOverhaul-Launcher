# Launcher build and packaging entry points

The source checkout is sufficient for compilation. No game installation or
sibling mod checkout is needed to compile. Install .NET 8 SDK, CMake 3.25+,
Visual Studio 2022 C++/Windows SDK and Python 3 for the offline tests. NuGet
packages are restored using the projects' lock files.

## Launcher release preset

Run this in `_WODEV/sourceCode/launcher` on Windows with Visual Studio 2022 x64.

```powershell
cmake --workflow --preset release
```

The equivalent separate commands are `cmake --preset release` and
`cmake --build --preset release`. The latter runs the `wo_release` target.
One CMake project builds the updater, both validators and the native viewer.
The .NET publisher uses those binaries and builds the launcher and hosted editor.
The updater and launcher default to the version in
`GuiInjector/distribution/launcher-baseline.json`. To select one version for
a release, configure with a three-part version and then build the configured tree.

```powershell
cmake --preset release "-DWORLD_OVERHAUL_LAUNCHER_VERSION:STRING=0.3.11"
cmake --build --preset release
```

The apphost, `include/WorldOverhaul.Injector.dll` and bundled updater use
file version `0.3.11.0` and product version `0.3.11` in this example.
The output `launcher-baseline.json` records `0.3.11`. The checked-in marker,
project and resource files stay unchanged. A new `cmake --preset release`
without the override resets a reused build folder to the authored default.
The one-step workflow also configures the preset again, so use the two
commands above for an override.

| Location relative to `_WODEV` | Purpose |
| --- | --- |
| `build/release/launcher/` | CMake and .NET intermediates, staging and previous publications |
| `gameDev/WorldOverhaul/` | Read-only asset source (`WORLD_OVERHAUL_RELEASE_ASSET_ROOT`) |
| `Release/launcher/` | Shared launcher output under `WORLD_OVERHAUL_RELEASE_ROOT` for both channels |

Each build stages a fresh directory with `worldOverhaul.exe`,
`worldoverhaul_updater.exe`, the complete self-contained `include/` tree,
`navigation.ini`, `README.txt` and `launcher-baseline.json`. It copies
`vfx/launcher/`, `config/launcher/` and, when present, `tutorials/launcher/`
recursively. Runtime `*.state` files, debug symbols and the developer's
`config/launcher/settings.ini` are excluded. The last config file comes from
`GuiInjector/distribution/config/launcher/settings.ini`. A successful build
replaces the previous output so removed assets disappear.

Infrastructure owns `include/buildingGraph.dll` on both branches. Launcher
publication omits this file even when an older editor project supplies a
fixture for offline tests. Neither launcher Workshop updates nor the
MSI should install, repair or remove the branch's copy.

This is a local staging step. It runs no self-tests and performs no deployment,
signing or upload. The Loader belongs to Core and components build separately.
MSI assembly has its own [payload contract](../GuiInjector/installer/README.md#launcher-payload)
with an explicit Loader and a narrower asset list.

## Standalone builds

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
