using System.Buffers.Binary;
using System.Text;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;

namespace WorldOverhaul.BuildingEditor.Tests;

/// <summary>The OBJ reader and the NMF writer: parsing, record arithmetic, byte identity against the
/// Python writer, tolerance against the official converter, and the launcher's dimension reader.</summary>
internal static class ConvertTests
{
    public static void Obj()
    {
        // A quad fans from its last corner and the UV V is flipped at append.
        var quad = ObjReader.Parse(
            "v 0 0 0\nv 1 0 0\nv 1 0 1\nv 0 0 1\nvt 0 0\nvt 1 0\nvt 1 1\nvt 0 1\nf 1/1 2/2 3/3 4/4\n", "quad.obj");
        Check.Equal(1, quad.Meshes.Count, "mesh count");
        var mesh = quad.Meshes[0];
        Check.Equal("Object", mesh.Name, "the default object name");
        Check.Equal(0, mesh.MaterialIndex, "the default material index");
        Check.Equal("default", quad.Materials.Single(), "a face without usemtl gets a default material record");
        Check.Equal(4, mesh.Positions.Count, "one vertex per corner");
        Check.Equal(2, mesh.Triangles.Count, "a quad is two triangles");
        Check.Equal((0, 1, 3), mesh.Triangles[0], "fan triangle 1");
        Check.Equal((1, 2, 3), mesh.Triangles[1], "fan triangle 2");
        Check.Equal((1.0, 1.0), mesh.Uvs[1], "UV V is flipped");
        Check.Equal((0.0, 1.0), mesh.Uvs[0], "UV (0,0) V-flips to (0,1)");

        // Negative indices resolve from the end.
        var neg = ObjReader.Parse("v 0 0 0\nv 1 0 0\nv 0 1 0\nf -3 -2 -1\n", "neg.obj");
        Check.Equal(0.0, neg.Meshes[0].Positions[0].X, "negative index resolves from the end");

        // The first face uses b. Switching back to a starts a new mesh in the same object.
        var switched = ObjReader.Parse("""
            v 0 0 0
            v 1 0 0
            v 0 1 0
            usemtl a
            usemtl b
            f 1 2 3
            usemtl a
            f 3 2 1
            """, "materials.obj");
        Check.Require(switched.Materials.SequenceEqual(new[] { "a", "b" }), "material names follow first declaration order");
        Check.Equal(2, switched.Meshes.Count, "only material runs with faces produce meshes");
        Check.Equal(1, switched.Meshes[0].MaterialIndex, "the first face uses the last pre-face usemtl");
        Check.Equal(0, switched.Meshes[1].MaterialIndex, "switching back reuses the first material");

        var exported = NmfReader.Read(NmfWriter.Write(MeshPreparation.Prepare(switched).Model), "materials.nmf");
        var faceMaterials = exported.Meshes.Select(m => exported.MaterialNames[m.Ranges.Single().MaterialIndex]);
        Check.Require(faceMaterials.SequenceEqual(new[] { "b", "a" }), "the exported NMF keeps both face materials in order");

        // Objects without faces are dropped.
        var dropped = ObjReader.Parse("v 0 0 0\nv 1 0 0\nv 0 1 0\no a\nf 1 2 3\no b\n", "drop.obj");
        Check.Equal(1, dropped.Meshes.Count, "the face-less object is dropped");
        Check.Equal("a", dropped.Meshes[0].Name, "the kept object");
    }

    public static void Writer()
    {
        var path = Fixtures.File(Path.Combine(Fixtures.SamplesDirectory(Fixtures.Samples), "cube.obj"));
        var bytes = NmfWriter.Write(ObjReader.Read(path));
        Check.Equal(2252, bytes.Length, "cube.obj -> 2252 bytes");
        Check.Equal(1u, ReadU32(bytes, 8), "material count");
        Check.Equal(1u, ReadU32(bytes, 12), "object count");
        Check.Equal(2252u, ReadU32(bytes, 16), "declared total size");
        Check.Equal(2168u, ReadU32(bytes, 84 + 4), "record length 2168");
        Check.Equal(1936u, ReadU32(bytes, 316), "group length 1936");
        Check.Equal(24u, ReadU32(bytes, 316 + 4), "24 vertices");
        Check.Equal(36u, ReadU32(bytes, 316 + 8), "36 indices");
        Check.Equal(NmfWriter.VertexFlags, ReadU32(bytes, 316 + 0x14), "vertex flags 0x4013A");
        Check.Require(bytes.AsSpan().StartsWith("fromObj\0"u8), "the fromObj signature");
        var readBack = NmfReader.Read(bytes, "writer-output.nmf");
        Check.Equal(1, readBack.Meshes.Count, "the writer's output reads back");
        Check.Equal(24, readBack.Meshes[0].VertexCount, "24 vertices read back");

        // 65536 vertices are allowed; 65537 are refused.
        var atLimit = Synthetic(65536, 2);
        Check.Equal(65536, NmfReader.Read(NmfWriter.Write(atLimit), "writer-limit.nmf").Meshes[0].VertexCount, "65536 vertices allowed");
        Check.Reject(() => NmfWriter.Write(Synthetic(65537, 2)), "65537 vertices", "NMF indices are uint16");
    }

    public static void PythonIdentity()
    {
        int exact = 0, compared = 0;
        string python = Fixtures.SamplesDirectory(Path.Combine(Fixtures.SamplesRoot, "python"));
        foreach (var folder in new[] { Fixtures.SamplesDirectory(Fixtures.Samples), Fixtures.SamplesDirectory(Fixtures.SamplesMaterial) })
            foreach (var obj in Directory.GetFiles(folder, "*.obj").OrderBy(x => x, StringComparer.Ordinal))
            {
                string reference = Path.Combine(python, Path.GetFileNameWithoutExtension(obj) + ".py.nmf");
                if (!File.Exists(reference)) continue;
                var ours = NmfWriter.Write(ObjReader.Read(obj));
                var theirs = File.ReadAllBytes(reference);
                Check.Require(ours.AsSpan().SequenceEqual(theirs),
                    $"{Path.GetFileName(obj)}: C# output differs from the Python reference ({ours.Length} vs {theirs.Length} bytes; first difference at {FirstDifference(ours, theirs)})");
                compared++;
                exact++;
            }

        string srcObj = Path.Combine(Fixtures.GameRoot, "WorldOverhaul", "assets", "two_floor_test", "two_floor_test_src.obj");
        string srcRef = Path.Combine(Fixtures.GameRoot, "WorldOverhaul", "assets", "two_floor_test", "two_floor_test.nmf");
        if (File.Exists(srcObj) && File.Exists(srcRef))
        {
            var ours = NmfWriter.Write(ObjReader.Read(srcObj));
            var theirs = File.ReadAllBytes(srcRef);
            Check.Require(ours.AsSpan().SequenceEqual(theirs),
                $"two_floor_test_src.obj: C# output differs ({ours.Length} vs {theirs.Length} bytes; first difference at {FirstDifference(ours, theirs)})");
            compared++;
            exact++;
        }
        Console.WriteLine($"NOTE convert.python-identity: {exact}/{compared} byte-identical to the Python writer");
    }

    public static void OfficialTolerance()
    {
        int matching = 0, stale = 0, failed = 0;
        foreach (var folder in new[] { Fixtures.SamplesDirectory(Fixtures.Samples), Fixtures.SamplesDirectory(Fixtures.SamplesMaterial) })
            foreach (var obj in Directory.GetFiles(folder, "*.obj").OrderBy(x => x, StringComparer.Ordinal))
            {
                string stem = Path.GetFileNameWithoutExtension(obj);
                var matches = Directory.GetFiles(folder, "*.nmf")
                    .Where(n => Path.GetFileNameWithoutExtension(n).Equals(stem, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count == 0) { Console.WriteLine($"  {Path.GetFileName(obj)}: no matching .nmf, skipped"); continue; }
                var reference = File.ReadAllBytes(matches[0]);
                if (!reference.AsSpan().StartsWith("fromObj\0"u8)) { Console.WriteLine($"  {Path.GetFileName(obj)}: reference is not a fromObj NMF, skipped"); continue; }
                var ours = NmfWriter.Write(ObjReader.Read(obj));
                if (Compare(Path.GetFileName(obj), ours, reference, out string detail)) { matching++; Console.WriteLine(detail); }
                else if (stem.Equals("plaza", StringComparison.OrdinalIgnoreCase)) { stale++; Console.WriteLine($"{detail}\n      (known stale sample: plaza.obj sits 0.5 m below plaza.nmf)"); }
                else { failed++; Console.WriteLine(detail); }
            }
        Console.WriteLine($"NOTE convert.official-tolerance: matching={matching}  known-stale-sources={stale}  unexplained={failed}");
        Check.Require(failed == 0, $"{failed} official samples did not match under the verify_samples.py rules");
    }

    public static void Launcher()
    {
        var objs = new List<string>();
        foreach (var folder in new[] { Fixtures.SamplesDirectory(Fixtures.Samples), Fixtures.SamplesDirectory(Fixtures.SamplesMaterial) })
            objs.AddRange(Directory.GetFiles(folder, "*.obj"));
        string srcObj = Path.Combine(Fixtures.GameRoot, "WorldOverhaul", "assets", "two_floor_test", "two_floor_test_src.obj");
        if (File.Exists(srcObj)) objs.Add(srcObj);

        int checkedCount = 0;
        foreach (var obj in objs)
        {
            var bytes = NmfWriter.Write(ObjReader.Read(obj));
            var (width, height, length) = DimensionsParse(bytes);
            var extent = NmfReader.Read(bytes, obj).Bounds.Extent;
            Check.Near(extent.X, (float)width, 0.001f, $"{Path.GetFileName(obj)} width");
            Check.Near(extent.Y, (float)height, 0.001f, $"{Path.GetFileName(obj)} height");
            Check.Near(extent.Z, (float)length, 0.001f, $"{Path.GetFileName(obj)} length");
            checkedCount++;
        }
        Console.WriteLine($"NOTE convert.launcher: NmfDimensions.Parse accepted {checkedCount} writer outputs with matching extents");
    }

    /// <summary>Builds a synthetic single-mesh model with <paramref name="vertices"/> corners and
    /// <paramref name="triangles"/> triangles (all on the first three corners).</summary>
    static ObjModel Synthetic(int vertices, int triangles)
    {
        var positions = new Vector3d[vertices];
        var normals = new Vector3d[vertices];
        var uvs = new (double U, double V)[vertices];
        for (int i = 0; i < vertices; i++) { positions[i] = new Vector3d(i, 0, 0); normals[i] = new Vector3d(0, 1, 0); uvs[i] = (0, 0); }
        var tris = new (int A, int B, int C)[triangles];
        for (int i = 0; i < triangles; i++) tris[i] = (0, 1, 2);
        return new ObjModel(new[] { "mat" }, new[] { new ObjMesh("m", 0, positions, normals, uvs, tris) });
    }

    static int FirstDifference(byte[] a, byte[] b)
    {
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++) if (a[i] != b[i]) return i;
        return Math.Min(a.Length, b.Length);
    }

    static uint ReadU32(byte[] data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));

    // --- Port of verify_samples.py -------------------------------------------------------------

    static bool Compare(string name, byte[] ours, byte[] theirs, out string detail)
    {
        detail = "";
        var mine = Sections(ours);
        var yours = Sections(theirs);
        if (ours.Length != theirs.Length || !mine.Select(s => s.Label).SequenceEqual(yours.Select(s => s.Label)))
        {
            detail = $"  {name}: FAIL - structural mismatch (ours={ours.Length} theirs={theirs.Length})";
            return false;
        }

        var problems = new List<string>();
        int signFlips = 0, junk = 0;
        for (int k = 0; k < mine.Count; k++)
        {
            var (label, a0, a1) = mine[k];
            var (_, b0, b1) = yours[k];
            var ba = ours.AsSpan(a0, a1 - a0);
            var bb = theirs.AsSpan(b0, b1 - b0);
            if (ba.SequenceEqual(bb)) continue;
            string leaf = label[(label.LastIndexOf('.') + 1)..];
            if (leaf == "tail") { junk++; continue; }
            if (leaf == "name")
            {
                var na = BeforeNul(ba);
                var nb = BeforeNul(bb);
                if (na.SequenceEqual(nb)) { junk++; }
                else problems.Add($"{label}: name differs {BytesRepr(na)} vs {BytesRepr(nb)}");
                continue;
            }

            var bad = new List<(double d, int i)>();
            for (int i = 0; i < (a1 - a0) / 4; i++)
            {
                float x = BinaryPrimitives.ReadSingleLittleEndian(ours.AsSpan(a0 + i * 4, 4));
                float y = BinaryPrimitives.ReadSingleLittleEndian(theirs.AsSpan(b0 + i * 4, 4));
                if (Math.Abs(x - y) > 1e-4) bad.Add((Math.Abs(x - y), i));
            }
            if (bad.Count == 0) continue;
            if (label.EndsWith(".tangent", StringComparison.Ordinal) || label.EndsWith(".binormal", StringComparison.Ordinal))
            {
                var kept = new List<(double d, int i)>();
                foreach (var (d, i) in bad)
                {
                    float x = BinaryPrimitives.ReadSingleLittleEndian(ours.AsSpan(a0 + i * 4, 4));
                    float y = BinaryPrimitives.ReadSingleLittleEndian(theirs.AsSpan(b0 + i * 4, 4));
                    if (Math.Abs(y) > 1e-6 && Math.Abs(Math.Abs(x) - Math.Abs(y)) >= 1e-4) kept.Add((d, i));
                }
                signFlips += bad.Count - kept.Count;
                bad = kept;
                if (bad.Count == 0) continue;
            }
            var worst = bad.MaxBy(x => x.d);
            float wx = BinaryPrimitives.ReadSingleLittleEndian(ours.AsSpan(a0 + worst.i * 4, 4));
            float wy = BinaryPrimitives.ReadSingleLittleEndian(theirs.AsSpan(b0 + worst.i * 4, 4));
            problems.Add($"{label}: max delta {worst.d:G6} at element {worst.i} (ours={wx:G6} theirs={wy:G6})");
        }

        if (problems.Count > 0)
        {
            detail = $"  {name}: FAIL\n      " + string.Join("\n      ", problems);
            return false;
        }
        string note = $"{junk} uninitialised sections";
        if (signFlips > 0) note += $", {signFlips} tangent/binormal sign flips";
        detail = $"  {name}: MATCH ({ours.Length} bytes; float-equal within 1e-4; {note})";
        return true;
    }

    static List<(string Label, int Start, int End)> Sections(byte[] data)
    {
        var outList = new List<(string, int, int)>();
        int matCount = (int)ReadU32(data, 8), objCount = (int)ReadU32(data, 12);
        outList.Add(("header", 0, 0x14));
        int off = 0x14;
        for (int i = 0; i < matCount; i++)
        {
            outList.Add(($"material[{i}].name", off, off + 48));
            outList.Add(($"material[{i}].tail", off + 48, off + 64));
            off += 64;
        }
        for (int i = 0; i < objCount; i++)
        {
            int baseOffset = off;
            int length = (int)ReadU32(data, baseOffset + 4);
            outList.Add(($"object[{i}].type+len", baseOffset, baseOffset + 8));
            outList.Add(($"object[{i}].name", baseOffset + 8, baseOffset + 0x48));
            outList.Add(($"object[{i}].u48", baseOffset + 0x48, baseOffset + 0x4C));
            outList.Add(($"object[{i}].matrixA", baseOffset + 0x4C, baseOffset + 0x8C));
            outList.Add(($"object[{i}].matrixB", baseOffset + 0x8C, baseOffset + 0xCC));
            outList.Add(($"object[{i}].bbox", baseOffset + 0xCC, baseOffset + 0xE4));
            outList.Add(($"object[{i}].groupCount", baseOffset + 0xE4, baseOffset + 0xE8));
            int g = baseOffset + 0xE8;
            int glen = (int)ReadU32(data, g), vc = (int)ReadU32(data, g + 4), ic = (int)ReadU32(data, g + 8);
            outList.Add(($"object[{i}].group.header", g, g + 0x1C));
            int cur = g + 0x1C;
            var streams = new (string label, int size)[]
            {
                ("index", ic * 2), ("position", vc * 12), ("normal", vc * 12), ("tangent", vc * 12),
                ("binormal", vc * 12), ("uv0", vc * 8), ("plane", ic / 3 * 16), ("triAabb", ic / 3 * 24),
            };
            foreach (var (label, size) in streams) { outList.Add(($"object[{i}].{label}", cur, cur + size)); cur += size; }
            outList.Add(($"object[{i}].subgroups", cur, g + glen));
            off = baseOffset + length;
        }
        return outList;
    }

    static byte[] BeforeNul(ReadOnlySpan<byte> bytes)
    {
        int index = bytes.IndexOf((byte)0);
        return (index < 0 ? bytes : bytes[..index]).ToArray();
    }

    static string BytesRepr(byte[] bytes) => "'" + Encoding.Latin1.GetString(bytes).Replace("\\", "\\\\").Replace("'", "\\'") + "'";

    // --- Port of GuiInjector's NmfDimensions.Parse (read-only copy, no project reference) ------

    static (double Width, double Height, double Length) DimensionsParse(byte[] bytes)
    {
        bool converted = bytes.AsSpan().StartsWith("fromObj\0"u8);
        bool native = bytes.AsSpan().StartsWith("B3DMH\0"u8);
        if (!converted && !native) throw new IOException("Unsupported NMF signature.");
        uint U(long at)
        {
            if (at < 0 || at + 4 > bytes.Length) throw new IOException("Truncated NMF.");
            return BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)at, 4));
        }
        long materials = U(8), objects = U(12), offset = (20 + materials * 64 + 7) & ~7L;
        if (objects == 0 || objects > 10000 || offset > bytes.Length) throw new IOException("Invalid NMF object table.");
        double[] min = { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity };
        double[] max = { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };
        for (int obj = 0; obj < objects; obj++)
        {
            long size = U(offset), end = offset + size - (native ? 4 : 0), vertices = U(offset + 0xE8), indices = U(offset + 0xEC);
            if (obj == objects - 1 && end == bytes.Length + 4L && U(16) == bytes.Length) end = bytes.Length;
            if (end <= offset + 0x100 || end > bytes.Length || U(offset + 0xF8) != 0x4013A || vertices == 0 || vertices > 65536)
                throw new IOException("Unsupported or invalid NMF mesh record.");
            long positions = offset + 0x100 + indices * 2;
            if (converted) positions = (positions + 3) & ~3L;
            if (positions + vertices * 56 > end) throw new IOException("NMF vertex streams exceed mesh record.");
            for (long i = 0; i < vertices; i++)
                for (int axis = 0; axis < 3; axis++)
                {
                    float value = BitConverter.UInt32BitsToSingle(U(positions + i * 12 + axis * 4));
                    if (!float.IsFinite(value)) throw new IOException("NMF contains non-finite vertices.");
                    min[axis] = Math.Min(min[axis], value);
                    max[axis] = Math.Max(max[axis], value);
                }
            offset = end;
        }
        return (max[0] - min[0], max[1] - min[1], max[2] - min[2]);
    }
}
