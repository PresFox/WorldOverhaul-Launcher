# T3: editor window shell, headless UI smoke test, status and docs

## Assignment
Executor: deepseek worker (model deepseek-flash, effort high, max turns 200)
Phase: 1 (one building on screen), bundle 3 of 3
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
Read-only inputs (never edit anything there):
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\GuiInjector
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\workshop_wip\9000000042
  - docs\reference\ and docs\agent-work\ inside the working directory (apart from your report)
Baseline: T1 and T2 are accepted: the viewport renders the fixture, `EditorWindow` exists in
  Editor\Ui, `--screenshot` works. Read docs\agent-work\phase-1\T2-viewport.md and T2-report.md,
  then the code. No Git.
Dependencies: T2 (done).
Report path: docs\agent-work\phase-1\T3-report.md (write it, and also return it as your reply).

## Goal and non-goals
Goal: the phase 1 window in its final shape (the layout later phases fill in), shared control
helpers, a headless UI smoke test the build script runs, the phase entry in status.md and an
accurate README. Non-goals: editing, saving, palettes, the Open dialog, decals, markers, any
change to the rendering code beyond what the window needs.

## Done when
- D1 both projects build; `--self-test` stays green.
- D2 `dotnet run --project App\...csproj -- --ui-smoke-test artifacts\ui` exits 0, prints one
  `PASS`/`FAIL` line per UI check and a tally line, and writes `artifacts\ui\building-editor.png`
  (a real rendering of the window, not blank) plus `building-editor-1100x700.png`.
- D3 `build.ps1` (Fable runs it) publishes, runs `--self-test`, then `--ui-smoke-test` into
  `<game root>\WorldOverhaul\logs\ui-smoke` and fails on any failure.
- D4 `status.md` has the phase 1 entry; README describes every switch.

## Contracts

### Ui\EditorControls.cs (copied idiom from GuiInjector\RoadLayoutEditor.cs private helpers)
    internal static class EditorControls {
        static TextBlock Label(string text); static TextBlock Caption(string text)  // smaller, grey
        static Button Button(string text, Action onClick); static ToggleButton Toggle(string text, bool initial, Action<bool> onChanged);
        static Border Card(Control content, string? title = null); static StackPanel Horizontal(params Control[] children); static StackPanel Vertical(params Control[] children);
        static Slider Number(double min, double max, double value, Action<double> onChanged);
    }
Read RoadLayoutEditor.cs to copy the look (margins, spacing, font sizes) but take callbacks
instead of MainWindow state; the launcher's code is dense, yours may be formatted normally.

### Ui\EditorWindow.cs (final phase 1 layout; keep the T2 behaviour)
Title "Building Editor", 1500x950, MinWidth 1100, MinHeight 700. Grid rows Auto, *, Auto.
- Row 0 tool bar (Horizontal, 8 px gap, 8 px margin): the building name (bold), `Reload`, `Fit`,
  toggles `Wire`, `Grid`, `Labels`, then "Cut" + Slider (0 .. ceil(maxY) + 1, at max = no cut)
  + value text, then a stretch spacer, then a `Native | WorldOverhaul` mode ToggleSwitch-like
  pair of radio buttons defaulting to WorldOverhaul (no behaviour yet; phase 4 uses it).
- Row 1: Grid with columns * and 420: the viewport host left; on the right a TabControl with
  tabs Outline (placeholder text "Directives appear here in phase 2"), Inspector (placeholder),
  Problems (placeholder), Text (the read-only monospace TextBox with IniText and a Caption
  "read-only in phase 1"), Meshes (the ListBox of mesh and texture lines).
- Row 2 status bar: folder path (left, trimmed with ellipsis), picked node text (middle),
  GL description or banner reason (right).
Keyboard, only while the viewport has focus: F (fit), G (grid toggle), L (labels toggle),
X (wireframe toggle). W is taken by WASD movement. The viewport marks only the keys it uses
(W A S D Q E and Shift) as handled; the window handles the four shortcuts on its own KeyDown.
Every control that later tests must find gets `Name` set: "ToolBar", "ReloadButton", "FitButton",
"WireToggle", "GridToggle", "LabelsToggle", "CutSlider", "CutValue", "SidePanel", "TextBox",
"MeshList", "StatusPath", "StatusPick", "StatusGl", "ViewportHost".

### Tests\UiSmokeTests.cs and BuildingEditorTests.RunUi
    public static int RunUi(string outputDirectory);   // 0 when every UI check passed
Model it on GuiInjector\SelfTests.cs `RunUi` (headless Avalonia session, real Skia drawing so
frames are not blank; find the exact options it uses and copy them). Checks, each one printed
as `PASS ui.<name>` / `FAIL ui.<name>: <message>`:
1. ui.open: `EditorWindow` on the fixture opens, `Loaded` completes within 20 s, the viewport
   host shows the banner (headless has no OpenGL), the Meshes tab lists 4 mesh lines + 1 texture
   line, the Text tab holds the fixture's line count (count lines of building.ini yourself).
2. ui.toggles: clicking Wire, Grid, Labels flips the viewport properties; the cut slider at its
   minimum sets CutHeight 0 and at its maximum sets +infinity; the value text follows.
3. ui.fit: Fit changes the camera target to the scene centre.
4. ui.layout: at 1500x950 and at 1100x700 no TextBlock or button in the tool bar or status
   bar is clipped: for every named control, its Bounds fit inside its parent's Bounds and the
   tool bar's DesiredSize width is at most the window width.
5. ui.screenshot: `CaptureRenderedFrame` saved as building-editor.png (1500x950) and
   building-editor-1100x700.png; each has at least 16 distinct colours on a 32x32 sample grid.
6. ui.close: closing the window does not throw and leaves no timer running (the host's
   watchdog and the movement timer are stopped).
`--ui-smoke-test <dir>` in App\Program.cs runs `RunUi(dir)` and returns its code; it must not
start the desktop lifetime.

### build.ps1
After the published exe's `--self-test`, run `& $exe --ui-smoke-test (Join-Path $target 'logs\ui-smoke')`
and throw on failure. Keep everything else.

### status.md (new, at the working directory root)
One entry per phase, newest first: `## Phase 1: one building on screen (2026-09-22)` with what
exists, how it was verified (self-test count, native file count, screenshot), known limits.

### README.md
Update: layout table (Ui, Viewport rendering files), every switch (`--self-test`, `--ui-smoke-test <dir>`,
`--screenshot <png>`, `--game-root`, `--building`), controls (orbit, pan, zoom, WASD/QE, F/W/G),
the publish location and log paths.

## Context to read
GuiInjector\SelfTests.cs (RunUi), GuiInjector\RoadLayoutEditor.cs (helpers; search for
`static TextBlock Label`), GuiInjector\MainWindow.cs lines 1-120; Editor\Ui\EditorWindow.cs,
Editor\Viewport\BuildingViewportHost.cs, BuildingViewport.cs, App\Program.cs; docs\reference\avalonia-opengl-api.md
(the Avalonia.Headless section lists `UseHeadless`, `AvaloniaHeadlessPlatformOptions`,
`CaptureRenderedFrame`, `MouseDown/Move/Up`, `KeyPress`).

## Two findings from the T2 review to fix here (Fable accepted T2 with them carried over)
- `BuildingViewport.OnKeyDown`/`OnKeyUp` set `e.Handled = true` for every key, so no window
  shortcut can ever fire while the viewport has focus. Mark handled only W A S D Q E and the Shift
  keys; everything else bubbles.
- `EditorWindow.Loaded` hides Avalonia's `Control.Loaded` member with `new`. Rename it to
  `BuildingShown` (a `Task`) and update `App\ScreenshotMode.cs`, which awaits it.

## Files and ownership
May change: Editor\Ui\*, Editor\Tests\*, App\Program.cs, App\ScreenshotMode.cs (the rename only),
Editor\Viewport\BuildingViewport.cs (the key handling only), build.ps1, README.md, status.md (new).
May touch the rest of Editor\Viewport only to expose a property a check needs (name it in the report).
Must not: packages, T1 formats, the read-only inputs.

## Verification
- `dotnet build` both projects; `dotnet run --project App\...csproj -- --self-test` green
- `dotnet run --project App\...csproj -- --ui-smoke-test artifacts\ui` -> exit 0, all PASS, both PNGs
  written (report their sizes); delete `artifacts\ui` afterwards
- No windowed runs. Allow rules as before.

## Budget and stop rules
Up to 200 turns. If the headless session cannot render real pixels, report the exact exception
and what SelfTests.cs does differently instead of loosening check 5.

## Required return
STATUS; changed paths and behaviour; each command with exit status and salient output (the
smoke-test lines, PNG sizes); risks and decisions for Fable; resume checkpoint if unfinished.
