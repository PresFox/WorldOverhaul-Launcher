using System.Numerics;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Objects;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class ObjectConnectionTests
{
    static BuildingSchema Schema => BuildingSchema.Load();

    static BuildingDocument Doc(string[] lines) => BuildingDocument.Parse(BuildingText.FromString(string.Join("\n", lines)), Schema);

    static Connection Conn(string type, Vector3 front, Vector3 back, string? pairId = null) =>
        new($"c-{type}-{front.X}-{front.Z}-{back.X}-{back.Z}", $"$CONNECTION_{type}", type, front, back, 0, 1, 2, "x.png", true, pairId, true, null);

    public static void Connections()
    {
        // 1. The fixture has one road connection with the right endpoints.
        var fixtureLines = File.ReadAllLines(Fixtures.BuildingFile("building.ini"));
        var fixture = ConnectionModel.Parse(fixtureLines);
        Check.Equal(1, fixture.Count, "the fixture has one connection");
        Check.Equal("ROAD", fixture[0].Type, "the connection type");
        Check.Equal(new Vector3(-19f, 0f, 14.5f), fixture[0].Front, "the road front endpoint");
        Check.Equal(new Vector3(-17f, 0f, 14.5f), fixture[0].Back, "the road back endpoint");
        Check.Require(fixture[0].Valid, "the fixture road is valid");

        // 2. Parse ignores a connection whose coordinate line is not three numbers.
        var raw = new[]
        {
            "$CONNECTION_ROAD", "-1 0 -2", "-3 0 -4",
            "$CONNECTION_ROAD", "not a coordinate", "-3 0 -4",
        };
        Check.Equal(1, ConnectionModel.Parse(raw).Count, "an invalid coordinate line drops that connection");

        // 3. Rail pairing: two opposite rails share a pair, a third at another track stays orphaned.
        var rails = ConnectionModel.Parse(new[]
        {
            "$CONNECTION_RAIL_ALLOWPASS", "-10 0 0", "-8 0 0",
            "$CONNECTION_RAIL_ALLOWPASS", "10 0 0", "8 0 0",
            "$CONNECTION_RAIL_ALLOWPASS", "10 0 5", "8 0 5",
        });
        Check.Equal(3, rails.Count, "three rails parse");
        Check.Require(rails[0].PairId != null && rails[0].PairId == rails[1].PairId, "the two opposite rails pair");
        Check.Require(rails[2].PairId == null, "a rail on another track stays unpaired");

        // 4. Direction mode from the block order.
        Check.Equal(RailDirection.In, ConnectionModel.DirectionMode(
            ConnectionModel.Parse(new[] { "$CONNECTION_RAIL_ALLOWPASS_INPUT", "-10 0 0", "-8 0 0", "$CONNECTION_RAIL_ALLOWPASS_OUTPUT", "10 0 0", "8 0 0" })[0],
            ConnectionModel.Parse(new[] { "$CONNECTION_RAIL_ALLOWPASS_INPUT", "-10 0 0", "-8 0 0", "$CONNECTION_RAIL_ALLOWPASS_OUTPUT", "10 0 0", "8 0 0" })), "input then output reads as In");
        Check.Equal(RailDirection.Out, ConnectionModel.DirectionMode(
            ConnectionModel.Parse(new[] { "$CONNECTION_RAIL_ALLOWPASS_OUTPUT", "-10 0 0", "-8 0 0", "$CONNECTION_RAIL_ALLOWPASS_INPUT", "10 0 0", "8 0 0" })[0],
            ConnectionModel.Parse(new[] { "$CONNECTION_RAIL_ALLOWPASS_OUTPUT", "-10 0 0", "-8 0 0", "$CONNECTION_RAIL_ALLOWPASS_INPUT", "10 0 0", "8 0 0" })), "output then input reads as Out");
        var plain = ConnectionModel.Parse(new[] { "$CONNECTION_RAIL_ALLOWPASS", "-10 0 0", "-8 0 0", "$CONNECTION_RAIL_ALLOWPASS", "10 0 0", "8 0 0" });
        Check.Equal(RailDirection.Both, ConnectionModel.DirectionMode(plain[0], plain), "two plain rails read as Both");

        // 5. CycleDirection cycles Both -> In -> Out -> Both on the two directive lines.
        var cycle = Doc(new[] { "$CONNECTION_RAIL_ALLOWPASS", "-10 0 0", "-8 0 0", "$CONNECTION_RAIL_ALLOWPASS", "10 0 0", "8 0 0" });
        var cycleConn = ConnectionModel.Parse(cycle.Text.Texts)[0];
        var inDoc = ConnectionModel.CycleDirection(cycle, cycleConn);
        Check.Equal("$CONNECTION_RAIL_ALLOWPASS_INPUT", inDoc.Text.Texts[0], "the first cycle sets the first head to input");
        Check.Equal("$CONNECTION_RAIL_ALLOWPASS_OUTPUT", inDoc.Text.Texts[3], "and the second to output");

        // 6. SetEndOfLine adds/removes the two flags and swaps the head.
        var eol = Doc(new[] { "$CONNECTION_RAIL_ALLOWPASS", "-10 0 0", "-8 0 0", "$CONNECTION_RAIL_ALLOWPASS", "10 0 0", "8 0 0" });
        var enabled = ConnectionModel.SetEndOfLine(eol, true);
        Check.Equal("$VEHICLE_CANNOTSELECT_INSIDE", enabled.Text.Texts[0], "enabling adds the cannot-select flag first");
        Check.Equal("$RAIL_SECONDARY_NOT_RENDER_ELETRIC", enabled.Text.Texts[1], "then the secondary flag");
        Check.Equal("$CONNECTION_RAIL", enabled.Text.Texts[2], "the head becomes $CONNECTION_RAIL");
        var disabled = ConnectionModel.SetEndOfLine(enabled, false);
        Check.Require(!disabled.Text.Texts.Contains("$VEHICLE_CANNOTSELECT_INSIDE"), "disabling removes the flags");
        Check.Equal("$CONNECTION_RAIL_ALLOWPASS", disabled.Text.Texts[0], "the head becomes $CONNECTION_RAIL_ALLOWPASS again");

        // 7. Place anchors to the nearest edge with the median length.
        Check.Equal(20f, ConnectionModel.MedianLength(new[] { Conn("ROAD", new Vector3(0, 0, 0), new Vector3(0, 0, 8)), Conn("ROAD", new Vector3(0, 0, 0), new Vector3(0, 0, 20)) }, "ROAD"), "the median of two lengths is the larger");
        Check.Equal(12f, ConnectionModel.MedianLength(Array.Empty<Connection>(), "ROAD"), "no existing connection falls back to the default length");
        var placed = ConnectionModel.Place(Doc(new[] { "$TYPE_FACTORY" }), "ROAD", new Vector3(0, 0, 0),
            new Bounds3(new Vector3(-10, 0, -10), new Vector3(10, 0, 10)), Array.Empty<Connection>());
        var placedConn = ConnectionModel.Parse(placed.Text.Texts);
        Check.Equal(1, placedConn.Count, "place adds one connection");
        Check.Equal(new Vector3(-10, 0, 0), placedConn[0].Front, "the connection anchors to the nearest edge");
        Check.Equal(new Vector3(2, 0, 0), placedConn[0].Back, "and extends the default length inward");

        // 8. Spacing rejects a pedestrian connection too close to another.
        var ped1 = Conn("PEDESTRIAN", new Vector3(0, 0, 0), new Vector3(0, 0, 10));
        Check.Require(!ConnectionModel.SpacingValid(Conn("PEDESTRIAN", new Vector3(1, 0, 0), new Vector3(1, 0, 10)), new[] { ped1 }), "a pedestrian connection too close to another is rejected");
        Check.Require(ConnectionModel.SpacingValid(Conn("PEDESTRIAN", new Vector3(10, 0, 0), new Vector3(10, 0, 10)), new[] { ped1 }), "a pedestrian connection far enough apart is accepted");

        // 9. RailPairCrosses sees a pair whose front span crosses the candidate span.
        var existing = new[]
        {
            Conn("RAIL_ALLOWPASS", new Vector3(5, 0, -5), new Vector3(5, 0, -3), "rail-pair-0"),
            Conn("RAIL_ALLOWPASS", new Vector3(5, 0, 5), new Vector3(5, 0, 3), "rail-pair-0"),
        };
        Check.Require(ConnectionModel.RailPairCrosses(new Vector3(0, 0, 0), new Vector3(10, 0, 0), 0f, existing), "a candidate spanning the existing pair is a crossing");
        Check.Require(!ConnectionModel.RailPairCrosses(new Vector3(0, 0, 10), new Vector3(10, 0, 10), 0f, existing), "a candidate clear of the existing pair is not");

        // 10. MoveTo snaps a single connection to the nearest edge, keeping its length.
        var moved = ConnectionModel.MoveTo(Conn("ROAD", new Vector3(0, 0, 0), new Vector3(5, 0, 0)), null, new Vector3(0, 0, 0),
            new Bounds3(new Vector3(-10, 0, -10), new Vector3(10, 0, 10)));
        Check.Require(moved != null, "a single connection moves");
        Check.Equal(new Vector3(-10, 0, 0), moved!.Value.Front, "the single connection snaps to the nearest edge");
        Check.Equal(new Vector3(-5, 0, 0), moved.Value.Back, "and keeps its length inward");

        // 11. WriteCoordinates rewrites only the changed coordinate lines.
        var wc = Doc(new[] { "$CONNECTION_ROAD", "-1 0 -2", "-3 0 -4" });
        var wcConn = ConnectionModel.Parse(wc.Text.Texts)[0];
        var rewritten = ConnectionModel.WriteCoordinates(wc, wcConn, new Vector3(1, 0, 2), new Vector3(-3, 0, -4));
        Check.Equal("$CONNECTION_ROAD", rewritten.Text.Texts[0], "the head line is untouched");
        Check.Equal("1.0000 0.0000 2.0000", rewritten.Text.Texts[1], "the changed front is rewritten");
        Check.Equal("-3 0 -4", rewritten.Text.Texts[2], "the unchanged back keeps its bytes");

        // 12. Remove drops the connection's three lines.
        var rm = Doc(new[] { "$NAME_STR \"x\"", "$CONNECTION_ROAD", "-1 0 -2", "-3 0 -4", "end" });
        var rmConn = ConnectionModel.Parse(rm.Text.Texts)[0];
        var removed = ConnectionModel.Remove(rm, rmConn, new[] { rmConn });
        Check.Equal(2, removed.Text.Lines.Count, "remove drops the three connection lines");
        Check.Equal("$NAME_STR \"x\"", removed.Text.Texts[0], "the name line remains");
        Check.Equal("end", removed.Text.Texts[1], "the end line remains");

        // 13. Problems lists a spacing error for two too-close pedestrians.
        var problems = ConnectionModel.Problems(ConnectionModel.Parse(new[] { "$CONNECTION_PEDESTRIAN", "0 0 0", "0 0 10", "$CONNECTION_PEDESTRIAN", "1 0 0", "1 0 10" }));
        Check.Equal(2, problems.Count, "two too-close pedestrians produce two problems");
        Check.Require(problems[0].Message.Contains("too close"), "the problem message explains the spacing");
    }
}
