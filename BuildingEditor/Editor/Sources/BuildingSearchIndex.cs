namespace WorldOverhaul.BuildingEditor.Sources;

/// <summary>One snapshot of a source, including its type choices and the active display language.</summary>
internal sealed class BuildingSearchIndex(BuildingSource source, IReadOnlyList<BuildingLocation> entries)
{
    readonly object _lock = new();
    string[]? _languages;
    Row[] _rows = [];
    public IReadOnlyList<BuildingLocation> Entries => entries;
    internal Func<bool>? LibrariesChanged { get; init; }
    readonly string[] _types = entries.SelectMany(e => e.BuildingTypes)
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();

    sealed record Row(BuildingLocation Building, string Text);

    Row[] Localized(BuildingNames names, IReadOnlyList<string> languages)
    {
        lock (_lock)
        {
            if (_languages != null && (source != BuildingSource.Native || _languages.SequenceEqual(languages)))
                return _rows;
            string[] selected = source == BuildingSource.Native ? languages.ToArray() : ["English"];
            var localized = entries.Select(e => names.Localize(e, selected));
            if (source == BuildingSource.Native)
                localized = localized.OrderBy(e => e.DisplayName, NaturalComparer.Instance)
                    .ThenBy(e => e.Name, NaturalComparer.Instance);
            _rows = localized.Select(e => new Row(e, string.Join('\n', e.InternalName, e.Name,
                e.DisplayName, e.Classification, e.Detail, string.Join('\n', e.Translations),
                string.Join('\n', e.WorkshopIds)))).ToArray();
            _languages = selected;
            return _rows;
        }
    }

    public BuildingPage Search(BuildingNames names, IReadOnlyList<string> languages, string query,
        string? type, bool? worldOverhaul, int offset, int limit)
    {
        var matches = new List<BuildingLocation>(limit);
        int total = 0;
        foreach (var row in Localized(names, languages))
        {
            var entry = row.Building;
            if (worldOverhaul.HasValue && entry.IsWorldOverhaul != worldOverhaul.Value) continue;
            if (type != null && !entry.BuildingTypes.Contains(type, StringComparer.OrdinalIgnoreCase)) continue;
            if (query.Length > 0 && !row.Text.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            if (total++ >= offset && matches.Count < limit) matches.Add(entry);
        }
        return new BuildingPage(matches, total, offset, limit) { Types = _types };
    }
}
