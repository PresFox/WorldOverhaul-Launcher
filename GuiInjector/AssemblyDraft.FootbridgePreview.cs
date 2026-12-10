using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal sealed partial class AssemblyDraft
{
    static readonly string[] footbridgeRoles = ["primary", "secondary", "pillar"];
    IReadOnlyList<JsonObject[]>? footbridgeCompanions;

    IReadOnlyList<JsonObject[]> FindFootbridgeCompanions()
    {
        int selected = Array.IndexOf(footbridgeRoles, (string?)original["category"]);
        if (selected < 0 || IsNew) return [];

        var rows = Catalogue.Entries.ToDictionary(Catalogue.Id, StringComparer.OrdinalIgnoreCase);
        var definitions = InfrastructureDefinitions.Read(Path.Combine(Catalogue.RuntimeRoot, "config/infrastructure"),
            "foot_bridges").Where(definition => definition.Error == null)
            .OrderBy(definition => definition.Disabled).ThenBy(definition => definition.Path, StringComparer.OrdinalIgnoreCase);
        var result = new List<JsonObject[]>();
        foreach (var definition in definitions)
        {
            var directives = InfrastructureDefinitions.Directives(definition.Original);
            string[] References(string role) => directives
                .Where(token => token.Key == "$" + role.ToUpperInvariant() + "_MODEL").Select(token => token.Value).ToArray();
            var references = footbridgeRoles.Select(References).ToArray();
            if (references.Any(values => values.Length != 1) ||
                !string.Equals(references[selected][0], OriginalId, StringComparison.OrdinalIgnoreCase))
                continue;
            var parts = references.Select(values => rows.GetValueOrDefault(values[0])).ToArray();
            if (parts.Where((part, index) => (string?)part?["category"] != footbridgeRoles[index]).Any()) continue;
            result.Add(parts.Select(part => part!).ToArray());
        }
        return result;
    }

    internal NativeAssetScene? FootbridgeScene(string era)
    {
        NativeAssetModel? Mesh(JsonObject row, string role)
        {
            bool selected = string.Equals(Catalogue.Id(row), OriginalId, StringComparison.OrdinalIgnoreCase);
            var view = selected ? Appearance(era) : Appearance(row, era);
            if (Catalogue.Parts(view) is not [var part] || part.Model is not { Length: > 0 } file ||
                part.Material.Length == 0) return null;
            string folder = selected ? Folder : Catalogue.Folder(row);
            string PathFor(string relative) => selected ? Resolve(relative) : Configuration.Within(folder, relative);
            string model = PathFor(file), material = PathFor(part.Material);
            if (!File.Exists(model) || !File.Exists(material)) return null;
            string text = RoadText.BoundedText(material);
            var tuning = CatalogueMaterialTuning.Records(view, part.Role(view));
            return new("footbridge-" + role, model, material, CatalogueMaterialBlocks.ApplyColours(text, tuning),
                NormalMaps: CatalogueMaterialTuning.NormalMaps(tuning, text, material, folder, Media));
        }

        foreach (var rows in footbridgeCompanions ??= FindFootbridgeCompanions())
        {
            if (Mesh(rows[0], "primary") is not {} primary || Mesh(rows[1], "secondary") is not {} secondary ||
                Mesh(rows[2], "pillar") is not {} pillar)
                continue;

            var a = SpanBounds(primary.Model);
            var b = SpanBounds(secondary.Model);
            var p = SpanBounds(pillar.Model);
            if (a.IsEmpty || a.Extent.Z <= 0f || b.IsEmpty || b.Extent.Z <= 0f || p.IsEmpty || p.Extent.Y <= 0f)
                continue;

            float start = -(a.Extent.Z + b.Extent.Z) / 2f, seam = start + a.Extent.Z, end = -start;
            float ground = CatalogueModelInfo.PreviewGroundElevation;
            float deckY = ground + p.Extent.Y - Math.Min(a.Min.Y, b.Min.Y);
            float pierCenterZ = (p.Min.Z + p.Max.Z) / 2f;
            var models = new List<NativeAssetModel>
            {
                primary with { Position = new(0, deckY, start - a.Min.Z) },
                secondary with { Position = new(0, deckY, seam - b.Min.Z) }
            };
            // Both deck pieces share their authored course datum. Fit each pier between
            // ground and the underside at its station, including the lower deck at the seam.
            (float Z, float Bottom)[] stations = [(start, a.Min.Y), (seam, Math.Min(a.Min.Y, b.Min.Y)), (end, b.Min.Y)];
            for (int i = 0; i < stations.Length; i++)
            {
                float height = deckY + stations[i].Bottom - ground;
                float scaleY = height / p.Extent.Y;
                models.Add(pillar with { Id = pillar.Id + "-" + i,
                    Position = new(0, ground - p.Min.Y * scaleY, stations[i].Z - pierCenterZ),
                    AxisScale = new(1, scaleY, 1) });
            }
            return new(models);
        }
        return null;
    }
}
