using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

// A small lane-context view using the existing road surface renderer. Authored
// preview_top assets are optional; absence never prevents positioning or saving.
internal sealed class LaneLightPlacementStrip : Border, IDisposable
{
    private readonly RoadLayoutDraft layout;
    private readonly RoadLane lane;
    internal const double PixelsPerMetre = 20;
    // Never stretch the bitmap: one bitmap pixel is one logical UI pixel.
    private readonly Image image = new() { Stretch = Stretch.None, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
    private RoadLayoutRenderer renderer = new();
    private RoadLight? light;
    private string topPreview = "";
    private Bitmap? bitmap;
    private bool disposed;
    internal double MarkerAcross => light == null ? double.NaN : layout.LightCenter(light);
    internal bool HasTopPreview { get; private set; }
    internal double PresetAcross(double fraction) => renderer.LanePresetAcross(lane.Width, fraction);

    internal LaneLightPlacementStrip(RoadLayoutDraft layout, RoadLane lane)
    {
        this.layout = layout; this.lane = lane;
        Name = "LaneLightStrip"; Height = RoadLayoutRenderer.LanePlacementHeight(layout, lane, PixelsPerMetre) + 2; MinWidth = 260;
        BorderThickness = new(1); BorderBrush = Brush.Parse("#B9B39D");
        CornerRadius = new(3); ClipToBounds = true; Child = image;
        SizeChanged += (_, _) => Draw();
    }

    internal void SetLight(RoadLight? value, RoadContentEntry? entry, bool reloadAssets = false)
    {
        light = value;
        if (reloadAssets) { renderer.Dispose(); renderer = new(); }
        topPreview = "";
        if (entry != null)
        {
            JsonObject? data = entry.Data["era"] is JsonObject eras
                ? eras[layout.Catalogue.ViewingEra] as JsonObject ?? eras["default"] as JsonObject
                : entry.Data;
            try
            {
                if (data?["preview_top"] is JsonValue asset && asset.TryGetValue<string>(out var relative) && !string.IsNullOrWhiteSpace(relative))
                    topPreview = Configuration.Within(entry.Folder, relative);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException) { topPreview = ""; }
        }
        Draw();
    }

    private void Draw()
    {
        if (disposed) return;
        Height = RoadLayoutRenderer.LanePlacementHeight(layout, lane, PixelsPerMetre) + BorderThickness.Top + BorderThickness.Bottom;
        byte[] png = renderer.LanePlacement(layout, lane, light, topPreview,
            Math.Max(258, (int)(Bounds.Width - BorderThickness.Left - BorderThickness.Right)), PixelsPerMetre, out bool top);
        var next = new Bitmap(new MemoryStream(png));
        image.Source = next; bitmap?.Dispose(); bitmap = next; HasTopPreview = top;
        ToolTip.SetTip(this, light == null ? "Select a light to position on this lane."
            : top ? "The blue outline marks the pole base (a dot on older previews). Use the arrows to move it across the lane."
            : "The blue dot marks the pole base. A top preview will appear here when available.");
    }

    public void Dispose()
    {
        disposed = true; image.Source = null; bitmap?.Dispose(); bitmap = null; renderer.Dispose();
    }
}
