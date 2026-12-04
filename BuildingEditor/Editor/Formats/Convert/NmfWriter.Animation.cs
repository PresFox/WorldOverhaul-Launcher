using System.Numerics;

namespace WorldOverhaul.BuildingEditor.Formats.Convert;

public static partial class NmfWriter
{
    // The native shader palette has 72 entries; byte indices alone do not imply a 256-bone limit.
    public const int MaxSkinPalette = 72;

    public static byte[] Write(ObjModel model, IReadOnlyList<NativeBone> bones,
        IReadOnlyDictionary<ObjMesh, NativeMeshSkin> skins)
    {
        if (bones.Count == 0) return Write(model);
        if (bones.Count > ushort.MaxValue) throw new InvalidDataException("Too many native transform nodes.");
        if (bones.Select(b => b.Name).Distinct(StringComparer.Ordinal).Count() != bones.Count)
            throw new InvalidDataException("Native bone names must be unique.");
        foreach (var mesh in model.Meshes)
        {
            if (!skins.TryGetValue(mesh, out var skin)) throw new InvalidDataException($"Missing animation binding for {mesh.Name}.");
            if (skin.Vertices.SelectMany(v => v).Any(v => v.BoneIndex < 0 || v.BoneIndex >= bones.Count))
                throw new InvalidDataException($"Invalid bone reference on {mesh.Name}.");
        }
        var entries = model.Meshes.Select(mesh => (mesh, new[] {
            new SceneRange(0, mesh.Triangles.Count * 3, mesh.MaterialIndex) })).ToArray();
        return Write(model.Materials, entries, bones, skins);
    }

    static (Vector3 Min, Vector3 Max)[] SkinBounds(
        IReadOnlyList<(ObjMesh Mesh, SceneRange[] Ranges)> meshes,
        IReadOnlyDictionary<ObjMesh, NativeMeshSkin> skins, int boneCount)
    {
        var bounds = Enumerable.Range(0, boneCount).Select(_ =>
            (Min: new Vector3(float.PositiveInfinity), Max: new Vector3(float.NegativeInfinity))).ToArray();
        foreach (var (mesh, _) in meshes)
        {
            var skin = skins[mesh];
            if (skin.Vertices.Count != mesh.Positions.Count)
                throw new InvalidDataException("Skin vertex count differs from geometry.");
            for (int i = 0; i < skin.Vertices.Count; i++)
            {
                var p = mesh.Positions[i];
                var point = new Vector3((float)p.X, (float)p.Y, (float)p.Z);
                foreach (var influence in skin.Vertices[i])
                {
                    int b = influence.BoneIndex;
                    bounds[b] = (Vector3.Min(bounds[b].Min, point), Vector3.Max(bounds[b].Max, point));
                }
            }
        }
        for (int i = 0; i < bounds.Length; i++)
            if (float.IsPositiveInfinity(bounds[i].Min.X)) bounds[i] = (Vector3.Zero, Vector3.Zero);
        return bounds;
    }

    static void WriteBone(BinaryWriter writer, NativeBone bone, (Vector3 Min, Vector3 Max) bounds)
    {
        writer.Write(1u); writer.Write(0x124u);
        NafWriter.WriteName(writer, bone.Name);
        writer.Write((short)-1); writer.Write((short)0);
        NafWriter.WriteMatrix(writer, bone.BindMatrix);
        NafWriter.WriteMatrix(writer, bone.BindMatrix);
        writer.Write(bounds.Min.X); writer.Write(bounds.Min.Y); writer.Write(bounds.Min.Z);
        writer.Write(bounds.Max.X); writer.Write(bounds.Max.Y); writer.Write(bounds.Max.Z);
        NafWriter.WriteMatrix(writer, bone.InverseBindMatrix);
    }

    static int[] SkinPalette(NativeMeshSkin skin, int vertices)
    {
        if (skin.Vertices.Count != vertices) throw new InvalidDataException("Skin vertex count differs from geometry.");
        foreach (var influences in skin.Vertices)
        {
            if (influences.Length is < 1 or > 4 || influences.Any(i => !float.IsFinite(i.Weight) || i.Weight <= 0))
                throw new InvalidDataException("Each vertex needs one to four finite positive skin weights.");
        }
        int[] palette = skin.Vertices.SelectMany(v => v).Select(v => v.BoneIndex).Distinct().Order().ToArray();
        if (palette.Length > MaxSkinPalette) throw new InvalidDataException($"A draw group references {palette.Length} bones; native limit is {MaxSkinPalette}.");
        return palette;
    }

    static void WriteSkinStreams(BinaryWriter writer, NativeMeshSkin skin, int[] palette)
    {
        foreach (var vertex in skin.Vertices)
        {
            double sum = vertex.Sum(v => (double)v.Weight);
            int remaining = 32767;
            for (int slot = 0; slot < 4; slot++)
            {
                int weight = slot >= vertex.Length ? 0 : slot == vertex.Length - 1 ? remaining
                    : Math.Clamp((int)Math.Round(vertex[slot].Weight / sum * 32767), 0, remaining);
                writer.Write((ushort)weight); remaining -= weight;
            }
        }
        foreach (var vertex in skin.Vertices)
            for (int slot = 0; slot < 4; slot++)
                writer.Write(slot < vertex.Length ? checked((byte)Array.IndexOf(palette, vertex[slot].BoneIndex)) : (byte)0);
    }
}
