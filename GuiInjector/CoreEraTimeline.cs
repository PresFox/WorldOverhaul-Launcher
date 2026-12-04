using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal sealed class CoreEraTimeline : UserControl
{
    private const int FirstYear = 1850, LastYear = 2020;
    private const double Inset = 1;
    private readonly Canvas _axis = new() { Height = 150 };
    private readonly Border _old = Segment("#AA8959");
    private readonly Border _mid = Segment("#365D49");
    private readonly Border _late = Segment("#285B78");
    private readonly Border _midHandle;
    private readonly Border _lateHandle;
    private readonly TextBlock _oldRange = RangeCaption();
    private readonly TextBlock _midRange = RangeCaption();
    private readonly TextBlock _lateRange = RangeCaption();
    private readonly List<(int Year, TextBlock Label, Border Tick)> _ticks = new();

    internal int MidStart { get; private set; }
    internal int LateStart { get; private set; }
    internal event Action<int, int>? BoundariesChanged;

    internal CoreEraTimeline(int midStart, int lateStart)
    {
        MidStart = Math.Clamp(midStart, FirstYear + 1, LastYear - 1);
        LateStart = Math.Clamp(lateStart, MidStart + 1, LastYear);
        _axis.Children.Add(_old);
        _axis.Children.Add(_mid);
        _axis.Children.Add(_late);
        foreach (int year in new[] { FirstYear, 1900, 1950, 2000, LastYear })
        {
            var label = Caption();
            label.Text = year.ToString();
            label.Width = 46;
            label.TextAlignment = TextAlignment.Center;
            var tick = new Border { Width = 1, Height = 5, Background = Brush.Parse("#8C958A") };
            _ticks.Add((year, label, tick));
            _axis.Children.Add(tick);
            _axis.Children.Add(label);
        }
        // Opposite sides keep both handles reachable even for adjacent years.
        _midHandle = CreateHandle(true);
        _lateHandle = CreateHandle(false);
        _axis.Children.Add(_midHandle);
        _axis.Children.Add(_lateHandle);
        var legend = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 10 };
        legend.Children.Add(RangePanel("Old era", _oldRange, "#EEE1CA", "#816138"));
        var midPanel = RangePanel("Mid era", _midRange, "#E0E9DE", "#365D49");
        Grid.SetColumn(midPanel, 1); legend.Children.Add(midPanel);
        var latePanel = RangePanel("Late era", _lateRange, "#DFEAF1", "#285B78");
        Grid.SetColumn(latePanel, 2); legend.Children.Add(latePanel);
        Content = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                _axis, legend
            }
        };
        _axis.SizeChanged += (_, _) => ArrangeTimeline();
        UpdateCaptions();
    }

    private static Border Segment(string color) => new()
    {
        Height = 18, Background = Brush.Parse(color), IsHitTestVisible = false
    };

    private static TextBlock Caption() => new()
    {
        FontSize = 13, Foreground = Brush.Parse("#29352F")
    };

    private static TextBlock RangeCaption() => new()
    {
        FontSize = 26, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap
    };

    private static Border RangePanel(string title, TextBlock range, string background, string color) => new()
    {
        Padding = new Thickness(12), MinHeight = 88, CornerRadius = new CornerRadius(3),
        Background = Brush.Parse(background), BorderBrush = Brush.Parse(color), BorderThickness = new Thickness(0,4,0,0),
        Child = new StackPanel
        {
            Spacing = 5,
            Children =
            {
                new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = Brush.Parse(color) },
                range
            }
        }
    };

    private Border CreateHandle(bool isMid)
    {
        var handle = new Border
        {
            Width = 88, Height = 42, CornerRadius = new CornerRadius(5),
            Background = Brush.Parse(isMid ? "#816138" : "#285B78"), BorderBrush = Brush.Parse("#FFF0D6"),
            BorderThickness = new Thickness(2), Focusable = true,
            Cursor = new Cursor(StandardCursorType.SizeWestEast),
            Child = new TextBlock
            {
                Text = isMid ? "↔  Old" : "↔  Late", FontSize = 17, FontWeight = FontWeight.Bold, Foreground = Brush.Parse("#FFFFFF"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        bool dragging = false;
        double grabOffset = 0;
        double boundaryOffset = 0;
        void RefreshHandle() => handle.Background = Brush.Parse(handle.IsFocused || handle.IsPointerOver
            ? isMid ? "#A17B47" : "#3D789E" : isMid ? "#816138" : "#285B78");
        handle.GotFocus += (_, _) => RefreshHandle();
        handle.LostFocus += (_, _) => RefreshHandle();
        handle.PointerEntered += (_, _) => RefreshHandle();
        handle.PointerExited += (_, _) => RefreshHandle();
        handle.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed) return;
            handle.Focus();
            double visualCenter = Canvas.GetLeft(handle) + handle.Width / 2;
            grabOffset = e.GetPosition(_axis).X - visualCenter;
            // Preserve the boundary-to-handle offset when the handle is clamped
            // against an edge, so grabbing it never changes the selected year.
            boundaryOffset = YearX(isMid ? MidStart : LateStart) - visualCenter;
            dragging = true;
            e.Pointer.Capture(handle);
            e.Handled = true;
        };
        handle.PointerMoved += (_, e) =>
        {
            if (!dragging || AxisWidth <= 0) return;
            double fraction = Math.Clamp((e.GetPosition(_axis).X - grabOffset + boundaryOffset - Inset) / AxisWidth, 0, 1);
            SetBoundary(isMid, FirstYear + (int)Math.Round(fraction * (LastYear - FirstYear)));
            e.Handled = true;
        };
        handle.PointerReleased += (_, e) =>
        {
            if (!dragging) return;
            dragging = false;
            e.Pointer.Capture(null);
            e.Handled = true;
        };
        handle.PointerCaptureLost += (_, _) => dragging = false;
        handle.KeyDown += (_, e) =>
        {
            int direction = e.Key switch { Key.Left or Key.Down => -1, Key.Right or Key.Up => 1, _ => 0 };
            if (direction == 0) return;
            int step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
            SetBoundary(isMid, (isMid ? MidStart : LateStart) + direction * step);
            e.Handled = true;
        };
        return handle;
    }

    private double AxisWidth => Math.Max(0, _axis.Bounds.Width - 2 * Inset);
    private double YearX(int year) => Inset + (year - FirstYear) * AxisWidth / (LastYear - FirstYear);
    private double ContainedLeft(double center, double width) => Math.Clamp(center - width / 2, 0, Math.Max(0, _axis.Bounds.Width - width));

    private void SetBoundary(bool isMid, int year)
    {
        int mid = isMid ? Math.Clamp(year, FirstYear + 1, LateStart - 1) : MidStart;
        int late = isMid ? LateStart : Math.Clamp(year, MidStart + 1, LastYear);
        if (mid == MidStart && late == LateStart) return;
        MidStart = mid;
        LateStart = late;
        UpdateCaptions();
        ArrangeTimeline();
        BoundariesChanged?.Invoke(MidStart, LateStart);
    }

    private void UpdateCaptions()
    {
        _oldRange.Text = $"Until {MidStart - 1}";
        _midRange.Text = $"{MidStart}–{LateStart - 1}";
        _lateRange.Text = $"From {LateStart}";
        _oldRange.Foreground = Brush.Parse("#705632");
        _midRange.Foreground = _mid.Background;
        _lateRange.Foreground = _late.Background;
        DescribeHandle(_midHandle, $"Old era ends in {MidStart - 1}. Mid begins in {MidStart}.");
        DescribeHandle(_lateHandle, $"Late era begins in {LateStart}. Mid ends in {LateStart - 1}.");
    }

    private static void DescribeHandle(Control handle, string caption)
    {
        AutomationProperties.SetName(handle, caption);
        AutomationProperties.SetHelpText(handle, "Use arrow keys to change one year, or Shift and arrow keys for ten years.");
        ToolTip.SetTip(handle, caption);
    }

    private void ArrangeTimeline()
    {
        double mid = YearX(MidStart), late = YearX(LateStart), end = YearX(LastYear);
        Place(_old, Inset, 48, mid - Inset);
        Place(_mid, mid, 48, late - mid);
        Place(_late, late, 48, end - late);
        Place(_midHandle, ContainedLeft(mid, _midHandle.Width), 6);
        Place(_lateHandle, ContainedLeft(late, _lateHandle.Width), 66);
        foreach (var (year, label, tick) in _ticks)
        {
            // Hide intermediate ticks on compact layouts rather than collide with endpoints.
            bool visible = year == FirstYear || year == LastYear ||
                (AxisWidth >= 440 || (AxisWidth >= 240 && year == 1950));
            label.IsVisible = tick.IsVisible = visible;
            Place(tick, YearX(year), 118);
            Place(label, ContainedLeft(YearX(year), label.Width), 128);
        }
    }

    private static void Place(Control control, double x, double y, double? width = null)
    {
        Canvas.SetLeft(control, x);
        Canvas.SetTop(control, y);
        if (width.HasValue) control.Width = Math.Max(0, width.Value);
    }
}
