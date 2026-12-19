using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>
/// The floating docks use the foreground and button states supplied by OverlayTheme.
/// Undo and Redo in the header retain their original full-colour faces.
/// </summary>
internal static class ImageButtons
{
    static readonly IBrush Hover = Brush.Parse("#33FFFFFF");
    static readonly IBrush Pressed = Brush.Parse("#22000000");
    static readonly Dictionary<string, Bitmap> Masks = new();

    public static Button Button(string name, string asset, string? tooltip, double height, Action onClick, double? width = null)
    {
        if (name == "MenuButton")
            return DockButton(new Button(), name, DockGlyph(asset, width, height), tooltip, height, onClick, width);

        var button = new Button
        {
            Name = name,
            Padding = new Thickness(0),
            MinWidth = 0,
            MinHeight = 0,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        ClearHeaderBackgrounds(button);
        button.Content = HeaderContent(name + "Overlay", asset, height, width);
        if (tooltip is { Length: > 0 }) ToolTip.SetTip(button, tooltip);
        button.Click += (_, _) => onClick();
        WireHeader(button, (Border)((Grid)button.Content).Children[1]);
        return button;
    }

    public static ToggleButton Toggle(string name, string asset, string? tooltip, double height, Action onClick, double? width = null) =>
        DockButton(new ToggleButton(), name, DockGlyph(asset, width, height), tooltip, height, onClick, width);

    internal static ToggleButton Terrain(Action select, double width, double height)
    {
        var mountains = new PathIcon
        {
            Width = 42, Height = 26, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Data = Avalonia.Media.Geometry.Parse("F0 M0,26 L16,0 L25,15 L30,9 L42,26 Z " +
                "M10,15 L16,5 L22,15 L18,13 L16,16 L14,13 Z " +
                "M35,4 A3.5,3.5 0 1 1 28,4 A3.5,3.5 0 1 1 35,4 Z"),
        };
        return DockButton(new ToggleButton(), "ModeTerrain", mountains, "Terrain mode", height, select, width);
    }

    static T DockButton<T>(T button, string name, PathIcon? glyph, string? tooltip, double height, Action onClick, double? width)
        where T : Button
    {
        button.Name = name;
        button.Width = width ?? height * 1.2;
        button.Height = height;
        button.MinWidth = button.MinHeight = 0;
        button.Padding = new Thickness(2);
        button.CornerRadius = new CornerRadius(6);
        button.BorderThickness = new Thickness(1);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.VerticalContentAlignment = VerticalAlignment.Stretch;
        string title = tooltip ?? name;
        if (title.EndsWith(" mode", StringComparison.Ordinal)) title = title[..^5];
        var face = new Grid { RowDefinitions = new RowDefinitions("*,12"), IsHitTestVisible = false };
        if (glyph != null) face.Children.Add(glyph);

        var caption = new Viewbox
        {
            StretchDirection = StretchDirection.DownOnly,
            Child = new TextBlock { Text = title, FontSize = 9.5, FontWeight = FontWeight.SemiBold },
        };
        Grid.SetRow(caption, 1);
        face.Children.Add(caption);
        button.Content = face;
        AutomationProperties.SetName(button, title);
        if (tooltip is { Length: > 0 }) ToolTip.SetTip(button, tooltip);
        button.Click += (_, _) => onClick();
        return button;
    }

    static PathIcon? DockGlyph(string asset, double? width, double height)
    {
        try
        {
            if (!Masks.TryGetValue(asset, out var mask)) Masks[asset] = mask = ReadMask(asset);
            double faceWidth = (width ?? height * 1.2) - 6;
            // A PathIcon inherits the presenter's current foreground, including its disabled state.
            var glyph = new PathIcon
            {
                Width = faceWidth, Height = height - 18,
                Data = new RectangleGeometry(new Rect(0, 0, faceWidth, height - 18)),
                OpacityMask = new ImageBrush(mask) { Stretch = Stretch.Uniform },
            };
            RenderOptions.SetBitmapInterpolationMode(glyph, BitmapInterpolationMode.HighQuality);
            return glyph;
        }
        catch (Exception ex)
        {
            EditorLog.Write($"Cannot load toolbar icon {asset}. {ex.Message}");
            return null;
        }
    }

    // The topbar PNGs have a six-pixel bevel and a baked caption in their last quarter.
    // Keep only the dark pictogram, with partial coverage at its antialiased edges.
    static unsafe Bitmap ReadMask(string asset)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://WorldOverhaul.BuildingEditor/assets/icons/{asset}"));
        using var source = new Bitmap(stream);
        const int inset = 6;
        int width = source.PixelSize.Width - 2 * inset;
        int height = source.PixelSize.Height * 3 / 4 - inset;
        var pixels = new byte[width * height * 4];
        fixed (byte* data = pixels)
        {
            source.CopyPixels(new PixelRect(inset, inset, width, height), (IntPtr)data, pixels.Length, width * 4);
            for (int i = 0; i < pixels.Length; i += 4)
            {
                int luma = (pixels[i] + 2 * pixels[i + 1] + pixels[i + 2]) / 4;
                byte ink = (byte)(Math.Clamp(180 - luma, 0, 100) * 255 / 100);
                pixels[i] = pixels[i + 1] = pixels[i + 2] = pixels[i + 3] = ink;
            }
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, (IntPtr)data,
                new PixelSize(width, height), new Vector(96, 96), width * 4);
        }
    }

    /// <summary>The image, fixed at <paramref name="height"/> tall. With <paramref name="width"/>
    /// given, the image is exactly <paramref name="width"/> x <paramref name="height"/> with
    /// <see cref="Stretch.Fill"/> (a uniform box, since the button face is painted inside the PNG);
    /// otherwise the width comes from the image's own aspect ratio with <see cref="Stretch.Uniform"/>.
    /// The state overlay stretches to cover the whole face either way.</summary>
    static Grid HeaderContent(string overlayName, string asset, double height, double? width = null)
    {
        var image = new Image { Height = height, IsHitTestVisible = false };
        if (width is { } fixedWidth)
        {
            image.Width = fixedWidth;
            image.Stretch = Stretch.Fill;
        }
        else
        {
            image.Stretch = Stretch.Uniform;
        }
        try
        {
            using var stream = AssetLoader.Open(new Uri($"avares://WorldOverhaul.BuildingEditor/assets/icons/{asset}"));
            var bitmap = new Bitmap(stream);
            if (width is null && bitmap.PixelSize.Width > 0 && bitmap.PixelSize.Height > 0)
                image.Width = height * bitmap.PixelSize.Width / (double)bitmap.PixelSize.Height;
            image.Source = bitmap;
        }
        catch (Exception) { /* the image is missing; the transparent button still works */ }

        var overlay = new Border
        {
            Name = overlayName,
            IsHitTestVisible = false,
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(2),
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
        };

        var grid = new Grid();
        grid.Children.Add(image);
        grid.Children.Add(overlay);
        return grid;
    }

    /// <summary>Shadows every Fluent state brush that paints behind the image to transparent, so only
    /// the PNG and the overlay show. The suffix set is a superset of the keys the theme actually
    /// reads; unknown keys are simply unused resources.</summary>
    static void ClearHeaderBackgrounds(Button control)
    {
        var resources = control.Resources;
        string[] suffixes = ["", "PointerOver", "Pressed", "Disabled"];
        foreach (string suffix in suffixes)
        {
            resources[$"ButtonBackground{suffix}"] = Brushes.Transparent;
            resources[$"ButtonBorderBrush{suffix}"] = Brushes.Transparent;
        }
    }

    static void WireHeader(Button control, Border overlay)
    {
        bool over = false;
        bool pressed = false;

        void Apply()
        {
            overlay.Background = pressed ? Pressed : over ? Hover : Brushes.Transparent;
        }

        control.PointerEntered += (_, _) => { over = true; Apply(); };
        control.PointerExited += (_, _) => { over = false; Apply(); };
        control.PointerPressed += (_, _) => { pressed = true; Apply(); };
        control.PointerReleased += (_, _) => { pressed = false; Apply(); };
        Apply();
    }
}
