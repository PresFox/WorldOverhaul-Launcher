using System.Text;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

/// <summary>Limit cleanup to files staged by this editor session. Catalogue texture
/// lists describe the published dependencies and are not independent texture uses.</summary>
internal sealed class CatalogueReplacementAssets
{
    readonly HashSet<string> staged = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> pairedMaterials = new(StringComparer.OrdinalIgnoreCase);
    static string Key(string file) => file.Replace('\\', '/');

    internal void Track(IEnumerable<string> files)
    {
        foreach (string file in files) staged.Add(Key(file));
    }
    internal void Pair(string material) => pairedMaterials.Add(Key(material));
    internal bool IsPaired(string material) => pairedMaterials.Contains(Key(material));

    internal void RemoveUnused(JsonObject item, Dictionary<string,byte[]> assets, IEnumerable<string> existingFiles)
    {
        if (staged.Count == 0) return;
        var keep = new HashSet<string>(existingFiles.Select(Key), StringComparer.OrdinalIgnoreCase);
        var textureLists = new List<JsonArray>();
        void Visit(JsonNode? node)
        {
            if (node is JsonObject obj)
                foreach (var (name, value) in obj)
                {
                    if (name == "textures" && value is JsonArray textures) textureLists.Add(textures);
                    else Visit(value);
                }
            else if (node is JsonArray array) foreach (var value in array) Visit(value);
            else if (node is JsonValue scalar && scalar.TryGetValue<string>(out string? text)) keep.Add(Key(text));
        }
        Visit(item);
        foreach (var (file, bytes) in assets)
        {
            string key = Key(file);
            if (!key.EndsWith(".mtl", StringComparison.OrdinalIgnoreCase) || !keep.Contains(key)) continue;
            string directory = key[..(key.LastIndexOf('/') + 1)];
            foreach (System.Text.RegularExpressions.Match line in CatalogueMaterialTuning.TextureLine.Matches(Encoding.UTF8.GetString(bytes)))
                if (line.Groups["kind"].Value.Contains("MTL", StringComparison.OrdinalIgnoreCase))
                    keep.Add(directory + Key(line.Groups["file"].Value.Trim().Trim('"')));
        }
        bool Unused(string file) => staged.Contains(Key(file)) && !keep.Contains(Key(file));
        foreach (var textures in textureLists)
            for (int i = textures.Count - 1; i >= 0; i--)
                if (textures[i] is JsonValue value && value.TryGetValue<string>(out var file) && Unused(file))
                    textures.RemoveAt(i);
        foreach (string file in assets.Keys.Where(Unused).ToArray()) assets.Remove(file);
    }
}
