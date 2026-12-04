using System.Numerics;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Objects;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class ObjectAssemblyTests
{
    static BuildingSchema Schema => BuildingSchema.Load();

    static BuildingDocument Doc(string[] lines) => BuildingDocument.Parse(BuildingText.FromString(string.Join("\n", lines)), Schema);

    static Connection Conn(string type, string? icon, int directiveLine) =>
        new($"c-{type}-{directiveLine}", $"$CONNECTION_{type}", type, new Vector3(0, 0, 0), new Vector3(0, 0, 5), directiveLine, directiveLine + 1, directiveLine + 2, icon, true, null, true, null);

    public static void Assemblies()
    {
        // 1. The fixture parses to one road square with its two corners.
        var fixtureLines = File.ReadAllLines(Fixtures.BuildingFile("building.ini"));
        var fixture = AssemblyModel.Parse(fixtureLines);
        Check.Equal(1, fixture.Count, "the fixture has one assembly");
        Check.Equal("ROAD_DEAD_SQUARE", fixture[0].Type, "the assembly type");
        Check.Equal(AssemblyKind.Square, fixture[0].Kind, "a square assembly");
        Check.Equal(new Vector2(-19f, 21f), fixture[0].A, "the first corner");
        Check.Equal(new Vector2(19f, -24.8f), fixture[0].B, "the second corner");

        // 2. A water square with a height line, and one without.
        var withHeight = AssemblyModel.Parse(new[] { "$CONNECTIONS_WATER_DEAD_SQUARE", "0.0000", "-5.00 3.00", "5.00 -3.00" });
        Check.Equal(1, withHeight.Count, "the water square parses");
        Check.Equal(0f, withHeight[0].Height, "the height line value");
        Check.Equal(1, withHeight[0].HeightLine, "the height line index");
        var withoutHeight = AssemblyModel.Parse(new[] { "$CONNECTIONS_WATER_DEAD_SQUARE", "-5.00 3.00", "5.00 -3.00" });
        Check.Equal(1, withoutHeight.Count, "a water square without a height line parses");
        Check.Require(withoutHeight[0].HeightLine == null, "no height line is recorded");

        // 3. A strip pair gives one strip with width 8 and height = mean.
        var strip = AssemblyModel.Parse(new[] { "$CONNECTION_ROAD_DEAD", "-10 0 0", "$CONNECTION_ROAD_DEAD", "10 2 0" });
        Check.Equal(1, strip.Count, "the two strip halves give one strip");
        Check.Equal(AssemblyKind.Strip, strip[0].Kind, "a strip assembly");
        Check.Equal(8f, strip[0].Width, "a road strip is 8 wide");
        Check.Equal(1f, strip[0].Height, "the strip height is the mean of the two");
        Check.Equal(new Vector2(-10f, 0f), strip[0].A, "the strip a corner");
        Check.Equal(new Vector2(10f, 0f), strip[0].B, "the strip b corner");

        // 4. WorldQuad of a strip is width wide.
        var quad = AssemblyModel.WorldQuad(strip[0]);
        Check.Near(new Vector3(-10f, 1.018f, -4f), quad[0], 1e-4f, "the strip quad's a-left corner");
        Check.Near(new Vector3(10f, 1.018f, 4f), quad[2], 1e-4f, "the strip quad's b-right corner");

        // 5. Write rewrites the value lines only.
        var square = fixture[0];
        var squareDoc = Doc(fixtureLines);
        var same = AssemblyModel.Write(squareDoc, square, square.A, square.B, square.Height);
        Check.Require(same.Text.Encode().SequenceEqual(squareDoc.Text.Encode()), "writing unchanged values is byte-identical");
        var changed = AssemblyModel.Write(squareDoc, square, new Vector2(-19f, 21f), new Vector2(20f, -25f), square.Height);
        Check.Equal("20.0000 -25.0000", changed.Text.Texts[square.LineB], "only the changed corner is rewritten");
        Check.Equal("-19.00 21.00", changed.Text.Texts[square.LineA], "the unchanged corner keeps its bytes");

        // 6. Block for WATER_DEAD_SQUARE has the "0.0000" height line.
        var waterBlock = AssemblyModel.Block(AssemblyModel.TypeOf("WATER_DEAD_SQUARE")!, new Vector2(-5f, 3f), new Vector2(5f, -3f), 0f);
        Check.Equal("$CONNECTIONS_WATER_DEAD_SQUARE", waterBlock[0], "the water square directive");
        Check.Equal("0.0000", waterBlock[1], "the water square writes its height line");
        Check.Equal("-5.0000 3.0000", waterBlock[2], "the first corner");
        Check.Equal("5.0000 -3.0000", waterBlock[3], "the second corner");

        // 7. Block of a strip emits the directive twice separated by a blank.
        var stripBlock = AssemblyModel.Block(AssemblyModel.TypeOf("ROAD_DEAD")!, new Vector2(-10f, 0f), new Vector2(10f, 0f), 0f);
        Check.Equal("$CONNECTION_ROAD_DEAD", stripBlock[0], "the first strip half directive");
        Check.Equal("-10.0000 0.0000 0.0000", stripBlock[1], "the first strip half coordinate");
        Check.Equal("", stripBlock[2], "the two strip halves are separated by a blank");
        Check.Equal("$CONNECTION_ROAD_DEAD", stripBlock[3], "the second strip half directive");
        Check.Equal("10.0000 0.0000 0.0000", stripBlock[4], "the second strip half coordinate");

        // 8. BuiltInLines keeps icon connections and both strip halves, not an icon-less token.
        var connections = new[]
        {
            Conn("ROAD", "road_input.png", 3),
            Conn("TRAMROAD_DEAD", null, 7),
        };
        var assemblies = new[]
        {
            new Assembly("assembly-0", "ROAD_DEAD_SQUARE", AssemblyKind.Square, 0f, new Vector2(-1, -1), new Vector2(1, 1), 10, null, 11, 12, null, 0f, new Vector4(0, 0, 0, 1)),
            new Assembly("assembly-1", "ROAD_DEAD", AssemblyKind.Strip, 0f, new Vector2(0, 0), new Vector2(5, 0), 20, null, 21, 24, 22, 8f, new Vector4(0, 0, 0, 1)),
        };
        var builtIn = AssemblyModel.BuiltInLines(connections, assemblies);
        Check.Require(builtIn.Contains(3), "a connection with an icon is a built-in line");
        Check.Require(!builtIn.Contains(7), "a connection without an icon is not a built-in line");
        Check.Require(builtIn.Contains(10), "a square assembly's directive line is built-in");
        Check.Require(builtIn.Contains(20) && builtIn.Contains(22), "both strip half directives are built-in");
    }
}
