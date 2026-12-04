using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class ProblemsTests
{
    static BuildingDocument Doc(string text) => BuildingDocument.Parse(BuildingText.FromString(text), BuildingSchema.Load());

    public static void Problems()
    {
        var fixture = BuildingDocument.Parse(BuildingText.Decode(File.ReadAllBytes(Path.Combine(Fixtures.Building, "building.ini"))), BuildingSchema.Load());
        var fixtureProblems = Document.Problems.Analyse(fixture, EditorMode.WorldOverhaul);
        Check.Require(!fixtureProblems.Any(p => p.Level == ProblemLevel.Error),
            $"the fixture has no Error in WorldOverhaul mode: {string.Join(" | ", fixtureProblems.Select(p => $"{p.Level}:{p.Kind}:{p.Token}"))}");

        var twoTypes = Doc("$TYPE_FACTORY\n$TYPE_FARM\nend");
        Check.Require(Document.Problems.Analyse(twoTypes, EditorMode.WorldOverhaul).Any(p => p.Kind == "type" && p.Level == ProblemLevel.Error && p.Line == -1),
            "two $TYPE_ lines -> Error type at line -1 (file-level)");

        var oneRow = Doc("$TYPE_FACTORY\n$CONNECTION_ROAD\n1.00 2.00 3.00\nend");
        Check.Require(Document.Problems.Analyse(oneRow, EditorMode.WorldOverhaul).Any(p => p.Kind == "schema" && p.Level == ProblemLevel.Error && p.Message.Contains("expects 2 value lines")),
            "a one-row $CONNECTION_ROAD -> Error schema");

        var foo = Doc("$TYPE_FACTORY\n$FOO_BAR\nend");
        Check.Require(Document.Problems.Analyse(foo, EditorMode.WorldOverhaul).Any(p => p.Kind == "unknown" && p.Level == ProblemLevel.Info && p.Token == "$FOO_BAR"),
            "$FOO_BAR -> Info unknown");

        var vehicle = Doc("$TYPE_FACTORY\n$VEHICLE_ROAD 0.0 0.0 1.0 1.0\nend");
        Check.Require(!Document.Problems.Analyse(vehicle, EditorMode.WorldOverhaul).Any(p => p.Token == "$VEHICLE_ROAD"),
            "$VEHICLE_ROAD is silent in WorldOverhaul mode");
        Check.Require(Document.Problems.Analyse(vehicle, EditorMode.Native).Any(p => p.Kind == "unknown" && p.Token == "$VEHICLE_ROAD"),
            "$VEHICLE_ROAD is Info in Native mode");

        // The building description is a WorldOverhaul-owned directive: silent in
        // WorldOverhaul mode, still an unknown token in plain native mode.
        var tooltip = Doc("$TYPE_FACTORY\n$TOOLTIP_STR \"Coal mine: 50% bonus\"\nend");
        Check.Require(!Document.Problems.Analyse(tooltip, EditorMode.WorldOverhaul).Any(p => p.Token == "$TOOLTIP_STR"),
            "$TOOLTIP_STR is silent in WorldOverhaul mode");
        Check.Require(Document.Problems.Analyse(tooltip, EditorMode.Native).Any(p => p.Kind == "unknown" && p.Token == "$TOOLTIP_STR"),
            "$TOOLTIP_STR is Info in Native mode");

        var missing = Doc("$TYPE_DISTRIBUTION_OFFICE\n$CONNECTION_ROAD\n1.0 2.0 3.0\n4.0 5.0 6.0\nend");
        var required = Document.Problems.Analyse(missing, EditorMode.WorldOverhaul).Where(p => p.Kind == "required").ToArray();
        Check.Require(required.Length > 0, "missing required tokens are reported");
        Check.Require(required.Any(p => p.Level == ProblemLevel.Warning && p.Token is "$VEHICLE_PARKING" or "$WORKING_VEHICLES_NEEDED"),
            $"a missing Required token -> Warning naming it: {string.Join(", ", required.Select(p => p.Token))}");
    }
}
