using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private bool monitoringGame;
    // Populated by HandleGameExit for the crash this launcher observed itself; the
    // bug report only ever attaches a dump recorded here.
    private CrashSessionEvidence? observedCrash;

    private void ObserveGame(Task<GameExit> completion)
    {
        // A new session must never inherit the previous session's crash evidence; the
        // recording is made again by HandleGameExit from this session's own exit.
        observedCrash = null;
        monitoringGame = true; UpdatePlay();
        _ = ObserveGameExit(completion);
    }

    private async Task ObserveGameExit(Task<GameExit> completion)
    {
        try {
            var result = await completion;
            StopInGameReports();
            // Startup error handling or another active operation must finish before
            // presenting a modal dialog. Continue to bind the selected installation.
            while (busy) await Task.Delay(50,lifetime.Token);
            lifetime.Token.ThrowIfCancellationRequested();
            await HandleGameExit(result);
        }
        catch (OperationCanceledException) { /* Closing the injector only stops observation. */ }
        catch (Exception ex) {
            if (!lifetime.IsCancellationRequested) log.WriteException("Game monitoring failed",ex);
        }
        finally {
            StopInGameReports();
            monitoringGame = false;
            if (!lifetime.IsCancellationRequested) UpdatePlay();
        }
    }

    private async Task HandleGameExit(GameExit result)
    {
        log.Write($"Game PID {result.ProcessId} exited with code 0x{unchecked((uint)result.ExitCode):X8}; current crash report: {result.HasCurrentReport}.");
        if (!result.Crashed) {
            // A normal exit has no crash report of its own: drop any recording that
            // belonged to an earlier session instead of leaving it offered.
            observedCrash = null;
            statusbar.Text = "GAME STOPPED";
            SetStatus(result.ExitCode == 0 ? (installationReady ? "Game closed · ready to play again." : "Game closed. Check and repair the installation before playing.") : "Game stopped unexpectedly. See Diagnostics for the exit code.");
            return;
        }
        // Bind the dump to this exact session before presenting anything: a crash
        // without an attributable dump clears an earlier recording instead of
        // attaching it to the newest crash.
        try { observedCrash = CrashReportAttachment.Capture(result.GameRoot ?? gameRoot,result); }
        catch (Exception ex) { observedCrash = null; log.WriteException("HANDLED Crash dump evidence could not be recorded; the report continues without it",ex); }
        InvalidatePreparation();
        statusbar.Text = "GAME CRASHED";
        SetStatus("The game crashed. You can submit a bug report from the launcher.");
        var dialog = new Window { Name = "GameCrashDialog", Title = "World Overhaul — Game crashed",
            Width = 450, Height = 190, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var content = new StackPanel { Margin = new Thickness(24), Spacing = 18 };
        content.Children.Add(new TextBlock { Text = "The game has crashed. Would you like to submit a bug report?", TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 12 };
        bool openReport = false;
        buttons.Children.Add(StyleLauncherAction(ActionButton("Yes",() => { openReport = true; dialog.Close(); }), "launcherOperation"));
        buttons.Children.Add(StyleLauncherAction(ActionButton("No",dialog.Close)));
        content.Children.Add(buttons); dialog.Content = content;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        await dialog.ShowDialog(this);
        if (openReport && !lifetime.IsCancellationRequested) Navigate("bugreport");
    }
}
