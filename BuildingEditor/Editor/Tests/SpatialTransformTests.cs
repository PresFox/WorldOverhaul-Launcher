using System.Numerics;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Objects;
using WorldOverhaul.BuildingEditor.Roads;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Tests;

/// <summary>
/// The building.ini half of a whole-model transform (UI-R20): one document with every kind of
/// followed object, moved, turned and scaled through <see cref="SpatialTransform.Apply"/>. The rule
/// under test is the user's: a Move and a Rotate carry every object, a Scale carries only the
/// structural footprint (the dead squares and strips) and leaves every other line byte-identical.
/// </summary>
internal static class SpatialTransformTests
{
    static BuildingSchema Schema => BuildingSchema.Load();

    static BuildingDocument Doc(IReadOnlyList<string> lines) =>
        BuildingDocument.Parse(BuildingText.FromString(string.Join("\n", lines)), Schema);

    /// <summary>One building with a road connection, a dead square, a dead strip, a station, a
    /// caption polyline, a particle point, a resource-pile box with a non-zero angle, a worker
    /// rectangle, the water-storage plane and two vehicle roads that touch at a junction.</summary>
    static readonly string[] Fixture =
    {
        "$NAME_STR \"transform test\"",
        "$TYPE_WAITING_STATION",
        "// every object below follows the model",
        "",
        "$CONNECTION_ROAD",
        "-19.0000 0.0000 14.5000",
        "-17.0000 0.0000 14.5000",
        "",
        "$CONNECTIONS_ROAD_DEAD_SQUARE",
        "-19 21",
        "19 -24.8",
        "",
        "$CONNECTION_ROAD_DEAD",
        "-12 0 -8",
        "$CONNECTION_ROAD_DEAD",
        "-4 0 -8",
        "",
        "$VEHICLE_STATION -11 0 16.5 7 0 16.5",
        "",
        "$TEXT_CAPTION",
        "-17.91 13.26 -20.29",
        "-18.45 13.53 10.54",
        "end",
        "",
        "$PARTICLE factory_medium_black 22.0000 94.3000 -26.0000 1 1",
        "",
        "$RESOURCE_VISUALIZATION 0",
        "positon 48.0319 1.5000 101.1720",
        "rotation 0.7854",
        "scale 0.5826 2.0000 1.2161",
        "numstepx 0.0 1",
        "numstept 0.0 1",
        "",
        "$WORKER_RENDERING_AREA",
        "-3 0.5 -4",
        "5 0.5 6",
        "",
        "$WATER_STORAGE_POSITION 4.5",
        "",
        "$VEHICLE_ROAD 1",
        "start -19 0 14.5 CONNECTION 0",
        "end 0 0 0",
        "",
        "$VEHICLE_ROAD 2",
        "start 0 0 0",
        "end 4 3 -12",
        "curve 0 1 -6",
        "",
        "$COST_WORK SOVIET_CONSTRUCTION_GROUNDWORKS 0.0",
        "$COST_WORK SOVIET_CONSTRUCTION_BRICKS 12.0",
        "end",
    };

    public static void Transform()
    {
        // The input already carries the graph the roads generate, so a Move must leave it in sync.
        var (input, committed) = RoadsAnalysis.Commit(Doc(Fixture));
        Check.Require(committed, "the fixture gains its generated graph block");
        Check.Equal(1, input.Text.Texts.Count(l => l.Trim() == RoadModel.GeneratedComment), "one generated graph block");
        Check.Equal(1, ConnectionModel.Parse(input.Text.Texts).Count, "only the road connection parses as a connection");
        Check.Equal(2, AssemblyModel.Parse(input.Text.Texts).Count, "the dead square and the dead strip");
        Check.Equal(6, Markers(input).Count, "station, caption, particle, pile, worker area and water plane");

        Move(input);
        RotateQuarterTurn(input);
        RotateEighthTurn(input);
        RotateAboutX(input);
        Scale(input);
        Untouched(input);
    }

    // ---- a whole-model move ------------------------------------------------------------------

    static void Move(BuildingDocument input)
    {
        var delta = new Vector3(3f, 1f, -2f);
        var moved = SpatialTransform.Apply(input, GizmoMath.MoveMatrix(delta), SpatialTransformKind.Move);

        var connection = RoadConnection(moved);
        Check.Near(new Vector3(-16f, 1f, 12.5f), connection.Front, 1e-3f, "the connection front follows the move");
        Check.Near(new Vector3(-14f, 1f, 12.5f), connection.Back, 1e-3f, "the connection back follows the move");

        var square = Footprint(moved, AssemblyKind.Square);
        Check.Near(new Vector2(-16f, 19f), square.A, 1e-3f, "the dead square's first corner follows the move");
        Check.Near(new Vector2(22f, -26.8f), square.B, 1e-3f, "the dead square's second corner follows the move");

        var strip = Footprint(moved, AssemblyKind.Strip);
        Check.Near(new Vector2(-9f, -10f), strip.A, 1e-3f, "the dead strip's first point follows the move");
        Check.Near(new Vector2(-1f, -10f), strip.B, 1e-3f, "the dead strip's second point follows the move");
        Check.Near(1f, strip.Height, 1e-3f, "the dead strip's height follows the move");

        var station = Mark(moved, "$VEHICLE_STATION");
        Check.Near(new Vector3(-8f, 1f, 14.5f), station.Points[0], 1e-3f, "the station's stop point follows the move");
        Check.Near(new Vector3(10f, 1f, 14.5f), station.Points[1], 1e-3f, "the station's turn point follows the move");

        var caption = Mark(moved, "$TEXT_CAPTION");
        Check.Near(new Vector3(-14.91f, 14.26f, -22.29f), caption.Points[0], 1e-3f, "the caption's first point follows the move");
        Check.Near(new Vector3(-15.45f, 14.53f, 8.54f), caption.Points[1], 1e-3f, "the caption's second point follows the move");

        Check.Near(new Vector3(25f, 95.3f, -28f), Mark(moved, "$PARTICLE").Points[0], 1e-3f, "the particle follows the move");

        var pile = Mark(moved, "$RESOURCE_VISUALIZATION");
        Check.Near(new Vector3(51.0319f, 2.5f, 99.172f), pile.Points[0], 1e-3f, "the box marker's point follows the move");
        Check.Near(0.7854f, pile.Rotation, 1e-6f, "a move never turns a box marker");
        Check.Near(new Vector3(0.5826f, 2f, 1.2161f), pile.Scale!.Value, 1e-6f, "a move never touches a box marker's scale");

        var area = Mark(moved, "$WORKER_RENDERING_AREA");
        Check.Near(new Vector3(0f, 1.5f, -6f), area.Points[0], 1e-3f, "the worker rectangle's first corner follows the move");
        Check.Near(new Vector3(8f, 1.5f, 4f), area.Points[1], 1e-3f, "the worker rectangle's second corner follows the move");

        Check.Near(5.5f, Mark(moved, "$WATER_STORAGE_POSITION").Points[0].Y, 1e-3f, "the plane's height is one higher");

        var first = RoadOf(moved, 1);
        Check.Near(new Vector3(-16f, 1f, 12.5f), first.Start!.Value, 1e-3f, "road 1's start follows the move");
        Check.Near(new Vector3(3f, 1f, -2f), first.End!.Value, 1e-3f, "road 1's end follows the move");
        Check.Require(first.StartBind is { Kind: BindKind.Connection, Index: 0 }, "a moved road keeps its binding");
        var second = RoadOf(moved, 2);
        Check.Near(new Vector3(3f, 1f, -2f), second.Start!.Value, 1e-3f, "road 2's start follows the move");
        Check.Near(new Vector3(7f, 4f, -14f), second.End!.Value, 1e-3f, "road 2's end follows the move");
        Check.Near(new Vector3(3f, 2f, -8f), second.Control!.Value, 1e-3f, "road 2's curve control follows the move");

        // The graph block is what a commit produces for the moved roads: a second commit changes nothing.
        Check.Equal(1, moved.Text.Texts.Count(l => l.Trim() == RoadModel.GeneratedComment), "the moved document keeps one graph block");
        Check.Require(!RoadsAnalysis.Commit(moved).Changed, "the graph block is the one the moved roads generate");

        // The connection's lines carry the format a drag writes.
        var before = RoadConnection(input);
        var drag = ConnectionModel.WriteCoordinates(input, before, before.Front + delta, before.Back + delta);
        Check.Equal(drag.Text.Texts[before.FrontLine], moved.Text.Texts[before.FrontLine], "the connection front line is written as a drag writes it");
        Check.Equal(drag.Text.Texts[before.BackLine], moved.Text.Texts[before.BackLine], "the connection back line is written as a drag writes it");

        // Everything that is not a coordinate line of a followed object stays byte-identical.
        var owned = ObjectLines(input);
        var (graphStart, graphEnd) = GraphSpan(input);
        var (movedStart, movedEnd) = GraphSpan(moved);
        Check.Require(graphStart > 0 && movedStart > 0, "both documents have a graph block");
        for (int i = 0; i < graphStart; i++)
            if (!owned.Contains(i))
                Check.Equal(input.Text.Texts[i], moved.Text.Texts[i], $"line {i} is byte-identical after a move");
        int tail = input.Text.Texts.Count - graphEnd - 1;
        Check.Equal(tail, moved.Text.Texts.Count - movedEnd - 1, "the lines below the graph block are the same in number");
        for (int i = 1; i <= tail; i++)
            Check.Equal(input.Text.Texts[^i], moved.Text.Texts[^i], $"line {i} from the end is byte-identical after a move");
        Check.Require(moved.Text.Texts.Contains("rotation 0.7854"), "a move leaves the box's rotation line byte-identical");
        Check.Require(moved.Text.Texts.Contains("scale 0.5826 2.0000 1.2161"), "a move leaves the box's scale line byte-identical");
        Check.Require(moved.Text.Texts.Contains("numstepx 0.0 1") && moved.Text.Texts.Contains("numstept 0.0 1"),
            "a move leaves the box's step lines byte-identical");
        Check.Equal("end", moved.Text.Texts[input.Find("$TEXT_CAPTION")[0].EndLine], "the caption keeps its end terminator");
    }

    // ---- a quarter turn about Y ---------------------------------------------------------------

    static void RotateQuarterTurn(BuildingDocument input)
    {
        // The editor's +90 degrees about Y maps (x, y, z) to (z, y, -x).
        var turned = SpatialTransform.Apply(input, GizmoMath.RotateMatrix(Vector3.Zero, Vector3.UnitY, MathF.PI / 2f),
            SpatialTransformKind.Rotate);

        Check.Near(new Vector3(14.5f, 0f, 19f), RoadConnection(turned).Front, 1e-3f, "the connection front turns a quarter turn");
        Check.Near(new Vector3(14.5f, 0f, 17f), RoadConnection(turned).Back, 1e-3f, "the connection back turns a quarter turn");

        var square = Footprint(turned, AssemblyKind.Square);
        Check.Near(new Vector2(21f, 19f), square.A, 1e-3f, "the square's first corner is the rotated rectangle's bound");
        Check.Near(new Vector2(-24.8f, -19f), square.B, 1e-3f, "the square's second corner is the rotated rectangle's bound");

        var strip = Footprint(turned, AssemblyKind.Strip);
        Check.Near(new Vector2(-8f, 12f), strip.A, 1e-3f, "the strip's first point turns");
        Check.Near(new Vector2(-8f, 4f), strip.B, 1e-3f, "the strip's second point turns");

        var station = Mark(turned, "$VEHICLE_STATION");
        Check.Near(new Vector3(16.5f, 0f, 11f), station.Points[0], 1e-3f, "the station's stop point turns");
        Check.Near(new Vector3(16.5f, 0f, -7f), station.Points[1], 1e-3f, "the station's turn point turns");
        Check.Near(new Vector3(-20.29f, 13.26f, 17.91f), Mark(turned, "$TEXT_CAPTION").Points[0], 1e-3f, "the caption turns");
        Check.Near(new Vector3(-26f, 94.3f, -22f), Mark(turned, "$PARTICLE").Points[0], 1e-3f, "the particle turns");

        var pile = Mark(turned, "$RESOURCE_VISUALIZATION");
        Check.Near(new Vector3(101.172f, 1.5f, -48.0319f), pile.Points[0], 1e-3f, "the box marker's point turns");
        // The box's own convention draws its local X at (cos θ, 0, sin θ), from +X towards +Z; the
        // editor's +90° about Y takes +X onto −Z, which is −π/2 in that convention (Fable's review fix).
        Check.Near(0.7854f - MathF.PI / 2f, pile.Rotation, 1e-3f, "a box follows a turn about Y with its own angle, in its drawing convention");
        Check.Near(new Vector3(0.5826f, 2f, 1.2161f), pile.Scale!.Value, 1e-6f, "a turn never touches a box marker's scale");

        var area = Mark(turned, "$WORKER_RENDERING_AREA");
        Check.Near(new Vector3(-4f, 0.5f, 3f), area.Points[0], 1e-3f, "the worker rectangle's first corner turns");
        Check.Near(new Vector3(6f, 0.5f, -5f), area.Points[1], 1e-3f, "the worker rectangle's second corner turns");

        var plane = input.Find("$WATER_STORAGE_POSITION")[0];
        Check.Near(4.5f, Mark(turned, "$WATER_STORAGE_POSITION").Points[0].Y, 1e-6f, "a turn about Y leaves the plane's height");
        Check.Equal(input.Text.Texts[plane.Line], turned.Text.Texts[plane.Line], "an unchanged height keeps its line byte-identical");

        Check.Near(new Vector3(14.5f, 0f, 19f), RoadOf(turned, 1).Start!.Value, 1e-3f, "road 1's start turns");
        Check.Near(new Vector3(-12f, 3f, -4f), RoadOf(turned, 2).End!.Value, 1e-3f, "road 2's end turns");
        Check.Require(!RoadsAnalysis.Commit(turned).Changed, "the graph block is the one the turned roads generate");
    }

    // ---- an eighth turn about Y: the rectangle rule -------------------------------------------

    static void RotateEighthTurn(BuildingDocument input)
    {
        var turned = SpatialTransform.Apply(input, GizmoMath.RotateMatrix(Vector3.Zero, Vector3.UnitY, MathF.PI / 4f),
            SpatialTransformKind.Rotate);

        var before = Footprint(input, AssemblyKind.Square);
        var after = Footprint(turned, AssemblyKind.Square);
        float wasX = MathF.Abs(before.A.X - before.B.X), nowX = MathF.Abs(after.A.X - after.B.X);
        Check.Require(nowX > wasX + 1f, $"a 45 degree turn grows the square's X extent from {wasX} to {nowX}");
        float c = MathF.Cos(MathF.PI / 4f), s = MathF.Sin(MathF.PI / 4f);
        float x0 = MathF.Min(after.A.X, after.B.X), x1 = MathF.Max(after.A.X, after.B.X);
        float z0 = MathF.Min(after.A.Y, after.B.Y), z1 = MathF.Max(after.A.Y, after.B.Y);
        foreach (var corner in new[]
        {
            new Vector2(before.A.X, before.A.Y), new Vector2(before.B.X, before.A.Y),
            new Vector2(before.B.X, before.B.Y), new Vector2(before.A.X, before.B.Y),
        })
        {
            // (x, z) turned a quarter of a right angle about Y, in the editor's sense.
            float x = corner.X * c + corner.Y * s, z = -corner.X * s + corner.Y * c;
            Check.Require(x >= x0 - 1e-3f && x <= x1 + 1e-3f && z >= z0 - 1e-3f && z <= z1 + 1e-3f,
                $"the turned corner ({x}, {z}) is inside the written rectangle");
        }

        var straight = RoadConnection(input);
        var slanted = RoadConnection(turned);
        Check.Near(Vector3.Distance(straight.Front, straight.Back), Vector3.Distance(slanted.Front, slanted.Back), 1e-3f,
            "a turn keeps the connection's length");
    }

    // ---- a quarter turn about X: what a box and a plane do ------------------------------------

    static void RotateAboutX(BuildingDocument input)
    {
        var turned = SpatialTransform.Apply(input, GizmoMath.RotateMatrix(Vector3.Zero, Vector3.UnitX, MathF.PI / 2f),
            SpatialTransformKind.Rotate);

        var pile = Mark(turned, "$RESOURCE_VISUALIZATION");
        Check.Near(0.7854f, pile.Rotation, 1e-6f, "a box cannot tilt, so a turn about X leaves its angle");
        Check.Require(input.Text.Texts.Contains("rotation 0.7854") && turned.Text.Texts.Contains("rotation 0.7854"),
            "the box's rotation line stays byte-identical through a turn about X");
        // (x, y, z) about +X by 90 degrees is (x, -z, y): the pile's point moves, it does not turn.
        Check.Near(new Vector3(48.0319f, -101.172f, 1.5f), pile.Points[0], 1e-3f, "the box marker's point turns about X");

        // The plane's representative point is (0, height, 0); about X that point's height becomes
        // height * cos(90) = 0, so the water storage ends up at the building's origin height.
        Check.Near(0f, Mark(turned, "$WATER_STORAGE_POSITION").Points[0].Y, 1e-3f,
            "a turn about X takes the plane's height to zero, which is the rotated point's Y");
    }

    // ---- a whole-model scale: the structural objects only --------------------------------------

    static void Scale(BuildingDocument input)
    {
        var scaled = SpatialTransform.Apply(input, GizmoMath.ScaleMatrix(Vector3.Zero, new Vector3(2f, 1f, 0.5f)),
            SpatialTransformKind.Scale);

        var square = Footprint(scaled, AssemblyKind.Square);
        Check.Near(new Vector2(-38f, 10.5f), square.A, 1e-3f, "the dead square's first corner scales");
        Check.Near(new Vector2(38f, -12.4f), square.B, 1e-3f, "the dead square's second corner scales");
        var strip = Footprint(scaled, AssemblyKind.Strip);
        Check.Near(new Vector2(-24f, -4f), strip.A, 1e-3f, "the dead strip's first point scales");
        Check.Near(new Vector2(-8f, -4f), strip.B, 1e-3f, "the dead strip's second point scales");

        StructuralOnly(input, scaled, "a (2, 1, 0.5) scale");

        var uniform = SpatialTransform.Apply(input, GizmoMath.ScaleMatrix(Vector3.Zero, new Vector3(2f, 2f, 2f)),
            SpatialTransformKind.Scale);
        var doubled = Footprint(uniform, AssemblyKind.Square);
        Check.Near(new Vector2(-38f, 42f), doubled.A, 1e-3f, "a uniform scale doubles the square's first corner");
        Check.Near(new Vector2(38f, -49.6f), doubled.B, 1e-3f, "a uniform scale doubles the square's second corner");
        var doubledStrip = Footprint(uniform, AssemblyKind.Strip);
        Check.Near(new Vector2(-24f, -16f), doubledStrip.A, 1e-3f, "a uniform scale doubles the strip's first point");
        Check.Near(new Vector2(-8f, -16f), doubledStrip.B, 1e-3f, "a uniform scale doubles the strip's second point");
        StructuralOnly(input, uniform, "a uniform scale");
    }

    /// <summary>A scale writes the dead squares' and strips' coordinate lines and nothing else: the
    /// connections, every marker, the roads, the graph block and the rest stay byte-identical.</summary>
    static void StructuralOnly(BuildingDocument input, BuildingDocument scaled, string what)
    {
        var structural = new HashSet<int>();
        foreach (var assembly in AssemblyModel.Parse(input.Text.Texts))
        {
            structural.Add(assembly.LineA);
            structural.Add(assembly.LineB);
            if (assembly.HeightLine is int height) structural.Add(height);
        }
        Check.Equal(input.Text.Texts.Count, scaled.Text.Texts.Count, $"{what} never adds or removes a line");
        for (int i = 0; i < input.Text.Texts.Count; i++)
            if (!structural.Contains(i))
                Check.Equal(input.Text.Texts[i], scaled.Text.Texts[i], $"{what} leaves line {i} byte-identical");
    }

    // ---- nothing to do ------------------------------------------------------------------------

    static void Untouched(BuildingDocument input)
    {
        var move = GizmoMath.MoveMatrix(new Vector3(3f, 1f, -2f));
        Check.Require(ReferenceEquals(input, SpatialTransform.Apply(input, Matrix4x4.Identity, SpatialTransformKind.Move)),
            "an identity matrix returns the same document");
        Check.Require(ReferenceEquals(input, SpatialTransform.Apply(input, Matrix4x4.Identity, SpatialTransformKind.Rotate)),
            "an identity rotation returns the same document");

        var bare = Doc(new[] { "$NAME_STR \"bare\"", "end" });
        Check.Require(ReferenceEquals(bare, SpatialTransform.Apply(bare, move, SpatialTransformKind.Move)),
            "a document with nothing that follows returns the same document");

        var malformed = Doc(new[] { "$NAME_STR \"bad\"", "", "$CONNECTION_ROAD", "-19 0 14.5", "abc", "", "end" });
        var after = SpatialTransform.Apply(malformed, move, SpatialTransformKind.Move);
        Check.Equal(string.Join("|", malformed.Text.Texts), string.Join("|", after.Text.Texts),
            "a connection whose second coordinate line is not a coordinate is left as it is");
        Check.Require(ReferenceEquals(malformed, after), "and nothing else is rewritten either");
    }

    // ---- readers over a result -----------------------------------------------------------------

    static IReadOnlyList<Marker> Markers(BuildingDocument document)
    {
        var connections = ConnectionModel.Parse(document.Text.Texts);
        var assemblies = AssemblyModel.Parse(document.Text.Texts);
        return MarkerModel.MarkersFrom(document, null, AssemblyModel.BuiltInLines(connections, assemblies));
    }

    static Marker Mark(BuildingDocument document, string token)
    {
        var found = Markers(document).Where(m => m.UpperName == token).ToArray();
        Check.Equal(1, found.Length, $"exactly one {token} marker");
        return found[0];
    }

    static Connection RoadConnection(BuildingDocument document)
    {
        var found = ConnectionModel.Parse(document.Text.Texts);
        Check.Equal(1, found.Count, "exactly one connection");
        return found[0];
    }

    static Assembly Footprint(BuildingDocument document, AssemblyKind kind)
    {
        var found = AssemblyModel.Parse(document.Text.Texts).Where(a => a.Kind == kind).ToArray();
        Check.Equal(1, found.Length, $"exactly one {kind} assembly");
        return found[0];
    }

    static VehicleRoad RoadOf(BuildingDocument document, int id)
    {
        var found = RoadModel.RoadsFrom(document).Where(r => r.Id == id).ToArray();
        Check.Equal(1, found.Length, $"exactly one road {id}");
        return found[0];
    }

    /// <summary>Every line a followed object owns, which is what a transform may rewrite.</summary>
    static HashSet<int> ObjectLines(BuildingDocument document)
    {
        var lines = new HashSet<int>();
        foreach (var connection in ConnectionModel.Parse(document.Text.Texts))
        {
            lines.Add(connection.FrontLine);
            lines.Add(connection.BackLine);
        }
        foreach (var assembly in AssemblyModel.Parse(document.Text.Texts))
        {
            lines.Add(assembly.LineA);
            lines.Add(assembly.LineB);
            if (assembly.HeightLine is int height) lines.Add(height);
        }
        foreach (var marker in Markers(document))
            foreach (int line in MarkerModel.DirectiveLines(marker)) lines.Add(line);
        foreach (var road in RoadModel.RoadsFrom(document))
        {
            if (road.LineOf.Start is int start) lines.Add(start);
            if (road.LineOf.End is int end) lines.Add(end);
            if (road.LineOf.Curve is int curve) lines.Add(curve);
        }
        return lines;
    }

    /// <summary>The generated graph block's first line (its comment) and last line, or (-1, -1).</summary>
    static (int Start, int End) GraphSpan(BuildingDocument document)
    {
        int start = -1;
        for (int i = 0; i < document.Text.Texts.Count && start < 0; i++)
            if (RoadModel.IsGeneratedComment(document.Text.Texts[i])) start = i;
        if (start < 0) return (-1, -1);
        int end = start;
        foreach (var directive in document.Directives)
            if (GraphModel.IsGraphToken(directive.UpperName)) end = Math.Max(end, directive.EndLine);
        return (start, end);
    }
}
