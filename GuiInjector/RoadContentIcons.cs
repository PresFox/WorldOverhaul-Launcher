using Avalonia.Controls;
using Avalonia.Media;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace WorldOverhaul.Injector;

internal static class RoadContentIcons
{
    // All layers share a 24-pixel canvas, so small details keep their proportions.
    // Filled vector shapes stay sharp without depending on an installed icon font.
    private static readonly Dictionary<string, (string Shape, string Colour)[]> Symbols = new()
    {
        ["Barriers"] = new[]
        {
            ("M5 12 H8 V21 H10 V23 H2 V21 H5 Z M16 12 H19 V21 H22 V23 H14 V21 H16 Z", "#526675"),
            ("M1 4 H23 V14 H1 Z", "#A33D32"),
            ("M2 5 H22 V13 H2 Z", "#FFF9EC"),
            ("M2 5 H6 L2 9 Z M10 5 H15 L7 13 H2 Z M19 5 H22 V7 L16 13 H11 Z M22 11 V13 H20 Z", "#DC5140")
        },
        ["Street furniture"] = new[]
        {
            ("M5 5 H7 V22 H4 V16 H2 V14 H5 Z M17 5 H19 V14 H22 V16 H20 V22 H17 Z", "#485E68"),
            ("M2 4 H22 V8 H2 Z M2 9 H22 V13 H2 Z M1 14 H23 V18 H1 Z", "#AE703A"),
            ("M3 4 H21 V5.5 H3 Z M3 9 H21 V10.5 H3 Z M2 14 H22 V15.5 H2 Z", "#E5AF6B")
        },
        ["Lights"] = new[]
        {
            ("M12 1 C1 1 1 11 6 15 L8 18 H16 L18 15 C23 11 23 1 12 1 Z", "#C98A12"),
            ("M12 2.5 C3 2.5 3 10 7.5 14 L9 17 H15 L16.5 14 C21 10 21 2.5 12 2.5 Z", "#FFD453"),
            ("M6 9 C5 5 8 3.5 11 3.5 V5.5 C9 5.5 8 7 8 9 Z", "#FFF4B5"),
            ("M8 11 L10 10 L12 13 L14 10 L16 11 L13 15 V18 H11 V15 Z", "#BA8422"),
            ("M8 18 H16 V21 L14 23 H10 L8 21 Z", "#586D7C"),
            ("M8 19 H16 V20 H8 Z", "#BECED8")
        },
        ["Trees"] = new[]
        {
            ("M10 12 H14 V23 H10 Z M12 17 L6 12 L8 10 L13 15 Z M12 15 L17 10 L19 12 L13 18 Z", "#956139"),
            ("M6 17 C0 17 0 9 5 8 C3 2 10 0 13 3 C18 0 23 4 21 9 C26 13 21 19 17 17 C14 20 9 19 6 17 Z", "#2C8B50"),
            ("M5 10 C4 5 8 3 11 5 C13 2 18 3 18 7 C22 7 22 12 18 13 C15 15 12 13 11 11 C9 14 5 13 5 10 Z", "#67B85A")
        },
        ["Poles"] = new[]
        {
            ("M4 2 H7 V21 H10 V23 H1 V21 H4 Z", "#526675"),
            ("M6 4 H22 V6 H6 Z M6 14 L19 5 L20 6 L7 16 Z", "#8198A6"),
            ("M16 5 H18 V10 H16 Z M21 5 H23 V10 H21 Z", "#B77922"),
            ("M15 7 H19 V8 H15 Z M20 7 H24 V8 H20 Z", "#E9BA60"),
            ("M11 10 H24 V12 H11 Z M12 16 H24 V17.5 H12 Z", "#247FA4")
        }
    };

    internal static Control Icon(string kind, bool disabled = false)
    {
        var canvas = new Canvas { Width = 24, Height = 24, IsHitTestVisible = false };
        int index = 0;
        foreach (var (shape, colour) in Symbols[kind])
            canvas.Children.Add(new ShapePath
            {
                Data = Geometry.Parse(shape),
                Fill = Brush.Parse(disabled ? (++index % 2 == 0 ? "#ADB5BA" : "#8B969D") : colour)
            });
        return new Viewbox { Width = 21, Height = 21, Child = canvas, IsHitTestVisible = false };
    }
}
