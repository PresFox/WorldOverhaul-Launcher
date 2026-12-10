using System.Globalization;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal sealed record NativeFactoryMaterial(string Path, string Text,
    IReadOnlyDictionary<string, CatalogueNormalAdjustment>? NormalMaps);

internal sealed record NativeFactoryConnectionPreview(float Width, float VerticalOffset, float SampleDistance,
    IReadOnlyDictionary<string, NativeFactoryMaterial> Materials, string? SelectedRole);

internal sealed partial class AssemblyDraft
{
    const string FactoryConnectionFamily = "factory_connections";
    static readonly HashSet<string> FactoryMaterialRoles = new(StringComparer.Ordinal)
    {
        "foundation", "gravel", "surface", "edge", "arrows", "arrows_forward", "arrows_reverse",
        "edge_blueprint", "surface_blueprint", "arrows_blueprint"
    };

    internal NativeAssetScene? FactoryConnectionScene(string era, AssemblyPart? selected = null)
    {
        if (Catalogue.Family != FactoryConnectionFamily ||
            Appearance(era)["materials"] is not JsonObject authored) return null;
        var materials = new Dictionary<string, NativeFactoryMaterial>(StringComparer.Ordinal);
        string? selectedRole = null;
        foreach (var (role, node) in authored)
        {
            if (!FactoryMaterialRoles.Contains(role) || node is not JsonObject owner) continue;
            if (ReferenceEquals(selected?.MaterialOwner, owner)) selectedRole = role;
            var part = new AssemblyPart(DefinitionDraft.Label(role), null, null, owner, "material");
            if (!Exists(part.Material) || Selection(era, part) is not {} material) continue;
            var tuning = CatalogueMaterialTuning.Records(material.Appearance, material.Role);
            materials.Add(role, new(material.Path, CatalogueMaterialBlocks.ApplyColours(material.Material, tuning),
                CatalogueMaterialTuning.NormalMaps(tuning, material.Material, material.Path, Folder, Media)));
        }
        if (materials.Count == 0) return null;
        var (width, verticalOffset, sampling) = FactoryConnectionGeometry();
        return new([], FactoryConnection: new(width, verticalOffset, sampling, materials, selectedRole));
    }

    (float Width, float VerticalOffset, float SampleDistance) FactoryConnectionGeometry()
    {
        string root = Configuration.Within(Catalogue.RuntimeRoot, "config/infrastructure");
        var definitions = InfrastructureDefinitions.Read(root, FactoryConnectionFamily)
            .Where(item => item.Error == null)
            .Select(item => new { Definition = item, Directives = InfrastructureDefinitions.Directives(item.Original) });
        string Get(IEnumerable<(string Key, string Value)> directives, string key) =>
            directives.FirstOrDefault(d => d.Key == key).Value ?? "";
        var matching = definitions.Where(item => Get(item.Directives, "$FACTORY_CONNECTION_MODEL")
                .Equals(OriginalId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.Definition.Disabled)
            .ThenByDescending(item => item.Directives.Any(d => d.Key == "$IS_NATIVE"))
            .ThenBy(item => item.Definition.Path, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

        // A new or unreferenced catalogue entry has the production family defaults.
        float Number(string key, float fallback, bool positive)
        {
            string value = matching == null ? "" : Get(matching.Directives, key);
            if (value.Length == 0) return fallback;
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) ||
                !float.IsFinite(number) || (positive && number <= 0))
                throw new InvalidDataException("Invalid factory connection setting " + key + ".");
            return number;
        }
        return (Number("$WIDTH", 9.2f, true), Number("$VERTICAL_OFFSET", .38f, false),
            Number("$SAMPLE_DISTANCE", 4f, true));
    }
}
