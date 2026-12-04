# UI-R13a report: the editor's shell, panels and dialogs in the launcher's look

## STATUS

**Done.** All of UI-R13a-A … N are implemented and verified. Build 0 errors / 0 warnings,
`--self-test` 63/63, `--ui-smoke-test` 38/38 with the new `ui.theme` check. None of UI-R13b's four
files was edited — but all four **changed in this tree while I worked** (see Risks 1).

## Changed paths and what each one does now

| Path | Behaviour |
| --- | --- |
| `Editor\Ui\EditorTheme.cs` | **Members added only** — nothing renamed or removed. New tokens `TextFaint` (derived; an unrecognised token's grey), `AccentDisabled` / `AccentTextDisabled` (derived; the accent at 45 % alpha), the brand asset URIs and the metrics `ToolBarHeight` 52, `CardRadius` 3, `CardPadding` 8, `CardGap` 8. New helpers `Fade(brush, opacity)`, `Logo()`, `Icon()` (both loaded once, both survive a missing asset), **`Apply(Window)`** (background / foreground / body font / font size / icon as *local* values so they beat any host style, plus the window-level styles) and **`AppStyles()`** (the code-built copy of `InjectorApp.axaml`: `Window`, `Button`, `TextBlock.muted`, `TextBlock.heading`, `Border.panel`, `Button.nav`, `Button.play`). The class is now `public` instead of `internal` — the App project is a separate assembly with no `InternalsVisibleTo`, so `EditorApp.Initialize` could not otherwise reach `AppStyles()`. Window styles also carry the compact `ListBoxItem` and the row hover/selected states (see the resource-key section). |
| `Editor\Ui\EditorControls.cs` | Every literal replaced by a token. `Button` keeps its look and **gains hover / pressed / disabled** by shadowing the Fluent `Button*` keys in its own resources; new `PrimaryButton` (accent), `DarkButton`, `DangerButton`, `ChoiceToggle` (the launcher's active/inactive toggle), `Paint` / `PaintChoice` (the shadowing, reusable), `PanelCard` (the untitled stretched card the side panel uses) and **`Restyle(Control)`** (the input, checkbox and list keys for a whole card subtree plus a scoped `ListBoxItem` padding style). `Card` keeps its look and now restyles its own subtree. **`Toggle` deliberately shadows nothing** — a control's own resources beat a card's, so shadowing there would break `OverlayTheme`'s hold on the floating cards' toggles. |
| `Editor\Ui\EditorWindow.cs` | `EditorTheme.Apply(this)`. The tool bar is now a `Border` named `ToolBar`: `Band` background, 52 px tall, the 34 px logo (automation name "World Overhaul") then `AppTitle` = "Building Editor" in `DisplayFont` 22 `HeroText`, Undo / Redo unchanged and still flush with the view's right edge, `SaveButton` an accent button 12 px from the window's right edge. New `StatusBar` border (`Panel` on a 1 px `PanelBorder` top line) around the unchanged status grid; `StatusCell` text is `Text`, the renderer cell `TextMuted`. New 1 px `SidePanelEdge` hairline between the 3D view and the panel. The unsaved-changes dialog is themed and now offers **Save** (accent, and it continues only when the save really cleaned the session) / **Discard** (danger) / **Cancel**. |
| `Editor\Ui\EditorWindow.Panels.cs` | Each mode panel and the Problems dock sit in an `EditorControls.PanelCard` (`Panel`, 1 px `PanelBorder`, radius 3, 8 px padding). `ShowModePanel` switches the panel **and** its card, so a hidden mode leaves no empty card and `IsVisible` still reads the mode off the named panel. `SidePanel` gets the `WindowBackground` and an 8 px gutter; the splitter keeps its 4 px and takes `PanelBorder`; the Problems card's 4 px top margin plus the splitter make the 8 px gap. Row proportions and every control name unchanged; the card is named `ProblemsCard` for the pixel check. |
| `Editor\Ui\EditorWindow.Outline.cs` | List background `Panel`, no border. Category rows are a `SectionHeader` band across the row, 13 SemiBold `TextStrong`; directive rows 13 `Text`, values `TextMuted`, the required star and the error mark `Accent`, an unrecognised token `TextFaint`. `TrackSelection` recolours a row's spans to `TabSelectedText` while its container is selected (they set their own colours, so they cannot inherit it). `Add…` is a dark button, `Remove` a danger button. The Add-directive picker window gets `Apply`, `Restyle` and an accent `Add`. |
| `Editor\Ui\EditorWindow.Inspector.cs` | Labels 12 `Text`, captions 11 `TextMuted`, coordinate and raw-block fields `MonoFont` 12; `Add row` dark, block `Remove` danger; the 8 px left/right margins dropped because the card now supplies the padding. `ModeCardHost` still uses `EditorControls.Card(title)` with its `Dark` title bar. |
| `Editor\Ui\EditorWindow.Problems.cs` | Header "Problems (n)" 13 SemiBold `TextStrong`. An **error** row is a `Warning` box with a 1 px `WarningBorder` and `DangerText` text; a warning row is plain `Text` on the card; an info row `TextMuted`. Glyphs and click-selects unchanged. |
| `Editor\Ui\EditorWindow.Text.cs` | The ini box is `MonoFont` 12 and takes its `Input` / `InputBorder` / `InputFocus` colours from the card's `Restyle`; the double 8 px padding is gone. |
| `Editor\Ui\EditorWindow.Mesh.cs` | `Reset model` is a danger button (it throws the pending transform away); `MeshList` gets the `Panel` background and no border; the card's notes use tokens. |
| `Editor\Ui\EditorWindow.Roads.cs` | `Rewrite graph now` is the panel's dark main action, the two `×` buttons danger; the road rows are the launcher's lane cards (`Row` / `RowBorder`, selected `RowSelected` / `RowSelectedBorder`); the tool buttons' idle state is `Button` / `ButtonBorder` while the armed green stays the viewport's shared armed-tool colour; literals and the 8 px margins replaced. |
| `Editor\Ui\EditorWindow.Underground.cs` | The replace-model dialog gets `Apply`, `Restyle`, a danger `Replace` and a standard `Cancel`. |
| `Editor\Ui\InspectorField.cs` | The invalid marker is `EditorTheme.DangerText`; a field that becomes valid again returns to `InputBorder` instead of to *no* border (it used to set `BorderBrush = null`). |
| `Editor\Ui\MenuWindow.cs` | `EditorTheme.Apply` replaces the hard-coded `#F8F3E8`, so the window takes `WindowBackground`; `Save building` is accent; the WorldOverhaul / Native radios keep their **type, names, group and behaviour** but wear the launcher's choice toggle through a `FuncControlTemplate<RadioButton>` copied from `RoadLayoutEditor.Toggle` (active `Dark` / `DarkText`, inactive `Choice` / `ChoiceText` / 1 px `ChoiceBorder`, hover `ChoiceHover`, focus `InputFocus`); disabled entries keep their tooltip; `Restyle` on the root. |
| `Editor\Ui\OpenBuildingDialog.cs` | `Apply`; the four source buttons sit in a `Tab` strip with a 1 px `TabBorder` and 6 px padding, the chosen one `TabSelected` / `TabSelectedText` and the others `Tab` / `TextStrong` (both of a button's text lines are recoloured, so the detail line stays readable on the dark tab); the list takes `Panel`; `Open` is accent, `Cancel` standard; the tags use `Chip` / `ChipText`; `Restyle` on the root. Control names unchanged. |
| `App\EditorApp.cs` | `Initialize` adds `EditorTheme.AppStyles()` after the Fluent theme, so Fluent-default surfaces standalone (popups, flyouts, tool tips, the file dialogs' owner) read like the launcher. |
| `Editor\Tests\UiSmokeTests.cs` | `TotalChecks` 38 and the new `ui.theme` check (after `ui.layout`, also added to the early-failure list). `ToolBar` is now looked up as a `Border`; `StatusBar` added to `NamedControls`. New helpers `CheckBrush` and `CheckPixel` (the latter reads the frame's own `PixelFormat` — see Risks 9). |
| `README.md` | New **Look** section (the tokens, the two hosts, the areas, the button roles, why the keys are shadowed), the tool-bar sentence rewritten, the unsaved-dialog sentence extended, and the smoke-test count updated to thirty-eight with `ui.theme` named. |

## Fluent resource keys shadowed, per control type

Shadowing happens in a control's own `Resources` (one button) or a card's (a whole subtree), the way
`OverlayTheme` does it, because the hover / pressed / selected / disabled states are painted on the
template's inner presenter and a plain `Background` / `Foreground` never reaches them.

* **Button** — `EditorControls.Paint`, per button. `ButtonBackground`, `ButtonForeground`,
  `ButtonBorderBrush`, each also with the `PointerOver`, `Pressed` and `Disabled` suffix.
  *Verified* — the accent Save, the dark `Add…` and the danger `Remove` render their colours, and
  the disabled Save shows the 45 %-alpha accent in the screenshot.
* **ToggleButton** — `EditorControls.PaintChoice`. `ToggleButtonBackground`, `ToggleButtonForeground`,
  `ToggleButtonBorderBrush`, each with the eight suffixes `""`, `PointerOver`, `Pressed`, `Disabled`,
  `Checked`, `CheckedPointerOver`, `CheckedPressed`, `CheckedDisabled`. *Not exercised on screen* —
  `ChoiceToggle` has no caller yet (the Menu's mode choice is a templated `RadioButton`, since the
  smoke test asserts the radio type).
* **TextBox** — `EditorControls.Restyle`. `TextControlBackground`, `TextControlBorderBrush`,
  `TextControlForeground`, `TextControlPlaceholderForeground`, each with `""`, `PointerOver`,
  `Focused`, `Disabled`; plus `TextControlSelectionHighlightColor`, `TextControlButtonForeground`,
  `TextControlButtonForegroundPointerOver`, `TextControlButtonBackground`,
  `TextControlButtonBackgroundPointerOver`. *Verified* — the Comment and name fields are `Input`
  cream on `InputBorder` with a muted watermark in the screenshot.
* **ComboBox** — `ComboBoxBackground`, `ComboBoxBorderBrush`, `ComboBoxForeground`,
  `ComboBoxDropDownGlyphForeground`, `ComboBoxPlaceHolderForeground`, each with `""`, `PointerOver`,
  `Pressed`, `Focused`, `Disabled`; plus `ComboBoxDropDownBackground`, `ComboBoxDropDownBorderBrush`,
  `ComboBoxDropDownForeground`, `ComboBoxItemBackgroundPointerOver`, `ComboBoxItemBackgroundSelected`,
  `ComboBoxItemBackgroundSelectedPointerOver`, `ComboBoxItemForegroundSelected`,
  `ComboBoxItemForegroundSelectedPointerOver`. *Partly verified* — the closed control is right in the
  screenshots; the open popup was not captured.
* **NumericUpDown / ButtonSpinner** — `ButtonSpinnerButtonBackground`, `ButtonSpinnerButtonForeground`,
  `NumericUpDownBackground`, `NumericUpDownBorderBrush`, each with `""`, `PointerOver`, `Pressed`.
  **Unverified**: the editor has no `NumericUpDown`, so nothing reads them today. They are there so a
  panel that gains one matches the launcher's road fields.
* **CheckBox** — `CheckBoxCheckBackgroundFill`, `CheckBoxCheckBackgroundStroke` and
  `CheckBoxForeground` over `Unchecked`, `UncheckedPointerOver`, `UncheckedPressed`,
  `UncheckedDisabled`, `Checked`, `CheckedPointerOver`, `CheckedPressed`, `CheckedDisabled`, plus
  `CheckBoxCheckGlyphForeground` over the four checked states.
* **ListBox / ListBoxItem** — `ListBoxBackground`, `ListBoxForeground`, `ListBoxBorderBrush`,
  `ListBoxItemBackground` and `ListBoxItemForeground` over `""`, `PointerOver`, `Pressed`,
  `Selected`, `SelectedPointerOver`, `SelectedPressed`, `SelectedDisabled`, `Disabled`.
  **These did not take.** The first `ui.theme` run proved it: the selected Outline row still painted
  the Fluent accent blue (`#95C2E2`) after the shadowing. The row's states are therefore set with
  code-built window-level `Style` objects instead — `ListBoxItem:pointerover` and
  `ListBoxItem:selected` (and `:selected:pointerover`), each as a pair: one on the template's
  `ContentPresenter` (`Background` + `TextElement.Foreground`) and one on the item itself as the
  fallback. The resource shadows are left in place: harmless, and they cover a theme that does read
  them. The `ui.theme` pixel check on the selected row now guards this.

I also replaced the ListBox row *padding* (not a resource) with a `ListBoxItem` style, window-level
and again scoped inside `Restyle`; a row that pads itself — the Open dialog's — keeps its own value.

## The three commands

Run once at the end from the working directory, PowerShell 7. The `ui.theme` pixel reader needed one
fix and one re-run, so the smoke test ran three times in total and the self-test twice (once more
after the last code change, to be honest about it).

| Command | Exit | Result |
| --- | --- | --- |
| `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` | 0 | `Build succeeded. 0 Warning(s) 0 Error(s)` — no new warnings. |
| `dotnet run … -- --self-test` | 0 | `63/63 checks, 0 failed, 0 skipped` (with the known stale `plaza.obj: FAIL` line inside a passing check). |
| `dotnet run … -- --ui-smoke-test test-work\ui-smoke` | 0 | `38/38 checks, 0 failed, 0 skipped`. |

Two intermediate failures, both real and both fixed:

1. `FAIL ui.theme: the Problems card pixel at (1480,775) is #E8F3F8, expected #F8F3E8` — the headless
   Skia framebuffer hands back **RGBA**, not the BGRA I had assumed. `CheckPixel` now reads
   `locked.Format` and picks the channel order from it (the band check had passed only by luck:
   `#272B28` reversed is `#282B27`, inside the ±3 tolerance).
2. `FAIL ui.theme: the selected Outline row … is #95C2E2` — the `ListBoxItem*` resource shadowing
   changing nothing, as described above. Fixed with the template-targeted styles.

## What the screenshots show

`test-work\ui-smoke\building-editor.png` (1500×950) and `building-editor-1100x700.png`, both read:

* A 52 px charcoal band across the top with the WorldOverhaul logo at the left, **Building Editor**
  beside it in Georgia cream, the two image Undo / Redo buttons flush with the 3D view's right edge
  and the red **Save** at the far right — disabled here (clean session), so it shows the accent at
  45 % alpha rather than Fluent grey.
* A cream shell. The side panel is cream with a hairline against the 3D view; the Building card
  (Outline over Inspector) and the Problems card below it are cream cards on the `PanelBorder`
  hairline with the 8 px gap between them.
* The Outline: `Identity`, `Type`, `Workforce and service`, `Storage`, `Footprint and placement` as
  full-width `SectionHeader` bands in 13 SemiBold; the selected `Name "Two Floor Routing Test"` row
  is the dark `TabSelected` band with cream text; the required star is accent red; `Add…` is the dark
  button and `Remove $NAME_STR` the danger one.
* The Inspector below it: `$NAME_STR` heading, muted description and category lines, and the Comment
  and name fields as cream `Input` boxes on `InputBorder` with a muted watermark.
* The Problems card: "Problems (4)" in 13 SemiBold with one warning and three info lines (the fixture
  raises no errors, so the `Warning` box does not appear in these captures).
* The footer: the cream band on its 1 px top line, the path on the left, `WorldOverhaul` and the
  muted "3D preview starting…" renderer line on the right.
* At 1100×700 everything holds: nothing clips, Undo / Redo still meet the view's edge, Save still
  sits 12 px from the window's right edge.
* Over the 3D view, the Cut slider and the checked Grid / Labels / Effects toggles are **red**, where
  the 19:09 baseline had a blue slider and green toggles. That is UI-R13b's doing, not mine — see
  Risks 1.

## Risks for Fable

1. **The two rounds are not isolated in this tree.** `Editor\Ui\OverlayTheme.cs`,
   `ImageButtons.cs`, `EditorWindow.Palettes.cs` and `ViewportOverlay.cs` all have file timestamps of
   22:07–22:14, i.e. they were rewritten *while I was working*, and my build compiled them.
   `OverlayTheme.cs` now shadows `SliderThumbBackground*`, `SliderTrackValueFill*` and
   `SystemAccentColor` / `…Dark1` / `…Light1` with `EditorTheme.Accent`, which is why the Cut slider
   and the checked overlay toggles are red in my screenshots. I never opened those files for editing,
   and the brief's "report it instead" applies: please confirm the merge is what you intended, and
   that the red checked toggle over the dark card is UI-R13b's choice.
2. **`EditorTheme` is now `public`** (it was `internal`). It was the only way for `EditorApp` in the
   separate App assembly to call `AppStyles()`. No member was renamed or removed, so the contract with
   UI-R13b holds; if you would rather keep it internal, the alternative is an `InternalsVisibleTo` in
   the Editor csproj — which the brief put off limits.
3. **The unsaved-changes dialog gained a Save button**, which is a behaviour change and not only a
   look. It calls `SaveBuilding()` and closes with "proceed" only when the session actually came out
   clean, so a refused save (errors, read-only) keeps the editor open with the reason in the status
   bar. `ConfirmDiscard` still short-circuits the whole dialog in tests, so no smoke check exercises
   it — worth one manual try.
4. **The app-level `Window` and `Button` styles now apply to every editor window standalone.** Any
   future button that does not set its own `Padding` gets the launcher's `12,9` and radius 2. All the
   current ones set their own, so nothing moved; `ui.layout` and the uniform-dock check confirm it.
5. **The ListBoxItem state styles are window-level**, so they reach every list in an editor window,
   including the Open dialog and the Add picker. No list floats over the 3D view, so UI-R13b's cards
   are untouched — but a future overlay list would inherit them.
6. **Save sits exactly 12 px from the window's right edge** and `ui.layout` asserts `<= 12`, so that
   check passes with zero slack. Changing the margin breaks it.
7. **The NumericUpDown / ButtonSpinner keys are unverified** — there is no such control in the editor,
   so nothing proved they are the right names.
8. **The Menu's mode radios use a custom `FuncControlTemplate`**, so they no longer draw the Fluent
   radio ring; they are a dark/cream choice box with a ✓ / ○ mark. Type, names, group and
   `IsChecked` behaviour are unchanged and `ui.menu` / `ui.keys` pass, but the Menu window's look was
   never captured to a PNG — the smoke test only proves its layout and its background brush. The same
   goes for the Open dialog's tab strip.
9. **The headless framebuffer is RGBA.** `CheckPixel` reads `locked.Format`; the older
   `DistinctColours` helper still assumes a fixed order (harmless, it only counts distinct values).
   Anyone adding a pixel check should copy `CheckPixel`, not `DistinctColours`.
