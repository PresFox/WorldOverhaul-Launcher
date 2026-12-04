namespace WorldOverhaul.BuildingEditor.Graphs;

public readonly record struct GraphPoint(double X, double Y, double Z);
public sealed record GraphLevel(string Id, double Height, double? Clearance);
public sealed record GraphDoor(uint Index, string Use, GraphPoint Position, double DirX, double DirZ, string Level, int? PassWith);
public sealed record GraphPlace(string Id, string Node, string Arrival, string Departure, double FacingX, double FacingZ,
    GraphPoint Stop, GraphPoint Turn, IReadOnlyList<GraphPoint> Entry, IReadOnlyList<GraphPoint> Exit, IReadOnlyList<uint> EntryDoors);
public sealed record GraphMove(string From, string To, uint Priority);
public sealed record GraphNode(string Id, GraphPoint Position, string Level, string Role, int? Door, string Place, uint Capacity, string Source)
{
    public string Control { get; init; } = "first-come";
    public IReadOnlyList<GraphMove> Moves { get; init; } = [];
}
public sealed record GraphLane(string Id, string From, string To, IReadOnlyList<GraphPoint> Points, double? Width, double? Speed,
    double? Clearance, string Vehicles, string? Arrival, string? Departure, double Length);

/// <summary>Building-local metres, Y up. Lane shape points exclude the endpoints named by From and To.</summary>
public sealed record BuildingGraphSnapshot(IReadOnlyList<GraphLevel> Levels, IReadOnlyList<GraphDoor> Doors,
    IReadOnlyList<GraphPlace> Places, IReadOnlyList<GraphNode> Nodes, IReadOnlyList<GraphLane> Lanes);
