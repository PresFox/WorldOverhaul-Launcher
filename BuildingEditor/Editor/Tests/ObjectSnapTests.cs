using System.Numerics;
using WorldOverhaul.BuildingEditor.Objects;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class ObjectSnapTests
{
    public static void Snap()
    {
        Check.Equal(new Vector3(2f, 5f, 6f), SnapRules.PlacementPoint(new Vector3(2.4f, 5f, 5.6f), 1f), "x and z snap, y is untouched");
        Check.Equal(new Vector3(2.5f, 0f, -2.5f), SnapRules.PlacementPoint(new Vector3(2.4f, 0f, -2.4f), 0.5f), "a fractional step snaps");
        Check.Equal(new Vector3(1f, 0f, 2f), SnapRules.PlacementPoint(new Vector3(1f, 0f, 2f), 0f), "a zero step disables placement snapping");
        Check.Equal(3f, SnapRules.PlacementPoint(new Vector3(2.5f, 0f, 0f), 1f).X, "2.5 rounds up to 3");
        Check.Equal(-2f, SnapRules.PlacementPoint(new Vector3(-2.5f, 0f, 0f), 1f).X, "-2.5 rounds toward +infinity to -2");

        Check.Equal(3f, SnapRules.DraggedValue(3.00000005f, 3f, 1f), "a dragged value at the start stays there");
        Check.Equal(4f, SnapRules.DraggedValue(3.1f, 2f, 1f), "dragging up snaps to the next step");
        Check.Equal(-3f, SnapRules.DraggedValue(-2.1f, -2f, 1f), "dragging down snaps to the next step");
        Check.Equal(2.1f, SnapRules.DraggedValue(2.1f, 1f, 0f), "a zero step disables dragged snapping");

        Check.Equal(0.25f, SnapRules.NextElevation(0.05f, 1f, 0f), "the next elevation up from just above zero");
        Check.Equal(-0.25f, SnapRules.NextElevation(-0.05f, -1f, 0f), "the next elevation down from just below zero");
        Check.Equal(2f, SnapRules.NextElevation(1.05f, 1f, 1f), "an explicit step up");
        Check.Equal(-2f, SnapRules.NextElevation(-1.05f, -1f, 1f), "an explicit step down");
    }
}
