namespace WorldOverhaul.BuildingEditor.Graphs;

public readonly record struct GraphPoint(double X, double Y, double Z);
public sealed record GraphLevel(string Id, double Height, double? Clearance);
public sealed record GraphDoor(uint Index, string Use, GraphPoint Position, double DirX, double DirZ, string Level, int? PassWith)
{
    public string Id { get; init; } = "";
    public string Right { get; init; } = "";
    public string Left { get; init; } = "";
    public double LaneOffset { get; init; }
    public int? Connection { get; init; }
    public string Group { get; init; } = "";
}
public sealed record GraphGroup(string Id, uint Moving, bool LeavingFirst);
public sealed record GraphPlace(string Id, string Node, string Arrival, string Departure, double FacingX, double FacingZ,
    GraphPoint Stop, GraphPoint Turn, IReadOnlyList<GraphPoint> Entry, IReadOnlyList<GraphPoint> Exit, IReadOnlyList<uint> EntryDoors)
{
    public string Kind { get; init; } = "";
    public double Length { get; init; }
    public bool Electric { get; init; }
    public string Group { get; init; } = "";
    public string Follows { get; init; } = "";
}
public sealed record GraphMove(string From, string To, uint Priority);
public sealed record GraphNode(string Id, GraphPoint Position, string Level, string Role, int? Door, string Place, uint Capacity, string Source)
{
    public string Control { get; init; } = "first-come";
    public string DoorLane { get; init; } = "";
    public IReadOnlyList<GraphMove> Moves { get; init; } = [];
}
public sealed record GraphLane(string Id, string From, string To, IReadOnlyList<GraphPoint> Points, double? Width, double? Speed,
    double? Clearance, string Vehicles, string? Arrival, string? Departure, double Length)
{
    public int Direction { get; init; }
    public string Group { get; init; } = "";
    public bool Electric { get; init; }
    public string Follows { get; init; } = "";
}

/// <summary>Building-local metres, Y up. Lane shape points exclude the endpoints named by From and To.</summary>
public sealed record BuildingGraphSnapshot(IReadOnlyList<GraphLevel> Levels, IReadOnlyList<GraphDoor> Doors,
    IReadOnlyList<GraphPlace> Places, IReadOnlyList<GraphNode> Nodes, IReadOnlyList<GraphLane> Lanes)
{
    // Infrastructure connects a vehicle to lanes at runtime. There is no fixed bay node in these graphs.
    public bool DynamicAccess { get; init; }
    public IReadOnlyList<GraphGroup> Groups { get; init; } = [];
    public string Building { get; init; } = "";
    public string Source { get; init; } = "";
    public string Notes { get; init; } = "";
}
