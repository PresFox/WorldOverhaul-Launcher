using System.Numerics;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Objects;

public static partial class ConnectionModel
{
    // ---- edge placement -------------------------------------------------------------------

    public static Boundary? NearestBoundary(Bounds3? bounds, Vector3 point, float height)
    {
        if (bounds == null || bounds.Value.IsEmpty) return null;
        var b = bounds.Value;
        float minX = b.Min.X, maxX = b.Max.X, minZ = b.Min.Z, maxZ = b.Max.Z;
        var candidates = new[]
        {
            new Boundary(MathF.Abs(point.X - minX), new Vector3(minX, height, Clamp(point.Z, minZ, maxZ)), new Vector3(-1f, 0f, 0f)),
            new Boundary(MathF.Abs(point.X - maxX), new Vector3(maxX, height, Clamp(point.Z, minZ, maxZ)), new Vector3(1f, 0f, 0f)),
            new Boundary(MathF.Abs(point.Z - minZ), new Vector3(Clamp(point.X, minX, maxX), height, minZ), new Vector3(0f, 0f, -1f)),
            new Boundary(MathF.Abs(point.Z - maxZ), new Vector3(Clamp(point.X, minX, maxX), height, maxZ), new Vector3(0f, 0f, 1f)),
        };
        return candidates.OrderBy(c => c.Distance).First();
    }

    public static float MedianLength(IReadOnlyList<Connection> all, string type)
    {
        var lengths = all.Where(c => c.Type == type)
            .Select(c => Vector2.Distance(new Vector2(c.Front.X, c.Front.Z), new Vector2(c.Back.X, c.Back.Z)))
            .OrderBy(l => l).ToList();
        return lengths.Count > 0 ? lengths[lengths.Count / 2] : DefaultLength;
    }

    public static (Vector3 Front, Vector3 Back) ForEdge(Boundary boundary, float length) =>
        (boundary.Anchor, boundary.Anchor - boundary.Out * length);

    public static IReadOnlyList<string> Block(string type, Vector3 front, Vector3 back) =>
        new[] { $"$CONNECTION_{type}", FormatCoordinate(front), FormatCoordinate(back) };

    static Connection Candidate(string type, Vector3 front, Vector3 back) =>
        new($"__candidate_{type}", $"$CONNECTION_{type}", type, front, back, -1, -1, -1, null, true, null, true, null);

    public static BuildingDocument Place(BuildingDocument document, string type, Vector3 point, Bounds3 bounds, IReadOnlyList<Connection> all)
    {
        if (type.StartsWith("RAIL")) return PlaceRailPair(document, type, point, bounds, all);
        var edge = NearestBoundary(bounds, point, point.Y);
        if (edge == null) return document;
        float length = MedianLength(all, type);
        var (front, back) = ForEdge(edge.Value, length);
        if (!SpacingValid(Candidate(type, front, back), all)) return document;
        return InsertBlock(document, Block(type, front, back));
    }

    public static BuildingDocument PlaceRailPair(BuildingDocument document, string type, Vector3 point, Bounds3 bounds, IReadOnlyList<Connection> all)
    {
        float minX = bounds.Min.X, maxX = bounds.Max.X, minZ = bounds.Min.Z, maxZ = bounds.Max.Z, height = point.Y;
        var candidates = new (float Distance, Vector3 Anchor, Vector3 Opposite, Vector3 Out, Vector3 OppositeOut)[]
        {
            (MathF.Abs(point.X - minX), new Vector3(minX, height, Clamp(point.Z, minZ, maxZ)), new Vector3(maxX, height, Clamp(point.Z, minZ, maxZ)), new Vector3(-1f, 0f, 0f), new Vector3(1f, 0f, 0f)),
            (MathF.Abs(point.X - maxX), new Vector3(maxX, height, Clamp(point.Z, minZ, maxZ)), new Vector3(minX, height, Clamp(point.Z, minZ, maxZ)), new Vector3(1f, 0f, 0f), new Vector3(-1f, 0f, 0f)),
            (MathF.Abs(point.Z - minZ), new Vector3(Clamp(point.X, minX, maxX), height, minZ), new Vector3(Clamp(point.X, minX, maxX), height, maxZ), new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, 1f)),
            (MathF.Abs(point.Z - maxZ), new Vector3(Clamp(point.X, minX, maxX), height, maxZ), new Vector3(Clamp(point.X, minX, maxX), height, minZ), new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, -1f)),
        };
        var edge = candidates.OrderBy(c => c.Distance).First();
        float length = MedianLength(all, type);
        var first = ForEdge(new Boundary(edge.Distance, edge.Anchor, edge.Out), length);
        var second = ForEdge(new Boundary(edge.Distance, edge.Opposite, edge.OppositeOut), length);
        if (!RailPairValid(Candidate(type, first.Front, first.Back), Candidate(type, second.Front, second.Back), all)) return document;
        var block = new List<string>
        {
            $"$CONNECTION_{type}", FormatCoordinate(first.Front), FormatCoordinate(first.Back), "",
            $"$CONNECTION_{type}", FormatCoordinate(second.Front), FormatCoordinate(second.Back),
        };
        return SortRailAllowpassBlocks(InsertBlock(document, block));
    }

    public static (Vector3 Front, Vector3 Back, Vector3? PartnerFront, Vector3? PartnerBack)? MoveTo(Connection connection, Connection? partner, Vector3 target, Bounds3 bounds)
    {
        if (bounds.IsEmpty) return null;
        float height = connection.Front.Y;
        float minX = bounds.Min.X, maxX = bounds.Max.X, minZ = bounds.Min.Z, maxZ = bounds.Max.Z;
        if (partner != null)
        {
            var vector = new Vector2(connection.Front.X - connection.Back.X, connection.Front.Z - connection.Back.Z);
            bool alongX = MathF.Abs(vector.X) >= MathF.Abs(vector.Y);
            float length = vector.Length();
            var pv = new Vector2(partner.Front.X - partner.Back.X, partner.Front.Z - partner.Back.Z);
            float partnerLength = pv.Length();
            bool selectedAtMinimum = alongX
                ? MathF.Abs(connection.Front.X - minX) < MathF.Abs(connection.Front.X - maxX)
                : MathF.Abs(connection.Front.Z - minZ) < MathF.Abs(connection.Front.Z - maxZ);
            float offset = alongX ? Clamp(target.Z, minZ, maxZ) : Clamp(target.X, minX, maxX);
            var firstAnchor = alongX
                ? new Vector3(selectedAtMinimum ? minX : maxX, height, offset)
                : new Vector3(offset, height, selectedAtMinimum ? minZ : maxZ);
            var secondAnchor = alongX
                ? new Vector3(selectedAtMinimum ? maxX : minX, height, offset)
                : new Vector3(offset, height, selectedAtMinimum ? maxZ : minZ);
            var firstOut = alongX
                ? new Vector3(selectedAtMinimum ? -1f : 1f, 0f, 0f)
                : new Vector3(0f, 0f, selectedAtMinimum ? -1f : 1f);
            var secondOut = new Vector3(-firstOut.X, -firstOut.Y, -firstOut.Z);
            var first = ForEdge(new Boundary(0f, firstAnchor, firstOut), length);
            var second = ForEdge(new Boundary(0f, secondAnchor, secondOut), partnerLength);
            return (first.Front, first.Back, second.Front, second.Back);
        }
        float singleLength = Vector2.Distance(new Vector2(connection.Front.X, connection.Front.Z), new Vector2(connection.Back.X, connection.Back.Z));
        var edge = NearestBoundary(bounds, target, height);
        if (edge == null) return null;
        var e = edge.Value;
        var anchor = MathF.Abs(e.Out.X) > 0.5f
            ? new Vector3(e.Anchor.X, e.Anchor.Y, Clamp(target.Z, minZ, maxZ))
            : new Vector3(Clamp(target.X, minX, maxX), e.Anchor.Y, e.Anchor.Z);
        return (anchor, anchor - e.Out * singleLength, null, null);
    }

    public static BuildingDocument WriteCoordinates(BuildingDocument document, Connection connection, Vector3 front, Vector3 back)
    {
        var edits = new List<(int Line, string Text)>();
        if (Coordinate(document.Text.Lines[connection.FrontLine].Text) is { } curF && curF != front)
            edits.Add((connection.FrontLine, FormatCoordinate(front)));
        if (Coordinate(document.Text.Lines[connection.BackLine].Text) is { } curB && curB != back)
            edits.Add((connection.BackLine, FormatCoordinate(back)));
        return edits.Count == 0 ? document : document.RewriteLines(edits);
    }

    public static BuildingDocument Remove(BuildingDocument document, Connection connection, IReadOnlyList<Connection> all)
    {
        var affected = new List<Connection> { connection };
        if (PartnerOf(connection, all) is { } partner) affected.Add(partner);
        var remove = new HashSet<int>();
        foreach (var c in affected) { remove.Add(c.DirectiveLine); remove.Add(c.FrontLine); remove.Add(c.BackLine); }
        return document.RemoveLines(remove);
    }

    public static float DecalSize(Connection connection) =>
        connection.Type.StartsWith("ROAD") ? RoadWidth
        : Vector2.Distance(new Vector2(connection.Front.X, connection.Front.Z), new Vector2(connection.Back.X, connection.Back.Z));

    // ---- spacing, crossing, validity ------------------------------------------------------

    static float PointSegmentDistance2D(Vector2 point, Vector2 a, Vector2 b)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y, lengthSquared = dx * dx + dy * dy;
        if (lengthSquared == 0f) return Vector2.Distance(point, a);
        float t = MathF.Max(0f, MathF.Min(1f, ((point.X - a.X) * dx + (point.Y - a.Y) * dy) / lengthSquared));
        return Vector2.Distance(point, new Vector2(a.X + t * dx, a.Y + t * dy));
    }

    static float SegmentDistance2D(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        if (SegmentsCross2D(a, b, c, d)) return 0f;
        return MathF.Min(MathF.Min(PointSegmentDistance2D(a, c, d), PointSegmentDistance2D(b, c, d)),
            MathF.Min(PointSegmentDistance2D(c, a, b), PointSegmentDistance2D(d, a, b)));
    }

    static bool SegmentsCross2D(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        float Orientation(Vector2 p, Vector2 q, Vector2 r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        float o1 = Orientation(a, b, c), o2 = Orientation(a, b, d), o3 = Orientation(c, d, a), o4 = Orientation(c, d, b);
        return o1 * o2 < -0.000001f && o3 * o4 < -0.000001f;
    }

    public static bool SegmentsCross2D(Vector3 a, Vector3 b, Vector3 c, Vector3 d) =>
        SegmentsCross2D(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z), new Vector2(c.X, c.Z), new Vector2(d.X, d.Z));

    public static bool SpacingValid(Connection candidate, IReadOnlyList<Connection> all, IReadOnlySet<string>? excludedIds = null)
    {
        var excluded = excludedIds ?? new HashSet<string>();
        var a = new Vector2(candidate.Front.X, candidate.Front.Z);
        var b = new Vector2(candidate.Back.X, candidate.Back.Z);
        foreach (var existing in all)
        {
            if (excluded.Contains(existing.Id)) continue;
            if (MathF.Abs(candidate.Front.Y - existing.Front.Y) >= 5f) continue;
            float minimum = IsPedestrian(candidate.Type) && IsPedestrian(existing.Type) ? PedestrianSpacing : MinSpacing;
            if (SegmentDistance2D(a, b, new Vector2(existing.Front.X, existing.Front.Z), new Vector2(existing.Back.X, existing.Back.Z)) < minimum)
                return false;
        }
        return true;
    }

    public static bool RailPairCrosses(Vector3 frontA, Vector3 frontB, float height, IReadOnlyList<Connection> all, IReadOnlySet<string>? excludedIds = null)
    {
        var excluded = excludedIds ?? new HashSet<string>();
        var seen = new HashSet<string>();
        foreach (var rail in all.Where(c => IsRail(c.Type)))
        {
            if (excluded.Contains(rail.Id) || rail.PairId == null || seen.Contains(rail.PairId)) continue;
            var partner = PartnerOf(rail, all);
            if (partner == null) continue;
            seen.Add(rail.PairId);
            if (MathF.Abs(rail.Front.Y - height) < 5f && SegmentsCross2D(frontA, frontB, rail.Front, partner.Front))
                return true;
        }
        return false;
    }

    public static bool RailPairValid(Connection first, Connection second, IReadOnlyList<Connection> all, IReadOnlySet<string>? excludedIds = null) =>
        SpacingValid(first, all, excludedIds) && SpacingValid(second, all, excludedIds)
        && !RailPairCrosses(first.Front, second.Front, first.Front.Y, all, excludedIds);

    public static bool SafeToSave(IReadOnlyList<Connection> connections) => connections.All(c => c.Valid);

    public static IReadOnlyList<Problem> Problems(IReadOnlyList<Connection> connections)
    {
        var result = new List<Problem>();
        foreach (var c in connections)
        {
            if (c.Problem == null) continue;
            string message = c.Problem == "crossing" ? "Rail connection crosses another rail pair." : "Connection is too close to another connection.";
            result.Add(new Problem(ProblemLevel.Error, c.Problem, c.DirectiveLine, message, c.Directive));
        }
        return result;
    }

    static IReadOnlyList<Connection> UpdateValidity(IReadOnlyList<Connection> connections)
    {
        var flags = connections.ToDictionary(c => c.Id, _ => (Spacing: false, Crossing: false));
        for (int i = 0; i < connections.Count; i++)
            for (int j = i + 1; j < connections.Count; j++)
            {
                var a = connections[i]; var b = connections[j];
                if (a.PairId != null && a.PairId == b.PairId) continue;
                if (MathF.Abs(a.Front.Y - b.Front.Y) >= 5f) continue;
                float minimum = IsPedestrian(a.Type) && IsPedestrian(b.Type) ? PedestrianSpacing : MinSpacing;
                float distance = SegmentDistance2D(new Vector2(a.Front.X, a.Front.Z), new Vector2(a.Back.X, a.Back.Z),
                    new Vector2(b.Front.X, b.Front.Z), new Vector2(b.Back.X, b.Back.Z));
                if (distance < minimum) { flags[a.Id] = (true, flags[a.Id].Crossing); flags[b.Id] = (true, flags[b.Id].Crossing); }
            }
        var pairs = new List<(Connection A, Connection B)>();
        var seen = new HashSet<string>();
        foreach (var rail in connections.Where(c => IsRail(c.Type)))
        {
            if (rail.PairId == null || seen.Contains(rail.PairId)) continue;
            var partner = PartnerOf(rail, connections);
            if (partner == null) continue;
            seen.Add(rail.PairId);
            pairs.Add((rail, partner));
        }
        for (int i = 0; i < pairs.Count; i++)
            for (int j = i + 1; j < pairs.Count; j++)
            {
                var (a, b) = pairs[i]; var (c, d) = pairs[j];
                if (MathF.Abs(a.Front.Y - c.Front.Y) >= 5f) continue;
                if (SegmentsCross2D(a.Front, b.Front, c.Front, d.Front))
                    foreach (var id in new[] { a.Id, b.Id, c.Id, d.Id }) flags[id] = (flags[id].Spacing, true);
            }
        return connections.Select(c =>
        {
            var (spacing, crossing) = flags[c.Id];
            string? problem = spacing ? "spacing" : crossing ? "crossing" : null;
            return c with { Valid = problem == null, Problem = problem };
        }).ToList();
    }

    // ---- underground ----------------------------------------------------------------------

    public static bool BelongsToUnderground(Connection connection, Bounds3 undergroundBounds)
    {
        const float tolerance = 0.1f;
        bool PointOnBounds(Vector3 p)
        {
            bool elevationInside = p.Y >= undergroundBounds.Min.Y - tolerance && p.Y <= undergroundBounds.Max.Y + tolerance;
            bool onX = (MathF.Abs(p.X - undergroundBounds.Min.X) <= tolerance || MathF.Abs(p.X - undergroundBounds.Max.X) <= tolerance)
                && p.Z >= undergroundBounds.Min.Z - tolerance && p.Z <= undergroundBounds.Max.Z + tolerance;
            bool onZ = (MathF.Abs(p.Z - undergroundBounds.Min.Z) <= tolerance || MathF.Abs(p.Z - undergroundBounds.Max.Z) <= tolerance)
                && p.X >= undergroundBounds.Min.X - tolerance && p.X <= undergroundBounds.Max.X + tolerance;
            return elevationInside && (onX || onZ);
        }
        return PointOnBounds(connection.Front) || PointOnBounds(connection.Back);
    }

    public static bool VisibleForMode(Connection connection, bool undergroundView, bool connectUnderground, Bounds3? undergroundBounds)
    {
        if (!connection.Visible) return false;
        if (connection.Id.StartsWith("placement-preview")) return !undergroundView || connectUnderground;
        if (undergroundView) return undergroundBounds != null && BelongsToUnderground(connection, undergroundBounds.Value);
        return !connectUnderground || (undergroundBounds != null && BelongsToUnderground(connection, undergroundBounds.Value));
    }

    public static float ClampElevation(float value, bool connectUnderground, Bounds3? bounds) =>
        connectUnderground && bounds != null ? MathF.Max(bounds.Value.Min.Y, MathF.Min(bounds.Value.Max.Y, value)) : value;
}
