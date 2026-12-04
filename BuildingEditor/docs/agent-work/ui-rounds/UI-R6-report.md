# UI-R6 report — top bar becomes title + Menu + six image mode buttons + image Undo/Redo

## STATUS: ready_for_review

## Task and workspace
- Task: UI-R6 (`docs\agent-work\ui-rounds\UI-R6-topbar-modes.md`).
- Workspace: `C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor`.

## Changed paths and behaviour
- `Editor\Ui\WorkspaceMode.cs` (new): `public enum WorkspaceMode { Mesh, Building, Connections, Assembly, Routing, Construction }`.
- `Editor\Ui\ImageButtons.cs` (new): the image-button helper. `Button` / `Toggle` build a transparent `Button`/`ToggleButton` whose content is a `Grid` with the PNG (`assets/icons/topbar/<name>.png`, height-fixed, width from the image's aspect) and a `Border` overlay named `<name>Overlay`. Fluent `Button*`/`ToggleButton*` background+border state brushes are shadowed to Transparent in `Control.Resources`. Overlay states: hover `#33FFFFFF`, pressed `#22000000`, checked `#59C8D98A` + border `#7A8A3E` (checked wins over hover).
- `Editor\Ui\EditorWindow.cs`:
  - Tool bar left is now `AppTitle` TextBlock ("WorldOverhaul Building Editor", FontSize 20, SemiBold, `#353D30`, margin (16,6,24,6)), `MenuButton` (image, `menu.png`) with `MainMenu` flyout, and `ModeBar` StackPanel (spacing 4, margin (12,0,0,0)) holding `ModeMesh`…`ModeConstruction` (six image toggles, 56 px, tooltips "Mesh mode"…). Removed `_buildingName`, Open ▾, Reload, Fit, and the `NativeMode`/`WorldMode` radios.
  - Tool bar right is `UndoButton`/`RedoButton` (image `undo.png`/`redo.png`, 36 px) + the unchanged `SaveButton` (spacing 8). Undo/Redo keep their `IsEnabled` updates.
  - `MainMenu` (`internal MenuFlyout`, Placement Bottom) holds `MenuOpen` ("Open building…" → `OpenBuilding()`), `MenuReload` ("Reload" → `BeginLoad()`), `MenuFit` ("Fit view", `InputGesture` F → `Host.Viewport.Fit()`), a `Separator`, `MenuWorld` ("WorldOverhaul mode") and `MenuNative` ("Native mode") — the last two radio toggles (`GroupName "EditorMode"`, WorldOverhaul checked at start) whose `Click` calls `SetEditorMode(...)`.
  - New `public WorkspaceMode Mode`, `public EditorMode EditorMode`, `public void SetMode(WorkspaceMode)` and `public void SetEditorMode(EditorMode)`. `SetMode` (idempotent) disarms the tool, checks the mode's toggle / unchecks the others, selects the side-panel tab (Mesh→4, Routing→5, else 0), calls `ShowPaletteRow`, and scrolls the Outline to the `construction` header for Construction; Routing is ignored in Native mode. `SetEditorMode` sets `_session.Mode` (remembering the choice while `_session` is null), checks the matching menu item, writes "WorldOverhaul"/"Native" into `StatusMode`, disables `ModeRouting` in Native (falling back to Building when Routing was active), re-enables in WorldOverhaul. `ApplyMode` and the radio fields are gone.
  - Status grid gained `StatusMode` (`StatusCell` in a new Auto column after `StatusSave`).
  - `_buildingName.Text` assignments in the load path were removed; `BeginLoad` stays public and `Host.Viewport.Fit()`/`OnKeyDown` F key remain.
- `Editor\Ui\EditorWindow.Palettes.cs`: `BuildPaletteStrip` now returns a `StackPanel` named `PaletteRow` (margin (8,6,8,4), spacing 4) holding the three existing `WrapPanel`s; added `ShowPaletteRow(WorkspaceMode)` (Connections→`PaletteConnections`; Assembly→`PaletteAssemblies`+`PaletteMarkers`; otherwise hidden). Removed the `PaletteTab` helper; palettes/buttons/`PopulateMarkerPalette`/`RefreshArmedHighlight` unchanged.
- `Editor\Ui\EditorWindow.Outline.cs`: added `ScrollOutlineToCategory(string)` (scrolls `_outlineList` to the first `OutlineHeader` with that category, no-op when absent/unrealised).
- `Editor\Tests\UiSmokeTests.cs`: `TotalChecks` 34; `NamedControls` drops `ReloadButton`/`FitButton`/`NativeMode`/`WorldMode`, gains `AppTitle`, `MenuButton`, `ModeBar`, `ModeMesh`…`ModeConstruction`, `StatusMode`. `ui.fit` now clicks the viewport for focus and sends F through `HeadlessWindowExtensions.KeyPressQwerty(window, PhysicalKey.F, RawInputModifiers.None)` (the non-obsolete overload). `CheckLayout` checks the new bar controls' bounds and no-clip on `ToolBar`, and per mode the visible palettes' bounds/clipping plus `PaletteRow` hidden in Building mode. `SelectPaletteTab` is removed; its callers switch through `window.SetMode(...)`. `CheckRoadsTools` switches through `window.SetEditorMode(EditorMode.Native/WorldOverhaul)`. Added `ui.modes` (`CheckModes`) and `ui.menu` (`CheckMenu`) per UI-R6-I.
- `README.md`: updated the tool bar, Open dialog, palette strip and mode paragraphs (title, Menu flyout actions, image mode buttons + palettes by mode, image Undo/Redo, status bar's mode cell).
- `test-work\ui-smoke\` (smoke output, regenerated): `building-editor.png`, `building-editor-1100x700.png`, `spatial-after-place.png`, `spatial-after-copy.png`.

## Verification
- `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` → exit 0, "Build succeeded", **0 warnings, 0 errors** (the first build attempt surfaced a CS0618 obsolete-warning on the 3-arg `KeyPress`; switched to `KeyPressQwerty` to keep the build warning-clean).
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` → exit 0, `59/59 checks, 0 failed, 0 skipped`.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` → exit 0, `34/34 checks, 0 failed, 0 skipped`; all `ui.spatial.*` and `ui.roads.*` still green; the two screenshots exist.

## Outstanding risks / decisions for Fable
- The removed controls' actions now live only in the Menu flyout (`OpenBuilding`, `BeginLoad`/Reload, Fit view) and the F-key/viewport path; the mode choice moved into the Menu flyout and `StatusMode`. If any launcher or external entry point referenced the old radio controls or `ApplyMode` by name, it would need the new `SetEditorMode`/`SetMode` surface — the tree shows none (verified by a clean build + all tests).
- The brief's literal `HeadlessWindowExtensions.KeyPress(window, Key.F, RawInputModifiers.None)` is marked `[Obsolete]` in Avalonia 11.3.21 and emits CS0618, which would violate "no new warnings". I used the equivalent non-obsolete `KeyPressQwerty(window, PhysicalKey.F, RawInputModifiers.None)` instead; behaviour is identical for the QWERTY F key. Flagging in case Fable wants the exact literal call (it would reintroduce one warning).

## Resume checkpoint
- Complete. No unfinished work.
