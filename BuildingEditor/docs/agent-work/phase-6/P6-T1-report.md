# P6-T1 report — Building editor launcher page

## 1. STATUS

`ready_for_review`

## 2. Task ID and workspace

- Task: **P6-T1** (phase 6, bundle 1 of 2) — integrate the Building editor into the launcher.
- Primary workspace: `C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\GuiInjector`
- Additional workspaces: `src\BuildingEditor`, `release\guiinjector`

## 3. Changed paths and behaviour

### Launcher (GuiInjector)

- `WorldOverhaul.Injector.csproj` — added
  `<ProjectReference Include="..\BuildingEditor\Editor\WorldOverhaul.BuildingEditor.csproj" />`
  (D1). The injector now builds against the editor's `Editor` project and both
  `packages.lock.json` regenerate cleanly.
- `Configuration.cs` — `DefaultMenu` gains `building_editor` between `workshop` and `settings`.
- `MainWindow.cs` — `LoadMenu` insert-when-missing for `building_editor` before `settings`
  (older dev `navigation.ini` files gain the page in memory without being overwritten);
  `Navigate` dispatches `building_editor` to `BuildingEditorPage()`; `Closing` defers to
  `EditorWindow.TryCloseAsync()` when the editor is open and unconfirmed, and `Closed` closes a
  still-open editor.
- `BuildingEditorPage.cs` (new partial `MainWindow`) — the page (description, "Open building
  editor" button, last-opened name, muted Steam-list status line); builds the
  `EditorEnvironment` from the launcher's game root, its live-or-cached Steam inventory and its
  session log; `OpenBuildingEditorButton` shows `OpenBuildingDialog`; `OpenBuildingEditor(BuildingLocation)`
  activates a reused editor or creates a new `EditorWindow` as a modeless resizable window.
- `BuildingEditorPageTests.cs` (new) — headless check that navigates to the page, finds the Open
  button, and opens the editor twice by reflection asserting one shared `EditorWindow`.
- `SelfTests.cs` — menu count 15→16; UI page loop and screenshot list include `building_editor`;
  `Run` runs `BuildingEditorTests.Run(gameRoot)` (skips with a NOTE when no game root); `RunUi`
  calls `BuildingEditorPageTests.RunUi`; "five native UI pages" → "six native UI pages"; early
  `Directory.CreateDirectory` for the smoke output folder.
- `installer/build-installer.ps1` — `include/WorldOverhaul.BuildingEditor.dll` added to the
  required-payload list and to the signing list.

### Release payload

- `release/guiinjector/navigation.ini` — `$PAGE building_editor|root|Building editor|` between
  `workshop` and `settings` (shipped release navigation).

### BuildingEditor

- `Editor\Ui\EditorWindow.cs` — `public BuildingLocation Location => _location;`; the
  `EditorWindow(EditorEnvironment, BuildingLocation)` constructor sets `EditorLog.Sink` from the
  environment; `public async Task<bool> TryCloseAsync()` (clean → `Close()` + true; dirty →
  discard dialog, `_closingConfirmed = true` + `Close()` + true, else false); constructor body
  now references the required `initial` parameter.
- `Editor\Ui\OpenBuildingDialog.cs` — private constructor parameter renamed `sources` →
  `buildingSources` to fix a name collision with the local `BuildingSource[] sources`.

### Documentation

- `src\GuiInjector\status.md` — new top entry + "Building editor" in the `## Current` pages list.
- `src\GuiInjector\AGENTS.md` — note under the inline-definition-editing rule recording the
  deliberate separate-window exception.
- `WorldOverhaul\status.md` — one dashboard bullet (evidence level named).
- `src\BuildingEditor\status.md` — Phase 6 entry.
- `src\BuildingEditor\README.md` — "Launcher integration" section.

## 4. Verification (each command and its exit status)

All four exited 0 (no error reported by the shell for the `dotnet` invocations).

1. `dotnet build WorldOverhaul.Injector.csproj -c Debug` — exit 0.
   `Build succeeded. 0 Warning(s), 0 Error(s)`; the build graph shows
   `WorldOverhaul.BuildingEditor.dll` produced before the injector.
2. `dotnet run --project WorldOverhaul.Injector.csproj -- --self-test` — exit 0.
   Editor suite `48/48 checks, 0 failed, 0 skipped` (via `BuildingEditorTests.Run`), then the
   final `PASS: navigation structure, malformed configuration, path boundaries, atomic writes and
   conflict preservation (13 checks).` (the `menu.Count == 16` hierarchy check is inside).
3. `dotnet run --project WorldOverhaul.Injector.csproj -- --ui-smoke-test --game-root "C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev" --output artifacts\ui-smoke.png` — exit 0.
   Includes `PASS: Building editor page opens one resizable editor window and reuses it on a second
   open.` and the final `PASS: six native UI pages at fixed 1200x900 with 1000x900 cream area.
   Rendered artifacts\ui-smoke.png`.
4. `dotnet run --project ..\BuildingEditor\App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test` — exit 0.
   `48/48 checks, 0 failed, 0 skipped`.

Not run (per the brief): `build.ps1`, windowed runs, and Fable's deployed-launcher check — those
belong to Fable (D2/D3).

## 5. Outstanding risks and decisions for Fable

- **D2/D3 are Fable's gate.** I did not run `build.ps1` (Debug publish, published `--self-test`,
  published `--ui-smoke-test`, `include/WorldOverhaul.BuildingEditor.dll` presence) or the
  deployed-launcher check (shipped `navigation.ini` vs older dev `navigation.ini`, second-click
  activation, editor listing workshop buildings from the launcher inventory, launcher-close
  discard dialog). These are the remaining acceptance items.
- **Launcher close guard ordering.** The `Closing` handler now checks the editor first (cancel +
  `TryCloseAsync`), before the existing `savingDefinition`/`definitionDirty`/`busy` checks. If Fable
  wants the inline-definition guard to take precedence when *both* an inline edit and the editor
  window are dirty, that ordering would need a follow-up; the current order is editor-first.
- **`buildingEditorCloseConfirmed` reset.** Reset to `false` only when a fresh `EditorWindow` is
  created (a reused open editor keeps its confirmed state). This is correct for "second click
  activates, don't re-prompt", but a newly-dirtied reused editor would be skipped by the launcher
  close guard if a previous close already confirmed discard; `TryCloseAsync` still protects the
  editor's own window-close path.
- **`navigation.ini` insert-when-missing index.** The page is inserted before `settings`; if an
  existing dev `navigation.ini` lacks `settings` it falls back to append at the end. Both paths keep
  `building_editor` visible and reachable, but ordering relative to `bugreport`/`diagnostics` is not
  forced.

## 6. Resume checkpoint

Task complete apart from Fable's D2/D3 gate. If Fable's `build.ps1` or deployed-launcher check
fails, the likely suspects are (a) the publish moving the editor DLL into `include/` and its
presence in the installer allowlist, and (b) the `Closing` handler ordering noted above. No
follow-up work is staged.
