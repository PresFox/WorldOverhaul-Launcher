using System.Globalization;
using System.Text.Json;

namespace WorldOverhaul.Injector;

// Keep the open file as the conflict/dirty baseline. Rebuild the priced candidate
// from the current selections for the table, native projection and both saves.
// Only the native projection adds the selected era's work to this base.
internal static class DefinitionPricing
{
    internal static string BaseText(DefinitionDraft draft, bool perPylon = false)
    {
        if (ElectricityConstruction.UsesPylon(draft))
            return ElectricityConstruction.Recipe(draft, perPylon);
        if (draft.Family is "rails" or "rail_bridges")
            return RailConstructionRecipe.Reprice(draft);

        string text = draft.Family == "electricity" ? ElectricityConstruction.WithoutOverride(draft.Text) : draft.Text;
        if (draft.Family is "conveyors" or "factory_connections" || draft.IsEmptyNewLayout)
            return ConstructionResourceEdits.ReplacePhases(text, "");

        List<RoadPhase> phases;
        switch (draft.Family) {
            case "roads": case "footpaths": case "road_bridges":
            case "foot_bridges": case "road_tunnels": case "foot_tunnels":
                // Save-as-copy and review exports can arrive without a UI layout.
                var layout = draft.Layout ?? new RoadLayoutDraft(draft,
                    new RoadCatalogue(Runtime(draft), requireTopPreviews:false, footpath:draft.Family=="footpaths"));
                phases = draft.Family switch {
                    "foot_bridges" => UtilityConstruction.Recipe(draft),
                    "foot_tunnels" or "road_tunnels" => RoadCatalogue.Phases(Structures.Value.GetProperty(draft.Family)),
                    _ => []
                };
                phases.AddRange(layout.Recipe());
                break;
            case "airports":
                phases = Airport(draft);
                break;
            case "cableways":
                // Cableways have a local wire material and instant construction.
                if (draft.Get("INSTANT_CONSTRUCTION") == null)
                    throw new IOException("No construction catalogue is available for a non-instant cableway.");
                phases = [];
                break;
            default:
                phases = UtilityConstruction.Recipe(draft);
                break;
        }
        if (phases.Count == 0 && draft.Get("INSTANT_CONSTRUCTION") == null)
            throw new IOException("The current selection has no base construction recipe. Check its catalogue entry.");
        return ConstructionResourceEdits.ReplacePhases(text, string.Concat(phases.Select(p => p.Write(draft.Newline))));
    }

    private static string Runtime(DefinitionDraft draft) => Directory.GetParent(draft.Root)!.Parent!.FullName;

    private static List<RoadPhase> Airport(DefinitionDraft draft)
    {
        // A paved runway/taxiway already prices the gravel course. Its base,
        // Siberian variant and edge textures are not additional parallel lanes.
        var id = draft.Get("SURFACE") is {Length: > 0} surface ? surface : draft.Get("BASE_SURFACE");
        if (string.IsNullOrEmpty(id)) throw new IOException("Choose a runway or taxiway surface.");
        if (!double.TryParse(draft.Get("WIDTH"), NumberStyles.Float, CultureInfo.InvariantCulture, out double width)
            || !double.IsFinite(width) || width <= 0)
            throw new IOException("Enter a positive runway or taxiway width.");
        var file = CatalogueFiles.Read(Runtime(draft), "surfaces").Single();
        var entries = file.Entries.EnumerateArray().Where(e => CatalogueIdentity.Reference(e) == id).ToArray();
        if (entries.Length != 1) throw new IOException("Missing or ambiguous airport surface " + id + ".");
        if (file.EraSupported) return [];
        return RoadCatalogue.Phases(entries[0]).Select(p => p.Scale(width)).ToList();
    }

    // These native structures predate the selectable bridge library. Keep their
    // approved per-portal and per-metre rates independent of the file being edited.
    private static readonly Lazy<JsonElement> Structures = new(() => {
        using var stream = typeof(DefinitionPricing).Assembly.GetManifestResourceStream("StructureConstructionPrices.json")
            ?? throw new IOException("Missing structural construction catalogue.");
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.Clone();
    });

    internal static List<RoadPhase> LegacyBridgeStructure(DefinitionDraft draft, double width)
    {
        string id = draft.Get("CONVERSION_GROUP") ?? "";
        if (!Structures.Value.TryGetProperty(id, out var item) || !item.TryGetProperty("reference_width_m", out var reference))
            throw new IOException("Choose a bridge type with a catalogue construction recipe.");
        if (!double.IsFinite(width) || width <= 0) throw new IOException("The bridge deck needs a positive width.");
        return RoadCatalogue.Phases(item).Select((p, index) => p.Scale(width / reference.GetDouble()) with {
            Occurrence = index, Role = "bridge structure"
        }).ToList();
    }
}
