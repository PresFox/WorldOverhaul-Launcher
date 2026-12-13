using System.Numerics;
using WorldOverhaul.BuildingEditor.Graphs;

namespace WorldOverhaul.BuildingEditor.Viewport;

[Flags]
internal enum RoutingLayers
{
    None = 0,
    Lanes = 1,
    Routes = 2,
    Bays = 4,
    Doors = 8,
    All = Lanes | Routes | Bays | Doors
}

/// <summary>Routing guides in building-local metres, projected with the displayed building camera.</summary>
internal sealed class BuildingRoutingOverlay
{
    static readonly Vector4 RoadFill = RoutingColors.Guide(RoutingColors.Road);
    static readonly Vector4 RoadMark = RoutingColors.Guide(RoutingColors.CentreMark, .9f);
    static readonly Vector4 Approach = RoutingColors.Guide(RoutingColors.Approach);
    static readonly Vector4 OtherLane = RoutingColors.Guide(RoutingColors.OtherLane, .8f);
    static readonly Vector4 DoorColor = RoutingColors.Guide(RoutingColors.Entrance);
    static readonly Vector4 OutboundColor = RoutingColors.Guide(RoutingColors.Exit);
    static readonly Vector4 IncomingRoad = RoutingColors.Guide(RoutingColors.IncomingLane, .82f);
    static readonly Vector4 OutgoingRoad = RoutingColors.Guide(RoutingColors.OutgoingLane, .82f);
    static readonly Vector3 Lift = new(0, .04f, 0);

    internal OverlayBatch Guides { get; } = new();
    internal Bounds3 Bounds { get; private set; } = Bounds3.Empty;

    static Vector3 Position(GraphPoint p) => new((float)p.X, (float)p.Y, (float)p.Z);

    void Include(Vector3 point) => Bounds = Bounds.Union(new Bounds3(point, point));

    internal BuildingRoutingOverlay(BuildingGraphSnapshot graph)
        : this(graph, new BuildingGraphLaneUsage(graph), null, false) { }

    internal BuildingRoutingOverlay(BuildingGraphSnapshot graph, BuildingGraphLaneUsage usage, string? placeId,
        bool departing, RoutingLayers layers = RoutingLayers.All, IReadOnlyList<SharedThroughAisle>? throughAisles = null)
        : this(graph, usage, departing, layers, throughAisles,
            placeId == null ? new HashSet<string>() : new HashSet<string> { placeId }) { }

    internal static BuildingRoutingOverlay ForSelection(BuildingGraphSnapshot graph, BuildingGraphLaneUsage usage,
        IReadOnlySet<string> placeIds, bool departing, RoutingLayers layers, IReadOnlyList<SharedThroughAisle> throughAisles) =>
        new(graph, usage, departing, layers, throughAisles, placeIds);

    BuildingRoutingOverlay(BuildingGraphSnapshot graph, BuildingGraphLaneUsage usage, bool departing, RoutingLayers layers,
        IReadOnlyList<SharedThroughAisle>? throughAisles, IReadOnlySet<string> placeIds)
    {
        bool lanesVisible = layers.HasFlag(RoutingLayers.Lanes);
        bool routesVisible = layers.HasFlag(RoutingLayers.Routes);
        if (lanesVisible || routesVisible)
            AddLanes(graph, usage, placeIds, departing, lanesVisible, routesVisible, throughAisles);
        if (layers.HasFlag(RoutingLayers.Doors)) AddDoors(graph);
        if (layers.HasFlag(RoutingLayers.Bays))
        {
            foreach (var place in graph.Places.OrderBy(p => placeIds.Contains(p.Id)))
            {
                bool selected = placeIds.Contains(place.Id);
                Bounds = Bounds.Union(RoutingBayMarkers.Add(Guides, place, selected, placeIds.Count > 0 && !selected));
            }
        }
    }

    void AddLanes(BuildingGraphSnapshot graph, BuildingGraphLaneUsage usage, IReadOnlySet<string> placeIds,
        bool departing, bool lanesVisible, bool routesVisible, IReadOnlyList<SharedThroughAisle>? throughAisles)
    {
        var nodes = graph.Nodes.ToDictionary(n => n.Id, n => Position(n.Position), StringComparer.Ordinal);
        if (graph.DynamicAccess && routesVisible)
        {
            foreach (var bay in graph.Places)
            {
                if (placeIds.Count > 0 && !placeIds.Contains(bay.Id)) continue;
                if (placeIds.Count == 0 || !departing) AddAccessPoint(bay.Entry[0], DoorColor);
                if (placeIds.Count == 0 || departing) AddAccessPoint(bay.Exit[0], OutboundColor);
            }
            void AddAccessPoint(GraphPoint point, Vector4 color)
            {
                var p = Position(point);
                Include(p);
                Guides.Handles.Add(new(p + Lift, .25f, color, HandleShape.Square));
            }
        }
        if (graph.DynamicAccess && !lanesVisible) return;
        var route = !graph.DynamicAccess && routesVisible && placeIds.Count > 0
            ? placeIds.SelectMany(id => departing ? usage.Leaving(id) : usage.Arriving(id)).ToHashSet()
            : null;
        var routeColor = departing ? OutboundColor : DoorColor;
        var outgoingSurfaces = new List<OverlayQuad>();
        var incomingLeftHalves = new List<OverlayQuad>();
        IReadOnlyList<SharedThroughAisle> aisles = !graph.DynamicAccess && lanesVisible && route == null
            ? throughAisles ?? SharedThroughAisles.Build(graph, usage) : [];
        var represented = aisles.SelectMany(aisle => aisle.LaneIds).ToHashSet();
        // Draw the inspected routes last where two directed lanes occupy the same space.
        foreach (var lane in graph.Lanes.OrderBy(l => route?.Contains(l.Id) == true))
        {
            bool road = usage.IsShared(lane.Id);
            var flow = usage.FlowOf(lane.Id);
            bool unassigned = flow == LaneFlow.None;
            bool active = route?.Contains(lane.Id) == true;
            var path = new List<Vector3>(lane.Points.Count + 2) { nodes[lane.From] };
            void Append(Vector3 p) { if (p != path[^1]) path.Add(p); }
            foreach (var point in lane.Points) Append(Position(point));
            Append(nodes[lane.To]);
            if (path.Count < 2) continue;

            var width = (float)(lane.Width ?? 3);
            if (graph.DynamicAccess)
            {
                // A wide lane can prefer the reverse direction. Narrow lanes with no
                // 'follows' run from -> to. Both-way and road-dependent lanes have no fixed arrow.
                AddRibbon(path, width, RoadFill, LaneFlow.None, outgoingSurfaces, incomingLeftHalves);
                if (lane.Follows.Length > 0 || (lane.Width != null && lane.Direction == 0))
                    AddRoadMarkings(path);
                else
                {
                    if (lane.Direction < 0) path.Reverse();
                    AddRouteDirection(path, width, RoadMark);
                }
                continue;
            }
            if (represented.Contains(lane.Id))
            {
                // Fit includes the original approach to each split/merge even when
                // the overview draws the physical aisle as one surface.
                AddRibbon(path, width, null, LaneFlow.None, outgoingSurfaces, incomingLeftHalves);
                continue;
            }
            if (lanesVisible)
            {
                var overviewFlow = route == null && road ? flow : LaneFlow.None;
                Vector4? fill = overviewFlow switch
                {
                    LaneFlow.Incoming or LaneFlow.Both => IncomingRoad,
                    LaneFlow.Outgoing => OutgoingRoad,
                    _ when active => routeColor with { W = .52f },
                    _ when road => RoadFill with { W = .45f },
                    _ when unassigned && route == null => OtherLane with { W = .28f },
                    _ => null
                };
                AddRibbon(path, width, fill, overviewFlow, outgoingSurfaces, incomingLeftHalves);
            }
            if (active) AddRouteDirection(path, width, routeColor);
            else if (route == null && road && lanesVisible) AddRoadMarkings(path);
            else if (route == null && (unassigned ? lanesVisible : routesVisible))
                // With road surfaces hidden, keep the shared sections of each route connected.
                for (int i = 1; i < path.Count; ++i)
                    Guides.Lines.Add(new(path[i - 1] + Lift, path[i] + Lift, unassigned ? OtherLane : Approach));
        }
        // Distinct lane IDs often occupy the very same pavement, even with different
        // endpoints. Sandwich the outbound ribbons between the two inbound halves:
        // isolated lanes keep their full colour and coincident lanes show both uses.
        Guides.Quads.AddRange(outgoingSurfaces);
        Guides.Quads.AddRange(incomingLeftHalves);
        foreach (var aisle in aisles) AddThroughAisle(aisle);
    }

    void AddThroughAisle(SharedThroughAisle aisle)
    {
        var start = aisle.Path[0] + Lift;
        var end = aisle.Path[^1] + Lift;
        var halfWidth = Side(start, end) * (aisle.Width * .5f);
        Vector3[] corners = [start - halfWidth, end - halfWidth, end + halfWidth, start + halfWidth];
        var color = aisle.FromDoor < aisle.ToDoor ? IncomingRoad : OutgoingRoad;
        Guides.Quads.Add(new(corners, color) { ProjectedOnly = true });
        foreach (var corner in corners) Include(corner);

        var delta = end - start;
        float length = delta.Length();
        int count = Math.Max(1, (int)MathF.Round(length / 8f));
        float size = Math.Min(aisle.Width * .6f, Math.Min(1.8f, length * .35f));
        var shaft = Vector3.Normalize(delta) * size;
        for (int i = 0; i < count; ++i)
        {
            var centre = start + delta * ((i + .5f) / count);
            AddArrow(centre - shaft * .5f, delta, size, RoadMark);
        }
    }

    void AddDoors(BuildingGraphSnapshot graph)
    {
        var doors = graph.Doors.ToDictionary(d => (long)d.Index);
        foreach (var node in graph.Nodes)
        {
            var p = Position(node.Position);
            Include(p);
            if (node.Role is "door-in" or "door-out" && node.Door is { } connection && doors.TryGetValue(connection, out var door))
            {
                bool inbound = node.Role == "door-in";
                var heading = new Vector3((float)door.DirX, 0, (float)door.DirZ);
                var color = inbound ? DoorColor : OutboundColor;
                Guides.Handles.Add(new(p + Lift, .32f, color, HandleShape.Square));
                AddArrow(p + Lift, inbound ? -heading : heading, 1.6f, color);
            }
        }
        foreach (var door in graph.Doors)
        {
            var p = Position(door.Position);
            Include(p);
            var color = door.Use switch { "in" => DoorColor, "out" => OutboundColor, _ => RoadMark };
            Guides.Handles.Add(new(p + Lift, .60f, color, HandleShape.Diamond));
            if (!graph.DynamicAccess) continue;
            var inward = new Vector3((float)door.DirX, 0, (float)door.DirZ);
            var right = Side(Vector3.Zero, inward) * (float)door.LaneOffset;
            AddPort(p + right, door.Right);
            AddPort(p - right, door.Left);
            void AddPort(Vector3 point, string use)
            {
                Include(point);
                var tint = use switch { "in" => DoorColor, "out" => OutboundColor, _ => RoadMark };
                Guides.Handles.Add(new(point + Lift, .32f, tint, HandleShape.Square));
                if (use != "variable") AddArrow(point + Lift, use == "in" ? inward : -inward, 1.6f, tint);
            }
        }
    }

    static Vector3 Side(Vector3 a, Vector3 b)
    {
        var normal = new Vector3(b.Z - a.Z, 0, a.X - b.X);
        return normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.Zero;
    }

    void AddRibbon(List<Vector3> path, float width, Vector4? fill, LaneFlow flow,
        List<OverlayQuad> outgoingSurfaces, List<OverlayQuad> incomingLeftHalves)
    {
        // Incoming and outgoing segments share their pair of offset vertices at bends.
        // Bound the miter at tight hairpins so it cannot overshoot the next aisle.
        var sides = new Vector3[path.Count - 1];
        for (int i = 0; i < sides.Length; i++)
            sides[i] = Side(path[i], path[i + 1]);
        var previousLeft = Vector3.Zero;
        var previousRight = Vector3.Zero;
        for (int i = 0; i < path.Count; i++)
        {
            var incoming = sides[Math.Max(i - 1, 0)];
            var outgoing = sides[Math.Min(i, sides.Length - 1)];
            var bisector = incoming + outgoing;
            var miter = bisector.LengthSquared() > .0001f ? Vector3.Normalize(bisector) : outgoing;
            float scale = Math.Max(.5f, Vector3.Dot(miter, incoming == Vector3.Zero ? outgoing : incoming));
            var halfWidth = miter * (.5f * width / scale);
            var p = path[i] + Lift;
            var left = p - halfWidth;
            var right = p + halfWidth;
            Include(left);
            Include(right);
            if (i > 0 && fill is { } color)
            {
                if (flow.HasFlag(LaneFlow.Incoming))
                {
                    var previous = path[i - 1] + Lift;
                    incomingLeftHalves.Add(new([previousLeft, left, p, previous], color) { ProjectedOnly = true });
                    var rightHalf = flow == LaneFlow.Both ? outgoingSurfaces : Guides.Quads;
                    rightHalf.Add(new([previous, p, right, previousRight], flow == LaneFlow.Both ? OutgoingRoad : color) { ProjectedOnly = true });
                }
                else
                {
                    var fullLane = flow == LaneFlow.Outgoing ? outgoingSurfaces : Guides.Quads;
                    fullLane.Add(new([previousLeft, left, right, previousRight], color) { ProjectedOnly = flow == LaneFlow.Outgoing });
                }
            }
            previousLeft = left;
            previousRight = right;
        }
    }

    void AddRoadMarkings(List<Vector3> path)
    {
        // Carry the dash spacing across the shape points of each directed lane.
        float distance = 0;
        const float spacing = 5, dashLength = 1.15f;
        for (int i = 1; i < path.Count; ++i)
        {
            var delta = path[i] - path[i - 1];
            var length = delta.Length();
            var unit = delta / length;
            for (float d = MathF.Floor(distance / spacing) * spacing + .65f; d < distance + length; d += spacing)
            {
                float start = Math.Max(d, distance), end = Math.Min(d + dashLength, distance + length);
                if (start < end)
                    Guides.Lines.Add(new(path[i - 1] + Lift + unit * (start - distance),
                        path[i - 1] + Lift + unit * (end - distance), RoadMark));
            }
            distance += length;
        }
    }

    void AddRouteDirection(List<Vector3> path, float width, Vector4 color)
    {
        float length = 0;
        for (int i = 1; i < path.Count; ++i) length += Vector3.Distance(path[i - 1], path[i]);
        float arrowAt = Math.Min(length / 2, 4f);
        float distance = 0;
        for (int i = 1; i < path.Count; ++i)
        {
            var start = path[i - 1] + Lift;
            var delta = path[i] - path[i - 1];
            float segment = delta.Length();
            Guides.Lines.Add(new(start, path[i] + Lift, color));
            for (; arrowAt <= distance + segment; arrowAt += 9)
                if (length >= 2.5f)
                    AddArrow(start + delta * ((arrowAt - distance) / segment), delta,
                        Math.Min(width * .43f, length * .23f), color, tipAtPoint: true);
            distance += segment;
        }
    }

    void AddArrow(Vector3 p, Vector3 direction, float size, Vector4 color, bool tipAtPoint = false)
    {
        if (direction.LengthSquared() == 0 || size <= 0) return;
        direction = Vector3.Normalize(direction);
        var side = Side(Vector3.Zero, direction);
        var tip = tipAtPoint ? p : p + direction * size;
        var back = tip - direction * size;
        Guides.Lines.Add(new(back + side * (size * .40f), tip, color));
        Guides.Lines.Add(new(back - side * (size * .40f), tip, color));
        if (!tipAtPoint) Guides.Lines.Add(new(p, tip, color));
        Include(tip);
    }
}
