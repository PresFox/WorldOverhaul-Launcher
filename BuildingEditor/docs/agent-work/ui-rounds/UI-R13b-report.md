# UI-R13b report: the floating cards, mode dock inputs, palette row and viewport labels in the launcher's look

## STATUS

Done. All four owned files restyled to the launcher's beige/dark-red look; build clean; both test
suites green from the copy; screenshots confirm the new look renders correctly.

## Changed paths and behaviour

- `Editor\Ui\OverlayTheme.cs` (rewritten). `Apply(Border card)` keeps `EditorTheme.OverlayCard` and
  radius 4 on the card. ToggleButton: unchecked = `Button`/`ButtonText`/`ButtonBorder`, PointerOver
  background `ButtonHover`, Pressed background `ButtonPressed`, Disabled = all three at 50 % (new
  private brushes `ButtonDisabledBg/Fg/Border`, parsed from the hexes the brief gave); Checked =
  `Accent`/`AccentText`/border `AccentHover`, CheckedPointerOver background `AccentHover`,
  CheckedPressed background `Accent`, CheckedDisabled = `Accent`/`AccentText` at 50 % with the
  border staying full-opacity `AccentHover` (a judgment call — see Risks). CheckBox: label
  `BandTextBright` in every enabled state, 50 % when disabled; box fill unchecked `Input`/
  `InputBorder` (PointerOver fill `ButtonHover`), checked fill `Accent`/stroke `AccentHover`/glyph
  `AccentText`; disabled states at 50 %. ComboBox (closed only): `Input`/`Text`/`InputBorder`/glyph
  `Text`, PointerOver/Pressed swap only the background (`ButtonHover`/`ButtonPressed`), Disabled at
  50 %. Slider: `SliderThumbBackground(PointerOver/Pressed)` and
  `SliderTrackValueFill(PointerOver/Pressed)` = `Accent`; `SystemAccentColor`,
  `SystemAccentColorDark1/Light1` = `EditorTheme.AccentColor` — this is what turns the Cut slider
  red. Every full-opacity colour is a direct `EditorTheme` reference, not a re-parsed hex.

- `Editor\Ui\ImageButtons.cs` (targeted edit). `Hover` (`#33FFFFFF`) and `Pressed` (`#22000000`)
  unchanged. `Checked` is now `#669C352A` (`EditorTheme.Accent` at 40 %) with border
  `EditorTheme.Accent` directly (was the green `#59C8D98A`/`#7A8A3E`). Added a new
  checked-and-hovered state, `#80B34334` (`EditorTheme.AccentHover` at 50 %), since the brief calls
  it out separately from plain Checked; `Wire`'s `Apply()` now checks `isChecked && over` before
  plain `isChecked`. Border thickness (2 px) and corner radius (4) untouched.

- `Editor\Ui\EditorWindow.Palettes.cs` (three targeted edits, behaviour/layout unchanged).
  `RefreshArmedHighlight`'s local `Apply`: armed = `EditorTheme.Accent` background,
  `EditorTheme.AccentText` foreground (new — the old code never set Foreground, it inherited
  whatever the Fluent default was), `EditorTheme.AccentHover` border at 2 px (was green
  `#C8D98A`/`#7A8A3E`); inactive = `EditorTheme.Button`/`ButtonText`/`ButtonBorder` at 1 px (was the
  same hexes hardcoded). `PaletteButton`'s initial state maps the same way. Removed the
  `Foreground = Brushes.White` hardcode from the `SnapEnabled` CheckBox constructor — it was a
  *local* value that permanently outranks the ControlTheme's `DynamicResource` setters no matter
  what `OverlayTheme.Apply` shadows on the card, so it was silently blocking UI-R13b-A's "label is
  `BandTextBright`" from ever taking effect (and would have kept blocking the disabled-state fade
  too). `_paletteRow` has no `Background` set in this file today, so the "if the palette row has its
  own background" clause doesn't apply — left alone, not invented.

- `Editor\Viewport\ViewportOverlay.cs` (rewritten). Every label (`_hud`, the per-mesh `_labels`,
  the world-anchored `_worldLabels`) keeps its original `Foreground` role, now `EditorTheme.TextStrong`,
  and drops the old translucent-white `Background`. `TextBlock` has no border or corner-radius
  property, and its own `Render` (and `Panel.Render`, which `Canvas` inherits) is `sealed` in this
  Avalonia version — confirmed by build error and by reflecting the shipped DLLs — so neither a
  `TextBlock` subclass nor a `Canvas`-level override can paint one. A `Border`-wrapped label was the
  other obvious option, but it breaks `UiSmokeTests.OverlayLabels`, which finds labels via
  `Canvas.Children.OfType<TextBlock>()` on direct children — a test I'm not allowed to touch. The
  fix: every label keeps a plain, un-wrapped `TextBlock` (so the test's filter and every existing
  `.Text =`/`.IsVisible =` line in `Update`/`UpdateWorldLabels` are untouched, byte-for-byte), paired
  with a same-sized `Border` sibling (new `NewCard()`/`SyncCard()` helpers) that paints
  `#E6F8F3E8` (`EditorTheme.Panel` at 90 %) fill, a 1 px `EditorTheme.CardBorder` stroke and 2 px
  radius. The card sits at `ZIndex = -1` so it always paints behind its label regardless of Canvas
  child order (so `_hud` stays `Children[0]`, preserving the test's HUD-exclusion check). `SyncCard`
  calls `label.Measure(...)` and reads `DesiredSize` explicitly so the card's size tracks the
  label's *current* text immediately, rather than lagging a frame behind Avalonia's deferred layout
  pass. This card-sync call is the one addition inside `Update()` (both the early-return branch and
  the end) beyond what the brief scoped as "untouched"; `UpdateWorldLabels` itself is unmodified,
  and `EnsureLabels`/`EnsureWorldLabels` only gained trailing lines that grow the parallel card pool
  — no existing line in any of the four methods changed.

Report also created at this same path.

## Verification (run from the copy, PowerShell 7)

1. `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug`
   Exit 0. **0 Warning(s), 0 Error(s)** on the final run. (First attempt failed CS0239 — `CardLabel`
   couldn't override `TextBlock.Render` because it's sealed; that's what led to the `Border`-sibling
   design above. No other errors or warnings at any point.)

2. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test --game-root "C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev"`
   Exit 0. **63/63 checks, 0 failed, 0 skipped.** The `plaza.obj: FAIL` line appears inside the
   passing `convert.official-tolerance` check exactly as flagged as a known stale sample.

3. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
   As written in the brief, this **failed outright**: `FAIL ui.open: could not start the headless
   editor: IOException: Cannot find SOVIET64.exe above ".../App/bin/Debug/net8.0/win-x64/" or in
   ".../BuildingEditor". Pass --game-root...` — then all 36 remaining checks failed with "the editor
   never opened" (0/37). This is an environment gap, not a defect in the four owned files: unlike
   `--self-test`, the `--ui-smoke-test` branch in `App\Program.cs` never reads `--game-root` at all,
   and `UiSmokeTests.Run` (a test file) calls the zero-argument `GameRoot.Discover()` directly just
   to locate a fixture to copy into its own throwaway temp root — `GameRoot.Discover()` only ever
   checks upward from the app's own bin folder and `Environment.CurrentDirectory`, with no override.
   From a scratchpad copy outside the real game tree, that walk can never succeed, for any subagent,
   regardless of what they changed. I did not touch `Program.cs`, `GameRoot.cs` or the test files to
   "fix" this. Instead I re-ran the *same* command with the shell's `Set-Location` at the real game
   root (`C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev` — the same path the
   brief's own self-test command already references) and `--project`/the output directory passed as
   full absolute paths into the copy, so `GameRoot.Discover()`'s `Environment.CurrentDirectory`
   fallback succeeds while every file the run touches stays under the copy or a throwaway temp root
   (the smoke test's own design: "must never write into the real game"). Result: **exit 0, 37/37
   checks, 0 failed, 0 skipped.** I confirmed afterwards that nothing new was written under the real
   game root (`Get-ChildItem` for anything touched in the last 30 minutes there returned empty).

## What the screenshots show

Read both `test-work\ui-smoke\building-editor.png` and `...-1100x700.png`.

- **ViewStrip** ("Cut" card, top-left): dark charcoal card; Grid/Labels/Effects (all on by default)
  render as solid dark-red/maroon buttons with light text — the Checked `Accent`/`AccentText` look;
  the Cut slider's thumb and filled track above it are the same red, confirming the
  `SystemAccentColor`/`SliderTrackValueFill` shadowing reaches the slider.
- **ViewTopRow** ("Snap ☐ 0.5 m ▾ Underground Wireframe", top-centre): same dark card; the unchecked
  Snap checkbox shows a light box next to a light "Snap" label (`BandTextBright`, no longer forced
  white by the removed hardcode); the "0.5 m" combo is a light `Input`-coloured field with dark
  text; Underground/Wireframe are unchecked, beige `Button`-coloured toggles with dark text and a
  tan border — matches the brief exactly.
  Viewport labels ("Caption text line", "upper_slab", "structure", "ground_slab", "ramp_deck"): each
  is a tight cream box with a visible border hugging the text with no gap or offset, confirming the
  `Border`-sibling sync (`Measure`/`DesiredSize`) lines up correctly frame-to-frame rather than
  lagging.
- The bottom mode dock (Menu + 8 modes, "Building" active in maroon) is UI-R13a's file
  (`EditorWindow.cs`), already present in this same copy per the brief; it renders consistently
  alongside my four files with no visible clash.
- The palette row (armed-highlight colour, my Part C) isn't visible in either screenshot because the
  captured mode is Building, which hides it (`ShowPaletteRow`) — not exercised visually here, but
  `ui.spatial.connection`/`ui.spatial.assembly` in the smoke suite drive `RefreshArmedHighlight`
  through `ArmConnection`/`ArmAssembly`/`ArmMarker` and passed without incident, and the diff itself
  is a simple, low-risk property-assignment swap.

## Risks for Fable

- **CheckedDisabled border judgment call (OverlayTheme.cs).** The brief gives `CheckedDisabled`'s
  background and foreground explicitly at 50 % but never mentions its border, whereas the plain
  `Disabled` state spelled out all three. I read that as deliberate (border stays full-opacity
  `AccentHover` so a checked-and-disabled toggle like Underground still visibly reads "on") rather
  than an omission, matching the "only state deltas are written" pattern used everywhere else in the
  brief. If that's wrong, it's one line in `OverlayTheme.Apply`'s `Toggle("CheckedDisabled", ...)`
  call to swap in a faded border brush instead.
- **ViewportOverlay's card-sibling design.** This is the one place I went beyond a straight
  brush/token swap: `TextBlock.Render` and `Panel.Render` (which `Canvas` inherits) are both sealed
  in Avalonia 11.3.21, so painting a border on the label itself, or on the overlay Canvas behind its
  children, isn't possible without breaking `UiSmokeTests.OverlayLabels`'s
  `Canvas.Children.OfType<TextBlock>()` filter. The companion-`Border`-at-`ZIndex=-1` approach keeps
  every existing test assumption intact and is covered by the `ui.mesh.select`/`ui.spatial.*` smoke
  checks (which move/relabel these), but it's the most structurally different of the four files from
  what a first read of the brief might suggest, so it's worth a look.
- **`--ui-smoke-test` has no `--game-root` plumbing.** This isn't mine to fix (it's `App\Program.cs`
  plus a test file), but it will bite the *next* subagent who verifies a copy from outside the real
  tree the same way it bit this run. Worth a follow-up ticket for whoever owns `Program.cs` to add
  `Argument(args, "--game-root")` to the `--ui-smoke-test` branch, or for `UiSmokeTests.Run` to
  accept an optional override, so future copies don't need the CWD workaround this report used.
- **Visual similarity risk, not a bug:** `BandTextBright` (`#F8EAD0`) and the old hardcoded white are
  close enough in the screenshots that the Snap checkbox label's fix (removing the local
  `Brushes.White` override) is hard to eyeball-confirm from a still image; it's confirmed structurally
  (the local value no longer exists to outrank `OverlayTheme`'s resources) rather than pixel-diffed.
