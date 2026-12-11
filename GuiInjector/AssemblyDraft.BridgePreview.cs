using System.Runtime.InteropServices;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Viewport;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal sealed partial class AssemblyDraft
{
    readonly Dictionary<string, Bounds3> bridgeBounds = new(StringComparer.OrdinalIgnoreCase);
    InfrastructureDefinition[]? bridgeNativeDefinitions;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint GetPrivateProfileIntW(string section, string key, int fallback, string file);

    internal bool BridgeCurvedAlignment =>
        AssemblySpecialParts.EffectiveToken(BridgeTokens, "CURVED_ALIGNMENT", BridgeTemplate) != null;

    internal NativeAssetScene BridgeScene(string era)
    {
        if (Catalogue.Family == "rail_bridges") return RailBridgeScene(era);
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

        var models = new List<NativeAssetModel> { primary, secondary, pillar };
        float[] sideOffsets = [];
        if (BridgeRailingOffsets() is {} offsets)
        {
            models.Add(Mesh("PRIMARY_MODEL_SIDE", "bridge-primary-side"));
            models.Add(Mesh("SECONDARY_MODEL_SIDE", "bridge-secondary-side"));
            sideOffsets = [(float)offsets.Left, (float)offsets.Right];
        }

        float? Number(string key)
        {
            if (Effective(key) is not { Length: > 0 } value) return null;
            if (!DefinitionFieldContract.ValidNumber(key, value))
                throw new InvalidDataException("Invalid bridge setting in $" + key + ".");
            return (float)RoadText.Numeric(value);
        }

        bool curved = Effective("CURVED_ALIGNMENT") != null;
        float? spacing = Number("PILLAR_SPACING");
        float? distance = Number("PILLAR_DISTANCE");
        float? clearance = Number("PILLAR_END_CLEARANCE");
        float surfaceOffset = (float)(BridgeVerticalOffset("SURFACE_VERTICAL_OFFSET") ?? 0);
        float SupportSpan(float? authored, float fallback) => authored is > .1f ? authored.Value : fallback;
        float straightBay = SupportSpan(spacing, a.Extent.Z);
        string builderSettings = Configuration.Within(Catalogue.RuntimeRoot, "config/infrastructure/builder_constants.ini");
        string? sampleValue = File.Exists(builderSettings)
            ? RoadText.Get(RoadText.BoundedText(builderSettings), "ROAD_STRUCTURE_SAMPLE_DISTANCE") : null;
        float sampleDistance = DefinitionFieldContract.ValidNumber("SAMPLE_DISTANCE", sampleValue)
            ? (float)RoadText.Numeric(sampleValue!) : 4f;
        // The native planner uses explicit pillar distance first. Without it,
        // curves use the road cadence of five samples; straight spans use bays.
        float cadence = SupportSpan(distance, curved ? 5f * sampleDistance : straightBay);
        float endClearance = clearance ?? (curved ? 0f : 10f);
        float supportLength = 3.35f * cadence + 2f * endClearance;
        float length = curved ? Math.Max(6.35f * b.Extent.Z, supportLength)
            : (Math.Max(3f, MathF.Ceiling(supportLength / straightBay)) + .35f) * straightBay;
        float deckBottom = curved ? b.Min.Y : Math.Min(a.Min.Y, b.Min.Y);
        float bankElevation = Math.Clamp(6f - deckBottom + surfaceOffset, 8f, 128f);
        string renderSettings = Configuration.Within(Catalogue.RuntimeRoot, "config/infrastructure/rendering.ini");
        bool smooth = GetPrivateProfileIntW("bridges", "smooth_curves", 1, renderSettings) != 0;
        var specimen = new NativeViewerBridgeSpecimen(Math.Clamp(length / 2, 3f, 400f), bankElevation, curved, smooth, spacing, distance, clearance,
            (float?)BridgeVerticalOffset("DECK_VERTICAL_OFFSET"), sideOffsets, Number("BRIDGE_MINIMUM_RADIUS"), surfaceOffset);
        return new(models, Bridge: specimen);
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
