namespace WorldOverhaul.Injector;

internal sealed record RailBridgeTypeDetails(string? TypeId, string TypeName, IReadOnlyList<string> CompatibleRailClasses,
    double? MaxSpeedKmh, string Alignment, bool IsLocal, string Status, string Note);

internal static class RailBridgeTypeSummary
{
    internal static RailBridgeTypeDetails Read(string runtimeRoot, DefinitionDraft draft)
    {
        var match = RailBridgeTypeLibrary.Match(runtimeRoot, draft);
        if (match.Entry is { } type)
            return new(type.Id, type.Name, type.CompatibleRailClasses, type.MaxSpeedKmh,
                type.BridgeType == "curved" ? "Curved" : "Straight", false, match.Status, match.Note);
        string name = draft.Get("NAME_STR")?.Trim().Trim('"') ?? draft.Source.Name;
        bool curved = InfrastructureDefinitions.Directives(draft.Text).Any(d => d.Key == "$CURVED_ALIGNMENT");
        return new(null, name, [], null, curved ? "Curved" : "Straight", true, match.Status, match.Note);
    }
}
