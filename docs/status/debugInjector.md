# DebugInjector status

## Early native startup screen — built/tested, deployment blocked (2026-09-10)

- User-selected PNG vfx/gui/worldoverhaullogo.png on native black startup screen;
  original image retained, centered/aspect-fitted. Loader holds native logo phase
  until terminal component initialization, then native fade/menu. No GUI readiness
  dependency, new UI loop, log parsing, hardcoded count or easyStart change.
- Delay removal in both launchers reduces but does not eliminate pre-injection
  race. Missed logo/teardown is diagnosed and native menu remains usable.
- Debug Loader/package/DebugInjector builds passed; five focused CTests and native
  startup binding audit passed. GUI launcher Debug build and offline self-tests
  passed. Actual hook fixture covers failure/quit/renderer-exit/phase/sizing.
- Coherent deployment failed opening the locked Loader DLL BEFORE ANY WRITES.
  Neither Loader, package nor launchers were replaced; no launch/injection/live
  startup proof. Retry matching set after lock clears. Shared ABI unchanged.
- Authoritative native evidence and current limits:
  soviet-republic-research/analysis/gui/WORLDOVERHAUL_LOADING_LOG_NATIVE_WINDOW.md.

- Immediate injection now validates exact _Dev image, resolves LoadLibraryW by
  target system-module base plus export offset, and uses bounded module readiness.
  Maintained prepare_debug.ps1 unchanged. Existing remote-call lifetime retained.


Updated: 2026-09-08

## Current

- Main development launcher; Debug executable and PDB are present in
  `WorldOverhaulRoot`.
- Resolves `WorldOverhaulLoader.dll`, `configuration.ini`, and its log relative
  to its own executable directory.
- Waits for `SOVIET64.exe`, then injects the sibling Loader DLL.
- VS Code launches the game. Automatic window repositioning was removed from
  prepare_debug.ps1 (2026-09-14); the positioning helper is no longer launched.
  Script-only change: no build, tests, game launch or injection performed.
- VS Code preparation uses the primary `WorldOverhaul_build` tree, builds
  Loader/Injector only when their Debug artifacts are missing, and
  hash-synchronizes changed artifacts before starting DebugInjector hidden.
- Runtime deployment is mapped from `binary` paths in both `[package.*]` and
  standalone `[component.*]` sections, deduplicating shared package binaries
  and preserving subdirectories such as `bin/tools`.
- Launch preparation stops processes by basename (`SOVIET64`, `DebugInjector`,
  `debug-injector`), without validating their installation path. This is broader
  than the intended `_Dev` ownership and must not be reused as player-launcher
  process selection.

## Launcher research

- [Environment and injector audit](../../../soviet-republic-research/analysis/gui/LAUNCHER_STEAM_WORKSHOP_AND_INJECTOR_ENVIRONMENT.md)
  records the Steam/Workshop, Loader and GUI integration boundaries.
- Current injector chooses the first game basename match, waits two seconds,
  then verifies the requested Loader module path after remote LoadLibraryW.
  It has no exact-target CLI, native-readiness gate or Loader/component handshake.
- The legacy testInjector and modManager trees were removed by the 2026-09-29
  source cleanup; the Proton wrapper used the same superseded
  SovietModLoader/plugin/load-plan contract and is not a current launch backend.
- This audit used source, local metadata/PE inspection and official web docs.
  No implementation, build, deployment, launch or injection occurred.

## Evidence

- 2026-09-08 window placement: both PowerShell scripts parse successfully;
  Windows PowerShell 5.1 compiled the embedded C# interop and completed a
  one-second no-target timeout check with expected exit code 1. No game launch,
  injection or actual game-window move was performed for this change.
- Debug target builds successfully.
- The revised preparation script passes a PowerShell syntax check and ran
  successfully on 2026-08-31. It synchronized the package/Loader artifacts,
  started DebugInjector, and the injector loaded `WorldOverhaulLoader.dll`
  into `SOVIET64.exe`.

## Next

Confirm left-edge placement on the next normal VS Code windowed-game launch.

Before a launcher implementation, define exact installation/PID ownership,
asynchronous cancellation/timeouts and separate DLL/Loader/component readiness.
Fix the basename-wide process-stop assumption as part of that scoped work.
