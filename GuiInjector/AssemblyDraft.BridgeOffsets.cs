using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal sealed partial class AssemblyDraft
{
    const string DeckOffset = "DECK_VERTICAL_OFFSET", SurfaceOffset = "SURFACE_VERTICAL_OFFSET", SideOffsets = "SIDE_OFFSETS";
    string BridgeTemplate => Encoding.UTF8.GetString(OriginalFiles[Data["definition_template"]!.GetValue<string>()]).TrimStart('\uFEFF');
    JsonObject BridgeTokens => Data["requiredToken"]!.AsObject();
    JsonObject OriginalBridgeTokens => original["requiredToken"]!.AsObject();

    internal double? BridgeVerticalOffset(string key) => VerticalOffset(BridgeTokens, key);

    double? VerticalOffset(JsonObject tokens, string key)
    {
        if (key is not (DeckOffset or SurfaceOffset) && !(Catalogue.Family == "rail_bridges" && key == "TRACK_VERTICAL_OFFSET")) throw new ArgumentOutOfRangeException(nameof(key));
        string? text = AssemblySpecialParts.EffectiveToken(tokens, key, BridgeTemplate);
        if (string.IsNullOrWhiteSpace(text)) return key == SurfaceOffset ? 0d : null;
        if (!DefinitionFieldContract.ValidNumber(key, text)) throw new InvalidDataException("Invalid bridge offset in $" + key + ".");
        return RoadText.Numeric(text);
    }

    internal void SetBridgeVerticalOffset(string key, double? value)
    {
        double? initial = VerticalOffset(OriginalBridgeTokens, key);
        if (value is {} n && (!double.IsFinite(n) || Math.Abs(n) > float.MaxValue))
            throw new InvalidDataException("Enter a finite distance in metres.");
        if (value == null && initial != null)
            throw new InvalidDataException("Enter a distance in metres, including zero.");
        SetBridgeToken(key, JsonValue.Create(value), value == initial);
    }

    // Both sides use one authored pair of model-relative X translations. An empty
    // template field uses the same native reference or mesh bounds as the chooser.
    internal (double Left, double Right)? BridgeRailingOffsets() => RailingOffsets(BridgeTokens);

    (double Left, double Right)? RailingOffsets(JsonObject offsetTokens)
    {
        string template = BridgeTemplate;
        string? Effective(string key) => AssemblySpecialParts.EffectiveToken(BridgeTokens, key, template);
        if (Effective("ALLOW_MERGE") == null || Effective("PRIMARY_MODEL_SIDE") is not { Length: > 0 } side)
            return null;
        string? offsets = AssemblySpecialParts.EffectiveToken(offsetTokens, SideOffsets, template);
        if (string.IsNullOrWhiteSpace(offsets))
        {
            string primary = Resolve(Effective("PRIMARY_MODEL") ?? throw new InvalidDataException("Missing primary deck model."));
            offsets = BridgePresetCatalogue.SideOffsets(bridgeNativeDefinitions ??= BridgePresetCatalogue.NativeDefinitions(Catalogue.RuntimeRoot),
                primary, Resolve(side), BridgeBounds(primary));
        }
        string[] pair = BridgeStructure.ScaleOffsets(offsets, 1).Split(' ');
        return (RoadText.Numeric(pair[0]), RoadText.Numeric(pair[1]));
    }

    internal void SetBridgeRailingOffsets(double left, double right)
    {
        var initial = RailingOffsets(OriginalBridgeTokens) ?? throw new InvalidDataException("This bridge has no deck railings.");
        string pair = BridgeStructure.ScaleOffsets(string.Create(CultureInfo.InvariantCulture, $"{left:R} {right:R}"), 1);
        SetBridgeToken(SideOffsets, JsonValue.Create(pair), initial == (left, right));
    }

    void SetBridgeToken(string key, JsonNode? value, bool restoreOriginal)
    {
        string jsonKey = AssemblySpecialParts.TokenKey(OriginalBridgeTokens, key);
        if (!restoreOriginal) BridgeTokens[jsonKey] = value;
        else if (OriginalBridgeTokens.ContainsKey(jsonKey)) BridgeTokens[jsonKey] = OriginalBridgeTokens[jsonKey]?.DeepClone();
        else BridgeTokens.Remove(jsonKey);
    }
}
