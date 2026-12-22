using System.Numerics;
using Avalonia;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.BuildingEditor.Viewport;

internal sealed partial class WorldLightBeamOverlay
{
    // Keep the installed cone or pyramid until a building actually intercepts a side.
    // Only the open ends of the NMF side triangles need subdivision. All rays
    // begin at the same lens and each stops independently at the first face.
    readonly record struct RimSegment(Vector3 A, Vector3 B);
    sealed class Outline(string shape, Matrix4x4 transform)
    {
        internal readonly string Shape = shape;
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

    bool DrawClipped(DrawingContext context, WorldLightBeam beam, string shape, Matrix4x4 transform,
        Matrix4x4 projection, Size size, Color tint)
    {
        if (beam.Lamp.NoShadows || obstacles == null || Load(shape) is not { } model) return false;
        if (!outlines.TryGetValue(beam.Key, out var outline) || outline.Transform != transform || outline.Shape != shape)
        {
            outline = new Outline(shape, transform);
            TraceRim(outline, model, obstacles, cut, beam.Shape == WorldLightShape.Spot);
            outlines[beam.Key] = outline;
        }
        if (outline.Rim.Count == 0) return false;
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
        return true;
    }

    static void TraceRim(Outline outline, SceneModel model, WorldLightObstacles scene, float cutHeight, bool spot)
    {
        var origin = outline.Transform.Translation;
        bool clipped = false;
        float Trace(Vector3 delta)
        {
            float t = scene.VisibleFraction(origin, delta, cutHeight);
            if (t < 1) clipped = true;
            return t;
        }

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

        // The native spot mesh has 48 sides, the rectangular flood has four.
        // Match the four longitudinal edges of each shape.
        bool Spoke(Vector3 v) => !spot || Math.Abs(v.X) < .0001f || Math.Abs(v.Y) < .0001f;
        foreach (var mesh in model.Meshes)
        for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
        {
            var a = mesh.Positions[mesh.Indices[i]];
            var b = mesh.Positions[mesh.Indices[i + 1]];
            var c = mesh.Positions[mesh.Indices[i + 2]];
            if (a == Vector3.Zero) a = c;
            else if (b == Vector3.Zero) b = c;
            else if (c != Vector3.Zero) continue;
            var start = Vector3.TransformNormal(a, outline.Transform);
            var end = Vector3.TransformNormal(b, outline.Transform);
            int count = spot ? 6 : 72;
            var previous = start;
            float t = Trace(previous);
            if (Spoke(a)) outline.Spokes.Add(origin + start * t);
            for (int j = 1; j <= count; ++j)
            {
                var delta = j == count ? end : Vector3.Lerp(start, end, (float)j / count);
                float next = Trace(delta);
                Join(previous, t, delta, next, 0);
                previous = delta;
                t = next;
            }
            if (Spoke(b)) outline.Spokes.Add(origin + end * t);
        }
        if (!clipped) outline.Rim.Clear();
    }
}
