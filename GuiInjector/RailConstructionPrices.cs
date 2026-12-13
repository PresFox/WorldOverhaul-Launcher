using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed record RailPriceProfile(string Class, string Form, string Power, string Source, IReadOnlyList<RoadPhase> Phases);
internal sealed record RailBridgePriceProfile(string Id, string Name, string Alignment,
    IReadOnlyList<string> CompatibleRailClasses,
    IReadOnlyDictionary<string, string> ModelNames, IReadOnlyDictionary<string, string> ModelHashes,
    IReadOnlyList<RoadPhase> Phases);

// Authored fallback prices are a snapshot of installed rail definitions and the approved eight-type
// rail-bridge catalogue. The runtime's catalogue wins whenever it supplies a matching type.
internal static class RailConstructionPrices
{
    static readonly Lazy<(IReadOnlyList<RailPriceProfile> Rails,IReadOnlyList<RailBridgePriceProfile> Bridges)> Profiles = new(Read);
    static readonly Regex TypeMarker = new(@"(?m)^[ \t]*#[ \t]*LAUNCHER_RAIL_BRIDGE_TYPE[ \t]+(?<id>[A-Za-z0-9_-]+)[ \t]*\r?$");
    static readonly string[] ModelKeys = ["PRIMARY_MODEL", "SECONDARY_MODEL", "PILLAR_MODEL"];

    internal static IReadOnlyList<RailPriceProfile> Rails => Profiles.Value.Rails;
    internal static IReadOnlyList<RailBridgePriceProfile> Bridges => Profiles.Value.Bridges;

    static (IReadOnlyList<RailPriceProfile> Rails, IReadOnlyList<RailBridgePriceProfile> Bridges) Read()
    {
        using Stream stream = typeof(RailConstructionPrices).Assembly.GetManifestResourceStream("RailConstructionPrices.json")
            ?? throw new IOException("The launcher rail construction price catalogue is not embedded.");
        using var document = JsonDocument.Parse(stream);
        JsonElement root = document.RootElement;
        if (root.GetProperty("schema_version").GetInt32() != 1)
            throw new IOException("Unsupported launcher rail construction price catalogue version.");
        var railEntries = new List<RailPriceProfile>();
        foreach (var item in root.GetProperty("rail_recipes").EnumerateArray())
        {
            var phases = RoadCatalogue.Phases(item);
            if (phases.Count == 0) throw new IOException("Rail construction price source has no phases: " + item.GetProperty("source").GetString());
            railEntries.Add(new(item.GetProperty("class").GetString()!, item.GetProperty("form").GetString()!,
                item.GetProperty("power").GetString()!, item.GetProperty("source").GetString()!, phases));
        }
        var bridgeEntries = new List<RailBridgePriceProfile>();
        foreach (var item in root.GetProperty("bridge_types").EnumerateArray())
        {
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
            var models = item.GetProperty("models");
            foreach (string key in ModelKeys)
            {
                var model = models.GetProperty(key);
                names.Add(key, model.GetProperty("name").GetString()!);
                string hash = model.GetProperty("sha256").GetString()!.ToUpperInvariant();
                if (!Regex.IsMatch(hash, @"\A[0-9A-F]{64}\z")) throw new IOException("Invalid rail bridge model fingerprint.");
                hashes.Add(key, hash);
            }
            var phases = RoadCatalogue.Phases(item);
            if (phases.Count == 0) throw new IOException("Rail bridge fallback type has no construction phases: " + item.GetProperty("id").GetString());
            bridgeEntries.Add(new(item.GetProperty("id").GetString()!, item.GetProperty("name").GetString()!,
                item.GetProperty("alignment").GetString()!, item.GetProperty("compatible").EnumerateArray().Select(value => value.GetString()!).ToArray(),
                names, hashes, phases));
        }
        return (railEntries, bridgeEntries);
    }

    internal static RailBridgePriceProfile? MatchBridge(DefinitionDraft draft)
    {
        var entries = Bridges;
        var markers = TypeMarker.Matches(draft.Text);
        if (markers.Count > 1) throw new IOException("The rail bridge has repeated type markers.");
        if (markers.Count == 1)
            return entries.SingleOrDefault(entry => entry.Id.Equals(markers[0].Groups["id"].Value, StringComparison.OrdinalIgnoreCase))
                ?? throw new IOException("The selected rail bridge type is not in the launcher price catalogue.");

        // Narrow-gauge decks are narrower copies of the basic and curved
        // structures. They have their own conversion groups and file names.
        string? group = draft.Get("CONVERSION_GROUP");
        if (group is "narrow_gauge_bridge_basic" or "narrow_gauge_bridge_curved")
            return entries.Single(entry => entry.Id == (group.EndsWith("_curved",StringComparison.Ordinal)
                ? "rail_bridge_curved" : "rail_bridge"));

        // Prefer an exact three-model byte fingerprint. This also recognizes fixed installed types
        // which predate launcher type markers. A complete unscaled filename tuple is a secondary
        // identity for width-derived copies whose authored provenance was retained elsewhere.
        var hashes = new Dictionary<string, string>();
        try {
            foreach (string key in ModelKeys)
                hashes[key] = Convert.ToHexString(SHA256.HashData(ModelBytes(draft, key)));
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) {
            hashes.Clear();
        }
        var candidates = entries.Where(entry => ModelKeys.All(k => hashes.GetValueOrDefault(k) == entry.ModelHashes[k])).ToArray();
        if (candidates.Length == 1) return candidates[0];
        if (candidates.Length > 1) throw new IOException("Several approved rail bridge prices match these structural models.");
        candidates = entries.Where(entry => MatchesNames(draft, entry)).ToArray();
        if (candidates.Length == 1) return candidates[0];
        if (candidates.Length > 1) throw new IOException("Several approved rail bridge prices match these model names.");
        // Local imports can change filenames and mesh bytes while retaining
        // the installed conversion group. Use that identity only as a last resort.
        string? groupType = group switch {
            "bridge_basic" => "rail_bridge", "bridge_curved" => "rail_bridge_curved",
            "bridge_steel" => "rail_bridge_metro_new1", "bridge_concrete" => "rail_bridge_metro_new2",
            "maglev_bridge_basic" => "rail_bridge_maglev_basic", "monorail_bridge" => "rail_bridge_monorail",
            "rail_bridge_stone" or "rail_bridge_wood" => group, _ => null
        };
        return entries.SingleOrDefault(entry => entry.Id == groupType);
    }

    static bool MatchesNames(DefinitionDraft draft, RailBridgePriceProfile entry)
    {
        try
        {
            foreach (string key in ModelKeys)
                if (!string.Equals(Path.GetFileName(draft.Get(key)), entry.ModelNames[key], StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }
        catch (ArgumentException) { return false; }
    }

    static byte[] ModelBytes(DefinitionDraft draft, string key)
    {
        if (draft.Get(key) is not { Length: > 0 } path) throw new IOException("Missing " + key + ".");
        if (draft.BridgeModels.TryGetValue(key, out byte[]? bridge)) return bridge;
        if (draft.LayoutAssets.TryGetValue(path, out byte[]? layout)) return layout;
        if (draft.ImportedAssets.TryGetValue(path, out byte[]? imported)) return imported;
        string file = Configuration.Within(draft.AssetFolder, path);
        var info = new FileInfo(file);
        if (!info.Exists || info.Length > 64L * 1024 * 1024) throw new IOException("Missing or oversized bridge model: " + file);
        return File.ReadAllBytes(file);
    }
}
