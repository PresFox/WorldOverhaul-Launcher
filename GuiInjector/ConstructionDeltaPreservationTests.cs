namespace WorldOverhaul.Injector;

internal static class ConstructionDeltaPreservationTests
{
    internal static void Run()
    {
        const string newline = "\r\n";
        const string header = "$INTERNAL_NAME example\r\n$COST_BUILD_MODIFY 1.4\r\n";
        const string oldRecipe = "$PHASE OLD # phase note\r\n$SHOW 9\r\n$ACTIVE_FROM_YEAR 1920\r\n" +
            "$FUTURE_PHASE_DATA retained\r\n$COST_RESOURCE gravel 100 # old amount note\r\n" +
            "$COST_RESOURCE gravel 23\r\n# keep this note\r\n" +
            "$PHASE OLD\r\n$COST_RESOURCE steel 9 // second phase note\r\n";
        const string footer = "$FUTURE_PLACEMENT retained\r\n$SURFACE asphalt\r\n";
        var first = new RoadPhase("BUILD", "SEGMENT_LENGTH", null, "", new() { ["workers"] = 2, ["gravel"] = 0.5 })
        {
            Shows = ["1", "2"], ActiveFromYear = "1940", ActiveBeforeYear = "1980"
        };
        var second = new RoadPhase("BUILD", "BRIDGE_PILLAR_QUANTITY", 3, "", new() { ["steel"] = 4 });
        var extra = new RoadPhase("FINISH", "SEGMENT_LENGTH", null, "", new() { ["workers"] = 1 });
        string generated = first.Write(newline) + second.Write(newline) + extra.Write(newline);
        string original = header + oldRecipe + footer;
        string result = ConstructionResourceEdits.ReplacePhases(original, generated);

        Check(Recipe(result).SequenceEqual(Recipe(generated)),
            "The complete replacement must use catalogue resources, amount bases, SHOW channels, and year bounds.");
        Check(result.StartsWith(header, StringComparison.Ordinal) && result.EndsWith(footer, StringComparison.Ordinal),
            "Replacing construction must preserve the identity, multiplier and trailing placement directives.");
        foreach (string line in new[] { "# phase note", "$FUTURE_PHASE_DATA retained", "# old amount note",
            "# keep this note", "// second phase note" })
            Check(result.Split(newline).Count(value => value == line) == 1, "Missing or duplicated construction note: " + line);
        Check(!result.Replace(newline, "", StringComparison.Ordinal).Contains('\n'), "Replacing phases changed line endings.");
        Check(ConstructionResourceEdits.ReplacePhases(result, generated) == result,
            "Regenerating identical catalogue phases must leave the definition unchanged.");
        Check(ConstructionResourceEdits.ReplacePhases(header + footer, generated) == header + footer + generated,
            "A definition with no phases must gain the complete generated recipe.");
        Console.WriteLine("PASS: construction recipe replacement retains comments, metadata, modifier and line endings.");
    }

    static IEnumerable<(string Key, string Value)> Recipe(string text) => InfrastructureDefinitions.Directives(text)
        .Where(d => d.Key is "$PHASE" or "$COST_RESOURCE" or "$AMOUNT_BASIS" or "$SHOW" or "$ACTIVE_FROM_YEAR" or "$ACTIVE_BEFORE_YEAR");

    static void Check(bool condition, string message)
    {
        if (!condition) throw new IOException(message);
    }
}
