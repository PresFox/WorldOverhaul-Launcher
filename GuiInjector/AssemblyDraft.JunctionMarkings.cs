using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal sealed partial class AssemblyDraft
{
    internal string? JunctionMarkingTexture(string era, string name)
    {
        CheckJunctionMarking(name);
        var view = Appearance(EffectiveEra(era));
        var row = JunctionMarkingRows(view, name).FirstOrDefault();
        return MarkingText(row?["texture"]);
    }

    internal void SetJunctionMarkingTexture(string era, string name, string convertedDdsPath)
    {
        CheckJunctionMarking(name);
        if (UsesMid(era)) throw new InvalidOperationException("Edit the Mid appearance to change this inherited marking.");
        var view = Appearance(era);
        var markings = view["markings"] as JsonArray;
        if (markings == null && view.ContainsKey("markings")) throw new InvalidDataException("Junction markings must be a list.");
        var matches = JunctionMarkingRows(view, name).Take(2).ToArray();
        if (matches.Length > 1) throw new InvalidDataException("The junction contains more than one marking named " + name + ".");

        string texture = ImportTexture(convertedDdsPath);
        replacements.Track([texture]);
        if (matches.Length == 1)
        {
            matches[0]["texture"] = texture;
            return;
        }
        if (markings == null) view["markings"] = markings = new JsonArray();
        markings.Add(new JsonObject { ["name"] = name, ["texture"] = texture });
    }

    void CheckJunctionMarking(string name)
    {
        if (Catalogue.Family != "junctions") throw new InvalidOperationException("Only a junction design has junction markings.");
        if (name is not ("pedestrian_crossing" or "intersection_stop_line" or "intersection_shark_teeth"))
            throw new ArgumentOutOfRangeException(nameof(name));
    }

    static IEnumerable<JsonObject> JunctionMarkingRows(JsonObject view, string name) =>
        view["markings"] is JsonArray markings
            ? markings.OfType<JsonObject>().Where(row => MarkingText(row["name"]) == name)
            : [];

    static string? MarkingText(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out string? text) ? text : null;

    IReadOnlyDictionary<string, string> JunctionMarkingAssets(JsonObject view)
    {
        var assets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (view["markings"] is not JsonArray markings) return assets;
        foreach (var row in markings.OfType<JsonObject>())
        {
            string? texture = MarkingText(row["texture"]);
            if (texture == null || !Path.GetExtension(texture).Equals(".dds", StringComparison.OrdinalIgnoreCase) || assets.ContainsKey(texture)) continue;
            string path = Resolve(texture);
            if (File.Exists(path)) assets.Add(texture, path);
        }
        return assets;
    }
}
