using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class BugReportSnapshotTests
{
    private const string Session = "13070";
    private const string First = "a-first.png", Second = "z-last.png", Video = "clip.webm", Profile = "profile.jsonl";
    private const string Severity = "severity-2-and-higher.jsonl", Tail = "last-10000.jsonl";
    private const string SpecialMessage = "Café #2 \"south\" \\ depot\t雪";
    private const string Title = "Road issue", Description = "After loading:\nCafé #2 stopped responding.";

    internal static void Run(string root)
    {
        string game = Path.Combine(root, "ingame-session-" + Guid.NewGuid().ToString("N"));
        string runtime = Path.Combine(game, "WorldOverhaul");
        string session = Directory.CreateDirectory(Path.Combine(runtime, "reports", Session)).FullName;
        string selectedLog = Path.Combine(session, "20261123-130000-bug_report_log.txt");
        string olderLog = Path.Combine(session, "20261123-120000-bug_report_log.txt");
        File.WriteAllText(olderLog, "core#2#1#1#12:00:00#ERROR#obsolete report\n");
        File.SetLastWriteTimeUtc(olderLog, DateTime.UtcNow.AddDays(-1));
        using (var log = new StreamWriter(selectedLog, false, new UTF8Encoding(false))) {
            for (int i = 0; i < 10005; i++) {
                int severity = i switch { 0 => 3, 7 => 2, 10004 => 8, _ => 1 };
                string sender = i == 1 ? "WorldOverhaulLoader" : "core";
                string severityText = severity switch { 3 => "COMPLETED", 2 => "ERROR", 8 => "PERFORMANCE", _ => "DEBUG" };
                string message = i switch { 1 => "Component described: auxiliary (Auxiliary Component) v2.7.4", 7 => SpecialMessage, _ => "message " + i };
                log.WriteLine($"{sender}#{severity}#{4294967296L+i}#{i}#13:00:00#{severityText}#{message}");
            }
        }
        InstallMetadata(game, runtime);
        string gameLog = Path.Combine(game, "log.html");
        byte[] gameLogBytes = File.ReadAllBytes(gameLog);
        File.WriteAllText(Path.Combine(session, "log.html"), "Different file inside the report session");
        byte[] first = [137,80,78,71,13,10,26,10,1], second = [137,80,78,71,13,10,26,10,2];
        // EBML header and WebM DocType.
        byte[] video = [0x1a,0x45,0xdf,0xa3,0x87,0x42,0x82,0x84,0x77,0x65,0x62,0x6d];
        byte[] profile = Encoding.UTF8.GetBytes("{\"fps\":42}\n");
        File.WriteAllBytes(Path.Combine(session, First), first);
        File.WriteAllBytes(Path.Combine(session, Second), second);
        File.WriteAllBytes(Path.Combine(session, Video), video);
        File.WriteAllBytes(Path.Combine(session, Profile), profile);
        File.WriteAllBytes(Path.Combine(session, "unselected.png"), first);
        string other = Directory.CreateDirectory(Path.Combine(runtime, "reports", "other")).FullName;
        File.WriteAllBytes(Path.Combine(other, First), second);

        BugReportPayload Build(params string[] files) => new InGameBugReport(Title, Description, Session, files)
            .BuildPayload(game, "reporter.test", Guid.NewGuid(), "experimental");

        var report = Build(Second, Profile, First, Video);
        string archiveName = report.Code.ToLowerInvariant() + "_" + Session + ".zip";
        Check(Regex.IsMatch(report.Code, "^[A-Z]{2}[0-9]{2}$") && report.InGameSessionId == Session, "report number or session");
        var attachments = report.Attachments;
        Check(attachments.Select(file => file.Name).SequenceEqual([Second, First, archiveName]), "Discord attachment names/order");
        Check(attachments[0].Bytes.SequenceEqual(second) && attachments[1].Bytes.SequenceEqual(first), "Discord screenshot bytes");
        Check(attachments[2].Bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(session, archiveName))), "local ZIP differs from upload");
        using (var archive = new ZipArchive(new MemoryStream(attachments[2].Bytes), ZipArchiveMode.Read)) {
            string[] expected = ["report.txt", "log.html", Severity, Tail, Second, First, Profile, Video];
            Check(archive.Entries.Select(entry => entry.FullName).Order().SequenceEqual(expected.Order()), "ZIP has missing, extra or duplicate files");
            Check(Read(archive, "log.html").SequenceEqual(gameLogBytes), "ZIP does not contain the exact game-root HTML log");
            Check(Read(archive, First).SequenceEqual(first) && Read(archive, Second).SequenceEqual(second), "archived screenshots");
            Check(Read(archive, Video).SequenceEqual(video) && Read(archive, Profile).SequenceEqual(profile), "video and performance bytes");
            string text = Encoding.UTF8.GetString(Read(archive, "report.txt"));
            Check(text == report.ReportText && text == File.ReadAllText(Path.Combine(session, "report.txt")), "different versions of report.txt");
            Check(text.Split('\n').Any(line => line.TrimEnd('\r') == "log.html"), "log.html missing from list of archived files");
            string coreVersion = ReleaseVersions.ReadFile(typeof(BugReportSnapshotTests).Assembly.Location)!;
            foreach (string detail in new[] {report.Code, Session, "reporter.test", Title, "1.1.1.13", "wo_core.dll", coreVersion, "wo_aux.dll", "2.7.4", "wo_missing.dll", "Missing file", "Processor:", "Graphics adapters:", "RAM:", First, Second, Profile, Video, Severity, Tail})
                Check(text.Contains(detail, StringComparison.Ordinal), "report.txt is missing " + detail);
            Check(text.Replace("\r\n","\n").Contains(Description), "multiline description");
            Check(!text.Contains("wo_disabled.dll") && !text.Contains("unselected.png"), "disabled DLL or unlisted attachment in report.txt");
            CheckLogs(archive);
        }

        // A smaller replacement snapshot keeps the remaining cases independent of the large-log fixture.
        File.WriteAllText(selectedLog, "core#1#1#0#13:00:00#DEBUG#one row\n");
        foreach (string single in new[] {Video, Profile}) {
            var solo = Build(single);
            Check(solo.Attachments.Count == 1 && solo.Attachments[0].Name.EndsWith(".zip"), "report without screenshots");
            using var zip = new ZipArchive(new MemoryStream(solo.Attachments[0].Bytes), ZipArchiveMode.Read);
            Check(zip.GetEntry(single) != null && zip.GetEntry(single == Profile ? Video : Profile) == null, "included optional evidence not selected");
            Check(Read(zip, Severity).Length == 0 && Lines(zip, Tail).Length == 1, "short log without elevated severity");
        }
        void CheckUnavailableGameLog() {
            var withoutLog = Build(Profile);
            Check(withoutLog.Attachments.Count == 1, "unavailable game log changed the Discord attachments");
            using var zip = new ZipArchive(new MemoryStream(withoutLog.Attachments[0].Bytes), ZipArchiveMode.Read);
            Check(zip.GetEntry("log.html") == null && Read(zip, Profile).SequenceEqual(profile), "absent game log displaced other evidence");
            string text = Encoding.UTF8.GetString(Read(zip, "report.txt"));
            Check(text.Split('\n').Any(line => line.Contains("log.html") && line.Trim() != "log.html"),
                "unavailable game log missing a report.txt explanation");
        }
        using (var locked = new FileStream(gameLog, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            CheckUnavailableGameLog();
        File.Delete(gameLog);
        CheckUnavailableGameLog();

        Reject(() => Build(), "no attachments");
        Reject(() => Build("../other/" + First), "unsafe session reference");
        File.WriteAllBytes(Path.Combine(session, "bad.avi"), video);
        Reject(() => Build("bad.avi"), "unrecognized video type");
        File.WriteAllText(Path.Combine(session, "bad.webm"), "invalid container");
        Reject(() => Build("bad.webm"), "bad WebM signature");
        Reject(() => Build(First, First), "duplicate attachment name");
        File.WriteAllBytes(Path.Combine(session, "second.webm"), video);
        File.WriteAllBytes(Path.Combine(session, "second.jsonl"), profile);
        Reject(() => Build(Video, "second.webm"), "two videos");
        Reject(() => Build(Profile, "second.jsonl"), "two performance reports");
        File.WriteAllBytes(Path.Combine(session, Tail), profile);
        using (var conflict = new ZipArchive(new MemoryStream(Build(Tail).Attachments.Single().Bytes), ZipArchiveMode.Read))
            Check(conflict.GetEntry(Tail) != null && Read(conflict, "performance/" + Tail).SequenceEqual(profile),
                "performance capture and generated JSONL with identical names must both survive");
        var screenshots = Enumerable.Range(0, 10).Select(i => "shot-" + i + ".png").ToArray();
        foreach (string shot in screenshots) File.WriteAllBytes(Path.Combine(session, shot), first);
        Reject(() => Build(screenshots), "more than nine screenshots");
        var maximum = Build(screenshots.Take(9).Append(Video).Append(Profile).ToArray());
        Check(maximum.Attachments.Count == 10, "nine screenshots and a ZIP on Discord");
        using (var oversized = File.Create(Path.Combine(session, "oversized.png"))) {
            oversized.Write(first);
            oversized.SetLength(BugReportSubmission.MaxFileBytes + 1L);
        }
        Reject(() => Build("oversized.png"), "oversized screenshot");

        // These fit as individual screenshots, but each is counted again in the ZIP.
        string[] large = ["large-a.png", "large-b.png"];
        foreach (string shot in large) {
            using var image = File.Create(Path.Combine(session, shot));
            image.Write(first);
            image.SetLength(7 * 1024 * 1024);
        }
        var previous = Directory.GetFiles(session, "*.zip");
        Reject(() => Build(large), "combined upload budget");
        string keptArchive = Directory.GetFiles(session, "*.zip").Except(previous).Single();
        using (var kept = ZipFile.OpenRead(keptArchive)) {
            Check(kept.GetEntry(large[0])!.Length == 7 * 1024 * 1024 &&
                kept.GetEntry(large[1])!.Length == 7 * 1024 * 1024, "oversized archive lost captured evidence");
        }

        File.Delete(Path.Combine(session, First));
        Reject(() => Build(Second, First), "selected file only exists in another session");
        File.WriteAllText(selectedLog, "invalid-line\n");
        Reject(() => Build(Profile), "malformed current session log");
        File.Delete(selectedLog);
        File.Delete(olderLog);
        Reject(() => Build(Profile), "missing session log");

        Check(File.ReadAllBytes(Path.Combine(session, Video)).SequenceEqual(video) &&
            File.ReadAllBytes(Path.Combine(session, Profile)).SequenceEqual(profile), "original capture data changed");
        CheckDeliveryCleanup(game).GetAwaiter().GetResult();
        Console.WriteLine("PASS: mixed session attachments, local report/ZIP, enabled DLL metadata, seven-field JSONL, severity and last-10000 selection, single-file and failure paths.");
    }

    private static async Task CheckDeliveryCleanup(string game)
    {
        string reports = Path.Combine(game, "WorldOverhaul", "reports");
        string sibling = Directory.CreateDirectory(Path.Combine(reports, "untouched-session")).FullName;
        string outsideSession = Path.Combine(sibling, Profile), outsideReports = Path.Combine(game, "log.html");
        File.WriteAllText(outsideSession, "another session");
        File.WriteAllText(outsideReports, "game-root log stays in place");
        const string logName = "20261123-160000-bug_report_log.txt", stale = "unselected.txt";
        const string confirmation = "123456789";
        string Prepare(string id)
        {
            string folder = Path.Combine(reports, id);
            string old = Directory.CreateDirectory(Path.Combine(folder, "stale", "nested")).FullName;
            File.WriteAllText(Path.Combine(old, "prior.txt"), "previous submission");
            File.WriteAllText(Path.Combine(folder, stale), "before");
            File.WriteAllText(Path.Combine(folder, logName), "core#2#100#50#16:00:00#ERROR#test entry\n");
            File.WriteAllText(Path.Combine(folder, Profile), "{\"fps\":42}\n");
            return folder;
        }
        Task<string> Deliver(string id, Func<BugReportPayload, CancellationToken, Task<string>> post, Action<string>? warn = null) =>
            new InGameBugReport(Title, Description, id, [Profile]).Deliver(game, "reporter.test", Guid.NewGuid(),
                "experimental", post, cleanupWarning: warn);
        string complete = Prepare("confirmed");
        string sent = await Deliver("confirmed", (report, _) => {
            string archive = Path.Combine(complete, report.Attachments.Single().Name);
            Check(File.Exists(archive) && File.Exists(Path.Combine(complete, Profile)), "session cleared before delivery confirmation");
            return Task.FromResult(confirmation);
        });
        Check(sent == confirmation && Directory.Exists(complete) && !Directory.EnumerateFileSystemEntries(complete).Any(),
            "confirmed report did not leave an empty session folder");

        string linked = Prepare("confirmed-link"), link = Path.Combine(linked, "sibling-link");
        if (TryDirectoryLink(link, sibling)) {
            string? warning = null;
            sent = await Deliver("confirmed-link", (_, _) => Task.FromResult(confirmation), text => warning = text);
            Check(sent == confirmation && File.ReadAllText(outsideSession) == "another session", "cleanup followed a directory link");
            var remaining = Directory.GetFileSystemEntries(linked);
            Check(remaining.Length == 0 || (remaining.SequenceEqual([link]) && !string.IsNullOrWhiteSpace(warning)),
                "cleanup left ordinary entries or failed to disclose a preserved link");
        } else {
            Console.WriteLine("SKIP: could not create a linked directory on this fixture filesystem.");
        }
        string lockedFolder = Prepare("confirmed-lock"), lockedFile = Path.Combine(lockedFolder, stale);
        string? lockedWarning = null;
        using (var locked = new FileStream(lockedFile, FileMode.Open, FileAccess.Read, FileShare.Read)) {
            sent = await Deliver("confirmed-lock", (_, _) => Task.FromResult(confirmation), text => lockedWarning = text);
            Check(sent == confirmation, "a cleanup error changed an already confirmed report to failure");
            if (OperatingSystem.IsWindows())
                Check(File.Exists(lockedFile) && !string.IsNullOrWhiteSpace(lockedWarning), "locked file was removed or no cleanup warning was delivered");
        }

        foreach (string reason in new[] { "network-error", "missing-confirmation", "invalid-confirmation" }) {
            string folder = Prepare(reason);
            string[] originals = Directory.GetFiles(folder, "*", SearchOption.AllDirectories);
            var before = originals.ToDictionary(path => path, File.ReadAllBytes);
            string? archiveName = null;
            bool rejected = false;
            try {
                await Deliver(reason, (report, _) => {
                    archiveName = report.Attachments.Single().Name;
                    if (reason == "network-error") throw new IOException("simulated upload failure");
                    return Task.FromResult(reason == "missing-confirmation" ? "" : "not-a-message-id");
                });
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { rejected = true; }
            Check(rejected && archiveName != null, "delivery failure did not reject " + reason);
            foreach (var (path, bytes) in before)
                Check(File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(bytes), "lost original evidence on " + reason);
            Check(File.Exists(Path.Combine(folder, "report.txt")) && File.Exists(Path.Combine(folder, archiveName!)), "lost local report on " + reason);
        }

        string racing = Prepare("concurrent");
        string changed = Path.Combine(racing, stale), added = Path.Combine(racing, "stale", "nested", "next-capture.jsonl");
        sent = await Deliver("concurrent", (_, _) => {
            File.WriteAllText(changed, "evidence from the next capture");
            File.WriteAllText(added, "{\"next\":true}");
            return Task.FromResult(confirmation);
        });
        Check(sent == confirmation && File.ReadAllText(changed) == "evidence from the next capture" &&
            File.ReadAllText(added) == "{\"next\":true}", "cleanup removed capture data created or modified during delivery");
        Check(File.ReadAllText(outsideSession) == "another session" && File.ReadAllText(outsideReports) == "game-root log stays in place",
            "session cleanup damaged files outside the submitted session");
        Console.WriteLine("PASS: confirmed submission empties only its session; failed or unconfirmed delivery and newer captures retain their evidence.");
    }

    private static bool TryDirectoryLink(string link, string target)
    {
        try {
            if (!OperatingSystem.IsWindows()) {
                Directory.CreateSymbolicLink(link, target);
                return true;
            }
            // Windows junctions can be created by an ordinary tester without developer mode.
            // Passing paths via the child environment keeps them out of the PowerShell code.
            var start = new System.Diagnostics.ProcessStartInfo("powershell.exe") {
                UseShellExecute = false, CreateNoWindow = true
            };
            foreach (string arg in new[] {"-NoProfile", "-NonInteractive", "-Command",
                "$ErrorActionPreference='Stop'; New-Item -ItemType Junction -Path $env:WO_REPORT_TEST_LINK -Target $env:WO_REPORT_TEST_TARGET | Out-Null"})
                start.ArgumentList.Add(arg);
            start.Environment["WO_REPORT_TEST_LINK"] = link;
            start.Environment["WO_REPORT_TEST_TARGET"] = target;
            using var process = System.Diagnostics.Process.Start(start);
            if (process == null) return false;
            if (!process.WaitForExit(10000)) { process.Kill(); process.WaitForExit(); return false; }
            return process.ExitCode == 0 && Directory.Exists(link) && File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.ComponentModel.Win32Exception) {
            return false;
        }
    }

    private static void InstallMetadata(string game, string runtime)
    {
        File.WriteAllText(Path.Combine(game, "log.html"), "<font><b>v1.1.1.13 (64 bit DX11.1)</b></font><br>\n");
        string binaries = Directory.CreateDirectory(Path.Combine(runtime, "bin-exp")).FullName;
        File.Copy(typeof(BugReportSnapshotTests).Assembly.Location, Path.Combine(binaries, "wo_core.dll"));
        File.WriteAllBytes(Path.Combine(binaries, "wo_aux.dll"), [0]);
        File.WriteAllText(Path.Combine(runtime, "wo_packages.ini"),
            "[component.core]\nbinary=bin-exp/wo_core.dll\nenabled=1\n" +
            "[component.auxiliary]\nbinary=bin-exp/wo_aux.dll\nenabled=1\n" +
            "[component.missing]\nbinary=bin-exp/wo_missing.dll\nenabled=1\n" +
            "[component.disabled]\nbinary=bin-exp/wo_disabled.dll\nenabled=0\n");
    }

    private static void CheckLogs(ZipArchive archive)
    {
        string[] high = Lines(archive, Severity), tail = Lines(archive, Tail);
        Check(high.Length == 3 && tail.Length == 10000, "JSONL record counts");
        for (int i = 0; i < tail.Length; i++) {
            using var row = JsonDocument.Parse(tail[i]);
            Check(row.RootElement.GetProperty("world_us").GetInt32() == i + 5, "tail order at " + i);
        }
        int[] indices = [0,7,10004];
        for (int i = 0; i < high.Length; i++) {
            using var row = JsonDocument.Parse(high[i]);
            var json = row.RootElement;
            Check(json.GetProperty("world_us").GetInt32() == indices[i], "severity filtering or order");
            if (i != 1) continue;
            Check(json.EnumerateObject().Count() == 7 && json.GetProperty("sender").GetString() == "core" &&
                json.GetProperty("severity_num").GetInt32() == 2 && json.GetProperty("startup_us").GetInt64() == 4294967303 &&
                json.GetProperty("time").GetString() == "13:00:00" && json.GetProperty("severity_text").GetString() == "ERROR" &&
                json.GetProperty("message").GetString() == SpecialMessage, "seven typed fields and escaped message");
        }
    }

    private static byte[] Read(ZipArchive archive, string name)
    {
        using var stream = archive.GetEntry(name)!.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
    private static string[] Lines(ZipArchive archive, string name) =>
        Encoding.UTF8.GetString(Read(archive, name)).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static void Reject(Action action, string scenario)
    {
        try { action(); }
        catch (IOException) { return; }
        catch (InvalidDataException) { return; }
        throw new Exception("Accepted invalid in-game report: " + scenario);
    }
    private static void Check(bool ok, string scenario)
    {
        if (!ok) throw new Exception("In-game report fixture: " + scenario);
    }
}
