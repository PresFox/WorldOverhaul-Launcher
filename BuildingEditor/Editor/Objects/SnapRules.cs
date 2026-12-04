using System.Numerics;

namespace WorldOverhaul.BuildingEditor.Objects;

/// <summary>
/// The pure half of app.js's connection snapping: placing onto the snap grid, snapping a dragged
/// value, and stepping an elevation. All three are total in the step; a zero step disables snapping.
/// </summary>
public static class SnapRules
{
    public static Vector3 PlacementPoint(Vector3 point, float step)
    {
        if (step == 0f) return point;
        return new Vector3(Round(point.X / step) * step, point.Y, Round(point.Z / step) * step);
    }

    public static float DraggedValue(float value, float start, float step)
    {
        if (step == 0f) return value;
        if (MathF.Abs(value - start) < 1e-7f) return start;
        return value > start
            ? MathF.Ceiling((value - 1e-9f) / step) * step
            : MathF.Floor((value + 1e-9f) / step) * step;
    }

    public static float NextElevation(float value, float direction, float step)
    {
        float s = step == 0f ? 0.25f : step;
        return direction > 0f
            ? (MathF.Floor((value + 1e-9f) / s) + 1f) * s
            : (MathF.Ceiling((value - 1e-9f) / s) - 1f) * s;
    }

    // Math.round rounds half up toward positive infinity; Floor(x + 0.5) reproduces it for floats.
    static float Round(float x) => MathF.Floor(x + 0.5f);
}
