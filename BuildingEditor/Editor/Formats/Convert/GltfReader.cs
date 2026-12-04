using System.Numerics;
using SharpGLTF.Schema2;

namespace WorldOverhaul.BuildingEditor.Formats.Convert;

/// <summary>
/// Reads a glTF 2.0 scene (a <c>.gltf</c> or binary <c>.glb</c>) through SharpGLTF into the same
/// <see cref="ObjModel"/> corner arrays the NMF writer consumes. Each node's world transform is baked
/// into its vertices (inverse-transpose for normals); one mesh is produced per node primitive, so a
/// multi-primitive node becomes <c>name</c>, <c>name_2</c>, ... with a warning; glTF UVs are used as
/// stored (no <c>1 - v</c> flip — they already have the top-left origin the NMF stores); authored
/// tangent frames retain their handedness through the node transform. Triangle strips and fans are expanded to lists; points
/// and lines are skipped. Base-colour textures are decoded through <paramref name="decodeBytes"/> (an
/// embedded image) or <paramref name="decodeImage"/> (an external image resolved beside the glTF).
/// </summary>
public static class GltfReader
{
    public static ObjModel Read(
        string path,
        out IReadOnlyList<string> warnings,
        out IReadOnlyList<(string MaterialName, RgbaImage? Image, Vector4 BaseColor)> materials,
        Func<byte[], RgbaImage?>? decodeBytes = null,
        Func<string, RgbaImage?>? decodeImage = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!File.Exists(path)) throw new FileNotFoundException($"The glTF does not exist: {path}", path);

        return Read(ModelRoot.Load(path), path, out warnings, out materials, out _, out _, decodeBytes, decodeImage);
    }

    public static ObjModel Read(ModelRoot model, string path,
        out IReadOnlyList<string> warnings,
        out IReadOnlyList<(string MaterialName, RgbaImage? Image, Vector4 BaseColor)> materials,
        out IReadOnlyDictionary<ObjMesh, (Node Node, MeshPrimitive Primitive)> bindings,
        out IReadOnlyList<Material?> orderedMaterials,
        Func<byte[], RgbaImage?>? decodeBytes = null,
        Func<string, RgbaImage?>? decodeImage = null,
        bool readMaterialImages = true)
    {
        ArgumentNullException.ThrowIfNull(model);
        var sourceBindings = new Dictionary<ObjMesh, (Node, MeshPrimitive)>();
        var sourceMaterials = new List<Material?>();
        var scene = model.DefaultScene;
        if (scene == null) throw new InvalidDataException($"{path} contains no scene");

        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var warningList = new List<string>();
        var materialNames = new List<string>();
        var materialInfo = new List<(string MaterialName, RgbaImage? Image, Vector4 BaseColor)>();
        var namedIndex = new Dictionary<Material, int>();
        int defaultIndex = -1;
        var meshes = new List<ObjMesh>();
        var usedNames = new Dictionary<string, int>(StringComparer.Ordinal);

        // One material record per distinct glTF material, in first-appearance order; a primitive
        // without a material shares a single default (white, no texture) material.
        int ResolveMaterial(Material? material)
        {
            if (material == null)
            {
                if (defaultIndex < 0) defaultIndex = AddMaterial(null);
                return defaultIndex;
            }
            if (namedIndex.TryGetValue(material, out int existing)) return existing;
            int at = AddMaterial(material);
            namedIndex[material] = at;
            return at;
        }

        int AddMaterial(Material? material)
        {
            sourceMaterials.Add(material);
            int at = materialNames.Count;
            string name = !string.IsNullOrEmpty(material?.Name) ? material!.Name : $"Material{at + 1}";
            materialNames.Add(name);
            var channel = material?.FindChannel("BaseColor");
            Vector4 baseColor = channel.HasValue ? channel.Value.Color : Vector4.One;
            RgbaImage? image = null;
            if (readMaterialImages && channel.HasValue && channel.Value.Texture is { } texture && texture.PrimaryImage is { } definition)
                image = DecodeTexture(definition, folder, decodeBytes, decodeImage, name, warningList);
            materialInfo.Add((name, image, baseColor));
            return at;
        }

        var nodes = FlattenNodes(scene);
        for (int ni = 0; ni < nodes.Count; ni++)
        {
            var node = nodes[ni];
            var mesh = node.Mesh;
            if (mesh == null) continue;

            string baseName = !string.IsNullOrEmpty(node.Name) ? node.Name!
                : !string.IsNullOrEmpty(mesh.Name) ? mesh.Name!
                : $"Node{ni}";

            if (mesh.Primitives.Count > 1)
                warningList.Add($"node {ConvertText.PyRepr(baseName)} has {mesh.Primitives.Count} primitives; they become {baseName}, {baseName}_2, ...");

            var world = node.WorldMatrix;
            foreach (var prim in mesh.Primitives)
            {
                if (!IsTriangle(prim.DrawPrimitiveType))
                {
                    warningList.Add($"node {ConvertText.PyRepr(baseName)} primitive {prim.DrawPrimitiveType} is skipped (points and lines are not triangles)");
                    continue;
                }
                if (!prim.VertexAccessors.TryGetValue("POSITION", out var positionAccessor))
                {
                    warningList.Add($"node {ConvertText.PyRepr(baseName)} has no POSITION stream; skipped");
                    continue;
                }
                var triangles = prim.GetTriangleIndices().ToList();
                if (triangles.Count == 0)
                {
                    warningList.Add($"node {ConvertText.PyRepr(baseName)} has no triangles; skipped");
                    continue;
                }

                var positions = BakePositions(positionAccessor, world);
                var normals = BakeNormals(prim, world, positions.Length);
                var uvs = ReadUvs(prim, positions.Length);
                // A mirroring transform (negative determinant: a negative scale on one axis) turns
                // the baked triangles inside out; swapping two corners keeps the winding, and so
                // the writer's per-triangle planes, consistent with the baked vertex normals.
                if (world.GetDeterminant() < 0)
                    for (int t = 0; t < triangles.Count; t++)
                        triangles[t] = (triangles[t].A, triangles[t].C, triangles[t].B);
                int index = ResolveMaterial(prim.Material);
                var importedMesh = new ObjMesh(UniqueName(baseName, usedNames), index, positions, normals, uvs, triangles)
                { TangentFrames = BakeTangents(prim, world, normals) };
                meshes.Add(importedMesh);
                sourceBindings.Add(importedMesh, (node, prim));
            }
        }

        if (meshes.Count == 0) throw new InvalidDataException($"{path} contains no faces");
        warnings = warningList;
        materials = materialInfo;
        bindings = sourceBindings;
        orderedMaterials = sourceMaterials;
        return new ObjModel(materialNames, meshes);
    }

    static bool IsTriangle(PrimitiveType type) =>
        type is PrimitiveType.TRIANGLES or PrimitiveType.TRIANGLE_STRIP or PrimitiveType.TRIANGLE_FAN;

    /// <summary>Every node in depth-first order, matching the glTF <c>nodes</c> array order.</summary>
    static List<Node> FlattenNodes(Scene scene)
    {
        var list = new List<Node>();
        foreach (var child in scene.VisualChildren) Append(child, list);
        return list;
    }

    static void Append(Node node, List<Node> list)
    {
        list.Add(node);
        foreach (var child in node.VisualChildren) Append(child, list);
    }

    static string UniqueName(string baseName, Dictionary<string, int> used)
    {
        int count = used.TryGetValue(baseName, out int n) ? n + 1 : 1;
        used[baseName] = count;
        return count == 1 ? baseName : $"{baseName}_{count}";
    }

    static Vector3d[] BakePositions(Accessor accessor, Matrix4x4 world)
    {
        var array = accessor.AsVector3Array();
        var result = new Vector3d[array.Count];
        for (int i = 0; i < result.Length; i++)
        {
            var p = Vector3.Transform(array[i], world);
            result[i] = new Vector3d(p.X, p.Y, p.Z);
        }
        return result;
    }

    static Vector3d[] BakeNormals(MeshPrimitive prim, Matrix4x4 world, int count)
    {
        var result = new Vector3d[count];   // No NORMAL stream -> zero normals, as the OBJ path does.
        if (!prim.VertexAccessors.TryGetValue("NORMAL", out var accessor)) return result;
        Matrix4x4 normalMatrix = world;
        if (Matrix4x4.Invert(world, out var inverse)) normalMatrix = Matrix4x4.Transpose(inverse);
        var array = accessor.AsVector3Array();
        for (int i = 0; i < count && i < array.Count; i++)
        {
            var n = Vector3.TransformNormal(array[i], normalMatrix);
            // The inverse-transpose keeps directions right but not lengths (a scaled node); the
            // NMF stores unit normals, as the exporters write them.
            float length = n.Length();
            if (length > 0) n /= length;
            result[i] = new Vector3d(n.X, n.Y, n.Z);
        }
        return result;
    }

    static VertexTangent[]? BakeTangents(MeshPrimitive primitive, Matrix4x4 world, Vector3d[] normals)
    {
        if (!primitive.VertexAccessors.TryGetValue("TANGENT", out var accessor)) return null;
        if (!primitive.VertexAccessors.ContainsKey("NORMAL"))
            throw new InvalidDataException("A glTF TANGENT stream requires source normals.");
        var source = accessor.AsVector4Array();
        if (source.Count != normals.Length) throw new InvalidDataException("Tangent and position stream lengths differ.");
        float determinant = world.GetDeterminant();
        if (!float.IsFinite(determinant) || determinant == 0)
            throw new InvalidDataException("Cannot transform tangents through a nonfinite or singular node matrix.");
        float reflected = determinant < 0 ? -1 : 1;
        var result = new VertexTangent[source.Count];
        for (int i = 0; i < source.Count; i++)
        {
            var tangent = source[i];
            if (tangent.W is not (-1f or 1f)) throw new InvalidDataException("glTF tangent handedness must be -1 or 1.");
            var normal = new Vector3((float)normals[i].X, (float)normals[i].Y, (float)normals[i].Z);
            var t = Vector3.TransformNormal(new Vector3(tangent.X, tangent.Y, tangent.Z), world);
            t -= normal * Vector3.Dot(normal, t);
            float length = t.Length();
            if (!float.IsFinite(length) || length < 1e-12f || normal.LengthSquared() < 1e-12f)
                throw new InvalidDataException("glTF tangent frame contains a nonfinite or zero direction.");
            t /= length;
            var b = Vector3.Normalize(Vector3.Cross(normal, t)) * (tangent.W * reflected);
            result[i] = new VertexTangent(new Vector3d(t.X, t.Y, t.Z), new Vector3d(b.X, b.Y, b.Z));
        }
        return result;
    }

    static (double U, double V)[] ReadUvs(MeshPrimitive prim, int count)
    {
        var result = new (double U, double V)[count];
        if (prim.VertexAccessors.TryGetValue("TEXCOORD_0", out var accessor))
        {
            var array = accessor.AsVector2Array();
            for (int i = 0; i < count && i < array.Count; i++)
            {
                var uv = array[i];
                result[i] = (uv.X, uv.Y);
            }
        }
        return result;
    }

    static RgbaImage? DecodeTexture(
        Image image,
        string folder,
        Func<byte[], RgbaImage?>? decodeBytes,
        Func<string, RgbaImage?>? decodeImage,
        string materialName,
        List<string> warnings)
    {
        var memory = image.Content;
        string? sourcePath = string.IsNullOrEmpty(memory.SourcePath) ? null : memory.SourcePath;
        // SharpGLTF holds the image bytes whether they were embedded (GLB, data URI) or read from a
        // satellite file, so the bytes come first; the file path (an external image of a .gltf) is
        // the fallback for a caller that decodes files only.
        if (!memory.Content.IsEmpty && decodeBytes != null) return decodeBytes(memory.Content.ToArray());
        if (sourcePath != null)
        {
            // External image: resolve relative / absolute / by file name beside the glTF.
            string? found = ModelConverter.FindTexture(sourcePath, folder);
            if (found == null && memory.Content.IsEmpty) { warnings.Add($"missing texture {sourcePath}; using the base-colour factor"); return null; }
            if (found != null && decodeImage != null) return decodeImage(found);
            if (found != null && decodeBytes != null) return decodeBytes(File.ReadAllBytes(found));
            warnings.Add($"no decoder supplied for {sourcePath}; using the base-colour factor");
            return null;
        }
        if (!memory.Content.IsEmpty)
        {
            warnings.Add($"no decoder supplied for the embedded texture of {materialName}; using the base-colour factor");
            return null;
        }
        warnings.Add($"material {materialName} has an empty texture; using the base-colour factor");
        return null;
    }
}
