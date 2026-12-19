using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>Blur the small patch of the current native frame underneath a viewer panel.</summary>
internal sealed class ViewerBackdrop : Control
{
    readonly BuildingViewport _viewport;
    Rect _area;

    public ViewerBackdrop(BuildingViewport viewport)
    {
        _viewport = viewport;
        IsHitTestVisible = false;
        Margin = new Thickness(-12); // Sample past the rounded clip so the blur has no dark fringe.
        Effect = new BlurEffect { Radius = 6 };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _viewport.FrameRendered += InvalidateVisual;
        LayoutUpdated += UpdateArea;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _viewport.FrameRendered -= InvalidateVisual;
        LayoutUpdated -= UpdateArea;
        base.OnDetachedFromVisualTree(e);
    }

    void UpdateArea(object? sender, EventArgs args)
    {
        // The top groups can scale down or wrap without a new camera frame.
        if (this.TranslatePoint(default, _viewport) is not { } start ||
            this.TranslatePoint(new Point(Bounds.Width, Bounds.Height), _viewport) is not { } end) return;
        var area = new Rect(start, end);
        if (_area == area) return;
        _area = area;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_viewport.GameRenderer?.Bitmap is not { } frame || _area.Width <= 0 || _area.Height <= 0) return;
        var view = _viewport.Bounds.Size;
        var visible = _area.Intersect(new Rect(view));
        if (visible.Width <= 0 || visible.Height <= 0) return;
        double sx = frame.Size.Width / view.Width, sy = frame.Size.Height / view.Height;
        double dx = Bounds.Width / _area.Width, dy = Bounds.Height / _area.Height;
        context.DrawImage(frame,
            new Rect(visible.X * sx, visible.Y * sy, visible.Width * sx, visible.Height * sy),
            new Rect((visible.X - _area.X) * dx, (visible.Y - _area.Y) * dy, visible.Width * dx, visible.Height * dy));
    }
}
