using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal sealed record RailBridgeWidthInfo(double WidthMetres, double PrimaryWidthMetres,
    double SecondaryWidthMetres, string WidthModelKey);

// Rendered deck width is the model's X extent: native structure records use X scale 1.
// MESH_WIDTH_FACTOR controls the planner footprint and must not be used as a mesh scale.
internal static class RailBridgeWidth
{
    static readonly string[] ModelKeys = ["PRIMARY_MODEL", "SECONDARY_MODEL", "PILLAR_MODEL"];
    static readonly Regex ScaleMarker = new(@"(?m)^[ \t]*#[ \t]*LAUNCHER_RAIL_BRIDGE_WIDTH_SCALE\b[^\r\n]*(?:\r*\n|\r+|$)");
    static readonly Regex TypeMarker = new(@"(?m)^[ \t]*#[ \t]*LAUNCHER_RAIL_BRIDGE_TYPE\b[^\r\n]*(?:\r*\n|\r+|$)");

    internal static RailBridgeWidthInfo Read(DefinitionDraft draft)
    {
        RequireBridge(draft);
        double primary = Width(Bytes(draft, "PRIMARY_MODEL"), "PRIMARY_MODEL");
        double secondary = Width(Bytes(draft, "SECONDARY_MODEL"), "SECONDARY_MODEL");
        bool curved = InfrastructureDefinitions.Directives(draft.Text).Any(d => d.Key == "$CURVED_ALIGNMENT");
        return new(curved ? secondary : primary, primary, secondary, curved ? "SECONDARY_MODEL" : "PRIMARY_MODEL");
    }

    internal static void Set(DefinitionDraft draft, double widthMetres)
    {
        RequireBridge(draft);
        if (!double.IsFinite(widthMetres) || widthMetres <= 0) throw new IOException("Bridge width must be a positive finite number.");
        if (RailBridgeClearance.Calculate(draft).WidthError(widthMetres) is {} widthError)
            throw new IOException(widthError);
        var current = Read(draft);
        if (Math.Abs(current.WidthMetres - widthMetres) < 0.000001) return;
        string runtime = Directory.GetParent(draft.Root)!.Parent!.FullName;
        var match = RailBridgeTypeLibrary.Match(runtime, draft);
        var type = match.Entry;
        string? priceType = type?.Id ?? RailConstructionPrices.MatchBridge(draft)?.Id;
        var originals = ModelKeys.ToDictionary(key => key, key => type != null ? File.ReadAllBytes(type.Models[key]) : Bytes(draft, key));
        double baseline = Width(originals[current.WidthModelKey], current.WidthModelKey);
        double factor = widthMetres / baseline;
        var scaled = originals.ToDictionary(pair => pair.Key, pair => ScaleModel(pair.Value, factor, pair.Key));
        double actual = Width(scaled[current.WidthModelKey], current.WidthModelKey);
        if (Math.Abs(actual - widthMetres) > Math.Max(0.00001, widthMetres * 0.00001))
            throw new IOException("Resized bridge width differs from the requested value.");
        // Stage complete replacement bytes first. No catalogue or installed files are written.
        var assets = new Dictionary<string, byte[]>(draft.LayoutAssets, StringComparer.OrdinalIgnoreCase);
        var imported = new Dictionary<string, byte[]>(draft.ImportedAssets, StringComparer.OrdinalIgnoreCase);
        var overrides = new Dictionary<string, byte[]>(draft.BridgeModels);
        string next = RailBridgeWidthCosts.Resize(draft.Text, current.WidthMetres, widthMetres);
        foreach (var (key, bytes) in scaled)
        {
            string alias = "rbtype_" + Convert.ToHexString(SHA256.HashData(bytes))[..24].ToLowerInvariant() + ".nmf";
            void Check(byte[]? existing) { if (existing != null && !existing.AsSpan().SequenceEqual(bytes)) throw new IOException("Conflicting local width asset: " + alias); }
            Check(assets.GetValueOrDefault(alias)); Check(imported.GetValueOrDefault(alias));
            string installed = Configuration.Within(draft.AssetFolder, alias);
            if (File.Exists(installed)) Check(File.ReadAllBytes(installed));
            assets[alias] = bytes; imported[alias] = bytes; overrides.Remove(key);
            next = BridgeStructure.Remove(next, key);
            next = Append(next, "$" + key + " " + alias, draft.Newline);
        }
        next = ScaleMarker.Replace(next, "");
        next = TypeMarker.Replace(next, "");
        if (priceType != null)
            next = Append(next, "# LAUNCHER_RAIL_BRIDGE_TYPE " + priceType, draft.Newline);
        if (type != null)
        {
            next = Append(next, "# LAUNCHER_RAIL_BRIDGE_WIDTH_SCALE " + factor.ToString("R", CultureInfo.InvariantCulture), draft.Newline);
        }
        RailBridgeTypeApplication.PruneDetachedAssets(draft, next, assets, imported);
        draft.LayoutAssets = assets; draft.ImportedAssets = imported; draft.BridgeModels = overrides;
        draft.Text = next;
    }

    // A marker is only a transformation instruction; matching still compares every output byte.
    internal static double? RecordedScale(string text)
    {
        var matches = ScaleMarker.Matches(text);
        if (matches.Count == 0) return null;
        if (matches.Count != 1) throw new IOException("Repeated bridge width scale metadata.");
        string value = Regex.Replace(matches[0].Value.Trim(), @"^#[ \t]*LAUNCHER_RAIL_BRIDGE_WIDTH_SCALE[ \t]+", "");
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double factor) || !double.IsFinite(factor) || factor <= 0)
            throw new IOException("Invalid bridge width scale metadata.");
        return factor;
    }

    internal static byte[] ScaleModel(byte[] source, double factor, string name) => NmfReader.ScaleStaticWidth(source, factor, name);
    static byte[] Bytes(DefinitionDraft draft, string key)
    {
        string relative = draft.Get(key) ?? throw new IOException("Bridge is missing " + key);
        if (draft.BridgeModels.TryGetValue(key, out var overridden)) return overridden;
        if (draft.LayoutAssets.TryGetValue(relative, out var staged)) return staged;
        if (draft.ImportedAssets.TryGetValue(relative, out var imported)) return imported;
        string path = Configuration.Within(draft.AssetFolder, relative);
        if (new FileInfo(path).Length > NmfReader.MaxFileBytes) throw new IOException("Bridge model exceeds 64 MiB.");
        return File.ReadAllBytes(path);
    }
    static double Width(byte[] bytes, string name)
    {
        var model = NmfReader.Read(bytes, name);
        double width = model.Bounds.Extent.X;
        if (model.Bounds.IsEmpty || !double.IsFinite(width) || width <= 0) throw new IOException("Bridge model has no positive deck cross-section width: " + name);
        return width;
    }
    static void RequireBridge(DefinitionDraft draft) { if (draft.Family != "rail_bridges") throw new IOException("Deck width belongs to rail bridges."); }
    static string Append(string text, string line, string newline) => text + (text.EndsWith('\n') ? "" : newline) + line + newline;
}
