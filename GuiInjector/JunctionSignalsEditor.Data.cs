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
            ["id"] = id, ["light"] = phase, ["face"] = face, ["emissive"] = "",
            ["offset"] = Vector(0, phase == "wait" ? .2 : -.2, 0), ["rotation"] = Vector()
        };
        if (group != null) lamp["group"] = group;
        return lamp;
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
