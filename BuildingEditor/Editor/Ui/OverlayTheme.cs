using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>Shared glass controls for native previews and the building viewport.</summary>
internal static class OverlayTheme
{
    internal static readonly IBrush Fill = Brush.Parse("#1CF2F4F6");
    internal static readonly IBrush Edge = Brush.Parse("#37F0F3F6");
    static readonly IBrush Hover = Brush.Parse("#5AD2DBE4");
    static readonly IBrush Down = Brush.Parse("#87D2DBE4");
    static readonly IBrush FocusEdge = Brush.Parse("#DCEAF0F6");
    static readonly IBrush SelectedEdge = Brush.Parse("#DCE0E8F0");
    static readonly IBrush Dim = Brush.Parse("#85FFFFFF");
    static readonly IBrush Selected = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = new GradientStops
        {
            new(Color.Parse("#B9E0E6EC"), 0), new(Color.Parse("#AF828D98"), .48), new(Color.Parse("#CD48535E"), 1),
        },
    };

    internal static Border GlassPanel(string name, Control content)
    {
        var glass = new Border
        {
            Name = name, Child = content, Margin = new Thickness(4), Padding = new Thickness(9, 6),
            Cursor = new Cursor(StandardCursorType.Arrow),
        };
        Surface(glass);
        Avalonia.Controls.Documents.TextElement.SetForeground(glass, Brushes.White);
        glass.Styles.Add(new Style(s => s.OfType<Button>().Class("viewer-glass-button"))
        {
            Setters = { new Setter(TemplatedControl.BackgroundProperty, Fill), new Setter(TemplatedControl.BorderBrushProperty, Edge) },
        });
        glass.Styles.Add(new Style(s => s.OfType<Button>().Class("viewer-glass-button").Class("selected"))
        {
            Setters = { new Setter(TemplatedControl.BackgroundProperty, Selected), new Setter(TemplatedControl.BorderBrushProperty, SelectedEdge) },
        });
        foreach (var (state, brush) in new[] { (":pointerover", Hover), (":pressed", Down) })
            glass.Styles.Add(new Style(s => s.OfType<Button>().Class("viewer-glass-button").Class(state)
                .Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
            {
                Setters = { new Setter(ContentPresenter.BackgroundProperty, brush),
                    new Setter(ContentPresenter.BorderBrushProperty, FocusEdge),
                    new Setter(ContentPresenter.ForegroundProperty, Brushes.White) },
            });
        return glass;
    }

    internal static Button OverlayButton(string name, string label) => new()
    {
        Name = name, Content = label, Foreground = Brushes.White, Classes = { "viewer-glass-button" },
        Padding = new Thickness(9, 5), Margin = new Thickness(1), FontSize = 12,
        FontWeight = FontWeight.SemiBold, CornerRadius = new CornerRadius(6),
        BorderThickness = new Thickness(1), Cursor = new Cursor(StandardCursorType.Hand), MinHeight = 32,
    };

    internal static StackPanel Group(string label) => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center,
        Children = { new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeight.Medium,
            Opacity = .85, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) } },
    };

    static void Surface(Border card)
    {
        card.Background = Brush.Parse("#AA000000");
        card.BorderBrush = Brush.Parse("#A5ECEFF2");
        card.BorderThickness = new Thickness(1);
        card.CornerRadius = new CornerRadius(10);
        card.BoxShadow = BoxShadows.Parse("0 2 5 0 #500D1013");
    }

    // The building tools also use Fluent toggles, numeric fields and a snap checkbox.
    public static void Apply(Border card)
    {
        Surface(card);
        var r = card.Resources;
        void State(string prefix, string suffix, IBrush fill, IBrush edge, IBrush text)
        {
            r[prefix + "Background" + suffix] = fill;
            r[prefix + "BorderBrush" + suffix] = edge;
            r[prefix + "Foreground" + suffix] = text;
            if (prefix == "ComboBox") r["ComboBoxDropDownGlyphForeground" + suffix] = text;
        }

        foreach (var prefix in new[] { "Button", "ToggleButton", "ComboBox", "TextControl" })
        {
            State(prefix, "", Fill, Edge, Brushes.White);
            State(prefix, "PointerOver", Hover, FocusEdge, Brushes.White);
            State(prefix, "Pressed", Down, FocusEdge, Brushes.White);
            State(prefix, "Focused", Fill, FocusEdge, Brushes.White);
            State(prefix, "Disabled", Fill, Edge, Dim);
        }
        State("ToggleButton", "Checked", Selected, SelectedEdge, Brushes.White);
        State("ToggleButton", "CheckedPointerOver", Selected, Brushes.White, Brushes.White);
        State("ToggleButton", "CheckedPressed", Down, FocusEdge, Brushes.White);
        State("ToggleButton", "CheckedDisabled", Hover, Edge, Dim);

        foreach (var state in new[] { "", "PointerOver", "Pressed", "Disabled" })
        {
            var text = state == "Disabled" ? Dim : Brushes.White;
            r["CheckBoxForegroundUnchecked" + state] = text;
            r["CheckBoxForegroundChecked" + state] = text;
            r["CheckBoxCheckBackgroundFillUnchecked" + state] = state == "" ? Fill : Hover;
            r["CheckBoxCheckBackgroundStrokeUnchecked" + state] = state == "" ? SelectedEdge : text;
            r["CheckBoxCheckBackgroundFillChecked" + state] = Selected;
            r["CheckBoxCheckBackgroundStrokeChecked" + state] = text;
            r["CheckBoxCheckGlyphForegroundChecked" + state] = text;
        }
        r["ComboBoxDropDownBackground"] = Brush.Parse("#ED191E22");
        r["ComboBoxDropDownBorderBrush"] = SelectedEdge;
        r["ComboBoxDropDownForeground"] = Brushes.White;
        r["ComboBoxItemForeground"] = Brushes.White;
        r["ComboBoxItemForegroundSelected"] = Brushes.White;
        r["ComboBoxItemBackgroundPointerOver"] = Hover;
        r["ComboBoxItemBackgroundSelected"] = Down;
        r["ComboBoxItemBackgroundSelectedPointerOver"] = Down;
        r["SliderThumbBackground"] = Brush.Parse("#E9EEF2");
        r["SliderThumbBackgroundPointerOver"] = Brushes.White;
        r["SliderThumbBackgroundPressed"] = Brush.Parse("#BCC8D4");
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            r["SliderTrackValueFill" + state] = Brush.Parse("#D2DAE3");
            r["SliderTrackFill" + state] = Brush.Parse("#961E2227");
        }
    }
}
