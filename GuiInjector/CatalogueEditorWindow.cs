using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace WorldOverhaul.Injector;

// The active modal owns the visible title bar, including its native close button.
// Its client still lines up with the launcher even when a smaller picker opened it.
internal class CatalogueEditorWindow : Window
{
    Window? host;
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
            WindowStartupLocation = WindowStartupLocation.Manual;
            ShowInTaskbar = false;
            CanResize = host.CanResize;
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
            // Position is the frame origin; PointToScreen(0,0) is below its caption.
            // Use this window's actual frame inset at its current monitor scaling.
            var target = host.Position;
            if (IsVisible)
            {
                var client = this.PointToScreen(new Point(0, 0));
                target = new PixelPoint(Position.X + origin.X - client.X, Position.Y + origin.Y - client.Y);
            }
            if (Position != target) Position = target;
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
        host = null;
    }

    // Inline editors temporarily own the launcher's title bar.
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
