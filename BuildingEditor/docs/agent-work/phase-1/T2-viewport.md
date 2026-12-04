# T2: OpenGL viewport, scene, overlay, host, first real window, --screenshot

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 300)
Phase: 1 (one building on screen), bundle 2 of 3
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
Read-only inputs (never edit anything there):
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\GuiInjector
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\workshop_wip\9000000042
  - docs\reference\ inside the working directory (Avalonia3DViewer sources and avalonia-opengl-api.md)
Baseline: T1 is accepted. The working directory holds Editor\ (Formats, Sources, Viewport\Geometry.cs,
  Viewport\ViewportCamera.cs, EditorLog.cs, Tests), App\ (Program.cs, EditorApp.cs,
  PlaceholderWindow.cs), build.ps1 (single-file publish into <game root>\WorldOverhaul; you never
  run it), README.md, docs\ (agent-work and reference). Read T1's brief
  docs\agent-work\phase-1\T1-formats-and-skeleton.md for the contracts you build on, then the
  code itself; the code is the truth where the two differ. No Git.
Dependencies: T1 (done).
Report path: docs\agent-work\phase-1\T2-report.md (write it, and also return it as your reply).

Game root: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev (holds SOVIET64.exe)
The fixed building: <game root>\media_soviet\workshop_wip\9000000042\two_floor_test

## Goal and non-goals

Goal: the fixed building rendered in an Avalonia OpenGL viewport inside the editor window:
textured, lit, with a ground grid, a wireframe toggle, a cut-height slider that hides
geometry above a height, orbit / zoom / pan / WASD camera, click picking that names the
node under the cursor, name labels drawn over the 3D view, a banner when no OpenGL context
exists (headless or software rendering), and a `--screenshot <png>` mode that renders one
frame, saves it and exits, so Fable can look at the result without a desktop session.

Non-goals (T3 does these): the final window layout with tabs, the headless UI smoke test,
status.md, README polish. Not in phase 1 at all: editing, saving, other buildings, decals or
markers, NMF writing.

## Done when
- D1 `dotnet build Editor\...csproj` and `dotnet build App\...csproj` succeed.
- D2 `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test` stays green
  and gains the viewport suites below.
- D3 `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --screenshot artifacts\phase1.png`
  writes a PNG of the rendered fixture and prints `screenshot: <w>x<h>, <n> distinct colours`
  with n >= 32, exit 0 (the command opens a real window for a moment on this machine; that is
  allowed for this one command). The window must always exit: 15 s watchdog, exit 2 with a
  message when no frame was rendered.
- D4 `dotnet run --project App\...csproj` (no arguments) opens the window with the viewport.
  Do NOT run this yourself; Fable checks it. `--screenshot` is your only windowed run.
- D5 No GL call outside the three OpenGlControlBase hooks (`OnOpenGlInit`, `OnOpenGlRender`,
  `OnOpenGlDeinit`); every hook body is wrapped in try/catch that logs through EditorLog and
  never throws into Avalonia.

## Avalonia facts (verified against the 11.3.21 assemblies; see docs\reference\avalonia-opengl-api.md)
- `Avalonia.OpenGL.Controls.OpenGlControlBase` (in the `Avalonia` package, assembly
  Avalonia.OpenGL): `protected GlVersion GlVersion`, `protected virtual void OnOpenGlInit(GlInterface gl)`,
  `OnOpenGlDeinit(GlInterface gl)`, `OnOpenGlLost()`, `protected abstract void OnOpenGlRender(GlInterface gl, int fb)`,
  `public void RequestNextFrameRendering()`. Nothing else. `fb` is Avalonia's framebuffer:
  never delete it, rebind it before returning. The hooks may run on a render thread, so
  treat every field shared with the UI thread as cross-thread: swap the scene through a
  lock or Interlocked, hand results back with `Dispatcher.UIThread.Post`.
- `GlInterface` has (all `int` handles): `GenBuffer`, `BindBuffer`, `BufferData(int target, IntPtr size, IntPtr data, int usage)`,
  `GenTexture`, `BindTexture`, `ActiveTexture`, `TexImage2D(target, level, internalFormat, w, h, border, format, type, IntPtr data)`,
  `TexParameteri`, `CreateShader`, `CompileShaderAndGetError(shader, source)` (null on success),
  `CreateProgram`, `AttachShader`, `BindAttribLocationString`, `LinkProgramAndGetError`
  (null on success), `UseProgram`, `GetUniformLocationString`, `GetAttribLocationString`,
  `Uniform1f`, `UniformMatrix4fv(location, count, bool transpose, void* value)`,
  `VertexAttribPointer(index, size, type, int normalized, stride, IntPtr pointer)`,
  `EnableVertexAttribArray`, `DrawElements(mode, count, type, IntPtr indices)`, `DrawArrays`,
  `Enable`, `Disable`, `DepthFunc`, `DepthMask(int)`, `Viewport`, `ClearColor`, `ClearDepth`,
  `Clear`, `BindFramebuffer`, `GetIntegerv(int name, ref int rv)`, `GetError`, `GetString`,
  `Renderer`, `Vendor`, `Version`, `GetProcAddress(string)`, `Delete*`, `Finish`, `Flush`,
  `GenVertexArray`/`BindVertexArray` with `IsGenVertexArraysAvailable`/`IsBindVertexArrayAvailable`.
  Do not use vertex array objects: set the attribute pointers before every draw.
- `GlInterface` LACKS these; bind each through `gl.GetProcAddress("gl…")` into a
  `delegate* unmanaged<…>` field (AllowUnsafeBlocks is on), and throw `InvalidOperationException`
  naming the function when the pointer is zero: `glUniform1i`, `glUniform2f`, `glUniform3f`,
  `glUniform4f`, `glBlendFunc`, `glBlendFuncSeparate`, `glCullFace`, `glFrontFace`,
  `glPolygonOffset`, `glLineWidth`, `glGenerateMipmap`, `glPixelStorei`, `glBufferSubData`,
  `glScissor`, `glColorMask`, `glReadPixels`, `glDisableVertexAttribArray`.
- `GlConsts` has GL_TRIANGLES, GL_FLOAT, GL_UNSIGNED_SHORT, GL_UNSIGNED_BYTE, GL_RGBA,
  GL_TEXTURE_2D, GL_TEXTURE0, GL_ARRAY_BUFFER, GL_ELEMENT_ARRAY_BUFFER, GL_STATIC_DRAW,
  GL_DEPTH_TEST, GL_CULL_FACE, GL_SCISSOR_TEST, GL_LESS, GL_LINEAR, GL_NEAREST,
  GL_TEXTURE_MIN_FILTER, GL_TEXTURE_MAG_FILTER, GL_COLOR_BUFFER_BIT, GL_DEPTH_BUFFER_BIT,
  GL_FRAMEBUFFER, GL_FRAMEBUFFER_BINDING, GL_VERTEX_SHADER, GL_FRAGMENT_SHADER, GL_NO_ERROR,
  GL_TEXTURE_BINDING_2D, GL_ACTIVE_TEXTURE, GL_VIEWPORT is NOT there. Everything else you use
  (GL_BLEND 0x0BE2, GL_SRC_ALPHA 0x0302, GL_ONE_MINUS_SRC_ALPHA 0x0303, GL_ONE 1, GL_ZERO 0,
  GL_LINES 1, GL_LEQUAL 0x0203, GL_BACK 0x0405, GL_CCW 0x0901, GL_POLYGON_OFFSET_FILL 0x8037,
  GL_TEXTURE_WRAP_S 0x2802, GL_TEXTURE_WRAP_T 0x2803, GL_REPEAT 0x2901, GL_CLAMP_TO_EDGE 0x812F,
  GL_LINEAR_MIPMAP_LINEAR 0x2703, GL_UNPACK_ALIGNMENT 0x0CF5, GL_PACK_ALIGNMENT 0x0D05,
  GL_DYNAMIC_DRAW 0x88E8, GL_VIEWPORT 0x0BA2, GL_CURRENT_PROGRAM 0x8B8D,
  GL_ARRAY_BUFFER_BINDING 0x8894, GL_ELEMENT_ARRAY_BUFFER_BINDING 0x8895,
  GL_DEPTH_WRITEMASK 0x0B72, GL_DEPTH_FUNC 0x0B74, GL_MAX_TEXTURE_SIZE 0x0D33) goes into
  GlBindings as named constants with the hex value and a comment.
- Shader dialects, chosen from `GlVersion`: write every shader once in GLSL ES 1.00 style
  (`attribute`, `varying`, `gl_FragColor`, `texture2D`, `precision mediump float;` in the
  fragment stage). ES contexts (`GlVersion.Type == GlProfileType.OpenGLES`, ANGLE on Windows,
  the default) get the header `#version 100`. Desktop contexts get `#version 150` and a
  mechanical rewrite: `attribute`→`in`, `varying`→`out` in the vertex stage and `in` in the
  fragment stage, `texture2D(`→`texture(`, `gl_FragColor`→a declared `out vec4 fragColor`, and
  the precision line dropped. `ShaderCompat.cs` in docs\reference shows the same idea with
  other dialects. A compile or link error is logged with the full info log and the shader
  source line count, and the viewport shows the banner instead of throwing.
- Matrices: `Matrix4x4` (System.Numerics, row-vector convention) uploaded as they are in
  memory with `transpose = false`, and the shader multiplies `uMvp * vec4(aPosition, 1.0)`;
  T1's Geometry.cs documents this, and `ViewportCamera.ViewProjection(aspect)` is that matrix.
- Depth range: System.Numerics' perspective maps the near plane to clip z = 0 and the far plane
  to clip z = w (the Direct3D range), while OpenGL clips z to [-w, w] and maps that whole range
  onto the depth buffer. Uploading the matrix as it is would waste half of a 16-bit depth buffer,
  so the viewport uploads `uMvp = camera.ViewProjection(aspect) * Geometry.GlClipCorrection`,
  where `GlClipCorrection` is the identity with M33 = 2 and M43 = -1 (z' = 2z - w). Add that
  static property to Geometry.cs (an allowed addition) with a test in the geometry check: a point
  on the near plane gets z' = -w and a point on the far plane z' = +w after the correction.
  Picking, `Project.ToScreen` and `Project.Unproject` keep using the uncorrected matrix.
- `WriteableBitmap(PixelSize size, Vector dpi, PixelFormat? format, AlphaFormat? alphaFormat)`,
  `Lock()` → `ILockedFramebuffer { IntPtr Address; int RowBytes; PixelSize Size; }`,
  `Bitmap.Save(string fileName, int? quality)` writes PNG. `PixelFormats.Rgba8888`,
  `AlphaFormat.Opaque`. Readback: `glReadPixels(0, 0, w, h, GL_RGBA, GL_UNSIGNED_BYTE, ptr)`
  with `glPixelStorei(GL_PACK_ALIGNMENT, 1)`; GL rows are bottom-up, flip them.
- Control size for GL: `Bounds.Width * VisualRoot.RenderScaling` rounded, at least 1.
  Pointer positions from `e.GetPosition(this)` are logical pixels: unproject with the logical
  `Bounds` size, not the pixel size.

## Contracts

### Viewport\GlBindings.cs
    internal sealed unsafe class GlBindings {
        public GlBindings(GlInterface gl);               // resolves every pointer, throws InvalidOperationException naming a missing one
        public GlInterface Gl { get; }
        public void Uniform1i(int location, int v); Uniform2f; Uniform3f; Uniform4f(int location, Vector4 v);
        public void BlendFunc(int src, int dst); BlendFuncSeparate(int srcRgb, int dstRgb, int srcA, int dstA);
        public void CullFace(int mode); FrontFace(int mode); PolygonOffset(float factor, float units);
        public void LineWidth(float width); GenerateMipmap(int target); PixelStorei(int name, int value);
        public void BufferSubData(int target, nint offset, nint size, void* data);
        public void Scissor(int x, int y, int w, int h); ColorMask(bool r, bool g, bool b, bool a);
        public void ReadPixels(int x, int y, int w, int h, int format, int type, void* pixels);
        public void DisableVertexAttribArray(int index);
        public int GetInteger(int name);                 // GetIntegerv wrapper
        public void CheckError(string stage);             // logs "GL error 0x… after <stage>" once per stage per second, never throws
        public const int GL_BLEND = 0x0BE2; … (all constants listed above)
    }
    internal sealed class GlProgram : IDisposable { static GlProgram? Compile(GlBindings gl, GlVersion version, string vertexSource, string fragmentSource, string name, string[] attributeNames); int Handle; int Uniform(string name) (-1 when absent, cached); void Use(); }
    internal static class ShaderDialect { static string Adapt(string source, GlVersion version, bool fragmentStage); }

### Viewport\BuildingScene.cs (no Avalonia, no GL; CPU data the viewport uploads)
    public sealed record SceneMaterial(string Name, RgbaImage? Diffuse, Vector4 Color, string? Problem);
    public sealed class SceneMeshData { SceneMesh Mesh; float[] Interleaved (position xyz, normal xyz, uv st; 32-byte stride; uv (0,0) when the mesh has none); ushort[] Indices; ushort[] EdgeIndices (each unique undirected edge once, as line-list pairs); int MaterialIndex (the first range's, or 0); }
    public sealed class BuildingScene {
        public static BuildingScene Load(LoadedBuilding building);   // decodes textures with DdsImage on the calling thread; a texture wider or taller than 2048 is Downsampled by 2 until it fits; a texture that fails to decode becomes Problem + colour fallback (never throws for a texture)
        public LoadedBuilding Building { get; } public IReadOnlyList<SceneMeshData> Meshes { get; } public IReadOnlyList<SceneMaterial> Materials { get; } public Bounds3 Bounds { get; }
        public bool Pick(in Ray ray, float cutHeight, out SceneMeshData mesh, out int triangle, out float distance);  // nearest hit over all meshes through Pick.Mesh
        public static float[] GridLines(Bounds3 bounds, out int minorCount) // xz line list at y = 0: 1 m cells covering the bounds expanded by 10 m and rounded out to 10 m, minor lines first then the 10 m major lines (so the viewport can colour them), as consecutive xyz pairs
    }
Materials: colour = the MTL DiffuseColor when present else light grey (0.75, 0.75, 0.75, 1);
Diffuse = the resolved TextureRef of the material when it decoded. Material lookup by the
NMF material index into `LoadedBuilding.Materials` by position; when the MTL has fewer
materials than the NMF, the missing ones are grey with Problem "no material <index> in <mtl>".

### Viewport\BuildingViewport.cs : OpenGlControlBase
    public sealed class BuildingViewport : OpenGlControlBase {
        public ViewportCamera Camera { get; }
        public BuildingScene? Scene { get; set; }          // set from the UI thread; upload happens in the next OnOpenGlRender
        public float CutHeight { get; set; } = float.PositiveInfinity;
        public bool Wireframe { get; set; } public bool ShowGrid { get; set; } = true;
        public bool IsGlReady { get; }                      // true between a successful OnOpenGlInit and OnOpenGlDeinit/Lost
        public string? GlDescription { get; }               // "<Renderer> | <Version>" after init; logged once
        public string? GlFailure { get; }                   // message when init or a shader failed
        public event Action? GlStateChanged;                // raised on the UI thread after init, deinit, loss or failure
        public event Action? FrameRendered;                 // raised on the UI thread after each rendered frame (for the overlay)
        public event Action<PickResult?>? Picked;           // left click without drag; null when nothing was hit
        public void Fit();                                  // Camera.Fit(scene bounds) + request frame
        public bool TryPick(Point logicalPosition, out PickResult result);
        public void RequestScreenshot(Action<WriteableBitmap?> onCaptured);  // captured after the next frame that has the scene uploaded; null when GL is unavailable or the readback failed; callback on the UI thread
    }
    public readonly record struct PickResult(SceneMeshData Mesh, int Triangle, Vector3 Point, float Distance);
Every property setter requests a frame. Rendering is on demand only (never a continuous
timer): input, property changes, scene swaps and `Fit` call `RequestNextFrameRendering`.

Input (all with `Focusable = true`, focus taken on pointer press):
- middle drag or Alt+left drag: orbit (`Camera.Orbit`); right drag: pan; wheel: zoom;
  left press and release without moving more than 4 px: pick → `Picked`.
- W A S D move, Q E down/up, Shift ×3, while held: a `DispatcherTimer` at 16 ms runs only
  while at least one movement key is down and stops when the last is released or focus is lost.
- `Camera` ground rules stay in force (T1).

Frame (in OnOpenGlRender, in this order): record `fb`; viewport to the pixel size; set
every state you rely on (depth test LEQUAL, depth mask on, cull off, blend off, scissor off,
unpack alignment 1, active texture 0); clear colour (0.62, 0.72, 0.85, 1) and depth 1;
upload pending scene data (buffers, textures with mipmaps: LINEAR_MIPMAP_LINEAR / LINEAR,
REPEAT) and release the previous scene's handles; draw the grid (lines: minor (0.55, 0.60,
0.65), major (0.35, 0.40, 0.45)); draw the meshes with the mesh program (uniforms `uMvp`,
`uSunDir` = normalize(0.4, 0.8, 0.3), `uColor`, `uHasTexture`, `uCutHeight`, `uTexture`;
lighting = 0.45 ambient + 0.55 · |dot(normal, sun)|, both faces; the fragment is discarded
when its world y > uCutHeight); in Wireframe mode draw the fill with polygon offset (1, 1)
enabled and then the edge lists in (0.10, 0.12, 0.15) with the line program (uniforms `uMvp`,
`uColor`), also cut by height; then restore: bind `fb`, disable depth test / blend / cull /
scissor / polygon offset, depth mask on, colour mask all on, unbind program, buffers and
texture, disable the attribute arrays you enabled. Then serve a pending screenshot request
(readback before the restore step is fine as long as `fb` is still bound). `CheckError`
after upload and after the frame. Context loss (`OnOpenGlLost`) forgets every handle and
marks the scene for re-upload; `OnOpenGlDeinit` deletes them.

### Viewport\ViewportOverlay.cs : Canvas
    public sealed class ViewportOverlay : Canvas {   // IsHitTestVisible = false
        public bool ShowLabels { get; set; } = true;
        public string Hud { get; set; }                   // top-left text block, monospace 12 px, dark text on a translucent light box
        public void Update(BuildingViewport viewport);    // repositions pooled TextBlocks: one label per mesh at its bounds centre projected with Project.ToScreen, hidden when behind the camera or outside the control; call after FrameRendered and after size changes
    }

### Viewport\BuildingViewportHost.cs : Grid
    public sealed class BuildingViewportHost : Grid {
        public BuildingViewport Viewport { get; } public ViewportOverlay Overlay { get; }
        public bool IsBannerVisible { get; }
    }
Layers: viewport, overlay, then a centred `Border` banner (hidden by default) with the text
"3D preview unavailable: <reason>. Editing still works." Reason = `GlFailure` or "no OpenGL
context". Watchdog: a `DispatcherTimer` of 2 s started when attached to the visual tree; when
it fires and `IsGlReady` is false, show the banner (headless and software rendering take this
path); `GlStateChanged` hides or shows it accordingly. The overlay is updated on
`FrameRendered` and on `SizeChanged`.

### Ui\EditorWindow.cs (replaces App\PlaceholderWindow.cs; T3 finishes the layout)
    public sealed class EditorWindow : Window {
        public EditorWindow(string buildingFolder, string gameRoot);
        public BuildingViewportHost Host { get; } public Task Loaded { get; }   // completes when the building is shown or failed
    }
Title "Building Editor", 1500x950, MinWidth 1100, MinHeight 700, light Fluent theme like the
launcher. Grid rows Auto, *, Auto. Row 0 tool bar (StackPanel, horizontal, 8 px spacing):
building name, buttons Reload, Fit, toggles Wire, Grid, Labels (ToggleButton), a Slider "Cut"
from 0 to ceil(maxY) + 1 with the value at its maximum (= no cut; the viewport receives
`float.PositiveInfinity` when the slider is at its maximum) and a TextBlock with the value.
Row 1: the host on the left (star width) and a 420 px right panel with a read-only monospace
TextBox showing `IniText` (scrollable) above a ListBox of mesh lines (as the placeholder had).
Row 2 status bar: folder path, the picked node (`<name>: triangle <n> at (x, y, z)` in game
axes as file order x, y, z) and `GlDescription` or the banner reason.
Loading: `Task.Run(() => BuildingScene.Load(BuildingStore.Load(folder, gameRoot)))`, then on
the UI thread set `Scene`, `Fit`, fill the panels; failures go to the status bar and EditorLog
and the window stays open. Reload repeats it.

### build.ps1 (fix a defect found by Fable, then extend)
`buildingEditor.exe` is a GUI-subsystem executable: invoked as `& $exe --self-test`, PowerShell
returns at once, shows no output and `$LASTEXITCODE` is stale, so the script's self-test step
proved nothing. Replace it with the launcher's pattern (GuiInjector\build.ps1 line 40):
    $logs = Join-Path $target 'logs'; New-Item -ItemType Directory -Force -Path $logs | Out-Null
    $run = Start-Process -FilePath $exe -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru -RedirectStandardOutput (Join-Path $logs 'self-test.stdout.log') -RedirectStandardError (Join-Path $logs 'self-test.stderr.log')
    Get-Content (Join-Path $logs 'self-test.stdout.log') | Select-Object -Last 1
    if ($run.ExitCode -ne 0) { throw "Self-test failed (exit $($run.ExitCode)); see $logs\self-test.stdout.log" }
and add the same pattern for `--screenshot (Join-Path $logs 'phase1.png')` (exit code 0 required,
its stdout line printed). `dotnet run` and `Start-Process` with redirection both receive the
output; only the bare `&` invocation loses it.

### App
`Program.Main`: `--screenshot <png>` opens `EditorWindow` on the fixed (or `--building`)
folder, waits for `Loaded`, then `RequestScreenshot`; on capture saves the PNG (creates the
folder), prints `screenshot: <w>x<h>, <n> distinct colours` where n counts distinct RGB values
on a 64x64 sample grid, exits 0; exits 3 when n < 32 (blank frame), exits 2 with a message
after 15 s without a capture or when GL is unavailable (banner). Use
`ClassicDesktopLifetime` with `ShutdownMode.OnExplicitShutdown` and `Environment.ExitCode`.
`--self-test` unchanged. The windowed default opens `EditorWindow`. `PlaceholderWindow.cs`
is deleted.

### Tests (add to the T1 suite; same output format)
13. viewport.scene: `BuildingScene.Load` on the fixture → 4 meshes, interleaved length =
    vertexCount * 8, indices unchanged, ground_slab has 18 unique edges (36 indices, 12
    triangles: check it against your own edge builder on a single quad = 5 edges), material 0
    named two_floor_test with a 1024x1024 Diffuse; a LoadedBuilding whose texture path is
    wrong yields Problem and grey colour instead of an exception.
14. viewport.grid: GridLines for the fixture bounds returns a multiple of 6 floats, minor
    lines first, at least one major line at x = 0 and one at z = 0.
15. viewport.pick: a ray straight down through the centre of upper_slab's bounds hits
    upper_slab with cutHeight +inf; with cutHeight 1.0 the hit (if any) is not upper_slab.
16. viewport.shader: `ShaderDialect.Adapt` on the mesh shaders gives `#version 100` first line
    for an ES 3.0 GlVersion with the ES 1.00 tokens intact, and `#version 150` for a desktop
    3.2 core GlVersion with no `attribute`, `varying`, `gl_FragColor` or `texture2D(` left and
    exactly one `out vec4 fragColor`.
17. viewport.bindings: `GlBindings` constants spot check (GL_BLEND 0x0BE2, GL_LINES 1,
    GL_REPEAT 0x2901, GL_UNPACK_ALIGNMENT 0x0CF5).

## Context to read
- docs\agent-work\phase-1\T1-formats-and-skeleton.md and T1-corrections.md (the camera
  conventions pinned there: drag down raises the camera, pan drags the world, WASD moves on the
  ground plane), then Editor\Viewport\Geometry.cs,
  Editor\Viewport\ViewportCamera.cs, Editor\Sources\BuildingStore.cs, Editor\Formats\SceneModel.cs,
  Editor\Formats\DdsImage.cs, Editor\EditorLog.cs, Editor\Tests\*, App\Program.cs, App\EditorApp.cs.
- docs\reference\avalonia-opengl-api.md (the exact Avalonia API), docs\reference\Avalonia3DViewer\
  Controls_GLViewport.cs lines 60-120 (size and scaling), 250-330 (init), 460-490 (render entry),
  780-900 (pointer and key handling) and Rendering_Camera.cs; that project uses Silk.NET for
  GL, which we do not: only its Avalonia plumbing is a model. Rendering_ShaderCompat.cs for
  the dialect idea.
- GuiInjector\Program.cs and MainWindow.cs lines 1-120 for the window and theme conventions.

## Files and ownership
May change or create: everything under the working directory except docs\agent-work\ and
docs\reference\ (read only, apart from your report file). New files: Editor\Viewport\GlBindings.cs,
GlProgram.cs (or inside GlBindings.cs), ShaderDialect.cs, BuildingScene.cs, BuildingViewport.cs,
ViewportOverlay.cs, BuildingViewportHost.cs, Editor\Ui\EditorWindow.cs, Editor\Tests\ViewportTests.cs.
Shaders are C# string constants in a `Viewport\Shaders.cs`. Must not change: T1's Formats,
Sources, Geometry, ViewportCamera contracts (bug fixes allowed, named in the report), packages
(no new PackageReference; Avalonia 11.3.21 only). Never: launcher files, the game folders.

## Implementation freedom
Buffer layout details, how uploads are queued, the exact shader text, label styling, the
edge builder, how the timer is implemented, file split of the viewport (keep files under
about 600 lines; the viewport may be two partial files).

## Verification (run by the worker; Fable reruns the main commands once)
- `dotnet build Editor\WorldOverhaul.BuildingEditor.csproj` → 0 errors
- `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj` → 0 errors
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test` → all PASS, 0 failed
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --screenshot artifacts\phase1.png`
  → exit 0, the printed line with n >= 32, file exists and is larger than 20 KB; paste the
  line and the size in the report; also paste the last 30 lines of App\bin\...\logs\building_editor.log
  (the GL description line and any GL error lines must appear there; zero GL error lines expected).
Do not run the windowed mode without `--screenshot`. Allow rules: as in T1.

## Budget, checkpoint and stop rules
Budget: up to 300 turns. Milestones: bindings and dialect with tests; scene with tests;
viewport rendering the grid alone (screenshot); meshes textured; wire, cut, picking, overlay,
host banner; window; screenshot mode green. If the screenshot stays blank after real
debugging (check the log for compile errors, GL errors, the fb binding, the viewport size
and the camera near/far), report the evidence rather than loosening D3. No nested agents, no
permission changes, no commits. If interrupted, leave a checkpoint section in the report.

## Required return
STATUS; task ID and workspace; changed paths and behaviour; each verification command with
exit status and salient output (self-test summary line, the screenshot line and file size, the
log tail); outstanding risks and decisions for Fable; a resume checkpoint if unfinished.
