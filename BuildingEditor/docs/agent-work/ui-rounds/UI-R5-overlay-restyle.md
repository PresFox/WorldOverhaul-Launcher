# UI-R5: restyle the floating view controls (short Cut slider on a translucent black card, readable top-right row)

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 120)
Phase: post-plan UI rounds (user feedback on the Building Editor's viewport controls)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor (edits are accepted only here)
Read-only inputs: none
Baseline: no Git in this tree. As of 2026-09-23 13:54 the Debug build has 0 errors, `--self-test` passes 59/59 and `--ui-smoke-test` passes 32/32. Nothing else is in progress; preserve everything you do not own below.
Dependencies: none (the controls you restyle exist already, see "Context to read")
Report path: docs\agent-work\ui-rounds\UI-R5-report.md

## Goal and non-goals
Two small panels float over the 3D view of `EditorWindow` (`Editor\Ui`): the left panel built by
`EditorWindow.BuildViewStrip` (a "Cut" caption, the vertical `CutSlider`, the `CutValue` readout,
then the Grid and Labels toggles) and the top-right row built by `EditorWindow.BuildViewTopRow`
in `EditorWindow.Palettes.cs` (the `SnapEnabled` checkbox in a dark pill, the `SnapBox` combo, the
`UndergroundToggle`, the `WireToggle`). `BuildingViewportHost.AddControls(panel, fitHeight)`
inserts them between the label overlay and the banner; with `fitHeight` the left panel's height
follows `ControlsHeightShare` (0.6) of the view.

The user looked at it and said: "The slider has to be much smaller and give it a transparent black
background. The buttons in the top right are completely unreadable, use better colour schemes."
The top-right toggles are the Fluent theme's light-grey buttons with grey text over green grass;
the disabled Underground toggle (disabled whenever the building declares no
`$UNDERGROUND_MESH_WORKSHOP`) is the worst.

Goal: both panels become compact translucent black cards with controls that read clearly on black
in every state; the left card is about a third of the view's height. Non-goals: no change to what
the controls do, to the GL rendering, to `ToolState`, to the tool bar or the side panel, no new
packages, no new checks beyond the assertions named below (`TotalChecks` stays 32).

## Done when
- UI-R5-A: `BuildingViewportHost.ControlsHeightShare` is 0.32 and the fitted height is clamped to
  150..320 px, so the left card is about a third of the view (the slider inside it fills the card's
  free height as it does now).
- UI-R5-B: the left panel is one card: a `Border` named `ViewStrip` (the name moves from the inner
  Grid to this Border), Background `#A0000000`, CornerRadius 4, Padding 6, Margin (10,8,0,0),
  aligned Left/Top, holding the "Cut" caption and the `CutValue` readout as plain white 11 px text
  (their own pills go away), the vertical slider and the Grid / Labels toggles.
- UI-R5-C: the top-right row is the same kind of card: a `Border` named `ViewTopRow`, Background
  `#A0000000`, CornerRadius 4, Padding (6,4), Margin (0,8,10,0), aligned Right/Top, holding the
  Snap checkbox (plain white text, its pill goes away), the `SnapBox` combo, the Underground and
  Wireframe toggles, spacing 6.
- UI-R5-D: every control on a card uses the overlay colour scheme below in every state, verified in
  the smoke capture `test-work\ui-smoke\building-editor.png` (the headless smoke session renders
  with real Skia, so the PNG shows the true look). Fable judges the look from that capture and from
  a live window; your job is that the scheme is applied through a mechanism that actually wins over
  the theme's state styles (see "Implementation freedom").
- UI-R5-E: `ui.toggles` asserts that both cards are Borders whose Background is a solid colour with
  R = G = B = 0 and alpha between 96 and 224, that the left card's height is at most 0.35 x the
  viewport host's height + 1 and at least 150, and keeps its existing placement and snap assertions
  (replace the two "transparent background" assertions, which asserted `Background == null`, with
  the card assertions). `ui.layout` finds both cards by name through `Find<Border>` (or
  `Find<Control>`) instead of `Find<Grid>` / `Find<StackPanel>`.
- UI-R5-F: `dotnet build` 0 errors and no new warnings, `--self-test` 59/59, `--ui-smoke-test`
  32/32; README updated (one or two sentences in the "palette strip / view controls" paragraph
  around line 101: the controls sit on translucent black cards, the slider about a third of the
  view's height); the report written.

## Contracts
Kept names and public surface: `ViewStrip` and `ViewTopRow` (now on the outer Borders), `CutSlider`
(a `Slider`, vertical), `CutValue` (a `TextBlock`), `GridToggle`, `LabelsToggle`, `WireToggle`,
`UndergroundToggle` (all `ToggleButton`), `SnapEnabled` (`CheckBox`), `SnapBox` (`ComboBox`);
`EditorWindow.ShowWireframe(bool)`, `EditorWindow.ShowUndergroundView(bool)`,
`BuildingViewportHost.AddControls(Control panel, bool fitHeight = false)` unchanged in signature.
`EditorWindow.SnapStepSetting` and `ApplySnap` unchanged. Fields `_wireToggle`, `_gridToggle`,
`_labelsToggle`, `_cutSlider`, `_cutValue` stay readonly fields assigned in the constructor before
`BuildViewStrip()` / `BuildViewTopRow()` run (keep that order).

Overlay colour scheme (hex is AARRGGBB where four bytes are given):
- Cards: `#A0000000`, corner radius 4.
- Text on a card (captions, readout, the checkbox label): `#FFFFFFFF`, 11 px.
- ToggleButton normal (unchecked): background `#40FFFFFF`, foreground `#FFFFFFFF`, border
  `#80FFFFFF` 1 px; pointer-over: background `#60FFFFFF`; pressed: `#70FFFFFF`.
- ToggleButton checked: background `#FFC8D98A`, foreground `#FF1E2A10`, border `#FFE4F0B0` (the
  launcher's active-palette colours, see `EditorControls` / `RefreshArmedHighlight`); checked +
  pointer-over: background `#FFD6E49C`.
- ToggleButton disabled: background `#26FFFFFF`, foreground `#80FFFFFF`, border `#40FFFFFF` (it
  must still read as a present, switched-off button).
- CheckBox: label foreground `#FFFFFFFF` in every state; box unchecked: fill `#40FFFFFF`, stroke
  `#C0FFFFFF`; box checked: fill `#FFC8D98A`, glyph `#FF1E2A10`; pointer-over: fill `#60FFFFFF`.
- ComboBox (closed): background `#40FFFFFF`, foreground `#FFFFFFFF`, border `#80FFFFFF`, drop-down
  glyph `#FFFFFFFF`; pointer-over: background `#60FFFFFF`. The opened popup list may keep the
  theme's default look.
- Toggle geometry stays as `SmallToggle` sets it (11 px font, 22 px tall, padding 6,1).

## Context to read
- `Editor\Ui\EditorWindow.cs`: `BuildViewStrip`, `OverlayLabel`, `SmallToggle`, `ShowWireframe`,
  the constructor lines that call `Host.AddControls(...)`.
- `Editor\Ui\EditorWindow.Palettes.cs`: `BuildViewTopRow`, `SnapStepSetting`, `ApplySnap`,
  `BuildPaletteStrip` (the tabs above the viewport, untouched).
- `Editor\Viewport\BuildingViewportHost.cs`: `AddControls`, `ControlsHeightShare`.
- `Editor\Tests\UiSmokeTests.cs`: `CheckToggles` (the ViewStrip / ViewTopRow assertions and the
  snap assertions), `CheckLayout` (the `CheckNamedBounds` / `CheckNoClippedTextOrButton` calls that
  name ViewStrip and ViewTopRow), `Find<T>`, `ForceLayout`. The smoke session is headless with real
  Skia drawing; captures land in the output directory you pass.
- `Editor\Ui\EditorControls.cs`: the launcher-derived palette used elsewhere.
- `README.md` around lines 99-106 (the view controls paragraph).

## Files and ownership
May change: `Editor\Ui\EditorWindow.cs`, `Editor\Ui\EditorWindow.Palettes.cs`,
`Editor\Viewport\BuildingViewportHost.cs`, `Editor\Tests\UiSmokeTests.cs`, `README.md`.
May create: `Editor\Ui\OverlayTheme.cs` (the one place that applies the overlay scheme to a card),
`docs\agent-work\ui-rounds\UI-R5-report.md`, `test-work\` (your smoke output; leave it in place).
Must not change: everything else, in particular `Editor\Viewport\BuildingViewport*.cs`,
`Editor\Viewport\Shaders.cs`, `Editor\Ui\ToolState*.cs`, `Editor\Formats`, `Editor\Sources`,
`Editor\Tests\*` other than `UiSmokeTests.cs`, `App\`, both `.csproj` files and both
`packages.lock.json`, `build.ps1`, `status.md`, `docs\` other than your report.
Never: delete anything, add packages, touch files outside the working directory.

## Implementation freedom
The technical risk is that the Fluent theme's control themes set their template parts' brushes in
state styles (for example the ToggleButton's `ContentPresenter#PART_ContentPresenter` gets new
Background / Foreground values on `:checked`, `:pointerover`, `:pressed`, `:disabled`), so a local
`Background` / `Foreground` on the control itself only colours the normal state, which is exactly
why the disabled Underground toggle looks washed out today. Two mechanisms work; pick one and
prove it on one toggle first (milestone 1):

1. Resource overrides scoped to the card: the Fluent control themes resolve their colours through
   DynamicResource keys, and a `ResourceDictionary` on the card (`card.Resources[...]`) shadows
   them for the whole card subtree. Candidate keys (verify each with
   `Application.Current!.TryGetResource(key, ThemeVariant.Light, out _)` in a temporary check, and
   drop the ones that do not resolve): `ToggleButtonBackground`, `ToggleButtonBackgroundPointerOver`,
   `ToggleButtonBackgroundPressed`, `ToggleButtonBackgroundDisabled`, `ToggleButtonBackgroundChecked`,
   `ToggleButtonBackgroundCheckedPointerOver`, `ToggleButtonBackgroundCheckedPressed`,
   `ToggleButtonBackgroundCheckedDisabled`, the same eight with `Foreground` and with `BorderBrush`;
   `CheckBoxForegroundUnchecked` (+ `PointerOver`, `Pressed`, `Disabled`), `CheckBoxForegroundChecked`
   (+ the same three), `CheckBoxCheckBackgroundFillUnchecked` (+ three),
   `CheckBoxCheckBackgroundStrokeUnchecked` (+ three), `CheckBoxCheckBackgroundFillChecked` (+ three),
   `CheckBoxCheckGlyphForegroundChecked` (+ three); `ComboBoxBackground` (+ `PointerOver`, `Pressed`,
   `Disabled`), `ComboBoxForeground` (+ three), `ComboBoxBorderBrush` (+ three),
   `ComboBoxDropDownGlyphForeground` (+ three).
2. Styles attached to the card (`card.Styles.Add(new Style(...))`) whose selectors reach into the
   templates, for example
   `x => x.OfType<ToggleButton>().Class("overlay").Class(":checked").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter")`
   with setters for `Background`, `Foreground`, `BorderBrush`; styles from the logical tree outrank
   the control theme's own setters. Do not guess template part names: list them once at runtime
   with `control.GetVisualDescendants()` (`Avalonia.VisualTree`) after `ForceLayout` in the smoke
   session (a temporary Console.WriteLine you remove again), then write the selectors.

Either way the scheme lives in `Editor\Ui\OverlayTheme.cs` (`internal static class OverlayTheme`
with one method that takes the card `Border`) and both cards call it. The captions and the readout
become plain `TextBlock`s with white foreground; `OverlayLabel` can go away. Keep `SmallToggle` for
the geometry. Layout inside the cards, spacing details and how you structure the helper are yours.

## Verification (run by the worker; Fable reruns the main command once)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
- `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` -> "Build succeeded", 0 errors, no new warnings.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` -> last line "59/59 checks, 0 failed, 0 skipped", exit 0.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` -> "32/32 checks, 0 failed, 0 skipped", exit 0; `test-work\ui-smoke\building-editor.png` and `building-editor-1100x700.png` exist.
Required test cases: the `ui.toggles` card assertions of UI-R5-E (both cards, the alpha window, the
height bound), the existing wire / grid / labels / cut / snap assertions still passing, `ui.layout`
still checking both cards' bounds and clipping at 1500x950 and 1100x700.
Allow rules needed: PowerShell(dotnet:*), PowerShell(Get-ChildItem:*), PowerShell(Get-Content:*),
PowerShell(Select-String:*), PowerShell(Test-Path:*), PowerShell(New-Item:*),
PowerShell(Copy-Item:*), PowerShell(Get-Item:*), PowerShell(Measure-Object:*).

## Budget, checkpoint and stop rules
Turn budget 120. Milestones: (1) the chosen theming mechanism proven on the Wireframe toggle (the
unchecked, checked and disabled looks differ from the theme's defaults in the capture); (2) both
cards built and themed, `ControlsHeightShare` and the clamp changed; (3) `UiSmokeTests.cs` updated
and both suites green; (4) README sentence and the report. Never write more than about 250 lines of
code in one response: write a file in parts (Write, then Edit appends of at most ~200 lines). Do
not deliberate the whole task in one go; take the first milestone as a small concrete step. If the
state styling cannot be made to take effect within about 40 turns, stop and report which
mechanism you tried, how you verified it did not apply, and the exact resource keys or template
part names you found.
Continue the in-scope test, code and fix loop autonomously. Report missing contracts, unsafe
conflicts, unavailable environment or repeated failures instead of inventing requirements. No
nested agents, no permission changes, no commits, merges or deploys.

## Required return
The report from the role prompt: STATUS, task and workspace, changed paths and behaviour, each
verification command with exit status and result, outstanding risks and decisions for Fable
(name the theming mechanism you used and the keys or part names it relies on), resume checkpoint
if unfinished. Write it to the report path and repeat it in your reply. Only Fable accepts.
