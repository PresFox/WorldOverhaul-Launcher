# T1: Building Editor skeleton, model formats, store, geometry, camera, self-tests

## Assignment
Executor: deepseek worker (model deepseek-flash, effort high, max turns 250)
Phase: 1 (one building on screen)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
Read-only inputs (never edit anything there):
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\GuiInjector
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\assets\two_floor_test\tools
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\tools\nmf_viewer
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\workshop_wip\9000000042
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\buildings
Baseline: this directory contained only docs\agent-work\ when you started. Everything else you
  create here is yours. No Git; there is nothing to stash or commit.
Dependencies: none.
Report path: docs\agent-work\phase-1\T1-report.md (write it, and also return it as your reply).

Game root (the folder holding SOVIET64.exe): C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev
The fixed building: <game root>\media_soviet\workshop_wip\9000000042\two_floor_test

## Goal and non-goals

Goal: a standalone .NET 8 / Avalonia 11.3.21 application, split into a class library and a
thin host, that can load one building from disk (building.ini, renderconfig.ini, NMF model,
MTL materials, DDS textures) into an in-memory scene model, with the pure geometry and camera
code the 3D viewport will use next, a self-test suite that proves all of it, and a placeholder
window that shows the loaded building's text and mesh summary. This is the foundation of a
native replacement for the web tool in tools\nmf_viewer; the web tool is reference only.

Non-goals (a later task does these): any OpenGL rendering, the real editor window, editing or
saving building.ini, the Open dialog, other buildings, writing NMF, integration into the
WorldOverhaul launcher.

## Done when
- D1 `dotnet build Editor` and `dotnet build App` succeed with zero warnings treated as errors
  off (warnings allowed, errors not) from the working directory.
- D2 `dotnet run --project App -- --self-test` prints one `PASS`/`FAIL`/`SKIP` line per check,
  a final `<passed>/<total> checks, <failed> failed, <skipped> skipped` line, and exits 0 with
  zero failures. Fixture checks must run (the game root is discoverable from the App's bin
  folder by walking up to SOVIET64.exe), not skip.
- D3 `dotnet run --project App` opens a window titled "Building Editor" showing the fixed
  building's folder path, its building.ini text read-only, and one line per mesh with vertex
  and triangle counts and the material name. Do NOT launch the windowed mode yourself: you
  cannot observe or close a window, and a stranded process would block later builds. Fable
  checks D3 after review. Make it correct by construction, and let D2 cover everything the
  window shows (the store load and the mesh summary lines).
- D4 The NMF reader parses every file in <game root>\media_soviet\buildings\*.nmf (hundreds of
  native "B3DMH" files) and every file in tools\nmf_viewer\samples\*.nmf and
  tools\nmf_viewer\samples_material\*.nmf ("fromObj" files) with at least one mesh each, all
  indices in range and finite bounds. Any file that does not parse is listed in the report
  with its reason; the expected count of failures is zero.
- D5 build.ps1 exists (see Contracts) and its content is correct; running it is Fable's job.

## Contracts

### Projects and layout (create exactly these)

    Editor\WorldOverhaul.BuildingEditor.csproj     class library, net8.0, Nullable, ImplicitUsings,
                                                    AllowUnsafeBlocks true, RestorePackagesWithLockFile true,
                                                    PackageReference Avalonia 11.3.21, Avalonia.Headless 11.3.21
    Editor\Formats\SceneModel.cs, NmfReader.cs, MtlMaterials.cs, DdsImage.cs, RenderConfig.cs
    Editor\Sources\PathGuard.cs, BuildingStore.cs, GameRoot.cs
    Editor\Viewport\Geometry.cs, ViewportCamera.cs
    Editor\EditorLog.cs
    Editor\Tests\BuildingEditorTests.cs            (+ more files under Tests\ if you want one per suite)
    App\WorldOverhaul.BuildingEditor.App.csproj    WinExe, net8.0, AssemblyName buildingEditor,
                                                    RuntimeIdentifier win-x64, SelfContained true, Nullable,
                                                    ImplicitUsings, RestorePackagesWithLockFile true,
                                                    ApplicationManifest app.manifest (copy GuiInjector\app.manifest),
                                                    PackageReference Avalonia.Desktop 11.3.21, Avalonia.Themes.Fluent 11.3.21,
                                                    ProjectReference ..\Editor\WorldOverhaul.BuildingEditor.csproj
    App\Program.cs, App\EditorApp.cs, App\PlaceholderWindow.cs, App\app.manifest
    build.ps1
    README.md                                      one page: what this is, how to build, run, test

Package versions must be exactly 11.3.21 (the launcher's versions; see
GuiInjector\WorldOverhaul.Injector.csproj and packages.lock.json). No other packages.
Namespaces: WorldOverhaul.BuildingEditor, .Formats, .Sources, .Viewport, .Tests; App code in
WorldOverhaul.BuildingEditor.App. Use System.Numerics (Vector2, Vector3, Vector4, Matrix4x4).
Public types are `public`; helpers `internal`. Sealed records for data.

### Formats\SceneModel.cs

    public readonly record struct SceneRange(int FirstIndex, int IndexCount, int MaterialIndex);
    public sealed record SceneMesh(string Name, Vector3[] Positions, Vector3[] Normals,
        Vector3[]? Tangents, Vector3[]? Binormals, Vector2[]? Uvs, ushort[] Indices,
        SceneRange[] Ranges, Bounds3 Bounds)
    { public int TriangleCount => Indices.Length / 3; }
    public sealed record SceneModel(string Signature, IReadOnlyList<string> MaterialNames,
        IReadOnlyList<SceneMesh> Meshes, Bounds3 Bounds);

Normals are never null: recompute flat-shaded per-vertex normals from triangles when the file
has none. Bounds are measured from the positions, not copied from the file.

### Formats\NmfReader.cs

    public static SceneModel Read(byte[] bytes, string sourceName);
    public static SceneModel Read(string path);   // rejects files above 64 MiB

Two signatures share one layout: "fromObj\0" (converter output) and "B3DMH\0" (native game
files). Follow the JavaScript parser in tools\nmf_viewer\app.js lines 730-830 exactly: it was
written from the engine loader decompile and parses every native file. Also read the docstring
of assets\two_floor_test\tools\obj_to_nmf.py (lines 1-79), which documents the fromObj layout
byte by byte. Facts you must honour:

- Header: char[8] signature, u32 materialCount at 0x08, u32 objectCount at 0x0C, u32 total size
  at 0x10 (never used to bound parsing), material records at 0x14, 0x40 bytes each
  (char[48] NUL-padded name, then four u32).
- Records are packed with no padding. Record: i32 type at +0 (0 geometry, 1 transform, 2 skip),
  i32 length at +4, char[64] node name at +8, u32 at +0x48, two f32[16] matrices at +0x4C and
  +0x8C, bbox min f32[3] at +0xCC and max at +0xD8, and for type 0 a u32 draw-group count at
  +0xE4 followed by the draw groups at +0xE8. app.js shows how the walk uses the length word
  for each type and how native files differ from fromObj files (see also the comment and
  arithmetic in GuiInjector\NmfDimensions.cs, `end=offset+size-(native?4:0)`). Tolerate a
  trailing truncated non-geometry record at end of file (some native files end that way).
- Draw group: u32 groupLength (0x1C header + payload), u32 vertexCount, u32 indexCount
  (use indexCount minus indexCount modulo 3), u32 subGroupCount, u32 extraStreamSetCount,
  u32 vertexFlags, u32 extraStreamFlags. Payload streams, each gated on vertexFlags, with NO
  alignment padding between them: u16 index[indexCount]; f32x3 position[vertexCount] always;
  f32x3 normal (flag 0x8); f32x3 tangent (0x10); f32x3 binormal (0x20); f32x2 uv per UV set
  for flags 0x100, 0x200, 0x400, 0x800 (keep set 0 only); the per-triangle f32x4 plane and
  f32x6 AABB (0x40000); then subGroupCount records of 12 bytes (u32 firstIndex, u32 indexCount,
  u16 materialIndex, i16 extra) each followed by `extra` u16 values. Implement every flag
  app.js implements, in the same stream order; an unknown flag is an error that names the flag
  and the file. NOTE: the older code in NmfDimensions.cs and the web viewer once aligned the
  position stream to 4 bytes after the indices; the loader does not, so do not.
- Node name is the SceneMesh name (this is what building.ini's $COST_WORK_BUILDING_NODE
  matches). Several draw groups in one record become several SceneMeshes named
  `<node>`, `<node>#2`, ... Sub-groups become SceneRanges.
- Validation: 65 536 vertices maximum per group, every index below vertexCount, finite
  positions, streams within the record, otherwise throw InvalidDataException naming the
  file, record index and what was wrong.

### Formats\MtlMaterials.cs

    public sealed record MaterialDefinition(string Name, string? DiffuseTexture,
        bool DiffuseRelativeToMtl, Vector4? DiffuseColor);
    public static IReadOnlyList<MaterialDefinition> Parse(string text);

Game grammar (see the fixture two_floor_test.mtl and media_soviet\buildings\*.mtl): a block
starts with `$SUBMATERIAL <name>`, contains `$TEXTURE <slot> <path>` (path relative to
media_soviet), `$TEXTURE_MTL <slot> <path>` (path relative to the MTL's own folder),
`$DIFFUSECOLOR r g b a`, other `$...` lines to ignore, and ends with `$END`. Slot 0 is the
diffuse texture. Also accept the Wavefront form: `newmtl <name>`, `map_Kd <path>` (relative
to the MTL folder), `Kd r g b`. Tokens are case-insensitive; blank lines and lines starting
with `//` or `#` are ignored. Materials are returned in file order (that order is the NMF
material index).

### Formats\DdsImage.cs

    public sealed record RgbaImage(int Width, int Height, byte[] Rgba);   // top-down, 4 bytes per pixel
    public static RgbaImage Decode(byte[] dds, string sourceName);
    public static RgbaImage Downsample(RgbaImage image, int factor);      // box filter

Standard 128-byte DDS header. Decode mip level 0 only. Support fourCC DXT1 (with the
colour-key transparent mode when c0 <= c1), DXT3, DXT5, and uncompressed RGB/RGBA with
bit masks at 24 and 32 bits per pixel. Reject the DX10 extended header, dimensions above
4096, and truncated data, with InvalidDataException naming the file.

### Formats\RenderConfig.cs

    public sealed record RenderConfig(string? Model, string? Material, IReadOnlyList<string> Lines);
    public static RenderConfig Parse(string text);

The first whitespace-separated token of a line is the key, case-insensitive; keep `MODEL`
and `MATERIAL` values (paths relative to the building folder); keep all lines verbatim.

### Sources\PathGuard.cs

    public static string Within(string root, string relative);

Mirror GuiInjector\Configuration.cs lines 26-40 exactly (rooted paths rejected, result must
stay under the root, reparse points rejected on the directory chain and the file).

### Sources\GameRoot.cs

    public static string Discover();                 // walk up from AppContext.BaseDirectory, then Environment.CurrentDirectory, looking for SOVIET64.exe; throws IOException with advice to pass --game-root
    public static string MediaRoot(string gameRoot); // <gameRoot>\media_soviet

### Sources\BuildingStore.cs

    public sealed record TextureRef(string MaterialName, string DeclaredPath, string? ResolvedPath, string? Problem);
    public sealed record LoadedBuilding(string Folder, string IniPath, byte[] IniBytes, string IniText,
        RenderConfig RenderConfig, string ModelPath, string? MaterialPath, SceneModel Model,
        IReadOnlyList<MaterialDefinition> Materials, IReadOnlyList<TextureRef> Textures);
    public static LoadedBuilding Load(string folder, string gameRoot);

Rules: building.ini required (at most 8 MiB; text decoded as UTF-8, falling back to Latin-1
when the bytes are not valid UTF-8, and a leading BOM stripped from IniText only);
renderconfig.ini optional; MODEL and MATERIAL paths resolve relative to the folder through
PathGuard; when renderconfig.ini or MODEL is absent use the single *.nmf in the folder (and
the single *.mtl), an error if there are several or none. Textures: `$TEXTURE` paths resolve
against the media root, which is the nearest ancestor of the folder named media_soviet, or
<gameRoot>\media_soviet when there is none; a path starting with `workshop_subscribed/`
resolves under <steamapps>\workshop\content\784150\ (steamapps is the grandparent of the
game root); `$TEXTURE_MTL` paths resolve against the MTL's folder. A missing texture is not
an error: record it in TextureRef.Problem. Every error names the file it concerns.

### Viewport\Geometry.cs (no Avalonia types)

    public readonly record struct Bounds3(Vector3 Min, Vector3 Max)   // Center, Extent, IsEmpty, Union, FromPoints, Expand(float)
    public readonly record struct Ray(Vector3 Origin, Vector3 Direction);   // Direction normalised
    public static class Pick {
        bool Triangle(in Ray ray, Vector3 a, Vector3 b, Vector3 c, out float t);          // Moller-Trumbore, both faces
        bool Mesh(in Ray ray, SceneMesh mesh, float cutHeight, out float t, out int triangle); // skip triangles with any vertex above cutHeight; cutHeight = float.PositiveInfinity disables
        bool Plane(in Ray ray, float y, out float t); }
    public static class Project {
        Vector2? ToScreen(Vector3 world, in Matrix4x4 viewProjection, float width, float height); // null behind the camera
        Ray Unproject(Vector2 screen, float width, float height, in Matrix4x4 inverseViewProjection); }

Matrix convention: System.Numerics row-vector convention, `viewProjection = view * projection`,
clip = `Vector4.Transform(new Vector4(p, 1), viewProjection)`. Document this in the file: the
viewport will upload these matrices to GLSL as they are in memory (transpose = false) and
multiply `matrix * vec4(position, 1.0)`, which is correct for this convention.

### Viewport\ViewportCamera.cs (no Avalonia types)

    public sealed class ViewportCamera {
        Vector3 Target; float Yaw = 0.72f; float Pitch = 0.48f; float Distance = 60f; float FovY = 50 degrees in radians;
        Vector3 Eye { get; }              // from target, yaw, pitch, distance
        float Near => MathF.Max(0.05f, Distance / 200f);   float Far => MathF.Max(2000f, Distance * 20f);
        Matrix4x4 View();  Matrix4x4 Projection(float aspect);  Matrix4x4 ViewProjection(float aspect);
        void Fit(Bounds3 bounds);         // target = centre; distance so the bounding sphere fits with a 1.1 margin: radius / sin(FovY / 2) * 1.1
        void Orbit(float dxPixels, float dyPixels);   // yaw += dx * 0.008; pitch clamped to [0.05, 1.5] radians
        void Zoom(float steps);           // distance *= 0.9^steps, never below 1
        void Pan(float dxPixels, float dyPixels);     // move the target in the screen plane, scaled by distance
        void Move(float forward, float right, float up, float seconds); // WASD/QE, speed = distance * 0.6 m/s
    }

Ground rule: after every operation the eye's Y stays at or above 0.3 and the target's Y at or
above 0. Near plane rule as written (the viewport's depth buffer is 16-bit).

### EditorLog.cs

    public static class EditorLog { public static Action<string>? Sink; static void Write(string message);
        static void WriteException(string stage, Exception ex); static T Run<T>(string stage, Func<T> action); }

Lines are timestamped; Run logs START, COMPLETE with elapsed milliseconds, or ERROR with the
exception, then rethrows. The App sets Sink to append to `logs\building_editor.log` beside
the executable (create the folder; swallow write failures).

### Tests\BuildingEditorTests.cs

    public static int Run(string? gameRoot);   // returns 0 when no check failed

Each check prints `PASS <suite.name>`, `FAIL <suite.name>: <message>` or `SKIP <suite.name>:
<reason>`; the last line is `<passed>/<total> checks, <failed> failed, <skipped> skipped`.
A check that throws is a FAIL with the exception message. Fixture checks skip only when the
file they need does not exist. Required checks:

1. nmf.synthetic: build a minimal fromObj file in memory with a small test-only writer
   (one material, one node "box", one draw group, flags 0x4013A, 4 vertices, 2 triangles, the
   layout of obj_to_nmf.py); Read returns 1 mesh named "box", 4 vertices, 6 indices, material
   ["mat"], expected bounds; the same bytes truncated by 10 bytes throw; an index set to 9
   throws; a wrong signature throws.
2. nmf.fixture: <fixed building>\two_floor_test.nmf -> signature fromObj, materials
   ["two_floor_test"], meshes in order ground_slab (24 vertices, 36 indices), upper_slab (48, 72),
   ramp_deck (72, 108), structure (384, 576); bounds x in [-18, 18], z in [-24.3, 20.5], max y
   4.6 (tolerance 0.001); normals present.
3. nmf.samples: every tools\nmf_viewer\samples\*.nmf and samples_material\*.nmf parses; when an
   .obj with the same stem sits beside it, the total vertex count equals the total number of face
   corners in the OBJ (sum over `f` lines of the number of tokens after `f`).
4. nmf.native: every <game root>\media_soviet\buildings\*.nmf parses with at least one mesh,
   all indices in range, finite bounds; print the number of files; bus_endstation_big.nmf is
   asserted explicitly. List every failing file name in the FAIL message.
5. dds.blocks: a hand-built 4x4 DXT1 block decodes to the expected colours (two-colour block,
   and a colour-key block with transparent pixels); a DXT5 block with a known alpha ramp; a 2x2
   uncompressed 32-bit BGRA image; the DX10 header is rejected; 8192 wide is rejected.
6. dds.fixture: <fixed building>\two_floor_test_asphalt.dds decodes to 1024x1024 and is not
   all zero.
7. mtl.parse: the fixture MTL gives one material two_floor_test with diffuse
   workshop_wip/9000000042/two_floor_test/two_floor_test_asphalt.dds relative to media; a
   `$TEXTURE_MTL` sample sets DiffuseRelativeToMtl; a Wavefront sample parses.
8. renderconfig.parse: the fixture gives MODEL two_floor_test.nmf and MATERIAL two_floor_test.mtl.
9. store.load: the fixed building loads with 4 meshes, 1 material, one TextureRef whose
   ResolvedPath exists; a temp folder with only building.ini and one copied NMF loads through
   the single-file fallback; a temp folder without building.ini fails with a message containing
   "building.ini". Temp folders go under Path.GetTempPath() and are deleted afterwards.
10. pathguard: `..\x` escapes and is rejected; a rooted path is rejected; `a\b` under the root
    is accepted.
11. geometry: triangle hit and miss; back face hit; plane hit; project then unproject a
    point on the ground plane returns the same point within 0.001; bounds union and FromPoints.
12. camera: Fit on the fixture bounds puts all eight corners inside the clip volume; Orbit
    changes yaw; pitch clamps; a pitch that would put the eye below ground keeps eye.Y >= 0.3;
    Near follows the rule.

### App

Program.Main(string[] args): `--self-test` runs the tests with the discovered game root (or
`--game-root <dir>`) and returns its exit code; `--game-root <dir>` overrides discovery;
`--building <folder>` overrides the fixed building; otherwise build the Avalonia app the way
GuiInjector\Program.cs does (`AppBuilder.Configure<EditorApp>().UsePlatformDetect().LogToTrace()`,
FluentTheme, light theme variant, ClassicDesktopLifetime) and show PlaceholderWindow. Any
startup exception is logged through EditorLog and shown in a MessageBox-style dialog or written
to stderr, exit code 1. PlaceholderWindow: title "Building Editor", 1100x700, a TextBlock with
the folder path, a read-only TextBox (monospace, scrollable) with IniText, and a ListBox with one
line per mesh: `<name>: <vertices> vertices, <triangles> triangles, material <material name or index>`,
plus one line per TextureRef showing resolved path or problem.

### build.ps1 (working directory root)

    param([switch]$Run)
    $ErrorActionPreference = 'Stop'
    $gameRoot = <four levels above this script>   # ...\SovietRepublic_Dev
    $publish = Join-Path $gameRoot 'WorldOverhaul_build\BuildingEditor\publish'
    dotnet publish (Join-Path $PSScriptRoot 'App\WorldOverhaul.BuildingEditor.App.csproj') -c Debug -r win-x64 --self-contained true -o $publish
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    & (Join-Path $publish 'buildingEditor.exe') --self-test
    if ($LASTEXITCODE -ne 0) { throw 'Self-test failed.' }
    if ($Run) { Start-Process (Join-Path $publish 'buildingEditor.exe') }

## Context to read
- GuiInjector\WorldOverhaul.Injector.csproj, packages.lock.json (versions), app.manifest (copy),
  Program.cs (app bootstrap and argument handling), SelfTests.cs lines 1-110 (the check and
  exit-code style), Configuration.cs lines 18-40 (DiscoverGameRoot and Within), SessionLog.cs
  lines 54-102 (Write/Run style), NmfDimensions.cs (older NMF arithmetic; note its alignment
  mistake). The launcher's code is dense one-liners; you may write normally formatted code, but
  keep its naming, its `IOException`/`InvalidDataException` habit and its message style.
- tools\nmf_viewer\app.js lines 730-830 (the NMF parser to follow), tools\nmf_viewer\samples
  and samples_material (OBJ and NMF pairs for tests).
- assets\two_floor_test\tools\obj_to_nmf.py lines 1-79 (layout docstring) and 207-312 (what a
  writer emits, useful for the synthetic test file).
- media_soviet\workshop_wip\9000000042\two_floor_test\* (the fixed building: building.ini,
  renderconfig.ini, two_floor_test.nmf, .mtl, _asphalt.dds, .nmf_debug which lists the node
  names and counts), media_soviet\buildings\bus_endstation_big.nmf and its material file
  media_soviet\buildings\road_busstation.mtl (named by the `$TYPE bus_endstation_big` block of
  media_soviet\buildings\buildingtypes.ini; native buildings have no renderconfig.ini), plus a
  few other media_soviet\buildings\*.mtl files for the material grammar.

## Files and ownership
May change or create: everything under the working directory except docs\agent-work\ (read
only, apart from your report file).
Must not change: anything under the read-only inputs or elsewhere in the repository. Do not
create files outside the working directory; build output goes to the projects' bin and obj
folders only.
Never: dependency versions other than those named, packages not named, credentials, CI,
launcher files.

## Implementation freedom
Internal structure of the reader (spans, BinaryPrimitives, a small cursor class), how the
tests are organised into files, the exact placeholder layout, the DXT decoding approach, the
synthetic writer used only by tests. Keep files readable and under about 600 lines each.

## Verification (run by the worker; Fable reruns the main commands once)
Working directory: the working directory above.
- `dotnet build Editor\WorldOverhaul.BuildingEditor.csproj` -> Build succeeded, 0 errors
- `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj` -> Build succeeded, 0 errors
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test` -> every
  line PASS (fixture checks must not SKIP on this machine), final line reports 0 failed, exit 0
- Never run the windowed app (no `dotnet run` without `--self-test`, no `buildingEditor.exe`);
  D3 is checked by Fable.
Required test cases: the twelve suites above. Do not weaken a check to make it pass; if a
native NMF file genuinely violates the layout, report it as a finding with the byte evidence.
Allow rules you have: Read, Edit, Write, Glob, Grep, and PowerShell commands starting with
dotnet, git status/diff/log, Get-ChildItem, Get-Content, Get-Item, Test-Path, New-Item,
Select-String, Measure-Object. Anything else is denied; do not try workarounds.

## Budget, checkpoint and stop rules
Budget: up to 250 turns. Milestones in order: projects build empty; formats with tests
green on synthetic data; fixture and native sweeps green; store; geometry and camera; app
placeholder; README and build.ps1. Continue the in-scope test, code and fix loop
autonomously. Report missing contracts, unsafe conflicts, unavailable environment or repeated
failures instead of inventing requirements. No nested agents, no permission changes, no
commits, merges or deploys. If interrupted, leave a checkpoint section in the report.

## Required return
The report from the role prompt, in this order: STATUS (ready_for_review, blocked or failed);
task ID and workspace; changed paths and behaviour; each verification command with its exit
status and salient result (paste the final self-test summary line and any FAIL lines, and the
number of native files parsed); outstanding risks and decisions for Fable; a resume checkpoint
if unfinished. Only Fable accepts.
