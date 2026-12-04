using Avalonia.Threading;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private InGameBugReportServer? inGameReports;
    private void StartInGameReports(int pid)
    {
        StopInGameReports();
        string root = gameRoot;
        inGameReports = new(pid,
            () => !lifetime.IsCancellationRequested && !busy && !string.IsNullOrWhiteSpace(injectorConfig.Settings.DiscordUsername),
            async (request,token) => {
                // Capture the user's settings on the UI thread; do not touch the
                // manual report draft or consume crash evidence from another report.
                var settings = await Dispatcher.UIThread.InvokeAsync(() => injectorConfig.Settings);
                SetStatus("Preparing the in-game bug report…");
                string? code = null, warning = null;
                string messageId = await request.Deliver(root, settings.DiscordUsername, settings.InjectorGuid,
                    settings.ReleaseBranch, async (report, cancel) => {
                        code = report.Code;
                        var version = await InjectorVersionFeed.Download(settings, cancel);
                        return await BugReportSubmission.Send(version.Bughook, report, cancel);
                    }, token, message => warning = message);
                SetStatus($"In-game bug report #{code} submitted. Discord message: {messageId}" +
                    (warning == null ? "" : ". " + warning));
            },SetStatus);
    }
    private void StopInGameReports()
    {
        inGameReports?.Dispose(); inGameReports = null;
    }
}
