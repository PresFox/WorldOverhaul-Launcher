using System.Numerics;
using WorldOverhaul.BuildingEditor.Graphs;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class BuildingRoutingOverlayTests
{
    public static void PairedThroughAisles()
    {
        static GraphNode Node(string id, double x, double z, string role, int? door = null) =>
            new(id, new(x, 0, z), "ground", role, door, role == "place" ? id : "", 0, "");
        static GraphPlace Bay(GraphNode n) =>
            new(n.Id, n.Id, "noflip", "noflip", 0, 1, n.Position, n.Position, [], [], []);
        static GraphLane Lane(string from, string to) =>
            new($"{from}-{to}", from, to, [], 3, null, null, "", null, null, 0);

        var a = Node("a", -10, 20, "place");
        var b = Node("b", 10, 20, "place");
        // Each physical aisle has separate arrival and departure records. They overlap
        // for six metres, travel in the same direction, and serve both bays.
        var graph = new BuildingGraphSnapshot([], [
            new(0, "both", new(0, 0, 0), 0, -1, "ground", 1),
            new(1, "both", new(0, 0, 40), 0, 1, "ground", 0)
        ], [Bay(a), Bay(b)], [
            Node("in0", -2, 0, "door-in", 0), Node("out0", 2, 0, "door-out", 0),
            Node("in1", 2, 40, "door-in", 1), Node("out1", -2, 40, "door-out", 1),
            Node("s0", -2.15, 23, "split"), Node("m1", -1.85, 17, "merge"),
            Node("s1", 2.15, 17, "split"), Node("m0", 1.85, 23, "merge"), a, b
        ], [
            Lane("in0", "s0"), Lane("s0", "a"), Lane("s0", "b"),
            Lane("in1", "s1"), Lane("s1", "a"), Lane("s1", "b"),
            Lane("a", "m0"), Lane("b", "m0"), Lane("m0", "out0"),
            Lane("a", "m1"), Lane("b", "m1"), Lane("m1", "out1")
        ]);
        var red = RoutingColors.Guide(RoutingColors.IncomingLane);
        var green = RoutingColors.Guide(RoutingColors.OutgoingLane);
        foreach (var fixture in new[] { graph, graph with { Doors = graph.Doors.Reverse().ToArray(), Lanes = graph.Lanes.Reverse().ToArray() } })
        {
            var usage = new BuildingGraphLaneUsage(fixture);
            var aisles = SharedThroughAisles.Build(fixture, usage);
            Check.Equal(2, aisles.Count, "Both physical aisles are covered");
            Check.Require(aisles.Single(row => row.FromDoor == 0 && row.ToDoor == 1).LaneIds.SetEquals(["in0-s0", "m1-out1"])
                && aisles.Single(row => row.FromDoor == 1 && row.ToDoor == 0).LaneIds.SetEquals(["in1-s1", "m0-out0"]),
                "Each overview aisle replaces exactly its co-directional shared records");

            var overview = new BuildingRoutingOverlay(fixture, usage, null, false, RoutingLayers.Lanes).Guides;
            foreach (var (centreX, direction, colour) in new[] { (-2f, 1, red), (2f, -1, green) })
            {
                foreach (float z in new[] { .1f, 18.5f, 21.5f, 39.9f })
                foreach (float x in new[] { centreX - 1.45f, centreX + 1.45f })
                {
                    var covering = overview.Quads.Where(q => q.Corners.Min(c => c.X) < x && x < q.Corners.Max(c => c.X) &&
                        q.Corners.Min(c => c.Z) < z && z < q.Corners.Max(c => c.Z)).ToList();
                    Check.Equal(1, covering.Count, "The overview presents one surface at each sampled point of the aisle");
                    Check.Equal(colour, covering[0].Color with { W = 1 }, "The entire width keeps its direction colour");
                }
                // A matched pair of diagonal strokes meets at an arrow tip. Centreline
                // dashes cannot satisfy this check, even when they point along the aisle.
                var diagonals = overview.Lines.Where(l => Math.Abs(l.B.X - centreX) < .01f &&
                    Math.Abs(l.A.X - l.B.X) > .05f).ToArray();
                Check.Require(diagonals.Any(l => (l.B.Z - l.A.Z) * direction > 0 &&
                    diagonals.Any(r => r.B == l.B && (r.A.X - centreX) * (l.A.X - centreX) < 0)),
                    "Travel arrows point from the entrance of the aisle toward the paired exit");
            }
        }

        bool DrawsForwardAisle(BuildingGraphSnapshot changed) =>
            SharedThroughAisles.Build(changed, new BuildingGraphLaneUsage(changed)).Any(row => row.FromDoor == 0);
        var gap = graph with { Nodes = graph.Nodes.Select(n => n.Id == "s0" ? n with { Position = new(-2.15, 0, 12) } : n).ToArray() };
        Check.Require(!DrawsForwardAisle(gap), "A gap in shared coverage cannot become through pavement");
        foreach (var detour in new[] { new GraphPoint(-2, 3, 10), new GraphPoint(-7, 0, 10) })
        {
            var bent = graph with { Lanes = graph.Lanes.Select(l => l.Id == "in0-s0" ? l with { Points = [detour] } : l).ToArray() };
            Check.Require(!DrawsForwardAisle(bent), "An authored change of height or lateral bend retains its own shape");
        }
    }

    public static void DirectionalSurfaces()
    {
        static GraphNode Node(string id, double x, double z, string role, int? door = null) =>
            new(id, new(x, 0, z), "ground", role, door, role == "place" ? id : "", 0, "");
        static GraphPlace Place(GraphNode n) =>
            new(n.Id, n.Id, "noflip", "noflip", 0, 1, n.Position, n.Position, [], [], []);
        static GraphLane Lane(string from, string to) =>
            new($"{from}-{to}", from, to, [], 4, null, null, "", null, null, 0);

        var left = Node("a", -8, 16, "place");
        var right = Node("b", 8, 16, "place");
        var graph = new BuildingGraphSnapshot([], [
            new(0, "in", new(0, 0, 0), 0, -1, "ground", null),
            new(1, "out", new(0, 0, 18), 0, 1, "ground", null)
        ], [Place(left), Place(right)], [
            Node("in", 0, 0, "door-in", 0), Node("split", 0, 12, "split"), left, right,
            Node("merge", 0, 4, "merge"), Node("out", 0, 18, "door-out", 1)
        ], [
            Lane("in", "split"), Lane("split", "a"), Lane("split", "b"),
            Lane("a", "merge"), Lane("b", "merge"), Lane("merge", "out")
        ]);
        var red = RoutingColors.Guide(RoutingColors.IncomingLane);
        var green = RoutingColors.Guide(RoutingColors.OutgoingLane);
        Check.Require(red.X > red.Y && green.Y > green.X, "The incoming fill is red and outgoing fill is green");
        foreach (var fixture in new[] { graph, graph with { Lanes = graph.Lanes.Reverse().ToArray() } })
        {
            var overview = new BuildingRoutingOverlay(fixture).Guides;
            // Both shared aisles run parallel to Z at x=0, with a 4 m width.
            // Sample the top fill at their private ends and across their physical overlap.
            Vector4? Surface(float x, float z)
            {
                var quad = overview.Quads.LastOrDefault(q => q.Corners.Min(c => c.X) < x && x < q.Corners.Max(c => c.X)
                    && q.Corners.Min(c => c.Z) < z && z < q.Corners.Max(c => c.Z));
                if (quad == null) return null;
                Check.Require(quad.Color.W is >= .70f and < 1f, "The road fill is strongly visible but translucent");
                return quad.Color with { W = 1 };
            }
            foreach (float x in new[] { -1.99f, -.01f, .01f, 1.99f })
            {
                Check.Require(Surface(x, 2) == red && Surface(x, 16) == green, "An isolated role fills the authored width");
                Check.Require(Surface(x, 8) == (x < 0 ? red : green), "Each direction owns a visible half at the overlap");
            }
            Check.Require(Surface(-2.01f, 8) == null && Surface(2.01f, 8) == null, "The overlap stays within its pavement");
            Check.Require(overview.Lines.Any(line => line.Color == RoutingColors.Guide(RoutingColors.Approach)),
                "The single-bay access lines retain their own colour");
            Check.Require(overview.Handles.Any(h => h.Point.Z == 0 && h.Color == RoutingColors.Guide(RoutingColors.Entrance)) &&
                overview.Handles.Any(h => h.Point.Z == 18 && h.Color == RoutingColors.Guide(RoutingColors.Exit)),
                "Door symbols retain their entrance and exit colours");
        }

        var usage = new BuildingGraphLaneUsage(graph);
        foreach (var departing in new[] { false, true })
        {
            var guides = new BuildingRoutingOverlay(graph, usage, left.Id, departing, RoutingLayers.Lanes | RoutingLayers.Routes).Guides;
            var color = RoutingColors.Guide(departing ? RoutingColors.Exit : RoutingColors.Entrance);
            Check.Require(guides.Quads.Any(q => q.Corners.Any(c => c.X < -5) && (q.Color with { W = 1 }) == color) &&
                guides.Lines.Any(line => (line.A.X < -5 || line.B.X < -5) && line.Color == color),
                "Inspecting a bay keeps its route colour on both the selected branch and trace");
        }
    }

    public static void Ramp()
    {
        var a = new GraphPoint(5, -4, 0);
        var b = new GraphPoint(5, 0, 10);
        var middle = new GraphPoint(5, -1, 4);
        var graph = new BuildingGraphSnapshot([], [], [],
            [new("low", a, "basement", "point", null, "", 0, ""),
             new("high", b, "ground", "point", null, "", 0, "")],
            [new("up", "low", "high", [middle, middle], 3.2, null, null, "", null, null, 11)]);
        var overlay = new BuildingRoutingOverlay(graph);
        var quads = overlay.Guides.Quads;
        Check.Equal(2, quads.Count, "A repeated control point adds no degenerate ramp segment");
        Vector3 Centre(OverlayQuad q, int left, int right) => (q.Corners[left] + q.Corners[right]) * .5f;
        var start = Centre(quads[0], 0, 3);
        var bend = Centre(quads[0], 1, 2);
        var end = Centre(quads[1], 1, 2);
        Check.Near(new Vector3(5, -4, 0), start - new Vector3(0, .04f, 0), .0001f, "Local basement endpoint");
        Check.Near(new Vector3(0, 3, 4), bend - start, .0001f, "Authored intermediate height");
        Check.Near(new Vector3(0, 1, 6), end - bend, .0001f, "Ramp terminates at the upper node");
        Check.Near(3.2f, Vector3.Distance(quads[0].Corners[0], quads[0].Corners[3]), .0001f, "Authored width in metres");
        Check.Equal(quads[0].Corners[1], quads[1].Corners[0], "Continuous left ribbon edge");
        Check.Equal(quads[0].Corners[2], quads[1].Corners[3], "Continuous right ribbon edge");
        Check.Near(3.2f, overlay.Bounds.Extent.X, .0001f, "Fit includes both ribbon edges");
    }
}
