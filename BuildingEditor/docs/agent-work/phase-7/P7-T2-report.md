# P7-T2 — glTF and GLB import through SharpGLTF

## 1. STATUS

**ready_for_review**

## 2. Task ID and workspace

- **Task:** P7-T2 ("glTF and GLB import through SharpGLTF")
- **Workspace:** `C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor` (not a git repo)

## 3. Changed paths and behaviour

### New — the glTF reader (namespace `WorldOverhaul.BuildingEditor.Formats.Convert`, pure, no Avalonia)

- `Editor\Formats\Convert\GltfReader.cs` — `GltfReader.Read(path, out warnings, out materials,
  decodeBytes, decodeImage)` loads a `.gltf`/`.glb` through SharpGLTF and returns the same `ObjModel`
  the NMF writer consumes:
  - one mesh per **node primitive** (a multi-primitive node becomes `name`, `name_2`, … with a
    `"node X has N primitives"` warning);
  - node naming: node name → mesh name → `Node{index}`, duplicates suffixed `_2`/`_3` via
    `UniqueName`;
  - world transforms baked into positions (`Vector3.Transform`) and normals (inverse-transpose);
    UVs used as stored (no V-flip); tangents recomputed by the writer exactly as for OBJ;
  - `GetTriangleIndices()` expands strips/fans to triangle lists (indices widened); points and
    lines are skipped with a warning; no-POSITION and no-triangle primitives skipped with a warning;
  - one material record per distinct glTF material in first-appearance order, a shared default
    (white, no texture) for untextured primitives; a base-colour texture is decoded through
    `decodeBytes` (embedded, `memory.Content`) or `decodeImage`/`decodeBytes` (external, resolved
    beside the glTF via `ModelConverter.FindTexture`); otherwise the base-colour factor is used.
  - `out materials` is `IReadOnlyList<(string MaterialName, RgbaImage? Image, Vector4 BaseColor)>`.

### Modified — the converter (glTF branch, shared writer path)

- `Editor\Formats\Convert\ModelConverter.cs`:
  - `IsConvertible` now accepts `".obj"`, `".gltf"`, `".glb"`; `SingleConvertibleModel` returns the
    lone convertible file (still exactly one).
  - `Convert(modelPath, buildingFolder, mediaRoot, confirmReplace, decodeImage, decodeBytes)`
    dispatches by extension (`ConvertObj` / `ConvertGltf`; unknown extension → `InvalidDataException`).
  - `ConvertGltf(gltfPath, buildingFolder, mediaRoot, confirmReplace, decodeImage, decodeBytes)`
    mirrors `ConvertObj`: reads via `GltfReader`, writes NMF + `<stem>.nmf.mtl` + `renderconfig.ini`
    + per material `<stem>_<name>.dds` (the decoded image, else `SolidColour(baseColor)`).
  - `SolidColour(Vector4)` — a 4×4 opaque block (alpha 255) so a base-colour factor without a
    texture becomes a 4×4 DXT1; `ResizeToPowerOfTwo` made `internal static`.

### Modified — UI and CLI seams

- `Editor\Ui\EditorWindow.cs` — `ImportModel` calls `ModelConverter.Convert` (both decode seams
  supplied via `PngImage.Decode`); `PickObjPathAsync` → `PickModelPathAsync` with filter patterns
  `*.obj`, `*.gltf`, `*.glb`.
- `App\Program.cs` — `--convert <model> <folder>` calls the `Convert` dispatcher (passes no
  decoders, so glTF textures fall back to the base-colour factor with a warning; OBJ unaffected).

### New — tests

- `Editor\Tests\ConvertTests.Gltf.cs` — `GltfConvertTests.Gltf` and `GltfConvertTests.GltfVsObj`:
  - `Gltf()` builds two synthetic GLBs with SharpGLTF's own toolkit: (1) node A rotated Z 90° +
    translated (2,3,4) with a quad, node B with two primitives → three meshes named `A`, `B`, `B_2`,
    a `"has 2 primitives"` warning, baked positions within 1e-5 of the hand-computed values, even
    triangle counts, and an `NmfReader` round-trip; (2) a textured material (`texmat`, embedded
    PNG) plus a solid base-colour material (`solid`) → `ConvertGltf` with a `decodeBytes` seam writes
    `texmodel_texmat.dds` + `texmodel_solid.dds` beside the NMF and an MTL naming both.
  - `GltfVsObj()` reads the fixture `Editor\Tests\fixtures\two_floor_test_src.glb` (present) against
    `WorldOverhaul\assets\two_floor_test\two_floor_test_src.obj`; asserts the same four node names
    (matched by name, since the glTF exporter orders nodes differently from the OBJ object order) and
    bounds within 1e-4.
- `Editor\Tests\BuildingEditorTests.cs` — registers `convert.gltf` and `convert.gltf-vs-obj`
  (self-test now 59 checks).

### Package and lock files

- `Editor\WorldOverhaul.BuildingEditor.csproj` — references `SharpGLTF.Core` (1.0.7, the only new
  package; MIT, managed).
- `Editor\packages.lock.json`, `App\packages.lock.json` — both now carry `SharpGLTF.Core: 1.0.7`.

### Docs

- `README.md` — layout rows (`Editor\Formats\Convert` and `Editor\Tests` fixtures), the `--convert`
  argument, and the "Import (model by conversion)" section now describe glTF/GLB.
- `status.md` — Phase 7 entry extended with the glTF/GLB reader and the P7-T2 verification.

## 4. Verification

| Command | Exit | Salient result |
| --- | --- | --- |
| `dotnet build Editor\WorldOverhaul.BuildingEditor.csproj` (Debug) | 0 | 0 warnings, 0 errors |
| `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj` (Debug) | 0 | 0 warnings, 0 errors |
| `dotnet build Editor\...` / `App\...` (Release) | 0 | 0 warnings, 0 errors |
| `dotnet run --project App\... --self-test` | 0 | **59/59 checks, 0 failed, 0 skipped** |
|   — `convert.gltf` | | PASS (baked positions 1e-5, even triangles, NmfReader round-trip, 2 DDS + MTL) |
|   — `convert.gltf-vs-obj` | | PASS (same 4 names, bounds within 1e-4) |
|   — `convert.python-identity` | | still **12/12 byte-identical** (OBJ path bytes untouched) |
| `dotnet restore --locked-mode` (Editor) | 0 | `SharpGLTF.Core: 1.0.7` in `packages.lock.json` |
| `dotnet restore --locked-mode` (App) | 0 | `SharpGLTF.Core: 1.0.7` in `packages.lock.json` |
| single-file publish (`dotnet publish App\...` to a temp dir) | 0 | exactly one file produced: `buildingEditor.exe` |

## 5. Outstanding risks and decisions

- **glTF node order differs from OBJ object order.** The fixture's four meshes appear in a
  different order in the GLB than in the OBJ, so `convert.gltf-vs-obj` matches meshes **by name**
  (names compared as a set; bounds matched via a name→bounds dictionary) rather than by index. This
  is correct for the brief's "same four node names and bounds within 1e-4" wording. Decision for
  Fable: confirm name-matching is the intended comparison.
- **`--convert` passes null decoders.** The command line has no Skia/Avalonia platform, so glTF
  textures fall back to the base-colour factor there (with a warning), exactly as the OBJ path's
  PNG/JPG fallback already did; the editor window supplies `PngImage.Decode` for both seams. This
  matches the brief's amendment.
- **`_apiprobe` and temp artifacts left in place.** Deletion is blocked in the sandbox, so the
  throwaway API probe (`_apiprobe\Program.cs`) and the temp publish directory remain for Fable to
  move out; none are referenced by the build or tests.
- **SharpGLTF 1.0.7** is the latest stable; it is managed and MIT, and it adds no native libraries,
  so the single-file publish still produces exactly one file (verified).

## 6. Resume checkpoint

Done. No unfinished steps; the bundle is ready for review.
