using System.Numerics;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.BuildingEditor.Viewport;

// Matrix convention (the whole viewport depends on this):
//   System.Numerics uses the row-vector convention, viewProjection = view * projection, and
//   clip = Vector4.Transform(new Vector4(position, 1), viewProjection), i.e. clip = p * VP.
//   The viewport uploads these matrices to GLSL exactly as they sit in memory (transpose = false)
//   and multiplies `matrix * vec4(position, 1.0)`; that product is the same expression, so a
//   matrix produced here needs no transposition on the GPU side.
//   Depth is DirectX style: z = near maps to ndc z = 0 and z = far to ndc z = 1 (System.Numerics'
//   CreatePerspectiveFieldOfView), which is also what the OpenGL viewport will use with
//   glDepthRange untouched and a 16-bit depth buffer.

/// <summary>Axis-aligned box. <see cref="Empty"/> has Min above Max, so <see cref="IsEmpty"/> detects it.</summary>
public readonly record struct Bounds3(Vector3 Min, Vector3 Max)
{
    public static Bounds3 Empty => new(new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));

    public Vector3 Center => (Min + Max) * 0.5f;
    public Vector3 Extent => Max - Min;
    public bool IsEmpty => Min.X > Max.X || Min.Y > Max.Y || Min.Z > Max.Z;

    /// <summary>Radius of the bounding sphere around this box; zero when empty.</summary>
    public float Radius => IsEmpty ? 0f : Extent.Length() * 0.5f;

    public Bounds3 Union(Bounds3 other)
    {
        if (IsEmpty) return other;
        if (other.IsEmpty) return this;
        return new Bounds3(Vector3.Min(Min, other.Min), Vector3.Max(Max, other.Max));
    }

    public Bounds3 Expand(float amount) => IsEmpty
        ? this
        : new Bounds3(Min - new Vector3(amount), Max + new Vector3(amount));

    public static Bounds3 FromPoints(ReadOnlySpan<Vector3> points)
    {
        if (points.IsEmpty) return Empty;
        var min = points[0];
        var max = points[0];
        for (int i = 1; i < points.Length; i++)
        {
            min = Vector3.Min(min, points[i]);
            max = Vector3.Max(max, points[i]);
        }
        return new Bounds3(min, max);
    }
}

/// <summary>A pick ray. <see cref="Direction"/> is normalised, so a hit distance <c>t</c> is a distance.</summary>
public readonly record struct Ray(Vector3 Origin, Vector3 Direction)
{
    /// <summary>Builds a ray and normalises the direction; a degenerate direction becomes +Z.</summary>
    public static Ray Create(Vector3 origin, Vector3 direction)
    {
        float length = direction.Length();
        return length <= 1e-12f ? new Ray(origin, Vector3.UnitZ) : new Ray(origin, direction / length);
    }

    public Vector3 At(float t) => Origin + Direction * t;
}

/// <summary>Ray casts used by the viewport's selection: meshes first, then the ground plane.</summary>
public static class Pick
{
    /// <summary>Moller-Trumbore, both faces. <paramref name="t"/> is a distance along the ray.</summary>
    public static bool Triangle(in Ray ray, Vector3 a, Vector3 b, Vector3 c, out float t)
    {
        t = 0f;
        var d = Normalised(ray.Direction);
        var edge1 = b - a;
        var edge2 = c - a;
        var pvec = Vector3.Cross(d, edge2);
        float det = Vector3.Dot(edge1, pvec);
        if (MathF.Abs(det) < 1e-12f) return false;          // Parallel: no plane crossing to report.
        float inverse = 1f / det;
        var tvec = ray.Origin - a;
        float u = Vector3.Dot(tvec, pvec) * inverse;
        if (u < 0f || u > 1f) return false;
        var qvec = Vector3.Cross(tvec, edge1);
        float v = Vector3.Dot(d, qvec) * inverse;
        if (v < 0f || u + v > 1f) return false;
        t = Vector3.Dot(edge2, qvec) * inverse;
        return t > 0f;
    }

    /// <summary>
    /// Nearest visible hit below the cut, including the visible portion of a triangle
    /// crossing the cut plane. Pass float.PositiveInfinity to disable the cut.
    /// </summary>
    public static bool Mesh(in Ray ray, SceneMesh mesh, float cutHeight, out float t, out int triangle)
    {
        t = float.PositiveInfinity;
        triangle = -1;
        var positions = mesh.Positions;
        var indices = mesh.Indices;
        float rayY = Normalised(ray.Direction).Y;
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            var a = positions[indices[i]];
            var b = positions[indices[i + 1]];
            var c = positions[indices[i + 2]];
            if (a.Y > cutHeight && b.Y > cutHeight && c.Y > cutHeight) continue;
            if (!Triangle(ray, a, b, c, out float hit) || hit >= t) continue;
            if (ray.Origin.Y + rayY * hit > cutHeight) continue;
            t = hit;
            triangle = i / 3;
        }
        return triangle >= 0;
    }

    /// <summary>Intersection with the horizontal plane at height <paramref name="y"/>.</summary>
    public static bool Plane(in Ray ray, float y, out float t)
    {
        t = 0f;
        float dy = ray.Direction.Y;
        if (MathF.Abs(dy) < 1e-12f) return false;
        t = (y - ray.Origin.Y) / dy;
        return t > 0f;
    }

    internal static Vector3 Normalised(Vector3 value)
    {
        float length = value.Length();
        return length <= 1e-12f ? Vector3.UnitZ : value / length;
    }
}

/// <summary>Viewport-only constants. The clip correction is applied on the GPU, not to picking.</summary>
public static class Geometry
{
    /// <summary>
    /// System.Numerics' perspective maps the near plane to clip z = 0 and the far plane to
    /// clip z = w (the Direct3D range), while OpenGL clips z to [-w, w] and maps that whole range
    /// onto the depth buffer. Uploading the camera matrix as-is would waste half of a 16-bit depth
    /// buffer, so the viewport uploads <c>uMvp = ViewProjection(aspect) * GlClipCorrection</c>.
    /// This is the identity with M33 = 2 and M43 = -1, i.e. z' = 2z - w: the near plane lands at
    /// z' = -w and the far plane at z' = +w. Picking keeps the uncorrected matrix.
    /// </summary>
    public static Matrix4x4 GlClipCorrection { get; } = new(
        1f, 0f, 0f, 0f,
        0f, 1f, 0f, 0f,
        0f, 0f, 2f, 0f,
        0f, 0f, -1f, 1f);
}

/// <summary>Screen/world conversion for the viewport. Screen origin is top-left, y grows downwards.</summary>
public static class Project
{
    /// <summary>Null when the point is behind the camera or on the camera plane.</summary>
    public static Vector2? ToScreen(Vector3 world, in Matrix4x4 viewProjection, float width, float height, bool clipDepth = false)
    {
        var clip = Vector4.Transform(new Vector4(world, 1f), viewProjection);
        if (clip.W <= 1e-6f || (clipDepth && (clip.Z < 0 || clip.Z > clip.W))) return null;
        float ndcX = clip.X / clip.W;
        float ndcY = clip.Y / clip.W;
        return new Vector2((ndcX * 0.5f + 0.5f) * width, (0.5f - ndcY * 0.5f) * height);
    }

    /// <summary>A ray from the near plane through the pixel; ndc z is 0 at the near plane, 1 at the far plane.</summary>
    public static Ray Unproject(Vector2 screen, float width, float height, in Matrix4x4 inverseViewProjection)
    {
        float ndcX = width <= 0f ? 0f : screen.X / width * 2f - 1f;
        float ndcY = height <= 0f ? 0f : 1f - screen.Y / height * 2f;
        var near = Vector4.Transform(new Vector4(ndcX, ndcY, 0f, 1f), inverseViewProjection);
        var far = Vector4.Transform(new Vector4(ndcX, ndcY, 1f, 1f), inverseViewProjection);
        if (MathF.Abs(near.W) < 1e-9f || MathF.Abs(far.W) < 1e-9f) return Ray.Create(Vector3.Zero, Vector3.UnitZ);
        var from = new Vector3(near.X, near.Y, near.Z) / near.W;
        var to = new Vector3(far.X, far.Y, far.Z) / far.W;
        return Ray.Create(from, to - from);
    }
}
