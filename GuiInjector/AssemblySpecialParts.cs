using System.Text;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal static class AssemblySpecialParts
{
    internal static IEnumerable<AssemblyPart> Read(string family, JsonObject appearance)
    {
        if (family is "road_bridges" or "rail_bridges")
        {
            var tokens = Object(appearance, "requiredToken");
            foreach (string model in BridgeStructure.ModelTokens)
            {
                string material = model.Replace("MODEL", "MATERIAL", StringComparison.Ordinal);
                string modelKey = TokenKey(tokens, model), materialKey = TokenKey(tokens, material);
                // Presets can inherit a pair from their blank INI. Only explicit pairs
                // are local, editable JSON fields. Never replace the category "material".
                if (!tokens.ContainsKey(modelKey) || !tokens.ContainsKey(materialKey)) continue;
                string label = model switch
                {
                    "PRIMARY_MODEL" => "Primary deck",
                    "SECONDARY_MODEL" => "Secondary deck",
                    "PILLAR_MODEL" => "Pillar",
                    "PRIMARY_MODEL_SIDE" => "Primary railing",
                    "SECONDARY_MODEL_SIDE" => "Secondary railing",
                    _ => DefinitionDraft.Label(model)
                };
                yield return new(label, tokens, modelKey, tokens, materialKey);
            }
            yield break;
        }

        if (family == "rail_crossings")
        {
            yield return new("Signal pole", appearance, "pole_model", appearance, "pole_material");
            yield return new("Barrier arm", appearance, "barrier_model", appearance, "barrier_material");
            yield break;
        }

        if (family != "junctions") throw new ArgumentOutOfRangeException(nameof(family));
        yield return new("Traffic light pole", appearance, "pole_model", appearance, "pole_material");
        yield return new("Traffic light head", appearance, "light_model", appearance, "light_material");
        foreach (var (key, name) in new[] { ("priority_main", "Priority road"), ("priority_giveway", "Give way") })
        {
            var sign = Object(appearance, key);
            yield return new(name + " signpost", sign, "pole_model", sign, "pole_material");
            yield return new(name + " sign", sign, "model", sign, "material");
        }
        if (appearance.ContainsKey("pedestrian_crossing"))
        {
            foreach (var part in CrossingModels(Object(appearance, "pedestrian_crossing"))) yield return part;
        }
    }

    internal static AssemblyPart[] CrossingModels(JsonObject crossing) =>
    [
        new("Pedestrian crossing pole", crossing, "pole_model", crossing, "pole_material"),
        new("Pedestrian crossing signal", crossing, "light_model", crossing, "light_material")
    ];

    // Validate effective paths against the pending transaction. Blank bridge INIs can
    // supply missing requiredToken fields. BridgePresetCatalogue resolves both sources
    // relative to the preset directory and accepts only bare asset filenames.
    internal static void ValidateBridge(JsonObject entry, string folder, IReadOnlyDictionary<string, byte[]> assets, bool railBridge = false)
    {
        string FileName(string? name, string role)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("Missing bridge " + role + ".");
            RoadText.Asset(folder, name);
            if (!assets.ContainsKey(name)) throw new InvalidDataException($"Missing bridge {role} file: {name}");
            return name;
        }
        string templateName = FileName((string?)entry["definition_template"], "definition template");
        string template = Encoding.UTF8.GetString(assets[templateName]).TrimStart('\uFEFF');
        var tokens = Object(entry, "requiredToken");
        string? Effective(string key) => EffectiveToken(tokens, key, template);
        foreach (string key in railBridge ? new[] { "DECK_VERTICAL_OFFSET", "TRACK_VERTICAL_OFFSET" } : new[] { "DECK_VERTICAL_OFFSET", "SURFACE_VERTICAL_OFFSET" })
            if (Effective(key) is { Length: > 0 } number && !DefinitionFieldContract.ValidNumber(key, number))
                throw new InvalidDataException("Invalid bridge offset in $" + key + ".");
        bool sides = Effective("ALLOW_MERGE") != null || !string.IsNullOrWhiteSpace(Effective("SIDE_OFFSETS"))
            || BridgeStructure.ModelTokens.Where(key => key.EndsWith("_SIDE", StringComparison.Ordinal))
                .Any(key => Effective(key) != null || Effective(key.Replace("MODEL", "MATERIAL", StringComparison.Ordinal)) != null);
        if (!railBridge && sides && Effective("ALLOW_MERGE") == null)
            throw new InvalidDataException("Bridge railings require $ALLOW_MERGE.");
        if (Effective("SIDE_OFFSETS") is { Length: > 0 } offsets)
            BridgeStructure.ScaleOffsets(offsets, 1);
        foreach (string model in BridgeStructure.ModelTokens)
        {
            if (railBridge && model.EndsWith("_SIDE", StringComparison.Ordinal) &&
                Effective(model) == null && Effective(model.Replace("MODEL", "MATERIAL", StringComparison.Ordinal)) == null) continue;
            if (!sides && model.EndsWith("_SIDE", StringComparison.Ordinal)) continue;
            string material = model.Replace("MODEL", "MATERIAL", StringComparison.Ordinal);
            FileName(Effective(model), "$" + model);
            FileName(Effective(material), "$" + material);
        }
        FileName((string?)entry["source_icon"], "source icon");
        if (entry["icon_stamp"] != null) FileName((string?)entry["icon_stamp"], "icon stamp");
    }

    private static JsonObject Object(JsonObject parent, string key) =>
        parent[key] as JsonObject ?? throw new InvalidDataException("Missing catalogue object " + key + ".");

    internal static string? EffectiveToken(JsonObject tokens, string key, string template)
    {
        string jsonKey = TokenKey(tokens, key);
        if (!tokens.ContainsKey(jsonKey)) return RoadText.Get(template, key);
        return tokens[jsonKey] switch
        {
            null => null,
            JsonValue value when value.TryGetValue<string>(out string? text) => text,
            JsonValue value when value.TryGetValue<bool>(out bool enabled) => enabled ? "" : null,
            JsonValue value when value.GetValueKind() == System.Text.Json.JsonValueKind.Number => value.ToJsonString(),
            _ => throw new InvalidDataException("Invalid bridge asset or flag in " + jsonKey)
        };
    }

    internal static string TokenKey(JsonObject tokens, string key)
    {
        // The preset loader applies overrides in document order and accepts both forms.
        string prefixed = "$" + key;
        if (tokens.ContainsKey(key) && tokens.ContainsKey(prefixed))
            return tokens.Last(pair => pair.Key == key || pair.Key == prefixed).Key;
        return tokens.ContainsKey(key) ? key : prefixed;
    }
}
