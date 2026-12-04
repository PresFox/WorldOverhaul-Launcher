# UI-R17 report: remove the palette strip above the 3D view

STATUS: DONE — the palette strip and the code only it used are gone, tests and README follow,
build 0 errors / 0 warnings, `--self-test` 63/63, `--ui-smoke-test` 38/38 (TotalChecks still 38).
No replacement UI was added: the placement tools keep their `ToolState` API and have no on-screen
entry point.

## Changed paths and behaviour

- `Editor\Ui\EditorWindow.Palettes.cs` — removed `BuildPaletteStrip`, `ShowPaletteRow`,
  `PopulateMarkerPalette`, `RefreshArmedHighlight`, `PaletteButton`, `IconImage`, the fields
  `_paletteConnections` / `_paletteAssemblies` / `_paletteMarkers` / `_paletteRow`, the three button
  dictionaries and `_lastTool` / `_lastArmedKey`. `OnToolChanged` is now one line, `RebuildRoadsPanel()`
  (its old null guard on `_toolState` went with the highlight; `ToolState.Changed` only fires from a
  live tool state and `RebuildRoadsPanel` already handles a null tool). The file keeps its name and
  everything else it held — `SnapSteps` / `SnapLabels` / `DefaultSnapIndex`, `_snapEnabled` /
  `_snapBox` / `_undergroundToggle`, `BuildViewTopRow`, `SnapStepSetting`, `ApplySnap`,
  `SetUndergroundView` — unchanged. Usings `Avalonia.Media`, `Avalonia.Media.Imaging`,
  `Avalonia.Platform`, `WorldOverhaul.BuildingEditor.Document` and `WorldOverhaul.BuildingEditor.Objects`
  became unused and were dropped; `Avalonia`, `Avalonia.Controls`, `Avalonia.Controls.Primitives` and
  `Avalonia.Layout` stay (Thickness, the card's controls, the alignments). A new class-level summary
  on the partial describes what is left and records that the strip was removed on 2026-09-24 and that
  the placement tools are armed through `ToolState.ArmConnection` / `ArmAssembly` / `ArmMarker`.
- `Editor\Ui\EditorWindow.cs` — the `viewportColumn` Grid ("Auto,*" with the strip in row 0) is gone;
  `Host` is added straight into `body` column 0, so the 3D view runs from the tool bar to the status
  bar and takes the height the strip used to take in Connections and Assembly mode. The two calls
  `PopulateMarkerPalette(_session)` (load path) and `ShowPaletteRow(mode)` (`SetMode`) were removed,
  and `SetMode`'s doc comment no longer promises a palette row. Nothing else in the file changed.
- `Editor\Tests\UiSmokeTests.cs` — `TotalChecks` stays 38, no check added or removed.
  - `ui.layout`: the palette block (the Building-mode `PaletteRow` visibility check, the Connections
    and Assembly mode switches with their `CheckNamedBounds` / `CheckNoClippedTextOrButton` calls) is
    replaced by the single `SetMode(Building)` + `ForceLayout` the dock and card geometry below needs;
    every other bounds/clipping check in it is untouched. `CheckNoClippedTextOrButton` still has four
    callers (ToolBar, ViewStrip, ViewTopRow, ModeDock), so it stays.
  - `ui.modes`: `AssertMode` lost its `string[] visiblePalettes` parameter and the `PaletteRow` /
    per-palette visibility assertions; all nine modes still assert their side panel, the panel fitting
    `PanelHost` and the single checked toggle. The default-mode block no longer asserts the hidden
    palette row. One new assertion after the Connections case: no visual descendant of the window is
    named `PaletteRow` (`Find<T>` uses `.Single`, so it cannot express "absent" — the check uses
    `window.GetVisualDescendants().Any(c => c.Name == "PaletteRow")`, the same traversal
    `CheckNamedBounds` uses).
  - `ui.spatial.fixture`: the trailing palette census (button counts against `ConnectionModel.Palette`
    and `AssemblyModel`, the two `ButtonHasIcon` loops and the two mode switches) is gone; the fixture's
    marker/connection/assembly and overlay assertions are unchanged. `ButtonHasIcon` had no caller left
    and was removed. Placement still arms through `tool.ArmMarker` / `ArmConnection` / `ArmAssembly`,
    which the `ui.spatial.place` / `.connection` / `.assembly` checks already do, so those three still
    exercise the tool API with no UI in front of it.
- `README.md` — the "A palette strip sits between the tool bar and the viewport…" sentence is replaced
  by "Nothing sits between the tool bar and the viewport: the 3D view owns the whole column, in every
  mode", and the "Each palette is a wrapping row of icon buttons…" sentence by one sentence saying the
  placement tools (connections, bays and strips, markers) have no on-screen entry point at the moment,
  that they are armed through `ToolState` (`ArmConnection` / `ArmAssembly` / `ArmMarker`, the UI smoke
  tests show how) and that the Snap / Underground / Wireframe card stays where it is over the view's
  top edge. The floating cards, the mode dock and the placement rules around it are unchanged.

Nothing else was touched: `ToolState`, `ConnectionModel`, `AssemblyModel`, the Roads panel, the mode
dock, the floating cards, the side panel, the connection and assembly icon assets and their csproj
entries all stay as they were.

## Verification (once, at the end, from `…\src\BuildingEditor`)

1. `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` — exit 0.
   "Build succeeded. 0 Warning(s) 0 Error(s)" (no new unused-field or unused-using warning).
2. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test`
   — exit 0. "63/63 checks, 0 failed, 0 skipped" (the `plaza.obj: FAIL` line sits inside the passing
   `convert.official-tolerance` check: "known stale sample: plaza.obj sits 0.5 m below plaza.nmf").
3. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
   — exit 0. "38/38 checks, 0 failed, 0 skipped"; every `PASS ui.*` line, none failed. No suite had to
   be rerun.

## What `test-work\ui-smoke\building-editor.png` shows

Building mode at 1500x950 (written 11:50:42 by run 3). Between the charcoal tool bar (logo, "Building
Editor", Undo / Redo, Save) and the 3D view there is nothing at all: the cream view area starts on the
tool bar's bottom edge and runs down to the status bar. The only things over the view are the floating
cards that were never in scope — the Cut slider with Grid / Labels / Effects at the left, the Snap /
Underground / Wireframe card at the top right (inside the view, about 20 px below its top edge) and
the Menu + nine mode buttons at the bottom centre. The side panel (Outline, Inspector, Problems) is
unchanged on the right. Because Building mode already hid the strip, this screenshot differs from the
UI-R16 baseline only in that the view starts a few pixels higher (the "Auto" row the empty StackPanel
still reserved margin for is gone); the visible difference for the user is in Connections and Assembly
mode, which no longer draw their palettes at all.

## Risks for Fable

- The placement tools (connections, bays and strips, markers) now have no UI entry point at all —
  only the smoke tests reach them. Connections and Assembly mode still differ from Building mode
  only by the Outline scroll target and the mode toggle, so those two modes currently look inert to
  the user. That is the user's instruction for this round; the entry point they design later will need
  new code (`PopulateMarkerPalette`'s filtering logic — recognized spatial tokens minus the bay tokens
  and the `connection` style, sorted by style then label — and the armed-highlight colour rules live
  only in this report and in git-less history now, so `docs\agent-work\ui-rounds\UI-R6-report.md` and
  `P3-T2` remain the written record).
- The icon assets under `Editor\assets\icons\connections\` and `assembly\` (and their csproj entries)
  are kept per the brief but are no longer loaded by any code, so a broken or missing icon would now
  go unnoticed; `ui.spatial.fixture` used to be the only check that proved they decode headless.
  `ConnectionModel.IconOf` / `DisplayName` and `AssemblyModel.BayMarkers` / `Types` are likewise no
  longer read by the window (the models are still used by the document/overlay code).
- `Editor\Ui\WorkspaceMode.cs`'s class comment still says the mode buttons select "which palette (if
  any) shows above the" view. The file is outside this round's ownership list, so the stale sentence
  was left alone — worth a one-line fix in the next round that may touch it.
- `docs\agent-work\ui-rounds\PARKED-effects-content.md` plans an Effects palette as a fourth WrapPanel
  in `PaletteRow`; that parked design no longer has a host and would have to be re-planned against
  whatever entry point the user picks.
- `OnToolChanged` no longer early-returns when `_toolState` is null. It is only subscribed to
  `ToolState.Changed`, so the sender is alive whenever it fires, and `RebuildRoadsPanel` handles a null
  tool itself — but a future direct call from elsewhere should keep that in mind.
