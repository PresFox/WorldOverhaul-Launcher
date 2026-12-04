using System.Globalization;
using static WorldOverhaul.Injector.InGameReportPackage;

namespace WorldOverhaul.Injector;

internal static class LauncherBugReport
{
    internal static BugReportPayload Build(string gameRoot, string username, string title, string description,
        Guid launcherId, IReadOnlyList<string> screenshots, bool includeLogs, string[] categories, string releaseBranch,
        CrashSessionEvidence? observedCrash, CancellationToken token)
    {
        username = InjectorConfiguration.ValidateDiscordUsername(username);
        if (username.Length == 0) throw new InvalidDataException("Enter your Discord username.");
        title = title.Trim();
        description = description.Trim();
        if (title.Length is < 1 or > 80 || title.Any(char.IsControl))
            throw new InvalidDataException("Give the report a title of 1 to 80 characters on one line.");
        if (description.Length is < 1 or > 4000) throw new InvalidDataException("Describe the issue using 1 to 4,000 characters.");
        if (categories.Length > 5 || categories.Distinct().Count() != categories.Length || categories.Any(c => !BugCategories.Names.Contains(c)))
            throw new InvalidDataException("Select up to five bug categories.");
        if (screenshots.Count > BugReportSubmission.MaxScreenshots) throw new InvalidDataException("Attach up to nine screenshots.");
        token.ThrowIfCancellationRequested();

        // External screenshots, live logs and the game's own session folder are never cleanup targets.
        var captures = ScreenshotSources(screenshots);
        string workId = "launcher-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..12];
        string work = Configuration.Within(gameRoot, Path.Combine("WorldOverhaul", "reports", workId));
        var request = new InGameBugReport(title, description, workId, []);
        string? loader = null;
        var snapshots = Directory.CreateTempSubdirectory("wo-launcher-report-");
        try
        {
            if (includeLogs)
            {
                string logs = Configuration.Within(gameRoot, "WorldOverhaul/logs");
                string source = Configuration.Within(logs, LauncherReportLogs.LoaderName);
                if (File.Exists(source))
                {
                    loader = Path.Combine(snapshots.FullName, LauncherReportLogs.LoaderName);
                    LauncherReportLogs.Snapshot(source, loader, token);
                }
                var diagnostics = new[] { "gui_injector.log", "error_log.txt" }
                    .Select(name => Configuration.Within(logs, name)).Where(File.Exists)
                    .Concat(LauncherReportLogs.RecentCrashFiles(gameRoot, observedCrash));
                foreach (string path in diagnostics)
                {
                    string name = Path.GetFileName(path);
                    string copy = Configuration.Within(snapshots.FullName, name);
                    LauncherReportLogs.Snapshot(path, copy, token, observedCrash);
                    captures.Add(new(name, copy, CaptureType.Diagnostic));
                }
            }
            Directory.CreateDirectory(work);
            try
            {
                var report = BuildArchive(request, gameRoot, work, username, launcherId, releaseBranch, captures,
                    loader, includeLogs, categories, token);
                return report with { LauncherCleanup = InGameReportCleanup.Capture(gameRoot, workId) };
            }
            catch
            {
                // Retain completed ZIPs (including oversized reports), discard an unused output directory.
                RemoveIfEmpty(work);
                throw;
            }
        }
        finally
        {
            foreach (var file in snapshots.EnumerateFiles()) file.Delete();
            snapshots.Delete();
        }
    }

    private static List<Capture> ScreenshotSources(IReadOnlyList<string> paths)
    {
        var result = new List<Capture>(paths.Count);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths)
        {
            string original = Path.GetFileName(path), name = original;
            BugReportSubmission.ScreenshotExtension(original);
            if (!InGameScreenshots.IsFilename(name)) throw new InvalidDataException("Invalid screenshot filename.");
            // The file picker may select the same basename from two different directories.
            for (int number = 2; !names.Add(name); number++)
                name = Path.GetFileNameWithoutExtension(original) + "-" + number + Path.GetExtension(original);
            result.Add(new(name, path, CaptureType.Screenshot));
        }
        return result;
    }

    internal static string? ClearConfirmed(string gameRoot, BugReportPayload report)
    {
        if (report.LauncherCleanup == null || report.LocalArchivePath == null) return null;
        string? warning = report.LauncherCleanup.ClearConfirmed();
        if (warning != null) return warning;
        try
        {
            string folder = Path.GetDirectoryName(report.LocalArchivePath)!;
            string id = Path.GetFileName(folder);
            string expected = Configuration.Within(gameRoot, Path.Combine("WorldOverhaul", "reports", id));
            if (id.StartsWith("launcher-", StringComparison.Ordinal) && string.Equals(expected, folder, StringComparison.OrdinalIgnoreCase))
                RemoveIfEmpty(expected);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) {
            return "Some local report files could not be cleared.";
        }
        return null;
    }

    private static void RemoveIfEmpty(string folder)
    {
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            Directory.Delete(folder);
    }
}
