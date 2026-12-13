# WorldOverhaul launcher sources

This checkout contains the launcher, standalone editors, native C3D viewer,
definition/catalogue validators, updater and installer actions. Builds use only
this repository, the Windows/.NET toolchains and pinned third-party packages.
No other WorldOverhaul source checkout or Core SDK is required.

For current launcher behavior, UI conventions, report formats and the status
archive, see the [launcher history and direction](docs/launcher.md).

## Development build in _WODEV

From `sourceCode/launcher`, use the repository's root script. The first command
displays the resolved paths. The second builds, validates and installs the
launcher for the development game.

```powershell
./build.ps1 -ShowPaths
./build.ps1
```

| Output | Location relative to `_WODEV` |
| --- | --- |
| Managed and native build files | `build/launcher/` |
| Validated publication | `build/launcher/publish/RelWithDebInfo/` |
| Launcher and updater | `gameDev/WorldOverhaul/worldOverhaul.exe` and `gameDev/WorldOverhaul/worldoverhaul_updater.exe` |
| Launcher DLL, validators and runtime dependencies | `gameDev/WorldOverhaul/include/` |

The root script derives these paths from the checkout. On this workstation,
`C:\projects` is a junction to `D:\projects`, so `-ShowPaths` reports the
physical drive for the build and game directories. `-Configuration` selects
`Debug`, `RelWithDebInfo` (default), or `Release`. The development install
preserves game settings, component packages and the installed editor and viewer.
Infrastructure alone supplies the selected game's `WorldOverhaul/include/buildingGraph.dll`.
Both the hosted and standalone Building Editor load it on demand.

## Launcher release in _WODEV

From `sourceCode/launcher`, run `cmake --workflow --preset release` to build
the Windows x64 launcher and stage it in `_WODEV/Release/launcher`. This includes
the updater, complete self-contained `include/` tree, launcher assets and
repository settings. The preset leaves the game installation untouched.
See [release inputs and layout](tools/BUILD_SCRIPTS.md#launcher-release-preset).

## Standalone build

Use Windows x64, Visual Studio C++ tools, CMake 3.25+, .NET 8 and Python 3 for
offline checks. From this directory:

```powershell
./GuiInjector/build.ps1 -Configuration RelWithDebInfo
```

The default output is `artifacts/GuiInjector/publish/RelWithDebInfo`. `-BuildRoot`
and `-OutputRoot` override generated locations. RelWithDebInfo enables managed
and native optimization while retaining debug information. Builds do not require
a game installation and do not deploy by default. Explicit deployment adds
`-Deploy -GameRoot <installation>`; existing INI files remain owned by the user.

All native targets and tests can also be built together:

```powershell
cmake -S . -B artifacts/native -A x64 -DBUILD_TESTING=ON
cmake --build artifacts/native --config RelWithDebInfo --parallel 4
ctest --test-dir artifacts/native -C RelWithDebInfo --output-on-failure
```

Set `-DNATIVE_VIEWER_TEST_GAME_ROOT=<copied fixture>` at configure time to add the
asset-backed native tests. Runtime viewer tests need the game DLL and rendering
assets; use an isolated fixture because terrain/trees can generate cache files.
The native helper loads C3D at runtime; it does not link mod implementation DLLs.

The separate BuildingEditor and updater have their own build scripts. Installer
packaging consumes an explicit complete payload; optional legacy Loader and
WorkshopManager files must be supplied as prebuilt artifacts. No launcher build,
debug preparation or package command compiles those components.

## Verify source independence

```powershell
./tools/verify_standalone.ps1 -VerificationRoot D:/verification/launcher-run
```

Use a new directory outside this repository, with no game or sibling source
trees. The script copies tracked and untracked working source, records hashes,
builds all native targets and both managed applications, runs offline checks,
and audits MSVC read records plus evaluated managed source/resource items.
`-GameFixtureRoot` supplies copied asset data separately. Asset-dependent managed
checks report missing fixtures individually; their synthetic checks always run.

The full source/provenance and behavior comparison is documented in
`NativeSupport/README.md`. `tools/standalone_parity.py` compares frozen and new
validators on identical isolated catalogue/definition fixtures. Existing invalid
installed data must be reported separately from refactor differences.

Runtime `/config`, `/vfx`, native game assets and the game DLL are external data
inputs. Generated publications are separate from the authored defaults in
`GuiInjector/distribution`. Neither a build nor an import updates installed
catalogues, definitions or component registrations.
