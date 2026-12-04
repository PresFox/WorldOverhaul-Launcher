using System.Text;

namespace WorldOverhaul.BuildingEditor.Formats.Convert;

/// <summary>
/// Writes the "fromObj" NMF variant, a byte-for-byte port of <c>build_group</c> /
/// <c>build_object</c> / <c>build_nmf</c> in <c>assets/two_floor_test/tools/obj_to_nmf.py</c>. All
/// intermediate maths is double (Python floats are doubles and <c>struct.pack("&lt;3f")</c> rounds
/// once at the write), so the output equals the Python writer's byte for byte.
/// </summary>
public static partial class NmfWriter
{
    public const uint VertexFlags = 0x4013A;   // Base 0x02, normal, tangent, binormal, uv0, per-triangle data.

    const int ObjectHeader = 0xE8;
    const int GroupHeader = 0x1C;
    const int MaterialRecord = 0x40;
    const int MaxVertices = 65536;

    public static byte[] Write(ObjModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var entries = new List<(ObjMesh Mesh, SceneRange[] Ranges)>(model.Meshes.Count);
        foreach (var mesh in model.Meshes)
            entries.Add((mesh, new[] { new SceneRange(0, mesh.Triangles.Count * 3, mesh.MaterialIndex) }));
        return Write(model.Materials, entries);
    }

    /// <summary>The same writer over the reader's model, for round trips. Positions, normals and UVs
    /// are copied into double and the tangent frame is recomputed from the UV gradient exactly as for
    /// OBJ; every mesh range becomes its own sub-group record (first index, index count, material
    /// index), so a model read back from this writer's own output writes identical bytes.</summary>
    public static byte[] Write(SceneModel scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var entries = new List<(ObjMesh Mesh, SceneRange[] Ranges)>(scene.Meshes.Count);
        foreach (var mesh in scene.Meshes)
        {
            var positions = new Vector3d[mesh.Positions.Length];
            for (int i = 0; i < positions.Length; i++) positions[i] = new Vector3d(mesh.Positions[i].X, mesh.Positions[i].Y, mesh.Positions[i].Z);
            var normals = new Vector3d[mesh.Normals.Length];
            for (int i = 0; i < normals.Length; i++) normals[i] = new Vector3d(mesh.Normals[i].X, mesh.Normals[i].Y, mesh.Normals[i].Z);
            var uvs = new (double U, double V)[mesh.Positions.Length];
            for (int i = 0; i < uvs.Length; i++)
                uvs[i] = mesh.Uvs != null && i < mesh.Uvs.Length ? (mesh.Uvs[i].X, mesh.Uvs[i].Y) : (0.0, 0.0);
            var triangles = new (int A, int B, int C)[mesh.Indices.Length / 3];
            for (int i = 0; i < triangles.Length; i++)
                triangles[i] = (mesh.Indices[i * 3], mesh.Indices[i * 3 + 1], mesh.Indices[i * 3 + 2]);
            var ranges = mesh.Ranges.Length > 0 ? mesh.Ranges : new[] { new SceneRange(0, mesh.Indices.Length, 0) };
            entries.Add((new ObjMesh(mesh.Name, ranges[0].MaterialIndex, positions, normals, uvs, triangles), ranges));
        }
        return Write(scene.MaterialNames, entries);
    }

    static byte[] Write(IReadOnlyList<string> materials, IReadOnlyList<(ObjMesh Mesh, SceneRange[] Ranges)> meshes,
        IReadOnlyList<NativeBone>? bones = null, IReadOnlyDictionary<ObjMesh, NativeMeshSkin>? skins = null)
    {
        using var body = new MemoryStream();
        using (var w = new BinaryWriter(body, Encoding.UTF8, leaveOpen: true))
        {
            foreach (var name in materials)
            {
                byte[] encoded = Encoding.Latin1.GetBytes(name);
                int keep = Math.Min(encoded.Length, 47);        // name.encode("latin1","replace")[:47]
                WritePaddedName(w, encoded, keep, 48);
                w.Write(0u);
                w.Write(0u);
                w.Write(7u);
                w.Write((uint)keep);
            }
            if (bones != null)
            {
                var bounds = SkinBounds(meshes, skins!, bones.Count);
                for (int i = 0; i < bones.Count; i++) WriteBone(w, bones[i], bounds[i]);
            }
            foreach (var (mesh, ranges) in meshes)
                WriteObject(w, mesh, ranges, skins != null && skins.TryGetValue(mesh, out var skin) ? skin : null);
        }

        uint total = (uint)(0x14 + body.Length);
        using var result = new MemoryStream();
        using (var w = new BinaryWriter(result, Encoding.UTF8, leaveOpen: true))
        {
            if (bones == null) w.Write("fromObj\0"u8);
            else w.Write("B3DMH\0"u8);
            if (bones != null) { w.Write((byte)'1'); w.Write((byte)'0'); }
            w.Write((uint)materials.Count);
            w.Write((uint)(meshes.Count + (bones?.Count ?? 0)));
            w.Write(total);
            w.Write(body.GetBuffer(), 0, (int)body.Length);
        }
        return result.ToArray();
    }

    static void WriteObject(BinaryWriter w, ObjMesh mesh, IReadOnlyList<SceneRange> ranges, NativeMeshSkin? skin = null)
    {
        byte[] group = BuildGroup(mesh, ranges, skin);

        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
        foreach (var p in mesh.Positions)
        {
            if (p.X < minX) minX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.Z < minZ) minZ = p.Z;
            if (p.X > maxX) maxX = p.X;
            if (p.Y > maxY) maxY = p.Y;
            if (p.Z > maxZ) maxZ = p.Z;
        }

        byte[] encoded = Encoding.Latin1.GetBytes(mesh.Name);
        int keep = Math.Min(encoded.Length, 63);                // name.encode("latin1","replace")[:63]

        using var body = new MemoryStream();
        using (var bw = new BinaryWriter(body, Encoding.UTF8, leaveOpen: true))
        {
            WritePaddedName(bw, encoded, keep, 64);
            bw.Write(0u);                                       // +0x48
            WriteIdentity(bw);                                  // matrix A +0x4C
            WriteIdentity(bw);                                  // matrix B +0x8C
            bw.Write((float)minX); bw.Write((float)minY); bw.Write((float)minZ);
            bw.Write((float)maxX); bw.Write((float)maxY); bw.Write((float)maxZ);
            bw.Write(1u);                                       // +0xE4 draw-group count
            bw.Write(group);
        }

        w.Write(0);                                             // record type 0
        w.Write((uint)(ObjectHeader + group.Length));           // record length
        w.Write(body.GetBuffer(), 0, (int)body.Length);
    }

    static byte[] BuildGroup(ObjMesh mesh, IReadOnlyList<SceneRange> ranges, NativeMeshSkin? skin = null)
    {
        int vertexCount = mesh.Positions.Count;
        var palette = skin == null ? Array.Empty<int>() : SkinPalette(skin, vertexCount);
        if (vertexCount > MaxVertices)
            throw new InvalidDataException($"object {ConvertText.PyRepr(mesh.Name)} has {vertexCount} vertices; NMF indices are uint16");

        int triangleCount = mesh.Triangles.Count;
        int indexCount = triangleCount * 3;

        // Shared preparation owns UV-gradient generation. Old direct writer callers keep its
        // legacy sign convention; prepared/imported meshes supply an explicitly handed frame.
        var frames = mesh.TangentFrames ?? MeshPreparation.CreateTangentFrames(mesh, legacyConvention: true);
        if (frames.Count != vertexCount) throw new InvalidDataException("Tangent and vertex counts differ.");
        var tangents = new Vector3d[vertexCount];
        var binormals = new Vector3d[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            var frame = frames[i];
            if (mesh.TangentFrames == null)
            {
                tangents[i] = frame.Tangent;
                binormals[i] = frame.Bitangent;
                continue;
            }
            var n = Normalize(mesh.Normals[i]);
            double tx = frame.Tangent.X, ty = frame.Tangent.Y, tz = frame.Tangent.Z;
            double dot = tx * n.X + ty * n.Y + tz * n.Z;
            var t = Normalize(new Vector3d(tx - n.X * dot, ty - n.Y * dot, tz - n.Z * dot));
            if (t.X == 0.0 && t.Y == 0.0 && t.Z == 0.0)
            {
                var axis = Math.Abs(n.Z) < 0.9 ? new Vector3d(0, 0, 1) : new Vector3d(1, 0, 0);
                t = Normalize(Cross(n, axis));
            }
            tangents[i] = t;
            var b = Normalize(Cross(n, t));
            double handedness = b.X * frame.Bitangent.X + b.Y * frame.Bitangent.Y + b.Z * frame.Bitangent.Z;
            if (!double.IsFinite(handedness)) throw new InvalidDataException("Tangent frame contains nonfinite values.");
            binormals[i] = handedness < 0 ? new Vector3d(-b.X, -b.Y, -b.Z) : b;
        }

        using var payload = new MemoryStream();
        using (var w = new BinaryWriter(payload, Encoding.UTF8, leaveOpen: true))
        {
            foreach (var tri in mesh.Triangles) { w.Write((ushort)tri.A); w.Write((ushort)tri.B); w.Write((ushort)tri.C); }
            foreach (var p in mesh.Positions) { w.Write((float)p.X); w.Write((float)p.Y); w.Write((float)p.Z); }
            for (int i = 0; i < vertexCount; i++)
            {
                var n = Normalize(mesh.Normals[i]);
                w.Write((float)n.X); w.Write((float)n.Y); w.Write((float)n.Z);
            }
            foreach (var t in tangents) { w.Write((float)t.X); w.Write((float)t.Y); w.Write((float)t.Z); }
            foreach (var b in binormals) { w.Write((float)b.X); w.Write((float)b.Y); w.Write((float)b.Z); }
            foreach (var uv in mesh.Uvs) { w.Write((float)uv.U); w.Write((float)uv.V); }
            if (skin != null) WriteSkinStreams(w, skin, palette);
            foreach (var (i0, i1, i2) in mesh.Triangles)
            {
                var p0 = mesh.Positions[i0]; var p1 = mesh.Positions[i1]; var p2 = mesh.Positions[i2];
                var n = Normalize(Cross(new Vector3d(p1.X - p0.X, p1.Y - p0.Y, p1.Z - p0.Z), new Vector3d(p2.X - p0.X, p2.Y - p0.Y, p2.Z - p0.Z)));
                w.Write((float)n.X); w.Write((float)n.Y); w.Write((float)n.Z);
                w.Write((float)(-(n.X * p0.X + n.Y * p0.Y + n.Z * p0.Z)));
            }
            foreach (var (i0, i1, i2) in mesh.Triangles)
            {
                var p0 = mesh.Positions[i0]; var p1 = mesh.Positions[i1]; var p2 = mesh.Positions[i2];
                w.Write((float)Math.Min(Math.Min(p0.X, p1.X), p2.X));
                w.Write((float)Math.Min(Math.Min(p0.Y, p1.Y), p2.Y));
                w.Write((float)Math.Min(Math.Min(p0.Z, p1.Z), p2.Z));
                w.Write((float)Math.Max(Math.Max(p0.X, p1.X), p2.X));
                w.Write((float)Math.Max(Math.Max(p0.Y, p1.Y), p2.Y));
                w.Write((float)Math.Max(Math.Max(p0.Z, p1.Z), p2.Z));
            }
            foreach (var range in ranges)
            {
                w.Write((uint)range.FirstIndex);                // sub-group first index
                w.Write((uint)range.IndexCount);                // sub-group index count
                w.Write((ushort)range.MaterialIndex);           // sub-group material
                w.Write((short)palette.Length);
                foreach (int bone in palette) w.Write(checked((ushort)bone));
            }
        }

        using var group = new MemoryStream();
        using (var w = new BinaryWriter(group, Encoding.UTF8, leaveOpen: true))
        {
            w.Write((uint)(GroupHeader + payload.Length));
            w.Write((uint)vertexCount);
            w.Write((uint)indexCount);
            w.Write((uint)ranges.Count);                        // one sub-group per range
            w.Write(0u);                                        // no extra stream sets
            w.Write(VertexFlags | (skin == null ? 0u : 0x30000u));
            w.Write(0u);
            w.Write(payload.GetBuffer(), 0, (int)payload.Length);
        }
        return group.ToArray();
    }

    static Vector3d Normalize(Vector3d v)
    {
        double length = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        if (length < 1e-12) return new Vector3d(0, 0, 0);
        return new Vector3d(v.X / length, v.Y / length, v.Z / length);
    }

    static Vector3d Cross(Vector3d a, Vector3d b) => new(
        a.Y * b.Z - a.Z * b.Y,
        a.Z * b.X - a.X * b.Z,
        a.X * b.Y - a.Y * b.X);

    static void WriteIdentity(BinaryWriter w)
    {
        w.Write(1f); w.Write(0f); w.Write(0f); w.Write(0f);
        w.Write(0f); w.Write(1f); w.Write(0f); w.Write(0f);
        w.Write(0f); w.Write(0f); w.Write(1f); w.Write(0f);
        w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f);
    }

    static void WritePaddedName(BinaryWriter w, byte[] encoded, int keep, int size)
    {
        w.Write(encoded, 0, keep);
        for (int i = keep; i < size; i++) w.Write((byte)0);
    }
}
