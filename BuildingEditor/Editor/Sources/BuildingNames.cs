using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Sources;

/// <summary>Reads the installed game text tables on demand. The catalogue ID stays independent of its labels.</summary>
internal sealed class BuildingNames
{
    readonly string _media;
    readonly ConcurrentDictionary<string, Lazy<Dictionary<int, string>>> _tables = new();
    public string[] Languages { get; }
    public string[] Defaults { get; }

    public BuildingNames(string gameRoot)
    {
        _media = GameRoot.MediaRoot(gameRoot);
        Languages = Directory.Exists(_media)
            ? Directory.EnumerateFiles(_media, "soviet*.btf")
                .Select(file => Path.GetFileNameWithoutExtension(file)["soviet".Length..])
                .Where(id => id.Length > 0 && !id.Equals("Comments", StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase).ToArray()
            : [];
        var current = GameLanguage(gameRoot);
        Defaults = Languages.Where(id => id.Equals(current, StringComparison.OrdinalIgnoreCase) ||
            id.Equals("English", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(id => id.Equals(current, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    public static string Label(string id) => id switch
    {
        "Chinese" => "Simplified Chinese",
        "ChineseTraditional" => "Traditional Chinese",
        "PortugueseBrazil" => "Brazilian Portuguese",
        _ => id,
    };

    string GameLanguage(string gameRoot)
    {
        static string ReadField(string path, string pattern)
        {
            try
            {
                if (!File.Exists(path)) return "";
                var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                foreach (var line in File.ReadLines(path).Take(1000))
                    if (regex.Match(line) is { Success: true } match) return match.Groups[1].Value;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return "";
        }

        string value = ReadField(Path.Combine(_media, "config.ini"), """^\s*\$TEXT\s+LANGUAGE2\s+"?([\w.]+)""");
        if (value.Length > 0 && !value.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            string id = Path.GetFileNameWithoutExtension(value);
            return id.StartsWith("soviet", StringComparison.OrdinalIgnoreCase) ? id[6..] : id;
        }

        // Auto follows Steam's game language. A copied development installation has no app manifest.
        string steam = GameRoot.SteamAppsRoot(gameRoot) is { } apps
            ? ReadField(Path.Combine(apps, "appmanifest_784150.acf"), """^\s*"language"\s+"(\w+)""") : "";
        if (steam.Length == 0) steam = ReadField(Path.Combine(gameRoot, "log.html"), @"\bcurrentlanguage\s+(\w+)");
        return steam.ToLowerInvariant() switch
        {
            "schinese" => "Chinese", "tchinese" => "ChineseTraditional",
            "brazilian" => "PortugueseBrazil", "latam" => "Spanish", _ => steam,
        };
    }

    static readonly Lazy<Dictionary<string, string>> ClassLabels = new(() =>
    {
        var schema = BuildingSchema.Load();
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in schema.Types) labels[type.Token] = type.Label;
        foreach (var subtype in schema.Subtypes)
            labels[subtype.Token] = subtype.Label.Replace("Subtype: ", "", StringComparison.OrdinalIgnoreCase);
        // Keep the game's spelling in the file and use readable names in the browser.
        labels["$TYPE_PASSANGER_STATION"] = "Passenger station";
        labels["$TYPE_RAILDEPO"] = "Rail depot";
        labels["$TYPE_ROADDEPO"] = "Road depot";
        labels["$TYPE_RAIL_TRAFO"] = "Rail transformer";
        labels["$TYPE_ELETRIC_IMPORT"] = "Electricity import";
        labels["$TYPE_ELETRIC_EXPORT"] = "Electricity export";
        labels["$TYPE_DEMOLITON_OFFICE"] = "Demolition office";
        labels["$TYPE_CUSTOMHOUSE"] = "Customs house";
        labels["$SUBTYPE_AIRCUSTOM"] = "Air customs";
        return labels;
    });

    static string ClassLabel(string token)
    {
        if (ClassLabels.Value.TryGetValue(token, out var label) && label.Length > 0) return label;
        // Component and Workshop types can be newer than the embedded schema.
        string value = token[(token.IndexOf('_') + 1)..].Replace('_', ' ').Replace('.', ' ').Trim().ToLowerInvariant();
        return value.Length == 0 ? "" : char.ToUpperInvariant(value[0]) + value[1..];
    }

    // Core's component syntax and its legacy unqualified building directives.
    // Inspect the directive at the start of the line, never comments, paths or names.
    static readonly Regex WorldOverhaulDirective = new(
        @"^\$(?:(?!SUBTYPE_)[a-z][a-z0-9_]{0,62}\.[a-z0-9_.]+|(?:CATEGORY|SUBCATEGORY|SUB_CATEGORY)_[^\s]+|" +
        @"TOOLTIP_STR|DISABLED|RESEARCH_REQUIRED|BUILDING_SCRIPT|RAIL_CLASS|VEHICLE_ROAD|VEHICLE_GRAPH_NODE|VEHICLE_GRAPH_EDGE|" +
        @"WORKER_RENDERING_(?:AREA|LINE)_ANIM_TYPE\s+(?![0-9]+(?:\s|$))[a-z0-9_.]{1,64})(?:\s|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static BuildingLocation ReadIdentity(BuildingLocation location, string? stagedIni = null)
    {
        try
        {
            string path = stagedIni ?? location.IniPath;
            if (new FileInfo(path).Length > BuildingStore.MaxIniBytes) return location;
            string? literal = null, internalName = null;
            var types = new List<string>();
            var subtypes = new List<string>();
            bool worldOverhaul = false;
            int? id = null;
            foreach (var line in File.ReadLines(path))
            {
                var text = line.TrimStart();
                if (!text.StartsWith('$')) continue;
                if (!worldOverhaul) worldOverhaul = WorldOverhaulDirective.IsMatch(text);
                // Only the standalone building directives describe the building. A block's
                // "$TYPE MONORAIL" or "$TYPE WATER" identifies a connection instead.
                bool subtype = BuildingSchema.IsSubtypeToken(text);
                if (subtype || BuildingSchema.IsTypeToken(text))
                {
                    var label = ClassLabel(IniModel.SplitDirectiveLine(text).Name);
                    var group = subtype ? subtypes : types;
                    if (label.Length != 0 && !group.Contains(label)) group.Add(label);
                    continue;
                }
                if (!text.StartsWith("$NAME", StringComparison.OrdinalIgnoreCase) &&
                    !text.StartsWith("$INTERNAL_NAME", StringComparison.OrdinalIgnoreCase)) continue;
                var (key, args, _) = IniModel.SplitDirectiveLine(text);
                if (args.Count == 0) continue;
                string value = string.Join(" ", args).Trim('"').Trim();
                if (value.Length == 0) continue;
                switch (key.ToUpperInvariant())
                {
                    case "$INTERNAL_NAME": internalName ??= value; break;
                    case "$NAME_STR": literal ??= value; break;
                    case "$NAME" when int.TryParse(value, out int number): id ??= number; break;
                }
            }
            return location with
            {
                LiteralName = literal, NameId = id, InternalName = internalName ?? location.InternalName,
                IsWorldOverhaul = worldOverhaul, BuildingTypes = types.ToArray(),
                Classification = string.Join(" / ", new[] { string.Join(", ", types), string.Join(", ", subtypes) }
                    .Where(label => label.Length != 0)),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return location; }
    }

    public BuildingLocation Localize(BuildingLocation location, IReadOnlyList<string> languages)
    {
        if (location.LiteralName != null || location.NameId is not int id) return location;
        var labels = new List<string>();
        foreach (var language in languages)
        {
            var table = _tables.GetOrAdd(language, key => new Lazy<Dictionary<int, string>>(() => ReadTable(key)));
            if (table.Value.TryGetValue(id, out var label) && !labels.Contains(label))
                labels.Add(label);
        }
        return labels.Count == 0 ? location : location with { Translations = labels.ToArray() };
    }

    Dictionary<int, string> ReadTable(string language)
    {
        var labels = new Dictionary<int, string>();
        if (!Languages.Contains(language, StringComparer.OrdinalIgnoreCase)) return labels;
        try
        {
            var file = Path.Combine(_media, $"soviet{language}.btf");
            if (new FileInfo(file).Length is < 12 or > 32 * 1024 * 1024) return labels;
            var data = File.ReadAllBytes(file).AsSpan();
            if (data.Length < 12) return labels;
            // The on-disk records contain a 32-bit ID, 32-bit character offset and 16-bit length.
            int count = BinaryPrimitives.ReadInt32BigEndian(data);
            if (count < 0 || count > (data.Length - 12) / 10) return labels;
            var strings = data[(12 + count * 10)..];
            for (int i = 0; i < count; i++)
            {
                var entry = data[(12 + i * 10)..];
                int id = BinaryPrimitives.ReadInt32BigEndian(entry);
                int offset = BinaryPrimitives.ReadInt32BigEndian(entry[4..]);
                int length = BinaryPrimitives.ReadUInt16BigEndian(entry[8..]);
                if (offset < 0 || offset > strings.Length / 2 - length || length is 0 or > 512) continue;
                string label = Encoding.BigEndianUnicode.GetString(strings.Slice(offset * 2, length * 2)).Trim('\0').Trim();
                if (label.Length != 0) labels[id] = label;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            EditorLog.Write($"Cannot load {language} building names. {ex.Message}");
        }
        return labels;
    }
}
