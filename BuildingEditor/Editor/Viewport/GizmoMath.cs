using System.Numerics;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>
/// The transform gizmo's maths (UI-R19): rays against axes and planes, screen angles, scale ratios,
/// snapping and the three whole-drag matrices. No Avalonia types and no viewport state, so the
/// self-test can check every rule on its own (<c>gizmo.math</c>).
/// <para>
/// Screen space is the viewport's: logical pixels, origin top-left, y growing downwards. A
/// <see cref="ScreenAngle"/> flips y, so a counter-clockwise turn on screen is a positive angle, and
/// <see cref="RotationAngle"/> turns that into a right-handed world rotation about the handle's axis:
/// a counter-clockwise drag while looking down an axis that points towards the viewer is a positive
/// rotation about it. Matrices are in the row-vector convention the rest of the editor uses
/// (see Geometry.cs), so <c>SceneTransform.Transform</c> takes them as they are.
/// </para>
/// </summary>
public static class GizmoMath
{
    /// <summary>The clamp on a scale drag's ratio.</summary>
    public const float MinScaleRatio = 0.01f;

    /// <summary>The clamp on a scale drag's ratio.</summary>
    public const float MaxScaleRatio = 100f;

    /// <summary>The rotation snap step while the Snap card is on: 5 degrees.</summary>
    public const float RotationSnapDegrees = 5f;

    /// <summary>The scale-ratio snap step while the Snap card is on.</summary>
    public const float ScaleSnapStep = 0.1f;

    /// <summary>
    /// The world length one logical pixel covers at <paramref name="distance"/> from the eye, which
    /// is what keeps the gizmo the same size on screen at every zoom:
    /// <c>distance * 2 * tan(fovY / 2) / heightPx</c>. Zero when the viewport has no height yet.
    /// </summary>
    public static float UnitsPerPixel(float distance, float fovY, float heightPx)
    {
        if (heightPx <= 0f || !float.IsFinite(distance) || !float.IsFinite(fovY)) return 0f;
        return MathF.Max(1e-4f, distance) * 2f * MathF.Tan(fovY * 0.5f) / heightPx;
    }

    /// <summary>
    /// The parameter along the axis line through <paramref name="pivot"/> of the point closest to
    /// <paramref name="ray"/> — the axis-move drag's coordinate, in metres from the pivot. A ray that
    /// looks along the axis has no closest point, and then <paramref name="fallback"/> is returned so
    /// the drag keeps its last value.
    /// </summary>
    public static float AxisParameter(in Ray ray, Vector3 pivot, Vector3 axis, float fallback = 0f)
    {
        var a = Normalised(axis);
        var d = Normalised(ray.Direction);
        float ad = Vector3.Dot(a, d);
        float denominator = 1f - ad * ad;
        if (MathF.Abs(denominator) < 1e-6f) return fallback;
        var w = ray.Origin - pivot;
        float t = (Vector3.Dot(w, a) - ad * Vector3.Dot(w, d)) / denominator;
        return float.IsFinite(t) ? t : fallback;
    }

    /// <summary>
    /// Where <paramref name="ray"/> meets the plane through <paramref name="pivot"/> with
    /// <paramref name="normal"/>; null when the ray runs along the plane or the plane sits behind the
    /// pointer, in which case a drag keeps its previous delta.
    /// </summary>
    public static Vector3? PlaneHit(in Ray ray, Vector3 pivot, Vector3 normal)
    {
        var n = Normalised(normal);
        var d = Normalised(ray.Direction);
        float denominator = Vector3.Dot(n, d);
        if (MathF.Abs(denominator) < 1e-6f) return null;
        float t = Vector3.Dot(pivot - ray.Origin, n) / denominator;
        if (!float.IsFinite(t) || t <= 0f) return null;
        return ray.Origin + d * t;
    }

    /// <summary>The angle of <paramref name="pointer"/> around <paramref name="centre"/> in radians,
    /// (-pi, pi], with screen y flipped so counter-clockwise on screen is positive.</summary>
    public static float ScreenAngle(Vector2 pointer, Vector2 centre) =>
        MathF.Atan2(-(pointer.Y - centre.Y), pointer.X - centre.X);

    /// <summary>Wraps an angle difference into (-pi, pi], so an accumulating drag never jumps a full
    /// turn when the pointer crosses the -x axis.</summary>
    public static float Wrap(float radians)
    {
        if (!float.IsFinite(radians)) return 0f;
        const float twoPi = MathF.PI * 2f;
        float wrapped = radians % twoPi;
        if (wrapped > MathF.PI) wrapped -= twoPi;
        else if (wrapped <= -MathF.PI) wrapped += twoPi;
        return wrapped;
    }

    /// <summary>
    /// The right-handed world rotation for an accumulated screen angle: the same sign while the axis
    /// points towards the viewer, negated while it points away (<c>Dot(axis, forward) &gt; 0</c>), so a
    /// counter-clockwise drag always turns the model counter-clockwise on screen.
    /// </summary>
    public static float RotationAngle(float screenAngle, Vector3 axis, Vector3 forward) =>
        Vector3.Dot(Normalised(axis), Normalised(forward)) > 0f ? -screenAngle : screenAngle;

    /// <summary>The scale drag's ratio: the pointer's distance from the projected pivot over the
    /// press's, clamped to [0.01, 100]. A press on the pivot itself scales by 1.</summary>
    public static float ScaleRatio(float pressRadiusPx, float pointerRadiusPx)
    {
        if (pressRadiusPx <= 1e-3f || !float.IsFinite(pointerRadiusPx)) return 1f;
        return Math.Clamp(pointerRadiusPx / pressRadiusPx, MinScaleRatio, MaxScaleRatio);
    }

    /// <summary>Snaps a move delta to multiples of <paramref name="step"/> per axis; a step of zero
    /// (the Snap card off) moves freely.</summary>
    public static Vector3 SnapMove(Vector3 delta, float step) => step <= 0f
        ? delta
        : new Vector3(SnapTo(delta.X, step), SnapTo(delta.Y, step), SnapTo(delta.Z, step));

    /// <summary>Snaps a rotation to 5 degree steps.</summary>
    public static float SnapRotation(float radians)
    {
        float step = RotationSnapDegrees * MathF.PI / 180f;
        return SnapTo(radians, step);
    }

    /// <summary>Snaps a scale ratio to 0.1 steps, never below one step (a snapped ratio of zero would
    /// collapse the model).</summary>
    public static float SnapScale(float ratio) => MathF.Max(ScaleSnapStep, SnapTo(ratio, ScaleSnapStep));

    /// <summary>The whole-drag matrix of a move: a plain translation.</summary>
    public static Matrix4x4 MoveMatrix(Vector3 delta) => Matrix4x4.CreateTranslation(delta);

    /// <summary>The whole-drag matrix of a rotation about <paramref name="pivot"/>.</summary>
    public static Matrix4x4 RotateMatrix(Vector3 pivot, Vector3 axis, float radians) =>
        Matrix4x4.CreateTranslation(-pivot)
        * Matrix4x4.CreateFromAxisAngle(Normalised(axis), radians)
        * Matrix4x4.CreateTranslation(pivot);

    /// <summary>The whole-drag matrix of a scale about <paramref name="pivot"/>.</summary>
    public static Matrix4x4 ScaleMatrix(Vector3 pivot, Vector3 scale) =>
        Matrix4x4.CreateTranslation(-pivot)
        * Matrix4x4.CreateScale(scale)
        * Matrix4x4.CreateTranslation(pivot);

    /// <summary>The distance in pixels from a point to a segment (the axis and cube hit tests).</summary>
    public static float PointSegmentPx(Vector2 p, Vector2 a, Vector2 b)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y, lengthSquared = dx * dx + dy * dy;
        float t = lengthSquared <= 0f ? 0f : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lengthSquared, 0f, 1f);
        return Vector2.Distance(p, new Vector2(a.X + t * dx, a.Y + t * dy));
    }

    /// <summary>The smallest distance in pixels from a point to a closed polyline (a projected ring).</summary>
    public static float PolylineDistancePx(Vector2 p, IReadOnlyList<Vector2> closed)
    {
        if (closed.Count == 0) return float.PositiveInfinity;
        if (closed.Count == 1) return Vector2.Distance(p, closed[0]);
        float best = float.PositiveInfinity;
        for (int i = 0; i < closed.Count; i++)
        {
            float d = PointSegmentPx(p, closed[i], closed[(i + 1) % closed.Count]);
            if (d < best) best = d;
        }
        return best;
    }

    static float SnapTo(float value, float step) =>
        step <= 0f || !float.IsFinite(value) ? value : MathF.Round(value / step) * step;

    static Vector3 Normalised(Vector3 value)
    {
        float length = value.Length();
        return length <= 1e-12f ? Vector3.UnitX : value / length;
    }
}
