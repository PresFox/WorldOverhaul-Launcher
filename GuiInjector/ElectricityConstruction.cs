using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

// Catalogue quantities describe one pylon. The game multiplies SEGMENT_LENGTH
// quantities by metres, so the definition and the validator need rates instead.
internal static class ElectricityConstruction
{
    // Only explicit edits to the phase table get a marker. It records the
    // distance represented by the edited rows so they survive a spacing change.
    const string Override = "# LAUNCHER_PYLON_COST_OVERRIDE";
    static readonly Regex OverrideLine = new(@"(?m)^" + Override + @"[ \t]+(?<model>\S+)[ \t]+(?<metres>\S+)[ \t]*(?:\r?\n|$)");
    static readonly Regex Amount = new(@"(?m)^(?<prefix>[ \t]*\$COST_RESOURCE[ \t]+\S+[ \t]+)(?<value>[^\s#]+)");

    internal static bool UsesPylon(DefinitionDraft draft)
    {
        if (draft.Family != "electricity" || draft.Get("INSTANT_CONSTRUCTION") != null) return false;
        // Legacy local models have no catalogue recipe. Cables can have a
        // PILLAR_DISTANCE too, but keep their own cable and trench phases.
        if (!draft.NewDefinition && draft.Get("ELECTRICITY_MODEL") == null) return false;
        string placement = draft.Flag("SUBCATEGORY_");
        return placement == "SUBCATEGORY_OVERHEAD" || (placement.Length == 0 && draft.Get("MAINTYPE") == "10");
    }

    internal static string? Spacing(DefinitionDraft draft) => draft.Get("PILLAR_DISTANCE") ?? draft.Get("PILLAR_SPACING");

    static decimal Distance(string? value)
    {
        if (!decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal distance) || distance <= 0)
            throw new IOException("Enter a pillar distance greater than zero to calculate overhead line costs.");
        return distance;
    }

    static string Scale(string text, decimal from, decimal to)
    {
        if (from == to) return text;
        return Amount.Replace(text, row => {
            if (!decimal.TryParse(row.Groups["value"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal value) || value < 0)
                throw new IOException("Invalid pylon construction amount.");
            decimal result = decimal.Round(value * from / to, 15);
            if (value > 0 && result == 0) throw new IOException("Pylon construction amount is too small.");
            return row.Groups["prefix"].Value + result.ToString("0.###############", CultureInfo.InvariantCulture);
        });
    }

    static string CatalogueRecipe(DefinitionDraft draft, string model)
    {
        string runtime = Directory.GetParent(draft.Root)!.Parent!.FullName;
        var matches = CatalogueFiles.Read(runtime, "electricity")
            .SelectMany(file => file.Entries.EnumerateArray().Where(e => CatalogueIdentity.Reference(e) == model)
                .Select(e => (Entry: e, file.EraSupported))).ToArray();
        if (matches.Length != 1 || !DefinitionCatalogueReferences.MatchesPlacement(matches[0].Entry, "electricity", draft.Text))
            throw new IOException("Choose a valid overhead pylon from the electricity catalogue.");
        // The native registry adds era-enabled recipes itself.
        if (matches[0].EraSupported) throw new IOException("Cannot price a pylon with separate era contributions.");
        var entry = matches[0].Entry;
        if (draft.Get("ELECTRICITY_VARIANT") is { Length: > 0 } variant) {
            if (!entry.TryGetProperty("variants", out var variants)) throw new IOException("Unknown electricity appearance: " + variant);
            var selected = variants.EnumerateArray().FirstOrDefault(v => v.GetProperty("id").GetString() == variant);
            if (selected.ValueKind != JsonValueKind.Object) throw new IOException("Unknown electricity appearance: " + variant);
            if (selected.TryGetProperty("construction_phases", out _)) entry = selected;
        }
        CatalogueRecipeEditor.Validate(JsonNode.Parse(entry.GetRawText())!.AsObject());
        var phases = RoadCatalogue.Phases(entry);
        if (phases.Count == 0 || phases.Any(p => p.Basis != "SEGMENT_LENGTH" || p.Cost.Count == 0))
            throw new IOException("The selected pylon needs a construction recipe with workdays and materials.");
        return string.Concat(phases.Select(p => p.Write(draft.Newline)));
    }

    internal static string WithoutOverride(string text) => OverrideLine.Replace(text, "");

    // Keep the original INI untouched in the draft until the user actually
    // edits something. In particular, never infer units from legacy INI amounts.
    internal static string Recipe(DefinitionDraft draft, bool perPylon = false)
    {
        string text = draft.Text;
        if (!UsesPylon(draft)) return text;
        string model = draft.Get("ELECTRICITY_MODEL") ?? "";
        if (model.Length == 0) throw new IOException("Choose a pylon to calculate construction costs.");
        decimal metres = perPylon ? 1 : Distance(Spacing(draft));
        var marker = OverrideLine.Match(text);
        if (marker.Success && marker.Groups["model"].Value == model) {
            var original = Distance(marker.Groups["metres"].Value);
            return OverrideLine.Replace(Scale(text, original, metres),
                _ => $"{Override} {model} {metres.ToString(CultureInfo.InvariantCulture)}{draft.Newline}");
        }
        string recipe = Scale(CatalogueRecipe(draft, model), 1, metres);
        return ConstructionResourceEdits.ReplacePhases(WithoutOverride(text), recipe);
    }

    internal static void Edit(DefinitionDraft draft, Func<string,string> edit)
    {
        if (!UsesPylon(draft)) { draft.Text = edit(draft.Text); return; }
        string text = WithoutOverride(edit(Recipe(draft, perPylon: true)));
        draft.Text = text + (text.EndsWith('\n') ? "" : draft.Newline) +
            $"{Override} {draft.Get("ELECTRICITY_MODEL")} 1{draft.Newline}";
    }
}
