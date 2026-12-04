using Avalonia.Controls;
using Avalonia.Threading;

namespace WorldOverhaul.Injector;

internal sealed class SettingsAutosave : IDisposable
{
    private readonly Func<bool> trySave;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private bool disposed;

    internal SettingsAutosave(Func<bool> trySave)
    {
        this.trySave = trySave;
        timer.Tick += SaveOnTick;
    }

    internal void Schedule()
    {
        if (disposed) return;
        timer.Stop();
        timer.Start();
    }

    internal bool Flush()
    {
        timer.Stop();
        return disposed || trySave();
    }

    private void SaveOnTick(object? sender, EventArgs args) => Flush();

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
        timer.Tick -= SaveOnTick;
    }
}

public sealed partial class MainWindow
{
    private void TrackSettingsAutosave(SettingsAutosave autosave)
    {
        var previousGuard = definitionDirty;
        definitionDirty = () =>
        {
            bool previousPending = previousGuard?.Invoke() == true;
            // Settings on the same page can belong to independent files.
            bool saved = autosave.Flush();
            return previousPending || !saved;
        };
        leaveDefinitionEditor += () => {
            autosave.Dispose();
            definitionDirty = null;
        };
    }

    private Button SettingsBackButton(string returnPage, bool markAudience = true)
    {
        var button = StyleLauncherAction(ActionButton("Back", () => Navigate(returnPage)));
        button.Name = "SettingsBack";
        if (markAudience) UiAudience.SetMinimumMode(button, LauncherMode.Player);
        return button;
    }
}
