using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal sealed partial class JunctionSignalsEditor
{
    static readonly string[] Groups = ["road_front", "road_back", "ped_left", "ped_right"];
    static readonly string[] Phases = ["wait", "pause", "go"];
    static readonly string[] Faces = ["front", "right", "back", "left"];
    static JsonArray Vector(double x = 0, double y = 0, double z = 0) => new(x, y, z);
    static JsonObject Lamp(string id, string phase, string face, string? group = null)
    {
        var lamp = new JsonObject
        {
            ["id"] = id, ["light"] = phase, ["emissive"] = "",
            ["offset"] = Vector(0, phase == "wait" ? .2 : phase == "go" ? -.2 : 0, 0)
        };
        SetLampFace(lamp, face);
        if (group != null) lamp["group"] = group;
        return lamp;
    }

    static bool IsPedestrianGroup(string group) => group.StartsWith("ped_", StringComparison.OrdinalIgnoreCase);

    static IEnumerable<string> FamilyGroups(bool pedestrian) =>
        Groups.Where(group => IsPedestrianGroup(group) == pedestrian);

    internal static JsonObject[] PhaseLamps(JsonObject head, string phase, bool pedestrian = false) =>
        head["lights"]!.AsArray().OfType<JsonObject>()
            .Where(lamp => Text(lamp["light"]).Equals(phase, StringComparison.OrdinalIgnoreCase) &&
                IsPedestrianGroup(Text(lamp["group"])) == pedestrian).ToArray();

    internal static void SetLampFace(JsonObject lamp, string face)
    {
        lamp["face"] = face;
        int side = Array.FindIndex(Faces, sideName => sideName.Equals(face, StringComparison.OrdinalIgnoreCase));
        if (side < 0) return;
        // The game aims a lens using its yaw. Preserve the other authored angles.
        if (lamp["rotation"] is not JsonArray { Count: 3 } rotation)
            lamp["rotation"] = rotation = Vector();
        rotation[1] = side * 90.0;
    }

    internal static string? NextLampGroup(JsonObject head, string phase, bool pedestrian = false)
    {
        if (pedestrian && phase == "pause") return null;
        var existing = PhaseLamps(head, phase, pedestrian);
        return FamilyGroups(pedestrian).FirstOrDefault(group => !existing.Any(lamp => Text(lamp["group"]) == group));
    }

    internal static JsonObject? AddPhaseLamp(JsonObject head, string phase, bool crossing, string? texture, bool pedestrian = false)
    {
        string? group = crossing ? NextLampGroup(head, phase, pedestrian) : null;
        if (crossing && group == null) return null;
        var existing = PhaseLamps(head, phase, pedestrian);
        string face = group?.Split('_')[1] ?? Faces.FirstOrDefault(side => !existing.Any(lamp => Text(lamp["face"]) == side)) ?? "front";
        string stem = phase + "_" + face, id = stem;
        var lights = head["lights"]!.AsArray();
        for (int suffix = 2; lights.OfType<JsonObject>().Any(lamp => Text(lamp["id"]) == id); suffix++)
            id = stem + "_" + suffix;
        var lamp = Lamp(id, phase, face, group);
        string[] textures = existing.Select(row => Text(row["emissive"])).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        lamp["emissive"] = texture ?? (textures.Length == 1 ? textures[0] : "");
        lights.Add(lamp);
        return lamp;
    }

    internal static void SetPhaseTexture(JsonObject head, string phase, string texture, bool pedestrian = false)
    {
        foreach (var lamp in PhaseLamps(head, phase, pedestrian)) lamp["emissive"] = texture;
    }

    static JsonObject Head() => new()
    {
        ["pole_model"] = "", ["pole_material"] = "", ["light_model"] = "", ["light_material"] = "",
        ["glow"] = 1.0, ["lights"] = new JsonArray(), ["textures"] = new JsonArray()
    };

    internal static JsonObject Blank()
    {
        var view = Head();
        view["lights"] = new JsonArray(Lamp("red_front", "wait", "front"), Lamp("green_front", "go", "front"));
        foreach (string sign in new[] { "priority_main", "priority_giveway" })
            view[sign] = new JsonObject
            {
                ["pole_model"] = "", ["pole_material"] = "", ["model"] = "", ["material"] = "",
                ["offset"] = Vector(), ["rotation"] = Vector(), ["textures"] = new JsonArray()
            };
        view["construction_phases"] = new JsonArray();
        return view;
    }

    internal static JsonObject BlankCrossing()
    {
        var crossing = Head();
        var groups = new JsonObject();
        var lights = crossing["lights"]!.AsArray();
        foreach (string group in Groups)
        {
            groups[group] = new JsonObject();
            string face = group.Split('_')[1];
            lights.Add(Lamp("red_" + face, "wait", face, group));
            lights.Add(Lamp("green_" + face, "go", face, group));
        }
        crossing["lamp_groups"] = groups;
        return crossing;
    }

    internal static void Validate(JsonObject view, Func<string, bool> assetExists)
    {
        ValidateHead(view, assetExists, crossing: false);
        foreach (string name in new[] { "priority_main", "priority_giveway" })
        {
            if (view[name] is not JsonObject sign) throw new InvalidDataException("A junction needs both priority sign assemblies.");
            ValidateSign(sign, name);
        }
        if (view.ContainsKey("pedestrian_crossing"))
        {
            if (view["pedestrian_crossing"] is not JsonObject crossing)
                throw new InvalidDataException("The pedestrian crossing must be an assembly.");
            ValidateHead(crossing, assetExists, crossing: true);
        }
    }

    static void ValidateSign(JsonObject sign, string label)
    {
        CheckVector(sign["offset"], label + " sign offset");
        CheckVector(sign["rotation"], label + " sign rotation");
    }

    internal static string? PartIssue(JsonObject appearance, AssemblyPart part, Func<string,bool> assetExists)
    {
        return Issue(() => {
            if (part.ModelKey == "light_model")
                ValidateHead(part.MaterialOwner, assetExists, !ReferenceEquals(appearance, part.MaterialOwner));
            else if (part.ModelKey == "model")
                ValidateSign(part.MaterialOwner, part.Label);
        });
    }

    static string? Issue(Action validate)
    {
        try { validate(); return null; }
        catch (InvalidDataException e) { return e.Message; }
    }

    static void CheckMagnitude(JsonNode? node, string label, bool positive)
    {
        double value = Number(node, label);
        if (value < 0 || (positive && value == 0))
            throw new InvalidDataException(label + (positive ? " must be greater than zero." : " must be zero or greater."));
    }

    static bool HasEmissive(JsonObject lamp, Func<string,bool> assetExists)
    {
        string file = Text(lamp["emissive"]);
        return Path.GetExtension(file).Equals(".dds", StringComparison.OrdinalIgnoreCase) && !Path.IsPathRooted(file) &&
            !file.Replace('\\', '/').Split('/').Any(s => s is "" or "." or "..") && assetExists(file);
    }

    static void ValidateHead(JsonObject head, Func<string, bool> assetExists, bool crossing)
    {
        string title = crossing ? "Pedestrian crossing" : "Traffic light";
        CheckMagnitude(head["glow"], title + " glow", positive: false);
        if (head.ContainsKey("light_model_center")) CheckVector(head["light_model_center"], title + " model centre");
        if (head["lights"] is not JsonArray lights || lights.Count == 0) throw new InvalidDataException("Add at least one lamp to the " + title.ToLowerInvariant() + ".");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var groupPhases = new HashSet<(string Group, string Phase)>();
        foreach (var (node, i) in lights.Select((node, i) => (node, i)))
        {
            string label = $"{title}, lamp {i + 1}";
            if (node is not JsonObject lamp) throw new InvalidDataException(label + " must be a lamp object.");
            string phase = Text(lamp["light"]).ToLowerInvariant();
            if (phase.Length == 0) throw new InvalidDataException(label + " requires a phase.");
            CheckVector(lamp["offset"], label + " offset");
            if (lamp.ContainsKey("rotation")) CheckVector(lamp["rotation"], label + " rotation");
            if (!HasEmissive(lamp, assetExists))
                throw new InvalidDataException(label + " needs a local emissive DDS texture.");
            if (!crossing) continue;
            string id = Text(lamp["id"]), group = Text(lamp["group"]);
            if (id.Length == 0 || !ids.Add(id)) throw new InvalidDataException(label + " needs a unique lamp ID.");
            if (!Groups.Contains(group)) throw new InvalidDataException(label + " needs a crossing group.");
            if (phase is not ("wait" or "go") && (phase != "pause" || group.StartsWith("ped_", StringComparison.Ordinal)))
                throw new InvalidDataException(label + " has an invalid phase for " + group + ".");
            if (!groupPhases.Add((group, phase))) throw new InvalidDataException(label + " repeats a phase in " + group + ".");
        }
        if (!crossing) return;
        if (head["lamp_groups"] is not JsonObject groups || groups.Count != Groups.Length)
            throw new InvalidDataException("A crossing needs two road signal groups and two pedestrian signal groups.");
        foreach (string name in Groups)
        {
            if (groups[name] is not JsonObject group) throw new InvalidDataException("Missing crossing signal group " + name + ".");
            if (!groupPhases.Contains((name, "wait")) || !groupPhases.Contains((name, "go")))
                throw new InvalidDataException(name + " needs both a red and a green lamp.");
            ValidateGroupLighting(group, name);
        }
    }

    static void ValidateGroupLighting(JsonObject group, string name)
    {
        if (group.ContainsKey("glow")) CheckMagnitude(group["glow"], name + " glow", positive: false);
        if (group.ContainsKey("lens_size")) CheckMagnitude(group["lens_size"], name + " lens size", positive: true);
    }

    static void CheckVector(JsonNode? node, string label)
    {
        if (node is not JsonArray coords || coords.Count != 3) throw new InvalidDataException(label + " requires X, Y and Z.");
        foreach (var value in coords) Number(value, label);
    }
    internal static double Number(JsonNode? node, string label)
    {
        if (node?.GetValueKind() != JsonValueKind.Number ||
            !double.TryParse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ||
            !double.IsFinite(value) || Math.Abs(value) > float.MaxValue)
            throw new InvalidDataException(label + " requires a finite number.");
        return value;
    }
    static string Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out string? text) ? text : "";
}
