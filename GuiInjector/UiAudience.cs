using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using System.Runtime.CompilerServices;

namespace WorldOverhaul.Injector;

internal enum LauncherMode { Player = 0, ContentEditor = 1, ContentCreator = 2 }

internal sealed class UiAudience : AvaloniaObject
{
    public static readonly AttachedProperty<LauncherMode?> MinimumModeProperty =
        AvaloniaProperty.RegisterAttached<UiAudience, Control, LauncherMode?>("MinimumMode");
    private static readonly ConditionalWeakTable<Control, VisibilityGate> gates = new();
    internal static LauncherMode CurrentMode { get; private set; } = LauncherMode.Player;
    internal static event Action? ModeChanged;

    static UiAudience() => MinimumModeProperty.Changed.AddClassHandler<Control>((control, _) =>
    {
        if (GetMinimumMode(control) is { } minimum)
            gates.GetValue(control, static _ => new VisibilityGate()).Apply(control, minimum);
        else if (gates.TryGetValue(control, out var gate))
        {
            gates.Remove(control);
            gate.Clear();
        }
    });
    public static LauncherMode? GetMinimumMode(Control control) => control.GetValue(MinimumModeProperty);
    public static void SetMinimumMode(Control control, LauncherMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        control.SetValue(MinimumModeProperty, mode);
    }
    internal static void SetCurrentMode(LauncherMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        if (CurrentMode == mode) return;
        CurrentMode = mode;
        foreach (var (control, gate) in gates)
            if (GetMinimumMode(control) is { } minimum) gate.Apply(control, minimum);
        ModeChanged?.Invoke();
    }

    private sealed class VisibilityGate
    {
        private IDisposable? hidden;

        internal void Apply(Control control, LauncherMode minimum)
        {
            // Overlay the control's own visibility so local values and bindings survive mode changes.
            if (CurrentMode < minimum)
                hidden ??= control.SetValue(Visual.IsVisibleProperty, false, BindingPriority.Animation);
            else
                Clear();
        }

        internal void Clear()
        {
            hidden?.Dispose();
            hidden = null;
        }
    }
}
