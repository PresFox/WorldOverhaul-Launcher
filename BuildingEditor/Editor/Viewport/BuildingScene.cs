using System.Numerics;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>One material ready for the GPU: a decoded diffuse texture and a colour fallback.</summary>
public sealed record SceneMaterial(string Name, RgbaImage? Diffuse, Vector4 Color, string? Problem);

/// <summary>One mesh laid out for the GL upload: interleaved vertices, triangles and wire edges.</summary>
public sealed class SceneMeshData
{
    public SceneMeshData(SceneMesh mesh, float[] interleaved, ushort[] indices, ushort[] edgeIndices, int materialIndex)
    {
        Mesh = mesh;
        Interleaved = interleaved;
        Indices = indices;
        EdgeIndices = edgeIndices;
        MaterialIndex = materialIndex;
    }

    public SceneMesh Mesh { get; }
    public float[] Interleaved { get; }
    public ushort[] Indices { get; }
    public ushort[] EdgeIndices { get; }
    public int MaterialIndex { get; }
}

/// <summary>
/// The CPU-side scene the viewport uploads: decoded materials and interleaved meshes, plus the grid
/// and picking. No Avalonia and no GL types here.
/// </summary>
public sealed class BuildingScene
{
    const float FallbackGrey = 0.75f;
    const int MaxTextureEdge = 2048;

    BuildingScene(LoadedBuilding? building, Bounds3 bounds, IReadOnlyList<SceneMeshData> meshes, IReadOnlyList<SceneMaterial> materials)
    {
        Building = building;
        Meshes = meshes;
        Materials = materials;
        Bounds = bounds;
    }

    /// <summary>The building this scene was loaded from; null for the underground scene.</summary>
    public LoadedBuilding? Building { get; }
    internal UndergroundModel? UndergroundSource { get; private init; }
    public IReadOnlyList<SceneMeshData> Meshes { get; }
    public IReadOnlyList<SceneMaterial> Materials { get; }
    public Bounds3 Bounds { get; }
    /// <summary>Frames the working ground when a building has no model yet.</summary>
    internal Bounds3 ViewBounds => Building != null && Meshes.Count == 0 && Bounds.IsEmpty
        ? new Bounds3(new(-20f, 0f, -20f), new(20f, 0f, 20f))
        : Bounds;

    /// <summary>
    /// Builds the scene from a loaded building. Textures decode on the calling thread; a texture
    /// wider or taller than <see cref="MaxTextureEdge"/> is downsampled by 2 until it fits, and a
    /// texture that fails to decode becomes a colour fallback with a problem, never an exception.
    /// </summary>
    public static BuildingScene Load(LoadedBuilding building)
    {
        ArgumentNullException.ThrowIfNull(building);
        var materials = LoadMaterials(building);
        var meshes = new List<SceneMeshData>(building.Model.Meshes.Count);
        foreach (var mesh in building.Model.Meshes)
            meshes.Add(BuildMesh(mesh));
        return new BuildingScene(building, building.Model.Bounds, meshes, materials);
    }

    /// <summary>
    /// Builds a scene from a raw model without a loaded MTL/texture set (the underground mesh):
    /// the meshes as-is and one grey fallback material per material name, so it renders standalone.
    /// </summary>
    public static BuildingScene LoadModel(SceneModel model, Bounds3 bounds, UndergroundModel? undergroundSource = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var meshes = new List<SceneMeshData>(model.Meshes.Count);
        foreach (var mesh in model.Meshes)
            meshes.Add(BuildMesh(mesh));
        int materialCount = Math.Max(meshes.Count > 0 ? 1 : 0, model.MaterialNames.Count);
        var materials = new List<SceneMaterial>(materialCount);
        for (int i = 0; i < materialCount; i++)
        {
            string name = i < model.MaterialNames.Count ? model.MaterialName(i) : "material";
            materials.Add(new SceneMaterial(name, null, Grey(), null));
        }
        return new BuildingScene(null, bounds, meshes, materials) { UndergroundSource = undergroundSource };
    }

    /// <summary>
    /// The same building and materials with a new model: rebuilt meshes and bounds, no texture
    /// re-decode. Used by Mesh mode transforms so a rotation or scale re-uses the loaded textures.
    /// </summary>
    public BuildingScene WithModel(SceneModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var meshes = new List<SceneMeshData>(model.Meshes.Count);
        foreach (var mesh in model.Meshes)
            meshes.Add(BuildMesh(mesh));
        return new BuildingScene(Building, model.Bounds, meshes, Materials) { UndergroundSource = UndergroundSource };
    }

    static List<SceneMaterial> LoadMaterials(LoadedBuilding building)
    {
        var materials = new List<SceneMaterial>();
        var byName = new Dictionary<string, TextureRef>(StringComparer.Ordinal);
        foreach (var texture in building.Textures)
            byName[texture.MaterialName] = texture;
        string mtl = building.MaterialPath ?? "(no mtl)";

        for (int i = 0; i < building.Model.MaterialNames.Count; i++)
        {
            if (building.Materials.Count == 0)
            {
                materials.Add(new SceneMaterial(building.Model.MaterialName(i), null, Grey(), $"no material {i} in {mtl}"));
                continue;
            }
            // NMF range indices address the NMF name table, never MTL order.
            // Native SelectSubMaterial uses an exact name match, or the first
            // MTL submaterial when no match exists (including single-MTL assets).
            string requestedName = building.Model.MaterialName(i);
            var definition = building.Materials.FirstOrDefault(material =>
                string.Equals(material.Name, requestedName, StringComparison.Ordinal)) ?? building.Materials[0];
            Vector4 colour = definition.DiffuseColor ?? Grey();
            RgbaImage? diffuse = null;
            string? problem = null;
            if (byName.TryGetValue(definition.Name, out var texture))
            {
                if (texture.ResolvedPath != null)
                {
                    try
                    {
                        diffuse = DdsImage.Decode(File.ReadAllBytes(texture.ResolvedPath), texture.ResolvedPath);
                        while (diffuse.Width > MaxTextureEdge || diffuse.Height > MaxTextureEdge)
                            diffuse = DdsImage.Downsample(diffuse, 2);
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                    {
                        problem = ex.Message;
                    }
                }
                else problem = texture.Problem;
            }
            materials.Add(new SceneMaterial(definition.Name, diffuse, colour, problem));
        }
        return materials;
    }

    static Vector4 Grey() => new(FallbackGrey, FallbackGrey, FallbackGrey, 1f);

    static SceneMeshData BuildMesh(SceneMesh mesh)
    {
        int vertices = mesh.Positions.Length;
        var interleaved = new float[vertices * 8];
        for (int i = 0; i < vertices; i++)
        {
            var position = mesh.Positions[i];
            var normal = mesh.Normals[i];
            Vector2 uv = mesh.Uvs != null ? mesh.Uvs[i] : Vector2.Zero;
            int at = i * 8;
            interleaved[at] = position.X;
            interleaved[at + 1] = position.Y;
            interleaved[at + 2] = position.Z;
            interleaved[at + 3] = normal.X;
            interleaved[at + 4] = normal.Y;
            interleaved[at + 5] = normal.Z;
            interleaved[at + 6] = uv.X;
            interleaved[at + 7] = uv.Y;
        }
        int materialIndex = mesh.Ranges.Length > 0 ? mesh.Ranges[0].MaterialIndex : 0;
        return new SceneMeshData(mesh, interleaved, (ushort[])mesh.Indices.Clone(), BuildEdges(mesh), materialIndex);
    }

    /// <summary>Every unique undirected edge once, as line-list pairs. Edges are unique by position.</summary>
    internal static ushort[] BuildEdges(SceneMesh mesh)
    {
        var positions = mesh.Positions;
        var indices = mesh.Indices;
        var seen = new HashSet<(Vector3, Vector3)>();
        var result = new List<ushort>();

        void Add(ushort x, ushort y)
        {
            var px = positions[x];
            var py = positions[y];
            if (!Less(px, py)) (px, py) = (py, px);
            if (!seen.Add((px, py))) return;
            result.Add(x);
            result.Add(y);
        }

        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            Add(indices[i], indices[i + 1]);
            Add(indices[i + 1], indices[i + 2]);
            Add(indices[i + 2], indices[i]);
        }
        return result.ToArray();
    }

    static bool Less(Vector3 a, Vector3 b)
    {
        if (a.X != b.X) return a.X < b.X;
        if (a.Y != b.Y) return a.Y < b.Y;
        return a.Z < b.Z;
    }

    /// <summary>The nearest triangle hit over all meshes; false when nothing is hit.</summary>
    public bool Pick(in Ray ray, float cutHeight, out SceneMeshData mesh, out int triangle, out float distance)
    {
        mesh = null!;
        triangle = -1;
        distance = float.PositiveInfinity;
        foreach (var candidate in Meshes)
        {
            if (!global::WorldOverhaul.BuildingEditor.Viewport.Pick.Mesh(ray, candidate.Mesh, cutHeight, out float t, out int tri) || t >= distance) continue;
            distance = t;
            triangle = tri;
            mesh = candidate;
        }
        return triangle >= 0;
    }

    /// <summary>
    /// XZ grid lines at y = 0: 1 m cells over the bounds expanded by 10 m and rounded out to 10 m,
    /// minor lines first, then the 10 m major lines, as consecutive xyz pairs.
    /// <paramref name="minorCount"/> is the number of minor line vertices (floats / 3), the point
    /// where the viewport switches to the major colour.
    /// </summary>
    public static float[] GridLines(Bounds3 bounds, out int minorCount)
    {
        if (bounds.IsEmpty || !float.IsFinite(bounds.Min.X) || !float.IsFinite(bounds.Min.Z)
            || !float.IsFinite(bounds.Max.X) || !float.IsFinite(bounds.Max.Z))
        {
            minorCount = 0;
            return [];
        }
        float xMin = MathF.Floor((bounds.Min.X - 10f) / 10f) * 10f;
        float xMax = MathF.Ceiling((bounds.Max.X + 10f) / 10f) * 10f;
        float zMin = MathF.Floor((bounds.Min.Z - 10f) / 10f) * 10f;
        float zMax = MathF.Ceiling((bounds.Max.Z + 10f) / 10f) * 10f;

        var minor = new List<float>();
        var major = new List<float>();

        // Lines parallel to Z (constant x), then lines parallel to X (constant z).
        for (float x = xMin; x <= xMax + 0.5f; x += 1f)
            (IsMajor(x) ? major : minor).AddRange([x, 0f, zMin, x, 0f, zMax]);
        for (float z = zMin; z <= zMax + 0.5f; z += 1f)
            (IsMajor(z) ? major : minor).AddRange([xMin, 0f, z, xMax, 0f, z]);

        minorCount = minor.Count / 3;
        var all = new List<float>(minor.Count + major.Count);
        all.AddRange(minor);
        all.AddRange(major);
        return all.ToArray();

        static bool IsMajor(float value) => MathF.Abs(value % 10f) < 1e-4f;
    }
}
