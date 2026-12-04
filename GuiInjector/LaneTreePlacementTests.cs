using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class LaneTreePlacementTests
{
    internal static void Run(string runtime)
    {
        static void Check(bool value, string message) { if (!value) throw new Exception("Lane trees: " + message); }
        static void Reject(Action action, string message)
        {
            try { action(); } catch (IOException) { return; }
            throw new Exception("Lane trees accepted " + message);
        }
        var catalogue = new RoadCatalogue(runtime, "mid");
        string root = Path.Combine(runtime, "config/infrastructure");
        string surface = catalogue.Surfaces[0].Id;
        string Lane(string objects) => "$LANE\n# lane note\n$WIDTH 3\n$SURFACE " + surface + "\n$DIRECTION BOTH\n$SUPPORTS PEDESTRIANS\n$CROSSING NONE\n$FUTURE_LANE retained\n" + objects + "$LANE_ADD\n";
        const string tree = "$TREE\n$POSITION LEFT # anchor\n$OFFSET 0.3 # distance from edge\n$TREE_TYPE strom\n$TREE_HOLE_MODEL tree_hole_plain_6\n$DISTANCE 12 # authored\n$SIZE 60\n$GROWTH 1\n$FUTURE_TREE retained\n$TREE_ADD\n";
        const string otherTree = "$TREE\n$POSITION CENTER\n$TREE_TYPE topol\n$TREE_ADD\n";
        const string mesh = "$MESH\n$POSITION RIGHT\n$PROP_MODEL preserve_prop\n$FUTURE_MESH retained\n$MESH_ADD\n";
        string light = "$LIGHTS\n$POSITION LEFT\n$LIGHT_MODEL " + catalogue.Lights[0].Id + "\n$DISTANCE 22\n$LIGHTS_ADD\n";
        const string recipe = "$PHASE SOVIET_CONSTRUCTION_STEEL_LAYING\n# manual base\n$COST_RESOURCE steel 91\n$FUTURE_PHASE retained\n$PHASE SOVIET_CONSTRUCTION_STEEL_LAYING\n$COST_RESOURCE steel 7\n";
        string lane2 = Lane(otherTree);
        string original = "$INTERNAL_NAME lane_tree_fixture\n$NAME_STR \"Tree fixture\"\n$FUTURE_TOP retained\n$ROAD_LAYOUT_START\n" + Lane(tree + light + mesh) + lane2 + "$ROAD_LAYOUT_END\n" + recipe;
        RoadLayoutDraft Open(string text, string family = "roads")
        {
            var source = new InfrastructureDefinition(Path.Combine(root, family, "custom/lane_tree_fixture/road.ini"), "Tree fixture", "", "", false, text);
            var draft = new DefinitionDraft(root, family, source);
            var layout = new RoadLayoutDraft(draft, catalogue); draft.Layout = layout; return layout;
        }
        var layout = Open(original); var lane = layout.Lanes[0];
        var existing = layout.ReadLaneTree(lane)!;
        Check(existing.TreeType == "strom" && existing.Spacing == 12 && existing.Size == 60 && existing.Growth, "read authored tree");
        var implicitTree = layout.ReadLaneTree(layout.Lanes[1])!;
        Check(implicitTree.HoleId == LaneTreePlacement.ImplicitHoleId && implicitTree.Size == 125 && implicitTree.Growth && implicitTree.Spacing == 30, "current registry defaults");
        Check(layout.PreviewLaneTree(lane, existing.Copy()) == original, "no-op preview changed source");
        var candidate = layout.CreateLaneTree(lane, "pine1", existing);
        candidate.HoleId = LaneTreePlacement.NewHoleId; candidate.Offset = -.4; candidate.Spacing = 18.5; candidate.InitialScale = .6; candidate.Growth = false;
        string preview = layout.PreviewLaneTree(lane, candidate);
        Check(layout.Draft.Text == original && !layout.Changed && existing.TreeType == "strom", "preview mutated road or candidate origin");
        Check(preview.Contains(lane2) && preview.Contains(light) && preview.Contains(mesh) && preview.EndsWith(recipe), "unrelated lane/light/mesh/base recipe changed");
        Check(preview.Contains("$OFFSET -0.4 # distance from edge") && preview.Contains("$DISTANCE 18.5 # authored") && preview.Contains("$FUTURE_TREE retained"), "placement or unknown tokens/comments lost");
        layout.ReplaceLaneTree(lane, candidate);
        Check(layout.Draft.Text == preview && layout.Changed, "apply did not change only selected draft lane");
        layout.Apply(); Check(layout.Draft.Text == preview, "ordinary Apply rebuilt surgical edit");
        var reopen = Open(layout.Draft.Text); var reopened = reopen.ReadLaneTree(reopen.Lanes[0]);
        Check(reopened!.TreeType == "pine1" && reopened.Spacing == 18.5 && reopened.Size == candidate.Size && !reopened.Growth, "save/reopen placement");
        lane.Width = 3.2; layout.Apply();
        Check(layout.ReadLaneTree(lane)!.TreeType == "pine1" && layout.Draft.Text.Contains("$DISTANCE 18.5 # authored"), "width edit resurrected old Extra tree block");
        layout.ReplaceLaneTree(lane, null); layout.Apply();
        Check(layout.ReadLaneTree(lane) == null && layout.ReadLaneTree(layout.Lanes[1])!.TreeType == "topol" && layout.Draft.Text.Contains(light) && layout.Draft.Text.Contains(mesh), "None removed other lane or nested object");
        string removed = layout.Draft.Text; layout.ReplaceLaneTree(lane, null); layout.Apply(); Check(layout.Draft.Text == removed, "repeated None not idempotent");
        lane.Width = 3.5; layout.Apply(); Check(layout.ReadLaneTree(lane) == null, "later layout edit resurrected removed tree");
        var fresh = layout.CreateLaneTree(lane, "strom");
        Check(fresh.HoleId == "tree_hole_default_8" && fresh.Position == "CENTER" && fresh.Offset == 0 && fresh.Spacing == 30 && fresh.Size == 1 && !fresh.Growth, "new UI defaults");
        layout.ReplaceLaneTree(lane, fresh); layout.Apply();
        Check(layout.ReadLaneTree(lane)!.HoleId == "tree_hole_default_8", "default plain soil not written explicitly");
        fresh.InitialScale = .2; Check(fresh.Size == 125 && Math.Abs(fresh.InitialScale - .2) < 1e-9, "20% native conversion");
        fresh.InitialScale = 1; Check(fresh.Size == 1 && fresh.InitialScale == 1, "Mature native conversion");
        fresh.InitialScale = .6; Check(fresh.Size == 63 && Math.Abs(fresh.InitialScale - .5968) < 1e-9, "quantized native conversion");
        Reject(() => fresh.InitialScale = .1, "undersized tree");
        Reject(() => fresh.InitialScale = double.NaN, "nonfinite scale");
        Reject(() => layout.ReplaceLaneTree(new RoadLane(), fresh), "foreign lane");
        var invalid = fresh.Copy(); invalid.Size = 0; Reject(() => layout.PreviewLaneTree(lane, invalid), "native zero size");
        invalid = fresh.Copy(); invalid.Spacing = 0; Reject(() => layout.PreviewLaneTree(lane, invalid), "zero spacing");
        invalid = fresh.Copy(); invalid.Offset = double.NaN; Reject(() => layout.PreviewLaneTree(lane, invalid), "nonfinite offset");
        invalid = fresh.Copy(); invalid.TreeType = "bad\n$TOKEN"; Reject(() => layout.PreviewLaneTree(lane, invalid), "injected token");
        var multiple = Open(original.Replace(tree, tree + tree));
        Reject(() => multiple.ReadLaneTree(multiple.Lanes[0]), "ambiguous repeated placements");
        Reject(() => multiple.ReplaceLaneTree(multiple.Lanes[0], null), "deleting ambiguous placements");
        Check(multiple.Draft.Text == original.Replace(tree, tree + tree), "ambiguous lane changed on rejection");
        Check(RoadLayoutDraft.TreeUnavailableReason(new RoadLane { Width = 4.6, Vehicles = true }) != null &&
              RoadLayoutDraft.TreeUnavailableReason(new RoadLane { Width = 4.6, Special = "tram" }) != null &&
              RoadLayoutDraft.TreeUnavailableReason(new RoadLane { Width = 4.6, OtherSupports = ["RAIL_VEHICLES"] }) != null &&
              RoadLayoutDraft.TreeUnavailableReason(new RoadLane { Width = 1.9, Pedestrians = true }) != null &&
              RoadLayoutDraft.TreeUnavailableReason(new RoadLane { Width = 2, Pedestrians = true }) == null &&
              RoadLayoutDraft.TreeUnavailableReason(new RoadLane { Width = 3 }, true) != null, "eligibility differs from registry/width rules");
        var compact = Open(original.Replace(tree, "$TREE\n$POSITION LEFT\n$TREE_TYPE strom\n$TREE_ADD\n"));
        var compactValue = compact.ReadLaneTree(compact.Lanes[0])!; compactValue.Offset = .2;
        string compactPreview = compact.PreviewLaneTree(compact.Lanes[0], compactValue);
        string compactBlock = Regex.Match(compactPreview, @"(?ms)^\$TREE\n.*?^\$TREE_ADD").Value;
        Check(!compactBlock.Contains("$SIZE") && !compactBlock.Contains("$GROWTH") && !compactBlock.Contains("$DISTANCE") && !compactBlock.Contains("$TREE_HOLE_MODEL"), "unrelated defaults unnecessarily materialized");
        var dup = Open(original.Replace("$DISTANCE 12 # authored", "$DISTANCE 12 # authored\n$DISTANCE 17 # retain comment"));
        var dupValue = dup.ReadLaneTree(dup.Lanes[0])!; dupValue.Spacing = 16;
        string dupBlock = Regex.Match(dup.PreviewLaneTree(dup.Lanes[0], dupValue), @"(?ms)^\$TREE\n.*?^\$TREE_ADD").Value;
        Check(Regex.Matches(dupBlock, @"(?m)^\$DISTANCE\b").Count == 1 && dupBlock.Contains("# retain comment"), "spacing duplicate/comment handling");
        Console.WriteLine("PASS: lane tree isolation, local preview/None, placement round-trip, native size/defaults, preserved blocks/base recipes, eligibility and ambiguous-block rejection.");
    }
}
