using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Graphs;

namespace WorldOverhaul.BuildingEditor.Viewport;

public sealed partial class BuildingViewport
{
    sealed record LegacyPositionPick(double Height, Action<GraphPoint> Picked, Action Cancelled, GraphPoint? Anchor);
    LegacyPositionPick? legacyPositionPick;
    PositionGuide? positionGuide;
    bool positionPressArmed;

    internal void BeginLegacyPositionPick(double localY, Action<GraphPoint> picked, Action cancelled, GraphPoint? anchor = null)
    {
        if (!float.IsFinite((float)localY)) throw new ArgumentOutOfRangeException(nameof(localY));
        ArgumentNullException.ThrowIfNull(picked);
        ArgumentNullException.ThrowIfNull(cancelled);
        CancelLegacyPositionPick();
        CancelBayGesture();
        if (_digStroke) CancelTerrainStroke();
        legacyPositionPick = new(localY, picked, cancelled, anchor);
        positionPressArmed = false;
        if (positionGuide == null)
        {
            positionGuide = new PositionGuide(this) { IsHitTestVisible = false };
            Children.Add(positionGuide);
        }
        positionGuide.IsVisible = true;
        Cursor = digCursor ??= new Cursor(StandardCursorType.Cross);
        Focus();
    }

    internal void CancelLegacyPositionPick()
    {
        if (legacyPositionPick is not { } pick) return;
        EndLegacyPositionPick();
        pick.Cancelled();
    }

    internal void SetLegacyPickHeight(double y)
    {
        if (!float.IsFinite((float)y)) throw new ArgumentOutOfRangeException(nameof(y));
        if (legacyPositionPick is not { } pick || pick.Height == y) return;
        legacyPositionPick = pick with { Height = y };
        positionGuide?.InvalidateVisual();
    }

    void EndLegacyPositionPick()
    {
        legacyPositionPick = null;
        positionPressArmed = false;
        if (_leftDown) _suppressLeftRelease = true;
        if (positionGuide != null)
        {
            positionGuide.Pointer = null;
            positionGuide.IsVisible = false;
        }
        Cursor = TerrainDigEnabled ? digCursor : null;
    }

    bool TryLegacyPosition(Point pointer, double localY, out GraphPoint result)
    {
        result = default;
        if (!new Rect(Bounds.Size).Contains(pointer) || GameRenderer is { DisplayedProjection: null } ||
            !TryPickRay(pointer, out var ray) || !Pick.Plane(ray, (float)localY, out float distance)) return false;
        var hit = ray.At(distance);
        if (!float.IsFinite(hit.X) || !float.IsFinite(hit.Z) || ToScreen(hit) == null) return false;
        result = new(hit.X, localY, hit.Z);
        return true;
    }

    void TryFinishLegacyPositionPick(Point pointer)
    {
        var delta = pointer - _pressPointer;
        if (legacyPositionPick is not { } pick || !positionPressArmed || _dragged || _middleDown || _rightDown ||
            delta.X * delta.X + delta.Y * delta.Y > PickDragThreshold * PickDragThreshold ||
            !TryLegacyPosition(pointer, pick.Height, out var point)) return;
        EndLegacyPositionPick();
        pick.Picked(point);
    }

    void ShowPositionGuide(Point? position)
    {
        if (legacyPositionPick == null || positionGuide == null) return;
        positionGuide.Pointer = position;
        positionGuide.InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ShowPositionGuide(null);
    }

    sealed class PositionGuide(BuildingViewport owner) : Control
    {
        static readonly Pen Outline = new(Brushes.Black, 3.5);
        static readonly Pen Highlight = new(new SolidColorBrush(Color.FromRgb(255, 215, 106)), 1.5);
        internal Point? Pointer;

        public override void Render(DrawingContext context)
        {
            if (Pointer is not { } pointer || owner.legacyPositionPick is not { } pick ||
                !owner.TryLegacyPosition(pointer, pick.Height, out _)) return;
            if (pick.Anchor is { } anchor &&
                owner.ToScreen(new Vector3((float)anchor.X, (float)anchor.Y, (float)anchor.Z)) is { } screen)
            {
                var start = new Point(screen.X, screen.Y);
                context.DrawLine(Outline, start, pointer);
                context.DrawLine(Highlight, start, pointer);
            }
            context.DrawEllipse(null, Outline, pointer, 6, 6);
            context.DrawEllipse(null, Highlight, pointer, 6, 6);
        }
    }
}
