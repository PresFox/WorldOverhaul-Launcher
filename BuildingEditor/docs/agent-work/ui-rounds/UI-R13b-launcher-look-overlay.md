# UI-R13b: the floating cards, the mode dock, the palette row and the viewport labels in the launcher's look

## Assignment
Executor: Claude subagent (Sonnet), 2026-09-23 19:35.
Working directory: C:\Users\PresFox\AppData\Local\Temp\claude\C--Program-Files--x86--Steam-steamapps-common-SovietRepublic-Dev\6d951a85-cab7-4e82-a63e-9a5b79773a1c\scratchpad\ui13b\BuildingEditor
— a COPY of the editor tree; edits are accepted only there (Fable copies your four files back
into the real tree, where the UI-R13a subagent restyles everything else at the same time).
Baseline of the copy: UI-R9c (published 19:09; Debug build 0 warnings, `--self-test` 63/63,
`--ui-smoke-test` 37/37) plus Fable's staging: `Editor\Ui\EditorTheme.cs` (the launcher's design
tokens — read it first; never edit it), `OverlayTheme`'s card colour already
`EditorTheme.OverlayCard`, `CheckOverlayCard` in the smoke test comparing against it.
Report path: docs\agent-work\ui-rounds\UI-R13b-report.md (in the copy).

## The user's request (2026-09-23 19:25, with a screenshot of the launcher)
"Can you make the overall look of the buildingeditor match the worldoverhaul gui?" The launcher
uses a charcoal band (#272B28), cream panels (#F8F3E8), Segoe UI dark text, a dark-red accent
(#9C352A) for the primary actions and beige buttons (#DFD8C6 / #353D30 / #B4AD96). Your part is
what floats over the 3D view: the two control cards (ViewStrip: Cut slider, Grid / Labels /
Effects toggles; ViewTopRow: Snap checkbox, snap-step combo, Underground / Wireframe toggles),
the mode dock (Menu + eight image mode buttons), the palette row shown under the tool bar per
mode, and the labels the viewport overlay draws (mesh names, world labels, the HUD line).
Today the cards are translucent black with translucent-white controls and a green checked
colour; the palette buttons turn green when armed; the labels are white boxes with black text.

## Done when
- UI-R13b-A `Editor\Ui\OverlayTheme.cs` (`Apply(Border card)`): the card keeps
  `EditorTheme.OverlayCard` and radius 4. ToggleButton states (the eight Fluent suffixes as now):
  unchecked `EditorTheme.Button` / `ButtonText` / `ButtonBorder`; PointerOver `ButtonHover`;
  Pressed `ButtonPressed`; Disabled the same three at 50 % alpha (`#80DFD8C6`, `#80353D30`,
  `#80B4AD96`); Checked `Accent` / `AccentText` / border `AccentHover`; CheckedPointerOver
  `AccentHover`; CheckedPressed `Accent`; CheckedDisabled `Accent` at 50 % (`#809C352A`) with
  `AccentText` at 50 %. CheckBox: the label `BandTextBright` in every state; box fill unchecked
  `Input` with stroke `InputBorder` (PointerOver fill `ButtonHover`), checked fill `Accent` with
  stroke `AccentHover` and glyph `AccentText`; disabled states at 50 %. ComboBox (closed):
  `Input` bg, `Text` fg, `InputBorder`, glyph `Text`; PointerOver `ButtonHover`; Pressed
  `ButtonPressed`; Disabled at 50 %. Slider: shadow the keys the launcher uses for its cost
  slider (`SliderThumbBackground`, `SliderThumbBackgroundPointerOver`,
  `SliderThumbBackgroundPressed`, `SliderTrackValueFill`, `SliderTrackValueFillPointerOver`,
  `SliderTrackValueFillPressed` = `Accent`; `SystemAccentColor`, `SystemAccentColorDark1`,
  `SystemAccentColorLight1` = `AccentColor`) so the Cut slider shows the red accent. Define the
  50 % variants as new private brushes in OverlayTheme (parse the hex strings above); take every
  full colour from `EditorTheme`.
- UI-R13b-B `Editor\Ui\ImageButtons.cs`: Hover stays `#33FFFFFF`, Pressed stays `#22000000`;
  Checked overlay background `#669C352A` (the accent at 40 %) with border `EditorTheme.Accent`;
  when checked AND hovered the background is `#80B34334`. Keep the 2 px border and radius 4.
- UI-R13b-C `Editor\Ui\EditorWindow.Palettes.cs`: an armed palette button shows `Accent`
  background, `AccentText` foreground and a 2 px `AccentHover` border (replacing the green
  `#C8D98A` / `#7A8A3E`); inactive stays `Button` / `ButtonBorder` 1 px with `ButtonText`
  foreground; any other hard-coded colours in this file map to the nearest `EditorTheme` token;
  if the palette row has its own background, make it `Panel` with a 1 px `PanelBorder` bottom
  line. Behaviour, names and layout unchanged (the Snap checkbox's `TemplateApplied` centring
  stays).
- UI-R13b-D `Editor\Viewport\ViewportOverlay.cs`: labels get `#E6F8F3E8` background (Panel at
  90 %), `EditorTheme.TextStrong` text, a 1 px `CardBorder` border and radius 2, paddings as now;
  the larger HUD text block the same scheme; keep the pooling and placement code untouched.
- UI-R13b-E Verification ONCE at the end, from the copy (PowerShell 7, `Set-Location` first):
  `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` (0 errors, no new warnings);
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test --game-root "C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev"`
  (63/63; one `plaza.obj: FAIL` line inside a passing check is a known stale sample);
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
  (37/37). Fix what fails in your own files, rerun only the failing suite. Look at
  `test-work\ui-smoke\building-editor*.png` (read the PNGs) before reporting.

## Files and ownership
May change (in the copy only): `Editor\Ui\OverlayTheme.cs`, `Editor\Ui\ImageButtons.cs`,
`Editor\Ui\EditorWindow.Palettes.cs`, `Editor\Viewport\ViewportOverlay.cs`; may create the
report. Nothing else: not `EditorTheme.cs`, not the tests (if a test fails on a colour you
changed, report the assertion and stop), not `EditorWindow.cs` (the "Cut" label and the toggle
texts live there; they stay white, which reads fine on the charcoal card). Never touch the real
tree under Program Files, `src\GuiInjector`, the game, the launcher, `build.ps1` or the editor
exe interactively. No new packages.

## Required return
The report at the report path and as the final answer: STATUS, changed paths with behaviour,
the three commands with exit status and result, what you saw in the screenshots, risks for
Fable.
