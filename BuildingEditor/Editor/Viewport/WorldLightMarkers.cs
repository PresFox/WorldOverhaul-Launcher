using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Ui;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>Draw and pick the same numbered icons in the displayed frame's coordinates.</summary>
internal sealed class WorldLightMarkers
{
    internal readonly record struct Mount(int Index, Vector3 Position, IImage? Image, bool Selected, bool Active);
    readonly record struct Pin(Mount Mount, Point Anchor, Rect Icon);
    readonly List<Pin> _pins = [];
    readonly Dictionary<int, FormattedText> _numbers = [];
    IReadOnlyList<Mount> _mounts = [];
    static readonly IBrush Gold = Brush.Parse("#FFCE48");
    static readonly Pen Back = new(Brush.Parse("#C020211C"), 3);
    static readonly Pen Stem = new(EditorTheme.Panel, 1), Focus = new(Gold, 2);
    const double Side = 29;

    internal Vector3? ActivePosition => _mounts.FirstOrDefault(m => m.Active) is { Active: true } m ? m.Position : null;
    internal bool IsActive(int index) => _mounts.Any(m => m.Index == index && m.Active);

    internal void Set(IReadOnlyList<Mount> mounts) => _mounts = mounts;

    void Layout(BuildingViewport view)
    {
        _pins.Clear();
        if (!view.PickModelOnly || view.Wireframe || view.ShowUnderground || view.ViewingRoutingGraph ||
            view.VisibleScene == null) return;
        var size = view.Bounds.Size;
        foreach (var mount in _mounts)
        {
            if (mount.Position.Y > view.CutHeight || view.ToScreen(mount.Position) is not { } point ||
                point.X < 0 || point.Y < 0 || point.X > size.Width || point.Y > size.Height) continue;
            var anchor = new Point(point.X, point.Y);
            _pins.Add(new(mount, anchor, FreeSpace(anchor, size)));
        }
    }

    Rect FreeSpace(Point anchor, Size size)
    {
        // Keep the attachment dot fixed. Only the icon moves to make room for neighbours.
        var first = new Rect(anchor.X - Side / 2, anchor.Y - Side - 12, Side, Side);
        for (int ring = 0; ring <= 9; ++ring)
        for (int row = -ring; row <= ring; ++row)
        for (int col = -ring; col <= ring; ++col)
        {
            if (Math.Max(Math.Abs(row), Math.Abs(col)) != ring) continue;
            var box = first.Translate(new Avalonia.Vector(col * 43, row * 41));
            if (box.Left < 2 || box.Top < 9 || box.Right + 10 > size.Width || box.Bottom + 2 > size.Height) continue;
            var crowded = false;
            foreach (var pin in _pins)
                if (pin.Icon.Inflate(new Thickness(12, 10)).Intersects(box)) { crowded = true; break; }
            if (!crowded) return box;
        }
        return first;
    }

    internal int? Pick(BuildingViewport view, Point at)
    {
        Layout(view);
        foreach (var pin in _pins)
            if (pin.Icon.Contains(at) || Badge(pin.Icon).Contains(at)) return pin.Mount.Index;
        double best = 10 * 10;
        int? hit = null;
        foreach (var pin in _pins)
        {
            var d = pin.Anchor - at;
            double distance = d.X * d.X + d.Y * d.Y;
            if (distance > best) continue;
            best = distance;
            hit = pin.Mount.Index;
        }
        return hit;
    }

    static Rect Badge(Rect icon) => new(icon.Right - 11, icon.Top - 7, 20, 16);

    internal void Draw(DrawingContext context, BuildingViewport view)
    {
        Layout(view);
        foreach (var pin in _pins)
        {
            var line = pin.Mount.Active ? Focus : Stem;
            context.DrawLine(Back, pin.Anchor, pin.Icon.Center);
            context.DrawLine(line, pin.Anchor, pin.Icon.Center);
            context.DrawEllipse(line.Brush, Back, pin.Anchor, 3, 3);
        }
        foreach (var (mount, _, icon) in _pins)
        {
            context.DrawRectangle(EditorTheme.Panel, mount.Active ? Focus : Back, icon, 4, 4);
            if (mount.Image != null) context.DrawImage(mount.Image, icon);
            if (mount.Active) context.DrawRectangle(null, Focus, icon.Inflate(1), 4, 4);
            var badge = Badge(icon);
            context.DrawRectangle(mount.Active ? Gold : mount.Selected ? Brushes.White : EditorTheme.Panel,
                new Pen(EditorTheme.TextStrong, 1), badge, 8, 8);
            if (!_numbers.TryGetValue(mount.Index, out var number))
                _numbers[mount.Index] = number = new FormattedText((mount.Index + 1).ToString(),
                    CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 11, EditorTheme.TextStrong);
            context.DrawText(number, badge.Center - new Point(number.Width / 2, number.Height / 2));
        }
    }
}
