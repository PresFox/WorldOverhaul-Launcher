using System.Numerics;
using Avalonia;
using Avalonia.Media;

namespace WorldOverhaul.BuildingEditor.Viewport;

public sealed partial class BuildingViewport
{
    sealed record WireOutline(BuildingScene Scene, float Cut, Matrix4x4 Projection, Size Size, StreamGeometry Geometry);
    WireOutline? _nativeWire;

    internal void ReleaseNativeEditorOverlays() => _nativeWire = null;

    /// <summary>Draw the tool layer against the camera matrix of the displayed C3D frame.</summary>
    internal void DrawNativeEditorOverlays(DrawingContext context, Matrix4x4 viewProjection)
    {
        var scene = VisibleScene;
        if ((scene == null && !ViewingRoutingGraph) || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        using var clip = context.PushClip(new Rect(Bounds.Size));
        var painter = new EditorGuidePainter(context, viewProjection, Bounds.Size);
        if (Wireframe && scene != null)
        {
            if (_nativeWire == null || _nativeWire.Scene != scene || _nativeWire.Cut != CutHeight ||
                _nativeWire.Projection != viewProjection || _nativeWire.Size != Bounds.Size)
                _nativeWire = new(scene, CutHeight, viewProjection, Bounds.Size, painter.WireEdges(scene, CutHeight));
            context.DrawGeometry(null, WirePen, _nativeWire.Geometry);
        }
        else _nativeWire = null;
        if (DisplayedOverlay is not { } overlay) return;
        if (ViewingRoutingGraph) painter.RoutingRoads(overlay.Quads);
        foreach (var quad in overlay.Quads)
        {
            if (!quad.Outline || quad.Corners.Length != 4) continue;
            var color = quad.Color with { W = Math.Min(1f, quad.Color.W + .45f) };
            for (int i = 0; i < 4; i++) painter.Line(quad.Corners[i], quad.Corners[(i + 1) % 4], color);
        }
        foreach (var line in overlay.Lines) painter.Line(line.A, line.B, line.Color);
        foreach (var handle in overlay.Handles) painter.Handle(handle);
        painter.Triangles(overlay.Gizmo);
        DrawLegacySelectionLabel(context, viewProjection);
    }

    static readonly Pen WirePen = new(new SolidColorBrush(Color.FromRgb(26, 31, 38)), 1.25);
}

internal sealed class EditorGuidePainter(DrawingContext drawing, Matrix4x4 projection, Size size)
{
    readonly Dictionary<Vector4, IBrush> brushes = [];
    readonly Dictionary<Vector4, Pen> pens = [];
    IBrush Brush(Vector4 rgba)
    {
        if (!brushes.TryGetValue(rgba, out var brush))
        {
            static byte Channel(float value) => (byte)Math.Clamp((int)MathF.Round(value * 255), 0, 255);
            brushes.Add(rgba, brush = new SolidColorBrush(Color.FromArgb(Channel(rgba.W), Channel(rgba.X), Channel(rgba.Y), Channel(rgba.Z))));
        }
        return brush;
    }

    Pen Pen(Vector4 color)
    {
        if (!pens.TryGetValue(color, out var pen)) pens.Add(color, pen = new Pen(Brush(color), 1.25));
        return pen;
    }

    static Vector4 Clip(Vector3 point, in Matrix4x4 matrix) => Vector4.Transform(new Vector4(point, 1), matrix);
    static Point Pixel(Vector4 clip, Size viewport) =>
        new((1d + clip.X / clip.W) * viewport.Width / 2, (1d - clip.Y / clip.W) * viewport.Height / 2);
    // D3D clip space keeps 0 <= z <= w. Interpolate in that space before perspective division.
    static float DepthDistance(Vector4 p, bool far) => far ? p.W - p.Z : p.Z;
    static Vector4 Intersection(Vector4 a, Vector4 b, float da, float db) =>
        Vector4.Lerp(a, b, da / (da - db));

    static bool ClipLineDepth(ref Vector4 a, ref Vector4 b, bool far)
    {
        float da = DepthDistance(a, far), db = DepthDistance(b, far);
        if (da < 0 && db < 0) return false;
        if (da < 0) a = Intersection(a, b, da, db);
        else if (db < 0) b = Intersection(b, a, db, da);
        return true;
    }

    static bool LineEnds(ref Vector4 a, ref Vector4 b) =>
        ClipLineDepth(ref a, ref b, far: false) && ClipLineDepth(ref a, ref b, far: true) &&
        a.W > 0 && b.W > 0 && !(a.X < -a.W && b.X < -b.W || a.X > a.W && b.X > b.W ||
            a.Y < -a.W && b.Y < -b.W || a.Y > a.W && b.Y > b.W);

    internal void Line(Vector3 from, Vector3 to, Vector4 color)
    {
        var a = Clip(from, projection);
        var b = Clip(to, projection);
        if (LineEnds(ref a, ref b)) drawing.DrawLine(Pen(color), Pixel(a, size), Pixel(b, size));
    }

    internal void Segment(StreamGeometryContext path, Vector3 from, Vector3 to)
    {
        var a = Clip(from, projection);
        var b = Clip(to, projection);
        if (!LineEnds(ref a, ref b)) return;
        path.BeginFigure(Pixel(a, size), false);
        path.LineTo(Pixel(b, size));
        path.EndFigure(false);
    }

    internal StreamGeometry WireEdges(BuildingScene scene, float cut)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            foreach (var data in scene.Meshes)
            {
                var positions = data.Mesh.Positions;
                var projected = new Vector4[positions.Length];
                for (int i = 0; i < projected.Length; i++) projected[i] = Clip(positions[i], projection);
                for (int i = 0; i + 1 < data.EdgeIndices.Length; i += 2)
                {
                    int first = data.EdgeIndices[i], second = data.EdgeIndices[i + 1];
                    var a = projected[first];
                    var b = projected[second];
                    float ay = positions[first].Y, by = positions[second].Y;
                    if (ay > cut && by > cut) continue;
                    if (ay > cut) a = Vector4.Lerp(a, b, (cut - ay) / (by - ay));
                    else if (by > cut) b = Vector4.Lerp(b, a, (cut - by) / (ay - by));
                    if (!LineEnds(ref a, ref b)) continue;
                    path.BeginFigure(Pixel(a, size), false);
                    path.LineTo(Pixel(b, size));
                    path.EndFigure(false);
                }
            }
        }
        return geometry;
    }

    static int ClipPolygonDepth(ReadOnlySpan<Vector4> polygon, Span<Vector4> output, bool far)
    {
        int count = 0;
        var previous = polygon[^1];
        float previousDistance = DepthDistance(previous, far);
        foreach (var next in polygon)
        {
            float nextDistance = DepthDistance(next, far);
            if ((previousDistance < 0 && nextDistance > 0) || (previousDistance > 0 && nextDistance < 0))
                output[count++] = Intersection(previous, next, previousDistance, nextDistance);
            if (nextDistance >= 0) output[count++] = next;
            previous = next;
            previousDistance = nextDistance;
        }
        return count;
    }

    /// <summary>Projects a convex guide into logical pixels, clipping against the native depth range.
    /// The output span must hold the source vertices plus two possible clipping intersections.</summary>
    internal static int ProjectPolygon(ReadOnlySpan<Vector3> world, in Matrix4x4 matrix, Size viewport, Span<Point> screen)
    {
        Span<Vector4> vertices = stackalloc Vector4[world.Length + 2];
        Span<Vector4> near = stackalloc Vector4[world.Length + 1];
        for (int i = 0; i < world.Length; i++) vertices[i] = Clip(world[i], matrix);
        int count = ClipPolygonDepth(vertices[..world.Length], near, far: false);
        if (count < 3) return 0;
        count = ClipPolygonDepth(near[..count], vertices, far: true);
        if (count < 3) return 0;
        for (int i = 0; i < count; i++)
        {
            if (!(vertices[i].W > 0)) return 0;
            screen[i] = Pixel(vertices[i], viewport);
        }
        return count;
    }

    internal bool Polygon(StreamGeometryContext path, ReadOnlySpan<Vector3> world)
    {
        Span<Point> screen = stackalloc Point[world.Length + 2];
        int count = ProjectPolygon(world, projection, size, screen);
        if (count == 0) return false;
        // Use a consistent winding for a batch of overlapping gizmo ribbons.
        double signedArea = 0;
        for (int i = 0; i < count; i++)
        {
            var a = screen[i];
            var b = screen[(i + 1) % count];
            signedArea += a.X * b.Y - a.Y * b.X;
        }
        path.BeginFigure(screen[0], true);
        for (int i = 1; i < count; i++) path.LineTo(screen[signedArea >= 0 ? i : count - i]);
        path.EndFigure(true);
        return true;
    }

    void Fill(ReadOnlySpan<Vector3> points, Vector4 color)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
            if (!Polygon(path, points)) return;
        drawing.DrawGeometry(Brush(color), null, geometry);
    }

    internal void Triangles(List<OverlayTriangle> triangles)
    {
        int i = 0;
        Span<Vector3> points = stackalloc Vector3[3];
        while (i < triangles.Count)
        {
            var geometry = new StreamGeometry();
            var color = triangles[i].Color;
            using (var path = geometry.Open())
            {
                path.SetFillRule(FillRule.NonZero);
                do
                {
                    var triangle = triangles[i++];
                    points[0] = triangle.A;
                    points[1] = triangle.B;
                    points[2] = triangle.C;
                    Polygon(path, points);
                } while (i < triangles.Count && triangles[i].Color == color);
            }
            drawing.DrawGeometry(Brush(color), null, geometry);
        }
    }

    internal void RoutingRoads(List<OverlayQuad> roads)
    {
        // Keep the road readable beneath opaque roofs. Join same-colour footprints before
        // painting so coincident lanes and adjacent ribbon segments do not build up opacity.
        int i = 0;
        while (i < roads.Count)
        {
            var color = roads[i].Color;
            bool projectedOnly = roads[i].ProjectedOnly;
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.SetFillRule(FillRule.NonZero);
                do { Polygon(path, roads[i++].Corners); }
                while (i < roads.Count && roads[i].Color == color && roads[i].ProjectedOnly == projectedOnly);
            }
            drawing.DrawGeometry(Brush(projectedOnly ? color : color with { W = color.W * .40f }), null, geometry);
        }
    }

    internal void Handle(OverlayHandle handle)
    {
        var p = handle.Point;
        float s = handle.Size * (handle.Shape == HandleShape.TurnPoint ? 1.3f : 1);
        var x = new Vector3(s, 0, 0);
        var z = new Vector3(0, 0, s);
        if (handle.Shape == HandleShape.Square) Fill([p - x - z, p + x - z, p + x + z, p - x + z], handle.Color);
        else Fill([p - x, p - z, p + x, p + z], handle.Color);
        if (handle.Shape != HandleShape.TurnPoint) return;
        float radius = s * 1.9f;
        var previous = p + Vector3.UnitX * radius;
        for (int i = 1; i <= 16; i++)
        {
            float angle = i * MathF.Tau / 16;
            var next = p + new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * radius;
            Line(previous, next, handle.Color);
            previous = next;
        }
    }
}
