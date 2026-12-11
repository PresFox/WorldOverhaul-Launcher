namespace WorldOverhaul.Injector;

internal sealed partial class ElectricityDefinitionModelCard
{
    const string WireFacet = "Wires per span";
    static readonly double[] PylonHeightLimits = [10, 20, 30, 40, 50];
    static readonly double[] CableHeightLimits = [.25, .5, .75, 1, 2];
    static readonly double[] MixedHeightLimits = [.25, .5, .75, 1, 2, 10, 20, 30, 40, 50];

    sealed class ModelFilters(IReadOnlyList<ModelInfo> models)
    {
        readonly double[] heightLimits = models.All(model => model.IsUnderground) ? CableHeightLimits
            : models.Any(model => model.IsUnderground) ? MixedHeightLimits : PylonHeightLimits;

        string HeightBand(ModelInfo model)
        {
            if (model.Height is not { } height) return "Unknown height";
            for (int i = 0; i < heightLimits.Length; ++i)
                if (height < heightLimits[i])
                    return i == 0 ? $"Under {heightLimits[i]} m" : $"{heightLimits[i - 1]} to <{heightLimits[i]} m";
            return $"{heightLimits[^1]} m and up";
        }

        static string Source(ModelInfo model) => string.IsNullOrWhiteSpace(model.Source) ? "Unknown source" : model.Source;
        static string WireCount(ModelInfo model) => model.Wires is { } count ? $"{count} wires" : "Unknown count";

        internal Dictionary<string, string[]> Options()
        {
            var options = new Dictionary<string, string[]>();
            if (models.Count == 0) return options;
            options["Height"] = models.OrderBy(m => m.Height ?? double.PositiveInfinity).Select(HeightBand).Distinct().ToArray();
            var overhead = models.Where(m => !m.IsUnderground).ToArray();
            if (overhead.Length > 0)
                options[WireFacet] = overhead.OrderBy(m => m.Wires ?? int.MaxValue).Select(WireCount).Distinct().ToArray();
            options["Source"] = models.Select(Source).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
            return options;
        }

        internal bool Matches(ModelInfo model, DefinitionCatalogueState state)
        {
            string query = state.Search.Trim();
            bool Accepts(string key, string value) => !state.Filters.TryGetValue(key, out var values) || values.Contains(value);
            return (model.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                    || model.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || model.Label.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                && Accepts("Height", HeightBand(model)) && Accepts("Source", Source(model))
                && (!state.Filters.ContainsKey(WireFacet) || !model.IsUnderground && Accepts(WireFacet, WireCount(model)));
        }

        internal IEnumerable<ModelInfo> Results(DefinitionCatalogueState state)
        {
            var matches = models.Where(model => Matches(model, state));
            var names = StringComparer.CurrentCultureIgnoreCase;
            if (state.Sort == "Name")
                return (state.Descending ? matches.OrderByDescending(m => m.Name, names) : matches.OrderBy(m => m.Name, names))
                    .ThenBy(m => m.Id, StringComparer.OrdinalIgnoreCase);

            double? Value(ModelInfo m) => state.Sort switch { "Width" => m.Width, "Length" => m.Length, WireFacet => m.Wires, _ => m.Height };
            var knownFirst = matches.OrderBy(m => !Value(m).HasValue);
            return (state.Descending ? knownFirst.ThenByDescending(Value) : knownFirst.ThenBy(Value))
                .ThenBy(m => m.Name, names).ThenBy(m => m.Id, StringComparer.OrdinalIgnoreCase);
        }
    }
}
