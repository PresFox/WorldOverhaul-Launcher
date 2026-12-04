# UI-R9c report: every dock button the same size with the same gaps

## STATUS
Done. All three verification commands passed on the first run; nothing needed a fix or a rerun.

## Changed paths and behaviour

- `Editor\Ui\ImageButtons.cs` — `Button` and `Toggle` each gained an optional trailing parameter
  `double? width = null`, threaded through to a matching new parameter on `BuildContent`. With a
  width given, the image is created at exactly `width` x `height` with `Stretch.Fill` (the button
  face is painted inside the PNG, so a uniform box needs the image itself to fill it). Without a
  width — every call site that doesn't pass one — behaviour is byte-for-byte what it was: the width
  comes from the loaded bitmap's own aspect ratio and `Stretch.Uniform` is used. `Undo` and `Redo`
  (EditorWindow.cs, unchanged call sites) still call `Button` with 5 arguments, so they keep their
  old look untouched. The state-overlay `Border` was never given an explicit alignment, so it
  already stretches to fill the `Grid` cell — it keeps covering the whole face in both paths with no
  extra code.

- `Editor\Ui\EditorWindow.cs` — added `const double ModeButtonWidth = 68;` next to
  `ModeButtonSize` (56). `BuildModeDock` now passes `ModeButtonWidth` as the trailing width argument
  to all nine `ImageButtons.Button` / `Toggle` calls (`MenuButton` plus the eight mode toggles in
  their existing order and names), so all nine render as uniform 68 x 56 boxes. The `ModeBar`
  `StackPanel`'s extra `Margin = new Thickness(8, 0, 0, 0)` was removed, so the Menu-to-Mesh gap is
  now just the outer row's 4 px `Spacing`, the same as every other gap (previously 12 px: 4 px
  spacing + 8 px margin). The `ModeBar`'s own `Spacing = 4` (between the eight toggles), the card's
  `Padding` of 6 and its placement (bottom centre, `Margin = new Thickness(0, 0, 0, 12)`) are
  untouched. Only `BuildModeDock` and the two size constants were touched, per ownership. The dock is
  now 9 x 68 + 8 x 4 + 12 = 656 px wide, which still fits inside the 1100 px minimum window (the
  existing `ui.layout` "8 px clearance to each side" assertion still passes at 1100x700).

- `Editor\Tests\UiSmokeTests.cs` — added a new helper `CheckDockButtonsUniform(Window window,
  Border dock, double atWidth, double atHeight)`, called once from inside `CheckLayout`'s `AtSize`
  local function (so it runs at both `AtSize(1500, 950)` and `AtSize(1100, 700)`), right after the
  existing `ModeDock` position/overlap assertions. It walks the nine buttons
  (`MenuButton`, `ModeMesh`, `ModeBuilding`, `ModeConnections`, `ModeAssembly`, `ModeConstruction`,
  `ModeEffects`, `ModeEditIni`, `ModeRouting`) in that fixed order, translates each one's bounds into
  the window, and asserts: all nine widths equal the first (within 0.5 px), all nine heights equal
  the first (within 0.5 px), and all eight gaps between consecutive buttons equal the first gap
  (within 0.5 px). This is new assertions inside the existing `ui.layout` check, not a new named
  `Report(...)` call, so `TotalChecks` stays 37 and every existing dock assertion (position, centring,
  12 px bottom offset, no overlap with the other two cards, no clipping) keeps passing unchanged.

- `README.md` — the dock sentence in the tool-bar paragraph now reads: "...the eight image mode
  buttons (...) that switch the workspace are not in the bar — all nine are uniform 68 x 56 px boxes
  with a 4 px gap between every pair, floating on a card over the **bottom centre of the 3D view**,
  12 px above its bottom edge...".

- `docs\agent-work\ui-rounds\UI-R9c-report.md` — created (this report).

Nothing else was touched: no image files, no packages, no files outside the working directory, no
interactive run of the game, the launcher, `build.ps1` or the editor exe.

## Verification (run once, from the working directory, PowerShell 7)

1. `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug`
   Exit 0. Result: "Build succeeded. 0 Warning(s) 0 Error(s)." — no new warnings.

2. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test`
   Exit 0. Result: `63/63 checks, 0 failed, 0 skipped` (unrelated to this round's UI change; included
   as required).

3. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
   Exit 0. Result: `37/37 checks, 0 failed, 0 skipped`, including `PASS ui.layout` (the check that now
   carries the new uniform-size/uniform-gap assertions for the nine dock buttons at both window
   sizes) and `PASS ui.modes` (which separately asserts the dock's left-to-right button order,
   unaffected by this change).

All three passed on the first attempt; no fixes or reruns were needed.

## Risks for Fable

- Every PNG now stretches non-uniformly to fill the 68 x 56 box (aspect ratios 1.144–1.297 forced
  into a 68:56 ≈ 1.214 box, i.e. at most ~7 % stretch on one axis). The brief expected this to be
  invisible at this size, but it's worth a glance at the next screenshot/capture since I did not run
  the editor interactively (outside my ownership) to eyeball it myself — the `ui.screenshot` smoke
  check only asserts colour variety, not per-pixel appearance.
- The dock grew from ~581 px wide (9 buttons at their old aspect-derived widths + the old mixed
  4/12 px gaps) to a fixed 656 px. This is called out in the brief as still fitting the 1100 px
  minimum window, and the existing `ui.layout` clearance assertion (>= 8 px each side) confirms it
  at both 1500x950 and 1100x700 — but there is no lower window-width bound tested below 1100, so a
  future narrower minimum would need this number revisited.
- The new `CheckDockButtonsUniform` check re-finds all nine buttons by name inside `dock` via
  `Find<Control>`; if a future round renames or restructures the dock's visual tree (e.g. wrapping a
  button in an extra container) this check will throw `InvalidOperationException` (from LINQ
  `Single`) rather than a clear layout-mismatch message — a reasonably obvious failure, not a silent
  one.
