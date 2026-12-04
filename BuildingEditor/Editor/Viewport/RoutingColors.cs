using System.Numerics;
using Avalonia.Media;

namespace WorldOverhaul.BuildingEditor.Viewport;

// The native guides and their sidebar key use the same sRGB swatches.
internal static class RoutingColors
{
    internal static readonly Color Road = Color.FromRgb(68, 65, 62);
    internal static readonly Color CentreMark = Color.FromRgb(232, 222, 202);
    internal static readonly Color Approach = Color.FromRgb(206, 121, 98);
    internal static readonly Color OtherLane = Color.FromRgb(153, 149, 142);
    internal static readonly Color Vehicle = Color.FromRgb(255, 186, 46);
    internal static readonly Color Entrance = Color.FromRgb(82, 255, 128);
    internal static readonly Color Exit = Color.FromRgb(217, 143, 255);
    internal static readonly Color IncomingLane = Color.FromRgb(227, 70, 67);
    internal static readonly Color OutgoingLane = Color.FromRgb(71, 200, 117);

    internal static Vector4 Guide(Color color, float opacity = 1) =>
        new(color.R / 255f, color.G / 255f, color.B / 255f, opacity);
}
