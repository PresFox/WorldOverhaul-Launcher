using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Objects;

/// <summary>One $CONNECTION_* directive with its two coordinate lines, read from a document.</summary>
public sealed record Connection(string Id, string Directive, string Type, Vector3 Front, Vector3 Back,
    int DirectiveLine, int FrontLine, int BackLine, string? Icon, bool Visible, string? PairId, bool Valid, string? Problem);

/// <summary>The rail direction a connection's pair spells out from the block order.</summary>
public enum RailDirection { Both, In, Out }

/// <summary>One edge of the placement bounds: its distance from the pointer, the clamped anchor and the outward normal.</summary>
public readonly record struct Boundary(float Distance, Vector3 Anchor, Vector3 Out);

/// <summary>
/// The pure half of app.js's connection layer: reading $CONNECTION_* blocks, rail pairing, spacing
/// and crossing validity, direction cycling, end-of-line mode, edge placement and coordinate
/// write-back. Every function is total; nothing here touches the viewport.
/// </summary>
public static partial class ConnectionModel
{
    public const float RoadWidth = 8f;
    public const float DefaultLength = 12f;
    public const float MinSpacing = 6f;
    public const float PedestrianSpacing = 3f;

    public static readonly IReadOnlyList<string> Palette = new[]
    {
        "RAIL_ALLOWPASS", "AIRROAD", "ROAD", "ROAD_OUTPUT", "PEDESTRIAN",
        "CONVEYOR_INPUT", "CONVEYOR_OUTPUT", "PIPE_INPUT", "PIPE_OUTPUT", "CONNECTION",
        "STEAM_INPUT", "STEAM_OUTPUT", "HEATING_SMALL", "HEATING_BIG",
        "ELETRIC_LOW_OUTPUT", "ELETRIC_HIGH_OUTPUT", "CABLEWAY", "FENCE",
        "BULK_INPUT", "BULK_OUTPUT", "WATERPIPE_INPUT", "WATERPIPE_OUTPUT",
        "SEWAGE_INPUT", "SEWAGE_OUTPUT",
    };

    public static readonly IReadOnlyDictionary<string, string> Icons = new Dictionary<string, string>
    {
        ["RAIL_ALLOWPASS"] = "railconnection.png", ["AIRROAD"] = "airconnection.png",
        ["ROAD"] = "road_input.png", ["ROAD_INPUT"] = "road_input.png", ["ROAD_OUTPUT"] = "road_output.png",
        ["ROAD_ALLOWPASS"] = "roadconnection.png", ["ROAD_DEAD"] = "roadconnection.png",
        ["PEDESTRIAN"] = "pedestrianconnection.png", ["PEDESTRIAN_DEAD"] = "pedestrianconnection.png",
        ["CONVEYOR_INPUT"] = "conveyor_input.png", ["CONVEYOR_OUTPUT"] = "conveyor_output.png",
        ["PIPE_INPUT"] = "pipe_input.png", ["PIPE_OUTPUT"] = "pipe_output.png",
        ["CONNECTION"] = "factoryconnection.png",
        ["STEAM_INPUT"] = "steam_input.png", ["STEAM_OUTPUT"] = "steam_output.png",
        ["HEATING_SMALL"] = "heating_small.png", ["HEATING_BIG"] = "heating_big.png",
        ["ELETRIC_LOW_OUTPUT"] = "electricity_low.png", ["ELETRIC_HIGH_OUTPUT"] = "electricity_high.png",
        ["CABLEWAY"] = "cablewayconnection.png", ["FENCE"] = "fence.png",
        ["BULK_INPUT"] = "bulk_input.png", ["BULK_OUTPUT"] = "bulk_output.png",
        ["WATERPIPE_INPUT"] = "water_input.png", ["WATERPIPE_OUTPUT"] = "water_output.png",
        ["SEWAGE_INPUT"] = "sewage_input.png", ["SEWAGE_OUTPUT"] = "sewage_output.png",
    };

    static readonly Regex ConnectionRegex = new(@"^\$CONNECTION_(\S+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    static readonly Regex CostRegex = new(@"^\s*\$COST_", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex EndRegex = new(@"^\s*\$?END\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex RailHeadRegex = new(@"^\s*\$CONNECTION_RAIL(?:_\S+)?\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex RailPlainRegex = new(@"^\s*\$CONNECTION_RAIL\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex FlagRegex = new(@"^\s*\$(?:VEHICLE_CANNOTSELECT_INSIDE|RAIL_SECONDARY_NOT_RENDER_ELETRIC)\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex CannotSelectRegex = new(@"^\s*\$VEHICLE_CANNOTSELECT_INSIDE\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex RailSecondaryRegex = new(@"^\s*\$RAIL_SECONDARY_NOT_RENDER_ELETRIC\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string? IconOf(string type) =>
        Icons.TryGetValue(type, out var icon) ? icon
        : type.StartsWith("RAIL") ? "railconnection.png"
        : type.StartsWith("ROAD") ? "roadconnection.png" : null;

    public static string DisplayName(string type) =>
        type.StartsWith("RAIL") ? "Rail connection" : type.Replace("_", " ");

    public static bool IsRail(string type) => type.StartsWith("RAIL");
    public static bool IsPedestrian(string type) => type.StartsWith("PEDESTRIAN");

    public static string RailFamily(string type) =>
        type.EndsWith("_INPUT") ? type[..^"_INPUT".Length]
        : type.EndsWith("_OUTPUT") ? type[..^"_OUTPUT".Length]
        : type;

    // A "$CONNECTION_X 1 2 3" line reads as a world Vector3 (file x, height, z).
    static Vector3? Coordinate(string? line)
    {
        if (line == null) return null;
        var parts = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3) return null;
        var values = new float[3];
        for (int i = 0; i < 3; i++)
            if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) || !float.IsFinite(values[i]))
                return null;
        return new Vector3(values[0], values[1], values[2]);
    }

    static readonly FieldSpec CoordField = new("v", "float", null, 4, false, null, null, null, null, null);
    static string FormatCoordinate(Vector3 v) =>
        string.Join(" ", DirectiveValues.FormatValue(CoordField, (double)v.X)!, DirectiveValues.FormatValue(CoordField, (double)v.Y)!, DirectiveValues.FormatValue(CoordField, (double)v.Z)!);

    static float Clamp(float value, float min, float max) => MathF.Max(min, MathF.Min(max, value));

    // ---- reading --------------------------------------------------------------------------

    static List<Connection> ParseRaw(IReadOnlyList<string> lines)
    {
        var result = new List<Connection>();
        for (int i = 0; i < lines.Count; i++)
        {
            var match = ConnectionRegex.Match(lines[i].Trim());
            if (!match.Success) continue;
            int first = i + 1; while (first < lines.Count && lines[first].Trim().Length == 0) first++;
            int second = first + 1; while (second < lines.Count && lines[second].Trim().Length == 0) second++;
            if (first >= lines.Count || second >= lines.Count) continue;
            var front = Coordinate(lines[first]); var back = Coordinate(lines[second]);
            if (front == null || back == null) continue;
            string type = match.Groups[1].Value.ToUpperInvariant();
            result.Add(new Connection($"connection-{result.Count}", $"$CONNECTION_{type}", type,
                front.Value, back.Value, i, first, second, IconOf(type), true, null, true, null));
            i = second;
        }
        return result;
    }

    public static IReadOnlyList<Connection> Parse(IReadOnlyList<string> lines)
    {
        var result = ParseRaw(lines);
        var pairIds = LinkRailPairs(result);
        for (int i = 0; i < result.Count; i++)
            if (pairIds.TryGetValue(result[i].Id, out var pairId)) result[i] = result[i] with { PairId = pairId };
        if (EndOfLineMode(lines))
        {
            var seen = new HashSet<string>();
            foreach (var rail in result.Where(c => IsRail(c.Type)).OrderBy(c => c.DirectiveLine))
            {
                if (rail.PairId == null || seen.Contains(rail.PairId)) continue;
                var partner = result.FirstOrDefault(c => c.Id != rail.Id && c.PairId == rail.PairId);
                if (partner == null) continue;
                seen.Add(rail.PairId);
                var secondary = rail.DirectiveLine <= partner.DirectiveLine ? partner : rail;
                result = result.Select(c => c.Id == secondary.Id ? c with { Visible = false } : c).ToList();
            }
        }
        return UpdateValidity(result);
    }

    static Dictionary<string, string> LinkRailPairs(IReadOnlyList<Connection> connections)
    {
        var pairIds = new Dictionary<string, string>();
        var rails = connections.Where(c => IsRail(c.Type)).ToList();
        int pairNumber = 0;
        foreach (var rail in rails)
        {
            if (pairIds.ContainsKey(rail.Id)) continue;
            var direction = new Vector2(rail.Front.X - rail.Back.X, rail.Front.Z - rail.Back.Z);
            int axis = MathF.Abs(direction.X) >= MathF.Abs(direction.Y) ? 0 : 1;
            int perpendicular = 1 - axis;
            Connection? partner = null;
            float partnerDistance = 0f;
            foreach (var candidate in rails)
            {
                if (candidate.Id == rail.Id || pairIds.ContainsKey(candidate.Id)) continue;
                if (RailFamily(candidate.Type) != RailFamily(rail.Type)) continue;
                if (MathF.Abs(candidate.Front.Y - rail.Front.Y) > 0.05f) continue;
                var other = new Vector2(candidate.Front.X - candidate.Back.X, candidate.Front.Z - candidate.Back.Z);
                int otherAxis = MathF.Abs(other.X) >= MathF.Abs(other.Y) ? 0 : 1;
                float directionAxis = axis == 0 ? direction.X : direction.Y;
                float otherAxisValue = axis == 0 ? other.X : other.Y;
                if (otherAxis != axis || directionAxis * otherAxisValue >= 0f) continue;
                float perp = perpendicular == 0 ? candidate.Front.X - rail.Front.X : candidate.Front.Z - rail.Front.Z;
                if (MathF.Abs(perp) >= 0.15f) continue;
                float distance = Vector2.Distance(new Vector2(candidate.Front.X, candidate.Front.Z), new Vector2(rail.Front.X, rail.Front.Z));
                if (partner == null || distance > partnerDistance) { partner = candidate; partnerDistance = distance; }
            }
            if (partner == null) continue;
            string id = $"rail-pair-{pairNumber++}";
            pairIds[rail.Id] = id;
            pairIds[partner.Id] = id;
        }
        return pairIds;
    }

    static Connection? PartnerOf(Connection connection, IReadOnlyList<Connection> all) =>
        connection.PairId == null ? null : all.FirstOrDefault(c => c.Id != connection.Id && c.PairId == connection.PairId);

    public static bool EndOfLineMode(IReadOnlyList<string> lines) =>
        lines.Any(l => CannotSelectRegex.IsMatch(l)) && lines.Any(l => RailSecondaryRegex.IsMatch(l));

    public static RailDirection DirectionMode(Connection connection, IReadOnlyList<Connection> all)
    {
        var partner = PartnerOf(connection, all);
        if (partner == null) return RailDirection.Both;
        var pair = new[] { connection, partner }.OrderBy(c => c.DirectiveLine).ToArray();
        if (pair[0].Type.EndsWith("_INPUT") && pair[1].Type.EndsWith("_OUTPUT")) return RailDirection.In;
        if (pair[0].Type.EndsWith("_OUTPUT") && pair[1].Type.EndsWith("_INPUT")) return RailDirection.Out;
        return RailDirection.Both;
    }

    public static BuildingDocument CycleDirection(BuildingDocument document, Connection connection)
    {
        if (EndOfLineMode(document.Text.Texts)) return document;
        var connections = Parse(document.Text.Texts);
        var current = connections.FirstOrDefault(c => c.Id == connection.Id);
        if (current == null) return document;
        var partner = PartnerOf(current, connections);
        if (partner == null) return document;
        var pair = new[] { current, partner }.OrderBy(c => c.DirectiveLine).ToArray();
        var next = DirectionMode(current, connections) switch
        {
            RailDirection.Both => RailDirection.In,
            RailDirection.In => RailDirection.Out,
            _ => RailDirection.Both,
        };
        var types = next switch
        {
            RailDirection.In => new[] { "RAIL_ALLOWPASS_INPUT", "RAIL_ALLOWPASS_OUTPUT" },
            RailDirection.Out => new[] { "RAIL_ALLOWPASS_OUTPUT", "RAIL_ALLOWPASS_INPUT" },
            _ => new[] { "RAIL_ALLOWPASS", "RAIL_ALLOWPASS" },
        };
        var edits = new List<(int Line, string Text)>
        {
            (pair[0].DirectiveLine, $"$CONNECTION_{types[0]}"),
            (pair[1].DirectiveLine, $"$CONNECTION_{types[1]}"),
        };
        return SortRailAllowpassBlocks(document.RewriteLines(edits));
    }

    public static BuildingDocument SortRailAllowpassBlocks(BuildingDocument document)
    {
        var slots = ParseRaw(document.Text.Texts)
            .Where(c => RailFamily(c.Type) == "RAIL_ALLOWPASS")
            .OrderBy(c => c.DirectiveLine).ToList();
        if (slots.Count == 0) return document;
        var blocks = slots.Select(c => (Plain: c.Type == "RAIL_ALLOWPASS",
                Directive: document.Text.Lines[c.DirectiveLine].Text,
                Front: document.Text.Lines[c.FrontLine].Text,
                Back: document.Text.Lines[c.BackLine].Text))
            .OrderByDescending(b => b.Plain ? 1 : 0).ToList();
        var edits = new List<(int Line, string Text)>();
        for (int i = 0; i < slots.Count; i++)
        {
            edits.Add((slots[i].DirectiveLine, blocks[i].Directive));
            edits.Add((slots[i].FrontLine, blocks[i].Front));
            edits.Add((slots[i].BackLine, blocks[i].Back));
        }
        return document.RewriteLines(edits);
    }

    public static BuildingDocument SetEndOfLine(BuildingDocument document, bool enabled)
    {
        var lines = document.Text.Lines.Where(l => !FlagRegex.IsMatch(l.Text)).ToList();
        for (int i = 0; i < lines.Count; i++)
            if (RailHeadRegex.IsMatch(lines[i].Text))
                lines[i] = lines[i] with { Text = enabled ? "$CONNECTION_RAIL" : "$CONNECTION_RAIL_ALLOWPASS" };
        if (enabled)
        {
            int firstRail = lines.FindIndex(l => RailPlainRegex.IsMatch(l.Text));
            if (firstRail >= 0)
            {
                string ending = document.Text.DominantEnding;
                lines.InsertRange(firstRail, new[] { new IniLine("$VEHICLE_CANNOTSELECT_INSIDE", ending), new IniLine("$RAIL_SECONDARY_NOT_RENDER_ELETRIC", ending) });
            }
        }
        return Rebuild(document, lines);
    }

    public static int ConstructionSectionIndex(IReadOnlyList<string> lines)
    {
        for (int i = 0; i < lines.Count; i++) if (CostRegex.IsMatch(lines[i])) return i;
        for (int i = 0; i < lines.Count; i++) if (EndRegex.IsMatch(lines[i])) return i;
        return lines.Count;
    }

    public static BuildingDocument NormalizeSection(BuildingDocument document)
    {
        var lines = document.Text.Lines;
        int boundary = ConstructionSectionIndex(document.Text.Texts);
        var misplaced = ParseRaw(document.Text.Texts).Where(c => c.DirectiveLine >= boundary).ToList();
        if (misplaced.Count == 0) return document;
        var blocks = misplaced.Select(c => new[]
        {
            lines[c.DirectiveLine].Text, lines[c.FrontLine].Text, lines[c.BackLine].Text,
        }).ToList();
        var remove = new HashSet<int>(misplaced.SelectMany(c => new[] { c.DirectiveLine, c.FrontLine, c.BackLine }));
        var kept = lines.Where((_, i) => !remove.Contains(i)).ToList();
        int index = ConstructionSectionIndex(kept.Select(l => l.Text).ToArray());
        string ending = document.Text.DominantEnding;
        var addition = new List<IniLine>();
        for (int i = 0; i < blocks.Count; i++)
        {
            if (i > 0) addition.Add(new IniLine("", ending));
            addition.AddRange(blocks[i].Select(t => new IniLine(t, ending)));
        }
        if (index > 0 && kept[index - 1].Text.Trim().Length > 0) addition.Insert(0, new IniLine("", ending));
        if (index < kept.Count && kept[index].Text.Trim().Length > 0) addition.Add(new IniLine("", ending));
        kept.InsertRange(index, addition);
        return Rebuild(document, kept);
    }

    public static BuildingDocument InsertBlock(BuildingDocument document, IReadOnlyList<string> block)
    {
        var doc = NormalizeSection(document);
        var lines = doc.Text.Lines;
        int index = ConstructionSectionIndex(doc.Text.Texts);
        string ending = doc.Text.DominantEnding;
        var addition = new List<IniLine>(block.Select(t => new IniLine(t, ending)));
        if (index > 0 && lines[index - 1].Text.Trim().Length > 0) addition.Insert(0, new IniLine("", ending));
        if (index < lines.Count && lines[index].Text.Trim().Length > 0) addition.Add(new IniLine("", ending));
        var result = lines.ToList();
        result.InsertRange(index, addition);
        return Rebuild(doc, result);
    }

    /// <summary>Re-parses a rebuilt line list, fixing a formerly-last line that now has a follower.</summary>
    static BuildingDocument Rebuild(BuildingDocument document, IReadOnlyList<IniLine> lines)
    {
        var fixedLines = lines.ToArray();
        string ending = document.Text.DominantEnding;
        for (int i = 0; i < fixedLines.Length - 1; i++)
            if (fixedLines[i].Ending.Length == 0) fixedLines[i] = fixedLines[i] with { Ending = ending };
        return BuildingDocument.Parse(document.Text.WithLines(fixedLines), document.Schema);
    }
}
