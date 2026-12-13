using System.Globalization;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class RailConstructionRecipe
{
    const string Wire = "SOVIET_CONSTRUCTION_WIRE_LAYING";
    const string NarrowWire = "SOVIET_CONSTRUCTION_NGRAIL_WIRING";
    const string Magnets = "SOVIET_CONSTRUCTION_MAGLEV_MAGNETS";
    static readonly HashSet<string> PowerPhases = new(StringComparer.OrdinalIgnoreCase) { Wire, NarrowWire, Magnets };
    static readonly string[] BridgeModelKeys = ["PRIMARY_MODEL", "SECONDARY_MODEL", "PILLAR_MODEL"];

    static bool IsPower(string token) => PowerPhases.Contains(token);
    static HashSet<string> Required(RailClassEntry? profile) =>
        (profile?.RequiredPhases ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);

    // Rebuild every launcher-managed amount from catalogue snapshots. The selected bridge type
    // supplies bridge structure; the selected class/power profile supplies track and wiring.
    // Tunnel excavation and lining come from the tunnel profile.
    internal static string Reprice(DefinitionDraft draft)
    {
        if (draft.Family is not ("rails" or "rail_bridges")) return draft.Text;
        string text = draft.Text;
        string? classId = InfrastructureEdit.Value(text, "RAIL_CLASS")?.ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(classId)) throw new IOException("Choose a rail class to calculate construction costs.");
        var railClass = draft.ReadRailClass(classId)
            ?? throw new IOException("Rail class " + classId + " has no installed profile; construction prices cannot be recalculated.");
        string form = (InfrastructureEdit.Value(text, "FORM") ?? (draft.Family == "rails" ? "SURFACE" : "BRIDGE")).ToUpperInvariant();
        string power = (InfrastructureEdit.Value(text, "POWER_MODE") ?? "NONE").ToUpperInvariant();
        bool tunnel = form == "TUNNEL";
        var required = Required(railClass);

        RailBridgeTypeEntry? installedBridgeType = null;
        RailBridgePriceProfile? fallbackBridgeType = null;
        IReadOnlyList<RoadPhase> bridgePhases = [];
        string runtime = Directory.GetParent(draft.Root)!.Parent!.FullName;
        if (draft.Family == "rail_bridges")
        {
            if (IsBlankBridgeDraft(draft)) return text;
            var match = RailBridgeTypeLibrary.Match(runtime, draft);
            installedBridgeType = match.Entry;
            if (installedBridgeType != null)
            {
                bridgePhases = ParseRecipe(installedBridgeType.ConstructionRecipe);
            }
            else
            {
                fallbackBridgeType = RailConstructionPrices.MatchBridge(draft);
                if (fallbackBridgeType != null) bridgePhases = fallbackBridgeType.Phases;
                else throw new IOException("This rail bridge does not match an installed or approved bridge price catalogue entry. Its construction recipe cannot be recalculated.");
            }
            var compatible = installedBridgeType?.CompatibleRailClasses ?? [];
            if (installedBridgeType != null && compatible.Count > 0 && !compatible.Contains(classId, StringComparer.OrdinalIgnoreCase))
                throw new IOException(installedBridgeType.Name + " does not publish a construction price for rail class " + classId + ".");
            if (fallbackBridgeType != null)
            {
                if (!fallbackBridgeType.CompatibleRailClasses.Contains(classId, StringComparer.OrdinalIgnoreCase))
                    throw new IOException(fallbackBridgeType.Name + " does not publish a construction price for rail class " + classId + ".");
            }
        }

        // Tunnel shells have their own portal and lining phases. Use the class's
        // surface track price when there is no dedicated tunnel price.
        var replacement = new List<RoadPhase>();
        RailPriceProfile? profile = null;
        if (tunnel) {
            profile = FindRailPrice(classId, "TUNNEL", power) ??
                RailConstructionPrices.Rails.FirstOrDefault(e => e.Class == classId && e.Form == "TUNNEL");
            var shell = profile ?? FindRailPrice("CONVENTIONAL_CONCRETE", "TUNNEL", "NONE")
                ?? throw MissingRailPrice(classId, form, power);
            replacement.AddRange(shell.Phases.Where(p => !IsTrack(p.Token) && !IsPower(p.Token)));
        }
        foreach (var phase in bridgePhases)
            if (!IsPower(phase.Token)) replacement.Add(phase);

        // Deck track has no ground ballast. The bridge catalogue supplies the
        // supports and deck separately, including their own display channels.
        string trackForm = draft.Family == "rail_bridges" ? "BRIDGE" : "SURFACE";
        profile ??= FindRailPrice(classId, trackForm, power)
            ?? RailConstructionPrices.Rails.FirstOrDefault(e => e.Class == classId && e.Form == trackForm);
        foreach (string token in required) {
            if (replacement.Any(p => p.Token == token)) continue;
            var phase = profile?.Phases.FirstOrDefault(p => p.Token == token)
                ?? throw MissingRailPrice(classId, form, power);
            replacement.Add(phase);
        }
        if (power == "NONE" && classId == "MONORAIL") {
            // Integrated equipment is bundled with the monorail beam.
            int beam = replacement.FindIndex(p => p.Token == "SOVIET_CONSTRUCTION_MONORAIL_BEAM_LAYING");
            if (beam >= 0) {
                var unpowered = replacement[beam].Scale(1);
                unpowered.Cost.Remove("ecomponents");
                replacement[beam] = unpowered;
            }
        }
        foreach (string token in ManagedPowerTokens(classId, power, required)) {
            if (replacement.Any(p => p.Token == token)) continue;
            var phase = bridgePhases.FirstOrDefault(p => p.Token == token)
                ?? profile?.Phases.FirstOrDefault(p => p.Token == token)
                ?? FindRailPrice(classId,"SURFACE","OVERHEAD")?.Phases.FirstOrDefault(p => p.Token == token)
                ?? throw MissingRailPrice(classId, form, power);
            replacement.Add(phase);
        }

        // Validate that required track phases and the requested power mode each occur once.
        foreach (string token in required)
            if (replacement.Count(phase => phase.Token.Equals(token, StringComparison.OrdinalIgnoreCase)) != 1)
                throw MissingRailPrice(classId, form, power);
        foreach (string token in ManagedPowerTokens(classId, power, required))
        {
            int count = replacement.Count(phase => phase.Token.Equals(token, StringComparison.OrdinalIgnoreCase));
            if (count > 1) throw new IOException("Construction catalogue repeats the " + token + " phase for " + classId + ".");
            if (count == 0) throw MissingRailPrice(classId, form, power);
        }

        string recipe = string.Concat(replacement.Select(phase => phase.Write(draft.Newline)));
        if (draft.Family == "rail_bridges")
            recipe = RailBridgeWidthCosts.ScaleCatalogueRecipe(recipe, text);
        return ConstructionResourceEdits.ReplacePhases(text,recipe);
    }

    // Kept for existing draft transitions; now delegates to the same catalogue-owned recalculation
    // used on open/save, so the current INI's amounts are never a donor.
    internal static string Update(DefinitionDraft draft, string next)
    {
        if (draft.Family is not ("rails" or "rail_bridges")) return next;
        var staged = new DefinitionDraft(draft.Root, draft.Family, draft.Source)
        {
            Text = next,
            NewDefinition = draft.NewDefinition,
            LibrarySource = draft.LibrarySource,
            LayoutAssets = draft.LayoutAssets,
            ImportedAssets = draft.ImportedAssets,
            BridgeModels = draft.BridgeModels
        };
        return Reprice(staged);
    }

    static RailPriceProfile? FindRailPrice(string classId, string form, string power) =>
        RailConstructionPrices.Rails.FirstOrDefault(entry => entry.Class.Equals(classId, StringComparison.OrdinalIgnoreCase) &&
            entry.Form.Equals(form, StringComparison.OrdinalIgnoreCase) && entry.Power.Equals(power, StringComparison.OrdinalIgnoreCase));

    static bool IsTrack(string token) => token is "SOVIET_CONSTRUCTION_RAILWAY_LAYING" or "SOVIET_CONSTRUCTION_NGRAIL_LAYING"
        or "SOVIET_CONSTRUCTION_MONORAIL_BEAM_LAYING" or "SOVIET_CONSTRUCTION_MAGLEV_STRUCTURE";

    static IOException MissingRailPrice(string classId, string form, string power) =>
        new($"No approved construction price source exists for rail class {classId}, form {form}, power mode {power}. The draft remains unchanged.");

    static bool IsBlankBridgeDraft(DefinitionDraft draft) => draft.NewDefinition &&
        !ConstructionResourceEdits.Phases.IsMatch(draft.Text) && BridgeModelKeys.All(key => string.IsNullOrWhiteSpace(draft.Get(key)));

    static IEnumerable<string> ManagedPowerTokens(string classId, string power, IReadOnlySet<string> required)
    {
        if (power == "OVERHEAD" || (power == "INTEGRATED" && classId is not ("METRO" or "MAGLEV" or "MONORAIL"))) yield return required.Contains("SOVIET_CONSTRUCTION_NGRAIL_LAYING") || classId == "NARROW_GAUGE" ? NarrowWire : Wire;
        else if (power == "INTEGRATED" && (classId == "MAGLEV" || required.Contains("SOVIET_CONSTRUCTION_MAGLEV_STRUCTURE"))) yield return Magnets;
    }

    static IReadOnlyList<RoadPhase> ParseRecipe(string recipe)
    {
        var phases = new List<RoadPhase>();
        foreach (Match block in ConstructionResourceEdits.Phases.Matches(recipe))
        {
            var costs = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var directive in InfrastructureDefinitions.Directives(block.Value).Where(row => row.Key == "$COST_RESOURCE"))
            {
                string[] parts = directive.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2 || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double amount) || !double.IsFinite(amount) || amount < 0)
                    throw new IOException("The installed bridge catalogue contains an invalid construction amount.");
                costs[parts[0]] = amount;
            }
            phases.Add(RoadPhase.FromBlock(block.Value, costs));
        }
        return phases;
    }
}
