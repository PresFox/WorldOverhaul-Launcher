using System.Text.Json;
using WorldOverhaul.BuildingEditor.Objects;

namespace WorldOverhaul.BuildingEditor.Document;

/// <summary>One typed argument or block field of a directive.</summary>
public sealed record FieldSpec(string Name, string Type, string? Label, int? Fixed, bool Optional, double? Min, double? Max, string? Ext, string? FixedValue, IReadOnlyList<string>? Options);

/// <summary>One block line: the fields its tokens are read against.</summary>
public sealed record BlockLineSpec(IReadOnlyList<FieldSpec> Fields);

/// <summary>A directive's continuation block: its line specs, whether lines repeat, and the terminator.</summary>
public sealed record BlockSpec(IReadOnlyList<BlockLineSpec> Lines, bool Repeat, string? Terminator, int? Min);

/// <summary>One directive of the schema.</summary>
public sealed record TokenSpec(string Token, string Label, string Category, string? Description, bool Recognized, bool Repeatable,
    IReadOnlyList<FieldSpec> Args, BlockSpec? Block, JsonElement? Spatial, IReadOnlyList<string> Tags, JsonElement? Usage, JsonElement? Code,
    IReadOnlyDictionary<string, double> TypePresence, IReadOnlyList<string> OnlyIn);

public sealed record CategorySpec(string Id, string Label);

public sealed record TypeSpec(string Token, string Label);

public sealed record SubtypeSpec(string Token, string Label, IReadOnlyList<string> ValidFor);

public sealed record TypeRequirements(string Type, string Label, IReadOnlyList<string> Required, IReadOnlyList<string> Typical, IReadOnlyList<string> Occasional,
    IReadOnlyDictionary<string, string> RequiredNotes, IReadOnlyDictionary<string, IReadOnlyList<string>> RequiredAlternatives, IReadOnlyDictionary<string, double> Presence);

public enum EditorMode { Native, WorldOverhaul }

/// <summary>
/// The building.ini token schema and type requirements, loaded from the two JSON files the web
/// tool generated (embedded as resources). A lazy singleton; <see cref="Load"/> throws
/// <see cref="InvalidDataException"/> naming the resource on any problem.
/// </summary>
public sealed class BuildingSchema
{
    const string TokensResource = "building_editor.building_ini_tokens.json";
    const string RequirementsResource = "building_editor.building_ini_requirements.json";

    static BuildingSchema? _instance;
    static readonly object _lock = new();

    public IReadOnlyList<CategorySpec> Categories { get; }
    public IReadOnlyList<string> CategoryOrder { get; }
    public IReadOnlyList<TypeSpec> Types { get; }
    public IReadOnlyList<SubtypeSpec> Subtypes { get; }
    public IReadOnlyDictionary<string, IReadOnlyList<string>> TypeSubtypes { get; }
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Enums { get; }
    public IReadOnlyDictionary<string, TokenSpec> Tokens { get; }
    public IReadOnlyDictionary<string, TypeRequirements> Requirements { get; }
    public IReadOnlyDictionary<string, TypeRequirements> TypeSubtypeRequirements { get; }

    BuildingSchema(IReadOnlyList<CategorySpec> categories, IReadOnlyList<string> categoryOrder,
        IReadOnlyList<TypeSpec> types, IReadOnlyList<SubtypeSpec> subtypes, IReadOnlyDictionary<string, IReadOnlyList<string>> typeSubtypes,
        IReadOnlyDictionary<string, IReadOnlyList<string>> enums, IReadOnlyDictionary<string, TokenSpec> tokens,
        IReadOnlyDictionary<string, TypeRequirements> requirements, IReadOnlyDictionary<string, TypeRequirements> typeSubtypeRequirements)
    {
        Categories = categories;
        CategoryOrder = categoryOrder;
        Types = types;
        Subtypes = subtypes;
        TypeSubtypes = typeSubtypes;
        Enums = enums;
        Tokens = tokens;
        Requirements = requirements;
        TypeSubtypeRequirements = typeSubtypeRequirements;
    }

    public static BuildingSchema Load()
    {
        if (_instance != null) return _instance;
        lock (_lock) { return _instance ??= LoadCore(); }
    }

    public TokenSpec? Token(string name) => Tokens.TryGetValue(name.ToUpperInvariant(), out var token) ? token : null;

    public string? TerminatorOf(string name) => Token(name)?.Block?.Terminator;

    /// <summary>The token's typed <c>spatial</c> block, or null when it has none (or names an
    /// unknown kind).</summary>
    public SpatialSpec? SpatialOf(string name) => SpatialSpec.From(Token(name)?.Spatial);

    /// <summary>The section a directive belongs to: $TYPE_/$SUBTYPE_ always "type", $CATEGORY_
    /// "type" only in WorldOverhaul mode, else the recognised token's category, else "other".</summary>
    public string CategoryOf(string name, EditorMode mode)
    {
        if (IsTypeToken(name) || IsSubtypeToken(name) || (IsCategoryToken(name) && mode == EditorMode.WorldOverhaul)) return "type";
        var token = Token(name);
        return token != null && token.Recognized ? (string.IsNullOrEmpty(token.Category) ? "other" : token.Category) : "other";
    }

    /// <summary>The field's suggestion list: its own Options, else Enums[field.Type], else Enums[field.Name].</summary>
    public IReadOnlyList<string>? FieldOptions(FieldSpec field)
    {
        if (field.Options != null) return field.Options;
        string? key = Enums.ContainsKey(field.Type) ? field.Type : Enums.ContainsKey(field.Name) ? field.Name : null;
        return key != null && Enums.TryGetValue(key, out var list) ? list : null;
    }

    public static bool IsTypeToken(string name) => name.StartsWith("$TYPE_", StringComparison.OrdinalIgnoreCase);
    public static bool IsSubtypeToken(string name) => name.StartsWith("$SUBTYPE_", StringComparison.OrdinalIgnoreCase);
    public static bool IsCategoryToken(string name) =>
        name.StartsWith("$CATEGORY_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("$SUBCATEGORY_", StringComparison.OrdinalIgnoreCase);

    static BuildingSchema LoadCore()
    {
        using var tokensDoc = LoadResource(TokensResource);
        using var reqDoc = LoadResource(RequirementsResource);
        var root = tokensDoc.RootElement;
        var req = reqDoc.RootElement;

        var categories = new List<CategorySpec>();
        if (root.TryGetProperty("categories", out var cats) && cats.ValueKind == JsonValueKind.Array)
            foreach (var c in cats.EnumerateArray())
                categories.Add(new CategorySpec(StrOrEmpty(c, "id"), StrOrEmpty(c, "label")));

        var reqTypes = req.TryGetProperty("types", out var rt) && rt.ValueKind == JsonValueKind.Object ? rt : default;
        var reqSubtypes = req.TryGetProperty("subtypes", out var rs) && rs.ValueKind == JsonValueKind.Object ? rs : default;

        var types = StrArr(root, "types").Select(t => new TypeSpec(t, LabelOf(reqTypes, t))).ToList();
        var subtypes = StrArr(root, "subtypes").Select(s => new SubtypeSpec(s, LabelOf(reqSubtypes, s), StrArr(ElementAt(reqSubtypes, s), "validFor"))).ToList();

        var typeSubtypes = new Dictionary<string, IReadOnlyList<string>>();
        if (root.TryGetProperty("typeSubtypes", out var tsMap) && tsMap.ValueKind == JsonValueKind.Object)
            foreach (var prop in tsMap.EnumerateObject())
                typeSubtypes[prop.Name] = StrArr(prop.Value, "known");

        var enums = new Dictionary<string, IReadOnlyList<string>>();
        if (root.TryGetProperty("enums", out var enumsObj) && enumsObj.ValueKind == JsonValueKind.Object)
            foreach (var prop in enumsObj.EnumerateObject())
                enums[prop.Name] = StrArr(enumsObj, prop.Name);

        var tokens = new Dictionary<string, TokenSpec>();
        if (root.TryGetProperty("tokens", out var tokensObj) && tokensObj.ValueKind == JsonValueKind.Object)
            foreach (var prop in tokensObj.EnumerateObject())
                tokens[prop.Name] = ParseToken(prop.Name, prop.Value);

        var requirements = new Dictionary<string, TypeRequirements>();
        if (reqTypes.ValueKind == JsonValueKind.Object)
            foreach (var prop in reqTypes.EnumerateObject())
                requirements[prop.Name] = ParseTypeRequirements(prop.Name, prop.Value, true);

        var typeSubtypeRequirements = new Dictionary<string, TypeRequirements>();
        if (req.TryGetProperty("typeSubtypes", out var tsReq) && tsReq.ValueKind == JsonValueKind.Object)
            foreach (var prop in tsReq.EnumerateObject())
                typeSubtypeRequirements[prop.Name] = ParseTypeRequirements(prop.Name, prop.Value, false);

        return new BuildingSchema(categories, categories.Select(c => c.Id).ToArray(), types, subtypes, typeSubtypes,
            enums, tokens, requirements, typeSubtypeRequirements);
    }

    static JsonDocument LoadResource(string name)
    {
        var stream = typeof(BuildingSchema).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException($"The embedded resource {name} is missing.");
        using (stream)
        {
            try { return JsonDocument.Parse(stream); }
            catch (JsonException ex) { throw new InvalidDataException($"The embedded resource {name} is not valid JSON: {ex.Message}", ex); }
        }
    }

    static TokenSpec ParseToken(string name, JsonElement obj)
    {
        var args = obj.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Select(ParseField).ToArray() : Array.Empty<FieldSpec>();
        return new TokenSpec(name, StrOrEmpty(obj, "label"), StrOrEmpty(obj, "category"), Str(obj, "description"),
            Bool(obj, "recognized"), Bool(obj, "repeatable"), args, ParseBlock(obj), Clone(obj, "spatial"),
            StrArr(obj, "tags"), Clone(obj, "usage"), Clone(obj, "code"), ParsePresence(obj), ParseOnlyIn(obj));
    }

    static BlockSpec? ParseBlock(JsonElement obj)
    {
        if (!obj.TryGetProperty("block", out var block) || block.ValueKind != JsonValueKind.Object) return null;
        var lines = new List<BlockLineSpec>();
        if (block.TryGetProperty("lines", out var linesArr) && linesArr.ValueKind == JsonValueKind.Array)
            foreach (var line in linesArr.EnumerateArray())
                lines.Add(new BlockLineSpec(ParseFields(line)));
        return new BlockSpec(lines, Bool(block, "repeat"), Str(block, "terminator"), Int(block, "min"));
    }

    static IReadOnlyList<FieldSpec> ParseFields(JsonElement line) =>
        line.TryGetProperty("fields", out var f) && f.ValueKind == JsonValueKind.Array
            ? f.EnumerateArray().Select(ParseField).ToArray() : Array.Empty<FieldSpec>();

    static FieldSpec ParseField(JsonElement obj)
    {
        IReadOnlyList<string>? options = null;
        if (obj.TryGetProperty("options", out var o) && o.ValueKind == JsonValueKind.Array)
            options = o.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToArray();
        return new FieldSpec(StrOrEmpty(obj, "name"), StrOrEmpty(obj, "type"), Str(obj, "label"), Int(obj, "fixed"),
            Bool(obj, "optional"), Dbl(obj, "min"), Dbl(obj, "max"), Str(obj, "ext"), Str(obj, "fixedValue"), options);
    }

    static IReadOnlyDictionary<string, double> ParsePresence(JsonElement obj)
    {
        var presence = new Dictionary<string, double>();
        if (obj.TryGetProperty("types", out var types) && types.ValueKind == JsonValueKind.Object
            && types.TryGetProperty("types", out var map) && map.ValueKind == JsonValueKind.Object)
            foreach (var prop in map.EnumerateObject())
                if (prop.Value.ValueKind == JsonValueKind.Number) presence[prop.Name] = prop.Value.GetDouble();
        return presence;
    }

    static IReadOnlyList<string> ParseOnlyIn(JsonElement obj) =>
        obj.TryGetProperty("types", out var types) && types.ValueKind == JsonValueKind.Object ? StrArr(types, "onlyIn") : Array.Empty<string>();

    static TypeRequirements ParseTypeRequirements(string key, JsonElement obj, bool hasLabel)
    {
        var requiredNotes = new Dictionary<string, string>();
        if (obj.TryGetProperty("requiredNotes", out var rn) && rn.ValueKind == JsonValueKind.Object)
            foreach (var prop in rn.EnumerateObject())
                if (prop.Value.ValueKind == JsonValueKind.String) requiredNotes[prop.Name] = prop.Value.GetString()!;
        var requiredAlternatives = new Dictionary<string, IReadOnlyList<string>>();
        if (obj.TryGetProperty("requiredAlternatives", out var ra) && ra.ValueKind == JsonValueKind.Object)
            foreach (var prop in ra.EnumerateObject())
                requiredAlternatives[prop.Name] = StrArr(ra, prop.Name);
        var presence = new Dictionary<string, double>();
        if (obj.TryGetProperty("presence", out var pr) && pr.ValueKind == JsonValueKind.Object)
            foreach (var prop in pr.EnumerateObject())
                if (prop.Value.ValueKind == JsonValueKind.Number) presence[prop.Name] = prop.Value.GetDouble();
        return new TypeRequirements(key, hasLabel ? StrOrEmpty(obj, "label") : "", StrArr(obj, "required"), StrArr(obj, "typical"),
            StrArr(obj, "occasional"), requiredNotes, requiredAlternatives, presence);
    }

    static JsonElement? Clone(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v.Clone() : null;

    static string LabelOf(JsonElement map, string key) =>
        map.ValueKind == JsonValueKind.Object && map.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Object ? StrOrEmpty(v, "label") : "";

    static JsonElement ElementAt(JsonElement map, string key) =>
        map.ValueKind == JsonValueKind.Object && map.TryGetProperty(key, out var v) ? v : default;

    static IReadOnlyList<string> StrArr(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToArray()
            : Array.Empty<string>();

    static string? Str(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static string StrOrEmpty(JsonElement obj, string name) => Str(obj, name) ?? "";

    static bool Bool(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) && v.GetBoolean();

    static int? Int(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;

    static double? Dbl(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}
