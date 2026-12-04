namespace WorldOverhaul.BuildingEditor.Formats.Convert;

public sealed record PreparedMeshSource(int SourceMeshIndex, IReadOnlyList<int> SourceVertexIndices);

public sealed record MeshPreparationResult(
    ObjModel Model,
    IReadOnlyList<PreparedMeshSource> Sources,
    IReadOnlyList<string> Warnings,
    int OriginalVertexCount,
    int PreparedVertexCount);

/// <summary>One geometry preparation path for static and animated import. Animated callers with
/// external vertex attributes must disable deduplication unless those attributes are identical.</summary>
public static class MeshPreparation
{
    public const int MaxVerticesPerMesh = 65534;

    public static MeshPreparationResult Prepare(ObjModel model, bool deduplicate = true,
        Func<int, int, IEnumerable<int>>? vertexBones = null, int maxBonesPerMesh = 72)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (vertexBones != null && maxBonesPerMesh < 1)
            throw new ArgumentOutOfRangeException(nameof(maxBonesPerMesh));
        // External attributes must not be discarded when two geometric vertices happen to match.
        if (vertexBones != null) deduplicate = false;
        var output = new List<ObjMesh>();
        var sources = new List<PreparedMeshSource>();
        var warnings = new List<string>();
        int originalCount = 0, preparedCount = 0;
        for (int meshIndex = 0; meshIndex < model.Meshes.Count; meshIndex++)
        {
            var mesh = model.Meshes[meshIndex];
            originalCount = checked(originalCount + mesh.Positions.Count);
            if ((mesh.Normals.Count != 0 && mesh.Normals.Count != mesh.Positions.Count) || mesh.Uvs.Count != mesh.Positions.Count)
                throw new InvalidDataException($"Mesh '{mesh.Name}' has inconsistent vertex attribute counts.");
            if (mesh.MaterialIndex < 0 || mesh.MaterialIndex >= model.Materials.Count)
                throw new InvalidDataException($"Mesh '{mesh.Name}' has an invalid material index.");
            if (mesh.TangentFrames != null && mesh.TangentFrames.Count != mesh.Positions.Count)
                throw new InvalidDataException($"Mesh '{mesh.Name}' has inconsistent tangent frame counts.");

            int[] originalVertices = Enumerable.Range(0, mesh.Positions.Count).ToArray();
            if (mesh.Normals.Count == 0 || mesh.Normals.Any(IsZero))
            {
                (mesh, originalVertices) = GenerateMissingNormals(mesh);
                warnings.Add($"Mesh '{mesh.Name}' had missing or zero normals; flat triangle normals were generated for those corners.");
            }
            if (mesh.TangentFrames == null)
            {
                mesh = mesh with { TangentFrames = CreateTangentFrames(mesh) };
                warnings.Add($"Mesh '{mesh.Name}' has generated UV tangent frames; an existing normal-map bake may use a different tangent basis.");
            }

            var canonical = new int[mesh.Positions.Count];
            var identities = new Dictionary<Vertex, int>();
            for (int i = 0; i < canonical.Length; i++)
            {
                var p = mesh.Positions[i];
                var n = mesh.Normals[i];
                var uv = mesh.Uvs[i];
                var frame = mesh.TangentFrames[i];
                if (!Finite(p) || !Finite(n) || !double.IsFinite(uv.U) || !double.IsFinite(uv.V) ||
                    !Finite(frame.Tangent) || !Finite(frame.Bitangent))
                    throw new InvalidDataException($"Mesh '{mesh.Name}' contains non-finite vertex attributes.");
                var vertex = new Vertex(p, n, uv, frame);
                if (deduplicate && identities.TryGetValue(vertex, out int existing)) canonical[i] = existing;
                else
                {
                    canonical[i] = i;
                    if (deduplicate) identities.Add(vertex, i);
                }
            }

            int firstOutput = output.Count;
            var indices = new Dictionary<int, int>();
            var mapping = new List<int>();
            var triangles = new List<(int A, int B, int C)>();
            var palette = new HashSet<int>();
            var boneCache = new Dictionary<int, int[]>();

            IEnumerable<int> Bones(int vertex)
            {
                if (vertexBones == null) return Array.Empty<int>();
                vertex = originalVertices[vertex];
                if (!boneCache.TryGetValue(vertex, out var bones))
                {
                    bones = vertexBones(meshIndex, vertex).Distinct().ToArray();
                    boneCache.Add(vertex, bones);
                }
                return bones;
            }

            void Flush()
            {
                if (triangles.Count == 0) return;
                output.Add(new ObjMesh(mesh.Name, mesh.MaterialIndex,
                    mapping.Select(i => mesh.Positions[i]).ToArray(),
                    mapping.Select(i => mesh.Normals[i]).ToArray(),
                    mapping.Select(i => mesh.Uvs[i]).ToArray(), triangles.ToArray())
                    { TangentFrames = mapping.Select(i => mesh.TangentFrames[i]).ToArray() });
                sources.Add(new PreparedMeshSource(meshIndex, mapping.Select(i => originalVertices[i]).ToArray()));
                preparedCount = checked(preparedCount + mapping.Count);
                indices.Clear();
                mapping.Clear();
                triangles.Clear();
                palette.Clear();
            }

            int Map(int source)
            {
                if (indices.TryGetValue(source, out int index)) return index;
                index = mapping.Count;
                indices.Add(source, index);
                mapping.Add(source);
                return index;
            }

            foreach (var triangle in mesh.Triangles)
            {
                if ((uint)triangle.A >= (uint)canonical.Length || (uint)triangle.B >= (uint)canonical.Length ||
                    (uint)triangle.C >= (uint)canonical.Length)
                    throw new InvalidDataException($"Mesh '{mesh.Name}' contains an out-of-range triangle index.");
                int a = canonical[triangle.A], b = canonical[triangle.B], c = canonical[triangle.C];
                int added = indices.ContainsKey(a) ? 0 : 1;
                if (b != a && !indices.ContainsKey(b)) added++;
                if (c != a && c != b && !indices.ContainsKey(c)) added++;
                HashSet<int>? triangleBones = null;
                if (vertexBones != null)
                {
                    triangleBones = new HashSet<int>(Bones(a));
                    triangleBones.UnionWith(Bones(b));
                    triangleBones.UnionWith(Bones(c));
                    if (triangleBones.Count > maxBonesPerMesh)
                        throw new InvalidDataException($"A triangle in mesh '{mesh.Name}' uses {triangleBones.Count} bones, exceeding the {maxBonesPerMesh}-bone palette limit.");
                }
                int newBones = triangleBones?.Count(bone => !palette.Contains(bone)) ?? 0;
                if (mapping.Count + added > MaxVerticesPerMesh || palette.Count + newBones > maxBonesPerMesh)
                    Flush();
                triangles.Add((Map(a), Map(b), Map(c)));
                if (triangleBones != null) palette.UnionWith(triangleBones);
            }
            Flush();
            int parts = output.Count - firstOutput;
            if (parts > 1)
            {
                // Keep the original name on every part: object-based configuration still addresses
                // the complete source object, and no name is lost to the NMF fixed-size name field.
                string limits = vertexBones == null ? $"{MaxVerticesPerMesh}-vertex limit" :
                    $"{MaxVerticesPerMesh}-vertex and {maxBonesPerMesh}-bone palette limits";
                warnings.Add($"Mesh '{mesh.Name}' was split into {parts} geometry nodes to fit the {limits}.");
            }
        }
        return new MeshPreparationResult(new ObjModel(model.Materials, output), sources, warnings, originalCount, preparedCount);
    }

    static bool Finite(Vector3d v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);
    static bool IsZero(Vector3d v) => v.X == 0 && v.Y == 0 && v.Z == 0;

    static (ObjMesh Mesh, int[] OriginalVertices) GenerateMissingNormals(ObjMesh mesh)
    {
        var positions = mesh.Positions.ToList();
        var normals = mesh.Normals.Count == 0 ? Enumerable.Repeat(default(Vector3d), positions.Count).ToList() : mesh.Normals.ToList();
        var uvs = mesh.Uvs.ToList();
        var original = Enumerable.Range(0, positions.Count).ToList();
        var triangles = new List<(int A, int B, int C)>(mesh.Triangles.Count);
        foreach (var triangle in mesh.Triangles)
        {
            if ((uint)triangle.A >= (uint)mesh.Positions.Count || (uint)triangle.B >= (uint)mesh.Positions.Count ||
                (uint)triangle.C >= (uint)mesh.Positions.Count)
                throw new InvalidDataException($"Mesh '{mesh.Name}' contains an out-of-range triangle index.");
            var a = mesh.Positions[triangle.A];
            var b = mesh.Positions[triangle.B];
            var c = mesh.Positions[triangle.C];
            double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z;
            double vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
            double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            double scale = Math.Max(Math.Abs(nx), Math.Max(Math.Abs(ny), Math.Abs(nz)));
            Vector3d normal;
            if (scale > 0)
            {
                nx /= scale;
                ny /= scale;
                nz /= scale;
                double length = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                normal = new Vector3d(nx / length, ny / length, nz / length);
            }
            else normal = new Vector3d(0, 1, 0); // Degenerate faces have no geometric normal.

            int Corner(int source)
            {
                if (!IsZero(normals[source])) return source;
                int index = positions.Count;
                positions.Add(mesh.Positions[source]);
                normals.Add(normal);
                uvs.Add(mesh.Uvs[source]);
                original.Add(source);
                return index;
            }
            // Only missing corners are separated: authored normals and shared skin identities
            // stay intact. Generated hard edges still map back to the original skin vertex.
            triangles.Add((Corner(triangle.A), Corner(triangle.B), Corner(triangle.C)));
        }
        return (new ObjMesh(mesh.Name, mesh.MaterialIndex, positions, normals, uvs, triangles)
        {
            TangentFrames = mesh.TangentFrames == null ? null : original.Select(i => mesh.TangentFrames[i]).ToArray()
        }, original.ToArray());
    }

    /// <summary>Generates a basis in the supplied UV convention, including mirrored UV handedness.</summary>
    public static IReadOnlyList<VertexTangent> CreateTangentFrames(ObjMesh mesh, bool legacyConvention = false)
    {
        Vector3d Unit(Vector3d value)
        {
            if (!legacyConvention) return Normalize(value);
            double length = Math.Sqrt(Dot(value, value));
            return length < 1e-12 ? default : new Vector3d(value.X / length, value.Y / length, value.Z / length);
        }
        var tangents = new Vector3d[mesh.Positions.Count];
        var bitangents = new Vector3d[mesh.Positions.Count];
        foreach (var triangle in mesh.Triangles)
        {
            if ((uint)triangle.A >= (uint)tangents.Length || (uint)triangle.B >= (uint)tangents.Length ||
                (uint)triangle.C >= (uint)tangents.Length)
                throw new InvalidDataException($"Mesh '{mesh.Name}' contains an out-of-range triangle index.");
            var edge1 = Subtract(mesh.Positions[triangle.B], mesh.Positions[triangle.A]);
            var edge2 = Subtract(mesh.Positions[triangle.C], mesh.Positions[triangle.A]);
            var uv0 = mesh.Uvs[triangle.A];
            var uv1 = mesh.Uvs[triangle.B];
            var uv2 = mesh.Uvs[triangle.C];
            double du1 = uv1.U - uv0.U, dv1 = uv1.V - uv0.V;
            double du2 = uv2.U - uv0.U, dv2 = uv2.V - uv0.V;
            double determinant = du1 * dv2 - du2 * dv1;
            if (Math.Abs(determinant) < (legacyConvention ? 1e-12 : 1e-20)) continue;
            var tangent = Scale(Subtract(Scale(edge1, dv2), Scale(edge2, dv1)), (legacyConvention ? -1 : 1) / determinant);
            var bitangent = Scale(Subtract(Scale(edge2, du1), Scale(edge1, du2)), 1 / determinant);
            foreach (int i in new[] { triangle.A, triangle.B, triangle.C })
            {
                tangents[i] = Add(tangents[i], tangent);
                bitangents[i] = Add(bitangents[i], bitangent);
            }
        }
        var frames = new VertexTangent[tangents.Length];
        for (int i = 0; i < frames.Length; i++)
        {
            var normal = Unit(mesh.Normals[i]);
            if (!legacyConvention && IsZero(normal)) normal = new Vector3d(0, 1, 0);
            var tangent = Unit(Subtract(tangents[i], Scale(normal, Dot(normal, tangents[i]))));
            if (IsZero(tangent))
            {
                if (legacyConvention)
                {
                    var axis = Math.Abs(normal.Z) < 0.9 ? new Vector3d(0, 0, 1) : new Vector3d(1, 0, 0);
                    tangent = Unit(Cross(normal, axis));
                }
                else
                {
                    var axis = Math.Abs(normal.X) < 0.9 ? new Vector3d(1, 0, 0) : new Vector3d(0, 1, 0);
                    tangent = Unit(Subtract(axis, Scale(normal, Dot(normal, axis))));
                }
            }
            var bitangent = Unit(legacyConvention ? Cross(tangent, normal) : Cross(normal, tangent));
            if (!legacyConvention && Dot(bitangent, bitangents[i]) < 0) bitangent = Scale(bitangent, -1);
            frames[i] = new VertexTangent(tangent, bitangent);
        }
        return frames;
    }

    static Vector3d Add(Vector3d a, Vector3d b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    static Vector3d Subtract(Vector3d a, Vector3d b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    static Vector3d Scale(Vector3d a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    static double Dot(Vector3d a, Vector3d b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    static Vector3d Cross(Vector3d a, Vector3d b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    static Vector3d Normalize(Vector3d v)
    {
        double scale = Math.Max(Math.Abs(v.X), Math.Max(Math.Abs(v.Y), Math.Abs(v.Z)));
        if (scale == 0) return default;
        var unit = Scale(v, 1 / scale);
        return Scale(unit, 1 / Math.Sqrt(Dot(unit, unit)));
    }
    readonly record struct Vertex(Vector3d Position, Vector3d Normal, (double U, double V) Uv, VertexTangent TangentFrame);
}
