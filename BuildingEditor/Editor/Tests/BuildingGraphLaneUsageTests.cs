using WorldOverhaul.BuildingEditor.Graphs;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class BuildingGraphLaneUsageTests
{
    public static void SharedRoadsAndSpotAccess()
    {
        static GraphDoor Door(uint index, string use) => new(index, use, default, 0, 0, "ground", null);
        static GraphNode Node(string id, string role = "point", int? door = null) =>
            new(id, default, "ground", role, door, "", 0, "");
        static GraphPlace Place(string id, params uint[] doors) =>
            new(id, id, "noflip", "noflip", 0, 1, default, default, [], [], doors);
        static GraphLane Lane(string from, string to) =>
            new($"{from}-{to}", from, to, [], 3, null, null, "", null, null, 2);

        var graph = new BuildingGraphSnapshot([], [Door(0, "both"), Door(1, "in"), Door(2, "out")],
            [Place("a", 0), Place("b")],
            [
                Node("in0", "door-in", 0), Node("in1", "door-in", 1), Node("out", "door-out", 0),
                Node("wrongIn", "door-in", 2), Node("wrongOut", "door-out", 1),
                Node("a", "place"), Node("b", "place"), Node("fork", "split"), Node("join", "merge"),
                Node("loop"), Node("dead"), Node("first"), Node("last")
            ],
            [
                Lane("in0", "fork"), Lane("in1", "fork"), Lane("fork", "a"), Lane("fork", "b"),
                Lane("a", "join"), Lane("b", "join"), Lane("join", "out"),
                Lane("wrongIn", "fork"), Lane("join", "wrongOut"), Lane("fork", "dead"),
                Lane("fork", "loop"), Lane("loop", "fork"), Lane("a", "b"),
                Lane("in0", "first"), Lane("a", "first"), Lane("first", "last"), Lane("last", "a"), Lane("last", "out")
            ]);
        var usage = new BuildingGraphLaneUsage(graph);
        Check.Equal(LaneFlow.Incoming, usage.FlowOf("in0-fork"), "The permitted entrance aisle serves arrivals");
        Check.Equal(LaneFlow.Outgoing, usage.FlowOf("join-out"), "The exit aisle serves departures");
        Check.Equal(LaneFlow.Both, usage.FlowOf("first-last"), "A directed lane can be part of both arrival and departure routes");
        Check.Equal(LaneFlow.None, usage.FlowOf("wrongIn-fork"), "A port on an exit-only door gives no incoming flow");
        Check.Equal(LaneFlow.None, usage.FlowOf("fork-dead"), "A disconnected branch has no bay flow");
        Check.Require(!usage.ServesBay("fork-dead"), "A dead-end spur serves no vehicle spot");
        Check.Require(usage.ServesBay("fork-a") && usage.ServesBay("in0-fork"),
            "Private bay access and shared roads both serve a vehicle spot");
        var shared = graph.Lanes.Where(lane => usage.IsShared(lane.Id)).Select(lane => lane.Id).ToHashSet();
        Check.Require(shared.SetEquals(["in0-fork", "join-out", "fork-loop", "loop-fork"]),
            "Only roads serving two different vehicle spots are shared, including reachable loops");
        Check.Require(usage.Arriving("b").SetEquals(["in0-fork", "in1-fork", "fork-b", "fork-loop", "loop-fork"]),
            "The unrestricted bay can use both valid entrances and cannot use a link through another bay");
        Check.Require(usage.Arriving("a").SetEquals(["in0-fork", "fork-a", "fork-loop", "loop-fork",
            "in0-first", "first-last", "last-a"]), "The restricted bay uses only its allowed entrance");
        Check.Require(usage.Leaving("a").SetEquals(["a-join", "join-out", "a-first", "first-last", "last-out"]),
            "Leaving uses only valid exits and cannot pass through another bay");
        Check.Require(!usage.IsShared("first-last"), "A road used in both directions of travel for one spot is private to it");

        var restricted = new BuildingGraphLaneUsage(graph with
        {
            Nodes = graph.Nodes.Select(node => node.Id switch
            {
                "fork" => node with { Role = "junction", Moves = [
                    new("in0-fork", "fork-loop", 2), new("loop-fork", "fork-b", 1), new("in1-fork", "fork-a", 1)] },
                "join" => node with { Moves = [new("b-join", "join-out", 1)] },
                _ => node
            }).ToArray()
        });
        Check.Require(restricted.Arriving("b").SetEquals(["in0-fork", "fork-loop", "loop-fork", "fork-b"]),
            "A second visit to the junction from the loop opens the permitted turn to B");
        Check.Require(restricted.Arriving("a").SetEquals(["in0-first", "first-last", "last-a"]),
            "A turn from a disallowed entrance cannot give A a route through the junction");
        Check.Equal(LaneFlow.None, restricted.FlowOf("fork-a"), "An unreachable turn is absent from the road overlay");
        Check.Require(restricted.Leaving("a").SetEquals(["a-first", "first-last", "last-out"]) &&
            restricted.Leaving("b").SetEquals(["b-join", "join-out"]),
            "The reverse traversal from each exit uses authored turns in their driving direction");
        Check.Require(!restricted.IsShared("in0-fork") && !restricted.IsShared("join-out"),
            "Allowing only B through the junction also updates which aisles serve multiple spots");
    }
}
