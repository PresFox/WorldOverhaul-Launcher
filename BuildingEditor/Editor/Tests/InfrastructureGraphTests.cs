using WorldOverhaul.BuildingEditor.Graphs;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class InfrastructureGraphTests
{
    internal const string Authored = """
        <buildingGraph format="1" building="fixture_garage" source="authored">
          <levels>
            <level id="ground" height="0"/>
            <level id="upper" height="2" clearance="4.25"/>
          </levels>
          <groups>
            <group id="gate" moving="2" leavingFirst="no"/>
          </groups>
          <doors>
            <door id="door" connection="7" x="2" y="0" z="-10" dirX="0" dirZ="1"
                  right="out" left="variable" laneOffset="2" level="ground" group="gate"/>
          </doors>
          <bays>
            <bay id="bay" kind="station" x="24" y="2" z="10" angle="90" length="6" flip="no"
                 electric="yes" follows="door.left" group="gate">
              <entry x="21" y="2" z="10"/>
              <exit x="27" y="2" z="10"/>
            </bay>
          </bays>
          <nodes>
            <node id="start" role="door" doorLane="door.left" level="ground" x="0" y="0" z="-10"/>
            <node id="turn" role="junction" level="upper" x="20" y="2" z="10">
              <move from="ramp" to="deck"/>
            </node>
            <node id="end" role="point" level="upper" x="30" y="2" z="10"/>
          </nodes>
          <lanes>
            <lane id="ramp" from="start" to="turn" speed="3.5" follows="door.left" group="gate">
              <line x="0" y="0" z="0"/>
              <arc x="10" y="2" z="10" angle="90"/>
            </lane>
            <lane id="deck" from="turn" to="end" width="6" direction="forward" electric="yes"/>
          </lanes>
        </buildingGraph>
        """;

    internal static readonly byte[] Definition = """
        $CONNECTION_ROAD
        0 0 -12
        0 0 -8
        $VEHICLE_STATION
        0 0 6
        0 0 -1
        $OFFSET_CONNECTION_XYZW
        end
        """u8.ToArray();

    internal static void MissingLibrary()
    {
        string root = Directory.CreateTempSubdirectory("wo-building-graph-missing-").FullName;
        try
        {
            string path = Path.Combine(root, "authored.xml");
            File.WriteAllText(path, Authored);
            CheckMissingLibrary(path, root);

            string previous = Path.Combine(root, "previous.xml");
            File.WriteAllText(previous, """
                <buildingGraph format="1" building="earlier" source="authored"><places/></buildingGraph>
                """);
            Check.Require(!BuildingGraphReader.Load(previous, root).DynamicAccess,
                "The old places-based format can open without loading Infrastructure");
            File.WriteAllText(previous, """
                <buildingGraph format="1" building="older" source="points"><places/></buildingGraph>
                """);
            Check.Equal("points", BuildingGraphReader.Load(previous, root).Source,
                "A previous-format conversion can still open for inspection");
        }
        finally { Directory.Delete(root, true); }
    }

    internal static void NativeApi3(string gameRoot)
    {
        string root = Directory.CreateTempSubdirectory("wo-building-graph-api3-").FullName;
        try
        {
            string path = Path.Combine(root, "authored.xml");
            File.WriteAllText(path, Authored);
            CheckAuthored(BuildingGraphReader.Load(path, gameRoot));

            string invalid = Path.Combine(root, "invalid.xml");
            File.WriteAllText(invalid, Authored.Replace("</buildingGraph>", "<unknown/></buildingGraph>", StringComparison.Ordinal));
            Check.Reject(() => BuildingGraphReader.Load(invalid, gameRoot), "Unknown XML graph section", "not part of the format");
            File.WriteAllText(invalid, Authored.Replace("to=\"end\"", "to=\"absent\"", StringComparison.Ordinal));
            Check.Reject(() => BuildingGraphReader.Load(invalid, gameRoot), "Unknown graph node", "unknown nodes");

            var converted = BuildingGraphReader.FromDefinition(gameRoot, Definition, "fixture_ini");
            Check.Require(converted is { DynamicAccess: true, Building: "fixture_ini", Source: "ini" } &&
                converted.Notes.Contains("OFFSET_CONNECTION_XYZW", StringComparison.Ordinal),
                "The definition converter must return the native source, identity and diagnostic");
            var door = converted.Doors.Single();
            Check.Require(door is { Id: "d0", Connection: 0, Right: "in", Left: "out" } &&
                door.Position == new GraphPoint(0, 0, -12), "The INI road connection must become an entrance with two ports");
            var bay = converted.Places.Single();
            Check.Require(bay is { Id: "station.0", Kind: "station" } && bay.Stop == new GraphPoint(0, 0, 6) &&
                bay.Entry.Single() == new GraphPoint(0, 0, -1), "The INI station must keep its stop and turn point");

            CheckOnDemand(path, root, gameRoot);
        }
        finally { Directory.Delete(root, true); }
    }

    static void CheckAuthored(BuildingGraphSnapshot graph)
    {
        Check.Require(graph is { DynamicAccess: true, Building: "fixture_garage", Source: "authored" },
            "The API 3 graph must retain the authored identity and dynamic access");
        Check.Require(graph.Levels.SequenceEqual(new[] { new GraphLevel("ground", 0, null), new GraphLevel("upper", 2, 4.25) }) &&
            graph.Groups.SequenceEqual(new[] { new GraphGroup("gate", 2, false) }), "Both native levels and the traffic group must survive");
        var door = graph.Doors.Single();
        Check.Require(door is { Id: "door", Connection: 7, Right: "out", Left: "variable", LaneOffset: 2, Group: "gate" } &&
            door.Position == new GraphPoint(2, 0, -10), "The entrance must retain each port's direction and its offset");
        var bay = graph.Places.Single();
        Check.Require(bay is { Id: "bay", Kind: "station", Electric: true, Follows: "door.left", Length: 6, Group: "gate" } &&
            bay.Entry.Single() == new GraphPoint(21, 2, 10) && bay.Exit.Single() == new GraphPoint(27, 2, 10),
            "The bay must retain separate access points and its variable door port");
        Check.Require(graph.Nodes.Count == 3 && graph.Nodes.Single(n => n.Id == "start").DoorLane == "door.left" &&
            graph.Nodes.Single(n => n.Id == "turn").Moves.SequenceEqual(new[] { new GraphMove("ramp", "deck", 0) }),
            "The native node ports and explicit junction move must survive");

        var ramp = graph.Lanes.Single(lane => lane.Id == "ramp");
        Check.Require(graph.Lanes.Count == 2 && ramp is { From: "start", To: "turn", Speed: 3.5, Follows: "door.left", Group: "gate" } &&
            graph.Lanes.Single(lane => lane.Id == "deck") is { Width: 6, Direction: 1, Electric: true },
            "Native lane sections must retain their speed, width, direction, and port references");
        Check.Require(ramp.Points.Count > 10 &&
            ramp.Points[0] == new GraphPoint(0, 0, 0) && ramp.Points[^1] == new GraphPoint(10, 2, 10),
            "A rising arc must contain sampled points and keep both interior piece boundaries");
        Check.Require(ramp.Points.Any(p => p.Y is > 0.9 and < 1.1) &&
            ramp.Points.All(p => Math.Abs(Math.Pow(p.X - 10, 2) + p.Z * p.Z - 100) < 0.0001),
            "Arc samples must follow the actual quarter circle and include intermediate elevations");
        Check.Require(Math.Abs(ramp.Length - (20 + Math.Sqrt(25 * Math.PI * Math.PI + 4))) < 0.0001,
            "Native lane length must account for the rise, arc and both straights");
    }

    static void CheckOnDemand(string path, string root, string gameRoot)
    {
        string selectedWorldOverhaul = Path.Combine(root, "WorldOverhaul");
        string otherBinaryFolder = Directory.CreateDirectory(Path.Combine(selectedWorldOverhaul, "bin")).FullName;
        string installedLibrary = Path.Combine(gameRoot, "WorldOverhaul", "include", "buildingGraph.dll");
        File.Copy(installedLibrary, Path.Combine(otherBinaryFolder, "buildingGraph.dll"));
        CheckMissingLibrary(path, root);

        string expectedFolder = Directory.CreateDirectory(Path.Combine(selectedWorldOverhaul, "include")).FullName;
        string selectedLibrary = Path.Combine(expectedFolder, "buildingGraph.dll");
        File.Copy(installedLibrary, selectedLibrary);
        CheckAuthored(BuildingGraphReader.Load(path, root));

        File.Delete(selectedLibrary);
        CheckMissingLibrary(path, root);
    }

    static void CheckMissingLibrary(string path, string root)
    {
        string selectedLibrary = Path.Combine(root, "WorldOverhaul", "include", "buildingGraph.dll");
        Check.Reject(() => BuildingGraphReader.Load(path, root), "Current XML requires the selected installation's DLL", selectedLibrary);
        Check.Reject(() => BuildingGraphReader.FromDefinition(root, Definition, "fixture_ini"),
            "INI conversion requires the selected installation's DLL", selectedLibrary);
    }
}
