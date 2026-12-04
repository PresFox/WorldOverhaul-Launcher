# P7-T2: glTF and GLB import through SharpGLTF

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 250)
Phase: 7 (import by conversion), bundle 2 of 2
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
Read-only inputs: WorldOverhaul\assets\two_floor_test, WorldOverhaul\src\GuiInjector, media_soviet (as in P7-T1).
Baseline: P7-T1 accepted (OBJ conversion, DDS/MTL writers, ModelConverter). Read CHECKPOINT.md,
  docs\agent-work\phase-7\pipeline-map.md section 6, P7-T1-report.md, Editor\Formats\Convert\*.cs.
Dependencies: P7-T1 (done).
Report path: docs\agent-work\phase-7\P7-T2-report.md.

## Goal and non-goals
Goal: `.gltf` and `.glb` files convert through the same writer path as OBJ: SharpGLTF (managed,
MIT; the only new package of the whole project) reads the scene, node transforms are baked into
vertices, one mesh per node primitive (a node with several primitives/materials becomes
`<node>`, `<node>_2`, ... with a warning), positions and normals pass through unchanged (Blender's
glTF exporter and its OBJ exporter give the same Y-up frame), glTF UVs are used as stored (no
`1 - v` flip: they already have the top-left origin the NMF stores), tangents computed exactly
as for OBJ (ignore glTF tangents), base-colour textures (embedded or external png/jpg) handed to
`DdsWriter`, base-colour factor applied when no texture. Non-goals: animations, skins, morph
targets, KHR extensions beyond what SharpGLTF reads by default (report what was skipped).

## Done when
- D1 `Editor` (and therefore `App`) reference SharpGLTF.Core (latest stable) with
  `RestorePackagesWithLockFile`; both `packages.lock.json` updated; the single-file publish still
  produces exactly one file (build.ps1 stray guard).
- D2 `convert.gltf`: a synthetic GLB built in the test with SharpGLTF's toolkit (two nodes, one
  translated and rotated, one with two primitives) converts to an NMF with the expected node
  names, baked positions (compare to hand-computed values within 1e-5), even triangle counts, and
  loads through `NmfReader`; a glTF with an embedded PNG texture yields a DDS beside the NMF and
  an MTL naming it.
- D3 `convert.gltf-vs-obj`: the fixture scene exported both ways agrees: Fable supplies
  `two_floor_test_src.glb` (exported from Blender by Fable, never saved over the user's .blend)
  at `Editor\Tests\fixtures\two_floor_test_src.glb` when available; when the file is absent the
  check is SKIPPED with a note, never failed. With the file: same four node names and bounds
  within 1e-4 of the OBJ conversion.
- D4 the Open dialog / Import button accept `.gltf` and `.glb`.

## Amendments after P7-T1 (read first; where they differ from the contracts below, they win)
- Delivered shapes (P7-T1, accepted 2026-09-23): `ObjReader.Read(path)` / `Parse(text, name)` →
  `ObjModel(IReadOnlyList<string> Materials, IReadOnlyList<ObjMesh> Meshes)`,
  `ObjMesh(Name, MaterialIndex, Positions, Normals, Uvs, Triangles)` over `Vector3d(X, Y, Z)` and
  `(double U, double V)` (one entry per face corner, never de-duplicated; UVs already V-flipped);
  `NmfWriter.Write(ObjModel)` (refuses > 65,536 corners and odd triangle counts with a message
  naming the object); `DdsWriter.Encode(RgbaImage)` (DXT5 when any alpha < 255, else DXT1; the
  caller resizes to powers of two: `ModelConverter.ResizeToPowerOfTwo` is private, make it
  internal and reuse it); `MtlWriter.Write(IReadOnlyList<(string Name, string Diffuse, bool
  BesideMtl)>)` (`$TEXTURE 0 <media-relative>` or `$TEXTURE_MTL 0 <file>` for a folder outside
  media_soviet: `ModelConverter.TextureReference(destination, mediaRoot)` decides);
  `ModelConverter.ConvertObj(objPath, buildingFolder, mediaRoot, Func<string,bool>? confirmReplace,
  Func<string, RgbaImage?>? decodeImage)` → `ConversionResult(NmfPath, MtlPath, TexturePaths,
  Warnings)`; `ModelConverter.FindTexture(reference, objFolder)` (relative, absolute, or the file
  name beside the model); `ModelConverter.GameMaterialName(stem)` = `<stem>.nmf.mtl` (the game
  material never replaces a Wavefront `<stem>.mtl`; renderconfig.ini names it); a DDS already in
  the building folder is referenced in place; a model without materials gets one named after the
  stem with blankdiffuse.dds; `SingleConvertibleModel(folder)` (the lone `*.obj`) drives
  convert-on-open in `BuildingSources.FolderLocation`, `BuildingStore.LocationOf/LoadCore` and
  `EditorWindow.ConvertOnOpenObj`; `EditorWindow.ImportModel` (`PickModelFile` seam,
  `PickObjPathAsync` filter `*.obj`, `IsConvertible`, `ConfirmReplaceAsync` before an existing
  `<stem>.nmf`), `EditorWindow.DecodeImage` (Avalonia `Bitmap` through `PngImage.Decode`: PNG, JPG
  and BMP alike); `App\Program.cs` `--convert <model> <folder>`; smoke `ui.import.obj`,
  `TotalChecks` 31; self-test 57 checks.
- glTF shapes, adjusted: `GltfReader.Read(path, out warnings, out materials)` returns the same
  `ObjModel`; `ModelConverter.Convert(path, …)` dispatches by extension (keep `ConvertObj` as is;
  add `ConvertGltf` with the same parameters plus `Func<byte[], RgbaImage?>? decodeBytes` for
  embedded images; `EditorWindow` supplies `PngImage.Decode` for both seams; `--convert` passes
  null and warns); `IsConvertible` and `SingleConvertibleModel` accept `.obj`, `.gltf`, `.glb`
  (still exactly one convertible file in the folder); the picker filter lists all three; the
  base-colour factor without a texture becomes a 4x4 DXT1 of that colour written as
  `<stem>_<material>.dds`. The OBJ path's bytes and the 57 existing checks stay untouched.
- D3 fixture is present: `Editor\Tests\fixtures\two_floor_test_src.glb` (28,544 bytes), exported
  by Fable on 2026-09-23 09:18 from the user's `.blend` in a headless Blender 5.2 run
  (`export_apply=True`, Y up) whose OBJ export in the same run equals the fixture's
  `two_floor_test_src.obj` line for line, so the GLB describes the same four meshes; the check
  must PASS here (SKIP only when the file is absent). Compare node names and bounds against
  `ObjReader.Read` of `WorldOverhaul\assets\two_floor_test\two_floor_test_src.obj` within 1e-4.
- Deletion is blocked in your sandbox: leave artifacts in place; Fable moves them out. The
  launcher (`src\GuiInjector`, read-only) references the Editor project: add, never rename.

## Contracts
    // Editor\Formats\Convert\GltfReader.cs
    public static class GltfReader { public static ObjModel Read(string path, out IReadOnlyList<string> warnings, out IReadOnlyList<(string MaterialName, RgbaImage? Image, Vector4 BaseColor)> materials); }
    // ModelConverter: IsConvertible adds .gltf/.glb; ConvertGltf(path, buildingFolder, mediaRoot, confirmReplace) mirrors ConvertObj; the writer path is shared
Node naming: glTF node name, else mesh name, else `Node{index}`; duplicates get `_2`, `_3`.
Triangle lists only (strips/fans converted; points/lines skipped with a warning). Indices
widened from any component type; a primitive above 65536 corners -> the writer's message.

## Files and ownership
May create: GltfReader.cs, ConvertTests.Gltf.cs, fixtures (synthetic GLBs generated at test time,
not stored). May change: ModelConverter.cs (the glTF branch), the dialog/import filters, both
csproj/lock files, README, status.md (phase 7 entry). Must not change the OBJ path's bytes
(convert.python-identity stays green).

## Verification
- both builds; `--self-test` green; `dotnet restore --locked-mode` on both projects succeeds
- `build.ps1` is Fable's (single-file check); no windowed runs

## Budget and stop rules
Up to 250 turns. Never emit more than about 250 lines of code in one response (the 32,000
output-token cap discards the whole response): Write a file's first part, then append the rest
with Edit calls of at most ~200 lines each. If SharpGLTF's API differs from what the plan
assumed, adapt and report.

## Required return
STATUS; changed paths; commands with exit status and salient output; the package version chosen; decisions for Fable.
