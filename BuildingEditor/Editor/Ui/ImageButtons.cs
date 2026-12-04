using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>
/// Builds the tool bar's image buttons (the Menu button, the six mode toggles, Undo and Redo).
/// Each is a transparent <see cref="Button"/> or <see cref="ToggleButton"/> whose whole face is a
/// PNG loaded from <c>assets/icons/topbar</c>, with a border overlay that paints the hover /
/// pressed / checked states over the image. The Fluent control theme would otherwise draw its own
/// grey background and border behind the image, so those state brushes are shadowed to transparent
/// in the control's own <see cref="Control.Resources"/> (the same technique
/// <see cref="OverlayTheme"/> uses on the floating cards).
/// </summary>
internal static class ImageButtons
{
    static readonly IBrush Hover = Brush.Parse("#33FFFFFF");
    static readonly IBrush Pressed = Brush.Parse("#22000000");
    static readonly IBrush Checked = Brush.Parse("#669C352A");       // EditorTheme.Accent at 40 % (UI-R13b)
    static readonly IBrush CheckedHover = Brush.Parse("#80B34334");  // EditorTheme.AccentHover at 50 %, checked + hover
    static readonly IBrush CheckedBorder = EditorTheme.Accent;

    /// <summary>An image button: a transparent <see cref="Button"/> showing <paramref name="asset"/>
    /// at <paramref name="height"/> tall, with the given tooltip and click action. With
    /// <paramref name="width"/> given, the image fills exactly that width instead of taking its own
    /// aspect-derived width, so a row of buttons whose PNGs differ in aspect ratio can share one
    /// uniform box.</summary>
    public static Button Button(string name, string asset, string? tooltip, double height, Action onClick, double? width = null)
    {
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
        ClearFluentBackgrounds(button, toggle: false);
        button.Content = BuildContent(name + "Overlay", asset, height, width);
        if (tooltip is { Length: > 0 }) ToolTip.SetTip(button, tooltip);
        button.Click += (_, _) => onClick();
        Wire(button, (Border)((Grid)button.Content).Children[1], isToggle: false);
        return button;
    }

    /// <summary>An image toggle: like <see cref="Button"/>, but a <see cref="ToggleButton"/> whose
    /// checked state paints the palette's active colours over the image.</summary>
    public static ToggleButton Toggle(string name, string asset, string? tooltip, double height, Action onClick, double? width = null)
    {
        var toggle = new ToggleButton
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
        ClearFluentBackgrounds(toggle, toggle: true);
        toggle.Content = BuildContent(name + "Overlay", asset, height, width);
        if (tooltip is { Length: > 0 }) ToolTip.SetTip(toggle, tooltip);
        toggle.Click += (_, _) => onClick();
        Wire(toggle, (Border)((Grid)toggle.Content).Children[1], isToggle: true);
        return toggle;
    }

    /// <summary>The image, fixed at <paramref name="height"/> tall. With <paramref name="width"/>
    /// given, the image is exactly <paramref name="width"/> x <paramref name="height"/> with
    /// <see cref="Stretch.Fill"/> (a uniform box, since the button face is painted inside the PNG);
    /// otherwise the width comes from the image's own aspect ratio with <see cref="Stretch.Uniform"/>.
    /// The state overlay stretches to cover the whole face either way.</summary>
    static Grid BuildContent(string overlayName, string asset, double height, double? width = null)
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
    static void ClearFluentBackgrounds(Control control, bool toggle)
    {
        var resources = control.Resources;
        string prefix = toggle ? "ToggleButton" : "Button";
        string[] suffixes = ["", "PointerOver", "Pressed", "Disabled", "Checked", "CheckedPointerOver", "CheckedPressed", "CheckedDisabled"];
        foreach (string suffix in suffixes)
        {
            resources[$"{prefix}Background{suffix}"] = Brushes.Transparent;
            resources[$"{prefix}BorderBrush{suffix}"] = Brushes.Transparent;
        }
    }

    /// <summary>Tracks hover / press / checked and paints the overlay accordingly. Checked wins over
    /// pressed, and a checked-and-hovered toggle gets its own lighter accent tint rather than
    /// falling back to the plain hover look.</summary>
    static void Wire(Control control, Border overlay, bool isToggle)
    {
        bool over = false;
        bool pressed = false;
        bool isChecked = false;

        void Apply()
        {
            if (isChecked && over)
            {
                overlay.Background = CheckedHover;
                overlay.BorderBrush = CheckedBorder;
            }
            else if (isChecked)
            {
                overlay.Background = Checked;
                overlay.BorderBrush = CheckedBorder;
            }
            else if (pressed)
            {
                overlay.Background = Pressed;
                overlay.BorderBrush = Brushes.Transparent;
            }
            else if (over)
            {
                overlay.Background = Hover;
                overlay.BorderBrush = Brushes.Transparent;
            }
            else
            {
                overlay.Background = Brushes.Transparent;
                overlay.BorderBrush = Brushes.Transparent;
            }
        }

        control.PointerEntered += (_, _) => { over = true; Apply(); };
        control.PointerExited += (_, _) => { over = false; Apply(); };
        control.PointerPressed += (_, _) => { pressed = true; Apply(); };
        control.PointerReleased += (_, _) => { pressed = false; Apply(); };
        if (isToggle)
        {
            var toggle = (ToggleButton)control;
            toggle.IsCheckedChanged += (_, _) => { isChecked = toggle.IsChecked == true; Apply(); };
            isChecked = toggle.IsChecked == true;
        }
        Apply();
    }
}
