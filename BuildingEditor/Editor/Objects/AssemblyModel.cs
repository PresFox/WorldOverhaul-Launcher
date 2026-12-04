using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Objects;

/// <summary>An assembly is either a dead square or a dead strip.</summary>
public enum AssemblyKind { Square, Strip }

/// <summary>One assembly palette entry: its key, label, shape, icon, colour and strip width.</summary>
public sealed record AssemblyType(string Key, string Label, AssemblyKind Kind, string Icon, Vector4 Color, float Width, bool Water);

/// <summary>A vehicle bay the Assembly tab can place (markers.js owns the placement).</summary>
public sealed record BayMarker(string Token, string Label, string Icon);

/// <summary>One dead square or strip read from a document. A/B are (x, z).</summary>
public sealed record Assembly(string Id, string Type, AssemblyKind Kind, float Height, Vector2 A, Vector2 B,
    int DirectiveLine, int? HeightLine, int LineA, int LineB, int? SecondDirectiveLine, float Width, Vector4 Color);

/// <summary>
/// The pure half of app.js's assembly layer: reading the dead squares and strips, their world
/// quads and handles, and writing them back line by line.
/// </summary>
public static class AssemblyModel
{
    public static readonly IReadOnlyList<AssemblyType> Types = new[]
    {
        new AssemblyType("ROAD_DEAD_SQUARE", "Road square", AssemblyKind.Square, "assembly_asphalt_square.png", new Vector4(.18f, .20f, .21f, .82f), 0f, false),
        new AssemblyType("AIRPORT_DEAD_SQUARE", "Airport square", AssemblyKind.Square, "assembly_airplane_square.png", new Vector4(.38f, .45f, .50f, .82f), 0f, false),
        new AssemblyType("PEDESTRIAN_DEAD_SQUARE", "Pedestrian square", AssemblyKind.Square, "assembly_pedestrian_square.png", new Vector4(.58f, .56f, .48f, .82f), 0f, false),
        new AssemblyType("WATER_DEAD_SQUARE", "Water square", AssemblyKind.Square, "assembly_airplane_square.png", new Vector4(.16f, .38f, .52f, .75f), 0f, true),
        new AssemblyType("ROAD_DEAD", "Road strip", AssemblyKind.Strip, "assembly_single_road.png", new Vector4(.16f, .18f, .19f, .9f), 8f, false),
        new AssemblyType("AIRPORT_DEAD", "Airport strip", AssemblyKind.Strip, "assembly_airplane_road.png", new Vector4(.42f, .47f, .49f, .88f), 8f, false),
        new AssemblyType("PEDESTRIAN_DEAD", "Pedestrian strip", AssemblyKind.Strip, "assembly_infrastructure_pedestrian.png", new Vector4(.62f, .59f, .49f, .9f), 3f, false),
        new AssemblyType("WATER_DEAD", "Water strip", AssemblyKind.Strip, "assembly_lines_vehicles.png", new Vector4(.13f, .38f, .53f, .8f), 5f, false),
        new AssemblyType("MUDROAD_DEAD", "Mud-road strip", AssemblyKind.Strip, "assembly_mudroad.png", new Vector4(.35f, .27f, .16f, .9f), 5f, false),
    };

    public static readonly IReadOnlyList<BayMarker> BayMarkers = new[]
    {
        new BayMarker("$VEHICLE_STATION", "Vehicle station", "assembly_veh_station.png"),
        new BayMarker("$VEHICLE_PARKING", "Vehicle parking", "assembly_veh_parking.png"),
        new BayMarker("$VEHICLE_PARKING_PERSONAL", "Car parking", "assembly_veh_parking_personal.png"),
    };

    public static AssemblyType? TypeOf(string key) => Types.FirstOrDefault(t => t.Key == key);

    static readonly Regex SquareRegex = new(@"^\$CONNECTIONS_(ROAD|AIRPORT|PEDESTRIAN|WATER)_DEAD_SQUARE$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex StripRegex = new(@"^\$CONNECTION_(ROAD|AIRPORT|PEDESTRIAN|WATER|MUDROAD)_DEAD$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly FieldSpec CoordField = new("v", "float", null, 4, false, null, null, null, null, null);

    static int NextContent(IReadOnlyList<string> lines, int start)
    {
        int i = start;
        while (i < lines.Count && lines[i].Trim().Length == 0) i++;
        return i;
    }

    static string? At(IReadOnlyList<string> lines, int index) => index >= 0 && index < lines.Count ? lines[index] : null;

    static Vector3? Coord3(string? line)
    {
        if (line == null) return null;
        var parts = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3) return null;
        var v = new float[3];
        for (int i = 0; i < 3; i++)
            if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || !float.IsFinite(v[i])) return null;
        return new Vector3(v[0], v[1], v[2]);
    }

    static Vector2? Coord2(string? line)
    {
        if (line == null) return null;
        var parts = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return null;
        var v = new float[2];
        for (int i = 0; i < 2; i++)
            if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || !float.IsFinite(v[i])) return null;
        return new Vector2(v[0], v[1]);
    }

    public static IReadOnlyList<Assembly> Parse(IReadOnlyList<string> lines)
    {
        var result = new List<Assembly>();
        var used = new HashSet<int>();
        for (int i = 0; i < lines.Count; i++)
        {
            if (used.Contains(i)) continue;
            var square = SquareRegex.Match(lines[i].Trim());
            if (square.Success)
            {
                string type = $"{square.Groups[1].Value.ToUpperInvariant()}_DEAD_SQUARE";
                var definition = TypeOf(type)!;
                int cursor = NextContent(lines, i + 1);
                float height = 0f; int? heightLine = null;
                if (definition.Water && Coord3(At(lines, cursor)) == null
                    && float.TryParse(At(lines, cursor)?.Trim() ?? "", NumberStyles.Float, CultureInfo.InvariantCulture, out float h) && float.IsFinite(h))
                {
                    height = h; heightLine = cursor; cursor = NextContent(lines, cursor + 1);
                }
                var a = Coord2(At(lines, cursor)); int lineA = cursor; cursor = NextContent(lines, cursor + 1);
                var b = Coord2(At(lines, cursor)); int lineB = cursor;
                if (a != null && b != null)
                    result.Add(new Assembly($"assembly-{result.Count}", type, AssemblyKind.Square, height, a.Value, b.Value, i, heightLine, lineA, lineB, null, definition.Width, definition.Color));
                continue;
            }
            var strip = StripRegex.Match(lines[i].Trim());
            if (!strip.Success) continue;
            string stripType = $"{strip.Groups[1].Value.ToUpperInvariant()}_DEAD";
            int lineA0 = NextContent(lines, i + 1);
            var a0 = Coord3(At(lines, lineA0)); if (a0 == null) continue;
            int second = NextContent(lines, lineA0 + 1);
            if (At(lines, second)?.Trim() != $"$CONNECTION_{stripType}") continue;
            int lineB0 = NextContent(lines, second + 1);
            var b0 = Coord3(At(lines, lineB0)); if (b0 == null) continue;
            used.Add(second); used.Add(lineB0);
            var definition2 = TypeOf(stripType)!;
            result.Add(new Assembly($"assembly-{result.Count}", stripType, AssemblyKind.Strip, (a0.Value.Y + b0.Value.Y) / 2f,
                new Vector2(a0.Value.X, a0.Value.Z), new Vector2(b0.Value.X, b0.Value.Z),
                i, null, lineA0, lineB0, second, definition2.Width, definition2.Color));
        }
        return result;
    }

    public static Vector3[] WorldQuad(Assembly assembly)
    {
        float lift = assembly.Height + 0.018f;
        if (assembly.Kind == AssemblyKind.Square)
        {
            float minX = MathF.Min(assembly.A.X, assembly.B.X), maxX = MathF.Max(assembly.A.X, assembly.B.X);
            float minZ = MathF.Min(assembly.A.Y, assembly.B.Y), maxZ = MathF.Max(assembly.A.Y, assembly.B.Y);
            return new[]
            {
                new Vector3(minX, lift, minZ), new Vector3(maxX, lift, minZ),
                new Vector3(maxX, lift, maxZ), new Vector3(minX, lift, maxZ),
            };
        }
        float dx = assembly.B.X - assembly.A.X, dy = assembly.B.Y - assembly.A.Y;
        float length = MathF.Sqrt(dx * dx + dy * dy); if (length == 0f) length = 1f;
        float rx = -dy / length * assembly.Width / 2f, ry = dx / length * assembly.Width / 2f;
        return new[]
        {
            new Vector3(assembly.A.X - rx, lift, assembly.A.Y - ry), new Vector3(assembly.A.X + rx, lift, assembly.A.Y + ry),
            new Vector3(assembly.B.X + rx, lift, assembly.B.Y + ry), new Vector3(assembly.B.X - rx, lift, assembly.B.Y - ry),
        };
    }

    public static Vector3[] Handles(Assembly assembly)
    {
        float h = assembly.Height + 0.06f;
        return new[] { new Vector3(assembly.A.X, h, assembly.A.Y), new Vector3(assembly.B.X, h, assembly.B.Y) };
    }

    static string F(float value) => DirectiveValues.FormatValue(CoordField, (double)value)!;
    static string Pair(Vector2 v) => $"{F(v.X)} {F(v.Y)}";
    static string Strip(Vector2 xy, float height) => $"{F(xy.X)} {F(height)} {F(xy.Y)}";

    public static BuildingDocument Write(BuildingDocument document, Assembly assembly, Vector2 a, Vector2 b, float height)
    {
        var edits = new List<(int Line, string Text)>();
        if (assembly.Kind == AssemblyKind.Square)
        {
            if (assembly.HeightLine is int hl
                && float.TryParse(document.Text.Lines[hl].Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float curH) && curH != height)
                edits.Add((hl, F(height)));
            if (Coord2(document.Text.Lines[assembly.LineA].Text) is { } curA && curA != a) edits.Add((assembly.LineA, Pair(a)));
            if (Coord2(document.Text.Lines[assembly.LineB].Text) is { } curB && curB != b) edits.Add((assembly.LineB, Pair(b)));
        }
        else
        {
            if (Coord3(document.Text.Lines[assembly.LineA].Text) is { } curA && (curA.X != a.X || curA.Y != height || curA.Z != a.Y))
                edits.Add((assembly.LineA, Strip(a, height)));
            if (Coord3(document.Text.Lines[assembly.LineB].Text) is { } curB && (curB.X != b.X || curB.Y != height || curB.Z != b.Y))
                edits.Add((assembly.LineB, Strip(b, height)));
        }
        return edits.Count == 0 ? document : document.RewriteLines(edits);
    }

    public static IReadOnlyList<string> Block(AssemblyType type, Vector2 a, Vector2 b, float height)
    {
        if (type.Kind == AssemblyKind.Square)
        {
            var block = new List<string> { $"$CONNECTIONS_{type.Key}" };
            if (type.Water) block.Add("0.0000");
            block.Add(Pair(a));
            block.Add(Pair(b));
            return block;
        }
        return new[] { $"$CONNECTION_{type.Key}", Strip(a, height), "", $"$CONNECTION_{type.Key}", Strip(b, height) };
    }

    public static BuildingDocument Place(BuildingDocument document, AssemblyType type, Vector2 a, Vector2 b, float height) =>
        ConnectionModel.InsertBlock(document, Block(type, a, b, height));

    public static BuildingDocument Remove(BuildingDocument document, Assembly assembly)
    {
        var drop = new HashSet<int> { assembly.DirectiveLine, assembly.LineA, assembly.LineB };
        if (assembly.HeightLine is int hl) drop.Add(hl);
        if (assembly.Kind == AssemblyKind.Strip && assembly.SecondDirectiveLine is int sd)
        {
            drop.Add(sd);
            int between = sd - 1;
            if (between > assembly.LineA && document.Text.Lines[between].Text.Trim().Length == 0) drop.Add(between);
        }
        var outLines = document.Text.Lines.Where((_, i) => !drop.Contains(i)).ToList();
        int at = assembly.DirectiveLine;
        if (at > 0 && at < outLines.Count && outLines[at].Text.Trim().Length == 0 && outLines[at - 1].Text.Trim().Length == 0)
            outLines.RemoveAt(at);
        if (at == outLines.Count && at > 0 && outLines[at - 1].Text.Trim().Length == 0)
            outLines.RemoveAt(at - 1);
        return BuildingDocument.Parse(document.Text.WithLines(outLines), document.Schema);
    }

    public static IReadOnlySet<int> BuiltInLines(IReadOnlyList<Connection> connections, IReadOnlyList<Assembly> assemblies)
    {
        var skip = new HashSet<int>();
        foreach (var connection in connections) if (connection.Icon != null) skip.Add(connection.DirectiveLine);
        foreach (var assembly in assemblies)
        {
            skip.Add(assembly.DirectiveLine);
            if (assembly.SecondDirectiveLine is int sd) skip.Add(sd);
        }
        return skip;
    }
}
