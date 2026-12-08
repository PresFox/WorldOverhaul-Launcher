using System.Collections.Immutable;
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
    internal static WorkshopRules Parse(JsonElement root)
    {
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
