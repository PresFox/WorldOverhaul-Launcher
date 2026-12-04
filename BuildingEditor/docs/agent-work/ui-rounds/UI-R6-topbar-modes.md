# UI-R6: the top bar becomes a title, a Menu button, six image mode buttons and image Undo/Redo; Open / Reload / Fit, the mode radios and the palette tabs go

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 200)
Phase: post-plan UI rounds (user feedback on the Building Editor)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor (edits are accepted only here)
Read-only inputs: none
Baseline: no Git in this tree. The tree is as UI-R5 left it (accepted by Fable before this dispatch):
two translucent cards float over the 3D view (`ViewStrip` left, `ViewTopRow` top-right, themed by
`Editor\Ui\OverlayTheme.cs`), the Debug build has 0 errors, `--self-test` passes 59/59 and
`--ui-smoke-test` passes 32/32. Read the files as they are; do not assume older layouts.
Dependencies: UI-R5 (accepted). Do not touch the cards or `OverlayTheme`.
Report path: docs\agent-work\ui-rounds\UI-R6-report.md

## Goal and non-goals
The user crossed out, on a screenshot, the tool bar's building name, "Open ▾", "Reload" and "Fit"
buttons and the whole palette strip above the viewport (the "Connections / Bays & strips / Markers"
tab headers and their icon rows), and wrote: "Remove all those controls. Change the title to a
bigger and better padded 'WorldOverhaul Building Editor'. Start creating a number of icons /
buttons for the top bar for: mesh, building, connections, assembly, routing." Then: "Add
Construction and menu as buttons, and have two same style but smaller buttons for undo and redo."
The buttons were drawn as images (OpenArt, matched to the editor's beige palette) and already sit
in the tree as `Editor\assets\icons\topbar\*.png` (see Contracts); the csproj's
`<AvaloniaResource Include="assets\icons\**\*.png" />` already embeds them, so they load through
`AssetLoader.Open(new Uri("avares://WorldOverhaul.BuildingEditor/assets/icons/topbar/<name>.png"))`
exactly like `IconImage` in `EditorWindow.Palettes.cs`.

Goal: the tool bar becomes: application title, Menu image button, six workspace-mode image
buttons (Mesh, Building, Connections, Assembly, Routing, Construction), then on the right the
image Undo and Redo buttons and the existing Save button. The palette tabs disappear and the
palettes are shown by mode instead. The removed buttons' actions move into the Menu flyout (Open
building…, Reload, Fit view, and the WorldOverhaul / Native mode choice, which leaves the bar so
the bar fits the 1100 px minimum window width) and stay reachable for the launcher and the tests.
Non-goals: no change to the side panel's tabs, to the floating cards, to `ToolState`, to
rendering, no new packages, no new image files (the nine PNGs are given), no vector glyphs.

## Done when
- UI-R6-A: the tool bar's left side starts with a `TextBlock` named `AppTitle`, text
  "WorldOverhaul Building Editor", FontSize 20, SemiBold, Foreground `#353D30`, Margin
  (16,6,24,6), vertically centred. The building-name TextBlock, the Open ▾, Reload and Fit buttons
  and the two `RadioButton`s `NativeMode` / `WorldMode` are gone from the tool bar (`_buildingName`
  and its two updates on load go away; `OpenBuilding` keeps working when called; `BeginLoad` stays
  public; Fit stays reachable through the F key, `Host.Viewport.Fit()` and the menu).
- UI-R6-B: right after the title comes a `Button` named `MenuButton` showing `menu.png` (an image
  button as in F, 56 px tall) whose `Flyout` is a `MenuFlyout` (Placement Bottom) exposed as
  `internal MenuFlyout MainMenu { get; }` with these `MenuItem`s in this order, each with the
  given `Name`: "Open building…" (`MenuOpen`, calls `OpenBuilding()`), "Reload" (`MenuReload`,
  calls `BeginLoad()`), "Fit view" (`MenuFit`, `InputGesture` text "F", calls
  `Host.Viewport.Fit()`), a `Separator`, "WorldOverhaul mode" (`MenuWorld`) and "Native mode"
  (`MenuNative`), the last two with `ToggleType = MenuItemToggleType.Radio`, `GroupName
  "EditorMode"`, WorldOverhaul checked at start. Both call `SetEditorMode(...)` (see C) from
  their `Click` handlers; `SetEditorMode` is what sets the two items' `IsChecked` (never rely on
  the menu's own toggling).
- UI-R6-C: `EditorWindow` gets `public EditorMode EditorMode { get; }` (the existing
  `Document.EditorMode` enum; WorldOverhaul at start) and `public void SetEditorMode(EditorMode
  mode)`: sets the session mode as `ApplyMode` does today (`_session.Mode = ...`; keep working when
  `_session` is still null: remember the choice and apply it when the session arrives, as the
  radios did through `IsChecked`), checks the matching menu item, writes "WorldOverhaul" or
  "Native" into a new status cell `StatusMode` (a `StatusCell` in the status grid right after
  `StatusSave`; add one Auto column), disables `ModeRouting` in Native mode (falling back to
  `SetMode(WorkspaceMode.Building)` when Routing was active) and re-enables it in WorldOverhaul
  mode. `ApplyMode` and the radio fields go away.
- UI-R6-D: after the Menu button a mode bar (a horizontal StackPanel named `ModeBar`, spacing 4,
  Margin (12,0,0,0)) holds six `ToggleButton`s named `ModeMesh`, `ModeBuilding`,
  `ModeConnections`, `ModeAssembly`, `ModeRouting`, `ModeConstruction`, each showing its image
  (`mesh.png` … `construction.png`) 56 px tall at the image's own aspect (Stretch Uniform), with
  tooltips "Mesh mode", "Building mode", … The toggles form a radio group: exactly one is
  `IsChecked` at any time, clicking the checked one keeps it checked. The checked look is the
  overlay of F in its active colours; a disabled button shows at Opacity 0.4.
- UI-R6-E: `Editor\Ui\WorkspaceMode.cs` holds `public enum WorkspaceMode { Mesh, Building,
  Connections, Assembly, Routing, Construction }`; `EditorWindow` gets `public WorkspaceMode Mode
  { get; }` and `public void SetMode(WorkspaceMode mode)`. The default at start is `Building`.
  `SetMode` (idempotent, also called by the toggles): disarms the tool (`_toolState?.Disarm()`,
  selection kept), checks the mode's toggle and unchecks the others, selects the side-panel tab
  for the mode (Mesh -> Meshes (4); Building, Connections, Assembly, Construction -> Outline (0);
  Routing -> Roads (5)), shows the palette row for the mode (see G), and for Construction scrolls
  the Outline list to its "construction" category header (`_outlineList.ScrollIntoView(item)`
  with the first `OutlineHeader` whose `Category` is `"construction"`; nothing when the current
  document has none). `SetMode(Routing)` in Native mode is ignored (Routing is disabled there).
- UI-R6-F: image buttons. One helper (a new static class in `Editor\Ui\ImageButtons.cs`, or in
  `EditorControls`) builds a `Button` or `ToggleButton` from an asset name, a tooltip, a height
  and a click action: Padding 0, MinWidth / MinHeight 0, BorderThickness 0, CornerRadius 4,
  Background Transparent, and the control's `Resources` set every Fluent state brush that would
  otherwise paint behind the image to Transparent (`ButtonBackground`, `ButtonBackgroundPointerOver`,
  `ButtonBackgroundPressed`, `ButtonBorderBrush*`; for toggles also `ToggleButtonBackground*`,
  `ToggleButtonBackgroundChecked*`, `ToggleButtonBorderBrush*`; find the exact keys the way
  `OverlayTheme.cs` does). Its content is a Grid with the `Image` (Stretch Uniform, Height = the
  given height, Width left to the image's aspect) and, on top, an overlay `Border` named
  `<ButtonName>Overlay` (IsHitTestVisible false, CornerRadius 4, BorderThickness 2, transparent by
  default). Pointer over: overlay Background `#33FFFFFF`; pressed: `#22000000`; checked (toggles):
  overlay Background `#59C8D98A` and BorderBrush `#7A8A3E` (the palette's active colours from
  `RefreshArmedHighlight`), pointer-over on a checked toggle keeps the checked look. Disabled:
  the control's Opacity 0.4.
- UI-R6-G: the palette strip above the viewport is no longer a `TabControl`. It is a panel named
  `PaletteRow` (Margin (8,6,8,4)) that holds the three existing WrapPanels `PaletteConnections`,
  `PaletteAssemblies`, `PaletteMarkers` (names, buttons, `_connectionButtons` /
  `_assemblyButtons` / `_markerButtons`, `PopulateMarkerPalette` and `RefreshArmedHighlight` all
  unchanged) and shows: in Connections mode only `PaletteConnections`; in Assembly mode
  `PaletteAssemblies` above `PaletteMarkers` (spacing 4, no headers); in Mesh, Building, Routing
  and Construction mode nothing (`PaletteRow.IsVisible = false`, so the viewport takes the height).
- UI-R6-H: the tool bar's right side is `UndoButton`, `RedoButton`, `SaveButton` (spacing 8). Undo
  and Redo become image buttons (`undo.png`, `redo.png`, 36 px tall, tooltips "Undo (Ctrl+Z)" /
  "Redo (Ctrl+Y)") with the same names, the same `IsEnabled` updates and the same actions; Save
  stays the text button it is.
- UI-R6-I: tests. `NamedControls` drops `ReloadButton`, `FitButton`, `NativeMode`, `WorldMode` and
  gains `AppTitle`, `MenuButton`, `ModeBar`, `ModeMesh`, `ModeBuilding`, `ModeConnections`,
  `ModeAssembly`, `ModeRouting`, `ModeConstruction`, `StatusMode`. `ui.fit` no longer clicks a Fit
  button: it clicks the viewport for focus and sends the F key through the window's input pipeline
  (`HeadlessWindowExtensions.KeyPress(window, Key.F, RawInputModifiers.None)` as
  `ui.viewport.input` drives its input), then asserts the camera as before. `SelectPaletteTab`
  goes away; every caller switches modes through `window.SetMode(...)` (Connections for the
  connection palette, Assembly for bays / strips / markers). The two places that set the
  `NativeMode` / `WorldMode` radios call `window.SetEditorMode(EditorMode.Native)` /
  `(EditorMode.WorldOverhaul)` instead and keep their assertions. `ui.layout` checks, at both
  window sizes: `AppTitle`, `MenuButton`, `ModeBar`, `UndoButton`, `RedoButton` bounds inside the
  window and no clipped text or button in the tool bar (`CheckNamedBounds` +
  `CheckNoClippedTextOrButton` on `ToolBar`), and per mode the visible palettes' bounds and
  clipping (Connections -> `PaletteConnections`; Assembly -> `PaletteAssemblies` and
  `PaletteMarkers`), and that `PaletteRow` is hidden in Building mode. Two new checks:
  `ui.modes` asserts the default mode is Building with the Outline tab selected and `PaletteRow`
  hidden; each `SetMode` selects its side-panel tab, shows exactly the palettes named in G and
  leaves exactly one mode toggle checked; a `Click` raised on `ModeConnections` switches the
  mode; clicking the checked toggle again keeps it checked; `SetMode(Construction)` selects the
  Outline tab. `ui.menu` asserts `MainMenu` holds the five named items in order, `MenuWorld`
  is checked at start and `StatusMode` reads "WorldOverhaul"; `SetEditorMode(Native)` checks
  `MenuNative`, unchecks `MenuWorld`, writes "Native" to `StatusMode`, disables `ModeRouting`
  and, when Routing was active, falls back to Building; `SetEditorMode(WorldOverhaul)` re-enables
  Routing; a `Click` raised on `MenuNative` (`item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent))`)
  does the same as `SetEditorMode(Native)`. TotalChecks 34. `ui.spatial.*` and `ui.roads.*` keep
  passing.
- UI-R6-J: `dotnet build` 0 errors and no new warnings, `--self-test` 59/59, `--ui-smoke-test`
  34/34; README's tool bar / Open dialog / palette strip / mode paragraphs updated (title, Menu
  flyout with Open building…, Reload, Fit view and the mode choice, image mode buttons and
  palettes by mode, image Undo / Redo, the status bar's mode cell); the report written.

## Contracts
- Assets (given, do not edit or add): `Editor\assets\icons\topbar\menu.png`, `mesh.png`,
  `building.png`, `connections.png`, `assembly.png`, `routing.png`, `construction.png` (full-size
  buttons, about 191x167 px, beige button face with a khaki border and a caption, transparent
  corners), `undo.png`, `redo.png` (about 104x102 px, no caption).
- `Editor\Ui\WorkspaceMode.cs`: `public enum WorkspaceMode { Mesh, Building, Connections, Assembly, Routing, Construction }`.
- `EditorWindow.Mode` / `EditorWindow.SetMode(WorkspaceMode)` as in E; `EditorWindow.EditorMode` /
  `EditorWindow.SetEditorMode(EditorMode)` as in C; `internal MenuFlyout MainMenu { get; }` as in B;
  `OpenBuilding()` and `BeginLoad()` keep their current accessibility and bodies.
- Names kept: `ToolBar`, `UndoButton`, `RedoButton`, `SaveButton`, `SidePanel`,
  `PaletteConnections`, `PaletteAssemblies`, `PaletteMarkers`, `ViewportHost`, `ViewStrip`,
  `ViewTopRow`, `StatusPath`, `StatusPick`, `StatusSave`, `StatusGl`, `StatusUnderground` and
  every other existing name. New names as in A, B, C, D, F, G.
- The side panel keeps its six tabs in their order (Outline 0, Inspector 1, Problems 2, Text 3,
  Meshes 4, Roads 5); `SetMode` selects by index through the existing `_sidePanel`.
- Window title (`BaseTitle`, "<building> — <source>") unchanged.

## Context to read
- `Editor\Ui\EditorWindow.cs`: the constructor (tool bar `left` / `right`, `viewportColumn`,
  `body`, the status grid), `BaseTitle`, `OpenBuilding`, `BeginLoad`, the two `_buildingName.Text`
  updates in the load path, `ApplyMode` and the `_nativeMode` / `_worldMode` fields, `SmallToggle`,
  the Undo / Redo / Save `IsEnabled` updates.
- `Editor\Ui\EditorWindow.Palettes.cs`: `BuildPaletteStrip`, `PaletteTab`, `PaletteButton`,
  `IconImage` (how assets load), `PopulateMarkerPalette`, `RefreshArmedHighlight` (the active
  palette colours), `OnToolChanged`.
- `Editor\Ui\EditorWindow.Outline.cs`: `_outlineList`, `OutlineHeader`, how the items are built
  per category (`Schema.CategoryOrder`).
- `Editor\Ui\EditorWindow.Roads.cs`: how the Roads tab hides when `session.Mode` is Native.
- `Editor\Ui\OverlayTheme.cs`: how Fluent state brushes are overridden through `Resources`.
- `Editor\Ui\ToolState.cs`: `Disarm()`, `Tool`, `ArmedKey`.
- `Editor\Ui\EditorControls.cs`: `Button` / `Toggle` / `Horizontal` / `Vertical` and the colours.
- `Editor\Tests\UiSmokeTests.cs`: `NamedControls`, `Report`, `TotalChecks`, `CheckFit` (`ui.fit`),
  `CheckLayout` (`ui.layout`), `SelectPaletteTab` and its callers, the `NativeMode` / `WorldMode`
  uses, `CheckViewportInput` (how the window's input pipeline is driven), `Find<T>`,
  `ForceLayout`, `CheckNamedBounds`, `CheckNoClippedTextOrButton`.
- `README.md`: the paragraphs describing the tool bar, the Open dialog, the palette strip and the
  Native / WorldOverhaul mode (search for "Open ▾", "palette strip", "Fit", "Native").

## Files and ownership
May change: `Editor\Ui\EditorWindow.cs`, `Editor\Ui\EditorWindow.Palettes.cs`,
`Editor\Ui\EditorWindow.Outline.cs` (only a scroll-to-category helper), `Editor\Ui\EditorWindow.Roads.cs`
(only the Native-mode hook if it lives there), `Editor\Ui\EditorControls.cs`,
`Editor\Tests\UiSmokeTests.cs`, `README.md`.
May create: `Editor\Ui\WorkspaceMode.cs`, `Editor\Ui\ImageButtons.cs`, `Editor\Ui\TopBar.cs`
(optional: the tool bar builder), `docs\agent-work\ui-rounds\UI-R6-report.md`, `test-work\` (your
smoke output).
Must not change: everything else, in particular `Editor\Ui\OverlayTheme.cs`, the floating cards
(`BuildViewStrip`, `BuildViewTopRow`), `Editor\Viewport\*`, `Editor\Ui\ToolState*.cs`,
`Editor\Formats`, `Editor\Sources`, `Editor\assets\**`, other tests, `App\`, both `.csproj` files
and both `packages.lock.json`, `build.ps1`, `status.md`, `docs\` other than your report.
Never: delete anything, add packages, add or edit image files, touch files outside the working directory.

## Implementation freedom
How the image-button helper is structured, how the radio behaviour of the mode toggles is
enforced (setting the other toggles' `IsChecked` false with a re-entrancy guard, or handling
`Click` and driving `IsChecked` from `SetMode`), how `PaletteRow` is structured (a StackPanel of
the three WrapPanels with `IsVisible` per child is fine), where the Native-mode hook lives and
whether the tool bar moves into its own partial file are yours. Keep every existing public and
named surface listed above. If the Fluent `MenuItem` radio toggling fights `SetEditorMode`,
let `SetEditorMode` win (set `IsChecked` after the click handler runs).

## Verification (run by the worker; Fable reruns the main command once)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
- `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` -> "Build succeeded", 0 errors, no new warnings.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` -> "59/59 checks, 0 failed, 0 skipped", exit 0.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` -> "34/34 checks, 0 failed, 0 skipped", exit 0; `test-work\ui-smoke\building-editor.png` and `building-editor-1100x700.png` exist and show the title, the Menu button, the six mode buttons, the image Undo / Redo and no palette tabs.
Required test cases: `ui.modes` and `ui.menu` as in I, `ui.fit` through the F key, `ui.layout`
per mode at both sizes, all `ui.spatial.*` / `ui.roads.*` checks still green.
Allow rules needed: PowerShell(dotnet:*), PowerShell(Get-ChildItem:*), PowerShell(Get-Content:*),
PowerShell(Select-String:*), PowerShell(Test-Path:*), PowerShell(New-Item:*),
PowerShell(Copy-Item:*), PowerShell(Get-Item:*), PowerShell(Measure-Object:*).

## Budget, checkpoint and stop rules
Turn budget 200. Milestones: (1) `WorkspaceMode`, the image-button helper, the title, the Menu
button with its flyout and `SetEditorMode`, the mode bar and `SetMode`, build green; (2)
`PaletteRow` by mode, Open / Reload / Fit / building name / radios removed, image Undo / Redo,
`StatusMode`, Native fallback; (3) tests adapted, `ui.modes` and `ui.menu` added, both suites
green; (4) README and the report. Never write more than about 250 lines of code in one response:
write a file in parts (Write, then Edit appends of at most ~200 lines). Take milestone 1 as a
small concrete first step instead of deliberating the whole task. If a smoke check outside your
scope fails for a reason you cannot fix within the "may change" list, stop and report it with the
failing assertion text. Continue the in-scope test, code and fix loop autonomously. Report missing
contracts, unsafe conflicts, unavailable environment or repeated failures instead of inventing
requirements. No nested agents, no permission changes, no commits, merges or deploys.

## Required return
The report from the role prompt: STATUS, task and workspace, changed paths and behaviour, each
verification command with exit status and result, outstanding risks and decisions for Fable (name
anything the removed controls still needed), resume checkpoint if unfinished. Write it to the
report path and repeat it in your reply. Only Fable accepts.
