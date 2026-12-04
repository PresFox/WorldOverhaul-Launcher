# UI-R9b report — bottom-centre mode dock, viewport-aligned Undo/Redo, Menu window height, Outline scroll

STATUS: ready_for_review
Executor: Claude subagent (Opus), 2026-09-23. Working directory:
`C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor`.
All nine items (A–I) are implemented; the three verification commands were run once at the end
(the smoke suite twice — see "First smoke run").

## Changed paths and behaviour

- `Editor\Ui\EditorWindow.cs`
  - **A**: new `BuildModeDock()` builds the floating card `ModeDock` — `MenuButton` (56 px image
    button) then `ModeBar` with the same eight toggles in the same order, images, size, tooltips and
    `SetMode` wiring. Card = `OverlayTheme.Apply` (the view strip's translucent black, corner radius
    4), `Padding 6`, row spacing 4, `ModeBar.Margin = 8,0,0,0` so the Menu button keeps a 12 px gap
    (4 px row spacing + 8 px). `HorizontalAlignment.Center`, `VerticalAlignment.Bottom`,
    `Margin 0,0,0,12`. Added with a third `Host.AddControls(...)` call, so it lies above the GL
    control and the label overlay and below the banner, and exists in the headless run. The card has
    a background, so clicks on it stop there; the rest of the view stays hit-testable.
  - **A/H**: the tool bar is a `Grid` with `ColumnDefinitions("*,420")` — the body's columns — and no
    side margin: column 0 holds `AppTitle` (left, star cell) and `UndoButton`/`RedoButton`
    right-aligned in an Auto cell, column 1 holds `SaveButton` right-aligned inside the side panel's
    own `8,0,8,0` margin. The star/Auto scaffolding the title needed is gone; the bar now takes the
    height of the 36 px Undo/Redo buttons (≈48 px instead of ≈68 px).
  - **I**: `AddHandler(KeyDownEvent, OnUndoRedoKeyDown, RoutingStrategies.Tunnel)` in the
    constructor. The new `OnUndoRedoKeyDown` handles Ctrl+Z (undo), Ctrl+Y and Ctrl+Shift+Z (redo)
    on the way down, so the keys work with the viewport, a button or the side panel focused, and
    returns early when `e.Source` is the ini `TextBox` (`_iniBox`), which keeps its own text undo.
    `OnKeyDown` lost its Z/Y cases (Ctrl+S, F1, F3 and the viewport keys are unchanged); the Undo /
    Redo tooltips still read "(Ctrl+Z)" / "(Ctrl+Y)".
- `Editor\Ui\EditorWindow.Outline.cs` — **D**: `ScrollOutlineToCategory` now scrolls to the last item,
  runs `UpdateLayout()`, then `ScrollIntoView(header)` and `UpdateLayout()` again, so the header lands
  at the TOP of the visible list; when too few rows follow it the list simply stays at its end.
- `Editor\Ui\MenuWindow.cs` — **C**: `SizeToContent = SizeToContent.Height` replaces the fixed
  `Height = 560` (`Width = 380`, `CanResize = false`, centred on the owner are unchanged). New
  `OnOpened` fallback: when the platform reports a client height shorter than the content, the root
  panel is measured at width 380 and `Height` is set from `DesiredSize.Height` plus the frame chrome
  (`FrameSize - ClientSize`).
- `Editor\Viewport\BuildingViewportHost.cs` — doc comment only: `AddControls` now names the three
  slots (view strip top-left, top row top-right, mode dock bottom-centre) and states that a panel
  with a background takes the clicks over it. No code change (see "Decisions").
- `Editor\Tests\UiSmokeTests.cs` — **E**: `NamedControls` gained `ModeDock`; `TotalChecks` stays 37.
  - `ui.layout`, at 1500x950 and 1100x700: the dock is inside the viewport host with ≥ 8 px to each
    side, its centre x within 2 px of the host's, its bottom edge 12 ± 2 px above the host's, nothing
    clipped (`CheckNamedBounds` over `ModeDock`/`MenuButton`/`ModeBar` + `CheckNoClippedTextOrButton`
    over the dock + `CheckOverlayCard`), and no intersection with `ViewStrip` or `ViewTopRow`. **H**:
    `RedoButton`'s right edge within 2 px of the host's right edge, `UndoButton` left of it, and
    `SaveButton` right of the view and within 12 px of the window's right edge.
  - `ui.modes`: the bar-order loop reads `MenuButton` and the eight toggles inside `ModeDock`
    (left edges increasing); Effects now asserts through the new `CheckOutlineCategoryAtTop`
    ("visualization" header within one row height of `OutlineList`'s top edge, or the ScrollViewer at
    its end).
  - `ui.menu`: after `ShowMenu()`, `RunJobs()` and `ForceLayout(menu)`, every named menu control's
    bounds translated to the menu window lie inside `menu.Bounds`, and `MenuQuit`'s bottom is above
    `menu.ClientSize.Height`.
  - `ui.keys`: extended with `CheckUndoRedoKeys` — adds `$WORKERS_NEEDED`, then Ctrl+Z / Ctrl+Y with
    the viewport focused (a headless click), the same with `ModeBuilding` focused, then Ctrl+Z with
    the ini `TextBox` focused leaving the directive count alone; the probe is unwound in a `finally`.
    New helpers: `RectInWindow`, `CheckOutlineCategoryAtTop`.
- `README.md` — **F**: the tool bar paragraph describes the thin bar (title, viewport-aligned Undo /
  Redo, Save over the side panel), the bottom-centre dock with the Menu button and the eight mode
  buttons, and the Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z / Ctrl+S reach; the floating-controls paragraph
  mentions the dock; the Menu window is now "380 px wide, height of its content, Quit always visible".
- `docs\agent-work\ui-rounds\UI-R9b-report.md` — this report (created).

Not changed: `EditorWindow.Panels.cs`, `EditorWindow.Palettes.cs`, `OverlayTheme.cs` (the existing
card style fitted as-is), and everything outside the owned list.

## Verification (G) — run at the end, from the working directory

| # | Command | Exit | Result |
|---|---------|------|--------|
| 1 | `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` | 0 | `Build succeeded. 0 Warning(s) 0 Error(s)` |
| 2 | `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` | 0 | `63/63 checks, 0 failed, 0 skipped` |
| 3 | `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` | 0 | `37/37 checks, 0 failed, 0 skipped` |

(The `plaza.obj: FAIL` line inside the self-test output is a converter negative case printing its own
row; the suite tally is 0 failed, as in the UI-R9 baseline.)

**First smoke run** (before the fix below): `33/37, 4 failed` — `ui.keys` failed on "a click on the
viewport must give it keyboard focus", which aborted the check before its "restore the defaults"
block, leaving snapping on and cascading into `ui.roads.edit` / `ui.roads.remove` / `ui.roads.save`.
Only the test file changed to fix it: the default restore moved ahead of the undo checks, the probe
directive is unwound in a `finally`, `window.Activate()` runs before the click (the suite opens and
closes other windows — the native editor window and three modal Menu windows — before `ui.keys`), and
the click now lands on a free patch of the view (22 % / 62 %) instead of the exact centre, clear of
the headless "no 3D preview" banner and of the new dock. The product code was not touched for this.

The smoke screenshots in `test-work\ui-smoke` show the result: the dock centred at the bottom of the
view at both sizes, the thin tool bar, Undo/Redo ending at the view's right edge and Save at the
window's right end.

## Risks and decisions for Fable

1. **`SetControls` does not exist in this tree.** The host's API is
   `AddControls(Control panel, bool fitHeight = false)` with "the caller aligns it"; the dock is a
   third `AddControls` call with bottom-centre alignment, and the host's doc comment now names the
   three slots. No signature change was made — say the word if you want a real `ViewportSlot`
   parameter instead.
2. **The "ModeRouting left of UndoButton" assertion did not exist** in `UiSmokeTests.cs` (UI-R9 only
   left `CheckNamedBounds` over the tool-bar names), so there was nothing to drop.
3. **Tight fit at the minimum width.** At 1100x700 the dock is ≈659 px wide in a 680 px viewport
   column, i.e. ≈10 px on each side (the spec asks for ≥ 8). The icons are not square (192x148 to
   191x167 px), so the nine buttons are 64–73 px wide, not 56. A ninth mode button, a wider icon or a
   bigger gap breaks it; the knobs are the 12 px Menu gap, the 4 px spacing and the 6 px padding.
4. **Undo/redo pre-empt every focused control except a text box** (corrected 2026-09-23, see the
   Correction section): `OnUndoRedoKeyDown` returns early for any `TextBox` source, so the ini
   editor, the Inspector fields, the Mesh card fields and the Outline search box all keep Ctrl+Z /
   Ctrl+Y for their own text undo, while the viewport, the buttons and the rest of the side panel
   reach the session. Nothing else in UI-R9b-I changed.
5. **Menu window height at 143 %.** The headless run never needed the `OnOpened` fallback
   (`SizeToContent.Height` produced a correct height), so the fallback path is unproven on the
   desktop; the 143 % screenshot is yours to take. `WindowStartupLocation.CenterOwner` is computed
   before the size-to-content resize on some platforms, so the window may sit a few pixels off centre
   vertically — cosmetic only.
6. **Tool bar insets changed slightly** so its columns mirror the body's: the bar lost its 8 px side
   margin, the title now starts 16 px from the window edge (was 24) and Save's right edge is 8 px
   from it, aligned with the side panel's content.
7. **Outline scroll.** `ScrollIntoView(last) → UpdateLayout → ScrollIntoView(header)` relies on
   Avalonia scrolling the minimum amount, which aligns an item above the viewport with its top edge.
   In the fixture "visualization" lands at the top; the assertion accepts the at-end fallback for
   documents with too few rows after the header.

## Correction (2026-09-23, Fable's review before acceptance)

Every focused `TextBox` now keeps the undo gestures, not just the ini editor.

- `Editor\Ui\EditorWindow.cs` — `OnUndoRedoKeyDown` returns early on `e.Source is TextBox` instead of
  `ReferenceEquals(e.Source, _iniBox)` (doc comment updated). The ini editor, the Inspector fields,
  the Mesh card fields and the Outline search box therefore keep Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z for
  their own text undo; the viewport, the buttons and the rest of the window still reach the session.
  Nothing else changed.
- `Editor\Tests\UiSmokeTests.cs` — `CheckUndoRedoKeys` (inside `ui.keys`) gained one assertion in the
  same style as the ini one: with `OutlineSearch` focused in Building mode, Ctrl+Z leaves the
  session's directive count unchanged. Every earlier assertion stays; `TotalChecks` is still 37.
- `README.md` — the sentence about the keys now reads "except inside a text box (the ini editor, the
  Inspector and Mesh card fields, the Outline search)".

Verification, run once after Fable's captures finished (the flag file appeared at 18:48):

| # | Command | Exit | Result |
|---|---------|------|--------|
| 1 | `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` | 0 | `Build succeeded. 0 Warning(s) 0 Error(s)` |
| 2 | `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` | 0 | `63/63 checks, 0 failed, 0 skipped` |
| 3 | `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` | 0 | `37/37 checks, 0 failed, 0 skipped` |

Nothing failed, so no suite had to be rerun. Note that run 3 rewrote the four PNGs in
`test-work\ui-smoke` (the smoke suite always does); the layout in them is identical to the captures
you took, since only the key-handling guard and one assertion changed.
