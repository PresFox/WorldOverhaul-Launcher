using System.Globalization;

namespace WorldOverhaul.Injector;

internal static class ElectricityConstructionTests
{
    const string WireLaying = "SOVIET_CONSTRUCTION_WIRE_LAYING";
    const string Groundworks = "SOVIET_CONSTRUCTION_GROUNDWORKS";
    const string CableLaying = "SOVIET_CONSTRUCTION_CABLE_LAYING";
    const string TrenchFilling = "SOVIET_CONSTRUCTION_CABLE_TRENCH_FILLING";

    const string Catalogue = """
        {
          "eraSupported": 0,
          "electricity": [
            {
              "id": 1, "internal_name": "pylon", "category": "overhead", "name": "First pylon",
              "asset_directory": "overhead_pylon_1", "models": { "pylon": "pylon.nmf" },
              "construction_phases": [
                { "phase": "SOVIET_CONSTRUCTION_WIRE_LAYING", "cost": { "workers": 8, "steel": 2 } }
              ]
            },
            {
              "id": 2, "internal_name": "pylon", "category": "overhead", "name": "Second pylon",
              "asset_directory": "overhead_pylon_2", "models": { "pylon": "pylon.nmf" },
              "construction_phases": [
                { "phase": "SOVIET_CONSTRUCTION_GROUNDWORKS", "cost": { "workers": 1, "concrete": 3 } },
                { "phase": "SOVIET_CONSTRUCTION_WIRE_LAYING", "cost": { "workers": 4, "ecomponents": 0.5 } }
              ]
            },
            {
              "id": 3, "internal_name": "cable", "category": "underground", "name": "Underground cable",
              "asset_directory": "underground_cable_3", "models": { "cable": "cable.nmf", "portal": "portal.nmf" },
              "construction_phases": [
                { "phase": "SOVIET_CONSTRUCTION_WIRE_LAYING", "cost": { "workers": 99, "steel": 99 } }
              ]
            }
          ]
        }
        """;

    const string Overhead = """
        # Keep the definition note.
        $INTERNAL_NAME test_overhead
        $NAME_STR "Overhead test"
        $CATEGORY_ELECTRICITY_HIGH_VOLTAGE
        $SUBCATEGORY_OVERHEAD
        $CAPACITY_MW 42
        $ICON icon.png
        $PILLAR_DISTANCE 20
        $ELECTRICITY_MODEL overhead_pylon_1
        $COST_BUILD_MODIFY 1.5
        """;

    internal static void Run()
    {
        string fixture = Directory.CreateTempSubdirectory("wo-electricity-construction-").FullName;
        try
        {
            string runtime = Path.Combine(fixture, "WorldOverhaul");
            string root = Path.Combine(runtime, "config/infrastructure");
            string catalogueFolder = Directory.CreateDirectory(Path.Combine(runtime, "vfx/infrastructure/content/electricity")).FullName;
            File.WriteAllText(Path.Combine(catalogueFolder, "electricity.json"), Catalogue);
            CheckOverhead(root);
            CheckEdits(root);
            CheckNewAndInvalidSpacing(root);
            CheckUnderground(root);
        }
        finally { Directory.Delete(fixture, true); }
    }

    static void CheckOverhead(string root)
    {
        const string oldRecipe = """
            $PHASE SOVIET_CONSTRUCTION_CABLE_TRENCH_FILLING
            $AMOUNT_BASIS SEGMENT_LENGTH
            $COST_RESOURCE workers 30
            $COST_RESOURCE gravel 10
            """;
        string original = Overhead + "\n" + oldRecipe + "\n$VERTICAL_OFFSET 20\n";
        var draft = Open(root, "overhead", original);
        string beforeSelection = draft.PreviewText();
        CheckPhases(beforeSelection, WireLaying);
        CheckPhase(beforeSelection, WireLaying, ("workers", 0.4m), ("steel", 0.1m));
        draft.Set("ELECTRICITY_MODEL", "overhead_pylon_2");
        string selected = draft.PreviewText();
        CheckPhases(selected, Groundworks, WireLaying);
        CheckPhase(selected, Groundworks, ("workers", 0.05m), ("concrete", 0.15m));
        CheckPhase(selected, WireLaying, ("workers", 0.2m), ("ecomponents", 0.025m));

        draft.Set("PILLAR_DISTANCE", "40");
        draft.ValidateSave();
        string preview = draft.PreviewText();
        CheckPhases(preview, Groundworks, WireLaying);
        CheckPhase(preview, Groundworks, ("workers", 0.025m), ("concrete", 0.075m));
        CheckPhase(preview, WireLaying, ("workers", 0.1m), ("ecomponents", 0.0125m));
        string saved = File.ReadAllText(draft.SaveReview());
        Check(saved.IndexOf(WireLaying, StringComparison.Ordinal) < saved.IndexOf("$VERTICAL_OFFSET", StringComparison.Ordinal),
            "The extra phase should stay with the construction section.");
        Check(Recipe(preview).SequenceEqual(Recipe(saved)), "The review export and cost preview disagree.");
        Check(InfrastructureEdit.Modifier(saved) == 1.5m,
            "The separate construction modifier must survive without being multiplied into the recipe.");
        Check(saved.Contains("# Keep the definition note.", StringComparison.Ordinal) &&
            InfrastructureEdit.Value(saved, "CAPACITY_MW") == "42", "Converting the recipe changed the definition's other settings.");
        Check(File.ReadAllText(draft.Source.Path) == original, "Review export changed the source definition.");

        for (int i = 1; i <= 2; i++)
        {
            var reopened = Open(root, "reopened_" + i, saved);
            reopened.ValidateSave();
            Check(!reopened.Dirty, "Reopening an unchanged exported definition must leave it clean.");
            Check(Recipe(reopened.PreviewText()).SequenceEqual(Recipe(saved)),
                "Reopening rescaled or duplicated the already converted per-metre recipe.");
            string resaved = File.ReadAllText(reopened.SaveReview());
            Check(resaved == saved, "A second export must equal the first without edits.");
        }
    }

    static void CheckEdits(string root)
    {
        var draft = Open(root, "manual", Overhead + "\n");
        ElectricityConstruction.Edit(draft, text => ConstructionBaseEdit.Set(text, 0, 0, 12m));
        CheckPhase(draft.PreviewText(), WireLaying, ("workers", 0.6m), ("steel", 0.1m));
        var saved = File.ReadAllText(draft.SaveReview());
        var reopened = Open(root, "manual_saved", saved);
        Check(File.ReadAllText(reopened.SaveReview()) == saved, "A manual override compounded on Save.");
        reopened.Set("PILLAR_DISTANCE", "40");
        CheckPhase(reopened.PreviewText(), WireLaying, ("workers", 0.3m), ("steel", 0.05m));
        reopened.Set("ELECTRICITY_MODEL", "overhead_pylon_2");
        CheckPhase(reopened.PreviewText(), WireLaying, ("workers", 0.1m), ("ecomponents", 0.0125m));
        reopened.Set("ELECTRICITY_MODEL", "overhead_pylon_1");
        CheckPhase(reopened.PreviewText(), WireLaying, ("workers", 0.2m), ("steel", 0.05m));
    }

    static void CheckNewAndInvalidSpacing(string root)
    {
        string folder = Path.Combine(root, "electricity/custom/new_overhead");
        string path = Path.Combine(folder, "definition.ini");
        var draft = new DefinitionDraft(root, "electricity", Parse(path, Overhead + "\n")) { NewDefinition = true };
        draft.ValidateSave();
        CheckPhases(draft.PreviewText(), WireLaying);
        CheckPhase(draft.PreviewText(), WireLaying, ("workers", 0.4m), ("steel", 0.1m));
        Check(!Directory.Exists(folder), "Validation or projection created the new definition on disk.");

        foreach (string value in new[] { "", "0", "-2", "NaN" })
        {
            string text = Overhead.Replace("$PILLAR_DISTANCE 20", value.Length == 0 ? "" : "$PILLAR_DISTANCE " + value,
                StringComparison.Ordinal);
            var invalid = new DefinitionDraft(root, "electricity", Parse(path, text)) { NewDefinition = true };
            try { invalid.ValidateSave(); }
            catch (IOException) { continue; }
            throw new Exception($"Overhead electricity accepted invalid pillar spacing [{value}].");
        }
    }

    static void CheckUnderground(string root)
    {
        const string original = """
            $INTERNAL_NAME test_underground
            $NAME_STR "Underground test"
            $CATEGORY_ELECTRICITY_HIGH_VOLTAGE
            $SUBCATEGORY_UNDERGROUND
            $CAPACITY_MW 42
            $ICON icon.png
            $ELECTRICITY_MODEL underground_cable_3
            $PILLAR_DISTANCE 25
            $COST_BUILD_MODIFY 1.5
            $PHASE SOVIET_CONSTRUCTION_CABLE_LAYING
            $AMOUNT_BASIS SEGMENT_LENGTH
            $COST_RESOURCE workers 0.7
            $COST_RESOURCE steel 0.025 # Keep the cable cost note.
            $PHASE SOVIET_CONSTRUCTION_CABLE_TRENCH_FILLING
            $AMOUNT_BASIS SEGMENT_LENGTH
            $COST_RESOURCE workers 0.2
            """;
        var draft = Open(root, "underground", original + "\n");
        draft.ValidateSave();
        string preview = draft.PreviewText();
        string saved = File.ReadAllText(draft.SaveReview());
        CheckPhases(saved, CableLaying, TrenchFilling);
        Check(Recipe(preview).SequenceEqual(Recipe(original)) && Recipe(saved).SequenceEqual(Recipe(original)),
            "Underground electricity must keep its INI recipe even when the catalogue entry contains costs.");
        Check(saved.Contains("# Keep the cable cost note.", StringComparison.Ordinal), "Underground recipe comments must survive.");
    }

    static DefinitionDraft Open(string root, string folder, string text)
    {
        string directory = Directory.CreateDirectory(Path.Combine(root, "electricity/custom", folder)).FullName;
        string path = Path.Combine(directory, "definition.ini");
        File.WriteAllText(path, text);
        return new DefinitionDraft(root, "electricity", Parse(path, File.ReadAllText(path)));
    }

    static InfrastructureDefinition Parse(string path, string text) =>
        InfrastructureDefinitions.Parse(path, text, "electricity") ?? throw new Exception("Invalid electricity fixture.");

    static IEnumerable<(string Key, string Value)> Recipe(string text) => InfrastructureDefinitions.Directives(text)
        .Where(d => d.Key is "$PHASE" or "$AMOUNT_BASIS" or "$COST_RESOURCE");

    static void CheckPhases(string text, params string[] phases) =>
        Check(Recipe(text).Where(d => d.Key == "$PHASE").Select(d => d.Value)
            .SequenceEqual(phases), "The generated recipe has missing, duplicated, or out-of-order phases.");

    static void CheckPhase(string text, string phase, params (string Resource, decimal Amount)[] expected)
    {
        var directives = ConstructionResourceEdits.Phases.Matches(text)
            .Select(block => Recipe(block.Value).ToArray())
            .Single(rows => rows.Any(d => d.Key == "$PHASE" && d.Value == phase));
        Check(directives.Single(d => d.Key == "$AMOUNT_BASIS").Value == "SEGMENT_LENGTH",
            $"Phase {phase} must use a per-metre basis.");
        var amounts = directives.Where(d => d.Key == "$COST_RESOURCE").Select(d =>
        {
            var fields = d.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            return (Resource: fields[0], Amount: decimal.Parse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture));
        });
        Check(amounts.OrderBy(row => row.Resource).SequenceEqual(expected.OrderBy(row => row.Resource)),
            $"Phase {phase} did not divide the selected pylon's resource amounts by spacing.");
    }

    static void Check(bool success, string message)
    {
        if (!success) throw new Exception(message);
    }
}
