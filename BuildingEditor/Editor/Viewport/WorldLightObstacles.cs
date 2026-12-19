using System.Numerics;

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

    /// <summary>Visible part of the segment from the lens to origin + delta, from zero to one.</summary>
    internal float VisibleFraction(Vector3 origin, Vector3 delta, float cutHeight)
    {
        if (_nodes.Count == 0) return 1f;
        float length = delta.Length();
        if (length <= Contact || !float.IsFinite(length)) return 1f;
        var direction = delta / length;
        if (origin.Y > cutHeight && direction.Y >= 0) return 1f;

        // Zero marks a parallel slab. Avoid infinities when a ray lies exactly on a box face.
        static float Inverse(float value) => MathF.Abs(value) < 1e-30f ? 0f : 1f / value;
        var inverse = new Vector3(Inverse(direction.X), Inverse(direction.Y), Inverse(direction.Z));
        var ray = new Ray(origin, direction);
        float nearest = length;
        if (Entry(_nodes[0].Bounds, origin, inverse, cutHeight, nearest) < nearest)
            Visit(0, ray, inverse, cutHeight, ref nearest);
        return nearest / length;
    }

    void Visit(int index, in Ray ray, Vector3 inverse, float cutHeight, ref float nearest)
    {
        var node = _nodes[index];
        if (node.Count != 0)
        {
            for (int i = node.First; i < node.First + node.Count; i++)
            {
                ref readonly var face = ref _faces[i];
                if (Pick.Triangle(ray, face.A, face.B, face.C, out float t) && t > Contact && t < nearest &&
                    ray.Origin.Y + ray.Direction.Y * t <= cutHeight)
                    nearest = t;
            }
            return;
        }

        // Test the nearer branch first so a hit there can eliminate the farther one.
        int a = index + 1, b = node.Right;
        float ta = Entry(_nodes[a].Bounds, ray.Origin, inverse, cutHeight, nearest);
        float tb = Entry(_nodes[b].Bounds, ray.Origin, inverse, cutHeight, nearest);
        if (ta > tb) (a, b, ta, tb) = (b, a, tb, ta);
        if (ta < nearest) Visit(a, ray, inverse, cutHeight, ref nearest);
        if (tb < nearest) Visit(b, ray, inverse, cutHeight, ref nearest);
    }

    static float Entry(Bounds3 bounds, Vector3 origin, Vector3 inverse, float cutHeight, float far)
    {
        float near = Contact;
        var min = bounds.Min;
        var max = bounds.Max;
        if (min.Y > cutHeight ||
            !Slab(min.X, max.X, origin.X, inverse.X, ref near, ref far) ||
            !Slab(min.Y, Math.Min(max.Y, cutHeight), origin.Y, inverse.Y, ref near, ref far) ||
            !Slab(min.Z, max.Z, origin.Z, inverse.Z, ref near, ref far))
            return float.PositiveInfinity;
        return near;
    }

    static bool Slab(float min, float max, float origin, float inverse, ref float near, ref float far)
    {
        if (inverse == 0) return origin >= min && origin <= max;
        float a = (min - origin) * inverse, b = (max - origin) * inverse;
        near = Math.Max(near, Math.Min(a, b));
        far = Math.Min(far, Math.Max(a, b));
        return near <= far;
    }
}
