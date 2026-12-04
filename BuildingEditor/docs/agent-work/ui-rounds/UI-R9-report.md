# UI-R9 report — finish

## STATUS

**ready_for_review**

## Task and workspace

- **Task:** UI-R9 finish — fix the one remaining `ui.edit.add` NullReferenceException, update
  `README.md` to match the eight-mode workspace, run verification once, write this report.
- **Workspace:** `C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor`
  (not a git repository).

## Changed paths and behaviour

### This finish session

- **`Editor\Ui\ToolState.cs`** — the `ui.edit.add` fix.
  - Added `public void CancelTool()`: resets the armed tool to Select, clears `_armedKey` /
    `_armedName` / `_armedSpec` / `_armedSpatial`, clears `_pendingPoints`, resets
    `PlacementElevation`, clears `_drag` and `_pointerWorld`, and calls `LeaveRoadTool()`.
  - `Disarm()` now calls `CancelTool()` then `Select(null)`.
  - The old `Disarm()` ended in `Select(null)`, which cleared `Session.Selected`; `SetMode` called
    it on every workspace switch, so `ui.edit.add`'s `session.Apply(session.Document.Remove(added), …)`
    dereferenced a null `added` (`session.Selected!`) and `IniModel.Remove` hit `directive.Line` on
    null. `SetMode` now calls `CancelTool()` instead, so a mode switch disarms the tool but keeps
    the selected directive.

- **`Editor\Ui\EditorWindow.cs`**
  - `SetMode` calls `_toolState?.CancelTool()` instead of `_toolState?.Disarm()` (the fix above).

- **`Editor\Tests\UiSmokeTests.cs`**
  - Added the regression assertion to `ui.modes`: with `$NAME_STR` selected in Building mode,
    `SetMode(EditIni)` and then `SetMode(Building)` must both keep `Session.Selected` on
    `$NAME_STR`. `TotalChecks` stays **37**.
  - Removed the temporary `Console.WriteLine(ex.StackTrace)` diagnostic from the `Report` catch
    and the temporary `ChainOf` ancestor-chain helper.

- **`README.md`** — rewritten tool bar / Menu / side-panel / modes paragraphs (see below).

### Full UI-R9 round (for the record)

- **`Editor\Ui\EditorWindow.Panels.cs`** (new) — `BuildSidePanel()` replaces the old
  `TabControl` with a mode-driven side panel: a `PanelHost` (star-cell Grid) holding the four mode
  panels, a 4 px `GridSplitter`, and a `ProblemsDock` pinned under every panel;
  `BuildBuildingPanel()` puts the Outline over the Inspector (with the mode card host above);
  `ShowModePanel(mode)` maps Mesh→Meshes panel, EditIni→Text panel, Routing→Roads panel, and the
  other five modes→Building panel; `PanelSplitter()`.

- **`Editor\Ui\MenuWindow.cs`** (new) — the Menu button now opens a fixed 380×560 non-resizable
  window (`MenuWindow`) of three cards: **Building** (`Create new building…` disabled, `Open saved
  building…`, `Open native building…`, `Open workshop building…`), **Save** (`Save building`
  enabled only while dirty+writable, `Save building as…` and `Upload to workshop…` disabled), and
  **Editor** (WorldOverhaul/Native radios, `Reload`, `Fit view`, `Quit`). The three placeholders
  are greyed with a "Not available yet" tooltip; every other button closes the window then runs its
  action; Escape closes it.

- **`Editor\Ui\EditorWindow.cs`** — mode bar reordered to Mesh, Building, Connections, Assembly,
  Construction, Effects, EditIni, Routing; new `ModeEffects` and `ModeEditIni` image buttons; the
  Effects toggle (`EffectsToggle`, on by default, hides particle-style markers and lights) added to
  the view strip beside Grid and Labels; `ShowMenu()` public returning the `MenuWindow`; `body`
  Grid given `RowDefinitions="*"` so the side panel stretches; `System.Globalization` +
  `InvariantCulture` for `OnPicked`; `_sidePanel = BuildSidePanel()`.

- **`Editor\Ui\OpenBuildingDialog.cs`** — both public constructors gained
  `BuildingSource initialSource = BuildingSource.Editor`, stored in `_source` and exposed as
  `CurrentSource`, so `OpenBuilding(...)` opens the requested source.

- **`Editor\Ui\EditorWindow.Problems.cs`** — Problems dock header shows `Problems (n)`.

- **`Editor\Viewport\ViewportOverlay.cs`** — `ShowLabels` made public and the Labels toggle acts
  at once (`Update` hides `_labels`/`_worldLabels` on the early return when `ShowLabels` is false);
  `UpdateWorldLabels` positions labels.

- **`Editor\Tests\UiSmokeTests.cs`** — `ui.modes`/`ui.layout` extended to all eight modes with the
  mode-bar left-edge ordering assertion, the Effects Outline-scroll assertion, and the
  visible-panel-fits assertion; `ui.menu` rewritten to drive the Menu window (12-control vertical
  order, disabled placeholders, Save enablement, mode radios, Escape close); `CheckNamedBounds`
  skips hidden controls (a hidden mode panel keeps its last arranged bounds); `CheckToggles`
  asserts Labels/Effects off/on sync and the Effects B2 `$PARTICLE` marker hide/show;
  `CheckSnapCheckbox` asserts the box-centre alignment; `SelectTab` removed in favour of
  `SetMode(...)` + panel `IsVisible`.

## Verification (run once, in order)

1. `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug`
   — **exit 0** — `Build succeeded. 0 Warning(s) 0 Error(s)`.

2. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test`
   — **exit 0** — `63/63 checks, 0 failed, 0 skipped`.

3. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
   — **exit 0** — `37/37 checks, 0 failed, 0 skipped` (including the previously failing
   `ui.edit.add`, the rewritten `ui.menu`, and the eight-mode `ui.modes` / `ui.layout`).

## Outstanding risks and decisions for Fable

- **None blocking.** The `ui.edit.add` fix is a behaviour-preserving refactor: `Disarm()` keeps its
  exact old behaviour (cancel tool, then clear selection) and only `SetMode` changed to the
  selection-preserving `CancelTool()`. `ui.modes` now guards the regression.
- The `--self-test` run prints one `plaza.obj: FAIL` line inside `convert.official-tolerance`; this
  is the pre-existing *known-stale sample* (`plaza.obj` sits 0.5 m below `plaza.nmf`) and the
  enclosing check still reports `PASS` (`known-stale-sources=1 unexplained=0`), so it is expected,
  not a failure.
- `EditorWindow.Panels.cs` and `MenuWindow.cs` remain new files created in the earlier milestones of
  this round; they are reported here for completeness but were not touched this session.

## Resume checkpoint

None — the bundle is complete: code fix, README update and all three verification commands pass.
