using System.Numerics;
using Avalonia;
using WorldOverhaul.BuildingEditor.Graphs;

namespace WorldOverhaul.BuildingEditor.Viewport;

internal sealed record LegacyRoutingBadge(Vector3 Position, IReadOnlyList<int> PointIndices);

/// <summary>Authored legacy records in building-local metres. Lines between records are editing guides.</summary>
internal sealed class LegacyRoutingOverlay
{
    static readonly Vector4 In = RoutingColors.Guide(RoutingColors.Entrance);
    static readonly Vector4 Out = RoutingColors.Guide(RoutingColors.Exit);
    static readonly Vector4 Bay = RoutingColors.Guide(RoutingColors.Vehicle);
    static readonly Vector4 Advanced = RoutingColors.Guide(RoutingColors.Approach);
    static readonly Vector4 ParkingDetour = new(.49f, .80f, 1, 1);
    static readonly Vector4 Edge = new(.14f, .13f, .11f, 1);
    static readonly Vector4 Dim = new(.43f, .43f, .40f, 1);
    sealed record Target(string Kind, int Index, Vector3 Center, Vector3[] Corners);
    readonly List<Target> targets = [];
    readonly List<LegacyRoutingBadge> orderLabels = [];

    internal OverlayBatch Guides { get; } = new();
    internal Bounds3 Bounds { get; private set; } = Bounds3.Empty;
    internal (Vector3 Position, string Text)? SelectionLabel { get; private set; }
    internal IReadOnlyList<LegacyRoutingBadge> OrderLabels => orderLabels;

    static Vector3 Position(GraphPoint p) => new((float)p.X, (float)p.Y + .04f, (float)p.Z);
    static bool Station(string pointKind) => pointKind is "stationEntry" or "stationDetour";
    static bool Applies(LegacyGraphPoint point, LegacyGraphBay bay) =>
        Station(point.Kind) == (bay.Kind == "service") && (point.Bay < 0 || point.Bay == bay.Index);
    static Vector4 Tint(Vector4 color, bool muted) => muted ? Vector4.Lerp(color, Dim, .75f) : color;
    static string BayName(LegacyGraphBay bay) => bay.Kind switch
    {
        "personal" => $"Personal parking {bay.Index}", "garage" => $"Garage bay {bay.Index}", _ => $"Service bay {bay.Index}"
    };
    static (string Name, Vector4 Colour, HandleShape Shape) PointStyle(string kind) => kind switch
    {
        "stationEntry" => ("Station entry", In, HandleShape.Square),
        "stationDetour" => ("Station detour", Out, HandleShape.Diamond),
        "parkingDetour" => ("Parking detour", ParkingDetour, HandleShape.Square),
        _ => ("Parking approach", Advanced, HandleShape.Diamond)
    };

    internal LegacyRoutingOverlay(LegacyGraphSnapshot graph, RoutingLayers layers, string? selectedKind, int selectedIndex,
        IReadOnlySet<int> selectedBays)
    {
        var focusedBays = selectedBays.Where(i => (uint)i < graph.Bays.Count).Select(i => graph.Bays[i]).ToArray();
        var focusedPoint = selectedKind == "point" && (uint)selectedIndex < graph.Points.Count ? graph.Points[selectedIndex] : null;
        bool hasFocus = focusedBays.Length > 0 || focusedPoint != null || selectedKind == "door";
        bool routes = layers.HasFlag(RoutingLayers.Routes), bays = layers.HasFlag(RoutingLayers.Bays);
        var relatedHandles = new List<OverlayHandle>();
        var selectedHandles = new List<OverlayHandle>();
        var labelPoints = new List<(Vector3 Position, int Index)>();
        bool InFocus(LegacyGraphPoint point)
        {
            if (focusedBays.Length > 0) return focusedBays.Any(b => Applies(point, b));
            return focusedPoint != null && point.Kind == focusedPoint.Kind &&
                (point.Bay == focusedPoint.Bay || point.Bay < 0);
        }

        void Marker(string kind, int index, Vector3 p, float radius, HandleShape shape, Vector4 color, bool visible,
            bool selected, string? caption = null, bool related = false)
        {
            float outer = radius + (selected ? .23f : .11f);
            var extent = new Vector3(outer, 0, outer);
            Bounds = Bounds.Union(new Bounds3(p - extent, p + extent));
            if (!visible) return;
            var handles = selected ? selectedHandles : related ? relatedHandles : Guides.Handles;
            handles.Add(new(p, outer, selected ? Vector4.One : Edge, shape));
            handles.Add(new(p, radius, color, shape));
            var x = Vector3.UnitX * outer;
            var z = Vector3.UnitZ * outer;
            targets.Add(new(kind, index, p, shape == HandleShape.Square
                ? [p - x - z, p + x - z, p + x + z, p - x + z] : [p - x, p - z, p + x, p + z]));
            if (selected && focusedBays.Length <= 1 && caption != null) SelectionLabel = (p, caption);
        }

        bool doors = layers.HasFlag(RoutingLayers.Doors);
        for (int i = 0; i < graph.Doors.Count; ++i)
        {
            var door = graph.Doors[i];
            var center = Position(door.Center);
            var inner = Position(door.Inner);
            bool selected = selectedKind == "door" && i == selectedIndex;
            bool muted = hasFocus && !selected && !(graph.NotFlip && focusedBays.Any(b => b.Index == door.Index));
            var color = Tint(door.Use switch { "in" => In, "out" => Out, _ => Vector4.One }, muted);
            string use = door.Use switch { "in" => "Entry", "out" => "Exit", _ => "Entry and exit" };
            Marker("door", i, center, .56f, HandleShape.Diamond, color, doors, selected, $"Door {door.Index} · {use}");
            Marker("door", i, inner, .20f, HandleShape.Square, color, doors, selected);
            if (!doors) continue;
            Guides.Lines.Add(new(center, inner, selected ? color : Dim));
            var delta = inner - center;
            float length = delta.Length();
            if (length < .25f) continue;
            var heading = delta / length;
            var side = new Vector3(heading.Z, 0, -heading.X);
            var offset = door.Use == "both" ? side * .72f : Vector3.Zero;
            Vector3 end = center + Math.Min(length, 3.4f) * heading;
            if (door.Use is "in" or "both") DoorArrow(center - offset, end - offset, Tint(In, muted));
            if (door.Use is "out" or "both") DoorArrow(end + offset, center + offset, Tint(Out, muted));
        }

        foreach (var i in Enumerable.Range(0, graph.Bays.Count).OrderBy(i => selectedBays.Contains(i)))
        {
            var bay = graph.Bays[i];
            var stop = Position(bay.Stop);
            var turn = Position(bay.Turn);
            bool selected = selectedBays.Contains(i);
            bool related = focusedPoint != null && Applies(focusedPoint, bay);
            bool muted = hasFocus && !selected && !related;
            // A service vehicle under either rule stays facing its stop; other parked vehicles face their turn point.
            var facing = bay.Kind == "service" && (graph.NotFlip || graph.StationNotBlock) ? stop - turn : turn - stop;
            var footprint = RoutingBayMarkers.FootprintFor(stop, facing);
            var corners = new Vector3[4];
            footprint.GetCorners(corners, selected ? .24f : 0);
            Bounds = Bounds.Union(Bounds3.FromPoints(corners));
            Marker("bay", i, turn, selected || related ? .31f : .18f, HandleShape.Diamond, Tint(Bay, muted), bays,
                selected, related: related);
            if (!bays) continue;
            targets.Add(new("bay", i, stop, corners));
            RoutingBayMarkers.Add(Guides, footprint, selected, muted);
            Guides.Lines.Add(new(stop, turn, Tint(Bay, !selected && !related)));
            if (selected && focusedBays.Length == 1) SelectionLabel = (stop, BayName(bay));
        }

        for (int i = 0; i < graph.Points.Count; ++i)
        {
            var point = graph.Points[i];
            var style = PointStyle(point.Kind);
            bool selected = focusedPoint != null && selectedIndex == i;
            bool relevant = InFocus(point);
            string pool = Station(point.Kind) ? "service" : "parking";
            string scope = point.Bay < 0 ? $"All {pool} bays" : $"{pool} bay {point.Bay}";
            var p = Position(point.Position);
            Marker("point", i, p, relevant ? .49f : .34f, style.Shape, Tint(style.Colour, hasFocus && !relevant),
                routes, selected, $"Point {i + 1} of {graph.Points.Count} · {style.Name} · {scope}", relevant);
            if (routes && focusedBays.Length == 1 && relevant) labelPoints.Add((p, i));
        }
        // Label the first and last point and a sample between them on a densely authored route.
        int labelCount = Math.Min(8, labelPoints.Count);
        var labelled = Enumerable.Range(0, labelCount).Select(i =>
            labelPoints[labelCount == 1 ? 0 : (int)((long)i * (labelPoints.Count - 1) / (labelCount - 1))]);
        foreach (var group in labelled.GroupBy(l => l.Position))
            orderLabels.Add(new(group.Key, group.Select(l => l.Index).ToArray()));
        Guides.Handles.AddRange(relatedHandles);
        Guides.Handles.AddRange(selectedHandles);
        if (!routes) return;

        foreach (var group in graph.Points.GroupBy(p => p.Kind))
        {
            var color = PointStyle(group.Key).Colour;
            // File order, within one kind and bay scope. Global points also belong to each matching bay's list.
            var ids = group.Select(p => (long)p.Bay).Where(id => id >= 0).ToHashSet();
            if (ids.Count == 0 || graph.Bays.Any(b => (b.Kind == "service") == Station(group.Key) && !ids.Contains(b.Index)))
                ids.Add(-1);
            var links = new Dictionary<(Vector3 Start, Vector3 End), bool>();
            foreach (long id in ids)
            {
                bool SequenceMatches(LegacyGraphBay b) => (b.Kind == "service") == Station(group.Key) &&
                    (id < 0 ? !ids.Contains(b.Index) : id == b.Index);
                bool highlight = focusedBays.Any(SequenceMatches) ||
                    (focusedPoint != null && focusedPoint.Kind == group.Key && focusedPoint.Bay == id);
                Vector3? first = null, last = null;
                bool previousSelected = false;
                foreach (var point in group.Where(p => p.Bay < 0 || p.Bay == id))
                {
                    var p = Position(point.Position);
                    first ??= p;
                    if (last is { } previous && p != previous)
                    {
                        var key = (previous, p);
                        links[key] = highlight || previousSelected || ReferenceEquals(point, focusedPoint) ||
                            links.GetValueOrDefault(key);
                    }
                    last = p;
                    previousSelected = ReferenceEquals(point, focusedPoint);
                }
                // A short dotted association joins a selected bay to the assigned records.
                // Never infer a trajectory to a door or draw a road from these editor links.
                if (bays && focusedBays.Length == 1 && SequenceMatches(focusedBays[0]))
                {
                    var nearest = group.Key is "stationDetour" or "parkingDetour" ? first : last;
                    if (nearest is { } p) Dotted(Position(focusedBays[0].Turn), p, color);
                }
            }
            foreach (var (line, highlight) in links.OrderBy(kv => kv.Value))
            {
                var shade = Tint(color, hasFocus && !highlight);
                Guides.Lines.Add(new(line.Start, line.End, shade));
                if (!hasFocus || highlight) Chevron(line.Start, line.End, shade);
            }
        }
    }

    void DoorArrow(Vector3 start, Vector3 end, Vector4 color)
    {
        Guides.Lines.Add(new(start, end, color));
        var delta = end - start;
        var forward = Vector3.Normalize(delta);
        float length = Math.Min(1.05f, delta.Length() * .52f);
        var rear = end - forward * length;
        var side = new Vector3(forward.Z, 0, -forward.X) * (length * .5f);
        Guides.Gizmo.Add(new(rear - side, rear + side, end, color));
        Bounds = Bounds.Union(Bounds3.FromPoints([rear - side, rear + side, end]));
    }

    void Chevron(Vector3 a, Vector3 b, Vector4 color)
    {
        var delta = b - a;
        float length = delta.Length();
        if (length < 1) return;
        var tip = a + .6f * delta;
        var forward = delta / length;
        float size = Math.Min(.82f, length * .22f);
        var tail = tip - forward * size;
        var side = new Vector3(forward.Z, 0, -forward.X) * (.55f * size);
        Guides.Lines.Add(new(tail - side, tip, color));
        Guides.Lines.Add(new(tail + side, tip, color));
    }

    void Dotted(Vector3 a, Vector3 b, Vector4 color)
    {
        float length = Vector3.Distance(a, b);
        if (length < .25f) return;
        int count = Math.Clamp((int)(length / .7f), 1, 20);
        for (int i = 0; i < count; ++i)
            Guides.Lines.Add(new(Vector3.Lerp(a, b, (i + .15f) / count), Vector3.Lerp(a, b, (i + .55f) / count), color));
    }

    internal HashSet<int> BaysIn(Rect box, Matrix4x4 projection, Size size)
    {
        var result = new HashSet<int>();
        foreach (var target in targets)
            if (target.Kind == "bay" && !result.Contains(target.Index) &&
                RoutingBayMarkers.Intersects(target.Corners, box, projection, size))
                result.Add(target.Index);
        return result;
    }

    internal (string? Kind, int Index) Pick(Vector2 click, Func<Vector3, Vector2?> project,
        (string? Kind, int Index) current, bool toggle, bool add, IReadOnlySet<int> selectedBays)
    {
        var hits = new Dictionary<(string Kind, int Index), float>();
        foreach (var target in targets)
        {
            var key = (target.Kind, target.Index);
            if (RoutingBayMarkers.HitDistance(target.Center, target.Corners, click, project) is { } distance &&
                (!hits.TryGetValue(key, out float old) || distance < old)) hits[key] = distance;
        }
        if (hits.Count == 0) return (null, -1);
        float best = hits.Values.Min();
        // Clicking a coincident point again cycles between its separate, authored records.
        var tied = hits.Where(h => h.Value <= best + .1f).Select(h => h.Key).ToList();
        int picked = tied.FindIndex(h => h == current);
        if (toggle && picked >= 0) return tied[picked];
        if (add)
            foreach (var hit in tied)
                if (hit.Kind == "bay" && !selectedBays.Contains(hit.Index)) return hit;
        return tied[(picked + 1) % tied.Count];
    }
}
