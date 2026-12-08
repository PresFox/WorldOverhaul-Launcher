using System.Collections.Immutable;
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
        if (root.GetProperty("schemaVersion").ValueKind != JsonValueKind.Number || !root.GetProperty("schemaVersion").TryGetInt32(out int version) || version != 4)
            throw new InvalidDataException("Unsupported Workshop feed schema version.");
        ImmutableHashSet<ulong> Ids(string name)
        {
            var array = root.GetProperty(name);
            if (array.ValueKind != JsonValueKind.Array) throw new InvalidDataException(name + " must be an array.");
            var ids = ImmutableHashSet.CreateBuilder<ulong>();
            foreach (var entry in array.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.String) throw new InvalidDataException(name + " must contain Workshop ID strings.");
                ulong id = BranchReleases.Id(entry.GetString()!);
                if (!ids.Add(id)) throw new InvalidDataException(name + " contains a duplicate ID.");
            }
            return ids.ToImmutable();
        }
        var required = ImmutableDictionary.CreateBuilder<ulong,RequiredWorkshopType>();
        var entries = root.GetProperty("requiredWorkshopIds");
        if (entries.ValueKind != JsonValueKind.Array) throw new InvalidDataException("requiredWorkshopIds must be an array.");
        foreach (var entry in entries.EnumerateArray())
        {
            ComponentManifest.Fields(entry,"id","type");
            if (ComponentManifest.Text(entry,"type") != "content") throw new InvalidDataException("Workshop requirements must be content.");
            ulong id = BranchReleases.Id(ComponentManifest.Text(entry,"id"));
            if (!required.TryAdd(id,RequiredWorkshopType.Content)) throw new InvalidDataException("Duplicate required Workshop ID.");
        }
        var incompatible = Ids("incompatibleWorkshopIds");
        if (required.Keys.Any(incompatible.Contains)) throw new InvalidDataException("A Workshop ID cannot be both required and incompatible.");
        return new(required.ToImmutable(),incompatible);
    }

    internal static string ValidateVersion(string? value) => value != null && System.Text.RegularExpressions.Regex.IsMatch(value,@"\A[A-Za-z0-9][A-Za-z0-9._+\-]{0,63}\z")
        ? value : throw new InvalidDataException("Component version must be a 1-64 character release identifier (letters, digits, dot, underscore, plus or hyphen).");
}
