using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace WorldOverhaul.Injector;

// Keep the picker as the modal owner, while the editor fills the launcher's client area.
internal class CatalogueEditorWindow : Window
{
    Window? host;
    Action? restoreHostTitle;
    bool queued, fitting;

    internal CatalogueEditorWindow()
    {
        Width = 1000; Height = 740; MinWidth = 780; MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == OwnerProperty && Owner is Window owner)
            FitToOwner(owner);
    }

    protected override void OnOpened(EventArgs e)
    {
        if (Owner is Window owner) FitToOwner(owner);
        base.OnOpened(e);
    }

    void FitToOwner(Window owner)
    {
        while (owner is not MainWindow && owner.Owner is Window parent) owner = parent;
        if (host != owner)
        {
            Detach();
            host = owner;
            restoreHostTitle = ShowEditorTitle(host, Title);
            WindowStartupLocation = WindowStartupLocation.Manual;
            SystemDecorations = SystemDecorations.None;
            ShowInTaskbar = false;
            CanResize = false;
            MinWidth = MinHeight = 0;
            host.SizeChanged += BoundsChanged;
            host.PositionChanged += BoundsChanged;
            host.ScalingChanged += BoundsChanged;
            ScalingChanged += BoundsChanged;
        }
        Fit();
    }

    void BoundsChanged(object? sender, EventArgs e)
    {
        if (queued) return;
        queued = true;
        Dispatcher.UIThread.Post(() => { queued = false; Fit(); }, DispatcherPriority.Loaded);
    }

    void Fit()
    {
        if (fitting || host == null || !host.IsVisible || host.WindowState == WindowState.Minimized) return;
        var size = host.ClientSize;
        if (size.Width <= 0 || size.Height <= 0) return;
        fitting = true;
        try
        {
            var origin = host.PointToScreen(new Point(0, 0));
            var far = host.PointToScreen(new Point(size.Width, size.Height));
            if (Position != origin) Position = origin;
            // The owner and editor can receive their DPI changes in different turns.
            Width = (far.X - origin.X) / RenderScaling;
            Height = (far.Y - origin.Y) / RenderScaling;
        }
        finally { fitting = false; }
    }

    void Detach()
    {
        if (host == null) return;
        host.SizeChanged -= BoundsChanged;
        host.PositionChanged -= BoundsChanged;
        host.ScalingChanged -= BoundsChanged;
        ScalingChanged -= BoundsChanged;
        restoreHostTitle?.Invoke();
        restoreHostTitle = null;
        host = null;
    }

    // Both inline and borderless editors use the title bar that remains visible.
    internal static Action? ShowEditorTitle(Window host, string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var previous = host.Title;
        host.SetCurrentValue(TitleProperty, title);
        return () =>
        {
            if (host.Title == title) host.SetCurrentValue(TitleProperty, previous);
        };
    }

    protected override void OnClosed(EventArgs e)
    {
        Detach();
        base.OnClosed(e);
    }
}
