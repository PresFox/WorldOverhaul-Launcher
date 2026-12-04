using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class InGameReportText
{
    internal static string Build(string gameRoot, string username, InGameBugReport request, string code,
        DateTimeOffset timestamp, IReadOnlyDictionary<string, string> componentVersions, IReadOnlyList<string> files,
        string[]? launcherCategories, Guid launcherId, string releaseBranch)
    {
        var text = new StringBuilder();
        text.AppendLine("Report number: " + code);
        text.AppendLine("Session ID: " + request.SessionId);
        text.AppendLine("Date and time: " + timestamp.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
        text.AppendLine("Discord name: " + username);
        text.AppendLine("Game version: " + GameVersion(gameRoot));
        if (launcherCategories != null)
        {
            text.AppendLine("Launcher version: " + typeof(BugReportSubmission).Assembly.GetName().Version?.ToString(3));
            text.AppendLine("Launcher ID: " + launcherId.ToString("D"));
            text.AppendLine("Release branch: " + BugReportSubmission.ReleaseBranchSummary(releaseBranch));
            if (launcherCategories.Length != 0) text.AppendLine("Categories: " + string.Join(", ", launcherCategories));
        }
        text.AppendLine();
        text.AppendLine("Enabled DLLs (wo_packages.ini)");
        AppendPackages(text, gameRoot, componentVersions);
        text.AppendLine();
        text.AppendLine("System specs");
        InGameReportHardware.Append(text);
        text.AppendLine();
        text.AppendLine("Issue title");
        text.AppendLine(request.Title);
        text.AppendLine();
        text.AppendLine("Issue description");
        text.AppendLine(request.Description);
        text.AppendLine();
        text.AppendLine("Attached files (in the report ZIP)");
        foreach (string file in files)
            text.AppendLine(file);
        return text.ToString();
    }

    private static void AppendPackages(StringBuilder text, string gameRoot,
        IReadOnlyDictionary<string, string> componentVersions)
    {
        try
        {
            string root = Configuration.Within(gameRoot, "WorldOverhaul");
            string ini = Configuration.Within(root, ExperimentalPackages.FileName);
            var enabled = ExperimentalPackages.Parse(File.ReadAllText(ini)).Where(entry => entry.Enabled).ToList();
            if (enabled.Count == 0) text.AppendLine("None enabled");
            foreach (var entry in enabled)
            {
                string version;
                try
                {
                    string dll = Configuration.Within(root, entry.Binary);
                    version = !File.Exists(dll) ? "Missing file" : DllInspector.ReadComponentVersion(dll)
                        ?? (componentVersions.TryGetValue(entry.Id, out var reported) ? reported + " (session log)" : "Unknown version");
                }
                catch (Exception ex) when (IsMetadataError(ex)) { version = "Unavailable"; }
                text.AppendLine(entry.Binary + "  " + version);
            }
        }
        catch (Exception ex) when (IsMetadataError(ex))
        {
            text.AppendLine("Unavailable (could not read wo_packages.ini)");
        }
    }

    private static string GameVersion(string gameRoot)
    {
        try
        {
            string header = ReadHeader(Configuration.Within(gameRoot, "log.html"));
            var version = Regex.Match(header, @"<b>\s*(v\d+(?:\.\d+){1,3}(?:\s*\([^<>\r\n]{1,60}\))?)\s*</b>",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (version.Success) return version.Groups[1].Value;
        }
        catch (Exception ex) when (IsMetadataError(ex)) { }

        try
        {
            var game = new DirectoryInfo(gameRoot);
            var library = game.Parent?.Parent;
            if (library != null && string.Equals(game.Parent?.Name, "common", StringComparison.OrdinalIgnoreCase)
                && library.Name.Equals("steamapps", StringComparison.OrdinalIgnoreCase))
            {
                string manifest = ReadHeader(Configuration.Within(library.FullName, $"appmanifest_{SteamInventory.AppId}.acf"));
                var folder = Regex.Match(manifest, "(?im)^\\s*\"installdir\"\\s+\"([^\"\\r\\n]+)\"");
                var build = Regex.Match(manifest, "(?im)^\\s*\"buildid\"\\s+\"([0-9]+)\"");
                if (build.Success && folder.Success && game.Name.Equals(folder.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
                    return "Steam build " + build.Groups[1].Value;
            }
        }
        catch (Exception ex) when (IsMetadataError(ex)) { }
        return "Unavailable";
    }

    // The game writes its version in the startup header. The live log can keep growing.
    private static string ReadHeader(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file);
        var buffer = new char[32 * 1024];
        int read = reader.ReadBlock(buffer, 0, buffer.Length);
        return new string(buffer, 0, read);
    }

    private static bool IsMetadataError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException;
}
