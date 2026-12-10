using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

/// <summary>Editor authoring state for one MTL role in one appearance. Game-facing output stays in the MTL and DDS.</summary>
internal static class CatalogueMaterialTuning
{
    internal const string Key = "editor_material_adjustments";
    internal static readonly Regex TextureLine = new(@"(?im)^(?<indent>[ \t]*)\$(?<kind>TEXTURE(?:_NOMIP_MTL|_MTL_NOMIP|_NOMIP|_MTL)?)[ \t]+(?<slot>\d+)[ \t]+(?<file>""[^""\r\n]+""|[^;#\r\n]+?)(?<tail>[ \t]*(?:(?:[;#]|//)[^\r\n]*)?)(?=\r*$)");

    internal static JsonObject? Records(JsonObject appearance, string role) => appearance[Key]?[role] as JsonObject;

    internal static JsonObject Edit(JsonObject appearance, string role, string submaterial)
    {
        var roles = (appearance[Key] ??= new JsonObject()).AsObject();
        var materials = (roles[role] ??= new JsonObject()).AsObject();
        return (materials[submaterial] ??= new JsonObject()).AsObject();
    }

    internal static void Clear(JsonObject appearance, string role)
    {
        if (appearance[Key] is not JsonObject roles) return;
        roles.Remove(role);
        if (roles.Count == 0) appearance.Remove(Key);
    }

    internal static string TexturePath(Match line, string materialPath, string media) =>
        Configuration.Within(line.Groups["kind"].Value.Contains("MTL",StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(materialPath)! : media, line.Groups["file"].Value.Trim().Trim('"'));

    internal static CatalogueNormalAdjustment? Normal(JsonObject? record, string? assetDirectory, string texture)
    {
        if (record?["normal_strength"] is not JsonValue value) return null;
        double strength=value.GetValue<double>();
        if (!double.IsFinite(strength) || strength is < 0 or > 2) throw new InvalidDataException("Invalid normal-map strength.");
        string source = record["normal_source"] is JsonValue original && assetDirectory != null
            ? Configuration.Within(assetDirectory,original.GetValue<string>()) : texture;
        return new(source,strength);
    }

    internal static byte[]? PackNormal(JsonObject? record, string? assetDirectory, string sourceTexture, Action<string,byte[]> addAsset)
    {
        if (Normal(record,assetDirectory,sourceTexture) is not {} adjustment) return null;
        return PackNormal(record,CatalogueNormalMap.ReadSource(adjustment.Source),addAsset);
    }

    internal static byte[]? PackNormal(JsonObject? record, byte[] source, Action<string,byte[]> addAsset)
    {
        if (record?["normal_strength"] is not JsonValue strength) return null;
        var derived = CatalogueNormalMap.Bake(source,strength.GetValue<double>());
        string original = CatalogueNormalMap.OriginalName(source);
        addAsset(original,source);
        record!["normal_source"] = original;
        return derived;
    }

    internal static IReadOnlyDictionary<string,CatalogueNormalAdjustment>? NormalMaps(
        JsonObject? settings, string material, string materialPath, string? assetDirectory, string media)
    {
        if (settings == null) return null;
        var result = new Dictionary<string,CatalogueNormalAdjustment>(StringComparer.Ordinal);
        foreach (var (name, body) in CatalogueMaterialBlocks.Read(material)) {
            if (settings[name] is not JsonObject record || record["normal_strength"] == null) continue;
            var line = TextureLine.Matches(body).FirstOrDefault(m => m.Groups["slot"].Value == "2");
            if (line == null) continue;
            result[name] = Normal(record,assetDirectory,TexturePath(line,materialPath,media))!;
        }
        return result.Count == 0 ? null : result;
    }
}
