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

            var specimen = scene.Bridge ?? throw new InvalidOperationException("Missing bridge specimen.");
            var offsets = draft.BridgeRailingOffsets();
            string[] expected = offsets == null ? ["bridge-primary", "bridge-secondary", "bridge-pillar"] :
                ["bridge-primary", "bridge-secondary", "bridge-pillar", "bridge-primary-side", "bridge-secondary-side"];
            Expect(models.Keys.ToHashSet().SetEquals(expected) &&
                models.Values.All(model => model.Position == default && model.Rotation == default && model.AxisScale == null),
                "each native role must be supplied once without a managed transform");
            float straightBay = specimen.PillarSpacing ?? a.Extent.Z;
            float cadence = specimen.PillarDistance ?? (specimen.CurvedAlignment ? 20f : straightBay);
            float clearance = specimen.PillarEndClearance ?? (specimen.CurvedAlignment ? 0f : 10f);
            float span = 2 * specimen.HalfLength;
            float deckBottom = specimen.CurvedAlignment ? b.Min.Y : Math.Min(a.Min.Y, b.Min.Y);
            Expect(span - 2 * clearance > 3 * cadence &&
                span > (specimen.CurvedAlignment ? 6 * b.Extent.Z : 3 * straightBay) &&
                Close(specimen.BankElevation, Math.Clamp(6f - deckBottom + specimen.SurfaceVerticalOffset, 8f, 128f)),
                "specimen needs space for the actual deck roles and several supports above water");
            Expect(specimen.CurvedAlignment == draft.BridgeCurvedAlignment &&
                specimen.SurfaceVerticalOffset == (float)(draft.BridgeVerticalOffset("SURFACE_VERTICAL_OFFSET") ?? 0),
                "alignment or running surface offset was not taken from the draft");
            Expect(offsets is {} sides ? specimen.SideOffsets.SequenceEqual([(float)sides.Left, (float)sides.Right]) :
                specimen.SideOffsets.Count == 0, "signed railing offsets did not reach NativeViewer");

            var parts = draft.Parts(era);
            var pillarPart = parts.FirstOrDefault(p => p.ModelKey?.TrimStart('$') == "PILLAR_MODEL");
            if (pillarPart != null)
                Expect(draft.Scene(era, pillarPart)!.Models.Select(m => (m.Id,m.Model)).SequenceEqual(
                    scene.Models.Select(m => (m.Id,m.Model))), "selecting a pier hid other roles");
            float depth = specimen.DeckVerticalOffset ?? .5f;
            draft.SetBridgeVerticalOffset("DECK_VERTICAL_OFFSET", depth + 1);
            draft.SetBridgeVerticalOffset("SURFACE_VERTICAL_OFFSET", specimen.SurfaceVerticalOffset + .25);
            draft.SetBridgeAlignment(!specimen.CurvedAlignment);
            var editedTokens = draft.Data["requiredToken"]!.AsObject();
            void Set(string key, double value) => editedTokens[AssemblySpecialParts.TokenKey(editedTokens, key)] = value;
            Set("PILLAR_DISTANCE", 49.5);
            Set("PILLAR_SPACING", 51.5);
            Set("PILLAR_END_CLEARANCE", 7.5);
            Set("BRIDGE_MINIMUM_RADIUS", 22.5);
            var settings = draft.BridgeScene(era).Bridge!;
            Expect(settings.DeckVerticalOffset is {} editedDepth && Close(editedDepth, depth + 1) &&
                Close(settings.SurfaceVerticalOffset, specimen.SurfaceVerticalOffset + .25f) &&
                settings.CurvedAlignment != specimen.CurvedAlignment && settings.PillarDistance == 49.5f &&
                settings.PillarSpacing == 51.5f && settings.PillarEndClearance == 7.5f &&
                settings.MinimumRadius == 22.5f, "effective shape and geometry settings were omitted from the native specimen");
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
                edited.Position == default,
                "model replacement or per-role material edits did not reach the composed draft");
        }
    }
}
