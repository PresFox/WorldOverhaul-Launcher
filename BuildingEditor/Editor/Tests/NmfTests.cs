using System.Numerics;
using System.Text;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class NmfTests
{
    /// <summary>The synthetic file: one material, one node, one draw group, flags 0x4013A.</summary>
    public static void Synthetic()
    {
        var positions = new[]
        {
            new Vector3(0f, 0f, 0f), new Vector3(2f, 0f, 0f), new Vector3(2f, 0f, 3f), new Vector3(0f, 0f, 3f),
        };
        var uvs = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
        var normals = new[] { Vector3.UnitY, Vector3.UnitY, Vector3.UnitY, Vector3.UnitY };
        var indices = new ushort[] { 0, 1, 2, 0, 2, 3 };
        var bytes = NmfTestWriter.Build("box", new[] { "mat" }, positions, uvs, normals, indices);

        var model = NmfReader.Read(bytes, "synthetic.nmf");
        Check.Equal(NmfReader.FromObjSignature, model.Signature, "signature");
        Check.Equal(1, model.MaterialNames.Count, "material count");
        Check.Equal("mat", model.MaterialNames[0], "material name");
        Check.Equal(1, model.Meshes.Count, "mesh count");
        var mesh = model.Meshes[0];
        Check.Equal("box", mesh.Name, "mesh name");
        Check.Equal(4, mesh.VertexCount, "vertex count");
        Check.Equal(6, mesh.Indices.Length, "index count");
        Check.Equal(2, mesh.TriangleCount, "triangle count");
        Check.Require(mesh.Tangents != null && mesh.Binormals != null && mesh.Uvs != null, "the tangent, binormal and uv streams must be present");
        Check.Equal(1, mesh.Ranges.Length, "range count");
        Check.Near(new Vector3(0f, 0f, 0f), model.Bounds.Min, 0.0001f, "bounds min");
        Check.Near(new Vector3(2f, 0f, 3f), model.Bounds.Max, 0.0001f, "bounds max");
        Check.Near(new Vector3(1f, 0f, 1.5f), model.Bounds.Center, 0.0001f, "bounds centre");
        Check.Near(positions[2], mesh.Positions[2], 0f, "vertex 2");

        Check.Reject(() => NmfReader.Read(bytes[..^10], "truncated.nmf"), "an NMF truncated by ten bytes");
        var badIndex = (byte[])bytes.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(badIndex.AsSpan(NmfTestWriter.IndexStreamOffset(1) + 2 * 3), 9);
        Check.Reject(() => NmfReader.Read(badIndex, "badindex.nmf"), "an index past the vertex count");
        Check.Reject(() => NmfReader.Read(Signed(bytes, "B3DMH!"), "badsignature.nmf"), "an unknown signature");

        // The signature is the only difference between the two layouts, so a well formed B3DMH also reads.
        var native = NmfReader.Read(Signed(bytes, "B3DMH\0\0\0"), "native.nmf");
        Check.Equal(NmfReader.NativeSignature, native.Signature, "native signature");
        Check.Equal(1, native.Meshes.Count, "native mesh count");
        CheckStaticPlacement(bytes, positions);
    }

    static void CheckStaticPlacement(byte[] source, Vector3[] positions)
    {
        var delta = new Vector3(-2.5f, 4f, 0.125f);
        const int nodeStart = 0x14 + 0x40;
        int positionStart = NmfTestWriter.IndexStreamOffset(1) + 6 * sizeof(ushort);
        int planeStart = positionStart + positions.Length * 56;
        int faceBoxStart = planeStart + 2 * 16;
        var min = positions[0] + delta;
        var max = positions[2] + delta;
        var expected = (byte[])source.Clone();
        void WriteVector(int at, Vector3 value)
        {
            BitConverter.TryWriteBytes(expected.AsSpan(at), value.X);
            BitConverter.TryWriteBytes(expected.AsSpan(at + 4), value.Y);
            BitConverter.TryWriteBytes(expected.AsSpan(at + 8), value.Z);
        }
        WriteVector(nodeStart + 0x7C, delta);
        WriteVector(nodeStart + 0xBC, delta);
        WriteVector(nodeStart + 0xCC, min);
        WriteVector(nodeStart + 0xD8, max);
        for (int i = 0; i < positions.Length; i++) WriteVector(positionStart + i * 12, positions[i] + delta);
        for (int face = 0; face < 2; face++)
        {
            // Both triangles face -Y, so d = delta.Y after the translation.
            BitConverter.TryWriteBytes(expected.AsSpan(planeStart + face * 16 + 12), delta.Y);
            WriteVector(faceBoxStart + face * 24, min);
            WriteVector(faceBoxStart + face * 24 + 12, max);
        }
        var original = (byte[])source.Clone();
        var translated = NmfReader.TranslateStatic(source, delta, "static.nmf");
        Check.Require(translated.SequenceEqual(expected), "placement must shift vertices, node and triangle boxes, and planes, preserving every other byte");
        var placed = NmfReader.Read(translated, "placed.nmf");
        Check.Near(delta, placed.Origin, 0f, "placed world origin");
        Check.Near(min, placed.Bounds.Min, 0f, "placed min");
        Check.Near(max, placed.Bounds.Max, 0f, "placed max");
        var unchanged = NmfReader.TranslateStatic(source, Vector3.Zero, "static.nmf");
        Check.Require(unchanged.SequenceEqual(original) && !ReferenceEquals(unchanged, source), "zero placement returns an unchanged copy");
        Check.Require(source.SequenceEqual(original), "placement keeps the source model unchanged");
        Check.Reject(() => NmfReader.TranslateStatic(source[..^10], delta, "short.nmf"), "truncated placement streams");

        // A nonzero world transform is authored independently of the vertex box. A
        // second node authored relative to the first keeps that local translation.
        var multi = source.Concat(source[nodeStart..]).ToArray();
        BitConverter.TryWriteBytes(multi.AsSpan(12), 2);
        BitConverter.TryWriteBytes(multi.AsSpan(16), multi.Length);
        var second = source.Length;
        BitConverter.TryWriteBytes(multi.AsSpan(nodeStart + 0x48), (short)-1);
        BitConverter.TryWriteBytes(multi.AsSpan(nodeStart + 0x7C), 3f);
        BitConverter.TryWriteBytes(multi.AsSpan(nodeStart + 0xBC), 3f);
        BitConverter.TryWriteBytes(multi.AsSpan(second + 0x7C), 11f);
        BitConverter.TryWriteBytes(multi.AsSpan(second + 0xBC), 8f);
        Check.Near(new Vector3(3,0,0), NmfReader.Read(multi, "parented.nmf").Origin, 0, "origin independent of geometry");
        var moved = NmfReader.TranslateStatic(multi, delta, "parented.nmf");
        Check.Near(3 + delta.X, BitConverter.ToSingle(moved, nodeStart + 0x7C), 0, "root world origin");
        Check.Near(3 + delta.X, BitConverter.ToSingle(moved, nodeStart + 0xBC), 0, "root local origin");
        Check.Near(11 + delta.X, BitConverter.ToSingle(moved, second + 0x7C), 0, "child world origin");
        Check.Near(8, BitConverter.ToSingle(moved, second + 0xBC), 0, "child local origin");
    }

    public static void Fixture()
    {
        string path = Fixtures.BuildingFile("two_floor_test.nmf");
        var bytes = File.ReadAllBytes(path);
        var model = NmfReader.Read(bytes, path);
        // The file's own size word matches its length and every record's declared length matches
        // how far the walk reaches, so the counts below are the file's. two_floor_test.nmf_debug
        // was written from an older, smaller structure mesh (384 vertices, 576 indices, total size
        // 42884 against the 58052 bytes on disk).
        Check.Equal((long)bytes.Length, BitConverter.ToUInt32(bytes, 16), "the declared total size");
        Check.Equal(NmfReader.FromObjSignature, model.Signature, "signature");
        Check.Equal(1, model.MaterialNames.Count, "material count");
        Check.Equal("two_floor_test", model.MaterialNames[0], "material name");
        string[] names = ["ground_slab", "upper_slab", "ramp_deck", "structure"];
        int[][] counts = [[24, 36], [48, 72], [72, 108], [576, 864]];
        Check.Equal(names.Length, model.Meshes.Count, "mesh count");
        for (int i = 0; i < names.Length; i++)
        {
            var mesh = model.Meshes[i];
            Check.Equal(names[i], mesh.Name, $"mesh {i} name");
            Check.Equal(counts[i][0], mesh.VertexCount, $"{names[i]} vertex count");
            Check.Equal(counts[i][1], mesh.Indices.Length, $"{names[i]} index count");
            Check.Equal(mesh.VertexCount, mesh.Normals.Length, $"{names[i]} normal count");
            Check.Require(mesh.Uvs != null && mesh.Uvs.Length == mesh.VertexCount, $"{names[i]} uv stream");
            Check.Require(mesh.Ranges.Length > 0, $"{names[i]} material ranges");
            foreach (var index in mesh.Indices) Check.Require(index < mesh.VertexCount, $"{names[i]} index {index} out of range");
        }
        Check.Near(-18f, model.Bounds.Min.X, 0.001f, "bounds min x");
        Check.Near(18f, model.Bounds.Max.X, 0.001f, "bounds max x");
        Check.Near(-24.3f, model.Bounds.Min.Z, 0.001f, "bounds min z");
        Check.Near(20.5f, model.Bounds.Max.Z, 0.001f, "bounds max z");
        Check.Near(4.6f, model.Bounds.Max.Y, 0.001f, "bounds max y");
        Check.Near(-0.4f, model.Bounds.Min.Y, 0.001f, "bounds min y");   // The foundation dips below the ground plane.
    }

    /// <summary>
    /// Every converter sample parses, and the vertex count matches the OBJ it came from. The
    /// samples live in <c>Editor\Tests\fixtures\samples</c>; a machine without the source tree
    /// skips this check.
    /// </summary>
    public static void Samples()
    {
        int files = 0, compared = 0;
        foreach (var folder in new[] { Fixtures.SamplesDirectory(Fixtures.Samples), Fixtures.SamplesDirectory(Fixtures.SamplesMaterial) })
            foreach (var path in Directory.GetFiles(folder, "*.nmf").OrderBy(x => x, StringComparer.Ordinal))
            {
                var model = NmfReader.Read(path);
                files++;
                Check.Require(model.Meshes.Count > 0, Path.GetFileName(path) + " has no meshes");
                var objPath = Path.ChangeExtension(path, ".obj");
                if (!File.Exists(objPath)) continue;
                int vertices = model.Meshes.Sum(m => m.VertexCount);
                int corners = ObjFile.FaceCorners(objPath);
                Check.Equal(corners, vertices, $"{Path.GetFileName(path)} vertex count against {Path.GetFileName(objPath)} face corners");
                compared++;
            }
        Console.WriteLine($"NOTE nmf.samples: parsed {files} sample NMF files, {compared} against their OBJ face corners");
    }

    /// <summary>Every native building model parses with sane indices and finite bounds.</summary>
    public static void Native()
    {
        var folder = Fixtures.Directory(Fixtures.Buildings);
        var failures = new List<string>();
        int files = 0;
        foreach (var path in Directory.GetFiles(folder, "*.nmf").OrderBy(x => x, StringComparer.Ordinal))
        {
            files++;
            try
            {
                var model = NmfReader.Read(path);
                if (model.Meshes.Count == 0) throw new InvalidDataException("no meshes");
                if (model.Bounds.IsEmpty) throw new InvalidDataException("empty bounds");
                foreach (var mesh in model.Meshes)
                {
                    foreach (var index in mesh.Indices)
                        if (index >= mesh.VertexCount) throw new InvalidDataException($"index {index} out of range in {mesh.Name}");
                    if (!float.IsFinite(mesh.Bounds.Min.X + mesh.Bounds.Min.Y + mesh.Bounds.Min.Z + mesh.Bounds.Max.X + mesh.Bounds.Max.Y + mesh.Bounds.Max.Z))
                        throw new InvalidDataException("non-finite bounds in " + mesh.Name);
                }
            }
            catch (Exception ex)
            {
                failures.Add($"{Path.GetFileName(path)} ({ex.Message})");
            }
        }
        Console.WriteLine($"NOTE nmf.native: parsed {files} native NMF files from {folder}");
        Check.Require(files > 0, "no native NMF files were found in " + folder);
        var bus = NmfReader.Read(Fixtures.File(Path.Combine(folder, "bus_endstation_big.nmf")));
        Check.Require(bus.Meshes.Count > 0 && !bus.Bounds.IsEmpty, "bus_endstation_big.nmf parsed without meshes");
        Check.Require(failures.Count == 0, $"{failures.Count} of {files} native NMF files did not parse: {string.Join("; ", failures)}");
    }

    /// <summary>Swaps the eight signature bytes for <paramref name="signature"/> padded with NULs.</summary>
    static byte[] Signed(byte[] model, string signature)
    {
        var copy = (byte[])model.Clone();
        var bytes = Encoding.ASCII.GetBytes(signature);
        Array.Copy(bytes, copy, Math.Min(bytes.Length, 8));
        return copy;
    }
}
