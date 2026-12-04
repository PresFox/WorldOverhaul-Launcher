using System.Text.Json;

namespace WorldOverhaul.Injector;

internal sealed record CatalogueFile(string Folder, JsonElement Entries, bool EraSupported);

// Keep split document routing shared by selectors, previews and recipe projection.
// Entries retain their existing identities and remain relative to the group folder.
internal static class CatalogueFiles
{
    internal static IReadOnlyList<CatalogueFile> Read(string runtimeRoot, string catalogue, bool footpath = false)
    {
        if (catalogue == "poles")
            return new[] { "tram_poles", "trolley_poles", "rail_catenary" }
                .SelectMany(key => Read(runtimeRoot, key)).ToArray();
        if (catalogue == "rails")
            return new[] { "ballast", "rail_materials", "sleeper_models", "sleeper_materials", "rail_wires" }
                .SelectMany(key => Read(runtimeRoot, key)).ToArray();

        string folder = catalogue switch
        {
            "tram_poles" or "trolley_poles" or "rail_catenary" => "poles",
            "ballast" or "rail_materials" or "sleeper_models" or "sleeper_materials" or "rail_wires" => "rails",
            _ => catalogue
        };
        string groupRoot = Configuration.Within(runtimeRoot, "vfx/infrastructure/content/" + folder);
        string path = Configuration.Within(groupRoot, catalogue + ".json");
        bool legacyBarriers = footpath && catalogue == "barriers" && !File.Exists(path);
        if (legacyBarriers)
        {
            catalogue = "props";
            groupRoot = Configuration.Within(runtimeRoot, "vfx/infrastructure/content/props");
            path = Configuration.Within(groupRoot, "props.json");
            if (!File.Exists(path)) return [];
        }
        if (!File.Exists(path)) throw new IOException("Missing catalogue: " + path);
        using var document = JsonDocument.Parse(RoadText.BoundedText(path));
        if (!document.RootElement.TryGetProperty(catalogue, out var entries) || entries.ValueKind != JsonValueKind.Array)
            throw new IOException("Catalogue needs a " + catalogue + " array: " + path);
        var selected = legacyBarriers
            ? JsonSerializer.SerializeToElement(entries.EnumerateArray().Where(e =>
                e.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "barrier"))
            : entries.Clone();
        return new[] { new CatalogueFile(groupRoot, selected, CatalogueIdentity.EraSupported(document.RootElement)) };
    }
}
