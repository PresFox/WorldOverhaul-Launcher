# P6-T1: the Building editor page in the WorldOverhaul launcher

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 300)
Phase: 6 (into the launcher), bundle 1 of 2
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\GuiInjector
Additional writable directories: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
  (only the files named under ownership) and C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\release\guiinjector
  (navigation.ini only).
Read-only inputs (never edit anything there): the rest of WorldOverhaul (never touch `<WO>\bin`,
  `<WO>\include`, `<WO>\*.exe`, `<WO>\navigation.ini`, `<WO>\injector.ini`), media_soviet.
Baseline: phases 1 to 5 are accepted; the standalone `buildingEditor.exe` works. Read
  docs\agent-work\CHECKPOINT.md (in the BuildingEditor workspace), docs\agent-work\phase-6\launcher-integration-map.md
  in full, GuiInjector\AGENTS.md, then the code the map names. No Git.
Dependencies: P5-T1 (done).
Report path: C:\...\WorldOverhaul\src\BuildingEditor\docs\agent-work\phase-6\P6-T1-report.md (write it, and also return it as your reply).

## Goal and non-goals
Goal: the launcher gets a `Building editor` main-menu page for everyone (no `$IS_DEV` gating;
user decision) that opens the editor as one separate, resizable window (the launcher's shell is
a fixed 1200x900 and cannot host a 1500x950 viewport plus panels: a deliberate, user-approved
departure from AGENTS.md:431-433, which is scoped to inline definition editing); the editor
receives the launcher's game root, its live or cached Steam inventory and its session log; the
launcher's self-tests call the editor's; the installer lists include the new DLL; docs updated.
Non-goals (P6-T2): retiring the web tool, moving the schema generators and sample fixtures.
Not in scope: any change to the editor's behaviour beyond the environment hand-over.

## Done when
- D1 `WorldOverhaul.Injector.csproj` references `..\BuildingEditor\Editor\WorldOverhaul.BuildingEditor.csproj`;
  `dotnet build` of the launcher succeeds; both `packages.lock.json` files regenerate cleanly.
- D2 the launcher's `build.ps1` (Debug, Fable runs it) publishes and its `--self-test` passes,
  including the editor's suites and the menu count; `--ui-smoke-test` passes with the new page in
  the page loop; `include\WorldOverhaul.BuildingEditor.dll` is in the publish tree.
- D3 Fable's check on the deployed dev launcher: the `Building editor` entry appears between
  Workshop and Settings with the shipped release navigation.ini and with the older dev
  `navigation.ini` (insert-when-missing); the page's Open button opens the editor window once
  (a second click activates it); the editor lists workshop buildings from the launcher's
  inventory; closing the launcher with unsaved edits shows the editor's discard dialog first.

## Amendments after phase 5 (read first; where they differ from the contracts below, they win)
- Delivered shapes to build on (P5-T1, accepted 2026-09-23 06:51): `EditorWindow(BuildingLocation
  location, string gameRoot, string? workshopCachePath = null)` and `EditorWindow(string
  buildingFolder, string gameRoot, string? workshopCachePath = null)`; the window keeps `_location`,
  `_gameRoot` and `_workshopCachePath`, and `OpenBuilding()` builds
  `new OpenBuildingDialog(_gameRoot, _workshopCachePath)`; `OpenBuildingDialog(string gameRoot,
  string? workshopCachePath = null)` builds `new BuildingSources(gameRoot, workshopCachePath)`;
  `BuildingSources(string gameRoot, string? workshopCachePath = null, string? workshopContentRoot =
  null)` reads the cache in its private `ReadWorkshopCache()` through `WorkshopInventory.ReadCache`
  (null → a folder scan of the content root; `SourceHint(Workshop)` names which);
  `WorkshopInventoryItem(ulong Id, uint State, string Folder)`, `WorkshopInventory.IsInstalled(uint)`;
  `EditorLog.Sink` (`Action<string>?`) is set once by `App\Program.Main`; `EditorWindow.ConfirmDiscard`
  (`Func<Task<bool>>?`) is the test seam, and `OnClosing` cancels a dirty close and runs the discard
  dialog asynchronously (`ConfirmDiscardAsync` → `_closingConfirmed = true; Close()`).
- Environment contract, adjusted: `EditorEnvironment(string GameRoot,
  Func<IReadOnlyList<WorkshopInventoryItem>?>? WorkshopItems = null, Action<string>? Log = null,
  string? WorkshopCachePath = null)` in `Editor\EditorEnvironment.cs`. `BuildingSources(EditorEnvironment
  environment, string? workshopContentRoot = null)`: a non-null `WorkshopItems` result replaces the
  cache read (a null result falls back to the cache file or the scan, as today) and the hint then
  says "from the launcher's Steam list". `OpenBuildingDialog(EditorEnvironment environment)`.
  `EditorWindow(EditorEnvironment environment, BuildingLocation initial)`: the initial building is
  required (a release user has no dev fixture, so the window never guesses one); the two existing
  constructors wrap it with `new EditorEnvironment(gameRoot, null, null, workshopCachePath)`; the
  constructor sets `EditorLog.Sink = environment.Log` when that is non-null; the window keeps the
  environment and hands it to its Open dialog. Add `public BuildingLocation Location => _location;`
  (the building currently shown, which the window's own Open ▾ may change).
- Launcher page flow, adjusted: the `Open building editor` button first shows
  `new OpenBuildingDialog(environment).ShowAsync(this)` (owned by the launcher window); a chosen
  building constructs `new EditorWindow(environment, chosen)` (Name "BuildingEditorWindow",
  modeless, owner-less, `Show()`); while the editor is open the button only activates it (its own
  Open ▾ switches buildings). On the editor's `Closed`, remember `buildingEditor.Location` as the
  last opened building (shown on the page and offered as the dialog's... no: simply shown). Also
  add `internal void OpenBuildingEditor(BuildingLocation location)` on MainWindow that skips the
  dialog; the page test calls it by reflection (twice: one window, still one), so no modal dialog
  is driven headlessly. The button's own handler calls the dialog then that method.
- Closing guard, adjusted: `public Task<bool> TryCloseAsync()` on `EditorWindow`: not dirty →
  `Close()` and true; dirty → the discard dialog (or `ConfirmDiscard`), then on discard
  `_closingConfirmed = true; Close();` and true, else false (the editor stays open). The launcher's
  `Closing` handler, before its existing checks: when `buildingEditor` is open and the close is not
  yet confirmed, `e.Cancel = true`, await `TryCloseAsync()`, and on true set a confirmed flag and
  call `Close()` again (mirror `EditorWindow.OnClosing` + `ConfirmDiscardAsync`).
- Counts: after phase 5 the editor's `--self-test` has 48 checks and `--ui-smoke-test` 30;
  `BuildingEditorTests.Run(gameRoot)` returns 0 when all pass and prints its own PASS lines, so the
  launcher's wrapper check reports only the exit code.
- The BuildingEditor `artifacts\` folder was moved out by Fable; create what you need.

## Contracts

### Editor side (BuildingEditor\Editor, additions only)
    // Editor\EditorEnvironment.cs
    public sealed record EditorEnvironment(string GameRoot, Func<IReadOnlyList<WorkshopInventoryItem>?>? WorkshopItems, Action<string>? Log, string? WorkshopCachePath = null);
        // WorkshopItems: the launcher's live SteamResult mapped to WorkshopInventoryItem (Id, State, Folder); null -> the editor reads the cache file (or the given path); Log: EditorLog.Sink
    // Editor\Ui\EditorWindow.cs: constructor EditorWindow(EditorEnvironment environment, BuildingLocation? initial = null)
    //   (the existing constructors wrap it with an environment built from the game root); `public bool TryClose()` -> runs the discard dialog when dirty, returns false when the user cancelled
    // Editor\Sources\BuildingSources: constructor overload taking the environment (items provider instead of the cache path)
    // Editor\Tests\BuildingEditorTests.Run(gameRoot) and RunUi(dir) stay the entry points the launcher calls

### Launcher side (GuiInjector)
- `Configuration.DefaultMenu`: `new("building_editor", "root", "Building editor")` between
  workshop and settings; `SelfTests.cs:26` expects 16.
- `MainWindow.LoadMenu`: insert-when-missing for `building_editor` before `settings` (clone
  `MainWindow.cs:143-146`).
- `MainWindow.Navigate`: `case "building_editor": BuildingEditorPage(); break;`.
- New file `BuildingEditorPage.cs` (`public sealed partial class MainWindow`): fields
  `EditorWindow? buildingEditor; BuildingLocation? lastOpenedBuilding;`, `private void BuildingEditorPage()`
  builds (Panel + Text idiom, copy `BranchSettingsPage.cs:1-25` for the skeleton): a short
  description, an `Open building editor` ActionButton (Name "OpenBuildingEditor"), the last opened
  building's name when any, and a muted line saying whether the Steam list is live, cached or
  absent (reuse `WorkshopPage.cs:78-89`'s wording idiom). Opening: if `buildingEditor` is open ->
  `if (WindowState == Minimized) ...; Activate()` on it; else construct
  `new EditorWindow(new EditorEnvironment(gameRoot, () => inventory items mapped, log.Write), lastOpenedBuilding)`,
  set `Name = "BuildingEditorWindow"`, `Show()` (modeless, owner-less so the launcher stays usable),
  track `Closed` to null the field and remember the last building.
- `MainWindow.Closing`: before the existing checks, if `buildingEditor != null && !buildingEditor.TryClose()`
  cancel the close (the editor's own discard dialog decides); `Closed` disposes/closes it.
- `SelfTests.Run()`: register `BuildingEditorTests.Run(gameRootOrNull)` result 0 check at the end
  of the suite list (skip note when no game root); `SelfTests.RunUi()`: add "building_editor" to
  the page loop (:78) and the wording (:137); a new `BuildingEditorPageTests.RunUi(root)`
  (copy `InstalledDllVersionTests.cs` in shape; reflection idiom `LauncherWorkflowTests.cs:58-63`):
  navigates to the page, clicks `OpenBuildingEditor`, asserts one owned/tracked window named
  "BuildingEditorWindow" exists, clicks again and asserts still one, closes it.
- `release\guiinjector\navigation.ini`: `$PAGE building_editor|root|Building editor|` after
  workshop. Do not edit the dev runtime `<WO>\navigation.ini` (the insert covers it; Fable checks
  both cases).
- `installer\build-installer.ps1`: `$required` (:41) and the signing array (:60) gain
  `'include/WorldOverhaul.BuildingEditor.dll'`.
- Docs: `GuiInjector\status.md` new top entry + the `## Current` pages bullet; `GuiInjector\AGENTS.md`
  a short note under the editing rule (:431-433) that the Building editor is a separate window by
  decision; `<WO>\status.md` dashboard line (one bullet, current truth only, evidence level named);
  BuildingEditor `status.md` phase 6 entry; BuildingEditor README (integrated mode).

## Context to read
launcher-integration-map.md (all), MainWindow.cs 1-100 and 130-210, BranchSettingsPage.cs,
BugReportPage.cs, WorkshopPage.cs 1-100, SelfTests.cs, LauncherWorkflowTests.cs 50-100,
InstalledDllVersionTests.cs, WorldOverhaul.Injector.csproj, installer\build-installer.ps1 35-70,
GuiInjector\AGENTS.md 100-130, 200-240, 325-340, 425-435; BuildingEditor: Editor\Ui\EditorWindow.cs,
Editor\Sources\BuildingSources.cs, WorkshopInventory.cs, App\Program.cs, EditorLog.cs.

## Files and ownership
May change (GuiInjector): Configuration.cs (DefaultMenu only), MainWindow.cs (LoadMenu, Navigate,
Closing/Closed), new BuildingEditorPage.cs, new BuildingEditorPageTests.cs, SelfTests.cs,
WorldOverhaul.Injector.csproj, packages.lock.json, installer\build-installer.ps1 (the two arrays
only), status.md, AGENTS.md (one note). May change (BuildingEditor): Editor\EditorEnvironment.cs
(new), Editor\Ui\EditorWindow.cs (constructor + TryClose), Editor\Sources\BuildingSources.cs
(overload), Editor\packages.lock.json, status.md, README.md. May change: release\guiinjector\navigation.ini.
Must not: anything under `<WO>\bin`, `<WO>\include`, `<WO>\navigation.ini`, `<WO>\injector.ini`,
the C++ sources, media_soviet.

## Verification
- `dotnet build WorldOverhaul.Injector.csproj` -> 0 errors
- `dotnet run --project WorldOverhaul.Injector.csproj -- --self-test` -> exit 0 (report the PASS lines that changed)
- `dotnet run --project WorldOverhaul.Injector.csproj -- --ui-smoke-test --game-root <game root> --output artifacts\ui-smoke.png` -> exit 0; leave `artifacts\` in place (deletion is blocked in your sandbox; Fable moves it out)
- `dotnet run --project ..\BuildingEditor\App\...csproj -- --self-test` still green
- Do not run the launcher's build.ps1 (it publishes and deploys; Fable runs it) and no windowed runs.

## Budget and stop rules
Up to 300 turns. Never emit more than about 250 lines of code in one response (the 32,000
output-token cap discards the whole response): Write a file's first part, then append the rest
with Edit calls of at most ~200 lines each. Milestones: ProjectReference + environment +
constructor; menu + page + navigate; closing guard; tests; installer lists + docs.

## Required return
STATUS; changed paths (both workspaces); commands with exit status and salient output; decisions
for Fable; resume checkpoint if unfinished.
