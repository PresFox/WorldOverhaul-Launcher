using System.Security.Cryptography;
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

    internal static void RetainForTextureEdit(JsonObject appearance, string role, string previousMtl, string nextMtl, string media)
    {
        if (Records(appearance, role) is not {} records) return;
        var next = CatalogueMaterialBlocks.Read(RoadText.BoundedText(nextMtl));
        Dictionary<string, string>? previous = null;
        var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var hashes = new Dictionary<string, byte[]>(pathComparer);
        var removed = new List<string>();
        var rebased = new List<JsonObject>();

        foreach (var (name, adjustment) in records)
        {
            if (!next.TryGetValue(name, out string? nextBody))
            {
                removed.Add(name);
                continue;
            }
            if (adjustment is not JsonObject record || !record.ContainsKey("normal_source")) continue;
            previous ??= CatalogueMaterialBlocks.Read(RoadText.BoundedText(previousMtl));
            string? oldPath = previous.TryGetValue(name, out string? oldBody) ? NormalTexturePath(oldBody, previousMtl, media) : null;
            string? nextPath = NormalTexturePath(nextBody, nextMtl, media);
            // A saved adjustment's source is pristine. Compare the bound maps to
            // detect changed inputs, including replacements at a different filename.
            if (!SameTexture(oldPath, nextPath)) rebased.Add(record);
        }

        foreach (string name in removed) records.Remove(name);
        foreach (var record in rebased) record.Remove("normal_source");
        if (records.Count == 0) Clear(appearance, role);

        bool SameTexture(string? first, string? second)
        {
            if (first == null || second == null) return false;
            var oldFile = new FileInfo(first);
            var nextFile = new FileInfo(second);
            return oldFile.Exists && nextFile.Exists && oldFile.Length == nextFile.Length &&
                (pathComparer.Equals(first, second) || Hash(first).AsSpan().SequenceEqual(Hash(second)));
        }

        byte[] Hash(string path)
        {
            if (hashes.TryGetValue(path, out var hash)) return hash;
            using var stream = File.OpenRead(path);
            hash = SHA256.HashData(stream);
            hashes.Add(path, hash);
            return hash;
        }
    }

    internal static string TexturePath(Match line, string materialPath, string media) =>
        Configuration.Within(line.Groups["kind"].Value.Contains("MTL",StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(materialPath)! : media, line.Groups["file"].Value.Trim().Trim('"'));

    static string? NormalTexturePath(string body, string materialPath, string media)
    {
        var line = TextureLine.Matches(body).FirstOrDefault(match => match.Groups["slot"].Value == "2");
        return line == null ? null : TexturePath(line, materialPath, media);
    }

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
            if (NormalTexturePath(body, materialPath, media) is not {} texture) continue;
            result[name] = Normal(record,assetDirectory,texture)!;
        }
        return result.Count == 0 ? null : result;
    }
}
