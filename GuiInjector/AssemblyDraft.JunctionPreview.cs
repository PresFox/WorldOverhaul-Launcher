using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal sealed partial class AssemblyDraft
{
    internal NativeAssetScene? JunctionScene(string era)
    {
        var view = Appearance(EffectiveEra(era)).DeepClone().AsObject();
        var parts = Catalogue.Parts(view);
        if (parts.Any(part => !Exists(part.Model) || !Exists(part.Material))) return null;

        var emissives = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var head in new[] { view, view["pedestrian_crossing"] as JsonObject }.OfType<JsonObject>())
        {
            if (head["lights"] is not JsonArray { Count: > 0 } lamps) return null;
            foreach (var lamp in lamps)
            {
                string? relative = (string?)lamp?["emissive"];
                if (!Exists(relative)) return null;
                emissives.TryAdd(relative!, Resolve(relative!));
            }
        }

        var models = parts.Select(part => {
            string role = part.Role(view);
            string model = Resolve(part.Model!), material = Resolve(part.Material);
            string text = RoadText.BoundedText(material);
            var tuning = CatalogueMaterialTuning.Records(view, role);
            return new NativeAssetModel(role, model, material, CatalogueMaterialBlocks.ApplyColours(text, tuning),
                NormalMaps: CatalogueMaterialTuning.NormalMaps(tuning, text, material, Folder, Media));
        }).ToArray();
        return new(models, Junction: new(era, view, emissives, JunctionMarkingAssets(view)));
    }
}
