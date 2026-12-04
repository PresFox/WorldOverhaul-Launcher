# UI-R9c: every dock button the same size with the same gaps

## Assignment
Executor: Claude subagent (Sonnet), 2026-09-23 18:58.
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
(edits are accepted only here).
Baseline: no Git. The tree is as UI-R9b left it (published 18:50): the Menu button and the
eight mode toggles float in the `ModeDock` card at the bottom centre of the 3D view
(`EditorWindow.BuildModeDock`, EditorWindow.cs ~486-535), built by `ImageButtons.Button` /
`ImageButtons.Toggle` (Editor\Ui\ImageButtons.cs) at `ModeButtonSize` = 56 px tall with the
width taken from each PNG's aspect ratio. Debug build 0 warnings, `--self-test` 63/63,
`--ui-smoke-test` 37/37.
Report path: docs\agent-work\ui-rounds\UI-R9c-report.md

## The user's request (2026-09-23 18:56, with a crop of the dock)
"please make all buttons have the same amount of padding". The button faces (beige rounded
rectangle, border, glyph and caption) are painted inside the PNGs, whose aspect ratios differ
(menu 1.265, mesh / building / routing 1.144, connections / assembly 1.15, construction 1.272,
effects 1.297, editini 1.178), so at 56 px tall the buttons are 64 to 73 px wide and the Menu
button has an extra 8 px gap: the row looks uneven.

## Done when
- UI-R9c-A: `ImageButtons.Button` and `ImageButtons.Toggle` gain an optional trailing parameter
  `double? width = null`. With a width, the image is exactly `width` x `height` and uses
  `Stretch.Fill` (the face is the image, so a uniform box needs the image to fill it; the
  aspect ratios differ by at most 13 %, at most a 7 % stretch either way, invisible at this
  size). Without a width, today's behaviour (height plus the aspect-derived width,
  `Stretch.Uniform`) stays for Undo / Redo. The overlay border keeps covering the whole face.
- UI-R9c-B: `BuildModeDock` builds all nine buttons (Menu first, then the eight toggles in the
  existing order and names) at 68 x 56 with one uniform 4 px gap between every pair: keep the
  `ModeBar` StackPanel (Spacing 4) for the eight toggles but drop its extra left margin, so the
  Menu-to-Mesh gap is the row's 4 px too; the card's padding 6 and its placement (bottom centre,
  12 px above the host's bottom) stay. The dock is then 9 x 68 + 8 x 4 + 12 = 656 px wide,
  which still fits the 1100 px minimum window (>= 8 px inside the host on each side).
- UI-R9c-C: tests in `Editor\Tests\UiSmokeTests.cs`, `ui.layout`, at both sizes: the nine dock
  buttons (`MenuButton`, `ModeMesh`, `ModeBuilding`, `ModeConnections`, `ModeAssembly`,
  `ModeConstruction`, `ModeEffects`, `ModeEditIni`, `ModeRouting`) have equal widths and equal
  heights (within 0.5 px) and the eight gaps between consecutive buttons (translated to the
  window) are equal (within 0.5 px); the existing dock assertions keep passing. `TotalChecks`
  stays 37.
- UI-R9c-D: README: the dock sentence says the nine buttons are uniform 68 x 56 boxes with 4 px
  gaps.
- UI-R9c-E: verification, run ONCE at the end: `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug`
  (0 errors, no new warnings); `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test`
  (63/63); `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
  (37/37). Fix what fails, rerun only the failing suite, then write the report.

## Files and ownership
May change: `Editor\Ui\ImageButtons.cs`, `Editor\Ui\EditorWindow.cs` (only `BuildModeDock` and
`ModeButtonSize` / a new width constant), `Editor\Tests\UiSmokeTests.cs`, `README.md`. May
create the report. Nothing else changes; never delete anything, add packages, edit image files,
touch files outside the working directory, run the game, the launcher, `build.ps1` or the editor
exe interactively (Fable publishes and takes the captures).

## Required return
The report at the report path and as the final answer: STATUS, changed paths with behaviour,
the three verification commands with exit status and result, risks for Fable.
