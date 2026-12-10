using System.Numerics;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Formats;

/// <summary>One draw range inside a mesh: the sub-group record of an NMF draw group.</summary>
public readonly record struct SceneRange(int FirstIndex, int IndexCount, int MaterialIndex);

/// <summary>
/// One draw group of an NMF file. Positions, normals and indices are always present; tangents,
/// binormals and UVs are null when the file does not carry the corresponding stream. Bounds are
/// always measured from <see cref="Positions"/> (the header box of native files is stale).
/// </summary>
public sealed record SceneMesh(
    string Name,
    Vector3[] Positions,
    Vector3[] Normals,
    Vector3[]? Tangents,
    Vector3[]? Binormals,
    Vector2[]? Uvs,
    ushort[] Indices,
    SceneRange[] Ranges,
    Bounds3 Bounds)
{
    public int VertexCount => Positions.Length;
    public int TriangleCount => Indices.Length / 3;
}

/// <summary>Everything an NMF file holds: the material table, the meshes in file order, one box.</summary>
public sealed record SceneModel(
    string Signature,
    IReadOnlyList<string> MaterialNames,
    IReadOnlyList<SceneMesh> Meshes,
    Bounds3 Bounds)
{
    /// <summary>The first drawable node's authored world-matrix translation in NMF coordinates.</summary>
    public Vector3 Origin { get; init; }
    public bool CanTranslateOrigin { get; init; }

    /// <summary>The material name for a mesh range, falling back to the index when out of range.</summary>
    public string MaterialName(int materialIndex) =>
        materialIndex >= 0 && materialIndex < MaterialNames.Count ? MaterialNames[materialIndex] : "#" + materialIndex;
}
