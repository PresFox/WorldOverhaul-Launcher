# UI-R17: remove the palette strip above the 3D view

## Assignment
Executor: Claude subagent (Opus), 2026-09-24.
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
(edits are accepted only here; no other worker is editing).
Baseline: no Git. The tree is as UI-R16 left it (published 2026-09-24 ~11:45: Debug build 0
warnings, `--self-test` 63/63, `--ui-smoke-test` 38/38).
Report path: docs\agent-work\ui-rounds\UI-R17-report.md

## The user's request (2026-09-24 ~11:40, two screenshots with the strip crossed out)
"remove those top submenu's" — the screenshots show Assembly mode (the Vehicle station /
Vehicle parking / … squares and strips row over the four rows of marker buttons) and
Connections mode (the row of 24 connection icons), both drawn above the 3D view and both
crossed out in orange. The mode dock at the bottom of the view, the floating Cut / Grid /
Labels / Effects card, the Snap / Underground / Wireframe card and the side panel are NOT
crossed out and stay exactly as they are.

Build exactly this removal. The user designs the editor one step at a time and rejects
anything added beyond their words: do not invent a replacement (no palette in the side panel,
no flyout, no menu). The placement tools simply have no UI entry point after this round;
`ToolState` and its `Arm*` API stay for the tests and for the entry point the user designs
later.

## Today
`Editor\Ui\EditorWindow.Palettes.cs` builds the strip: `BuildPaletteStrip()` (the WrapPanels
`PaletteConnections`, `PaletteAssemblies`, `PaletteMarkers` in the StackPanel `PaletteRow`),
`ShowPaletteRow(mode)` (Connections shows the connection palette, Assembly the bays/strips and
marker palettes, other modes hide the row), `PopulateMarkerPalette(session)` (fills the marker
palette per load), `RefreshArmedHighlight` with the three button dictionaries and
`_lastTool` / `_lastArmedKey` (accent highlight of the armed button), `PaletteButton`,
`IconImage`. The same file also holds the Snap / Underground / Wireframe card
(`BuildViewTopRow`, `SnapSteps`, `SnapStepSetting`, `ApplySnap`, `SetUndergroundView`,
`_undergroundToggle`) — that part stays. `Editor\Ui\EditorWindow.cs` places the strip
(~line 193: `viewportColumn` Grid "Auto,*" with `BuildPaletteStrip()` in row 0 and `Host` in
row 1), calls `PopulateMarkerPalette(_session)` (~411) and `ShowPaletteRow(mode)` (~604), and
wires `OnToolChanged` (which calls `RefreshArmedHighlight` and `RebuildRoadsPanel`).

## Design (Fable's decisions)
1. Remove the strip and everything only it used: `BuildPaletteStrip`, `ShowPaletteRow`,
   `PopulateMarkerPalette`, `RefreshArmedHighlight`, `PaletteButton`, `IconImage`, the fields
   `_paletteConnections` / `_paletteAssemblies` / `_paletteMarkers` / `_paletteRow`, the three
   button dictionaries, `_lastTool` / `_lastArmedKey`. `OnToolChanged` keeps only
   `RebuildRoadsPanel()`. In `EditorWindow.cs` the viewport column is just `Host` (drop the
   "Auto,*" grid or leave a one-row grid — whichever is the smaller diff) and the two calls go.
   The usings that become unused in `EditorWindow.Palettes.cs` go too (`Avalonia.Media.Imaging`,
   `Avalonia.Platform`, `WorldOverhaul.BuildingEditor.Document`, `Objects` — check each).
   Keep the file name `EditorWindow.Palettes.cs` (its Snap / Underground / Wireframe card
   stays; no file is renamed or deleted). Update its class-level remarks so they describe what
   is left.
2. Keep untouched: `ToolState` and all `ArmConnection` / `ArmAssembly` / `ArmMarker` /
   road-tool APIs, `ConnectionModel.Palette` / `IconOf` / `DisplayName`, `AssemblyModel`, the
   icon assets under `Editor\assets\icons\connections\` and `assembly\` and their csproj
   entries (they may come back), the Roads panel, the mode dock, the floating cards, the side
   panel, `SetMode` apart from the removed call.
3. Tests in `Editor\Tests\UiSmokeTests.cs`; `TotalChecks` stays 38 (extend / shrink existing
   checks, add or remove none):
   - `ui.layout` (~lines 445-465): drop the "palette row hidden in Building mode" check, the
     palette `CheckNamedBounds` and `CheckNoClippedTextOrButton` calls; keep every other
     bounds check in it. If `CheckNoClippedTextOrButton` has no caller left, remove it.
   - `ui.modes` (~lines 668-715): `AssertMode` loses its palette parameter and the
     `PaletteRow` / palette-visibility assertions; every mode still asserts its side panel.
     The mode also asserts that no control named `PaletteRow` exists in the window
     (`Find` returning null or a try/catch around it, whichever `Find` supports) — one
     assertion, in the Connections case.
   - `ui.spatial` (~lines 1282-1292): drop the palette button counts and the `ButtonHasIcon`
     loops; remove `ButtonHasIcon` if unused. Placement already arms through
     `tool.ArmMarker(...)` etc., so nothing else changes there.
   - Every other check stays green; the screenshots simply lose the strip.
4. README: the palette strip paragraphs go; one sentence says the placement tools (connections,
   bays and strips, markers) have no on-screen entry point at the moment and are armed through
   `ToolState` (the smoke tests show how), and the Snap / Underground / Wireframe card stays
   where it is.

## Done when
- UI-R17-A the strip and its code are gone as in Design 1 and 2; the 3D view takes the height.
- UI-R17-B tests as in Design 3, README as in Design 4.
- UI-R17-C Verification ONCE at the end, from the working directory: write all code first, then
  `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` (0 errors, no new
  warnings — an unused-field or unused-using warning counts as new);
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test`
  (63/63; one `plaza.obj: FAIL` line inside a passing check is a known stale sample);
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
  (38/38). Fix what fails, rerun only the failing suite, read
  `test-work\ui-smoke\building-editor.png` (Building mode) and confirm nothing sits between
  the tool bar and the 3D view, then write the report.

## Files and ownership
May change: `Editor\Ui\EditorWindow.Palettes.cs`, `Editor\Ui\EditorWindow.cs` (only the
strip placement, the two calls and `OnToolChanged`), `Editor\Tests\UiSmokeTests.cs`,
`README.md`; may create the report. Nothing else: not `ToolState.cs`, `ConnectionModel.cs`,
`AssemblyModel.cs`, `EditorWindow.Roads.cs`, `EditorWindow.Mesh.cs`, `EditorControls.cs`,
`EditorTheme.cs`, `OverlayTheme.cs`, `ImageButtons.cs`, the assets, the csproj,
`src\GuiInjector`, the game, the launcher, `build.ps1`, `tools\`, `media_soviet`,
`WorldOverhaul\assets`, `WorldOverhaul\bin`, `WorldOverhaul\include`, `WorldOverhaul\*.exe`;
do not start the editor exe interactively, the game or the launcher; no Git commands; no new
packages; never delete or rename a file. Every colour through `EditorTheme` /
`EditorControls`; no literal colours.

## Required return
The report at the report path and as the final answer: STATUS, changed paths with behaviour,
the three verification commands with exit status and result, what `building-editor.png`
shows between the tool bar and the view, risks for Fable.
