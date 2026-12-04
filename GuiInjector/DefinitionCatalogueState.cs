namespace WorldOverhaul.Injector;

internal sealed class DefinitionCatalogueState
{
    internal string Search { get; set; } = "";
    internal bool ShowDisabled { get; set; } = true;
    internal int Page { get; set; }
    internal HashSet<string> HiddenTiles { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, HashSet<string>> Filters { get; } = new(StringComparer.Ordinal);
    internal string Sort { get; private set; } = "Last edited";
    internal bool Descending { get; private set; } = true;

    internal void SelectSort(string sort)
    {
        Descending = Sort == sort ? !Descending : sort == "Last edited";
        Sort = sort;
        Page = 0;
    }

    internal void ToggleValue(string key, string value)
    {
        if (!Filters.TryGetValue(key, out var values))
            Filters[key] = values = new(StringComparer.OrdinalIgnoreCase);
        if (!values.Add(value)) values.Remove(value);
        if (values.Count == 0) Filters.Remove(key);
        Page = 0;
    }

    internal IEnumerable<DefinitionCatalogueEntry> Results(IEnumerable<DefinitionCatalogueEntry> entries, string root)
    {
        var query = Search.Trim();
        var filtered = entries.Where(entry =>
            !HiddenTiles.Contains(entry.Tile) &&
            (ShowDisabled || !entry.Definition.Disabled) &&
            Filters.All(filter => entry.Facets.TryGetValue(filter.Key, out var values) &&
                (filter.Key == "Access" ? filter.Value.IsSubsetOf(values) : filter.Value.Overlaps(values))) &&
            (query.Length == 0 || entry.Definition.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                entry.TypeLabel.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                Path.GetRelativePath(root, entry.Definition.Path).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                entry.Facets.Values.SelectMany(values => values).Any(value => value.Contains(query, StringComparison.CurrentCultureIgnoreCase))));
        var names = StringComparer.CurrentCultureIgnoreCase;
        var sorted = Sort switch
        {
            "Name" => Descending ? filtered.OrderByDescending(e => e.Definition.Name, names) : filtered.OrderBy(e => e.Definition.Name, names),
            "Type" => Descending ? filtered.OrderByDescending(e => e.TypeLabel, names) : filtered.OrderBy(e => e.TypeLabel, names),
            _ => Descending ? filtered.OrderByDescending(e => e.LastEdited) : filtered.OrderBy(e => e.LastEdited)
        };
        return sorted.ThenBy(e => e.Definition.Name, names).ThenBy(e => e.Definition.Path, StringComparer.OrdinalIgnoreCase);
    }

    internal Dictionary<string, string[]> Options(IReadOnlyList<DefinitionCatalogueEntry> entries, IReadOnlyList<string> families)
    {
        var scope = entries.Where(entry => !HiddenTiles.Contains(entry.Tile));
        var options = scope.SelectMany(entry => entry.Facets)
            .GroupBy(pair => pair.Key).ToDictionary(group => group.Key, group => group.SelectMany(pair => pair.Value)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => int.TryParse(value, out int n) ? n : int.MaxValue)
                .ThenBy(value => value, StringComparer.CurrentCultureIgnoreCase).ToArray());
        if (families.Any(f => !HiddenTiles.Contains(DefinitionCatalogueEntry.TileFor(f)) &&
            f is "roads" or "footpaths" or "road_tunnels" or "foot_tunnels" or "road_bridges" or "foot_bridges"))
            options["Access"] = ["Allows pedestrians", "Allows road vehicles"];
        options["Source"] = ["Native", "Workshop", "Custom"];
        foreach (var (key, selected) in Filters.ToArray())
        {
            if (options.TryGetValue(key, out var available)) selected.IntersectWith(available);
            else selected.Clear();
            if (selected.Count == 0) Filters.Remove(key);
        }
        return options;
    }
}
