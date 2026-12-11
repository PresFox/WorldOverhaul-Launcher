namespace WorldOverhaul.Injector;

// The installation supplies the rates. The draft keeps ownership of its bridge
// structure, while the selected class and electrification supply the rail phases.
internal static class RailConstructionRecipe
{
    const string Wire = "SOVIET_CONSTRUCTION_WIRE_LAYING";
    const string NarrowWire = "SOVIET_CONSTRUCTION_NGRAIL_WIRING";
    const string Magnets = "SOVIET_CONSTRUCTION_MAGLEV_MAGNETS";

    sealed record Phase(string Token, System.Text.RegularExpressions.Match Block, string Recipe)
    {
        internal IReadOnlyList<(string Key, string Value)> Members => InfrastructureDefinitions.Directives(Block.Value);
    }

    static IEnumerable<Phase> Phases(string text) => ConstructionResourceEdits.Phases.Matches(text)
        .Select(block => new Phase(RoadText.Get(block.Value, "PHASE") ?? "", block, text));

    static bool IsPower(string token) => token is Wire or NarrowWire or Magnets;
    static bool IsManaged(Phase phase, IReadOnlySet<string> required) => required.Contains(phase.Token) || IsPower(phase.Token);
    static bool IsTrack(Phase phase) => (phase.Token is "SOVIET_CONSTRUCTION_RAILWAY_LAYING" or
        "SOVIET_CONSTRUCTION_NGRAIL_LAYING" or "SOVIET_CONSTRUCTION_MONORAIL_BEAM_LAYING" or
        "SOVIET_CONSTRUCTION_MAGLEV_STRUCTURE") || phase.Members.Contains(("$SHOW", "0"));

    internal static string WithoutSelection(string recipe, RailClassEntry? railClass)
    {
        var required = Required(railClass);
        foreach (var phase in Phases(recipe).Reverse())
            if (IsManaged(phase, required))
                recipe = recipe.Remove(phase.Block.Index, phase.Block.Length);
        return recipe;
    }

    static HashSet<string> Required(RailClassEntry? profile) =>
        (profile?.RequiredPhases ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);

    internal static string Update(DefinitionDraft draft, string next, RailClassEntry? selected, bool refreshTrack = false)
    {
        if (draft.Family is not ("rails" or "rail_bridges")) return next;
        string form = InfrastructureEdit.Value(next, "FORM")?.ToUpperInvariant() ?? (draft.Family == "rails" ? "SURFACE" : "BRIDGE");
        string? classId = (selected?.Id ?? InfrastructureEdit.Value(next, "RAIL_CLASS"))?.ToUpperInvariant();
        string power = InfrastructureEdit.Value(next, "POWER_MODE")?.ToUpperInvariant() ?? "NONE";
        string previousPower = draft.Get("POWER_MODE")?.ToUpperInvariant() ?? "NONE";
        bool classChanged = !string.Equals(classId, draft.Get("RAIL_CLASS"), StringComparison.OrdinalIgnoreCase);
        bool powerChanged = power != previousPower;
        if (!classChanged && !powerChanged && !refreshTrack) return next;

        var required = Required(selected);
        var previousRequired = Required(classChanged ? draft.ReadRailClass() : selected);
        var definitions = InfrastructureDefinitions.Read(draft.Root, draft.Family)
            .Concat(InfrastructureDefinitions.Read(draft.Root, draft.Family == "rails" ? "rail_bridges" : "rails"))
            .Where(item => !item.Disabled && item.Error == null)
            .Select(item => (Class: RoadText.Get(item.Original, "RAIL_CLASS")?.ToUpperInvariant(),
                Form: RoadText.Get(item.Original, "FORM")?.ToUpperInvariant(),
                Power: RoadText.Get(item.Original, "POWER_MODE")?.ToUpperInvariant() ?? "NONE",
                Phases: Phases(item.Original).ToArray())).ToArray();
        var matches = definitions.Where(item => item.Class == classId &&
            item.Phases.Any(phase => required.Contains(phase.Token) && HasResources(phase))).ToArray();
        var trackDonors = matches.Where(item => item.Form == form)
            .ToArray();
        // A tunnel without its own track rates still uses surface track beside
        // its separately priced excavation and tunnel lining.
        if (form == "TUNNEL" && trackDonors.Length == 0)
            trackDonors = matches.Where(item => item.Form == "SURFACE").ToArray();
        var trackDonor = trackDonors.FirstOrDefault(item => item.Power == power);
        if (trackDonor.Phases == null) trackDonor = trackDonors.FirstOrDefault(item => item.Power == "NONE");
        if (trackDonor.Phases == null) trackDonor = trackDonors.FirstOrDefault();
        bool integratedChange = powerChanged && (power == "INTEGRATED" || previousPower == "INTEGRATED") &&
            trackDonors.Any(item => item.Power == "INTEGRATED");
        bool updateTrack = refreshTrack || classChanged || integratedChange;
        var existing = Phases(next).ToArray();
        bool separateStructure = existing.Any(phase => !IsManaged(phase, previousRequired) &&
            !IsManaged(phase, required) && phase.Members.Any(row => row.Key == "$SHOW" && row.Value is "2" or "3"));
        var incomingTrack = trackDonor.Phases?.Where(phase => required.Contains(phase.Token) && HasResources(phase))
            .DistinctBy(phase => phase.Token, StringComparer.OrdinalIgnoreCase).ToList() ?? [];
        string wiring = classId == "NARROW_GAUGE" || required.Contains("SOVIET_CONSTRUCTION_NGRAIL_LAYING") ? NarrowWire : Wire;
        string? powerToken = power switch {
            "OVERHEAD" => wiring,
            "INTEGRATED" when classId == "MAGLEV" || required.Contains("SOVIET_CONSTRUCTION_MAGLEV_STRUCTURE") => Magnets,
            "INTEGRATED" when trackDonor.Power != "INTEGRATED" || trackDonor.Phases?.Any(phase => phase.Token == wiring) == true => wiring,
            _ => null
        };
        var powerDonor = powerToken == null ? null : definitions.Where(item => item.Power == power &&
                (item.Class == classId || (power == "OVERHEAD" && item.Form == form)))
            .OrderBy(item => item.Class == classId ? item.Form == form ? 0 : 1 : 2)
            .SelectMany(item => item.Phases).FirstOrDefault(phase => phase.Token == powerToken && HasResources(phase));
        var edits = new List<(Phase Current, Phase? Replacement)>();
        var retained = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var outgoingTrack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var phase in existing) {
            if (IsPower(phase.Token)) {
                if (phase.Token != powerToken || (powerChanged && power != "NONE" && previousPower != "NONE"))
                    edits.Add((phase, null));
                else if (retained.Add(phase.Token) && powerDonor != null && (classChanged || refreshTrack))
                    edits.Add((phase, powerDonor));
                continue;
            }
            if (!required.Contains(phase.Token)) {
                if (previousRequired.Contains(phase.Token) && IsTrack(phase) && outgoingTrack.Add(phase.Token)) {
                    // Reuse the outgoing track's position and render channels when
                    // the new class uses a different track phase token.
                    var replacement = incomingTrack.FirstOrDefault(candidate => IsTrack(candidate) &&
                        !existing.Any(current => current.Token.Equals(candidate.Token, StringComparison.OrdinalIgnoreCase)));
                    if (replacement != null) {
                        incomingTrack.Remove(replacement);
                        retained.Add(replacement.Token);
                    }
                    edits.Add((phase, replacement));
                }
                continue;
            }
            if (!retained.Add(phase.Token) || !updateTrack) continue;
            var donor = incomingTrack.FirstOrDefault(item => item.Token == phase.Token);
            if (donor == null) continue;
            incomingTrack.Remove(donor);
            edits.Add((phase, donor));
        }

        string newline = next.Contains("\r\n") ? "\r\n" : "\n";
        string Serialize(Phase phase, Phase? current = null) {
            // Normalize at the donor's original phase ownership before changing
            // SHOW channels; a combined donor can become a pure track phase.
            var members = InfrastructureDefinitions.Directives(RailBridgeWidthCosts.NormalizeDonorPhase(phase.Block.Value, phase.Recipe));
            bool isTrack = required.Contains(phase.Token);
            var channels = isTrack && current != null
                ? current.Members.Where(row => row.Key == "$SHOW").ToArray() : [];
            var rows = members.Where(row => row.Key is "$PHASE" or "$COST_RESOURCE" or "$AMOUNT_BASIS" or
                "$ACTIVE_FROM_YEAR" or "$ACTIVE_BEFORE_YEAR" or "$SHOW");
            if (isTrack && (channels.Length > 0 || separateStructure))
                rows = rows.Where(row => row.Key != "$SHOW" || (channels.Length == 0 && row.Value is not ("2" or "3")));
            // Metro's third rail and the monorail supply are included in their
            // installed track phase, unlike maglev's separate magnets phase.
            if (isTrack && power != "INTEGRATED" && trackDonor.Power == "INTEGRATED" && (classId is "METRO" or "MONORAIL"))
                rows = rows.Where(row => row.Key != "$COST_RESOURCE" ||
                    !string.Equals(row.Value.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(),
                        "ecomponents", StringComparison.OrdinalIgnoreCase));
            retained.Add(phase.Token);
            string block = string.Concat(rows.Concat(channels).Select(row => row.Key + " " + row.Value + newline));
            return draft.Family == "rail_bridges" ? RailBridgeWidthCosts.ScaleDonorPhase(block, next) : block;
        }
        foreach (var (current, replacement) in edits.AsEnumerable().Reverse()) {
            string block = (replacement == null ? "" : Serialize(replacement, current)) +
                ConstructionResourceEdits.WithoutPhase(current.Block.Value);
            next = next.Remove(current.Block.Index, current.Block.Length).Insert(current.Block.Index, block);
        }

        var additions = (updateTrack ? incomingTrack : Enumerable.Empty<Phase>()).Concat(powerDonor == null ? [] : [powerDonor])
            .Where(phase => !retained.Contains(phase.Token)).Select(phase => Serialize(phase)).ToArray();
        if (additions.Length > 0) {
            int position = Phases(next).LastOrDefault()?.Block is {} end ? end.Index + end.Length : next.Length;
            next = next.Insert(position, (position > 0 && next[position - 1] != '\n' ? newline : "") + string.Concat(additions));
        }
        foreach (string token in required)
            if (retained.Add(token)) next = ConstructionResourceEdits.AddPhase(next, token);
        if (powerToken != null && retained.Add(powerToken))
            next = ConstructionResourceEdits.AddPhase(next, powerToken);
        return next;
    }

    static bool HasResources(Phase phase) => phase.Members.Any(row => row.Key == "$COST_RESOURCE");
}
