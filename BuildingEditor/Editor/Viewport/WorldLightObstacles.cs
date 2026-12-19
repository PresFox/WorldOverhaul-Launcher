using System.Numerics;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>One bounding volume hierarchy per building scene. Camera and cut changes reuse it.</summary>
internal sealed class WorldLightObstacles
{
    const float Contact = .001f; // ignore contact with the emitter's own face within one millimetre
    const int LeafSize = 8;
    readonly record struct Face(Vector3 A, Vector3 B, Vector3 C)
    {
        internal Vector3 Center => (A + B + C) / 3f;
    }

    // A leaf owns a range of faces. A branch's left child follows it immediately.
    readonly record struct Node(Bounds3 Bounds, int First, int Count, int Right = 0);
    readonly Face[] _faces;
    readonly List<Node> _nodes;

    internal WorldLightObstacles(BuildingScene scene)
    {
        _faces = new Face[scene.Meshes.Sum(m => m.Mesh.TriangleCount)];
        _nodes = new List<Node>(_faces.Length / (LeafSize / 2));
        int at = 0;
        foreach (var data in scene.Meshes)
        {
            var positions = data.Mesh.Positions;
            var indices = data.Mesh.Indices;
            for (int i = 0; i + 2 < indices.Length; i += 3)
                _faces[at++] = new(positions[indices[i]], positions[indices[i + 1]], positions[indices[i + 2]]);
        }
        if (at != 0) Build(0, at, 0);
    }

    void Build(int first, int end, int depth)
    {
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        var low = min;
        var high = max;
        for (int i = first; i < end; i++)
        {
            ref readonly var face = ref _faces[i];
            min = Vector3.Min(min, Vector3.Min(face.A, Vector3.Min(face.B, face.C)));
            max = Vector3.Max(max, Vector3.Max(face.A, Vector3.Max(face.B, face.C)));
            var center = face.Center;
            low = Vector3.Min(low, center);
            high = Vector3.Max(high, center);
        }

        int node = _nodes.Count;
        var bounds = new Bounds3(min, max).Expand(.0001f);
        _nodes.Add(new(bounds, first, end - first));
        if (end - first <= LeafSize || depth >= 32) return;

        // Partition in place along the widest spread of triangle centres.
        var span = high - low;
        int axis = span.X >= span.Y ? 0 : 1;
        if (span.Z > span[axis]) axis = 2;
        float split = low[axis] + span[axis] * .5f;
        int middle = first;
        for (int i = first; i < end; i++)
        {
            if (_faces[i].Center[axis] >= split) continue;
            if (i != middle) (_faces[i], _faces[middle]) = (_faces[middle], _faces[i]);
            middle++;
        }
        if (middle == first || middle == end) return;
        Build(first, middle, depth + 1);
        _nodes[node] = new(bounds, 0, 0, _nodes.Count);
        Build(middle, end, depth + 1);
    }

    // Match the polygon used by worldLight/tools/make_shapes.py. Its first vertex is on +X.
    // These are inward normals in the unit beam space, ordered in opposing pairs.
    const int Segments = 48;
    static readonly Vector3[] Cone = ConePlanes();
    static readonly Vector3[] Pyramid = [new(1, 0, 1), new(-1, 0, 1), new(0, 1, 1), new(0, -1, 1)];

    static Vector3[] ConePlanes()
    {
        var planes = new Vector3[Segments];
        float radius = (float)Math.Cos(Math.PI / Segments);
        for (int i = 0; i < Segments; i += 2)
        {
            double angle = (i + 1) * Math.PI / Segments;
            float x = (float)Math.Cos(angle), y = (float)Math.Sin(angle);
            planes[i] = new(x, y, radius);
            planes[i + 1] = new(-x, -y, radius);
        }
        return planes;
    }

    /// <summary>Axial distance where the expanding beam first touches visible building geometry.</summary>
    internal float BeamLength(WorldLightBeam beam, float cutHeight)
    {
        float nearest = beam.Scale.Z;
        if (_nodes.Count == 0 || nearest <= Contact || beam.Shape == WorldLightShape.Point) return nearest;

        // Transform side planes by the inverse of the guide's scaled axes. Work relative to the
        // emitter so nearly coincident walls retain precision. One unit of depth is one metre.
        var right = Vector3.Cross(beam.Up, beam.Direction) * (beam.Scale.X / nearest);
        var up = beam.Up * (beam.Scale.Y / nearest);
        var depth = Vector3.Cross(right, up);
        float determinant = Vector3.Dot(depth, beam.Direction);
        if (!(determinant > 0)) return nearest;
        depth /= determinant;
        var x = Vector3.Cross(up, beam.Direction) / determinant;
        var y = Vector3.Cross(beam.Direction, right) / determinant;
        Span<Plane> planes = stackalloc Plane[Segments + 2];
        int count = 0;
        planes[count++] = new(depth, -Contact);
        if (!float.IsPositiveInfinity(cutHeight)) planes[count++] = new(-Vector3.UnitY, cutHeight - beam.Light.Y);
        foreach (var normal in beam.Shape == WorldLightShape.Spot ? Cone : Pyramid)
            planes[count++] = new(x * normal.X + y * normal.Y + depth * normal.Z, 0f);

        Visit(0, beam.Light, depth, planes[..count], (1UL << count) - 1, ref nearest);
        return nearest;
    }

    void Visit(int index, Vector3 origin, Vector3 depth, ReadOnlySpan<Plane> planes, ulong active, ref float nearest)
    {
        var node = _nodes[index];
        var center = node.Bounds.Center - origin;
        var half = node.Bounds.Extent * .5f;
        if (Vector3.Dot(center, depth) - Vector3.Dot(half, Vector3.Abs(depth)) >= nearest) return;

        // Reject boxes wholly outside any plane. Descendants need only the planes that still
        // cross their parent's box, particularly useful for the many sides of a spot.
        for (ulong bits = active; bits != 0; bits &= bits - 1)
        {
            int i = BitOperations.TrailingZeroCount(bits);
            var plane = planes[i];
            float distance = Plane.DotCoordinate(plane, center);
            float radius = Vector3.Dot(half, Vector3.Abs(plane.Normal));
            if (distance < -radius) return;
            if (distance >= radius) active &= ~(1UL << i);
        }
        if (node.Count != 0)
        {
            for (int i = node.First; i < node.First + node.Count; i++)
                Clip(_faces[i], origin, depth, planes, active, ref nearest);
            return;
        }

        // A hit in the nearer child shortens the search in its sibling.
        int a = index + 1, b = node.Right;
        if (Vector3.Dot(_nodes[a].Bounds.Center - _nodes[b].Bounds.Center, depth) > 0) (a, b) = (b, a);
        Visit(a, origin, depth, planes, active, ref nearest);
        Visit(b, origin, depth, planes, active, ref nearest);
    }

    static void Clip(in Face face, Vector3 origin, Vector3 depth, ReadOnlySpan<Plane> planes, ulong active, ref float nearest)
    {
        var a = face.A - origin;
        var b = face.B - origin;
        var c = face.C - origin;
        float za = Vector3.Dot(a, depth), zb = Vector3.Dot(b, depth), zc = Vector3.Dot(c, depth);
        float first = Math.Min(za, Math.Min(zb, zc));
        if (first >= nearest || Math.Max(za, Math.Max(zb, zc)) <= Contact ||
            Vector3.Cross(b - a, c - a).LengthSquared() == 0) return;
        if (active == 0) { nearest = first; return; }

        // Sutherland-Hodgman clipping keeps both face orientations and intersections that
        // contain no original vertex. A convex polygon gains at most one vertex per plane.
        Span<Vector3> input = stackalloc Vector3[3 + Segments + 2];
        Span<Vector3> output = stackalloc Vector3[3 + Segments + 2];
        input[0] = a;
        input[1] = b;
        input[2] = c;
        int count = 3;
        for (; active != 0; active &= active - 1)
        {
            var plane = planes[BitOperations.TrailingZeroCount(active)];
            var previous = input[count - 1];
            float from = Plane.DotCoordinate(plane, previous);
            int written = 0;
            for (int i = 0; i < count; i++)
            {
                var point = input[i];
                float to = Plane.DotCoordinate(plane, point);
                if (from < 0 && to > 0 || from > 0 && to < 0)
                    output[written++] = Vector3.Lerp(previous, point, from / (from - to));
                if (to >= 0) output[written++] = point;
                previous = point;
                from = to;
            }
            if (written == 0) return;
            count = written;
            var scratch = input;
            input = output;
            output = scratch;
        }
        // Axial distance is linear, so its minimum over the intersection is at a vertex.
        for (int i = 0; i < count; i++)
            nearest = Math.Min(nearest, Math.Max(Contact, Vector3.Dot(input[i], depth)));
    }
}
