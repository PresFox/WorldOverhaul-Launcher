using System.Numerics;
using Avalonia;
using WorldOverhaul.BuildingEditor.Graphs;

namespace WorldOverhaul.BuildingEditor.Viewport;

internal static class RoutingBayMarkers
{
    // Diagram dimensions in metres. The XML supplies a stop and facing, not a vehicle size.
    internal const float Width = 1.8f;
    internal const float Length = 3.6f;
    static readonly Vector4 BodyColor = RoutingColors.Guide(RoutingColors.Vehicle);
    static readonly Vector4 MutedBody = new(.66f, .59f, .44f, 1);
    static readonly Vector4 Trim = new(.13f, .13f, .12f, 1);
    static readonly Vector4 Glass = new(.22f, .23f, .23f, 1);

    internal static Vector3 Center(GraphPlace place) =>
        new((float)place.Stop.X, (float)place.Stop.Y + .06f, (float)place.Stop.Z);

    internal readonly record struct Footprint(Vector3 Center, Vector3 Right, Vector3 Forward, bool HasHeading)
    {
        internal Vector3 At(float x, float z) => Center + x * Right + z * Forward;

        internal void GetCorners(Span<Vector3> corners, float margin = 0)
        {
            float w = Width / 2 + margin, l = Length / 2 + margin;
            corners[0] = At(-w, -l);
            corners[1] = At(w, -l);
            corners[2] = At(w, l);
            corners[3] = At(-w, l);
        }
    }

    static Footprint FootprintFor(GraphPlace place) =>
        FootprintFor(Center(place), new Vector3((float)place.FacingX, 0, (float)place.FacingZ));

    internal static Footprint FootprintFor(Vector3 center, Vector3 facing)
    {
        facing.Y = 0;
        bool hasHeading = facing.LengthSquared() > .000001f;
        var forward = hasHeading ? Vector3.Normalize(facing) : Vector3.UnitZ;
        var right = new Vector3(forward.Z, 0, -forward.X);
        return new(center, right, forward, hasHeading);
    }

    internal static float? HitDistance(GraphPlace place, Vector2 click, Func<Vector3, Vector2?> project)
    {
        var footprint = FootprintFor(place);
        Span<Vector3> world = stackalloc Vector3[4];
        footprint.GetCorners(world);
        return HitDistance(footprint.Center, world, click, project);
    }

    internal static float? HitDistance(Vector3 position, ReadOnlySpan<Vector3> world, Vector2 click,
        Func<Vector3, Vector2?> project)
    {
        const float tolerance = 5f; // logical pixels, so distant and edge-on bays stay pickable
        if (project(position) is not { } center) return null;
        float distance = Vector2.Distance(center, click);
        if (distance <= tolerance) return distance;
        Span<Vector2> corners = stackalloc Vector2[4];
        for (int i = 0; i < world.Length; ++i)
        {
            if (project(world[i]) is not { } screen) return null;
            corners[i] = screen;
        }
        bool inside = false;
        for (int i = 0; i < corners.Length; ++i)
        {
            var a = corners[i];
            var b = corners[(i + 1) % corners.Length];
            var edge = b - a;
            float lengthSquared = edge.LengthSquared();
            float t = lengthSquared == 0 ? 0 : Math.Clamp(Vector2.Dot(click - a, edge) / lengthSquared, 0, 1);
            if (Vector2.DistanceSquared(a + t * edge, click) <= tolerance * tolerance) return distance;
            if ((a.Y > click.Y) != (b.Y > click.Y) && click.X < a.X + (click.Y - a.Y) * edge.X / edge.Y)
                inside = !inside;
        }
        return inside ? distance : null;
    }

    internal static bool Intersects(GraphPlace place, Rect box, Matrix4x4 projection, Size size)
    {
        Span<Vector3> world = stackalloc Vector3[4];
        FootprintFor(place).GetCorners(world);
        return Intersects(world, box, projection, size);
    }

    internal static bool Intersects(ReadOnlySpan<Vector3> world, Rect box, Matrix4x4 projection, Size size)
    {
        Span<Point> polygon = stackalloc Point[6];
        int count = EditorGuidePainter.ProjectPolygon(world, projection, size, polygon);
        if (count == 0) return false;

        // A separating axis can only be an edge normal of the box or of the
        // projected convex footprint. This includes edge contact and containment
        // in either direction, even when the footprint collapses to a line or point.
        var visiblePolygon = polygon[..count];
        if (Separated(visiblePolygon, box, 1, 0) || Separated(visiblePolygon, box, 0, 1)) return false;
        for (int i = 0; i < count; ++i)
        {
            var edge = polygon[(i + 1) % count] - polygon[i];
            if (Separated(visiblePolygon, box, -edge.Y, edge.X)) return false;
        }
        return true;
    }

    static bool Separated(ReadOnlySpan<Point> polygon, Rect box, double nx, double ny)
    {
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        foreach (var point in polygon)
        {
            double along = point.X * nx + point.Y * ny;
            low = Math.Min(low, along);
            high = Math.Max(high, along);
        }
        double center = box.Center.X * nx + box.Center.Y * ny;
        double radius = (box.Width * Math.Abs(nx) + box.Height * Math.Abs(ny)) * .5;
        return high < center - radius || low > center + radius;
    }

    internal static Bounds3 Add(OverlayBatch guides, GraphPlace place, bool selected, bool muted) =>
        Add(guides, FootprintFor(place), selected, muted);

    internal static Bounds3 Add(OverlayBatch guides, Footprint footprint, bool selected, bool muted)
    {
        Vector3 At(float x, float z) => footprint.At(x, z);

        void Fill(ReadOnlySpan<Vector3> corners, Vector4 color)
        {
            for (int i = 1; i + 1 < corners.Length; ++i)
                guides.Gizmo.Add(new(corners[0], corners[i], corners[i + 1], color));
        }

        void Body(float margin, Vector4 color)
        {
            float w = Width / 2 + margin, l = Length / 2 + margin;
            Fill([At(-w + .28f, l), At(w - .28f, l), At(w, l - .35f), At(w, -l + .20f),
                  At(w - .20f, -l), At(-w + .20f, -l), At(-w, -l + .20f), At(-w, l - .35f)], color);
        }

        const float selectionMargin = .24f;
        if (selected) Body(selectionMargin, Vector4.One);
        Body(0, Trim);
        Body(-.12f, muted && !selected ? MutedBody : BodyColor);
        if (footprint.HasHeading)
        {
            // A broad windscreen towards the nose and a narrow rear window show the parked heading.
            Fill([At(-.52f, 1.08f), At(.52f, 1.08f), At(.65f, .48f), At(-.65f, .48f)], Glass);
            Fill([At(-.64f, -.72f), At(.64f, -.72f), At(.54f, -1.03f), At(-.54f, -1.03f)], Glass);
        }
        Span<Vector3> corners = stackalloc Vector3[4];
        footprint.GetCorners(corners, selected ? selectionMargin : 0);
        return Bounds3.FromPoints(corners);
    }
}
