using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed record RailBridgeTypeEntry(string Id, string Name, string Folder, string DefinitionFile,
    string DefinitionText, string BridgeType, IReadOnlyList<string> CompatibleRailClasses, double? MaxSpeedKmh,
    IReadOnlyDictionary<string, string> Models, IReadOnlyDictionary<string, string> Materials,
    IReadOnlyDictionary<string, string?> RequiredTokens, IReadOnlyDictionary<string, string?> EditorDefaults,
    string? PreviewPath, string? IconPath, string ConstructionRecipe);

internal sealed record RailBridgeTypeMatch(RailBridgeTypeEntry? Entry, string Status, string Note);

// Launcher-only type metadata. Definitions continue to own their local asset files.
internal static class RailBridgeTypeLibrary
{
    static readonly ConcurrentDictionary<(string Path, long Size, long Stamp), string> hashes = new();
    static readonly ConcurrentDictionary<(string OriginalHash, double Scale), string> widthHashes = new();
    static readonly Regex Marker = new(@"(?m)^[\t ]*#[\t ]*LAUNCHER_RAIL_BRIDGE_TYPE[\t ]+([A-Za-z0-9_-]+)[\t ]*\r?$");

    internal static IReadOnlyList<RailBridgeTypeEntry> Read(string runtimeRoot)
    {
        string root = Configuration.Within(runtimeRoot, "vfx/infrastructure/content/rail_bridges");
        string path = Configuration.Within(root, "bridges.json");
        if (!File.Exists(path)) return [];
        using var document = JsonDocument.Parse(RoadText.BoundedText(path), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (!document.RootElement.TryGetProperty("bridges", out var entries) || entries.ValueKind != JsonValueKind.Array)
            throw new IOException("Rail bridge catalogue needs a bridges array.");
        var result = new List<RailBridgeTypeEntry>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in entries.EnumerateArray())
        {
            string id = Required(item, "directory");
            if (!Regex.IsMatch(id, @"\A[A-Za-z0-9_-]+\z") || !ids.Add(id)) throw new IOException("Invalid or repeated rail bridge type: " + id);
            string folder = Configuration.Within(root, id);
            string template = Configuration.Within(folder, Required(item, "definition_template"));
            string text = RoadText.BoundedText(template);
            string alignment = Required(item, "bridge_type").ToLowerInvariant();
            if (alignment is not ("straight" or "curved")) throw new IOException("Rail bridge type must be straight or curved: " + id);
            var required = Tokens(item, "requiredToken");
            foreach (var (key, value) in required)
            {
                text = BridgeStructure.Remove(text, key);
                if (value != null) text = Append(text, key, value);
            }
            // Alignment belongs to the selected type, rather than the old local definition.
            text = BridgeStructure.Remove(text, "CURVED_ALIGNMENT");
            if (alignment == "curved") text = Append(text, "CURVED_ALIGNMENT", "");
            var models = new Dictionary<string, string>(StringComparer.Ordinal);
            var materials = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string key in BridgeStructure.ModelTokens)
            {
                string? relative = RoadText.Get(text, key);
                if (string.IsNullOrWhiteSpace(relative)) continue;
                models.Add(key, Configuration.Within(folder, relative));
                string materialKey = key.Replace("MODEL", "MATERIAL", StringComparison.Ordinal);
                string? material = RoadText.Get(text, materialKey);
                if (string.IsNullOrWhiteSpace(material)) throw new IOException("Rail bridge type is missing " + materialKey + ": " + id);
                materials.Add(materialKey, Configuration.Within(folder, material));
            }
            foreach (string key in new[] { "PRIMARY_MODEL", "SECONDARY_MODEL", "PILLAR_MODEL" })
                if (!models.ContainsKey(key)) throw new IOException("Rail bridge type is missing " + key + ": " + id);
            foreach (string asset in models.Values.Concat(materials.Values))
                if (!File.Exists(asset)) throw new IOException("Rail bridge type asset unavailable: " + asset);
            string? icon = Optional(item, "source_icon");
            string? preview = Optional(item, "preview") ?? icon;
            required["CURVED_ALIGNMENT"] = alignment == "curved" ? "" : null;
            var compatibleClasses = new List<string>();
            if (item.TryGetProperty("compatible_rail_classes", out var compatible) && compatible.ValueKind != JsonValueKind.Null) {
                if (compatible.ValueKind != JsonValueKind.Array) throw new IOException("compatible_rail_classes must be an array: " + id);
                foreach (var value in compatible.EnumerateArray()) {
                    string? classId = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                    if (classId == null || !Regex.IsMatch(classId, @"\A[A-Za-z0-9_]+\z"))
                        throw new IOException("Invalid compatible rail class identity: " + id);
                    if (!compatibleClasses.Contains(classId, StringComparer.OrdinalIgnoreCase)) compatibleClasses.Add(classId);
                }
            }
            result.Add(new(id, Required(item, "name"), folder, template, text, alignment, compatibleClasses, Limit(item, "max_speed_kmh"),
                models, materials, required, Tokens(item, "editor_defaults"),
                string.IsNullOrWhiteSpace(preview) ? null : Configuration.Within(folder, preview),
                string.IsNullOrWhiteSpace(icon) ? null : Configuration.Within(folder, icon),
                string.Concat(RoadCatalogue.Phases(item).Select(phase => phase.Write("\n")))));
        }
        return result;
    }

    internal static RailBridgeTypeMatch Match(string runtimeRoot, DefinitionDraft draft)
    {
        if (draft.Family != "rail_bridges") return new(null, "NotRailBridge", "This definition is not a rail bridge.");
        try
        {
            var entries = Read(runtimeRoot);
            if (entries.Count == 0) return new(null, "MissingCatalogue", "Rail bridge type catalogue is unavailable; showing local definition details.");
            var markers = Marker.Matches(draft.Text).Select(m => m.Groups[1].Value).ToArray();
            if (markers.Length > 1) return new(null, "Ambiguous", "The definition contains repeated rail bridge type identities.");
            double? widthScale = RailBridgeWidth.RecordedScale(draft.Text);
            if (widthScale != null && markers.Length != 1)
                return new(null, "Local", "Width-scaled local models have no unambiguous catalogue type identity.");
            var duplicate = InfrastructureDefinitions.Directives(draft.Text)
                .Where(d => BridgeStructure.ModelTokens.Contains(d.Key.TrimStart('$'), StringComparer.Ordinal))
                .GroupBy(d => d.Key).FirstOrDefault(group => group.Count() > 1);
            if (duplicate != null) return new(null, "Ambiguous", "The definition contains repeated structural model references: " + duplicate.Key);
            var localHashes = new Dictionary<string, string>(StringComparer.Ordinal);
            bool StructureMatches(RailBridgeTypeEntry entry)
            {
                foreach (string key in BridgeStructure.ModelTokens)
                {
                    string? local = draft.Get(key);
                    if (!entry.Models.TryGetValue(key, out string? expected))
                    { if (!string.IsNullOrWhiteSpace(local)) return false; else continue; }
                    if (string.IsNullOrWhiteSpace(local)) return false;
                    try
                    {
                        if (!localHashes.TryGetValue(key, out string? actual))
                        {
                            byte[]? staged = draft.BridgeModels.GetValueOrDefault(key) ?? draft.LayoutAssets.GetValueOrDefault(local) ?? draft.ImportedAssets.GetValueOrDefault(local);
                            localHashes[key] = actual = staged != null ? Convert.ToHexString(SHA256.HashData(staged)) : Hash(Configuration.Within(draft.AssetFolder, local));
                        }
                        string expectedHash = Hash(expected);
                        if (widthScale is { } scale)
                            expectedHash = widthHashes.GetOrAdd((expectedHash, scale), _ =>
                                Convert.ToHexString(SHA256.HashData(RailBridgeWidth.ScaleModel(File.ReadAllBytes(expected), scale, expected))));
                        if (!actual.Equals(expectedHash, StringComparison.Ordinal)) return false;
                    }
                    catch (Exception ex) when (Unavailable(ex)) { return false; }
                }
                return true;
            }
            if (markers.Length == 1)
            {
                var explicitType = entries.SingleOrDefault(e => e.Id.Equals(markers[0], StringComparison.OrdinalIgnoreCase));
                if (explicitType == null) return new(null, "UnknownType", "The recorded rail bridge type is not in this catalogue.");
                return StructureMatches(explicitType) ? new(explicitType, "Explicit", "Type identity confirmed by local structural model contents.") :
                    new(null, "ModifiedLocal", "Local structural models differ from the recorded type; showing local definition details.");
            }
            var matches = entries.Where(StructureMatches).ToArray();
            if (matches.Length == 1) return new(matches[0], "StructuralMatch", "Type identified by all local structural model contents.");
            return matches.Length == 0 ? new(null, "Local", "No catalogue type matches the local structural models.") :
                new(null, "Ambiguous", "Several catalogue types share these structural models; showing local definition details.");
        }
        catch (Exception ex) when (Unavailable(ex)) { return new(null, "Unavailable", "Rail bridge type details unavailable: " + ex.Message); }
    }

    static string Hash(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length > 256L * 1024 * 1024) throw new IOException("Structural asset unavailable or too large: " + path);
        return hashes.GetOrAdd((file.FullName, file.Length, file.LastWriteTimeUtc.Ticks), _ =>
        { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)); });
    }
    static Dictionary<string, string?> Tokens(JsonElement item, string property)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (!item.TryGetProperty(property, out var tokens)) return values;
        if (tokens.ValueKind != JsonValueKind.Object) throw new IOException("Rail bridge " + property + " must be an object.");
        foreach (var token in tokens.EnumerateObject())
        {
            string key = token.Name.TrimStart('$');
            if (!Regex.IsMatch(key, @"\A[A-Z][A-Z0-9_]*\z")) throw new IOException("Invalid rail bridge token: " + token.Name);
            string? value = token.Value.ValueKind switch { JsonValueKind.True => "", JsonValueKind.False or JsonValueKind.Null => null,
                JsonValueKind.String => token.Value.GetString(), JsonValueKind.Number => token.Value.GetRawText(), _ => throw new IOException("Invalid rail bridge token value: " + token.Name) };
            if (value?.IndexOfAny(['\r', '\n', '\0']) >= 0) throw new IOException("Invalid multiline rail bridge token: " + token.Name);
            if (!values.TryAdd(key, value)) throw new IOException("Repeated rail bridge token: " + key);
        }
        return values;
    }
    static string Append(string text, string key, string value)
    { string nl = text.Contains("\r\n") ? "\r\n" : "\n"; return text + (text.EndsWith('\n') ? "" : nl) + "$" + key + (value.Length == 0 ? "" : " " + value) + nl; }
    static string? Optional(JsonElement item, string key) => item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    static string Required(JsonElement item, string key) => Optional(item, key) is { Length: > 0 } value ? value : throw new IOException("Rail bridge catalogue is missing " + key);
    static double? Limit(JsonElement item, string key)
    {
        if (!item.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out double number) || !double.IsFinite(number) || number <= 0)
            throw new IOException("Invalid rail bridge " + key);
        return number;
    }
    static bool Unavailable(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException or JsonException or OverflowException;
}
