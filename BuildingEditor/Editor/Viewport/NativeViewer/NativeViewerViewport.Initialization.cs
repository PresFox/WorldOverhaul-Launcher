using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

public sealed partial class NativeViewerViewport
{
    static TaskCompletionSource<Exception?> NewInitialization() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    TaskCompletionSource<Exception?> initialization = NewInitialization();
    /// <summary>Completes at Ready with null, or with the startup error. Detachment cancels an unfinished attempt.</summary>
    public Task<Exception?> Initialization => initialization.Task;
    /// <summary>Called after the shared startup warning is dismissed. Defaults to closing the containing window.</summary>
    public static readonly AttachedProperty<Action?> CloseEditorOnInitializationFailureProperty =
        AvaloniaProperty.RegisterAttached<NativeViewerViewport, Control, Action?>(nameof(CloseEditorOnInitializationFailure), inherits: true);
    public Action? CloseEditorOnInitializationFailure {
        get => GetValue(CloseEditorOnInitializationFailureProperty);
        set => SetValue(CloseEditorOnInitializationFailureProperty, value);
    }
    public static void SetCloseEditorOnInitializationFailure(Control control, Action? value) =>
        control.SetValue(CloseEditorOnInitializationFailureProperty, value);
    public static Action? GetCloseEditorOnInitializationFailure(Control control) =>
        control.GetValue(CloseEditorOnInitializationFailureProperty);
    public event Action<Exception>? InitializationFailed;

    sealed class StartupWarning { public Task? Pending; public Window? Dialog; public int Waiters; }
    static readonly ConditionalWeakTable<Window, StartupWarning> startupWarnings = new();

    async Task HandleInitializationFailureAsync(Exception error, int current, CancellationToken token)
    {
        initialization.TrySetResult(error);
        try { InitializationFailed?.Invoke(error); } catch { /* Logging must not prevent the startup warning. */ }
        if (current == generation)
            await WarnAndCloseEditorAsync(this, error, token);
    }

    internal static async Task WarnAndCloseEditorAsync(Control source, Exception error, CancellationToken token)
    {
        if (token.IsCancellationRequested || TopLevel.GetTopLevel(source) is not Window owner) return;
        var warning = startupWarnings.GetValue(owner, _ => new StartupWarning());
        ++warning.Waiters;
        var shown = warning.Pending ??= ShowStartupWarningAsync(owner, error, warning);
        try { await shown.WaitAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        finally {
            if (--warning.Waiters == 0) {
                warning.Dialog?.Close();
                warning.Dialog = null;
                if (ReferenceEquals(warning.Pending, shown)) warning.Pending = null;
            }
        }
        if (token.IsCancellationRequested || !ReferenceEquals(TopLevel.GetTopLevel(source), owner)) return;
        if (GetCloseEditorOnInitializationFailure(source) is { } close) close();
        else owner.Close();
    }

    static async Task ShowStartupWarningAsync(Window owner, Exception error, StartupWarning warning)
    {
        var ok = new Button { Content = "Close editor", HorizontalAlignment = HorizontalAlignment.Right,
            MinWidth = 125, Padding = new Thickness(14, 8), IsDefault = true, IsCancel = true };
        var dialog = new Window {
            Name = "ViewerInitializationWarning", Title = "3D viewer unavailable", Width = 520, SizeToContent = SizeToContent.Height,
            CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Icon = owner.Icon,
            Content = new StackPanel {
                Margin = new Thickness(20), Spacing = 16,
                Children = {
                    new TextBlock { Text = "⚠  The 3D viewer could not initialize", FontSize = 21,
                        FontWeight = FontWeight.SemiBold, Foreground = Brush.Parse("#A06D16"), TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = "This editor will now close.", TextWrapping = TextWrapping.Wrap },
                    new ScrollViewer { MaxHeight = 180, Content = new TextBlock { Text = error.Message, TextWrapping = TextWrapping.Wrap } },
                    ok
                }
            }
        };
        warning.Dialog = dialog;
        ok.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(owner);
    }
}
