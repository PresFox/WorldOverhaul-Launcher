# UI-R7 report — Snap checkbox fit, Underground toggle always on, F1 / F3 shortcuts

## STATUS

**ready_for_review**

## Task and workspace

- Task: UI-R7 (Snap checkbox box cut off, Underground toggle greyed out, F1/F3 shortcuts)
- Workspace: `C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor`

## Changed paths and behaviour

All changes are confined to the five owned files.

- `Editor\Ui\EditorWindow.Palettes.cs`
  - Snap checkbox (`SnapEnabled`): `Height` 22 → 26, `MinHeight = 0` kept, added
    `VerticalContentAlignment = Top` and `Padding = (4, 7, 2, 0)` so the Fluent theme's 20 px box
    (`NormalRectangle`) sits whole inside the checkbox and the label centres on it (the theme's
    32 px top-aligned box grid is now cut only in its empty bottom margin). Tooltip gains
    " (F1 cycles grid, grid + snap, off)".
- `Editor\Ui\EditorWindow.Underground.cs`
  - `UpdateUnderground` now enables the toggle whenever a session exists, before checking the
    declaration. No declaration → clears the underground model as before but leaves the toggle
    enabled and its checked state, with tooltip "… (no $UNDERGROUND_MESH_WORKSHOP model declared) (F3)".
    With a declaration → loads the model as before, tooltip "… and the declared underground model (F3)".
  - `DisableUnderground` (only reached before any session) keeps the toggle disabled with the
    see-through-soil tooltip.
- `Editor\Ui\EditorWindow.cs`
  - Grid tooltip → "Grid (G; F1 cycles grid, grid + snap, off)".
  - Load path seeds the underground view from the toggle right after `SnapStep`:
    `SetUndergroundView(_undergroundToggle.IsChecked == true)` (no camera refit when off).
  - `OnKeyDown` handles F1 (three-state grid/snap cycle) and F3 (underground toggle) before the
    viewport-focus guard; new private `CycleGridAndSnap()` implements the cycle. F/G/L/X keep their
    viewport-focus guard.
- `Editor\Tests\UiSmokeTests.cs`
  - `TotalChecks` 34 → 35.
  - `ui.toggles`: new `CheckSnapCheckbox` asserts the box is whole inside the checkbox, the label
    centre is within 3 px of the box centre, and `ViewTopRow` is ≤ 38 px.
  - `ui.spatial.underground`: reworked — toggle enabled without a declaration, tooltip contains
    "no $UNDERGROUND_MESH_WORKSHOP", `ShowUndergroundView(true/false)` drives viewport + ToolState,
    missing-file error still appears, Undo keeps the toggle enabled.
  - new `ui.keys`: F1 cycle through the real key pipeline (defaults set explicitly), F1 still works
    with the Outline search box focused (no text typed), F3 toggles the underground view on/off,
    then restores defaults.
- `README.md`
  - Underground paragraph now says the view works for every building and adds the declared model.
  - Keyboard sentence gains **F1** (grid, grid + snap, off) and **F3** (underground view) beside F/G/L/X.

## Verification

Working directory: `...\src\BuildingEditor`

| Command | Exit | Result |
|---|---|---|
| `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` | 0 | Build succeeded, **0 warnings, 0 errors** |
| `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` | 0 | **59/59 checks, 0 failed, 0 skipped** |
| `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` | 0 | **35/35 checks, 0 failed, 0 skipped** (all `ui.*` PASS, including `ui.toggles`, `ui.spatial.underground`, `ui.keys`) |

`test-work\ui-smoke\building-editor.png` (1500×950) and `building-editor-1100x700.png` were written;
the `ui.toggles` box/label/card assertions and the `ui.spatial.underground` enabled-toggle assertion
confirm the checkbox box is whole and the Underground toggle is enabled at capture time. (The PNGs
are 32-bit BGRA from Avalonia's `WriteableBitmap.Save`, so the image reader here reports them as
"unsupported"; the render itself is the real Skia frame asserted by `CheckScreenshot` ≥ 16 colours.)

## Outstanding risks / decisions for Fable

- The brief's literal `window.KeyPress(Key.F1, RawInputModifiers.None)` is `[Obsolete]` in Avalonia
  11.3.21 (emits CS0618). I used `HeadlessWindowExtensions.KeyPressQwerty(window, PhysicalKey.F1/F3,
  RawInputModifiers.None)` instead, exactly as UI-R6 did for the F key, keeping the build
  warning-clean. Flagging in case Fable wants the literal 3-arg call (it would reintroduce one warning).
- The Snap checkbox fit is pixel-driven (`Height = 26`, `Padding top 7`). The `ui.toggles`
  assertion is tolerance-based (±0.5 / ≤3 px), so it will catch a future theme change that shifts
  the box; no structural change to the theme was made.
- `DisableUnderground` (only reached before the first session) uses the see-through-soil tooltip;
  the brief did not prescribe the pre-session tooltip text.

## Resume checkpoint

Not needed — the bundle is complete and verified end to end.
