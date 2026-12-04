# UI-R5 — Overlay restyle of the floating view controls

## STATUS

`ready_for_review`

## Task / workspace

- Task: **UI-R5** — restyle the floating view controls over the 3D view of `EditorWindow` into
  compact translucent black cards whose controls read clearly in every state, with the left card
  about a third of the view's height.
- Workspace: `C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor`
- User feedback driving the change: "The slider has to be much smaller and give it a transparent
  black background. The buttons in the top right are completely unreadable, use better colour schemes."

## Changed paths and behaviour

- `Editor\Viewport\BuildingViewportHost.cs` — `ControlsHeightShare` 0.6 → **0.32**; the fitted
  height clamp 180..560 → **150..320** px. `AddControls(..., fitHeight: true)` now fits the panel to
  `Clamp(Bounds.Height * 0.32, 150, 320)` (UI-R5-A).
- `Editor\Ui\OverlayTheme.cs` (**new**) — the shared overlay scheme. `OverlayTheme.Apply(Border card)`
  sets `Background = #A0000000`, `CornerRadius = 4`, then shadows the Fluent control-theme state
  brushes in `card.Resources` (see "Decisions" below) for ToggleButton / CheckBox / ComboBox across
  every state (normal, PointerOver, Pressed, Disabled, Checked and the Checked+ combinations).
- `Editor\Ui\EditorWindow.cs` — `BuildViewStrip()` rewritten: a plain white 11 px "Cut" caption and
  `CutValue` readout (pills removed), the vertical slider, and the Grid/Labels toggles in a grid,
  all wrapped in a `Border` named **ViewStrip** (`Background #A0000000`, CornerRadius 4, Padding 6,
  Margin (10,8,0,0), Left/Top, MinWidth 52), then `OverlayTheme.Apply(card)` (UI-R5-B). The
  `OverlayLabel` helper was removed.
- `Editor\Ui\EditorWindow.Palettes.cs` — `BuildViewTopRow()` rewritten: the Snap checkbox (plain white
  text, pill removed), the SnapBox combo, the Underground and Wireframe toggles in one row
  (`Spacing = 6`), wrapped in a `Border` named **ViewTopRow** (`Background #A0000000`, CornerRadius 4,
  Padding (6,4), Margin (0,8,10,0), Right/Top), then `OverlayTheme.Apply(card)` (UI-R5-C).
- `Editor\Tests\UiSmokeTests.cs` — `CheckToggles` now finds both cards via `Find<Border>`, asserts the
  overlay-card background (`CheckOverlayCard`: solid black R=G=B=0 with alpha 96..224) and the left
  card's fitted height (`>= 150` and `<= host.Height * 0.35 + 1`); `CheckLayout` finds the cards via
  `Find<Border>` (UI-R5-E). A temporary ComboBox pixel-sampling diagnostic was removed after it proved
  the hover state correct.
- `README.md` — the view-controls paragraph now says the controls sit on compact translucent black
  cards with a shared overlay scheme, and the left card is about a third of the view's height.

## Verification

| Command | Exit | Result |
| --- | --- | --- |
| `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` | 0 | Build succeeded, 0 warnings, 0 errors |
| `dotnet App\bin\Debug\net8.0\win-x64\buildingEditor.dll --self-test` | 0 | 59/59 checks, 0 failed, 0 skipped |
| `dotnet App\bin\Debug\net8.0\win-x64\buildingEditor.dll --ui-smoke-test test-work\ui-smoke` | 0 | 32/32 checks, 0 failed, 0 skipped |

The smoke test renders with real Skia and captures frames, so `ui.toggles` (card background solid
black, alpha in range, left card height) and `ui.layout` (no clipped text/button) are verified
against actual pixels, not just the logical tree.

## Decisions / risks

- **Theming mechanism** (mechanism 1 of the brief, the resource-override approach): Fluent control
  themes resolve their state brushes through `DynamicResource`, so `OverlayTheme.Apply` shadows the
  resource keys **scoped to the card's own `ResourceDictionary`** (`card.Resources[key] = brush`).
  This wins for the whole card subtree in every state, including the disabled Underground toggle —
  the case a plain `Background`/`Foreground` on the control cannot reach. Verified by sampling the
  rendered frame: the Wireframe toggle resolved the unchecked `ToggleButtonBackground` to
  `#40ffffff`, its checked ContentPresenter to background `#ffc8d98a` / foreground `#ff1e2a10`, and
  the disabled Underground toggle to background `#26ffffff` / foreground `#80ffffff`, over the theme
  defaults.
- **Key names used** (all prefixed into the card's resources): `ToggleButton{Background,Foreground,BorderBrush}` ×
  {`""`, `PointerOver`, `Pressed`, `Disabled`, `Checked`, `CheckedPointerOver`, `CheckedPressed`,
  `CheckedDisabled`}; `CheckBoxForeground` × {`Unchecked`, `Checked`}{`""`, `PointerOver`, `Pressed`,
  `Disabled`}; `CheckBoxCheckBackground{Fill,Stroke}` and `CheckBoxCheckGlyphForeground` for the same
  states; `ComboBox{Background,Foreground,BorderBrush,DropDownGlyphForeground}` × {`""`, `PointerOver`,
  `Pressed`, `Disabled`}.
- **Palette** (overlay, on black): unchecked toggles / closed combo are translucent white
  (`#40ffffff`, `#60ffffff` hover, `#70ffffff` pressed), white text/check glyphs; checked toggles and
  the checked box use the accent `#ffc8d98a` with dark `#ff1e2a10` text so they stay readable on the
  black card and never turn the Fluent accent blue.
- **Risk — ComboBox focus ring**: the theme's `HighlightBackground` (accent `#ff0078d7`) is a
  keyboard-focus-only visual. Pixel sampling confirmed it is `IsVisible = false` on hover and the
  combo shows my `#60ffffff` hover fill instead; it does surface if the combo is given keyboard
  focus via Tab. The brief does not specify a focus state for the combo, so this is left as the
  theme default and noted for Fable as a possible follow-up if focus styling is wanted.
- **Risk — `$UNDERGROUND_MESH_WORKSHOP`**: the Underground toggle is disabled (and its disabled
  palette shown) until the document declares that directive; the restyled disabled state was
  verified directly, not through a shipped-document fixture.
- No new warnings; no dependencies added; only the paths above were touched.

## Resume checkpoint

Complete. All six criteria (UI-R5-A..F) are met: fit share 0.32/clamp 150..320, ViewStrip card,
ViewTopRow card, overlay scheme in every state, smoke assertions via `Find<Border>`, clean build and
green suites, README updated, and this report written. Awaiting Fable acceptance.
