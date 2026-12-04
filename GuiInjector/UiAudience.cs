using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Media;
using System.Runtime.CompilerServices;

namespace WorldOverhaul.Injector;

internal enum LauncherMode { Player = 0, ContentEditor = 1, ContentCreator = 2 }

// Audience tags identify the control's assigned tier independently of the selected mode.
internal sealed class UiAudience : AvaloniaObject
{
    public static readonly AttachedProperty<LauncherMode?> MinimumModeProperty =
        AvaloniaProperty.RegisterAttached<UiAudience, Control, LauncherMode?>("MinimumMode");
    private static readonly ConditionalWeakTable<Control, Outline> outlines = new();
    private static readonly IBrush[] tierBrushes = [Brush.Parse("#397746"), Brush.Parse("#AA7900"), Brush.Parse("#256CAC")];
    internal static LauncherMode CurrentMode { get; private set; } = LauncherMode.Player;

    static UiAudience() => MinimumModeProperty.Changed.AddClassHandler<Control>((control, _) => ApplyOutline(control));
    public static LauncherMode? GetMinimumMode(Control control) => control.GetValue(MinimumModeProperty);
    public static void SetMinimumMode(Control control, LauncherMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        control.SetValue(MinimumModeProperty, mode);
    }
    internal static void SetCurrentMode(LauncherMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        CurrentMode = mode;
    }

    private static void ApplyOutline(Control control)
    {
        if (outlines.TryGetValue(control, out var existing))
        {
            existing.Dispose();
            outlines.Remove(control);
        }

        if (GetMinimumMode(control) is not { } mode || !Enum.IsDefined(mode) || control is not (Border or TemplatedControl))
        {
            control.Classes.Remove("audienceOutline");
            return;
        }
        var brush = control.SetValue(Border.BorderBrushProperty, tierBrushes[(int)mode], BindingPriority.Animation);
        var thickness = control.SetValue(Border.BorderThicknessProperty, new Thickness(2), BindingPriority.Animation);
        outlines.Add(control, new Outline(brush, thickness));
        control.Classes.Add("audienceOutline");
    }

    private sealed record Outline(IDisposable? Brush, IDisposable? Thickness)
    {
        internal void Dispose()
        {
            Brush?.Dispose();
            Thickness?.Dispose();
        }
    }
}
