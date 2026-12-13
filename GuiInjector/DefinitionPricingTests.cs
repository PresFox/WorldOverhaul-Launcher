using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

// Exercise every listed definition without ever writing into definition discovery.
internal static class DefinitionPricingTests
{
    internal static void Run(string runtime, string output)
    {
        string root = Path.Combine(runtime, "config/infrastructure");
        Directory.CreateDirectory(output);
        var errors = new List<string>();
        var report = new List<object>();
        var regular = new RoadCatalogue(runtime, requireTopPreviews:false);
        var footpaths = new RoadCatalogue(runtime, requireTopPreviews:false, footpath:true);
        static string Rows(string text) => string.Join("\n", InfrastructureDefinitions.Directives(text)
            .Where(d => d.Key is "$PHASE" or "$COST_RESOURCE" or "$AMOUNT_BASIS" or "$SHOW" or "$ACTIVE_FROM_YEAR" or "$ACTIVE_BEFORE_YEAR"));
        foreach (var (family, _) in InfrastructureDefinitions.Families)
        {
            // Hidden ramp templates still need a structural and a surface price.
            var definitions = InfrastructureDefinitions.Read(root, family);
            int passed = 0;
            foreach (var source in definitions)
            {
                string key = family + "/" + RoadText.Get(source.Original,"INTERNAL_NAME");
                DefinitionDraft Open(string text) {
                    var draft = new DefinitionDraft(root, family, source with { Original=text });
                    if (draft.Get("IS_RAMP")==null && family is ("roads" or "footpaths" or "road_bridges" or "road_tunnels" or "foot_bridges" or "foot_tunnels"))
                        draft.Layout = new RoadLayoutDraft(draft, family=="footpaths"?footpaths:regular);
                    return draft;
                }
                try {
                    var draft = Open(source.Original);
                    string candidate = draft.PreviewText(), expected = Rows(candidate);
                    if (family=="road_bridges" && draft.Get("IS_RAMP")!=null) {
                        var ramp = new RoadLayoutDraft(draft,regular);
                        var deck = ramp.BridgeType ?? throw new IOException("Unpriced ramp deck.");
                        double workers = deck.Phases.Sum(p=>p.Cost.GetValueOrDefault("workers")) * ramp.BridgeWidth / deck.Width
                            + ramp.Lanes.Sum(lane=>lane.Width * regular.Surfaces.Single(s=>s.Id==lane.Surface)
                                .Phases.Sum(p=>p.Cost.GetValueOrDefault("workers")));
                        double actual = InfrastructureDefinitions.Directives(candidate)
                            .Where(d=>d.Key=="$COST_RESOURCE" && d.Value.StartsWith("workers ",StringComparison.Ordinal))
                            .Sum(d=>RoadText.Numeric(d.Value[8..]));
                        if (Math.Abs(workers-actual)>1e-6) throw new IOException("Ramp deck and lane prices disagree.");
                    }
                    if (draft.Dirty) throw new IOException("Opening the price table dirtied the draft.");
                    if (family is "conveyors" or "factory_connections") {
                        if (expected.Length > 0) throw new IOException("Era recipe was baked into the INI.");
                    } else if (draft.Get("INSTANT_CONSTRUCTION")==null && !ConstructionResourceEdits.HasWorkers(candidate))
                        throw new IOException("Missing workdays.");
                    string poisoned = Regex.Replace(source.Original, @"(?m)^(\s*\$COST_RESOURCE\s+\S+\s+)\S+", "$1 9876")
                        + "\n$PHASE SOVIET_CONSTRUCTION_STEEL_LAYING\n$COST_RESOURCE workers 9999\n";
                    var edited = Open(poisoned);
                    if (Rows(edited.PreviewText())!=expected) throw new IOException("Retained stale costs or an obsolete phase.");
                    edited.Set("COST_BUILD_MODIFY","1.5");
                    string modified = edited.PreviewText();
                    if (Rows(modified)!=expected || InfrastructureEdit.Modifier(modified)!=1.5m)
                        throw new IOException("Cost modifier was applied to the base.");
                    if (Rows(Open(modified).PreviewText())!=expected) throw new IOException("Costs changed on reopen.");
                    // Existing widths and speeds can predate today's placement limits.
                    // Exercise the same corrections in memory as in the actual editor.
                    string? adjustment = null;
                    if (edited.Layout is {} layout) {
                        string? previous = edited.Get("MAX_DRIVING_SPEED");
                        layout.ClampDrivingSpeed();
                        if (previous != edited.Get("MAX_DRIVING_SPEED")) adjustment = "Speed";
                        if (layout.Bridge && layout.BridgeWidth < layout.RequiredBridgeWidth) {
                            layout.BridgeWidth = layout.RequiredBridgeWidth;
                            layout.Apply();
                            adjustment = "Deck width";
                        }
                    }
                    if (family == "rail_bridges" && !RailDefinitionKind.IsGuidewayClass(edited.Get("RAIL_CLASS"))) {
                        double minimum = RailBridgeClearance.Calculate(edited).MinimumWidth;
                        if (RailBridgeWidth.Read(edited).WidthMetres < minimum) {
                            RailBridgeWidth.Set(edited, Math.Ceiling(minimum*2)/2 + .5);
                            adjustment = "Rail deck width";
                        }
                    }
                    report.Add(new { key, source.Path, candidate, adjustment });
                    string after = edited.PreviewText();
                    if (after.Contains("workers 9999") || Rows(edited.ValidateSave())!=Rows(after))
                        throw new IOException("Save and projection differ.");
                    ++passed;
                } catch (Exception ex) { errors.Add(key+" "+ex.Message); }
            }
            Console.WriteLine($"{family} {passed}/{definitions.Count}");
        }
        File.WriteAllText(Path.Combine(output,"pricing.json"),JsonSerializer.Serialize(report));
        if (errors.Count>0) throw new IOException(string.Join(Environment.NewLine,errors));
        if (report.Count==0) throw new IOException("No definition prices checked.");
    }
}
