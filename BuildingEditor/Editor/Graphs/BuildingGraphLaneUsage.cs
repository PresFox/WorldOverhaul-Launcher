namespace WorldOverhaul.BuildingEditor.Graphs;

[Flags]
internal enum LaneFlow
{
    None = 0,
    Incoming = 1,
    Outgoing = 2,
    Both = Incoming | Outgoing
}

/// <summary>Directed lanes available between the door ports and each vehicle spot.</summary>
internal sealed class BuildingGraphLaneUsage
{
    static readonly IReadOnlySet<string> Empty = new HashSet<string>();
    readonly Dictionary<string, HashSet<string>> arrivals = [];
    readonly Dictionary<string, HashSet<string>> departures = [];
    readonly Dictionary<string, LaneFlow> flows = [];
    readonly HashSet<string> shared = [];

    public LaneFlow FlowOf(string laneId) => flows.GetValueOrDefault(laneId);
    public bool ServesBay(string laneId) => flows.ContainsKey(laneId);
    public bool IsShared(string laneId) => shared.Contains(laneId);
    public IReadOnlySet<string> Arriving(string placeId) => arrivals.TryGetValue(placeId, out var lanes) ? lanes : Empty;
    public IReadOnlySet<string> Leaving(string placeId) => departures.TryGetValue(placeId, out var lanes) ? lanes : Empty;

    public BuildingGraphLaneUsage(BuildingGraphSnapshot graph)
    {
        if (graph.DynamicAccess) return; // No per-vehicle lane links exist until the simulation runs.
        var outgoing = graph.Lanes.ToLookup(lane => lane.From);
        var incoming = graph.Lanes.ToLookup(lane => lane.To);
        var junctionMoves = graph.Nodes.Where(node => node.Moves.Count > 0).ToDictionary(node => node.Id,
            node => node.Moves.Select(move => (move.From, move.To)).ToHashSet());
        var doors = graph.Doors.ToDictionary(door => door.Index);
        var terminals = graph.Nodes.Where(node => node.Role is "door-in" or "door-out" or "place")
            .Select(node => node.Id).Concat(graph.Places.Select(place => place.Node)).ToHashSet();
        bool Allows(GraphNode port, string use) =>
            port.Door is >= 0 && doors.TryGetValue((uint)port.Door.Value, out var door) &&
            (door.Use == "both" || door.Use == use);
        var entrances = graph.Nodes.Where(node => node.Role == "door-in" && Allows(node, "in")).ToArray();
        var exits = graph.Nodes.Where(node => node.Role == "door-out" && Allows(node, "out"));
        var fromAnyEntrance = Trace(entrances.Select(node => node.Id), forward: true);
        var toAnyExit = Trace(exits.Select(node => node.Id), forward: false);

        foreach (var place in graph.Places)
        {
            var fromAllowedEntrances = place.EntryDoors.Count == 0 ? fromAnyEntrance :
                Trace(entrances.Where(node => place.EntryDoors.Contains((uint)node.Door!.Value)).Select(node => node.Id),
                    forward: true);
            var arriving = Trace([place.Node], forward: false);
            arriving.IntersectWith(fromAllowedEntrances);
            arrivals.Add(place.Id, arriving);

            var leaving = Trace([place.Node], forward: true);
            leaving.IntersectWith(toAnyExit);
            departures.Add(place.Id, leaving);

            // A lane used for both arrival and departure at one spot still serves just one spot.
            foreach (var lane in arriving.Union(leaving))
            {
                if (flows.TryGetValue(lane, out var flow)) shared.Add(lane);
                if (arriving.Contains(lane)) flow |= LaneFlow.Incoming;
                if (leaving.Contains(lane)) flow |= LaneFlow.Outgoing;
                flows[lane] = flow;
            }
        }

        HashSet<string> Trace(IEnumerable<string> starts, bool forward)
        {
            var adjacency = forward ? outgoing : incoming;
            var pending = new Queue<GraphLane>();
            var lanes = new HashSet<string>();
            var expandedOpenNodes = new HashSet<string>();
            void Visit(GraphLane lane)
            {
                if (lanes.Add(lane.Id)) pending.Enqueue(lane);
            }
            foreach (var start in starts)
                foreach (var firstLane in adjacency[start]) Visit(firstLane);
            while (pending.TryDequeue(out var lane))
            {
                string node = forward ? lane.To : lane.From;
                if (terminals.Contains(node)) continue;
                // At a restricted junction the permitted continuation depends on the lane
                // we arrived on. At an open junction we can expand every continuation once.
                if (!junctionMoves.TryGetValue(node, out var moves) && !expandedOpenNodes.Add(node)) continue;
                foreach (var next in adjacency[node])
                    if (moves == null || moves.Contains(forward ? (lane.Id, next.Id) : (next.Id, lane.Id)))
                        Visit(next);
            }
            return lanes;
        }
    }
}
