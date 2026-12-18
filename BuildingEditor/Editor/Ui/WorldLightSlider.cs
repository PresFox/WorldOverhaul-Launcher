using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SliderTrack = Avalonia.Controls.Primitives.Track;

namespace WorldOverhaul.BuildingEditor.Ui;

internal sealed class WorldLightSlider : Slider
{
    const double Knob = 24, TrackHeight = 16;
    readonly string _style;
    readonly Bitmap? _track, _fill, _frame, _normal, _hover, _pressed;
    IBrush _hue = Brushes.Red;

    static readonly IBrush TrackColor = Brush.Parse("#8C8472"), FillColor = Brush.Parse("#E0A030");
    static readonly IBrush Rainbow = new LinearGradientBrush
    {
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops = new GradientStops
        {
            new(Colors.Red, 0), new(Colors.Yellow, 1d / 6), new(Colors.Lime, 2d / 6),
            new(Colors.Cyan, .5), new(Colors.Blue, 4d / 6), new(Colors.Magenta, 5d / 6), new(Colors.Red, 1)
        }
    };
    static readonly IBrush WhiteFade = new LinearGradientBrush
    {
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops = new GradientStops { new(Colors.White, 0), new(Colors.Transparent, 1) }
    };

    // Keep Avalonia's slider hit targets, drag handling, keyboard and accessibility.
    // Only the artwork is painted here, in the same order as worldLight's lamp_controls.cpp.
    static readonly FuncControlTemplate<TemplatedControl> ClearPart = new((_, _) =>
        new Border { Background = Brushes.Transparent });
    static readonly FuncControlTemplate<Slider> SliderTemplate = new((slider, scope) =>
    {
        Button Part() => new() { Template = ClearPart, Focusable = false, MinWidth = 0, MinHeight = 0 };
        var track = new SliderTrack
        {
            Orientation = Orientation.Horizontal,
            [!SliderTrack.MinimumProperty] = slider[!MinimumProperty],
            [!SliderTrack.MaximumProperty] = slider[!MaximumProperty],
            [!SliderTrack.ValueProperty] = slider[!ValueProperty],
            DecreaseButton = Part(), IncreaseButton = Part(),
            Thumb = new Thumb { Template = ClearPart, Width = Knob, Height = Knob }
        };
        scope.Register("PART_Track", track);
        scope.Register("PART_DecreaseButton", track.DecreaseButton);
        scope.Register("PART_IncreaseButton", track.IncreaseButton);
        return track;
    });

    static WorldLightSlider() => AffectsRender<WorldLightSlider>(ValueProperty, MinimumProperty, MaximumProperty,
        IsPointerOverProperty, IsKeyboardFocusWithinProperty, IsEffectivelyEnabledProperty);

    internal WorldLightSlider(WorldLightIcons icons, string style = "normal")
    {
        _style = style;
        _track = icons.Picture(style == "normal" ? "slider_track" : "slider_track_" + style);
        _fill = icons.Picture("slider_fill");
        _frame = icons.Picture("slider_frame");
        _normal = icons.Picture("slider_thumb_normal");
        _hover = icons.Picture("slider_thumb_hover") ?? _normal;
        _pressed = icons.Picture("slider_thumb_pressed") ?? _normal;
        Height = 28;
        MinWidth = Knob + 1;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        IsSnapToTickEnabled = true;
        TickFrequency = 1;
        Template = SliderTemplate;
        AddHandler(PointerPressedEvent, (_, _) => InvalidateVisual(), handledEventsToo: true);
        AddHandler(PointerReleasedEvent, (_, _) => InvalidateVisual(), handledEventsToo: true);
        PointerCaptureLost += (_, _) => InvalidateVisual();
    }

    internal void SetHue(Color color)
    {
        _hue = new SolidColorBrush(color);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        using var opacity = context.PushOpacity(IsEffectivelyEnabled ? 1 : .45);
        var track = new Rect(0, (Bounds.Height - TrackHeight) / 2, Bounds.Width, TrackHeight);
        var share = Maximum > Minimum ? Math.Clamp((Value - Minimum) / (Maximum - Minimum), 0, 1) : 0;
        var x = (Bounds.Width - Knob) * share;
        if (_style == "white") context.DrawRectangle(_hue, null, track);
        if (_track != null) context.DrawImage(_track, track);
        else context.DrawRectangle(_style switch { "white" => WhiteFade, "hue" => Rainbow, _ => TrackColor }, null, track);
        if (_style == "normal")
        {
            var filled = track.WithWidth(x + Knob / 2);
            if (_fill != null) context.DrawImage(_fill, filled);
            else context.DrawRectangle(FillColor, null, filled);
        }
        if (_frame != null) context.DrawImage(_frame, track);
        else context.DrawRectangle(null, new Pen(EditorTheme.ButtonBorder), track);
        var knob = new Rect(x, (Bounds.Height - Knob) / 2, Knob, Knob);
        var icon = IsDragging ? _pressed : IsPointerOver || IsKeyboardFocusWithin ? _hover : _normal;
        if (icon != null) context.DrawImage(icon, knob);
        else context.DrawEllipse(IsDragging ? EditorTheme.ButtonPressed : EditorTheme.Button, new Pen(EditorTheme.Dark), knob);
    }
}
