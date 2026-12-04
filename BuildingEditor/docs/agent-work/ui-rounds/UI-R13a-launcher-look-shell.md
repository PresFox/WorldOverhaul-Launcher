# UI-R13a: the editor's shell, panels and dialogs in the launcher's look

## Assignment
Executor: Claude subagent (Opus), 2026-09-23 19:35.
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
(edits are accepted only here).
Baseline: no Git. The tree is as UI-R9c left it (published 19:09: Debug build 0 warnings,
`--self-test` 63/63, `--ui-smoke-test` 37/37), plus Fable's staging for this round:
- `Editor\Ui\EditorTheme.cs` — the launcher's design tokens (read it first; it is the contract of
  this round: members may be ADDED, never renamed or removed).
- `Editor\assets\icons\brand\worldoverhaullogo.png` (256 x 256, transparent) and
  `Editor\assets\icons\brand\world-overhaul-icon.ico`, both included by the csproj
  (`avares://WorldOverhaul.BuildingEditor/assets/icons/brand/...`).
- `OverlayTheme`'s card colour is already `EditorTheme.OverlayCard`, and the smoke test's
  `CheckOverlayCard` compares against it.
A second subagent, UI-R13b, restyles the floating cards over the 3D view, the image buttons, the
palette row and the viewport labels at the same time in a COPY of the tree; its four files are
off limits here (see Files and ownership).
Report path: docs\agent-work\ui-rounds\UI-R13a-report.md

## The user's request (2026-09-23 19:25, with a screenshot of the launcher)
"Can you make the overall look of the buildingeditor match the worldoverhaul gui?"
The launcher (`WorldOverhaul\src\GuiInjector`, Avalonia 11.3.21, code-built): a 200 px charcoal
sidebar (#272B28) with the WorldOverhaul logo on top and nav buttons in muted cream; a cream
content area (#EFE8D8) with cream cards (#F8F3E8, 1 px #CEC4AD) and Segoe UI 14 dark text
(#302D26); page headings at 26; a Georgia display heading on the dark hero; a dark-red PLAY
button (#9C352A / #FFF0D6) in a cream footer with a 1 px top line. The launcher's source is the
authority for every value: read `src\GuiInjector\InjectorApp.axaml` (app styles), `MainWindow.cs`
(shell, sidebar, footer, the `Text` / `Panel` / `ActionButton` helpers), `InfrastructurePage.cs`,
`InfrastructureEditorPage.cs`, `RoadLayoutEditor.cs` and `WorkshopPage.cs` (cards, chips, tabs,
buttons, inputs, choice toggles). GuiInjector is read-only.

The editor today: a white Fluent window; the tool bar is a white row with the title
"WorldOverhaul Building Editor" (20 SemiBold #353D30), Undo / Redo image buttons and a grey
Fluent Save button; the side panel (420 px) is white with Fluent controls; the Outline is a plain
ListBox; the Problems dock is a beige card; the status bar is a plain row. Only
`EditorControls.Card` / `Button` already use the launcher's colours.

## Two hosts, one look
The editor window runs standalone (`App\EditorApp.cs`: FluentTheme light, no app styles) and
inside the launcher, where `InjectorApp.axaml`'s styles apply to it (Window background /
foreground / Segoe UI 14, Button padding 12,9 radius 2, classes nav / play / muted / heading /
panel). Rule: everything the editor needs is set by the editor itself, so both hosts render the
same:
- new `EditorTheme.Apply(Window window)`: sets the window's `Background` (WindowBackground),
  `Foreground` (Text), `FontFamily` (BodyFont), `FontSize` (BodyFontSize) and `Icon` (the ico
  asset), and adds the editor's window-level `Styles` (code-built `Style` objects with class
  selectors; no AXAML, the editor is code-built). Every editor window calls it: `EditorWindow`,
  `MenuWindow`, `OpenBuildingDialog`, the unsaved-changes dialog.
- `EditorApp.Initialize` additionally adds the code-built equivalent of the launcher's app styles
  (Window, Button, TextBlock.muted, TextBlock.heading, Border.panel with the same values) so
  Fluent-default surfaces standalone (popups, flyouts, tool tips, the file dialogs' owner) look
  right too. Inside the launcher those styles already exist; the window-level values win anyway.

## Done when
- UI-R13a-A Tool bar band: the top row is a `Border` named `ToolBar` with `Band` background,
  52 px tall: the logo (`Image`, the brand PNG, 34 px tall, Stretch Uniform, 12 px left margin,
  automation name "World Overhaul") then "Building Editor" in `DisplayFont` 22 `HeroText`
  (vertically centred; drop the old 20 SemiBold title); Undo / Redo stay exactly where they are
  (flush with the view's right edge, `ui.layout` asserts it); Save becomes an accent button at
  the far right with a 12 px margin (`Accent` bg, `AccentText` fg, SemiBold 14, Padding 18x6,
  CornerRadius 2, hover `AccentHover`, pressed `Accent`; disabled: the same colours at 45 %
  opacity, or the Fluent disabled keys shadowed to 45 % alpha versions) — the control names
  `SaveButton`, `UndoButton`, `RedoButton` stay.
- UI-R13a-B Status bar: a `Border` named `StatusBar`: `Panel` background, 1 px `PanelBorder` top
  line, the path text 12 `Text`, the right-hand renderer string 12 `TextMuted`; same height as
  now; contents unchanged.
- UI-R13a-C Side panel: the `SidePanel` grid gets `WindowBackground`; a 1 px `PanelBorder` line
  separates the 3D view from the panel; each mode panel (Building = Outline over the Inspector,
  Meshes, Text, Roads) and the Problems dock sit in `Panel` cards (1 px `PanelBorder`, radius 3,
  8 px inner padding, 8 px gaps); keep the row proportions, the splitter behaviour (splitter 4 px
  `PanelBorder`) and every control name. Inputs everywhere in the panel (OutlineSearch, every
  TextBox / ComboBox / NumericUpDown of the Inspector, Meshes and Roads): `Input` bg, 1 px
  `InputBorder`, focus border `InputFocus`, text `Text` — shadow the Fluent `TextControl*` /
  `ComboBox*` / `NumericUpDown*` resource keys in the card's `Resources` the way `OverlayTheme`
  does, and verify the keys took effect by reading pixels of the headless screenshots (a key the
  template does not read changes nothing; find the ones it does).
- UI-R13a-D Outline: list background `Panel`; category header rows: `SectionHeader` band across
  the row, 13 SemiBold `TextStrong`; directive rows 13 `Text`, values `TextMuted`, the required
  star `Accent`; hover `ButtonHover`; the selected row `TabSelected` background with
  `TabSelectedText` text (shadow the ListBoxItem state resources; the selection must be visible:
  select a row headless and read the pixel at its centre). Add… = dark button, Remove = danger
  button (section K).
- UI-R13a-E Inspector: labels 12 `Text`, captions 11 `TextMuted`, inputs as C; the mode card
  (`ModeCardHost`) keeps `EditorControls.Card(title)` (its `Dark` title bar is the launcher's);
  action buttons by role (K).
- UI-R13a-F Problems: header "Problems (n)" 13 SemiBold `TextStrong`; error rows in a `Warning`
  box with 1 px `WarningBorder` and `DangerText` message text; warning rows plain on `Panel` with
  `Text`; info rows `TextMuted`; keep the icons and the click-selects behaviour.
- UI-R13a-G Text panel (Edit ini): the TextBox `MonoFont` 12, `Input` bg, `InputBorder`, focus
  `InputFocus`.
- UI-R13a-H Meshes and Roads panels: buttons through the EditorControls helpers by role
  (destructive = danger, the panel's main action = dark, the rest standard); lists as D.
- UI-R13a-I Menu window: `EditorTheme.Apply`; the three cards `Panel` / `PanelBorder` with
  `Dark` title bars (EditorControls.Card); "Save building" accent; the WorldOverhaul / Native
  radios become the launcher's choice toggles (active `Dark` bg / `DarkText`; inactive `Choice` /
  `ChoiceText` / 1 px `ChoiceBorder`, hover `ChoiceHover`) with the SAME control names and
  behaviour (`ui.menu` and `ui.keys` assert them); disabled entries keep their tooltip; Quit
  standard.
- UI-R13a-J Open dialog and the unsaved-changes dialog: `Apply`; the four source buttons as a tab
  strip (a `Tab` strip with 1 px `TabBorder`, 6 px padding; selected `TabSelected` /
  `TabSelectedText`, unselected `Tab` / `TextStrong`); the list as D; Open = accent, Cancel
  standard; unsaved: Save accent, Discard danger, Cancel standard. Control names unchanged
  (`ui.open.dialog`, `ui.close` assert them).
- UI-R13a-K EditorControls: add `PrimaryButton(text, onClick)` (Accent), `DarkButton` (Dark),
  `DangerButton` (Danger), `ChoiceToggle(text, initial, onChanged)` (the launcher's active /
  inactive look) and `Restyle(Control)` (shadows the Fluent input keys for a TextBox / ComboBox /
  NumericUpDown / ListBox subtree) so every panel uses one code path; `Button` gains hover /
  pressed (`ButtonHover` / `ButtonPressed`) by shadowing `ButtonBackgroundPointerOver` /
  `ButtonBackgroundPressed` and the matching foreground / border keys in the control's own
  `Resources`; `Card` keeps its look. Every new colour comes from `EditorTheme`.
- UI-R13a-L Tests (`Editor\Tests\UiSmokeTests.cs`): a new `ui.theme` check, `TotalChecks` 38:
  at 1500x950 the window's Background equals WindowBackground's colour, FontFamily name
  "Segoe UI", FontSize 14, `Icon` not null; `ToolBar` background == Band; `StatusBar` background
  == Panel; `SidePanel` background == WindowBackground; `SaveButton` shows the accent (after a
  headless edit dirties the building, or by asserting the brushes the helper set); the Menu
  window and the Open dialog (opened headless as `ui.menu` / `ui.open.dialog` do) have
  WindowBackground; in the headless screenshot of the default window the pixel at the centre of
  the tool bar band is Band's colour (±3 per channel) and a pixel 12 px inside the Problems card
  is Panel's (±3). Every existing check stays green: update assertions that encode the old title
  text or old colours, never delete a check.
- UI-R13a-M README: the look paragraph — the launcher's tokens in `EditorTheme`, both hosts,
  the areas above.
- UI-R13a-N Verification ONCE at the end (three commands below); fix; rerun only what failed;
  then the report.

## Files and ownership
May change: `Editor\Ui\EditorTheme.cs` (add members only), `Editor\Ui\EditorControls.cs`,
`Editor\Ui\EditorWindow.cs`, `Editor\Ui\EditorWindow.Panels.cs`, `EditorWindow.Outline.cs`,
`EditorWindow.Inspector.cs`, `EditorWindow.Problems.cs`, `EditorWindow.Text.cs`,
`EditorWindow.Mesh.cs`, `EditorWindow.Roads.cs`, `EditorWindow.Underground.cs`,
`Editor\Ui\InspectorField.cs`, `Editor\Ui\MenuWindow.cs`, `Editor\Ui\OpenBuildingDialog.cs`,
`App\EditorApp.cs`, `Editor\Tests\UiSmokeTests.cs`, `README.md`; may create the report.
OFF LIMITS (UI-R13b's files): `Editor\Ui\OverlayTheme.cs`, `Editor\Ui\ImageButtons.cs`,
`Editor\Ui\EditorWindow.Palettes.cs`, `Editor\Viewport\ViewportOverlay.cs` — never edit them,
not even to fix a build error (report it instead); their APIs stay as they are. Also untouched:
the csproj, the assets, `src\GuiInjector`, the game, the launcher, `build.ps1`, the editor exe
interactively (Fable publishes and takes the captures). No new packages. No restructuring
beyond what the look needs; every named control keeps its name.

## Verification (run ONCE at the end, from the working directory, PowerShell 7)
- `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` — 0 errors, no new warnings.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` — "63/63 checks, 0 failed, 0 skipped" (one `plaza.obj: FAIL` line inside a passing check is a known stale sample).
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` — "38/38 checks, 0 failed, 0 skipped"; look at `test-work\ui-smoke\building-editor*.png` yourself (read the PNGs) before reporting.

## Required return
The report at the report path and as the final answer: STATUS, changed paths with behaviour,
the Fluent resource keys you shadowed (per control type), the three commands with exit status
and result, what you saw in the screenshots, risks for Fable.
