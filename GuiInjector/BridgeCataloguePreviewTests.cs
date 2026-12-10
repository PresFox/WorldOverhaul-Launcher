using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal static class BridgeCataloguePreviewTests
{
    internal static void Run(AssemblyCatalogue catalogue, IEnumerable<JsonObject> rows)
    {
        foreach (var row in rows)
        {
            const string era = "mid";
            using var draft = catalogue.Edit(row);
            var scene = draft.BridgeScene(era);
            var models = scene.Models.ToDictionary(m => m.Id);
            var primary = models["bridge-primary"];
            var secondary = models["bridge-secondary"];
            var a = NmfReader.Read(primary.Model).Bounds;
            var b = NmfReader.Read(secondary.Model).Bounds;
            string bridge = catalogue.Id(row);
            void Expect(bool value, string reason)
            {
                if (!value) throw new InvalidOperationException(bridge + " preview: " + reason);
            }
            static bool Close(float a, float b) => Math.Abs(a - b) < .001f;

            var seam = primary.Position.Z + a.Max.Z;
            Expect(scene.BridgeWater && primary.Position.Y > 0 && primary.Position.Y == secondary.Position.Y &&
                Close(seam, secondary.Position.Z + b.Min.Z), "the two deck faces must meet above water");
            float[] ends = [primary.Position.Z + a.Min.Z, seam, secondary.Position.Z + b.Max.Z];
            float depth = (float)(draft.BridgeVerticalOffset("DECK_VERTICAL_OFFSET") ?? .5);
            var pier = NmfReader.Read(models["bridge-pillar-0"].Model).Bounds;
            for (int i = 0; i < ends.Length; i++)
            {
                var support = models["bridge-pillar-" + i];
                float scale = support.AxisScale?.Y ?? 1;
                Expect(Close(support.Position.Z, ends[i]) &&
                    Close(support.Position.Y + scale * pier.Max.Y, primary.Position.Y - depth) &&
                    support.Position.Y + scale * pier.Min.Y <= -3.999f, "a pier missed the deck or river bed");
            }
            var offsets = draft.BridgeRailingOffsets();
            Expect(models.Count == (offsets == null ? 5 : 9), "incorrect number of railings");
            if (offsets is {} sides)
                foreach (var deck in new[] { primary, secondary })
                    foreach (var (index, x) in new[] { (0, (float)sides.Left), (1, (float)sides.Right) })
                        Expect(models[deck.Id + "-side-" + index].Position == deck.Position with { X = x },
                            "railing did not follow its deck and signed offset");

            var parts = draft.Parts(era);
            var pillarPart = parts.FirstOrDefault(p => p.ModelKey?.TrimStart('$') == "PILLAR_MODEL");
            if (pillarPart != null)
                Expect(draft.Scene(era, pillarPart)!.Models.Select(m => (m.Id,m.Model,m.Position)).SequenceEqual(
                    scene.Models.Select(m => (m.Id,m.Model,m.Position))), "selecting a pier hid or moved the decks");
            draft.SetBridgeVerticalOffset("DECK_VERTICAL_OFFSET", depth + 1);
            var deeper = draft.BridgeScene(era).Models.ToDictionary(m => m.Id);
            var lowered = deeper["bridge-pillar-1"];
            Expect(deeper[primary.Id].Position == primary.Position && deeper[secondary.Id].Position == secondary.Position &&
                Close(lowered.Position.Y + pier.Max.Y * lowered.AxisScale!.Value.Y, primary.Position.Y - depth - 1),
                "changing support depth must lower the piers without moving the deck");
            var secondPart = parts.FirstOrDefault(p => p.ModelKey?.TrimStart('$') == "SECONDARY_MODEL");
            if (secondPart == null) continue;
            draft.ImportModel(era, secondPart, primary.Model);
            string submaterial = CatalogueMaterialBlocks.Read(secondary.MaterialText!).First().Key;
            CatalogueMaterialTuning.Edit(draft.Appearance(era), secondPart.Role(draft.Appearance(era)), submaterial)["diffuse"] =
                new JsonObject { ["strength"] = .375, ["tint"] = new JsonArray(1.0, .125, .25, 1.0) };
            var changed = draft.BridgeScene(era).Models.ToDictionary(m => m.Id);
            var edited = changed[secondary.Id];
            Expect(edited.Model == draft.Resolve(secondPart.Model!) && edited.Model != secondary.Model &&
                edited.MaterialText != secondary.MaterialText && changed[primary.Id].MaterialText == primary.MaterialText &&
                Close(changed[primary.Id].Position.Z + a.Max.Z, edited.Position.Z + a.Min.Z),
                "model replacement or per-role material edits did not reach the composed draft");
        }
    }
}
