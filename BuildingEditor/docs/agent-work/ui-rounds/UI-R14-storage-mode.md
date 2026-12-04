# UI-R14: a Storage mode button in the bottom dock

## Assignment
Executor: Claude subagent (Sonnet), 2026-09-24 (the user's request came in at the start of the day).
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
(edits are accepted only here; no other worker is editing).
Baseline: no Git. The tree is as UI-R13 left it (published 2026-09-23 22:35: Debug build 0
warnings, `--self-test` 63/63, `--ui-smoke-test` 38/38). The dock (`EditorWindow.BuildModeDock`)
holds the Menu button and eight mode toggles (Mesh, Building, Connections, Assembly,
Construction, Effects, Edit ini, Routing), uniform 68 x 56 boxes (`ModeButtonWidth` /
`ModeButtonSize`) with 4 px gaps, built by `ImageButtons.Toggle(name, asset, tooltip, height,
onClick, width)`. `SetMode` (EditorWindow.cs ~600-620) cancels the tool, checks the toggle, shows
the mode's side panel (`ShowModePanel`), the palette row (`ShowPaletteRow`) and scrolls the
Outline to the mode's schema category (`ScrollOutlineToCategory("construction")` for
Construction, `"visualization"` for Effects, top for Building).
Report path: docs\agent-work\ui-rounds\UI-R14-report.md

## The user's request (2026-09-24)
"Add a "Storage" button the the bottom bar, same theme" — a ninth mode button in the dock, in
the same painted style as the others. Fable makes the icon `Editor\assets\icons\topbar\storage.png`
through the OpenArt pipeline in parallel and drops it into the tree; it may not exist while you
work. `ImageButtons.BuildContent` tolerates a missing asset (the button is then a transparent
box), so do NOT create a placeholder PNG and do not touch the assets folder or the csproj.

## Done when
- UI-R14-A `WorkspaceMode` gains `Storage` (append it to the enum; the dock order is the
  insertion order in `BuildModeDock`, not the enum order).
- UI-R14-B The dock gets a ninth toggle `ModeStorage` (`"topbar/storage.png"`, tooltip
  "Storage mode") between Construction and Effects, so the order is Menu, Mesh, Building,
  Connections, Assembly, Construction, Storage, Effects, Edit ini, Routing (Routing stays last).
  Ten buttons no longer fit at 68 x 56 in the 1100 px minimum window, so ALL dock buttons become
  60 x 50 (`ModeButtonWidth` 60, `ModeButtonSize` 50; same 4 px gaps, card padding 6): the dock
  is 10 x 60 + 9 x 4 + 12 = 648 px and keeps at least 8 px inside the viewport host at 1100x700
  (`ui.layout` asserts it). Undo / Redo are untouched.
- UI-R14-C `SetMode(WorkspaceMode.Storage)` behaves exactly like Construction: the tool is
  cancelled, the Building panel (Outline over the Inspector) is shown, the palette row hidden,
  and the Outline scrolled so the "Storage" category header (schema category id `storage`,
  label "Storage" in `assets\building_editor\building_ini_tokens.json`) is the first visible
  row. Building stays the default mode. Every switch over `WorkspaceMode` in the Ui folder
  (`SetMode`, `ShowModePanel`, `ShowPaletteRow`, any others — grep for `WorkspaceMode.`) handles
  Storage; nothing else changes behaviour.
- UI-R14-D Tests (`Editor\Tests\UiSmokeTests.cs`): `ui.modes` covers the nine modes with Storage
  after Construction (dock order, the Building panel visible, palette row hidden, the Storage
  category header as the first visible Outline row, one toggle checked); `ui.layout`'s
  uniform-dock check (`CheckDockButtonsUniform`) lists the ten names in the new order and its
  dock assertions pass at both sizes; `TotalChecks` stays 38. README: the dock sentence lists
  the nine modes with Storage and says the ten buttons are uniform 60 x 50 boxes with 4 px gaps.
- UI-R14-E Verification ONCE at the end: `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug`
  (0 errors, no new warnings); `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test`
  (63/63; one `plaza.obj: FAIL` line inside a passing check is a known stale sample);
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
  (38/38). Fix what fails, rerun only the failing suite, then write the report.

## Files and ownership
May change: `Editor\Ui\WorkspaceMode.cs`, `Editor\Ui\EditorWindow.cs`, `Editor\Ui\EditorWindow.Panels.cs`,
`Editor\Ui\EditorWindow.Palettes.cs`, `Editor\Ui\EditorWindow.Outline.cs` (only if the category
scroll needs it), `Editor\Tests\UiSmokeTests.cs`, `README.md`; may create the report. Nothing
else: not the assets, the csproj, `EditorTheme.cs`, `ImageButtons.cs`, `OverlayTheme.cs`,
`src\GuiInjector`, the game, the launcher, `build.ps1` or the editor exe interactively. No new
packages. Every existing control name stays.

## Required return
The report at the report path and as the final answer: STATUS, changed paths with behaviour,
the three verification commands with exit status and result, risks for Fable.
