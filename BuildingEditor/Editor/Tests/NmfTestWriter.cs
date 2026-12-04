using System.Numerics;
using System.Text;

namespace WorldOverhaul.BuildingEditor.Tests;

/// <summary>
/// Test-only writer for the "fromObj" variant. It emits the layout documented at the top of
/// assets/two_floor_test/tools/obj_to_nmf.py, so the synthetic file in nmf.synthetic is byte for
/// byte what the official converter produces.
/// </summary>
internal static class NmfTestWriter
{
    public const uint VertexFlags = 0x4013A;   // Base 0x02, normal, tangent, binormal, uv0, per-triangle data.
    public const int ObjectHeaderBytes = 0xE8;
    public const int GroupHeaderBytes = 0x1C;

    /// <summary>Where the index stream of the single object starts, for tests that corrupt one index.</summary>
    public static int IndexStreamOffset(int materialCount) => 0x14 + materialCount * 0x40 + ObjectHeaderBytes + GroupHeaderBytes;

    public static byte[] Build(string nodeName, IReadOnlyList<string> materials, Vector3[] positions, Vector2[] uvs, Vector3[] normals, ushort[] indices)
    {
        var triangles = indices.Length / 3;
        var payload = new List<byte>();
        foreach (var index in indices) payload.AddRange(BitConverter.GetBytes(index));
        foreach (var position in positions) AddVector3(payload, position);
        foreach (var normal in normals) AddVector3(payload, normal);
        foreach (var position in positions) AddVector3(payload, Vector3.Normalize(new Vector3(-position.Z, 0f, position.X)) + Vector3.UnitY);
        foreach (var position in positions) AddVector3(payload, Vector3.Normalize(new Vector3(position.X, 0f, -position.Z) + Vector3.UnitY));
        foreach (var uv in uvs) AddVector2(payload, uv);
        for (int t = 0; t < triangles; t++)   // Per-triangle plane.
        {
            var face = Vector3.Normalize(Vector3.Cross(positions[indices[t * 3 + 1]] - positions[indices[t * 3]], positions[indices[t * 3 + 2]] - positions[indices[t * 3]]));
            AddVector3(payload, face);
            payload.AddRange(BitConverter.GetBytes(-Vector3.Dot(face, positions[indices[t * 3]])));
        }
        for (int t = 0; t < triangles; t++)   // Per-triangle box.
        {
            var box = Viewport.Bounds3.FromPoints(new[] { positions[indices[t * 3]], positions[indices[t * 3 + 1]], positions[indices[t * 3 + 2]] });
            AddVector3(payload, box.Min);
            AddVector3(payload, box.Max);
        }
        AddUInt32(payload, 0);                       // One sub-group.
        AddUInt32(payload, (uint)indices.Length);
        AddUInt16(payload, 0);
        AddUInt16(payload, 0);

        var group = new List<byte>();
        AddUInt32(group, (uint)(GroupHeaderBytes + payload.Count));
        AddUInt32(group, (uint)positions.Length);
        AddUInt32(group, (uint)indices.Length);
        AddUInt32(group, 1);                          // Sub-groups.
        AddUInt32(group, 0);                          // Extra stream sets.
        AddUInt32(group, VertexFlags);
        AddUInt32(group, 0);
        group.AddRange(payload);

        var bounds = Viewport.Bounds3.FromPoints(positions);
        var body = new List<byte>();
        AddName(body, nodeName, 64);
        AddUInt32(body, 0);
        for (int i = 0; i < 32; i++) AddFloat(body, i / 4 == i % 4 ? 1f : 0f);   // Two identity matrices.
        AddVector3(body, bounds.Min);
        AddVector3(body, bounds.Max);
        AddUInt32(body, 1);                           // One draw group.
        body.AddRange(group);

        var file = new List<byte>();
        file.AddRange(Encoding.ASCII.GetBytes("fromObj\0"));
        AddUInt32(file, (uint)materials.Count);
        AddUInt32(file, 1);                           // One object.
        AddUInt32(file, (uint)(0x14 + materials.Count * 0x40 + 8 + body.Count));
        foreach (var material in materials)
        {
            AddName(file, material, 48);
            AddUInt32(file, 0);
            AddUInt32(file, 0);
            AddUInt32(file, 7);
            AddUInt32(file, (uint)material.Length);
        }
        var length = new List<byte>();
        AddUInt32(length, 0);                         // Record type 0.
        AddUInt32(length, (uint)(ObjectHeaderBytes + group.Count));
        length.AddRange(body);
        file.AddRange(length);
        return file.ToArray();
    }

    static void AddName(List<byte> target, string name, int size)
    {
        var encoded = Encoding.Latin1.GetBytes(name);
        target.AddRange(encoded[..Math.Min(encoded.Length, size)]);
        target.AddRange(new byte[Math.Max(0, size - encoded.Length)]);
    }

    static void AddVector2(List<byte> target, Vector2 value)
    {
        AddFloat(target, value.X);
        AddFloat(target, value.Y);
    }

    static void AddVector3(List<byte> target, Vector3 value)
    {
        AddFloat(target, value.X);
        AddFloat(target, value.Y);
        AddFloat(target, value.Z);
    }

    static void AddFloat(List<byte> target, float value) => target.AddRange(BitConverter.GetBytes(value));

    static void AddUInt32(List<byte> target, uint value) => target.AddRange(BitConverter.GetBytes(value));

    static void AddUInt16(List<byte> target, ushort value) => target.AddRange(BitConverter.GetBytes(value));
}
