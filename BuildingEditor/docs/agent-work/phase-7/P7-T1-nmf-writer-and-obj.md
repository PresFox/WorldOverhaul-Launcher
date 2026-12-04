# P7-T1: NmfWriter, ObjReader, DdsWriter, MtlWriter, ModelConverter (OBJ import by conversion)

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 300)
Phase: 7 (import by conversion), bundle 1 of 2
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
Read-only inputs (never edit anything there):
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\assets\two_floor_test  (obj_to_nmf.py, make_asset.py, verify_samples.py, the fixture outputs)
  - the sample pairs: `Editor\Tests\fixtures\samples\samples` (8 OBJ + 8 NMF) and
    `Editor\Tests\fixtures\samples\samples_material` (3 OBJ + 4 NMF + `final.mtl`), moved there by
    P6-T2; `Fixtures.Samples` / `Fixtures.SamplesMaterial` / `Fixtures.SamplesDirectory` in
    `Editor\Tests\TestSupport.cs` resolve them (SKIP when absent). The samples' DDS textures were
    not copied; the retired web tool `tools\_retired\nmf_viewer` (never edit) still holds them.
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\GuiInjector  (NmfDimensions.cs)
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\buildings  (plant_asphalt_diffuse.dds), media_soviet\paths (asphalt_square.dds), media_soviet\blank*.dds
Baseline: phases 1 to 6 are accepted. Read docs\agent-work\CHECKPOINT.md, then
  docs\agent-work\phase-7\pipeline-map.md in full (section 0 sets the acceptance rule), then
  Editor\Formats\NmfReader.cs, DdsImage.cs, MtlMaterials.cs, RenderConfig.cs, Editor\Tests\NmfTestWriter.cs,
  DdsTests.cs, Editor\Sources\BuildingStore.cs, Editor\Ui\OpenBuildingDialog.cs. No Git.
Dependencies: P6-T2 (done; fixtures moved).
Report path: docs\agent-work\phase-7\P7-T1-report.md (write it, and also return it as your reply).

## Goal and non-goals
Goal: opening an `.obj` converts it into the building folder as `<stem>.nmf`, `<stem>.mtl` and
`<stem>_<image>.dds`, writes or updates `renderconfig.ini`, then loads the result through the one
NMF reader, so the editor shows exactly what the game loads. The NMF writer is a port of
`obj_to_nmf.py` whose output is byte-identical to the Python writer's; the official sample NMFs
are matched under `verify_samples.py`'s tolerance. Non-goals (P7-T2): glTF/GLB (SharpGLTF).

## Done when
- D1 builds; `--self-test` green with the suites below.
- D2 `convert.python-identity`: for every sample OBJ with a Python-produced reference
  (`<stem>.py.nmf`, which you generate once with `python obj_to_nmf.py <obj> <out>` into
  `Editor\Tests\fixtures\samples\python\` and keep as fixtures) and for
  `two_floor_test_src.obj` (reference `WorldOverhaul\assets\two_floor_test\two_floor_test.nmf`,
  58052 bytes), the C# writer's bytes equal the reference bytes exactly. Print the count.
- D3 `convert.official-tolerance`: every official sample pair matches under the ported
  `verify_samples.py` rules (tail skipped, names to the NUL, floats within 1e-4, tangent/binormal
  sign flips where the reference is ~0, plaza known stale); print the per-file results like the
  Python script.
- D4 `convert.launcher`: `NmfDimensions.Parse` (copy the method into the test as a private
  port, or reference the file's logic; no ProjectReference to the launcher) accepts every writer
  output and returns extents equal to `NmfReader.Read(bytes).Bounds` sizes; an odd triangle count
  is refused by the writer with a clear message before the launcher could misread it.
- D5 DDS: `DdsWriter` output for the fixture texture decodes with `DdsImage.Decode` to the same
  pixels the Python tile decodes to within the DXT1 quantisation of your encoder (measure the
  mean absolute error, report it, assert it is below 8/255), and the 128-byte header equals the
  Python header byte for byte for 1024x1024 (flags 0xA1007, caps 0x401008, linear size, mip
  count 11, 8-byte 2x2 and 1x1 levels).

## Amendments after phases 5 and 6 (read first; where they differ from the contracts below, they win)
- Delivered shapes to build on: `BuildingLocation(Source, Name, Detail, Folder, IniPath,
  RenderConfigPath, RenderConfigLines, MediaRoot, WorkshopRoot, Writable, Openable, Modified,
  Disabled)` in `Editor\Sources\BuildingSources.cs`; `BuildingSources.FolderLocation` marks a folder
  `Openable` only when `renderconfig.ini` exists (else `Disabled = "no renderconfig.ini"`), and the
  dialog greys disabled rows; `BuildingStore.Load(BuildingLocation)` / `LocationOf(folder, gameRoot)`;
  `EditorWindow.BeginLoad()` → `LoadSceneAsync(generation)` → `LoadCore(location)` (on `Task.Run`)
  → `BuildingStore.Load(location)` + `BuildingScene.Load`; `EditorWindow.OpenLocationAsync(location)`
  swaps the building after the dirty check; `EditorWindow.Location` is the current building;
  `EditorEnvironment` (P6-T1, accepted) is the record `EditorEnvironment(string GameRoot,
  Func<IReadOnlyList<WorkshopInventoryItem>?>? WorkshopItems = null, Action<string>? Log = null,
  string? WorkshopCachePath = null)` in `Editor\EditorEnvironment.cs`; `EditorWindow(EditorEnvironment
  environment, BuildingLocation initial)`, `OpenBuildingDialog(EditorEnvironment)` and
  `BuildingSources(EditorEnvironment, string? workshopContentRoot = null)` take it, and the window
  keeps it in `_environment` for its Open dialog. `EditorWindow.TryCloseAsync()` and `IsClosed` exist
  for the launcher; do not change them. The launcher (`src\GuiInjector`, read-only for you) now
  references the Editor project, so a public-surface change breaks its build: add, never rename.
  The editor's counts after P6-T1: `--self-test` 48 checks, `--ui-smoke-test` 30 checks.
- Open flow, adjusted to those shapes: `FolderLocation` also marks a writable folder openable
  when it holds no `renderconfig.ini` but exactly one convertible model file
  (`ModelConverter.IsConvertible`), with `Detail` ending in " · converts on open" and no
  `Disabled`; `LoadCore(location)` runs `ModelConverter.ConvertObj` first in that case (status
  bar "Converting <file>…" through the existing status cell; the confirmReplace callback is never
  needed there because no NMF exists yet), then loads as usual. The "Import model…" tool-bar
  button (Name "ImportModelButton", enabled only for a writable building) opens a file picker
  (`.obj`; P7-T2 adds `.gltf`/`.glb`), converts into `Location.Folder` on `Task.Run` (an existing
  `<stem>.nmf` asks "Replace?" with the underground import's dialog idiom in
  `EditorWindow.Underground.cs`), rewrites `renderconfig.ini` and calls `BeginLoad()`. Give the
  window a `Func<Task<string?>>? PickModelFile` seam (like `ConfirmDiscard`) so the smoke test can
  answer the picker without a dialog, and add one `ui.import.obj` smoke check on a temp copy of
  the fixture folder (its nmf/mtl/dds removed, the OBJ and a Wavefront mtl + png placed): after
  the import the window shows the four meshes and `renderconfig.ini` names the new files.
  `TotalChecks` grows accordingly (30 after phases 5 and 6).
- The decode callback for png/jpg/bmp: the UI layer supplies `Func<string, RgbaImage?>`; use the
  phase 3 `PngImage` decoder for `.png` and Avalonia's `Bitmap` (already referenced by the
  library) for `.jpg`/`.bmp`, inside `EditorWindow`, never inside `Formats\Convert`.
- Deletion is blocked in your sandbox: leave artifacts in place; Fable moves them out.

## Contracts (namespace WorldOverhaul.BuildingEditor.Formats.Convert, folder Editor\Formats\Convert; all pure, no Avalonia)

### ObjReader.cs (port of parse_obj, lines 130-204)
    public sealed record ObjMesh(string Name, int MaterialIndex, IReadOnlyList<Vector3d> Positions, IReadOnlyList<Vector3d> Normals, IReadOnlyList<(double U, double V)> Uvs, IReadOnlyList<(int A, int B, int C)> Triangles);
    public sealed record ObjModel(IReadOnlyList<string> Materials, IReadOnlyList<ObjMesh> Meshes);
    public readonly record struct Vector3d(double X, double Y, double Z);      // doubles end to end; cast to float only in the writer
    public static class ObjReader { public static ObjModel Parse(string text, string sourceName); public static ObjModel Read(string path); }
Rules: the map's section 1 verbatim (UTF-8 with replacement, one vertex per corner, fan from the
last corner, `1 - v` flip at append, negative indices, `Object` default name and lost pre-`o`
usemtl, materials in first-appearance order, mid-object switch -> InvalidDataException with the
Python message, empty objects dropped, no axis change, "{source} contains no faces").

### NmfWriter.cs (port of build_group/build_object/build_nmf, lines 207-313)
    public static class NmfWriter
    {
        public const uint VertexFlags = 0x4013A;
        public static byte[] Write(ObjModel model);                 // exact layout of the map's section 1; > 65536 vertices -> InvalidDataException "object {name} has {n} vertices; NMF indices are uint16"; odd triangle count in any mesh -> InvalidDataException naming the mesh ("keep triangle counts even: the launcher's NmfDimensions aligns the position stream to 4 bytes")
        public static byte[] Write(SceneModel scene);               // the same writer over the reader's model (for round trips; tangents recomputed as for OBJ when absent)
    }
All maths in double (`Math.Sqrt`, hand-written cross/normalize), `BinaryWriter` little endian,
strings latin1 with replacement, `[:47]`/`[:63]` truncation, identity matrices, bounds from the
raw corner positions, plane from the winding, `1e-12` on the length, the degenerate fallback
axis rule, binormal = normalize(t x n).

### DdsWriter.cs
    public static class DdsWriter
    {
        public static byte[] EncodeDxt1(RgbaImage image, bool mipChain = true);   // header exactly as make_asset.py (0xA1007 / 0x401008 / linear size / mip count), levels down to 1x1 (8 bytes each below 4x4), box-filtered mips (DdsImage.Downsample); DXT1 encoder: per 4x4 block choose the two endpoints from the block's min/max luminance-projected colours (or the principal axis), 4 palette entries, nearest index; opaque only
        public static byte[] EncodeDxt5(RgbaImage image, bool mipChain = true);   // DXT5 alpha block (8-entry interpolated alphas) + the DXT1 colour block; used when any pixel alpha < 255
        public static byte[] Encode(RgbaImage image);                             // DXT5 when the image has alpha else DXT1
    }
Dimensions must be powers of two up to 4096 (resize is the caller's job; refuse others).

### MtlWriter.cs (material_mtl, lines 296-311)
    public static class MtlWriter { public static string Write(IReadOnlyList<(string Name, string DiffuseRelativeToMedia)> materials); }
One `$SUBMATERIAL` block per material in NMF order: `$TEXTURE 0 <diffuse>`, `$TEXTURE 1 blankspecular.dds`,
`$TEXTURE 2 blankbump.dds`, blank line, the three colour lines (0.850000 / 0.350000 / 0.850000
with alpha 1.000000), blank, `$SPECULARPOWER 2.000000`, blank, `$END`, newline; identical to the
fixture's `two_floor_test.mtl` for one material.

### ModelConverter.cs
    public sealed record ConversionResult(string NmfPath, string MtlPath, IReadOnlyList<string> TexturePaths, IReadOnlyList<string> Warnings);
    public static class ModelConverter
    {
        public static bool IsConvertible(string path);                       // .obj (P7-T2 adds .gltf/.glb)
        public static ConversionResult ConvertObj(string objPath, string buildingFolder, string mediaRoot, Func<string, bool>? confirmReplace = null);
        // reads the OBJ and its Wavefront .mtl (map_Kd only) beside it; textures: png/jpg/bmp decoded through Avalonia's Bitmap in the UI layer are NOT available here: accept .dds (copied as is) and .png/.jpg/.bmp through a `Func<string, RgbaImage?> decodeImage` parameter the UI supplies (PngImage from phase 3); resize non-power-of-two images to the next lower power of two (box filter) with a warning; missing texture -> a warning and no $TEXTURE 0 path (write `blankdiffuse.dds`)
        // writes <stem>.nmf, <stem>.mtl, <stem>_<imageStem>.dds into the building folder (atomic, PathGuard containment, refuses native/read-only folders); an existing <stem>.nmf asks confirmReplace (false -> InvalidOperationException "cancelled")
        // renderconfig.ini: created from the make_asset.py template (map section 2) when absent, with MODEL/MATERIAL set; when present only the MODEL and MATERIAL lines are rewritten (or inserted after the first line), every other line kept byte for byte
    }

### Open flow
`OpenBuildingDialog` / the window's open path: when the chosen building folder holds no
renderconfig.ini but exactly one `.obj`, or when the user picks an `.obj` through a new
"Import model..." button (file picker; writable folders only), run the conversion on `Task.Run`
with progress in the status bar, then load the folder as usual. Native buildings never convert.

### Tests (suites convert.obj, convert.writer, convert.python-identity, convert.official-tolerance, convert.launcher, convert.dds, convert.mtl, convert.renderconfig, convert.flow)
- convert.obj: a quad fans to (0,1,3),(1,2,3); `1 - v`; negative indices; the "Object" default;
  the lost pre-`o` usemtl; the mid-object switch message; empty objects dropped; no-usemtl -> 0
  materials.
- convert.writer: cube.obj -> 2252 bytes with the record arithmetic of the map (payload 1908,
  group 1936, record 2168); flags 0x4013A; 65536 vertices allowed, 65537 refused; odd triangle
  count refused.
- convert.python-identity: D2. convert.official-tolerance: D3. convert.launcher: D4.
- convert.dds: D5 plus a 4x4 solid-colour block encodes to the expected two endpoints; DXT5 for
  an image with alpha decodes back to alpha within 8/255.
- convert.mtl: one material equals the fixture's two_floor_test.mtl bytes (given the fixture's
  diffuse path); two materials -> two blocks.
- convert.renderconfig: absent -> the template with the stem; present with extra lines -> only
  MODEL/MATERIAL change.
- convert.flow: on a temp copy of the fixture folder without its nmf/mtl/dds and with
  `two_floor_test_src.obj` (+ a Wavefront mtl naming a png you write), ConvertObj produces the
  three files, renderconfig points at them, and `BuildingStore.Load` + `NmfReader` open the
  result with 4 meshes named ground_slab, upper_slab, ramp_deck, structure.

## Context to read
pipeline-map.md (all), obj_to_nmf.py (all), verify_samples.py (all), make_asset.py 275-435,
NmfDimensions.cs (all), Editor\Formats\NmfReader.cs, DdsImage.cs, Editor\Tests\NmfTestWriter.cs,
DdsTests.cs, the fixture folder `WorldOverhaul\assets\two_floor_test`.

## Files and ownership
May create: Editor\Formats\Convert\*.cs, Editor\Tests\ConvertTests*.cs, Editor\Tests\fixtures\samples\python\*.py.nmf
(generated once by the Python script; say the python version). May change: Editor\Sources\BuildingStore.cs
(additions), Editor\Ui\OpenBuildingDialog.cs and EditorWindow*.cs (the import button and open
flow only), App\Program.cs (`--convert <obj> <folder>` switch for Fable's manual check), README,
status.md. Must not change: NmfReader, the read-only inputs, the launcher. No new packages.
Allowed commands add `python` (for generating the references only).

## Verification
- both builds; `--self-test` green (print the identity and tolerance counts)
- `dotnet run ... -- --convert <temp copy of two_floor_test_src.obj> <temp folder>` exits 0 and the produced NMF's SHA-256 equals the fixture NMF's (report both hashes)
- no windowed runs

## Budget and stop rules
Up to 300 turns. Never emit more than about 250 lines of code in one response (the 32,000
output-token cap discards the whole response): Write a file's first part, then append the rest
with Edit calls of at most ~200 lines each. Milestones: ObjReader + NmfWriter + identity;
tolerance port + launcher check; DdsWriter; MtlWriter + renderconfig + ModelConverter; open
flow + `--convert`; docs. If identity fails on one sample, dump the first differing offset and
section (port `sections()`), fix the maths (double!) and report the cause; never widen D2.

## Required return
STATUS; changed paths; commands with exit status and salient output (identity count, tolerance
lines, DDS error, hashes); decisions for Fable; resume checkpoint if unfinished.
