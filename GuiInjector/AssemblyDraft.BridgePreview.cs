using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.Injector;

internal sealed partial class AssemblyDraft
{
    readonly Dictionary<string, Bounds3> bridgeBounds = new(StringComparer.OrdinalIgnoreCase);
    InfrastructureDefinition[]? bridgeNativeDefinitions;

    // A type catalogue specimen always includes both deck roles. A generated road's
    // planner can choose only secondary sections for a curved bridge.
    internal NativeAssetScene BridgeScene(string era)
    {
        var view = Appearance(era);
        var tokens = BridgeTokens;
        string template = BridgeTemplate;
        string? Effective(string key) => AssemblySpecialParts.EffectiveToken(tokens, key, template);
        var parts = Parts(era);

        NativeAssetModel Mesh(string key, string id)
        {
            string materialKey = key.Replace("MODEL", "MATERIAL", StringComparison.Ordinal);
            string AssetPath(string field) => Effective(field) is { Length: > 0 } file
                ? Resolve(file) : throw new IOException("Missing bridge $" + field + ".");
            string model = AssetPath(key), material = AssetPath(materialKey);
            var part = parts.FirstOrDefault(p => p.ModelKey == AssemblySpecialParts.TokenKey(tokens, key));
            var tuning = part == null ? null : CatalogueMaterialTuning.Records(view, part.Role(view));
            string text = RoadText.BoundedText(material);
            return new(id, model, material, CatalogueMaterialBlocks.ApplyColours(text, tuning),
                NormalMaps: CatalogueMaterialTuning.NormalMaps(tuning, text, material, Folder, Media));
        }

        var primary = Mesh("PRIMARY_MODEL", "bridge-primary");
        var secondary = Mesh("SECONDARY_MODEL", "bridge-secondary");
        var pillar = Mesh("PILLAR_MODEL", "bridge-pillar");
        var a = BridgeBounds(primary.Model);
        var b = BridgeBounds(secondary.Model);
        var pier = BridgeBounds(pillar.Model);
        if (a.Extent.Z <= 0 || b.Extent.Z <= 0 || pier.Extent.Y <= 0)
            throw new IOException("Bridge decks need a positive length and pillars need a positive height.");

        // Leave six metres below the primary structure so tall arches show above
        // water. The course stays fixed when editing its support depth: as in the
        // road planner, this offset moves the pier tops relative to the deck.
        float supportDepth = (float)(BridgeVerticalOffset("DECK_VERTICAL_OFFSET") ?? .5);
        const float waterbed = -4f;
        float deckY = Math.Max(8f, 6f - a.Min.Y);
        float pierTop = deckY - supportDepth;
        // Keep the meshes at their authored sizes. Account for off-centre NMF origins
        // when placing the end faces against each other on a straight demonstration span.
        float start = -(a.Extent.Z + b.Extent.Z) / 2f, seam = start + a.Extent.Z, end = -start;
        primary = primary with { Position = new(0, deckY, start - a.Min.Z) };
        secondary = secondary with { Position = new(0, deckY, seam - b.Min.Z) };
        var models = new List<NativeAssetModel> { primary, secondary };

        if (BridgeRailingOffsets() is {} offsets)
        {
            var primarySide = Mesh("PRIMARY_MODEL_SIDE", "bridge-primary-side");
            var secondarySide = Mesh("SECONDARY_MODEL_SIDE", "bridge-secondary-side");
            float[] sides = [(float)offsets.Left, (float)offsets.Right];
            for (int i = 0; i < sides.Length; i++)
            {
                float x = sides[i];
                models.Add(primarySide with { Id = primarySide.Id + "-" + i, Position = primary.Position with { X = x } });
                models.Add(secondarySide with { Id = secondarySide.Id + "-" + i, Position = secondary.Position with { X = x } });
            }
        }

        // Place piers at the ends and the join. Keep their authored size whenever
        // possible; a short replacement pier can stretch down to the river bed.
        float scaleY = Math.Max(1f, (pierTop - waterbed) / pier.Extent.Y);
        float pierY = pierTop - pier.Max.Y * scaleY;
        float[] stations = [start, seam, end];
        for (int i = 0; i < stations.Length; i++)
            models.Add(pillar with { Id = pillar.Id + "-" + i, Position = new(0, pierY, stations[i]),
                AxisScale = new(1, scaleY, 1) });
        return new(models, BridgeWater: true);
    }

    Bounds3 BridgeBounds(string path)
    {
        if (bridgeBounds.TryGetValue(path, out var cached)) return cached;
        var bounds = NmfReader.Read(path).Bounds;
        if (bounds.IsEmpty || !float.IsFinite(bounds.Extent.Length()))
            throw new IOException("Bridge model needs finite bounds: " + Path.GetFileName(path));
        return bridgeBounds[path] = bounds;
    }
}
