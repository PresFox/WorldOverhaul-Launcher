using System.Globalization;
using System.Text;

namespace WorldOverhaul.BuildingEditor.Formats.Convert;

/// <summary>A 3D point in double precision. OBJ numbers are parsed as double and the writer casts
/// to float only at the byte write, exactly like Python's <c>float</c> / <c>struct.pack("&lt;3f")</c>.</summary>
public readonly record struct Vector3d(double X, double Y, double Z);

public readonly record struct VertexTangent(Vector3d Tangent, Vector3d Bitangent);

/// <summary>One OBJ object: its name, the material index into <see cref="ObjModel.Materials"/> and
/// vertex attribute arrays. OBJ starts with separate face corners; shared preparation reuses
/// identical complete vertices without welding UV or normal seams.</summary>
public sealed record ObjMesh(
    string Name,
    int MaterialIndex,
    IReadOnlyList<Vector3d> Positions,
    IReadOnlyList<Vector3d> Normals,
    IReadOnlyList<(double U, double V)> Uvs,
    IReadOnlyList<(int A, int B, int C)> Triangles)
{
    public IReadOnlyList<VertexTangent>? TangentFrames { get; init; }
}

/// <summary>A parsed OBJ: the material names in first-appearance order and the non-empty objects.</summary>
public sealed record ObjModel(IReadOnlyList<string> Materials, IReadOnlyList<ObjMesh> Meshes);

/// <summary>
/// Parses Wavefront OBJ into material-homogeneous meshes. Separate face corners retain authored
/// normal/UV seams; absent normals are flat face normals, never averaged across hard edges.
/// </summary>
public static class ObjReader
{
    const string UseMtl = "usemtl";

    public static ObjModel Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var text = Encoding.UTF8.GetString(File.ReadAllBytes(path));
        return Parse(text, path);
    }

    public static ObjModel Parse(string text, string sourceName)
    {
        ArgumentNullException.ThrowIfNull(text);
        string source = string.IsNullOrEmpty(sourceName) ? "the OBJ data" : sourceName;

        var positions = new List<Vector3d>();
        var uvs = new List<(double U, double V)>();
        var normals = new List<Vector3d>();
        var materials = new List<string>();
        var objects = new List<ObjObject>();
        ObjObject? current = null;
        int materialIndex = -1;
        string objectName = "Object";
        string groupName = "";

        int Material(string name)
        {
            int index = materials.IndexOf(name);
            if (index >= 0) return index;
            materials.Add(name);
            return materials.Count - 1;
        }

        ObjObject Ensure()
        {
            if (current == null)
            {
                if (materialIndex < 0) materialIndex = Material("default");
                string name = groupName.Length == 0 ? objectName :
                    objectName == "Object" || objectName == groupName ? groupName : $"{objectName}/{groupName}";
                current = new ObjObject { Name = name, Material = materialIndex };
                objects.Add(current);
            }
            return current;
        }

        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim().TrimStart('\uFEFF');
            int comment = line.IndexOf('#');
            if (comment >= 0) line = line[..comment].TrimEnd();
            if (line.Length == 0) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            string tag = parts[0];
            switch (tag)
            {
                case "v":
                    if (parts.Length < 4) throw new InvalidDataException($"{source}: the vertex line \"{line}\" has no three coordinates.");
                    positions.Add(new Vector3d(D(parts[1]), D(parts[2]), D(parts[3])));
                    break;
                case "vt":
                    if (parts.Length < 2) throw new InvalidDataException($"{source}: the texture-coordinate line \"{line}\" has no U.");
                    uvs.Add((D(parts[1]), parts.Length > 2 ? D(parts[2]) : 0.0));
                    break;
                case "vn":
                    if (parts.Length < 4) throw new InvalidDataException($"{source}: the normal line \"{line}\" has no three coordinates.");
                    normals.Add(new Vector3d(D(parts[1]), D(parts[2]), D(parts[3])));
                    break;
                case "o":
                    objectName = line.Length > 1 ? line[1..].Trim() : $"Object{objects.Count}";
                    groupName = "";
                    current = null;
                    break;
                case "g":
                    groupName = line.Length > 1 ? line[1..].Trim() : "";
                    current = null;
                    break;
                case UseMtl:
                {
                    string name = line.Length > UseMtl.Length ? line[UseMtl.Length..].Trim() : "";
                    materialIndex = Material(name.Length > 0 ? name : "default");
                    if (current != null && current.Material != materialIndex) current = null;
                    break;
                }
                case "f":
                {
                    if (parts.Length < 4)
                        throw new InvalidDataException($"{source}: face '{line}' has fewer than three corners.");
                    var obj = Ensure();
                    int baseIndex = obj.Positions.Count;
                    int corners = 0;
                    var missingNormals = new List<int>();
                    for (int p = 1; p < parts.Length; p++)
                    {
                        var bits = parts[p].Split('/');
                        if (bits.Length > 3)
                            throw new InvalidDataException($"{source}: invalid face corner '{parts[p]}'.");
                        int vi = Index(bits[0], positions.Count, "position", source);
                        bool hasUv = bits.Length > 1 && bits[1].Length > 0;
                        bool hasNormal = bits.Length > 2 && bits[2].Length > 0;
                        obj.Positions.Add(positions[vi]);
                        if (hasUv)
                        {
                            var uv = uvs[Index(bits[1], uvs.Count, "texture coordinate", source)];
                            obj.Uvs.Add((uv.U, 1.0 - uv.V));   // NMF stores V flipped.
                        }
                        else obj.Uvs.Add((0.0, 0.0));
                        if (!hasNormal) missingNormals.Add(obj.Normals.Count);
                        obj.Normals.Add(hasNormal ? normals[Index(bits[2], normals.Count, "normal", source)] : default);
                        corners++;
                    }
                    int last = baseIndex + corners - 1;
                    for (int k = 0; k < corners - 2; k++)      // Fan from the LAST corner.
                        obj.Triangles.Add((baseIndex + k, baseIndex + k + 1, last));
                    if (missingNormals.Count > 0)
                    {
                        // Newell's polygon normal also handles collinear first corners. Each face
                        // owns its missing normals even when neighbouring faces share positions.
                        double nx = 0, ny = 0, nz = 0;
                        for (int k = 0; k < corners; k++)
                        {
                            var a = obj.Positions[baseIndex + k];
                            var b = obj.Positions[baseIndex + (k + 1) % corners];
                            nx += (a.Y - b.Y) * (a.Z + b.Z);
                            ny += (a.Z - b.Z) * (a.X + b.X);
                            nz += (a.X - b.X) * (a.Y + b.Y);
                        }
                        double length = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                        var normal = length > 0 ? new Vector3d(nx / length, ny / length, nz / length) : new Vector3d(0, 1, 0);
                        foreach (int index in missingNormals) obj.Normals[index] = normal;
                    }
                    break;
                }
            }
        }

        var meshes = objects.Where(o => !o.Empty)
            .Select(o => new ObjMesh(o.Name, o.Material, o.Positions, o.Normals, o.Uvs, o.Triangles))
            .ToList();
        if (meshes.Count == 0) throw new InvalidDataException($"{source} contains no faces");
        return new ObjModel(materials, meshes);
    }

    static double D(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    static int Index(string token, int count, string kind, string source)
    {
        if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value == 0)
            throw new InvalidDataException($"{source}: invalid OBJ {kind} index '{token}'.");
        long index = value > 0 ? (long)value - 1 : (long)count + value;
        if (index < 0 || index >= count)
            throw new InvalidDataException($"{source}: OBJ {kind} index '{token}' is out of range ({count} defined).");
        return (int)index;
    }

    sealed class ObjObject
    {
        public string Name = "";
        public int Material;
        public readonly List<Vector3d> Positions = new();
        public readonly List<Vector3d> Normals = new();
        public readonly List<(double U, double V)> Uvs = new();
        public readonly List<(int A, int B, int C)> Triangles = new();
        public bool Empty => Triangles.Count == 0;
    }
}

/// <summary>Python-style <c>repr()</c> for the object names echoed into converter messages.</summary>
internal static class ConvertText
{
    public static string PyRepr(string value)
    {
        var sb = new StringBuilder();
        sb.Append('\'');
        foreach (char c in value)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '\'': sb.Append("\\'"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20 || c == 0x7F) sb.Append("\\x").Append(((int)c).ToString("x2", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('\'');
        return sb.ToString();
    }
}
