# UI-R11: the Menu button opens a window with the building actions (new, open by source, save, save as, upload, quit)

PARKED 2026-09-23 15:55 (user: "don't go too fast and populate the menus already, just make
them"). Not dispatched. UI-R9 now builds the Menu window shell (the thirteen controls, the Open
entries, Save, Quit, the mode radios, Reload, Fit view; Create new building, Save building as
and Upload to workshop disabled), so this brief keeps only the behaviour behind the three
disabled entries: re-cut it against the shell before dispatch.

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 240)
Phase: post-plan UI rounds (user feedback on the Building Editor)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor (edits are accepted only here)
Read-only inputs: none
Baseline: no Git in this tree. The tree is as UI-R10 left it (accepted by Fable before this
dispatch): eight modes, the side panel driven by the mode, Effects mode with the Sounds and
Lights cards, one undo history over building.ini and renderconfig.ini (`DocumentSet`,
`EditorSession.Render`, `ApplyRender`), and the `MenuButton` whose `Flyout` is `MainMenu` (a
`MenuFlyout` with `MenuOpen`, `MenuReload`, `MenuFit`, a separator, the radio items `MenuWorld`
and `MenuNative`). The Debug build has 0 errors, `--self-test` passes 68/68 and
`--ui-smoke-test` passes every check (read `TotalChecks`). Read the files as they are.
Dependencies: UI-R10 (accepted).
Report path: docs\agent-work\ui-rounds\UI-R11-report.md

## Goal and non-goals
The user (2026-09-23): "For the 'Menu' button, open a new window on top with the usual controls:
'Create new building' 'open saved building' 'Open native building' 'Open workshop building'
'Save building' 'Save building as' 'Upload to workshop' 'Quit'".

Goal: the Menu button opens a modal window with those eight actions (plus the editor's mode
choice, Reload and Fit view, which lived in the flyout), and each action works: a new building
is a folder with a template building.ini and an imported model, converted on open; the three
Open actions open the existing Open dialog on the right source; Save as copies the building into
a new folder and switches to it; Upload explains the game's uploader; Quit closes the editor
with the usual unsaved-changes prompt. Non-goals: no Steam upload from the editor (the game
uploads WIP items), no new WIP items (they need ids the game assigns), no change to the Open
dialog beyond a preselected source, no new packages.

## Facts
- Editor buildings live in `media_soviet\buildingeditor\userbuildings\<name>\` (created on
  demand). Workshop WIP items live in `media_soviet\workshop_wip\<item>\` with a
  `workshopconfig.ini` whose `$OBJECT_BUILDING <name>` lines name the building folders inside
  the item (`WorkshopConfigParser.Read`, `BuildingSources.ListWip`); the fixture item
  9000000042 lists two_floor_test and others. The game's uploader takes WIP items from that
  folder.
- A writable folder without renderconfig.ini and with exactly one OBJ / glTF / GLB converts on
  open (`ConvertOnOpenObj`, `ModelConverter.Convert`, `BuildingStore.LoadCore`), producing the
  NMF, the `.nmf.mtl`, the DDS textures and a renderconfig.ini from `ModelConverter.RenderConfigTemplate`.
  `BuildingStore.LoadCore` needs a building.ini to exist.
- A building.ini template: the type line (a `$TYPE_*` token from `BuildingSchema.Types`),
  `$NAME <name>`, then one default directive (`DirectiveValues.Default(spec, schema, nodeNames)`)
  for every token in `Schema.Requirements[type].Required` that is not the type itself, in the
  schema's category order (`BuildingDocument.InsertionIndex`), and the fixture's line ending
  (CRLF) and closing `end` line as `two_floor_test\building.ini` has it. Node names are unknown
  before conversion, so `nodeNames` is empty; the user fixes node fields afterwards and the
  Problems dock says so.
- `OpenBuildingDialog` selects `BuildingSource.Editor` at construction (`_source`,
  `SelectSource`, the `SourceEditor`… buttons).
- `EditorWindow.OpenLocationAsync(location)` asks about unsaved changes through `ConfirmDiscard`
  / the discard dialog and then `BeginLoad`s; `SaveBuilding()`; `OnClosing` runs the same prompt;
  `PickModelFile` is the test hook for the file picker; `ShowSaveMessage` writes the status cell.

## Done when
- UI-R11-A: `MenuWindow` (`Editor\Ui\MenuWindow.cs`, a `Window` named `MenuWindow`, title
  "Menu", 380 x 560, `CanResize = false`, centred on the owner, Escape closes it) opened by
  `MenuButton`'s click through `EditorWindow.ShowMenu()` (public, returns the window for tests;
  `ShowDialog(this)`); the `MainMenu` flyout goes away. Contents, top to bottom, as full-width
  buttons in three `EditorControls.Card`s: "Building": `MenuNew` "Create new building…",
  `MenuOpenSaved` "Open saved building…", `MenuOpenNative` "Open native building…",
  `MenuOpenWorkshop` "Open workshop building…"; "Save": `MenuSave` "Save building" (enabled only
  when the session is dirty and writable), `MenuSaveAs` "Save building as…", `MenuUpload` "Upload
  to workshop…"; "Editor": the radio buttons `MenuWorld` "WorldOverhaul mode" and `MenuNative`
  "Native mode" (checked from `EditorMode`, calling `SetEditorMode`), `MenuReload` "Reload",
  `MenuFit` "Fit view", `MenuQuit` "Quit". Every action closes the menu window first, then runs.
- UI-R11-B: Create new building. `MenuNew` opens `NewBuildingDialog` (`Editor\Ui\NewBuildingDialog.cs`,
  named `NewBuildingDialog`): `NewName` (TextBox; a folder name matching `^[A-Za-z0-9_\-]+$`),
  `NewType` (ComboBox of `Schema.Types` tokens, default `$TYPE_LIVING` when present, else the
  first), `NewLocation` (RadioButtons `NewLocationEditor` "Editor folder (media_soviet /
  buildingeditor / userbuildings)" and `NewLocationWip` "Workshop WIP item:" with `NewWipItem`, a
  ComboBox of the WIP item folders shown as "<$ITEM_NAME> (<folder>)", enabled with the radio),
  `NewModelPath` (read-only TextBox) with `NewBrowse` (the OBJ / glTF / GLB picker, `PickModelFile`
  hook honoured), `NewCreate` (enabled when the name is valid, the model is chosen and the target
  folder does not exist; a `NewError` TextBlock says why otherwise) and `NewCancel`. The pure
  part is `EditorWindow.CreateNewBuildingAsync(NewBuildingRequest request)` (public;
  `NewBuildingRequest(string Name, string TypeToken, string? WipItemFolder, string ModelPath)`):
  it refuses an existing folder, creates the folder, copies the model file (and, for an OBJ, its
  sibling `.mtl` and the textures the converter would look for, so the conversion finds them),
  writes the template building.ini (UTF-8, CRLF), appends `$OBJECT_BUILDING <name>` to the WIP
  item's workshopconfig.ini after its last `$OBJECT_BUILDING` line (before `$END` when there is
  none) keeping the file's other bytes (`WorkshopConfigParser.AddObject(path, name)`, new, with
  the `BuildingText` round trip), and opens the folder through `OpenLocationAsync` with a
  `BuildingLocation` built like `BuildingSources.FolderLocation` (Editor or Wip source), so the
  model converts on open. Failures show in the dialog's `NewError` and leave no half-made folder
  (create into `<name>.tmp-<guid>` and rename at the end, or delete what was created).
- UI-R11-C: Open by source. `OpenBuildingDialog` gains an `initialSource` constructor parameter
  (default `Editor`) and applies it before the first load; `MenuOpenSaved` opens it on Editor
  (the WIP source stays one click away), `MenuOpenNative` on Native, `MenuOpenWorkshop` on
  Workshop; a chosen location goes through `OpenLocationAsync` as today.
- UI-R11-D: Save as. `MenuSaveAs` opens `SaveAsDialog` (`Editor\Ui\SaveAsDialog.cs`, named
  `SaveAsDialog`): `SaveAsName`, `SaveAsLocationEditor` / `SaveAsLocationWip` + `SaveAsWipItem`
  (as in B), `SaveAsOk`, `SaveAsCancel`, `SaveAsError`. The pure part is
  `EditorWindow.SaveBuildingAsAsync(SaveAsRequest request)` (public; `SaveAsRequest(string Name,
  string? WipItemFolder)`): refuses an existing folder; copies every file of the current building
  folder (not subfolders) into the new folder; then writes the current session's building text
  (`session.Document.Text.Encode()`) over the copy's building.ini and, when the building has a
  render config file, the current render text over the copy's renderconfig.ini, so unsaved
  edits travel with the copy and the original stays as it was on disk; appends `$OBJECT_BUILDING`
  for a WIP target as in B; then switches the window to the copy without the discard prompt
  (`OpenLocationAsync(location, discardCurrent: true)`: a new optional parameter that skips the
  prompt); the old session is dropped. Native buildings can be saved as (that is how a user
  starts from a game building): the copy comes from the native model and material paths
  (`LoadedBuilding.ModelPath`, `MaterialPath`, the resolved texture paths) plus the synthesised
  render config lines written as the copy's renderconfig.ini, with the building.ini text from the
  session; a native building whose model is under `media_soviet\buildings` keeps working in the
  copy because MODEL / MATERIAL lines are copied as they were (paths relative to media_soviet).
- UI-R11-E: Upload. `MenuUpload` opens `UploadInfoDialog` (named `UploadInfo`): for a WIP
  building, "Uploading goes through the game: start Workers & Resources, open Workshop → Upload
  and choose the item <folder name> (<$ITEM_NAME>). The editor keeps the item's workshopconfig.ini
  as it is." with the item path in a read-only TextBox `UploadPath`; for an editor-folder or
  native building, "Save the building as… into a Workshop WIP item first; the game uploads
  from media_soviet/workshop_wip."; for a subscribed workshop building, "This building comes
  from a subscribed workshop item; save it as… into a WIP item of your own first." One
  `UploadClose` button.
- UI-R11-F: Quit. `MenuQuit` calls `Close()`; the existing `OnClosing` prompt applies. `Reload`
  and `Fit view` keep their current behaviour; the mode radios mirror `SetEditorMode` both ways
  (`StatusMode` unchanged).
- UI-R11-G: tests. `ui.menu` is rewritten: `window.ShowMenu()` opens `MenuWindow`; the thirteen
  named controls exist in the order of A; `MenuSave` is disabled on a clean session and enabled
  after an edit; `MenuWorld` is checked at start, clicking `MenuNative` checks it, writes Native
  to `StatusMode` and disables `ModeRouting` (the assertions the old `ui.menu` made on the
  flyout items move here); Escape closes the window. New `ui.menu.new`: with `PickModelFile`
  returning the OBJ fixture the `ui.import.obj` check uses, `CreateNewBuildingAsync(new("menu_test",
  "$TYPE_LIVING", null, obj))` creates `<temp media>\buildingeditor\userbuildings\menu_test` with
  building.ini (the type line first, `$NAME menu_test`, every required token of the type present,
  the file ends with `end`), the converted NMF and a renderconfig.ini naming it, the window's
  title names menu_test, and a second call with the same name is refused with an error and
  changes nothing; a WIP variant into the temp copy of item 9000000042 appends
  `$OBJECT_BUILDING menu_test_wip` after the existing `$OBJECT_BUILDING` lines and leaves the
  other bytes of workshopconfig.ini identical. New `ui.menu.saveas`: open the fixture, edit the
  name (dirty), `SaveBuildingAsAsync(new("copy_test", null))`: the copy folder has every file of
  the fixture, its building.ini carries the edited name, the original building.ini is byte-
  identical to before, the window edits copy_test (title, `Session.Building.Folder`) and is
  clean; an existing target name is refused. New `ui.menu.upload`: for the fixture (a WIP
  building) the dialog's `UploadPath` shows the item folder; after opening a temp editor-folder
  building the text says "Save the building as…". `TotalChecks` grows by three.
- UI-R11-H: `dotnet build` 0 errors and no new warnings, `--self-test` 68/68 (a new self-test
  `workshop.addobject` for `WorkshopConfigParser.AddObject`: after the last object, before `$END`
  when none, CRLF and LF inputs byte-identical elsewhere: 69/69), `--ui-smoke-test` all checks;
  README's Menu section rewritten (the window, the eight actions, where new buildings go, how
  upload works); the report.

## Contracts
- `EditorWindow.ShowMenu()`, `CreateNewBuildingAsync(NewBuildingRequest)`,
  `SaveBuildingAsAsync(SaveAsRequest)`, `OpenLocationAsync(BuildingLocation, bool discardCurrent = false)`,
  `PickModelFile`, `ConfirmDiscard` (kept); `MainMenu` is removed (`ui.menu` is the only user).
- `OpenBuildingDialog(EditorEnvironment environment, BuildingSource initialSource = BuildingSource.Editor)`
  and the same on the `(string gameRoot, string? workshopCachePath)` constructor.
- `WorkshopConfigParser.AddObject(string path, string name)`; `NewBuildingRequest`,
  `SaveAsRequest` records in `Editor\Ui\`.
- Names kept: everything from UI-R9 and UI-R10 except `MainMenu`'s items (`MenuOpen`,
  `MenuReload`, `MenuFit`, `MenuWorld`, `MenuNative` reappear as the controls of A). New names
  as in A to E.
- Files written by the editor: building.ini and renderconfig.ini as today (UTF-8, CRLF for new
  files), workshopconfig.ini only through `AddObject`, never anything under `buildings_types`
  or the subscribed workshop content.

## Context to read
- `Editor\Ui\EditorWindow.cs`: the constructor (the menu items ~lines 88-106, `MenuButton`
  ~137), `OpenBuilding`, `OpenLocationAsync`, `BeginLoad`, `LoadSceneAsync`, `ConvertOnOpenObj`,
  `SaveBuilding`, `ImportModel` / `PickModelPathAsync` / `PickModelFile`, `OnClosing`,
  `ConfirmDiscardAsync`, `ShowDiscardDialogAsync`, `BaseTitle`, `SourceLabel`.
- `Editor\Ui\OpenBuildingDialog.cs` (constructors, `_source`, `SelectSource`, `ShowAsync`).
- `Editor\Sources\BuildingSources.cs` (`ListEditor`, `ListWip`, `FolderLocation`, `ReadWorkshopConfig`),
  `Editor\Sources\WorkshopConfig*.cs` (`WorkshopConfigParser.Read`, `WorkshopConfig`),
  `Editor\Sources\BuildingStore.cs` (`LoadCore`, `TargetOf`, `Save`, `SaveRenderConfig`),
  `Editor\Sources\PathGuard.cs`, `AtomicFile`.
- `Editor\Formats\Convert\ModelConverter.cs` (`IsConvertible`, `SingleConvertibleModel`,
  `Convert`, `RenderConfigTemplate`, how OBJ textures are found).
- `Editor\Document\BuildingSchema.cs` (`Types`, `Requirements`, `IsTypeToken`),
  `DirectiveValues.Default`, `BuildingDocument.InsertionIndex`, `BuildingText`.
- The fixture `Editor\Tests\fixtures\` (the building.ini the smoke test copies, its CRLF and
  `end` line) and `media_soviet\workshop_wip\9000000042\workshopconfig.ini` as copied by the
  smoke test's fixture setup (extend `CopyFixture` to copy the item's workshopconfig.ini into
  the temp item folder for the WIP variants).
- `Editor\Ui\EditorControls.cs`, `Editor\Ui\MenuWindow`-style dialogs already in the tree
  (`ShowDiscardDialogAsync`, `ConfirmReplaceAsync`) for the dialog conventions.
- `Editor\Tests\UiSmokeTests.cs` (`CheckMenu`, `CheckImportObj`, `CheckOpenDirty`, the temp
  game root setup in `Run`, `CopyFixture`), `Editor\Tests\BuildingEditorTests.cs`,
  `Editor\Tests\SourcesTests.cs` (the workshop config tests).
- `README.md`: the Menu paragraph, the Open dialog section, the saving paragraph.

## Files and ownership
May change: `Editor\Ui\EditorWindow.cs`, `Editor\Ui\OpenBuildingDialog.cs`,
`Editor\Sources\WorkshopConfig*.cs`, `Editor\Sources\BuildingSources.cs` (only to expose the
editor root / WIP root helpers the dialogs need), `Editor\Tests\UiSmokeTests.cs`,
`Editor\Tests\BuildingEditorTests.cs`, `Editor\Tests\SourcesTests.cs`, `README.md`.
May create: `Editor\Ui\MenuWindow.cs`, `Editor\Ui\NewBuildingDialog.cs`, `Editor\Ui\SaveAsDialog.cs`,
`Editor\Ui\UploadInfoDialog.cs`, `Editor\Ui\EditorWindow.Menu.cs` (the actions),
`Editor\Ui\BuildingRequests.cs` (the two records), `docs\agent-work\ui-rounds\UI-R11-report.md`,
`test-work\`.
Must not change: `Editor\Ui\ToolState*.cs`, `Editor\Viewport\*`, `Editor\Formats\*`,
`Editor\Document\*`, `Editor\Objects\*`, `Editor\assets\**`, `App\`, both `.csproj` files and
both `packages.lock.json`, `build.ps1`, `status.md`, `docs\` other than your report.
Never: delete anything, add packages, edit image files, touch files outside the working
directory; never write into the real game's `media_soviet` from a test (the smoke test's temp
game root only).

## Implementation freedom
The dialogs' layout, how the WIP item list is built, and whether the new-building folder is
made in place or renamed from a temp name are yours. Keep every public and named surface listed
above.

## Verification (run by the worker; Fable reruns the main command once)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
- `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` -> "Build succeeded", 0 errors, no new warnings.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` -> "69/69 checks, 0 failed, 0 skipped", exit 0.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` -> "<TotalChecks + 3>/<TotalChecks + 3> checks, 0 failed, 0 skipped", exit 0.
Required test cases: as in G. Every existing check stays green.
Allow rules needed: PowerShell(dotnet:*), PowerShell(Get-ChildItem:*), PowerShell(Get-Content:*),
PowerShell(Select-String:*), PowerShell(Test-Path:*), PowerShell(New-Item:*),
PowerShell(Copy-Item:*), PowerShell(Get-Item:*), PowerShell(Measure-Object:*).

## Budget, checkpoint and stop rules
Turn budget 240. Milestones: (1) `MenuWindow` with the thirteen controls, `ShowMenu`, the
flyout removed, `ui.menu` rewritten and green; (2) `AddObject` + its self-test, the two request
records, `CreateNewBuildingAsync` and `ui.menu.new`; (3) `OpenBuildingDialog` initial source and
the three Open actions; (4) `SaveBuildingAsAsync` and `ui.menu.saveas`; (5) the upload dialog
and `ui.menu.upload`, Quit; (6) README and the report. Never write more than about 250 lines of
code in one response: write a file in parts (Write, then Edit appends of at most ~200 lines).
Take milestone 1 as a small concrete first step. If a check outside your scope fails for a
reason you cannot fix within the "may change" list, stop and report it with the failing
assertion text. Continue the in-scope test, code and fix loop autonomously. Report missing
contracts, unsafe conflicts, unavailable environment or repeated failures instead of inventing
requirements. No nested agents, no permission changes, no commits, merges or deploys.

## Required return
The report from the role prompt: STATUS, task and workspace, changed paths and behaviour, each
verification command with exit status and result, outstanding risks and decisions for Fable,
resume checkpoint if unfinished. Write it to the report path and repeat it in your reply. Only
Fable accepts.
