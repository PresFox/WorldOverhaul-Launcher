using System.Numerics;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Roads;

namespace WorldOverhaul.BuildingEditor.Tests;

/// <summary>
/// Port of the retired web tool's <c>tests\routing_graph.test.js</c> (see the README's "Retired
/// web tool"). Every <c>check(...)</c> in that file is one assertion here; the check names are the
/// JS messages. The shared fixture and the helpers live in <see cref="RoadTests"/>, the block /
/// graph / problems suites in <see cref="RoadTestsBlock"/>.
/// </summary>
internal static class RoadTests
{
    // The web tool's `base` fixture: a small depot with a pedestrian connection (index 0), a road
    // connection (index 1) whose axis points east, one station bay, two parkings, a caption with
    // its own "end" and the file's closing "end".
    internal static readonly string[] Base =
    {
        "$NAME_STR \"depot\"",
        "$TYPE_WAITING_STATION",
        "$CONNECTION_PEDESTRIAN",
        "-20 0 -5",
        "-20 0 -4",
        "$CONNECTION_ROAD",
        "-20 0 0",
        "-18 0 0",
        "",
        "$VEHICLE_STATION -11 0 16.5 7 0 16.5",
        "$VEHICLE_PARKING -11 0 9.5 11 0 9.5",
        "$VEHICLE_PARKING -11 0 5.5 11 0 5.5  // second bay",
        "",
        "$TEXT_CAPTION",
        "-17.91 13.26 -20.29",
        "-18.45 13.53 10.54",
        "end",
        "",
        "end",
    };

    internal static readonly string[] RoadLines =
    {
        "$VEHICLE_ROAD 3 ONEWAY  // service loop",
        "start -20 0 0 CONNECTION 1",
        "end -11 0 16.5 STATION 0",
        "curve -14 0 2",
        "width 6",
        "speed 20",
        "categories bus Truck",
        "priority 2",
    };

    internal static readonly string[] HandWritten =
    {
        "$VEHICLE_GRAPH_NODE 1 0 0 0 PORT_IN 0",
        "$VEHICLE_GRAPH_NODE 1 5 0 0 LANE",
        "$VEHICLE_GRAPH_NODE 2 5 x 0 STATION 7",
        "$VEHICLE_GRAPH_EDGE 1 1 9",
        "$VEHICLE_GRAPH_EDGE 2 1 2",
        "width abc",
        "tangent 1 0 0",
    };

    internal static BuildingDocument Doc(string text) => BuildingDocument.Parse(BuildingText.FromString(text), BuildingSchema.Load());

    internal static BuildingDocument BaseDoc() => Doc(string.Join("\n", Base));

    internal static BindingContext Context() => GraphModel.ContextOf(BaseDoc());

    internal static Vector3 P(double x, double y, double z) => new((float)x, (float)y, (float)z);

    internal static Binding Bind(BindKind kind, int index) => new(kind, index);

    internal static VehicleRoad Road(int id, Vector3 start, Vector3 end,
        bool oneWay = false, Vector3? control = null, Binding? startBind = null, Binding? endBind = null,
        double? width = null, double? speed = null, IReadOnlyList<string>? categories = null) =>
        new(id, oneWay, start, end, control, startBind, endBind, width, speed,
            categories ?? Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "",
            -1, -1, new RoadLines(null, null, null), Array.Empty<string>());

    internal static void SamePoint(Vector3 a, Vector3 b, string what) => Check.Near(a, b, 1e-6f, what);

    internal static GraphNode NodeById(Graph graph, int id) => graph.Nodes.First(n => n.Id == id);

    internal static BuildingDocument WithRoads(params VehicleRoad[] roads)
    {
        var doc = BaseDoc();
        foreach (var road in roads) doc = RoadModel.AddRoad(doc, road).Document;
        return doc;
    }

    internal static void NearD(double expected, double actual, double tol, string what) =>
        Check.Require(Math.Abs(expected - actual) <= tol, $"{what}: expected {expected} +-{tol}, got {actual}");

    // ---- section 1: parsing and writing --------------------------------------------------

    public static void Parse()
    {
        var text = string.Join("\n", Base.Take(Base.Length - 1).Concat(new[] { "" }).Concat(RoadLines).Append("end"));
        var parsed = RoadModel.RoadsFrom(Doc(text));
        Check.Equal(1, parsed.Count, "one road parsed");
        var r3 = parsed[0];
        Check.Require(r3.Id == 3 && r3.OneWay
            && r3.Start == P(-20, 0, 0) && r3.End == P(-11, 0, 16.5) && r3.Control == P(-14, 0, 2),
            "road fields");
        Check.Require(r3.StartBind == new Binding(BindKind.Connection, 1) && r3.EndBind == new Binding(BindKind.Station, 0), "bindings");
        Check.Require(r3.Width == 6 && r3.Speed == 20 && r3.Categories.SequenceEqual(new[] { "BUS", "TRUCK" })
            && r3.Other.SequenceEqual(new[] { "priority 2" }) && r3.Comment == "// service loop",
            "properties, unknown line and comment");
        Check.Require(r3.LineOf.Start == Base.Length + 1 && r3.LineOf.Curve == Base.Length + 3, "coordinate lines");
        Check.Equal(0, r3.Issues.Count, "no issues");

        var written = IniModel.Render(RoadModel.RoadDirective(r3));
        Check.Require(written[0] == "$VEHICLE_ROAD 3 ONEWAY  // service loop" && written[1] == "start -20 0 0 CONNECTION 1"
            && written[2] == "end -11 0 16.5 STATION 0" && written[3] == "curve -14 0 2"
            && string.Join("|", written.Skip(4)) == "width 6|speed 20|categories BUS TRUCK|priority 2",
            "written road");

        var broken = RoadModel.RoadsFrom(Doc(string.Join("\n", new[] { "$VEHICLE_ROAD x", "start 1 2", "end 3 3 3 TOWER 1", "width -2" })))[0];
        Check.Require(broken.Issues.Any(m => m.Contains("whole number"))
            && broken.Issues.Any(m => m.Contains("start needs three numbers"))
            && broken.Issues.Any(m => m.Contains("binding"))
            && broken.Issues.Any(m => m.Contains("width must be positive"))
            && broken.Issues.Any(m => m.Contains("start is missing")),
            $"bad road reported: {string.Join(" | ", broken.Issues)}");

        Check.Require(RoadModel.IsRoadToken("$vehicle_road") && !RoadModel.IsRoadToken("$VEHICLE_STATION"), "isRoadToken");
    }

    // ---- section 2: geometry ------------------------------------------------------------

    public static void Geometry()
    {
        var straight = Road(1, P(-20, 0, 0), P(0, 0, 0));
        var straightPoints = RoadModel.RoadPoints(straight);
        Check.Require(straightPoints.Count == 2 && straightPoints[0] == P(-20, 0, 0) && straightPoints[1] == P(0, 0, 0)
            && Math.Abs(RoadModel.RoadLength(straight) - 20) < 1e-6, "a straight road is its two ends");

        var curved = Road(2, P(0, 0, 0), P(20, 0, 0), control: P(10, 0, 10));
        var curvePoints = RoadModel.RoadPoints(curved);
        Check.Require(curvePoints.Count >= 7 && curvePoints[0] == P(0, 0, 0) && curvePoints[curvePoints.Count - 1] == P(20, 0, 0),
            "a curve is sampled from start to end");
        SamePoint(P(10, 0, 5), RoadModel.PointAt(curved, .5), "the curve passes through the quadratic midpoint");
        Check.Require(RoadModel.TangentOut(straight, "start") == P(1, 0, 0) && RoadModel.TangentOut(straight, "end") == P(-1, 0, 0),
            "tangents leave each end into the road");
        SamePoint(P(Math.Sqrt(.5), 0, Math.Sqrt(.5)), RoadModel.TangentOut(curved, "start"), "a curve's tangent points at its corner");
        Check.Require(RoadModel.RightOf(P(1, 0, 0)) == P(0, 0, -1) && RoadModel.RightOf(P(0, 0, 1)) == P(1, 0, 0),
            "right of travel follows the mod's (z, -x) rule");
        var shifted = RoadModel.OffsetPolyline(new[] { P(-20, 0, 0), P(0, 0, 0) }, 1.75);
        Check.Require(shifted[0] == P(-20, 0, -1.75) && shifted[1] == P(0, 0, -1.75), "offset lane sits to the right");
        Check.Require(RoadModel.OffsetPolyline(new[] { P(0, 0, 0), P(1, 0, 0) }, 0).SequenceEqual(new[] { P(0, 0, 0), P(1, 0, 0) }),
            "zero offset copies the line");

        var cut = RoadModel.SplitRoadAt(straight, .25, 9);
        Check.Require(cut.First.Id == 1 && cut.First.End == P(-15, 0, 0) && cut.Second.Id == 9
            && cut.Second.Start == P(-15, 0, 0) && cut.Second.End == P(0, 0, 0), "a straight road is cut at the parameter");
        var curveCut = RoadModel.SplitRoadAt(curved, .5, 9);
        Check.Require(curveCut.First.End == P(10, 0, 5) && curveCut.First.Control == P(5, 0, 5) && curveCut.Second.Control == P(15, 0, 5),
            "a curve is cut exactly");
        var boundCut = RoadModel.SplitRoadAt(Road(4, P(-20, 0, 0), P(0, 0, 0), startBind: Bind(BindKind.Connection, 1), endBind: Bind(BindKind.Parking, 0)), .5, 5);
        Check.Require(boundCut.First.StartBind == new Binding(BindKind.Connection, 1) && boundCut.First.EndBind == null
            && boundCut.Second.StartBind == null && boundCut.Second.EndBind == new Binding(BindKind.Parking, 0),
            "the outer ends keep their bindings");

        var acrossA = Road(1, P(-10, 0, 0), P(10, 0, 0));
        var acrossB = Road(2, P(0, 0, -10), P(0, 0, 10));
        var hits = RoadModel.Crossings(acrossA, acrossB);
        Check.Require(hits.Count == 1 && Math.Abs(hits[0].TA - .5) < 1e-6 && Math.Abs(hits[0].TB - .5) < 1e-6 && hits[0].Point == P(0, 0, 0),
            "a crossing at the middle");
        Check.Equal(0, RoadModel.Crossings(acrossA, Road(2, P(0, 3, -10), P(0, 3, 10))).Count, "an overpass does not cross");
        Check.Equal(0, RoadModel.Crossings(acrossA, Road(2, P(10, 0, 0), P(10, 0, 10))).Count, "roads that meet at an end do not cross");

        var junctions = RoadModel.JunctionsOf(new[] { Road(1, P(-20, 0, 0), P(0, 0, 0)), Road(2, P(0, 0, 0), P(20, 0, 0)), Road(3, P(0, 0, 0.0004), P(0, 0, 20)) });
        var centreKey = RoadModel.JunctionKey(P(0, 0, 0));
        var centreJunction = junctions.FirstOrDefault(j => j.Key == centreKey);
        Check.Require(junctions.Count == 4 && centreJunction != null && centreJunction.Ends.Count == 3,
            "ends within a millimetre share a junction");
    }

    // ---- sections 3-7: generation -------------------------------------------------------

    public static void Generate()
    {
        var context = Context();

        var single = GraphModel.Generate(new[] { Road(1, P(-20, 0, 0), P(0, 0, 0), startBind: Bind(BindKind.Connection, 1)) }, context);
        var portIn = single.Nodes.First(n => n.Role == NodeRole.PortIn);
        var portOut = single.Nodes.First(n => n.Role == NodeRole.PortOut);
        Check.Require(single.Nodes.Count == 4 && portIn.Binding == 1 && portOut.Binding == 1, "ports and two lane ends");
        Check.Require(portIn.Position == P(-20, 0, -1.75) && portOut.Position == P(-20, 0, 1.75), "entry sits right of the inbound direction, exit on the other side");
        var laneEnds = single.Nodes.Where(n => n.Role == NodeRole.Lane).ToArray();
        Check.Require(laneEnds.Length == 2 && laneEnds.Any(n => n.Position == P(0, 0, -1.75)) && laneEnds.Any(n => n.Position == P(0, 0, 1.75)),
            "lane ends at the dead end, one per side");
        Check.Equal(3, single.Edges.Count, "two lanes and a U-turn");
        var inbound = single.Edges.First(e => e.From == portIn.Id);
        var outbound = single.Edges.First(e => e.To == portOut.Id);
        var uturn = single.Edges.First(e => e.From != portIn.Id && e.To != portOut.Id);
        Check.Require(inbound.Points.Count == 0 && NodeById(single, inbound.To).Position == P(0, 0, -1.75),
            "the inbound lane runs from the entry to its side's dead end");
        Check.Require(NodeById(single, outbound.From).Position == P(0, 0, 1.75), "the outbound lane runs from the other side back to the exit");
        Check.Require(uturn.From == inbound.To && uturn.To == outbound.From && uturn.Points.Count == 4
            && uturn.Points.All(p => p.X > 0 && p.X <= 1.75 + 1e-9), "the U-turn arcs beyond the dead end");
        Check.Require(single.Edges.All(e => e.Road == 1) && single.Nodes.All(n => n.Road == 1), "generated items remember their road");
        Check.Equal(0, GraphModel.Validate(single, context).Count, "a road from a connection is complete");

        var tee = GraphModel.Generate(new[]
        {
            Road(1, P(-20, 0, 0), P(0, 0, 0), startBind: Bind(BindKind.Connection, 1)),
            Road(2, P(0, 0, 0), P(20, 0, 0)),
            Road(3, P(0, 0,0), P(0, 0, 20)),
        }, context);
        Check.Equal(10, tee.Nodes.Count, "nodes: ports 2, junction 4, dead ends 4");
        Check.Equal(12, tee.Edges.Count, "edges: 6 lanes, 4 turns, 2 U-turns");
        var forwardA = tee.Edges.First(e => e.Road == 1 && e.From == tee.Nodes.First(n => n.Role == NodeRole.PortIn).Id);
        var forwardB = tee.Edges.First(e => e.Road == 2 && NodeById(tee, e.To).Position == P(20, 0, -1.75));
        Check.Require(forwardA.To == forwardB.From, "the east-bound lane continues through the junction on one node");
        Check.Equal(4, tee.Nodes.Count(n => n.Role == NodeRole.Junction), "the four junction nodes branch");
        var turns = tee.Edges.Where(e => e.Points.Count == 5).ToArray();
        Check.Require(turns.Length == 4 && turns.All(e => GraphModel.Distance(NodeById(tee, e.From).Position, NodeById(tee, e.To).Position) > 1),
            "four turn lanes with curved centerlines");
        Check.Equal(0, GraphModel.Validate(tee, context).Count(p => p.Level == ProblemLevel.Error), "the T-junction validates");

        var collinear = GraphModel.Generate(new[]
        {
            Road(1, P(-20, 0, 0), P(0, 0, 0), startBind: Bind(BindKind.Connection, 1)),
            Road(2, P(0, 0, 0), P(20, 0, 0)),
        }, context);
        Check.Require(collinear.Nodes.Count == 6 && collinear.Edges.Count == 5 && collinear.Nodes.All(n => n.Role != NodeRole.Junction),
            "a continuation merges");

        var toBay = GraphModel.Generate(new[] { Road(1, P(-20, 0, 0), P(-11, 0, 16.5), startBind: Bind(BindKind.Connection, 1), endBind: Bind(BindKind.Station, 0)) }, context);
        var station = toBay.Nodes.First(n => n.Role == NodeRole.Station);
        Check.Require(station.Binding == 0 && station.Position == P(-11, 0, 16.5) && toBay.Nodes.Count == 3, "one destination node");
        Check.Require(toBay.Edges.Count == 2 && toBay.Edges.Any(e => e.To == station.Id) && toBay.Edges.Any(e => e.From == station.Id),
            "the lanes arrive at and leave from the bay");
        Check.Equal(0, GraphModel.Validate(toBay, context).Count, "a bay reached from the connection validates");
        var lonelyBay = GraphModel.Generate(new[] { Road(1, P(0, 0, 0), P(-11, 0, 16.5), endBind: Bind(BindKind.Station, 0)) }, context);
        Check.Require(GraphModel.Validate(lonelyBay, context).Any(p => p.Level == ProblemLevel.Error && p.Message.Contains("no route from an entry")),
            "a bay without a road to a connection is an error");

        var oneWay = GraphModel.Generate(new[]
        {
            Road(1, P(-20, 0, 0), P(0, 0, 20), oneWay: true, control: P(-20, 0, 20), startBind: Bind(BindKind.Connection, 1),
                width: 5, speed: 15, categories: new[] { "BUS" }),
        }, context);
        Check.Require(oneWay.Nodes.Count == 2 && oneWay.Nodes[0].Role == NodeRole.PortIn && oneWay.Nodes[0].Position == P(-20, 0, 0) && oneWay.Edges.Count == 1,
            "a one-way road from a connection: entry on the centerline, one lane");
        var lane = oneWay.Edges[0];
        Check.Require(lane.Points.Count >= 5 && lane.Width == 5 && lane.Speed == 15 && lane.Categories.SequenceEqual(new[] { "BUS" }),
            "the lane carries the curve samples and the road's properties");
        Check.Require(GraphModel.Validate(oneWay, context).Any(p => p.Level == ProblemLevel.Warning && p.Message.Contains("no exit")),
            "a one-way road in only warns about the missing exit");
        var halfWidth = GraphModel.Generate(new[] { Road(1, P(-20, 0, 0), P(0, 0, 0), width: 8, startBind: Bind(BindKind.Connection, 1)) }, context);
        Check.Require(halfWidth.Edges.Where(e => e.Points.Count == 0).All(e => e.Width == 4)
            && halfWidth.Nodes.First(n => n.Role == NodeRole.PortIn).Position == P(-20, 0, -2),
            "lanes take half the road width and sit a quarter width out");
    }

    // ---- section 8: cutting and moving --------------------------------------------------

    public static void Cut()
    {
        var two = WithRoads(
            Road(1, P(-20, 0, 0), P(20, 0, 0), startBind: Bind(BindKind.Connection, 1)),
            Road(2, P(0, 0, -10), P(0, 0, 10)));
        Check.Require(RoadModel.RoadsFrom(two).Count == 2 && two.FileEndLine == two.Text.Texts.Count - 1, "two roads added before the closing end");

        var resolved = RoadModel.ResolveCrossings(two);
        var resolvedRoads = RoadModel.RoadsFrom(resolved);
        Check.Equal(4, resolvedRoads.Count, "the crossing cuts both roads");
        var centre = RoadModel.JunctionKey(P(0, 0, 0));
        Check.Require(resolvedRoads.All(r => RoadModel.JunctionKey(r.Start!.Value) == centre || RoadModel.JunctionKey(r.End!.Value) == centre),
            "all four meet at the crossing");
        Check.Require(RoadModel.RoadById(resolvedRoads, 1)!.StartBind == new Binding(BindKind.Connection, 1) && RoadModel.RoadById(resolvedRoads, 1)!.EndBind == null,
            "the cut road keeps its binding on the outer end");
        Check.Require(ReferenceEquals(RoadModel.ResolveCrossings(resolved), resolved), "nothing left to cut is a no-op");

        var (cutInFile, cutPoint) = RoadModel.SplitInLines(two, 2, .5);
        Check.Require(RoadModel.RoadsFrom(cutInFile).Count == 3 && cutPoint == P(0, 0, 0), "splitInLines cuts one road");

        var moved = RoadModel.MoveJunction(resolved, resolvedRoads, centre, P(1, 0, 1), null, keepBind: false);
        var movedRoads = RoadModel.RoadsFrom(moved);
        var key = RoadModel.JunctionKey(P(1, 0, 1));
        Check.Require(moved.Text.Texts.Count == resolved.Text.Texts.Count
            && movedRoads.Count(r => RoadModel.JunctionKey(r.Start!.Value) == key || RoadModel.JunctionKey(r.End!.Value) == key) == 4,
            "moving a junction moves every end there, in place");
        var rebound = RoadModel.RoadsFrom(RoadModel.MoveJunction(resolved, resolvedRoads, RoadModel.JunctionKey(P(20, 0, 0)), P(7, 0, 16.5), Bind(BindKind.Station, 0), keepBind: false));
        Check.Require(rebound.Any(r => r.EndBind == new Binding(BindKind.Station, 0) && r.End == P(7, 0, 16.5)), "a moved end can be bound");

        var r1 = RoadModel.RoadById(resolvedRoads, 1)!;
        var straightened = RoadModel.UpdateRoad(resolved, r1 with { Control = P(-10, 0, 3) });
        var r1b = RoadModel.RoadById(RoadModel.RoadsFrom(straightened), 1)!;
        Check.Require(r1b.Control != null && RoadModel.RoadById(RoadModel.RoadsFrom(RoadModel.UpdateRoad(straightened, r1b with { Control = null })), 1)!.Control == null,
            "a corner is added and removed through updateRoad");

        var point = RoadModel.MovePointLine(resolved, RoadModel.RoadById(resolvedRoads, 2)!, "start", P(0, 0, -12), null, keepBind: true);
        int diff = 0;
        var a = point.Text.Texts; var b = resolved.Text.Texts;
        for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) diff++;
        Check.Require(a.Count == b.Count && diff == 1, "movePointLine rewrites exactly one line");
    }
}
