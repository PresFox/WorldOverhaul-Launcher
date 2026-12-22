using System.Numerics;
using Avalonia;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Viewport;

internal sealed partial class WorldLightBeamOverlay
{
    // worldLight builds beams from sides and lines. The viewport painter can
    // project those primitives directly, including a partially blocked rim.
    readonly record struct RimSegment(Vector3 A, Vector3 B);
    sealed class Outline(WorldLightShape shape, Matrix4x4 transform, bool noShadows)
    {
        internal readonly WorldLightShape Shape = shape;
        internal readonly bool NoShadows = noShadows;
        internal readonly Matrix4x4 Transform = transform;
        internal readonly List<RimSegment> Rim = [];
        internal readonly HashSet<Vector3> Spokes = [];
        internal Matrix4x4 Projection;
        internal Size Viewport;
        internal StreamGeometry? Sides, Edges;
    }

    WorldLightObstacles? obstacles;
    float cut;
    readonly Dictionary<(int Lamp, int Emitter), Outline> outlines = [];

    internal void SetObstacles(WorldLightObstacles? next, float height)
    {
        if (obstacles == next && cut == height) return;
        obstacles = next;
        cut = height;
        outlines.Clear();
    }

    void DrawDirectional(DrawingContext context, WorldLightBeam beam, Matrix4x4 projection, Size size, Color tint)
    {
        var transform = Matrix4x4.CreateScale(beam.Scale) * Axes(beam, beam.Light);
        if (!outlines.TryGetValue(beam.Key, out var outline) || outline.Transform != transform ||
            outline.Shape != beam.Shape || outline.NoShadows != beam.Lamp.NoShadows)
        {
            outline = new Outline(beam.Shape, transform, beam.Lamp.NoShadows);
            TraceRim(outline, outline.NoShadows ? null : obstacles, cut);
            outlines[beam.Key] = outline;
        }
        if (outline.Sides == null || outline.Projection != projection || outline.Viewport != size)
        {
            var painter = new EditorGuidePainter(context, projection, size);
            var fill = new StreamGeometry();
            var edges = new StreamGeometry();
            using (var faces = fill.Open())
            using (var lines = edges.Open())
            {
                faces.SetFillRule(FillRule.NonZero);
                Span<Vector3> triangle = stackalloc Vector3[3];
                triangle[0] = beam.Light;
                foreach (var piece in outline.Rim)
                {
                    triangle[1] = piece.A;
                    triangle[2] = piece.B;
                    painter.Polygon(faces, triangle);
                    painter.Segment(lines, piece.A, piece.B);
                }
                foreach (var end in outline.Spokes) painter.Segment(lines, beam.Light, end);
            }
            outline.Sides = fill;
            outline.Edges = edges;
            outline.Projection = projection;
            outline.Viewport = size;
        }
        var face = new SolidColorBrush(Color.FromArgb(31, tint.R, tint.G, tint.B));
        var edge = new SolidColorBrush(Color.FromArgb(191, tint.R, tint.G, tint.B));
        context.DrawGeometry(face, null, outline.Sides);
        context.DrawGeometry(null, new Pen(edge, 2.5, lineCap: PenLineCap.Round), outline.Edges!);
    }

    static void TraceRim(Outline outline, WorldLightObstacles? scene, float cutHeight)
    {
        var origin = outline.Transform.Translation;
        float Trace(Vector3 delta) => scene?.VisibleFraction(origin, delta, cutHeight) ?? 1f;

        // Refine sharp depth changes at rooflines and corners. At a discontinuity
        // finish the two rims separately instead of drawing a line through the wall.
        void Join(Vector3 a, float ta, Vector3 b, float tb, int depth)
        {
            float jump = Math.Abs(ta - tb) * Math.Max(a.Length(), b.Length());
            if (jump > .2f && depth < 8)
            {
                var middle = (a + b) * .5f;
                float tm = Trace(middle);
                Join(a, ta, middle, tm, depth + 1);
                Join(middle, tm, b, tb, depth + 1);
                return;
            }
            if (jump > .2f) ta = tb = Math.Min(ta, tb);
            outline.Rim.Add(new(origin + a * ta, origin + b * tb));
        }

        // The transform already includes the reach and half-angle tangents.
        // Four spokes run to the cardinal points of a spot or the corners of a flood.
        bool spot = outline.Shape == WorldLightShape.Spot;
        int sides = spot ? 48 : 4;
        Vector3 Rim(int i)
        {
            float angle = MathF.Tau * i / sides;
            Vector3 local = spot ? new(MathF.Sin(angle), MathF.Cos(angle), 1)
                : new(i is 0 or 3 ? -1 : 1, i < 2 ? 1 : -1, 1);
            return Vector3.TransformNormal(local, outline.Transform);
        }

        int count = scene == null ? 1 : spot ? 6 : 72;
        var previous = Rim(0);
        float t = Trace(previous);
        for (int i = 0; i < sides; ++i)
        {
            var start = previous;
            var end = Rim((i + 1) % sides);
            if (i % (sides / 4) == 0) outline.Spokes.Add(origin + start * t);
            for (int j = 1; j <= count; ++j)
            {
                var delta = j == count ? end : Vector3.Lerp(start, end, (float)j / count);
                float next = Trace(delta);
                Join(previous, t, delta, next, 0);
                previous = delta;
                t = next;
            }
        }
    }
}
