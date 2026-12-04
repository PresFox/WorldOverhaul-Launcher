# T2 report — OpenGL viewport, scene, overlay, host, first real window, --screenshot

## STATUS

ready_for_review

## Task and workspace

- Task: T2 (phase 1, bundle 2 of 3)
- Workspace: `C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor`

## Changed paths and behaviour

New files:
- `Editor\Viewport\GlBindings.cs` — GL entry points Avalonia's `GlInterface` lacks, resolved
  through `GetProcAddress` (a zero pointer throws naming the function), plus the named constants
  and `CheckError`.
- `Editor\Viewport\GlProgram.cs` — compile/link with full info-log and source line counts on
  failure; cached uniform lookups.
- `Editor\Viewport\ShaderDialect.cs` — ES 1.00 source → `#version 100` (ES) or `#version 150`
  with the mechanical rewrite (desktop).
- `Editor\Viewport\Shaders.cs` — the four GLSL sources authored once in ES 1.00 form.
- `Editor\Viewport\BuildingScene.cs` — CPU-side scene: decoded/downsampled materials (a bad or
  missing texture is a grey fallback + problem, never a throw), interleaved meshes, the
  position-deduplicated edge builder, `Pick`, and `GridLines`.
- `Editor\Viewport\BuildingViewport.cs` + `BuildingViewport.Render.cs` (two partials) — the
  `OpenGlControlBase` subclass: camera/input (orbit = middle or Alt+left, pan = right, wheel =
  zoom, WASD/QE with a 16 ms timer only while keys are held, click = pick), scene/cut/wireframe/
  grid properties (each requests a frame), the three GL hooks plus `OnOpenGlLost`, the full frame
  (grid → meshes → wireframe edges), upload/delete helpers, and the readback path.
- `Editor\Viewport\ViewportOverlay.cs` — HUD line + pooled per-mesh name labels, repositioned on
  `FrameRendered` and size changes.
- `Editor\Viewport\BuildingViewportHost.cs` — viewport + overlay + the centred banner, 2 s
  watchdog and `GlStateChanged` drive its visibility.
- `Editor\Ui\EditorWindow.cs` — the real window: tool bar (Reload/Fit/Wire/Grid/Labels/Cut),
  viewport + 420 px ini/mesh panel, status bar; loads via `Task.Run`, `Loaded` completes on show
  or failure.
- `App\ScreenshotMode.cs` — the `--screenshot` driver: wait for load + GL, capture, save, count
  distinct colours, print, exit 0/2/3 under a 15 s watchdog.
- `Editor\Tests\ViewportTests.cs` — tests 13–17 (viewport.scene/grid/pick/shader/bindings) and the
  `GlClipCorrection` check inside the geometry test.

Edited:
- `Editor\Viewport\Geometry.cs` — added the `GlClipCorrection` static property (the brief's one
  allowed addition to T1's Geometry).
- `App\Program.cs` — `Main` returns `Environment.ExitCode` after the desktop lifetime.
- `App\EditorApp.cs` — routes `--screenshot` to `ScreenshotMode` (explicit-shutdown lifetime) and
  otherwise opens `EditorWindow`.
- `Editor\Tests\BuildingEditorTests.cs` — registered the five new viewport suites.
- `build.ps1` — replaced the ineffective `& $exe --self-test` with the `Start-Process` +
  redirection pattern and added the same for `--screenshot` (both exit codes checked).

Deleted:
- `App\PlaceholderWindow.cs` (superseded by `EditorWindow`).

## Verification

1. `dotnet build Editor\WorldOverhaul.BuildingEditor.csproj` → exit 0, **0 errors, 0 warnings**.
2. `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj` → exit 0, **0 errors, 0 warnings**.
3. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test` → exit 0:

   `17/17 checks, 0 failed, 0 skipped` (the five new viewport suites all PASS).

4. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --screenshot artifacts\phase1.png`
   → exit 0:

   `screenshot: 1552x1242, 75 distinct colours` (75 ≥ 32); file
   `artifacts\phase1.png` is 312 998 bytes (valid PNG signature `89 50 4E 47 …`).

5. Log tail (`App\bin\Debug\net8.0\win-x64\logs\building_editor.log`, last run):

   ```
   GL ready: ANGLE (Intel, Intel(R) UHD Graphics (0x0000A788) Direct3D11 vs_5_0 ps_5_0, D3D11-31.0.101.4146) | OpenGL ES 3.0.0 (ANGLE 2.1.25606 git hash: cb8b4e1307a9)
   GL scene uploaded: 4 meshes, 1 materials, grid 284 vertices
   screenshot: 1552x1242, 75 distinct colours
   ```

   The GL description and scene-upload lines are present; **zero "GL error …" lines**.

D4 (the plain windowed run) was intentionally not executed; Fable checks it.

## Outstanding risks and decisions for Fable

- `EditorWindow.Loaded` shadows Avalonia's `Control.Loaded` event (declared `new` per the brief's
  contract). If T3 adds code that needs the routed `Loaded` event, it must go through
  `Opened`/`OnOpened` instead.
- The desktop `#version 150` shader path is covered by `viewport.shader` but was not exercised
  live: this machine renders through ANGLE/OpenGL ES 3.0. If Fable runs on a native desktop-GL
  driver, that is the first thing to watch.
- `build.ps1` (which I did not run, per the brief) uses `-WindowStyle Hidden` for the screenshot
  step. Avalonia's Win32 backend calls `ShowWindow` itself so the window still appears/render
  (verified indirectly — the `dotnet run` screenshot works), but Fable should confirm the
  `build.ps1` screenshot step end-to-end on its machine.
- 75 distinct colours clears the 32 threshold but is modest; the fixture is mostly grey asphalt
  against the sky and grid, so this is expected rather than a symptom.

## Resume checkpoint

None — the bundle is complete and self-verified.
