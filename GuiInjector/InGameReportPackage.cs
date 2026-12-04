using System.IO.Compression;
using System.Text;

namespace WorldOverhaul.Injector;

internal static class InGameReportPackage
{
    internal const int MaxFiles = BugReportSubmission.MaxScreenshots + 2;
    private const int MaxUploadBytes = 24 * 1024 * 1024;
    private const string ReportName = "report.txt";

    internal static BugReportPayload Build(InGameBugReport request, string gameRoot, string username,
        Guid launcherId, string releaseBranch, CancellationToken token)
    {
        username = InjectorConfiguration.ValidateDiscordUsername(username);
        if (username.Length == 0) throw new InvalidDataException("Set a Discord username before submitting a report.");
        if (!InGameScreenshots.IsSessionId(request.SessionId)) throw new InvalidDataException("Invalid report session folder.");
        if (request.Filenames.Length is 0 or > MaxFiles) throw new InvalidDataException("Select at least one capture and up to eleven files.");
        token.ThrowIfCancellationRequested();
        string session = Configuration.Within(gameRoot, Path.Combine("WorldOverhaul", "reports", request.SessionId));
        string log = LatestReportLog(session);
        var captures = SelectCaptures(request, gameRoot);
        return BuildArchive(request, gameRoot, session, username, launcherId, releaseBranch, captures, log,
            includeLogs: true, categories: null, token);
    }

    internal static BugReportPayload BuildArchive(InGameBugReport request, string gameRoot, string session, string username,
        Guid launcherId, string releaseBranch, IReadOnlyList<Capture> captures, string? log, bool includeLogs,
        string[]? categories, CancellationToken token)
    {
        var names = new List<string> { ReportName };
        var screenshots = new List<BugAttachment>();
        string tempPath = Configuration.Within(session, ".bug-report-" + Guid.NewGuid().ToString("N") + ".tmp");
        string reportText, code, archivePath;
        try
        {
            using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
            {
                var versions = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                if (includeLogs)
                {
                    versions = InGameReportLog.Write(zip, log, token, out string? loggedSession);
                    // A pipe request has the authoritative ID. The launcher form can recover it from the live log.
                    if (categories != null && loggedSession != null) request = request with { SessionId = loggedSession };
                    names.Add(InGameReportLog.SeverityName);
                    names.Add(InGameReportLog.TailName);
                }
                (code, archivePath) = NewArchivePath(session, request.SessionId);
                foreach (var capture in captures)
                {
                    token.ThrowIfCancellationRequested();
                    if (capture.Type == CaptureType.Screenshot)
                    {
                        var image = BugReportSubmission.Screenshot(capture.Path, screenshots.Count) with { Name = capture.Name };
                        screenshots.Add(image);
                        using var entry = zip.CreateEntry(image.Name, CompressionLevel.NoCompression).Open();
                        entry.Write(image.Bytes);
                    }
                    else
                    {
                        CopyCapture(zip, capture, token);
                    }
                    names.Add(capture.Name);
                }
                bool hasGameLog = includeLogs && AddGameLog(zip, gameRoot, token);
                if (hasGameLog) names.Add("log.html");
                reportText = InGameReportText.Build(gameRoot, username, request, code, DateTimeOffset.Now, versions, names,
                    categories, launcherId, releaseBranch);
                if (includeLogs && !hasGameLog) reportText += Environment.NewLine + "Unavailable file: log.html (game root)" + Environment.NewLine;
                if (includeLogs && log == null) reportText += "Loader log unavailable. The two JSONL files contain no entries." + Environment.NewLine;
                using var report = zip.CreateEntry(ReportName, CompressionLevel.Optimal).Open();
                report.Write(Encoding.UTF8.GetBytes(reportText));
            }
            token.ThrowIfCancellationRequested();
            File.Move(tempPath, archivePath);
        }
        finally { if (File.Exists(tempPath)) File.Delete(tempPath); }

        Configuration.SaveAtomic(Configuration.Within(session, ReportName), reportText);
        string archiveName = Path.GetFileName(archivePath);
        long total = new FileInfo(archivePath).Length + screenshots.Sum(x => (long)x.Bytes.Length);
        if (total > MaxUploadBytes)
            throw new IOException($"The ZIP and screenshots exceed the 24 MiB upload budget. The complete report is saved in {archivePath}.");
        token.ThrowIfCancellationRequested();
        screenshots.Add(new(archiveName, BugReportSubmission.Snapshot(archivePath, MaxUploadBytes), "application/zip"));
        return new BugReportPayload(username, request.Title, request.Description, launcherId, screenshots, archiveName,
            Categories: categories, TagIds: categories == null ? ["1555266140698189895"] : [], ReleaseBranch: releaseBranch)
        {
            Code = code, InGameSessionId = request.SessionId, ReportText = reportText, LocalArchivePath = archivePath
        };
    }

    internal enum CaptureType { Screenshot, Video, Performance, Diagnostic }
    internal sealed record Capture(string Name, string Path, CaptureType Type);

    private static (string Code, string Path) NewArchivePath(string folder, string sessionId)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            string code = BugReportPayload.NewCode();
            string path = Configuration.Within(folder, code.ToLowerInvariant() + "_" + sessionId + ".zip");
            if (!File.Exists(path)) return (code, path);
        }
        throw new IOException("Could not allocate a new report number in this session.");
    }

    private static List<Capture> SelectCaptures(InGameBugReport request, string gameRoot)
    {
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var captures = new List<Capture>();
        int screenshots = 0, videos = 0, profiles = 0;
        foreach (string name in request.Filenames)
        {
            string path = InGameScreenshots.ResolveReportFile(gameRoot, request.SessionId, name);
            if (!unique.Add(name)) throw new InvalidDataException("Duplicate report filename: " + name);
            CaptureType type;
            switch (Path.GetExtension(name).ToLowerInvariant())
            {
                case ".webm":
                    if (++videos > 1) throw new InvalidDataException("Select at most one WebM video.");
                    type = CaptureType.Video;
                    break;
                case ".jsonl":
                    if (++profiles > 1) throw new InvalidDataException("Select at most one JSONL performance report.");
                    type = CaptureType.Performance;
                    break;
                default:
                    BugReportSubmission.ScreenshotExtension(name);
                    if (++screenshots > BugReportSubmission.MaxScreenshots) throw new InvalidDataException("Select at most nine screenshots.");
                    type = CaptureType.Screenshot;
                    break;
            }
            if (!File.Exists(path)) throw new FileNotFoundException("Selected report file is missing: " + name, path);
            // A performance capture can have the same filename as one of our generated logs.
            string archiveName = name.Equals(InGameReportLog.SeverityName, StringComparison.OrdinalIgnoreCase) ||
                name.Equals(InGameReportLog.TailName, StringComparison.OrdinalIgnoreCase) ? "performance/" + name : name;
            captures.Add(new(archiveName, path, type));
        }
        return captures;
    }

    private static string LatestReportLog(string session)
    {
        // The pipe names the captures. The Loader freezes a new log at submission time;
        // selected screenshots or recordings can be older than that snapshot.
        var file = new DirectoryInfo(session).EnumerateFiles("*-bug_report_log.txt", SearchOption.TopDirectoryOnly)
            .OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name, StringComparer.Ordinal).FirstOrDefault();
        if (file == null) throw new FileNotFoundException("No *-bug_report_log.txt was found in the report session.");
        return Configuration.Within(session, file.Name);
    }

    private static void CopyCapture(ZipArchive zip, Capture capture, CancellationToken token)
    {
        using var file = new FileStream(capture.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (capture.Type == CaptureType.Video)
        {
            Span<byte> header = stackalloc byte[4];
            file.ReadExactly(header);
            if (!header.SequenceEqual(new byte[] { 0x1a, 0x45, 0xdf, 0xa3 }))
                throw new InvalidDataException(capture.Name + " is missing its WebM header.");
            file.Position = 0;
        }
        var compression = capture.Type == CaptureType.Video ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
        using var entry = zip.CreateEntry(capture.Name, compression).Open();
        CopySnapshot(file, entry, token);
    }

    private static bool AddGameLog(ZipArchive zip, string gameRoot, CancellationToken token)
    {
        // Capture the length at open: the game can continue appending while we package the report.
        // Stage the snapshot first so a locked or disappearing log cannot leave a partial ZIP entry.
        string temp = Path.Combine(Path.GetTempPath(), "wo-game-log-" + Guid.NewGuid().ToString("N") + ".tmp");
        using var snapshot = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            81920, FileOptions.DeleteOnClose | FileOptions.SequentialScan);
        try
        {
            using var file = new FileStream(Configuration.Within(gameRoot, "log.html"), FileMode.Open,
                FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            CopySnapshot(file, snapshot, token);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        snapshot.Position = 0;
        using var entry = zip.CreateEntry("log.html", CompressionLevel.Optimal).Open();
        CopySnapshot(snapshot, entry, token);
        return true;
    }

    private static void CopySnapshot(FileStream file, Stream output, CancellationToken token)
    {
        byte[] buffer = new byte[81920];
        long remaining = file.Length;
        while (remaining > 0)
        {
            token.ThrowIfCancellationRequested();
            int count = (int)Math.Min(buffer.Length, remaining);
            file.ReadExactly(buffer.AsSpan(0, count));
            output.Write(buffer, 0, count);
            remaining -= count;
        }
    }
}
