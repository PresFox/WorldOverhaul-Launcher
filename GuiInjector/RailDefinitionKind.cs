namespace WorldOverhaul.Injector;

internal static class RailDefinitionKind
{
    internal static bool IsGuidewayClass(string? classId) =>
        string.Equals(classId, "MAGLEV", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(classId, "MONORAIL", StringComparison.OrdinalIgnoreCase);

    // The game stores these elevated tracks with the bridge-form definitions.
    internal static bool IsElevatedGuideway(string family, string? classId) =>
        family == "rail_bridges" && IsGuidewayClass(classId);
}
