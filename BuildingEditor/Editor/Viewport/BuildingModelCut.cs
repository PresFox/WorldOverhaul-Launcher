using System.Numerics;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>Produces the cutaway shown by the editor while preserving native building materials.
/// Cuts are applied to the staged model only, in the building's own coordinates.</summary>
internal static class BuildingModelCut
{
    public static SceneModel Below(SceneModel model, float height)
    {
        var meshes = new List<SceneMesh>();
        foreach (var mesh in model.Meshes)
        {
            if (mesh.Bounds.Min.Y > height) continue;
            if (mesh.Bounds.Max.Y <= height) meshes.Add(mesh);
            else ClipMesh(mesh, height, meshes);
        }
        var bounds = Bounds3.Empty;
        foreach (var mesh in meshes) bounds = bounds.Union(mesh.Bounds);
        return model with { Meshes = meshes, Bounds = bounds };
    }

    // An original vertex has A == B. An intersection is identified by its source edge so
    // adjacent faces reuse exactly the same position, normal and UV along the cut.
    readonly record struct Edge(ushort A, ushort B);

    static void ClipMesh(SceneMesh source, float height, List<SceneMesh> output)
    {
        var remap = new Dictionary<Edge, ushort>();
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var indices = new List<ushort>();
        var ranges = new List<SceneRange>();
        Span<Edge> polygon = stackalloc Edge[4];
        Span<ushort> face = stackalloc ushort[4];

        var materials = source.Ranges.Length > 0 ? source.Ranges : [new SceneRange(0, source.Indices.Length, 0)];
        foreach (var range in materials)
        {
            for (int i = range.FirstIndex; i + 2 < range.FirstIndex + range.IndexCount; i += 3)
            {
                var triangle = source.Indices.AsSpan(i, 3);
                int count = 0;
                ushort from = triangle[2];
                foreach (ushort to in triangle)
                {
                    float a = source.Positions[from].Y;
                    float b = source.Positions[to].Y;
                    if ((a < height && b > height) || (b < height && a > height))
                        polygon[count++] = from < to ? new(from, to) : new(to, from);
                    if (b <= height) polygon[count++] = new(to, to);
                    from = to;
                }
                if (count < 3) continue;
                // Clipping can introduce new vertices into a full 16-bit NMF draw group.
                if (positions.Count + count > ushort.MaxValue) Flush();
                for (int j = 0; j < count; j++) face[j] = Vertex(polygon[j]);
                int first = indices.Count;
                for (int j = 1; j + 1 < count; j++)
                {
                    indices.Add(face[0]);
                    indices.Add(face[j]);
                    indices.Add(face[j + 1]);
                }
                if (ranges.Count > 0 && ranges[^1].MaterialIndex == range.MaterialIndex)
                    ranges[^1] = ranges[^1] with { IndexCount = indices.Count - ranges[^1].FirstIndex };
                else ranges.Add(new(first, indices.Count - first, range.MaterialIndex));
            }
        }
        Flush();

        ushort Vertex(Edge edge)
        {
            if (remap.TryGetValue(edge, out ushort index)) return index;
            index = checked((ushort)positions.Count);
            remap.Add(edge, index);
            var (a, b) = edge;
            var position = source.Positions[a];
            var normal = source.Normals[a];
            var uv = source.Uvs?[a] ?? Vector2.Zero;
            if (a != b)
            {
                float fraction = (height - position.Y) / (source.Positions[b].Y - position.Y);
                position = Vector3.Lerp(position, source.Positions[b], fraction);
                position.Y = height;
                normal = Vector3.Lerp(normal, source.Normals[b], fraction);
                if (source.Uvs != null) uv = Vector2.Lerp(uv, source.Uvs[b], fraction);
            }
            positions.Add(position);
            normals.Add(normal);
            if (source.Uvs != null) uvs.Add(uv);
            return index;
        }

        void Flush()
        {
            if (indices.Count == 0) return;
            var points = positions.ToArray();
            output.Add(new SceneMesh(source.Name, points, normals.ToArray(), null, null,
                source.Uvs == null ? null : uvs.ToArray(), indices.ToArray(), ranges.ToArray(), Bounds3.FromPoints(points)));
            remap.Clear();
            positions.Clear();
            normals.Clear();
            uvs.Clear();
            indices.Clear();
            ranges.Clear();
        }
    }
}
