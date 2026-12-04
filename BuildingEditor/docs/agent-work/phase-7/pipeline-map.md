# Python model pipeline (map for the phase 7 port: OBJ/glTF/GLB -> NMF + MTL + DDS)

Source: read-only exploration on 2026-09-22 of `WorldOverhaul\assets\two_floor_test\tools\obj_to_nmf.py`
(343 lines), `make_asset.py` (667 lines), `verify_samples.py`, `build_two_floor_test.py`, the
sample pairs under `tools\nmf_viewer\samples\` and `samples_material\`, `GuiInjector\NmfDimensions.cs`,
`Editor\Formats\DdsImage.cs`, `Editor\Tests\DdsTests.cs`, and the DDS headers of the game files.

## 0. Headline: the Python writer is NOT byte-identical to the official converter
`verify_samples.py` (run read-only) prints MATCH, never IDENTICAL, for all nine live pairs
(`matching=9 known-stale-sources=1 unexplained=0`). Measured deltas: cube 294/2252 bytes (13.06 %),
helipad 2223/19044, ruler 92609/761844, sample1 3874/35100, triangle 283/1732, two_triangles
498/3380, wall60 752/6044, floor2020 266/2860, wallarch 6537/42236, plaza 333/2860 (known stale
source). Differences are confined to material name padding, the 16-byte material tail, object
name padding, and last-ULP float rounding in normal, tangent, binormal, uv0, plane. Exactly
matching in every sample: header, object type+len, u48, matrixA, matrixB, bbox, groupCount,
group header, index, position, triAabb, subgroups.
Consequence: the phase 7 acceptance is (a) C# writer output == Python `build_nmf` output byte for
byte on every sample OBJ and on `two_floor_test_src.obj`, and (b) the official samples compared
with `verify_samples.py`'s tolerance rules (port `sections()` L25-56 and `compare()` L77-136).
Official material tails measured: cube mat[0] 'Material' tail 0x006DCB69 0x00D8EB08 7 8; helipad
mat[0] 'floor' 0x0092CB69 0x00ADF058 7 5, mat[1] 'asphalt_light' ... 7 13; ruler mat[0..2]
0x0092CB69 0x0057EBD8 7 4/3/6; triangle mat[0] '' 0x0113F030 0x006DCBA3 7241080 0 (the +0x38
constant is NOT always 7); final.nmf mat[0] 'Material000' 0xC1200000 0 (other producer).

The load-bearing porting rule: all intermediate maths in double. Python floats are doubles and
`struct.pack("<3f")` rounds once at the write. A float32-native port diverges: helipad 96/216
normals differ (44 %), wallarch 150/588 (26 %), ruler 0/9630. `System.Numerics.Vector3.Normalize`
/ `Cross` are float32 and will not reproduce the bytes: use double for `_normalize`, `_cross`,
the tangent accumulator, the plane, the UV flip and the min/max, cast to float only at the write;
parse OBJ numbers as double then cast (Python `float(x)` -> `struct.pack("<f")`).
`Editor\Tests\NmfTestWriter.cs:27-28` writes fabricated tangents (a fixture, not a port); its
header/record arithmetic (lines 42-85) is correct and reusable.

## 1. obj_to_nmf.py
Module docstring (lines 1-79) documents the layout; two measured corrections: +0x30/+0x34 are
not 0 in official output (the Python writer emits 0, 0), +0x38 is not always 7; the "byte for
byte" claim (lines 10-12) is inaccurate (see 0).
Constants (88-102): MAGIC "fromObj\0"; FLAG_NORMAL 0x8, TANGENT 0x10, BINORMAL 0x20, UV0 0x100,
TRIDATA 0x40000, BASE 0x2; VERTEX_FLAGS 0x4013A; OBJECT_HEADER 0xE8; GROUP_HEADER 0x1C;
MATERIAL_RECORD 0x40. All 12 sample NMFs have vflags 0x4013A.
File header (`build_nmf` 312): `struct.pack("<8sIII", MAGIC, len(materials), len(objects), total)`,
total = 0x14 + len(body) = the real file length.
Material record (305-308), 64 bytes: name.encode("latin1","replace")[:47].ljust(48, b"\0"); u32 0;
u32 0; u32 7; u32 len(encoded) (after the [:47] truncation).
Object record (`build_object` 283-300), 0xE8 + groupLength: i32 0; u32 0xE8 + len(group);
64-byte name latin1 [:63].ljust(64); u32 0; f32[16] identity; f32[16] identity; f32[6] min xyz,
max xyz of the raw corner positions; u32 1 (one draw group); the group.
Draw-group header (276-279): `struct.pack("<7I", 0x1C + len(payload), vertex_count, index_count, 1, 0, 0x4013A, 0)`.
Payload order (248-274), no padding: indices "<3H" per triangle; positions "<3f"; normals "<3f"
of `_normalize(obj.normals[i])`; tangents; binormals; uv0 "<2f"; per-triangle plane "<4f" =
nx, ny, nz, -(n·p0) with n = `_normalize(_cross(e1, e2))` from the winding (independent of vn);
per-triangle AABB "<6f" min xyz then max xyz; sub-group `struct.pack("<IIHh", 0, index_count, obj.material, 0)`.
payloadBytes = I*2 + V*56 + T*40 + 12; groupLength = 28 + payload; recordLength = 232 + group.
Check cube (V 24, I 36, T 12): payload 1908, group 1936, record 2168, file 2252.
OBJ parsing (`parse_obj` 130-204): UTF-8 errors=replace, splitlines, strip, skip empty and `#`,
whitespace tokens. `v` exactly 3 floats (a 4th ignored); `vt` u and v (v = 0.0 when absent);
`vn` 3 floats; `o` always a new object named `line[2:].strip()` or `Object{n}`, inheriting the
current material index; `usemtl`: materials in first-appearance order across the file,
material_index = materials.index(name); if the current object is non-empty and its material
differs -> ValueError `object {name!r} switches material mid-way; give each material its own
object`, else current.material = index; `f`: `ensure()` creates an object literally named
"Object" with material 0 when no `o` appeared (a `usemtl` before the first `o`/`f` is lost:
`ObjObject.__init__` sets material = 0); per corner `v/vt/vn`: vi int, ti/ni default 0; negative
indices resolve from the end; missing vt -> (0, 0) before the flip; missing vn -> (0, 0, 0); UV
flip at append: `(u, 1.0 - v)` (line 190); fan (196-198): last = base + corners - 1, for k in
range(corners-2): (base+k, base+k+1, last). Line 203 drops objects without faces (their
materials stay in the table). No axis change. An OBJ with no usemtl gives zero material records
(sample1, floor2020, plaza, wallArch have mat=0) and a sub-group material index 0.
Tangent frame (`build_group` 207-246), all double: per triangle e1 = p1-p0, e2 = p2-p0,
du1,dv1 = w1-w0, du2,dv2 = w2-w0 (flipped UVs), det = du1*dv2 - du2*dv1, |det| < 1e-12 ->
skip, r = 1/det, t = (-(e1.x*dv2 - e2.x*dv1)*r, -(e1.y*dv2 - e2.y*dv1)*r, -(e1.z*dv2 - e2.z*dv1)*r)
accumulated on the three corners; per vertex n = `_normalize(vn)`, t = `_normalize(t - n*(t·n))`,
if t == (0,0,0): axis = (0,0,1) if |n.z| < 0.9 else (1,0,0), t = `_normalize(_cross(n, axis))`;
binormal = `_normalize(_cross(t, n))`. `_normalize`: length = sqrt(x²+y²+z²), length < 1e-12 ->
(0,0,0); `_cross` standard. Degenerate tangent signs are a free choice (verify_samples.py 66-68).
Limits/messages: vertex_count > 65536 -> `object {name!r} has {n} vertices; NMF indices are uint16`
(65536 allowed); no faces -> `{source} contains no faces`. CLI (315-342): `convert(source, target)`.

## 2. make_asset.py
No Blender, no texconv, no external process; Pillow optional (DDS tile only). main (615-662):
requires `two_floor_test_src.obj` (else SystemExit "missing ...; run build_two_floor_test.py in
Blender first"), parse_obj + assert materials == ["two_floor_test"], build_nmf -> two_floor_test.nmf,
`validate`, `check_slots`, `check_routes`, `make_texture(two_floor_test_asphalt.dds)`, writes
two_floor_test.mtl, building.ini, renderconfig.ini, two_floor_test.floors.ini, workshopconfig.ini
(UTF-8), make_png imagegui.png / previewimage.png (hand-rolled 128x128 RGBA via zlib), `--deploy`
copies into media_soviet\workshop_wip\9000000042\.
DDS (`make_texture` 362-435): source `media_soviet\paths\asphalt_square.dds` (2048x1024 A8R8G8B8
uncompressed with alpha, GIMP-DDS tag), opaque-core detection via alpha, square crop, LANCZOS to
1024, seamless half-tile offset with a triangular ramp of width size/8, mip chain: each level
`save(buf, "DDS", pixel_format="DXT1")` keeping only bytes[128:], LANCZOS downsample to
max(1, w//2) until 1x1. Header (426-432): DDSD = 0x1|0x2|0x4|0x1000|0x20000|0x80000 = 0xA1007;
DDSCAPS = 0x8|0x1000|0x400000 = 0x401008; `b"DDS " + pack("<7I", 124, DDSD, size, size,
len(levels[0]), 0, len(levels)) + bytes(44) + pack("<II4sIIIII", 32, 0x4, b"DXT1", 0,0,0,0,0) +
pack("<5I", DDSCAPS, 0,0,0,0)` = 128 bytes; then the levels. Matches
`buildings\plant_asphalt_diffuse.dds` (256x256, 9 mips, 43832 bytes, linear size 32768) and the
generated `two_floor_test_asphalt.dds` (1024x1024, 11 mips, 699192 bytes, linear size 524288;
2x2 and 1x1 levels are 8 bytes each, one padded block). `blankspecular.dds` / `blankbump.dds`
(824 bytes, 32x32 DXT1, 6 mips) ship in media_soviet; the MTL only names them.
MTL (`material_mtl` 296-311), verified on disk:
    $SUBMATERIAL two_floor_test
    $TEXTURE 0 workshop_wip/9000000042/two_floor_test/two_floor_test_asphalt.dds
    $TEXTURE 1 blankspecular.dds
    $TEXTURE 2 blankbump.dds

    $DIFFUSECOLOR 0.850000 0.850000 0.850000 1.000000
    $SPECULARCOLOR 0.350000 0.350000 0.350000 1.000000
    $AMBIENTCOLOR 0.850000 0.850000 0.850000 1.000000

    $SPECULARPOWER 2.000000

    $END
(trailing newline; slot-0 path relative to media_soviet).
renderconfig.ini (`render_config` 275-293), verified on disk:
    $TYPE_WORKSHOP
    MODEL two_floor_test.nmf
    MATERIAL two_floor_test.mtl
    LIFE 3800.0
    EXPLOSION_GROUP 0
    DERBIS_FALLING_FX buildingfall1 1.000000
    DERBIS_FALLED_FX buildingfall2 1.400000
    DERBIS_FALLED_SFX collapse
    DERBIS_NUM 0
    DERBIS_FALLING_FX_MAXTIME 3.000000
    DERBIS_SCALE 1.400000
    DERBIS_MESH buildings/buildingwreck1.nmf buildings/buildingwreck.mtl
    DERBIS_MESH buildings/buildingwreck2.nmf buildings/buildingwreck.mtl
    DERBIS_MESH buildings/buildingwreck3.nmf buildings/buildingwreck.mtl
    END
`validate()` (439-483): magic, declared size == len, object count, material name == $SUBMATERIAL,
kind 0, groups 1, record arithmetic, final offset == len, and line 459
`icount % 3 == 0 and icount // 3 % 2 == 0` "keep triangle counts even".

## 3. Sample pairs (bytes)
samples: cube.obj 943 <-> cube.nmf 2252 (mat 1, obj 1, V 24 I 36, node Cube); helipad.obj 8401 <->
helipad.nmf 19044 (mat 2, obj 2, rec0 V 24 I 36 node helipad); ruler.obj 171631 <-> ruler.nmf
761844 (mat 3, obj 3, rec0 V 4800 I 7200 node white); sample1.obj 11977 <-> sample1.nmf 35100
(mat 0, obj 1, V 408 I 780, node Cylinder.001); triangle.obj 763 <-> triangle.nmf 1732 (mat 1
empty name, V 18 I 24, node Cube); two_triangles.obj 1515 <-> two_triangles.nmf 3380 (mat 1,
obj 2, rec0 V 18 I 24 node triangle1); wall.obj 900 (no nmf); wall20m.nmf 2252 (no obj);
wall60.obj 1763 <-> wall60.nmf 6044 (V 72 I 108, node wall.002).
samples_material: floor2020.obj 1005 <-> floor2020.nmf 2860 (mat 0, V 36 I 36, node Cube);
plaza.obj 1006 <-> plaza.nmf 2860 (known stale: the OBJ sits 0.5 m below); wallarch.obj 11785 <->
wallArch.nmf 42236 (case-insensitive stem match; V 588 I 588); final.mtl 399; final.nmf 89380
(Building-Editor export, size word 20, recordLength 228, groupLength 0: not a writer oracle);
textures\*.dds (asphalt_fine, black, bricks, concrete_layers, concrete_light (+ one without
extension), floor, helipad_square 788896, rebar, red 1398256, rusty_metal, white, yellow).
The web tool README makes no identity claim; the claim lives in obj_to_nmf.py:10-12 and the plan.
verify_samples.py rules: JUNK_SECTIONS ("tail",) skipped; NAME_SECTIONS ("name",) compared up to
the NUL; floats `abs(x-y) > 1e-4` fail (line 109); SIGN_SECTIONS (".tangent", ".binormal") sign
flips allowed where the reference is ~0 (112-121); KNOWN_STALE plaza (71-74). Command:
`python WorldOverhaul/assets/two_floor_test/tools/verify_samples.py`.

## 4. NmfDimensions.cs (the launcher's reader the writer must satisfy)
Parse (40-62): signature "fromObj\0" or "B3DMH\0" else "Unsupported NMF signature."; bounds check
"Truncated NMF."; materials U(8), objects U(12), offset = (20 + materials*64 + 7) & ~7 (always
20 + 64m + 4: it points at the recordLength word, so every later field is the layout offset
minus 4); objects 0 or > 10000 or offset > len -> "Invalid NMF object table."; size = U(offset),
end = offset + size - (native ? 4 : 0), vertices = U(offset + 0xE8), indices = U(offset + 0xEC);
last-record fix-up (51) `end == len + 4 && U(16) == len -> end = len`; (52) end <= offset + 0x100
or end > len or U(offset + 0xF8) != 0x4013A or vertices == 0 or > 65536 -> "Unsupported or
invalid NMF mesh record."; (53) positions = offset + 0x100 + indices*2, aligned to 4 for
converted files; (54) positions + vertices*56 > end -> "NMF vertex streams exceed mesh record.";
reads the position stream only, non-finite -> "NMF contains non-finite vertices."; returns the
extents. Read caps at 64 MiB. Consequences for the writer: totalFileSize == file length; every
record type 0; vertexFlags exactly 0x4013A; one draw group; 1 <= V <= 65536; triangle counts
even (odd T misaligns the 4-byte fix). ScaleWidth (6-34) scales X and renormalises streams 1-3.
Self-test assertion: `NmfDimensions.Parse(output)` returns the extents equal to
`NmfReader.Read(output).Bounds` (Max - Min).

## 5. DDS: existing code
`DdsImage.Decode` (Editor\Formats\DdsImage.cs:30-69, decoder only; header size 124, pf size 32,
max 4096, DX10 rejected, DXT1/3/5 or RGB 24/32 bpp; DXT1 colour-key: c0 <= c1 -> index 3
transparent, index 2 midpoint), `DdsImage.Downsample` (72-103, box filter, reusable for mips),
`Editor\Tests\DdsTests.cs:11-114` (Dxt1Block, Dxt5Block, Dxt3Block, 128-byte header builder:
reusable encoder scaffolding). No C# encoder, no texconv, no DDS_HEADER struct anywhere; a
vendored DirectXTex under WorldOverhaul_build\_deps is native C++ and out of scope.
plant_asphalt_diffuse.dds header: magic, 124, flags 0xA1007, 256, 256, linear 32768, depth 0,
mips 9, reserved zeros, pf {32, 0x4, 'DXT1', 0, 0,0,0,0}, caps 0x401008, rest 0; payload
starts 70 8C EF 7B 08 0E 35 3E ...; sizes 32768+8192+2048+512+128+32+8+8+8 + 128 = 43832.

## 6. glTF and Blender conventions
No glTF code and no SharpGLTF in any lock file (Editor: Avalonia, Avalonia.BuildServices,
Avalonia.Headless, Avalonia.Remote.Protocol, MicroCom.Runtime; App: + Skia/HarfBuzz desktop set
+ Microsoft.NET.ILLink.Tasks). Adding SharpGLTF updates both lock files. Plan contract for
GltfReader (plan line 120): node transforms baked, one mesh per node primitive (`<node>`,
`<node>_2` with a warning), positions/normals pass through, glTF UVs already top-left (no flip;
OBJ needs 1 - v), tangents as for OBJ, images to DdsWriter.
Blender: `build_two_floor_test.py` docstring 13-23: game (x, y, z) -> blender (x, -z, y) -> OBJ
(x, y, z); `blender_of()` 94-96; export 254-263 `bpy.ops.wm.obj_export(forward_axis="NEGATIVE_Z",
up_axis="Y", export_materials=True, export_normals=True, export_uv=True,
export_triangulated_mesh=False, apply_modifiers=False)`; Blender 5.2 CLI invoked by hand;
output `two_floor_test_src.obj` (the `_src` suffix keeps Blender's .mtl from colliding with the
game-format MTL); UVs planar per face, 1 repeat / 4 m.

## 7. Reference numbers
`WorldOverhaul\assets\two_floor_test\two_floor_test.nmf` (58052 bytes) = the Python output:
materialCount 1, objectCount 4, totalFileSize 58052; rec0 len 2168 ground_slab V 24 I 36; rec1
len 4064 upper_slab V 48 I 72; rec2 len 5960 ramp_deck V 72 I 108; rec3 len 45776 structure
V 576 I 864; all flags 0x4013A. Companions: two_floor_test.mtl, renderconfig.ini,
two_floor_test_asphalt.dds (699192 bytes), byte-verified against the generators.
