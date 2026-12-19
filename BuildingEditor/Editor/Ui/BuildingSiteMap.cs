using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>Draw the cursor grid over one full map frame, without sending pointer motion to C3D.</summary>
internal sealed class BuildingSiteMap(BuildingGameView renderer, BuildingSite? current) : Control
{
    static readonly Pen Outline = new(Brush.Parse("#D019241F"), 3);
    static readonly Pen White = new(Brushes.White, 1.4);
    static readonly Pen Cell = new(Brush.Parse("#BFFFFFFF"), 1);
    static readonly Pen Gold = new(Brush.Parse("#FFCE5D"), 2);
    static readonly IBrush Fill = Brush.Parse("#4A193F32");
    Point? pointer;
    double zoom = 1, left, top;
    public float Metres { get; set; } = current is { Size: > 0 } site ? site.Size : 100;
    public event Action<Vector2>? Chosen;

    Rect MapRect
    {
        get
        {
            double side = Math.Min(Bounds.Width, Bounds.Height);
            return new Rect((Bounds.Width - side) / 2, (Bounds.Height - side) / 2, side, side);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        pointer = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        pointer = null;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        var rect = MapRect;
        var p = e.GetPosition(this);
        if (!rect.Contains(p) || renderer.MapBitmap == null) return;
        double next = Math.Clamp(zoom * Math.Pow(1.3, e.Delta.Y), 1, 16);
        // Keep the map point under the pointer fixed as the crop changes.
        left = Math.Clamp(left + (p.X - rect.X) / rect.Width * (1 / zoom - 1 / next), 0, 1 - 1 / next);
        top = Math.Clamp(top + (p.Y - rect.Y) / rect.Height * (1 / zoom - 1 / next), 0, 1 - 1 / next);
        zoom = next;
        pointer = p;
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var p = e.GetCurrentPoint(this);
        var rect = MapRect;
        if (renderer.MapBitmap == null || !p.Properties.IsLeftButtonPressed || !rect.Contains(p.Position)) return;
        double u = left + (p.Position.X - rect.X) / (rect.Width * zoom);
        double v = top + (p.Position.Y - rect.Y) / (rect.Height * zoom);
        e.Handled = true;
        Chosen?.Invoke(new Vector2((float)(u - .5), (float)(.5 - v)) * BuildingSite.MapWidth);
    }

    public override void Render(DrawingContext context)
    {
        var rect = MapRect;
        if (renderer.MapBitmap is not { } image || rect.Width <= 0) return;
        using var clip = context.PushClip(rect);
        var source = new Rect(left * image.Size.Width, top * image.Size.Height, image.Size.Width / zoom, image.Size.Height / zoom);
        context.DrawImage(image, source, rect);
        double scale = rect.Width * zoom / BuildingSite.MapWidth;
        if (current is { } site)
        {
            var point = site.MapPoint;
            var x = rect.X + (.5 - left) * rect.Width * zoom + point.X * scale;
            var y = rect.Y + (.5 - top) * rect.Height * zoom - point.Y * scale;
            var width = Metres * scale * site.MapScale;
            var location = new Rect(x - width / 2, y - width / 2, width, width);
            context.DrawRectangle(null, Outline, location);
            context.DrawRectangle(null, Gold, location);
            context.DrawEllipse(Gold.Brush, Outline, new Point(x, y), 4, 4);
        }
        if (pointer is not { } centre || !rect.Contains(centre)) return;
        double side = Metres * scale;
        var grid = new Rect(centre.X - side / 2, centre.Y - side / 2, side, side);
        context.DrawRectangle(Fill, Outline, grid);
        int divisions = Math.Clamp((int)(side / 10) * 2, 2, (int)Metres / 10);
        for (int i = 1; i < divisions; ++i)
        {
            double offset = i * side / divisions;
            context.DrawLine(Cell, new(grid.X + offset, grid.Y), new(grid.X + offset, grid.Bottom));
            context.DrawLine(Cell, new(grid.X, grid.Y + offset), new(grid.Right, grid.Y + offset));
        }
        context.DrawRectangle(null, White, grid);
        context.DrawEllipse(Brushes.White, Outline, centre, 2.5, 2.5);
    }
}
