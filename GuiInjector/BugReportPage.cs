using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private string? bugUsername;
    private string bugDescription = "";
    private readonly HashSet<string> bugCategories = [];
    private bool bugIncludeLogs = true;
    private readonly List<string> bugScreenshots = [];
    private string bugResult = "";
    private CancellationTokenSource? bugCancellation;

    private void BugReport()
    {
        page.Children.Add(Text("Tell us what happened, what you expected, and how to reproduce the issue."));
        page.Children.Add(Text("Discord username"));
        var username = new TextBox { Name = "BugDiscordUsername", Text = bugUsername ?? injectorConfig.Settings.DiscordUsername, MaxLength = 80, Watermark = "Your Discord username" };
        username.TextChanged += (_,_) => {
            bugUsername = username.Text ?? "";
            if (!busy) Guard(() => injectorConfig.SaveDiscordUsername(bugUsername));
        };
        username.IsEnabled = !busy;
        username.LostFocus += (_,_) => { if (!busy) Guard(() => injectorConfig.SaveDiscordUsername(username.Text ?? "")); };
        page.Children.Add(username);
        page.Children.Add(Text("Categories (select up to five)"));
        var categories = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (string name in BugCategories.Names) {
            var category = new CheckBox { Content = name, IsChecked = bugCategories.Contains(name), Margin = new(0,0,14,4), IsEnabled = !busy };
            category.IsCheckedChanged += (_,_) => {
                if (category.IsChecked == true) {
                    if (bugCategories.Count >= 5) { category.IsChecked = false; SetStatus("Select up to five categories."); }
                    else bugCategories.Add(name);
                } else bugCategories.Remove(name);
            };
            categories.Children.Add(category);
        }
        page.Children.Add(categories);
        page.Children.Add(Text("What went wrong?"));
        var description = new TextBox { Name = "BugDescription", Text = bugDescription, AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Height = 160, MaxLength = 4000, Watermark = "Steps to reproduce, expected result, actual result…" };
        description.TextChanged += (_,_) => bugDescription = description.Text ?? "";
        description.IsEnabled = !busy;
        page.Children.Add(description);
        page.Children.Add(StyleLauncherAction(AsyncButton("Add screenshots",async () => {
            if (busy) { SetStatus("Wait for the current operation before adding screenshots."); return; }
            try {
                var selected = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                    Title = "Add bug-report screenshots", AllowMultiple = true,
                    FileTypeFilter = [new FilePickerFileType("Screenshots") { Patterns = ["*.png","*.jpg","*.jpeg","*.webp","*.gif"] }]
                });
                foreach (var file in selected) {
                    string? path = file.TryGetLocalPath();
                    if (path == null) throw new IOException("Select a local screenshot file.");
                    if (bugScreenshots.Contains(path,StringComparer.OrdinalIgnoreCase)) continue;
                    if (bugScreenshots.Count >= BugReportSubmission.MaxScreenshots) throw new IOException("Attach up to nine screenshots.");
                    await Task.Run(() => BugReportSubmission.Screenshot(path,bugScreenshots.Count));
                    bugScreenshots.Add(path);
                }
                bugResult = "";
            }
            catch (Exception ex) { bugResult = ex.Message; }
            if (currentPage == "bugreport") Navigate("bugreport");
        })));
        page.Children.Add(Text("Choose up to 9 PNG, JPEG, WebP or GIF images, up to 8 MiB each. Your screenshots will appear in the Discord thread and in the report ZIP.",true));
        foreach (string path in bugScreenshots.ToArray()) {
            var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12 };
            row.Children.Add(Text(Path.GetFileName(path)));
            var remove = StyleLauncherAction(ActionButton("Remove",() => { if (!busy) { bugScreenshots.Remove(path); Navigate("bugreport"); } }));
            Grid.SetColumn(remove,1); row.Children.Add(remove); page.Children.Add(row);
        }
        var include = new CheckBox { Name = "BugIncludeLogs", Content = "Include launcher and game logs", IsChecked = bugIncludeLogs };
        include.IsEnabled = !busy;
        var logDetails = Text("",true); logDetails.Name = "BugLogDetails";
        void ShowLogFiles() {
            if (!bugIncludeLogs) {
                logDetails.Text = "Only report.txt and your selected screenshots will be included. Logs and crash files are excluded.";
                return;
            }
            try {
                var crashFiles = LauncherReportLogs.RecentCrashFiles(gameRoot, observedCrash);
                string crashes = crashFiles.Count == 0 ? "No recent crash files found." :
                    "Recent crash files in the ZIP include " + string.Join(", ", crashFiles.Select(path => Path.GetFileName(path))) + ".";
                logDetails.Text = "The ZIP includes two JSONL logs from the latest game session. One contains messages at severity 2 or higher. The other contains the last 10,000 entries. " +
                    "It also includes gui_injector.log, error_log.txt and the game’s log.html when available. " + crashes;
            }
            catch (Exception ex) { logDetails.Text = "Cannot read log locations: " + ex.Message; }
        }
        include.IsCheckedChanged += (_,_) => { bugIncludeLogs = include.IsChecked == true; ShowLogFiles(); };
        page.Children.Add(include); page.Children.Add(logDetails); ShowLogFiles();
        page.Children.Add(Text("Submit opens a thread in the World Overhaul Discord with your description, categories and Discord username. It includes the game and launcher versions, launcher ID, release branch, enabled DLL versions and basic system specs. Logs can contain local file paths.",true));
        if (bugResult.Length > 0) page.Children.Add(Text(bugResult));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 12 };
        if (bugCancellation != null) actions.Children.Add(StyleLauncherAction(ActionButton("Cancel submission",() => bugCancellation?.Cancel())));
        var submit = StyleLauncherAction(AsyncButton("Submit bug report", SubmitBugReport), "launcherSave");
        submit.Name = "BugSubmit";
        submit.MinWidth = 190;
        submit.MinHeight = 48;
        submit.FontSize = 17;
        submit.HorizontalContentAlignment = HorizontalAlignment.Center;
        submit.VerticalContentAlignment = VerticalAlignment.Center;
        submit.IsEnabled = !busy;
        actions.Children.Add(submit);
        page.Children.Add(actions);
    }

    private async Task SubmitBugReport()
    {
        if (busy) return;
        if (inGameReports?.IsBusy == true) { SetStatus("Wait for the in-game bug report to finish before sending another report."); return; }
        busy = true; UpdatePlay();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        bugCancellation = cancel; bugResult = "Preparing report…";
        string[] categories = BugCategories.Names.Where(bugCategories.Contains).ToArray();
        string title = categories.Length == 0 ? "Bug report" : string.Join(", ", categories);
        string[] screenshots = bugScreenshots.ToArray();
        string description = bugDescription;
        var settings = injectorConfig.Settings;
        string username = bugUsername ?? settings.DiscordUsername;
        bool include = bugIncludeLogs;
        CrashSessionEvidence? crashSession = observedCrash;
        string? savedArchive = null;
        if (currentPage == "bugreport") Navigate("bugreport");
        try {
            // Validate/snapshot before any external upload; leave the draft intact on failure.
            var report = await Task.Run(() => LauncherBugReport.Build(gameRoot, username, title, description, settings.InjectorGuid,
                screenshots, include, categories, settings.ReleaseBranch, crashSession, cancel.Token), cancel.Token);
            savedArchive = report.LocalArchivePath;
            injectorConfig.SaveDiscordUsername(username);
            var version = await InjectorVersionFeed.Download(injectorConfig.Settings,cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            if (report.Categories is { Length: > 0 }) {
                try {
                    string url = new Uri(new Uri(injectorConfig.Settings.VersionUrl),"bug-report-tags.json").AbsoluteUri;
                    var mapping = await BackendFeed.Download(url,"",BugCategories.Parse,cancel.Token);
                    report = report with { TagIds = report.Categories.Where(mapping.ContainsKey).Select(c => mapping[c]).ToArray() };
                } catch (Exception ex) when (ex is not OperationCanceledException) { log.Write("Bug forum tags unavailable; selected categories remain in report text."); }
            }
            string messageId = await BugReportSubmission.Send(version.Bughook,report,cancel.Token);
            bugDescription = ""; bugScreenshots.Clear(); bugCategories.Clear();
            if (include && observedCrash == crashSession) observedCrash = null;
            bugResult = $"Bug report #{report.Code} submitted. Discord message {messageId}.";
            string? cleanupWarning = LauncherBugReport.ClearConfirmed(gameRoot, report);
            if (cleanupWarning != null) bugResult += " " + cleanupWarning;
            log.Write("Bug report submitted. Discord message ID: " + messageId);
        }
        catch (OperationCanceledException) { bugResult = "Submission cancelled. Your draft has been kept." + ArchiveLocation(); }
        catch (Exception ex) { bugResult = ex.Message + ArchiveLocation(); }
        finally {
            bugCancellation = null; busy = false; UpdatePlay();
            SetStatus(bugResult);
            if (currentPage == "bugreport") Navigate("bugreport");
        }
        string ArchiveLocation() => savedArchive == null ? "" : " The report ZIP is saved at " + savedArchive;
    }
}
