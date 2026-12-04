using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal enum RequiredWorkshopType { Component, Content }
internal sealed record WorkshopRules(ImmutableDictionary<ulong,RequiredWorkshopType> RequiredMods, ImmutableHashSet<ulong> Incompatible)
{
    public ImmutableHashSet<ulong> Required => RequiredMods.Keys.ToImmutableHashSet();
    public ImmutableDictionary<ulong,string> ComponentVersions { get; init; } = ImmutableDictionary<ulong,string>.Empty;
}

internal static class WorkshopRulesFeed
{
    public const int MaxBytes = BackendFeed.MaxBytes;
    public static Task<WorkshopRules> Download(string url, CancellationToken token, HttpClient? client = null, string? backupUrl = null) =>
        BackendFeed.Download(url,backupUrl,Parse,token,client);

    public static WorkshopRules Parse(byte[] json)
    {
        if (json.Length > MaxBytes) throw new InvalidDataException("Workshop feed exceeds 1 MiB.");
        using var doc = JsonDocument.Parse(json,new JsonDocumentOptions { MaxDepth = 8 });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected a Workshop JSON object.");
        var properties = root.EnumerateObject().Select(p => p.Name).ToArray();
        if (properties.Length != 3 || !properties.ToHashSet().SetEquals(new[]{"schemaVersion","requiredWorkshopIds","incompatibleWorkshopIds"}))
            throw new InvalidDataException("Workshop feed must contain schemaVersion and both Workshop ID lists, without duplicate fields.");
        if (root.GetProperty("schemaVersion").ValueKind != JsonValueKind.Number || !root.GetProperty("schemaVersion").TryGetInt32(out int version) || version is not (3 or 4))
            throw new InvalidDataException("Unsupported Workshop feed schema version.");
        ImmutableHashSet<ulong> Ids(string name)
        {
            var array = root.GetProperty(name);
            if (array.ValueKind != JsonValueKind.Array) throw new InvalidDataException(name + " must be an array.");
            var ids = ImmutableHashSet.CreateBuilder<ulong>();
            foreach (var entry in array.EnumerateArray())
            {
                string? value = entry.ValueKind == JsonValueKind.String ? entry.GetString() : null;
                if (string.IsNullOrEmpty(value) || value[0] == '0' || !ulong.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) || id == 0)
                    throw new InvalidDataException(name + " must contain positive uint64 decimal strings.");
                if (!ids.Add(id)) throw new InvalidDataException(name + " contains a duplicate ID.");
            }
            return ids.ToImmutable();
        }
        var required = ImmutableDictionary.CreateBuilder<ulong,RequiredWorkshopType>();
        var versions = ImmutableDictionary.CreateBuilder<ulong,string>();
        var entries = root.GetProperty("requiredWorkshopIds");
        if (entries.ValueKind != JsonValueKind.Array) throw new InvalidDataException("requiredWorkshopIds must be an array.");
        foreach (var entry in entries.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Each required mod must be an object with id and type.");
            var fields = entry.EnumerateObject().Select(p => p.Name).ToArray();
            if (fields.Distinct().Count() != fields.Length || !fields.Contains("id") || !fields.Contains("type"))
                throw new InvalidDataException("Required mod needs id and type without duplicate fields.");
            string? value = entry.GetProperty("id").ValueKind == JsonValueKind.String ? entry.GetProperty("id").GetString() : null;
            if (string.IsNullOrEmpty(value) || value[0] == '0' || !ulong.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) || id == 0)
                throw new InvalidDataException("Required mod id must be a positive uint64 decimal string.");
            string? type = entry.GetProperty("type").ValueKind == JsonValueKind.String ? entry.GetProperty("type").GetString() : null;
            var kind = type switch { "component" => RequiredWorkshopType.Component, "content" => RequiredWorkshopType.Content,
                _ => throw new InvalidDataException("Required mod type must be component or content.") };
            if(version == 4 && kind != RequiredWorkshopType.Content) throw new InvalidDataException("Schema 4 requirements are content only.");
            var expected = kind == RequiredWorkshopType.Component ? new[]{"id","type","version"} : new[]{"id","type"};
            if (!fields.ToHashSet().SetEquals(expected)) throw new InvalidDataException("Components require id, type and version; content requires only id and type.");
            if (!required.TryAdd(id,kind)) throw new InvalidDataException("Duplicate required Workshop ID.");
            if (kind == RequiredWorkshopType.Component)
                versions.Add(id,ValidateVersion(entry.GetProperty("version").ValueKind == JsonValueKind.String ? entry.GetProperty("version").GetString() : null));
        }
        var incompatible = Ids("incompatibleWorkshopIds");
        if (required.Keys.Any(incompatible.Contains)) throw new InvalidDataException("A Workshop ID cannot be both required and incompatible.");
        return new(required.ToImmutable(),incompatible) { ComponentVersions = versions.ToImmutable() };
    }

    internal static string ValidateVersion(string? value) => value != null && System.Text.RegularExpressions.Regex.IsMatch(value,@"\A[A-Za-z0-9][A-Za-z0-9._+\-]{0,63}\z")
        ? value : throw new InvalidDataException("Component version must be a 1-64 character release identifier (letters, digits, dot, underscore, plus or hyphen).");
}
