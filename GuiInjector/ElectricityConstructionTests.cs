using System.Globalization;

namespace WorldOverhaul.Injector;

internal static class ElectricityConstructionTests
{
    const string WireLaying = "SOVIET_CONSTRUCTION_WIRE_LAYING";
    const string Groundworks = "SOVIET_CONSTRUCTION_GROUNDWORKS";
    const string CableLaying = "SOVIET_CONSTRUCTION_CABLE_LAYING";
    const string TrenchFilling = "SOVIET_CONSTRUCTION_CABLE_TRENCH_FILLING";
    const string LegacyOverride = "# LAUNCHER_PYLON_COST_OVERRIDE";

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
                { "phase": "SOVIET_CONSTRUCTION_CABLE_LAYING", "cost": { "workers": 0.6, "steel": 0.04 } },
                { "phase": "SOVIET_CONSTRUCTION_CABLE_TRENCH_FILLING", "cost": { "workers": 0.15, "gravel": 0.2 } }
              ]
            },
            {
              "id": 4, "internal_name": "cable", "category": "underground", "name": "Second underground cable",
              "asset_directory": "underground_cable_4", "models": { "cable": "cable.nmf", "portal": "portal.nmf" },
              "construction_phases": [
                { "phase": "SOVIET_CONSTRUCTION_CABLE_LAYING", "cost": { "workers": 0.8, "ecomponents": 0.03 } }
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
            string cataloguePath = Path.Combine(catalogueFolder, "electricity.json");
            File.WriteAllText(cataloguePath, Catalogue);
            CheckNewAndInvalidSpacing(root);
            CheckUnderground(root);
            CheckOverhead(root, cataloguePath);
        }
        finally { Directory.Delete(fixture, true); }
    }

    static void CheckOverhead(string root, string cataloguePath)
    {
        const string oldRecipe = """
            $PHASE SOVIET_CONSTRUCTION_CABLE_TRENCH_FILLING
            $AMOUNT_BASIS SEGMENT_LENGTH
            $COST_RESOURCE workers 30
            $COST_RESOURCE gravel 10
            """;
        string original = Overhead + "\n" + oldRecipe + "\n$VERTICAL_OFFSET 20\n" +
            LegacyOverride + " overhead_pylon_1 20\n";
        var draft = Open(root, "overhead", original);
        string beforeSelection = draft.PreviewText();
        Check(!draft.Dirty, "Generating a catalogue recipe changed the opening draft.");
        CheckPhases(beforeSelection, WireLaying);
        CheckPhase(beforeSelection, WireLaying, ("workers", 0.4m), ("steel", 0.1m));
        CheckExport(draft, beforeSelection, 1.5m);
        draft.Set("ELECTRICITY_MODEL", "overhead_pylon_2");
        string selected = draft.PreviewText();
        CheckPhases(selected, Groundworks, WireLaying);
        CheckPhase(selected, Groundworks, ("workers", 0.05m), ("concrete", 0.15m));
        CheckPhase(selected, WireLaying, ("workers", 0.2m), ("ecomponents", 0.025m));

        draft.Set("PILLAR_DISTANCE", "40");
        draft.Set("COST_BUILD_MODIFY", "1.8");
        string preview = draft.PreviewText();
        CheckPhases(preview, Groundworks, WireLaying);
        CheckPhase(preview, Groundworks, ("workers", 0.025m), ("concrete", 0.075m));
        CheckPhase(preview, WireLaying, ("workers", 0.1m), ("ecomponents", 0.0125m));
        string saved = CheckExport(draft, preview, 1.8m);
        Check(saved.IndexOf(WireLaying, StringComparison.Ordinal) < saved.IndexOf("$VERTICAL_OFFSET", StringComparison.Ordinal),
            "The extra phase should stay with the construction section.");
        Check(saved.Contains("# Keep the definition note.", StringComparison.Ordinal) &&
            InfrastructureEdit.Value(saved, "CAPACITY_MW") == "42", "Converting the recipe changed the definition's other settings.");

        var reopened = CheckReopened(root, "overhead_reopened", saved, 1.8m);
        reopened.Set("PILLAR_DISTANCE", "80");
        string respaced = reopened.PreviewText();
        CheckPhases(respaced, Groundworks, WireLaying);
        CheckPhase(respaced, Groundworks, ("workers", 0.0125m), ("concrete", 0.0375m));
        CheckPhase(respaced, WireLaying, ("workers", 0.05m), ("ecomponents", 0.00625m));
        CheckExport(reopened, respaced, 1.8m);
        reopened.Set("ELECTRICITY_MODEL", "overhead_pylon_1");
        string reselected = reopened.PreviewText();
        CheckPhases(reselected, WireLaying);
        CheckPhase(reselected, WireLaying, ("workers", 0.1m), ("steel", 0.025m));
        string previousRecipe = CheckExport(reopened, reselected, 1.8m);

        File.WriteAllText(cataloguePath, Catalogue.Replace("\"workers\": 8, \"steel\": 2", "\"workers\": 16, \"steel\": 4", StringComparison.Ordinal));
        var afterCatalogueEdit = Open(root, "overhead_after_catalogue_edit", previousRecipe);
        string repriced = afterCatalogueEdit.PreviewText();
        CheckPhases(repriced, WireLaying);
        CheckPhase(repriced, WireLaying, ("workers", 0.2m), ("steel", 0.05m));
        CheckExport(afterCatalogueEdit, repriced, 1.8m);
    }

    static void CheckNewAndInvalidSpacing(string root)
    {
        string folder = Path.Combine(root, "electricity/custom/new_overhead");
        string path = Path.Combine(folder, "definition.ini");
        var draft = new DefinitionDraft(root, "electricity", Parse(path, Overhead + "\n")) { NewDefinition = true };
        string preview = draft.PreviewText();
        CheckPhases(preview, WireLaying);
        CheckPhase(preview, WireLaying, ("workers", 0.4m), ("steel", 0.1m));
        Check(Recipe(draft.ValidateSave()).SequenceEqual(Recipe(preview)), "The new pylon preview and validated recipe disagree.");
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
        var draft = Open(root, "underground", original + "\n" + LegacyOverride + " underground_cable_3 25\n");
        string preview = draft.PreviewText();
        CheckPhases(preview, CableLaying, TrenchFilling);
        CheckPhase(preview, CableLaying, ("workers", 0.6m), ("steel", 0.04m));
        CheckPhase(preview, TrenchFilling, ("workers", 0.15m), ("gravel", 0.2m));
        string saved = CheckExport(draft, preview, 1.5m);
        Check(saved.Contains("# Keep the cable cost note.", StringComparison.Ordinal), "Underground recipe comments must survive.");

        var reopened = CheckReopened(root, "underground_reopened", saved, 1.5m);
        reopened.Set("PILLAR_DISTANCE", "60");
        string respaced = reopened.PreviewText();
        Check(Recipe(respaced).SequenceEqual(Recipe(saved)), "Cable rates changed with pillar spacing.");
        CheckExport(reopened, respaced, 1.5m);

        reopened.Set("ELECTRICITY_MODEL", "underground_cable_4");
        reopened.Set("COST_BUILD_MODIFY", "0.7");
        string selected = reopened.PreviewText();
        CheckPhases(selected, CableLaying);
        CheckPhase(selected, CableLaying, ("workers", 0.8m), ("ecomponents", 0.03m));
        CheckReopened(root, "underground_reselected", CheckExport(reopened, selected, 0.7m), 0.7m);
    }

    static string CheckExport(DefinitionDraft draft, string preview, decimal modifier)
    {
        string validated = draft.ValidateSave();
        string saved = File.ReadAllText(draft.SaveReview());
        Check(Recipe(validated).SequenceEqual(Recipe(preview)) && Recipe(saved).SequenceEqual(Recipe(preview)),
            "Preview, validation and review export generated different recipes.");
        foreach (string text in new[] { preview, validated, saved })
        {
            Check(InfrastructureEdit.Modifier(text) == modifier, "The separate construction modifier did not survive the projection.");
            Check(!text.Contains(LegacyOverride, StringComparison.Ordinal), "The legacy pylon cost override marker survived projection.");
        }
        Check(File.ReadAllText(draft.Source.Path) == draft.Source.Original, "Review export changed the source definition.");
        return saved;
    }

    static DefinitionDraft CheckReopened(string root, string folder, string saved, decimal modifier)
    {
        var reopened = Open(root, folder, saved);
        string preview = reopened.PreviewText();
        Check(!reopened.Dirty, "Reopening an unchanged exported definition must leave it clean.");
        Check(Recipe(preview).SequenceEqual(Recipe(saved)), "Reopening rescaled or duplicated the generated per-metre recipe.");
        Check(CheckExport(reopened, preview, modifier) == saved, "A second export must equal the first without edits.");
        return reopened;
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
            $"Phase {phase} has incorrect per-metre resource amounts.");
    }

    static void Check(bool success, string message)
    {
        if (!success) throw new Exception(message);
    }
}
