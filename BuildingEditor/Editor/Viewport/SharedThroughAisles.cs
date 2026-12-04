using System.Numerics;
using WorldOverhaul.BuildingEditor.Graphs;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>A display centreline for a straight drive-through aisle covered by shared graph lanes.</summary>
internal sealed record SharedThroughAisle(uint FromDoor, uint ToDoor, List<Vector3> Path, float Width,
    IReadOnlySet<string> LaneIds);

internal static class SharedThroughAisles
{
    // XML lane points are rounded to the millimetre. Allow only that rounding at adjoining ends.
    const float StationTolerance = .002f;

    internal static IReadOnlyList<SharedThroughAisle> Build(BuildingGraphSnapshot graph, BuildingGraphLaneUsage usage)
    {
        var result = new List<SharedThroughAisle>();
        var doors = graph.Doors.ToDictionary(d => d.Index);
        var ports = graph.Nodes.Where(n => n.Door.HasValue).ToLookup(n => (n.Door!.Value, n.Role));
        var nodes = graph.Nodes.ToDictionary(n => n.Id);
        var shared = graph.Lanes.Where(l => usage.IsShared(l.Id)).ToList();
        var pairs = new HashSet<(uint, uint)>();
        foreach (var door in graph.Doors)
        {
            if (door.PassWith is not int partner || partner < 0 || !doors.TryGetValue((uint)partner, out var other) ||
                door.Index == other.Index || (other.PassWith.HasValue && other.PassWith != (long)door.Index)) continue;
            if (!pairs.Add((Math.Min(door.Index, other.Index), Math.Max(door.Index, other.Index)))) continue;
            var outward = MatchDirection(door, other);
            var returning = MatchDirection(other, door);
            if (outward != null && returning != null && SharePavement(outward, returning)) continue;
            if (outward != null) result.Add(outward);
            if (returning != null) result.Add(returning);
        }

        // A shared record claimed by multiple through corridors has ambiguous ownership.
        // Leave those corridors to the authored-geometry renderer.
        if (result.Count > 1)
        {
            var claimedTwice = result.SelectMany(a => a.LaneIds).GroupBy(id => id)
                .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
            result.RemoveAll(a => a.LaneIds.Overlaps(claimedTwice));
        }
        return result;

        SharedThroughAisle? MatchDirection(GraphDoor from, GraphDoor to)
        {
            if (from.Use == "out" || to.Use == "in" || from.Index > int.MaxValue || to.Index > int.MaxValue) return null;
            var starts = ports[((int)from.Index, "door-in")].ToArray();
            var ends = ports[((int)to.Index, "door-out")].ToArray();
            return starts.Length == 1 && ends.Length == 1
                ? Match(from.Index, to.Index, starts[0], ends[0], shared, nodes) : null;
        }
    }

    static bool SharePavement(SharedThroughAisle a, SharedThroughAisle b)
    {
        // Compare the closest points of the two straight runs. Scale elevation so
        // an overpass can cross in plan without sharing the same display surface.
        float separation = (a.Width + b.Width) * .5f - StationTolerance;
        if (separation <= 0) return false;
        var scale = new Vector3(1, separation / .05f, 1);
        var axisA = (a.Path[1] - a.Path[0]) * scale;
        var axisB = (b.Path[1] - b.Path[0]) * scale;
        var offset = (a.Path[0] - b.Path[0]) * scale;
        float aa = axisA.LengthSquared(), bb = axisB.LengthSquared();
        float ab = Vector3.Dot(axisA, axisB);
        float ar = Vector3.Dot(axisA, offset), br = Vector3.Dot(axisB, offset);
        var cross = Vector3.Cross(axisA, axisB);
        float det = cross.LengthSquared();
        float s = det > 0 ? Math.Clamp(Vector3.Dot(Vector3.Cross(axisB, offset), cross) / det, 0, 1) : 0;
        float t = Math.Clamp((ab * s + br) / bb, 0, 1);
        s = Math.Clamp((ab * t - ar) / aa, 0, 1);
        return (offset + s * axisA - t * axisB).LengthSquared() < separation * separation;
    }

    readonly record struct Span(GraphLane Lane, float Start, float End);

    static SharedThroughAisle? Match(uint fromDoor, uint toDoor, GraphNode start, GraphNode end,
        List<GraphLane> shared, Dictionary<string, GraphNode> nodes)
    {
        var a = Position(start.Position);
        var b = Position(end.Position);
        var delta = new Vector2(b.X - a.X, b.Z - a.Z);
        float length = delta.Length();
        if (length <= StationTolerance) return null;
        var axis = delta / length;
        var candidates = new List<Span>();
        foreach (var lane in shared)
        {
            var first = nodes[lane.From];
            var last = nodes[lane.To];
            if (first.Id != start.Id && first.Role is "door-in" or "door-out" or "place") continue;
            if (last.Id != end.Id && last.Role is "door-in" or "door-out" or "place") continue;
            // Closely overlapping routing records may fan out slightly before turning
            // towards a bay. Keep the entire centreline inside the inner fifth of its
            // authored width and progressing along the axis, including its shape points.
            float width = (float)(lane.Width ?? 3);
            float previous = -StationTolerance;
            bool OnAisle(GraphPoint p)
            {
                var horizontal = new Vector2((float)p.X - a.X, (float)p.Z - a.Z);
                float d = Vector2.Dot(horizontal, axis);
                float lateral = horizontal.X * axis.Y - horizontal.Y * axis.X;
                float expectedY = a.Y + (b.Y - a.Y) * d / length;
                if (d < -StationTolerance || d > length + StationTolerance || d + StationTolerance < previous ||
                    Math.Abs(lateral) > width * .20f || Math.Abs(p.Y - expectedY) > .05f) return false;
                previous = d;
                return true;
            }

            if (!OnAisle(first.Position)) continue;
            float begin = previous;
            if (!lane.Points.All(OnAisle) || !OnAisle(last.Position)) continue;
            var chord = Position(last.Position) - Position(first.Position);
            float run = new Vector2(chord.X, chord.Z).Length();
            // Short shape-point jogs vary in heading. Check the lane's overall bearing.
            if (run <= StationTolerance || previous - begin < .95f * run) continue;
            candidates.Add(new(lane, begin, previous));
        }

        var forward = candidates.ToLookup(c => c.Lane.From);
        var backward = candidates.ToLookup(c => c.Lane.To);
        if (!forward.Contains(start.Id) || !backward.Contains(end.Id)) return null;
        var connected = new HashSet<Span>();
        void Collect(string port, ILookup<string, Span> links, bool fromEntry)
        {
            var visited = new HashSet<string> { port };
            var pending = new Queue<string>();
            pending.Enqueue(port);
            while (pending.TryDequeue(out var node))
                foreach (var span in links[node])
                {
                    connected.Add(span);
                    var next = fromEntry ? span.Lane.To : span.Lane.From;
                    if (visited.Add(next)) pending.Enqueue(next);
                }
        }
        Collect(start.Id, forward, true);
        Collect(end.Id, backward, false);

        // Separate routing chains can cover the same physical aisle. Never invent
        // pavement between those chains or average away an authored width change.
        float laneWidth = (float)(connected.First().Lane.Width ?? 3);
        float covered = 0;
        foreach (var span in connected.OrderBy(c => c.Start))
        {
            if (span.Start > covered + StationTolerance || Math.Abs((span.Lane.Width ?? 3) - laneWidth) > .001) return null;
            covered = Math.Max(covered, span.End);
        }
        if (covered < length - StationTolerance) return null;
        return new(fromDoor, toDoor, [a, b], laneWidth, connected.Select(c => c.Lane.Id).ToHashSet());
    }

    static Vector3 Position(GraphPoint p) => new((float)p.X, (float)p.Y, (float)p.Z);
}
