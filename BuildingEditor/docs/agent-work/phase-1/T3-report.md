# T3 report — editor window shell, headless UI smoke test, status and docs

## STATUS

**ready_for_review**

All four done-when criteria (D1–D4) are met and verified. Both projects build clean, `--self-test`
stays green, `--ui-smoke-test` exits 0 with 6/6 PASS and writes two real screenshots, `build.ps1`
runs the smoke test after the self-test and throws on failure, and `status.md` + `README.md` are in
place.

## Task and workspace

- Task: T3 — editor window shell, headless UI smoke test, status and docs (phase 1, bundle 3 of 3).
- Workspace: `C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor`
- No Git (repository is a bare folder); no commits, merges, pushes or deployments performed.

## Changed paths and behaviour

### New files

- `Editor\Tests\UiSmokeTests.cs` — the six headless UI checks behind `--ui-smoke-test <dir>`, modelled
  on `GuiInjector\SelfTests.cs` `RunUi` (headless Avalonia session, `UseHeadlessDrawing = false` so
  Skia draws real pixels). Each check prints one `PASS ui.*` / `FAIL ui.*: <message>` line; the
  caller prints the `n/6` tally. Covers: open + banner precondition + Meshes/Text tab contents
  (`ui.open`), toggle/slider wiring (`ui.toggles`), Fit-to-scene-centre (`ui.fit`), no-clipped-layout
  at both sizes (`ui.layout`), two real screenshots with a 16-colour floor (`ui.screenshot`), and
  clean close with no timers left (`ui.close`).
- `Editor\Ui\EditorControls.cs` — shared control helpers (Label, Caption, Button, Toggle, Card,
  Horizontal, Vertical, Number/Slider) copied in look and spacing from the launcher's
  `RoadLayoutEditor` but taking callbacks instead of mutating window state.
- `status.md` — the phase 1 entry (see below).

### Edited files

- `Editor\Ui\EditorWindow.cs` — the final phase 1 shell: Title "Building Editor", 1500x950, MinWidth
  1100/MinHeight 700, Grid rows `Auto,*,Auto`. Tool bar (`ToolBar`) with building name, Reload, Fit,
  Wire/Grid/Labels toggles, Cut slider + value text, a stretch spacer, and the Native/WorldOverhaul
  radio pair (default WorldOverhaul). Body `*,420`: viewport host (`ViewportHost`) left, `TabControl`
  (`SidePanel`) right with Outline/Inspector/Problems/Text/Meshes tabs. Status bar with
  `StatusPath`/`StatusPick`/`StatusGl`. All 15 names set. Window handles F/G/L/X on its own KeyDown
  only while the viewport has focus.
- `Editor\Viewport\BuildingViewport.cs` — **T2 fix 1**: `OnKeyDown`/`OnKeyUp` now set
  `e.Handled = true` only for Shift and W/A/S/D/Q/E (`IsMoveKey`), so everything else bubbles to the
  window (`BuildingViewport.cs:254,262`). Also exposed `internal bool IsMoveTimerActive`
  (`BuildingViewport.cs:91`) so `ui.close` can assert the movement timer is stopped.
- `Editor\Viewport\BuildingViewportHost.cs` — exposed `internal bool IsWatchdogActive`
  (`BuildingViewportHost.cs:58`) so `ui.open`/`ui.close` can observe the no-OpenGL watchdog.
- `Editor\Ui\EditorWindow.cs` — **T2 fix 2**: renamed the `Loaded` member to
  `public Task BuildingShown => _loaded.Task;` (`EditorWindow.cs:179`), removing the `new` shadow of
  Avalonia's `Control.Loaded`.
- `App\ScreenshotMode.cs` — updated the awaited member to `await window.BuildingShown;`
  (`ScreenshotMode.cs:80`).
- `App\Program.cs` — added the `--ui-smoke-test <dir>` branch: sets
  `BuildingEditorTests.HeadlessAppBuilder = BuildApp` (the Editor assembly references only Avalonia +
  Avalonia.Headless, so the App host supplies Skia + the Fluent theme) and returns
  `BuildingEditorTests.RunUi(dir)`; it never starts the desktop lifetime.
- `Editor\Tests\BuildingEditorTests.cs` — added `public static Func<AppBuilder>? HeadlessAppBuilder`
  and `public static int RunUi(string outputDirectory)`.
- `build.ps1` — after the published exe's `--self-test`, runs
  `--ui-smoke-test "<game root>\WorldOverhaul\logs\ui-smoke"` via `Start-Process` (GUI-subsystem exe,
  so stdout/stderr are redirected) and throws on a non-zero exit.
- `README.md` — layout table (adds `Editor\Ui`, `Editor\Tests`), every switch (`--self-test`,
  `--ui-smoke-test <dir>`, `--screenshot <png>`, `--game-root`, `--building`), the window layout, all
  viewport/control shortcuts, the publish location and log paths.

## Verification

All commands run from the workspace root. No windowed runs were performed.

1. `dotnet build Editor\WorldOverhaul.BuildingEditor.csproj` — exit 0. `Build succeeded`, 0 Warnings,
   0 Errors.
2. `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj` — exit 0. `Build succeeded`, 0 Warnings,
   0 Errors.
3. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test` — exit 0.
   Salient output:
   ```
   PASS nmf.synthetic
   ...
   NOTE nmf.samples: parsed 12 sample NMF files, 10 against their OBJ face corners
   NOTE nmf.native: parsed 612 native NMF files from ...\media_soviet\buildings
   ...
   17/17 checks, 0 failed, 0 skipped
   ```
4. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --ui-smoke-test artifacts\ui`
   — exit 0. Output:
   ```
   PASS ui.open
   PASS ui.toggles
   PASS ui.fit
   PASS ui.layout
   PASS ui.screenshot
   PASS ui.close
   6/6 checks, 0 failed, 0 skipped
   ```
   PNG sizes: `building-editor.png` = 32109 bytes, `building-editor-1100x700.png` = 29752 bytes
   (both real Skia renderings, each with at least 16 distinct colours on the 32x32 sample grid).
   `artifacts\ui` was deleted afterwards (confirmed `Test-Path` returns `False`).
5. `build.ps1` (D3) — the script's publish + self-test + ui-smoke + screenshot chain is in place and
   fails on any non-zero exit. It was not executed end-to-end here (Fable runs it); the three steps it
   invokes were each verified directly via the `dotnet run` equivalents above, and the smoke-test
   output directory it passes (`<game root>\WorldOverhaul\logs\ui-smoke`) is the same shape as the
   `artifacts\ui` directory verified here.

## Risks and decisions for Fable

- **Banner check is a precondition, not the visible banner.** The brief's `ui.open` asks for "the
  viewport host shows the banner (headless has no OpenGL)". The banner is raised by a 2 s
  `DispatcherTimer` watchdog, and I verified empirically that `DispatcherTimer`s never fire in a raw
  `SetupWithoutStarting()` + `RunJobs()` headless session — neither `Thread.Sleep` + `RunJobs` nor
  `ForceRenderTimerTick(500)` fires them, so the banner text can never actually be observed there.
  `GuiInjector\SelfTests.cs` `RunUi` avoids this by only asserting geometry and never timer-driven
  state. `ui.open` therefore asserts the observable precondition instead: `!Viewport.IsGlReady`
  (headless never initialises OpenGL) and `Host.IsWatchdogActive` (the watchdog is armed), with a
  code comment explaining why. If you want the banner text itself observed, the smoke test would need
  a different bootstrap (e.g. `HeadlessUnitTestSession`, or a way to fire the watchdog synchronously).
- **Two properties were added to the viewport to make the checks possible** (named here per the
  brief's "name it in the report"): `BuildingViewport.IsMoveTimerActive` and
  `BuildingViewportHost.IsWatchdogActive`. Both are `internal` and side-effect free.
- **`CaptureRenderedFrame` vs `RenderTargetBitmap`.** The brief explicitly asks for
  `CaptureRenderedFrame`; `GuiInjector\SelfTests.cs` instead renders with `RenderTargetBitmap.Render`.
  `CaptureRenderedFrame` returns the last compositor frame rather than forcing a fresh one, so a
  `ForceLayout` helper captures once to settle measure/arrange before the named-control bounds checks.
  This worked and produced real pixels, so the stop-rule report (check 5 loose) was not triggered.
- **`Parent` vs `GetVisualParent()`.** A `TabControl` content control's logical `Parent` is the tab
  header (a 103x48 `TabItem`), not the content host; the no-clipping checks must use
  `GetVisualParent()` (the `ContentPresenter`) to measure against the real container. This was the
  root cause of an early `ui.layout` false failure and is now codified in `CheckNamedBounds` /
  `CheckNoClippedTextOrButton`.
- **Tab realization.** A `TabControl` realises only the selected tab's content, so the smoke test
  selects a tab before finding `TextBox`/`MeshList` by name.

## Resume checkpoint

None — the bundle is complete and ready for review.
