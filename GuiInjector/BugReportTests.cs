using System.Globalization;
using System.Reflection;
using System.Text;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class BugReportTests
{
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static void Reject(Action action) { try { action(); } catch (IOException) { return; } catch (InvalidDataException) { return; } throw new Exception("Invalid bug report accepted."); }
    internal static async Task Run(string root)
    {
        await CheckLauncherReport(root);
        string game = Path.Combine(root,"bug-report"), runtime = Path.Combine(game,"WorldOverhaul");
        var config = InjectorConfiguration.LoadOrCreate(runtime);
        string original = File.ReadAllText(config.FilePath);
        config.SaveDiscordUsername("reporter.test");
        Check(InjectorConfiguration.LoadOrCreate(runtime).Settings.DiscordUsername == "reporter.test", "Username not persisted.");
        Check(File.ReadAllText(config.FilePath) == original.Replace("discord_username=","discord_username=reporter.test")
            && config.Settings.InjectorGuid != Guid.Empty,"Username save changed settings outside its blank row.");
        Reject(() => config.SaveDiscordUsername("name\nfirst_chance=1"));
        Reject(() => config.SaveDiscordUsername(new string('x',81)));
        File.AppendAllText(config.FilePath,"# external edit\n");
        Reject(() => config.SaveDiscordUsername("conflict"));
        Check(File.ReadAllText(config.FilePath).EndsWith("# external edit\n"),"Username overwrote external edit.");
        string logs = Path.Combine(runtime,"logs"); Directory.CreateDirectory(logs);
        File.WriteAllText(Path.Combine(logs,"gui_injector.log"),"launcher diagnostic evidence");
        File.WriteAllText(Path.Combine(logs,"world_overhaul_loader.txt"),"loader evidence");
        File.WriteAllText(Path.Combine(game,"log.html"),"C3D evidence");
        File.WriteAllText(Path.Combine(logs,"crash-old.txt"),"older crash");
        File.SetLastWriteTimeUtc(Path.Combine(logs,"crash-old.txt"),DateTime.UtcNow.AddDays(-1));
        File.WriteAllText(Path.Combine(logs,"crash.txt"),"current crash");
        File.WriteAllText(Path.Combine(logs,"crash.dmp"),"dump is not a text report");
        string png = Path.Combine(game,"private-filename.png");
        File.WriteAllBytes(png,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII="));
        var report = BugReportSubmission.Build(game,"reporter.test","Crash on launch","@everyone Steps to reproduce",config.Settings.InjectorGuid,[png],true);
        Check(report.Attachments.Count == 2 && report.Attachments[0].Name == "screenshot-1.png","Screenshot naming/count incorrect.");
        using (var archive = new ZipArchive(new MemoryStream(report.Attachments[1].Bytes))) {
            Check(archive.GetEntry("crash.txt") != null && archive.GetEntry("errors.txt") != null,"Missing ZIP diagnostics.");
            using var reader = new StreamReader(archive.GetEntry("crash.txt")!.Open());
            Check(reader.ReadToEnd() == "current crash","Wrong crash contents.");
        }
        Check(BugReportSubmission.Build(game,"reporter","Crash on launch","issue",config.Settings.InjectorGuid,[],false).Attachments.Count == 0,"Unchecked logs still collected.");
        Check(BugReportSubmission.Build(Path.Combine(root,"missing-logs"),"reporter","Crash on launch","issue",config.Settings.InjectorGuid,[],true).Attachments.Count == 0,"Missing optional logs block report.");
        Reject(() => BugReportSubmission.Build(game,"","Crash on launch","issue",config.Settings.InjectorGuid,[],false));
        Reject(() => BugReportSubmission.Build(game,"reporter","Crash on launch"," ",config.Settings.InjectorGuid,[],false));
        Reject(() => BugReportSubmission.Build(game,"reporter","Crash on launch","issue",config.Settings.InjectorGuid,Enumerable.Repeat(png,10).ToArray(),false));
        foreach (var title in new[] { "", "   ", "two\nlines", new string('x',81) })
            Reject(() => BugReportSubmission.Build(game,"reporter",title,"details",config.Settings.InjectorGuid,[],false));
        Check(BugReportSubmission.Build(game,"reporter","Title","details",config.Settings.InjectorGuid,Enumerable.Repeat(png,9).ToArray(),true).Attachments.Count == 10,"Ten attachments should fit.");
        Reject(() => BugReportSubmission.Build(game,"reporter","Title","details",config.Settings.InjectorGuid,Enumerable.Repeat(png,10).ToArray(),true));
        string invalid = Path.Combine(game,"invalid.png"); File.WriteAllText(invalid,"not an image");
        Reject(() => BugReportSubmission.Screenshot(invalid,0));
        using (var oversized = File.Create(invalid)) oversized.SetLength(BugReportSubmission.MaxFileBytes + 1);
        Reject(() => BugReportSubmission.Screenshot(invalid,0));
        // The selected branch and the installed component versions come from this
        // installation's files (launcher settings, wo_packages.ini, DLL resources),
        // never from the version feed.
        Directory.CreateDirectory(Path.Combine(runtime,"bin"));
        File.Copy(typeof(InstalledDllVersions).Assembly.Location,Path.Combine(runtime,"WorldOverhaulLoader.dll"),true);
        File.Copy(typeof(InstalledDllVersions).Assembly.Location,Path.Combine(runtime,"bin/package.dll"),true);
        File.WriteAllText(Path.Combine(runtime,ExperimentalPackages.FileName),"\uFEFF[component.core]\nbinary=bin/package.dll\nenabled=1\n[component.disabled]\nenabled=0\nbinary=bin/missing.dll\n",new UTF8Encoding(false));
        string installedVersion = System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(InstalledDllVersions).Assembly.Location).FileVersion!;
        var metadata = BugReportSubmission.Build(game,"reporter","Crash on launch","issue",config.Settings.InjectorGuid,[],false,releaseBranch:"beta");
        string package = Path.Combine("bin","package.dll"), missingDll = Path.Combine("bin","missing.dll");
        Check(metadata.ReleaseBranch == "Beta" && metadata.DllVersions!.Contains("WorldOverhaulLoader.dll " + installedVersion)
            && metadata.DllVersions.Contains(package + " " + installedVersion) && metadata.DllVersions.Contains(missingDll + " Missing file"),
            "Release branch or installed DLL metadata was not read from the installation files.");
        Check(BugReportSubmission.Build(game,"reporter","Crash on launch","issue",config.Settings.InjectorGuid,[],false).ReleaseBranch!.StartsWith("Unavailable"),"Missing release branch was not reported as unavailable.");
        var states = BugReportSubmission.DllVersionSummary([new("bin/core.dll","1.2.3.4",true),new("bin/mod.dll",null,true),new("bin/gone.dll",null,false)],"Could not read the complete DLL list: bad section").Split('\n');
        Check(states is [ "bin/core.dll 1.2.3.4", var unversioned, var missing, var warned ] && unversioned.EndsWith("No version information") && missing.EndsWith("Missing file") && warned.StartsWith("Unavailable:"),
            "DLL metadata states are not explicit.");
        Check(BugReportSubmission.DllVersionSummary([],null).StartsWith("Unavailable:"),"Empty DLL list was not reported as unavailable.");
        var longList = BugReportSubmission.DllVersionSummary(Enumerable.Range(0,300).Select(i => new InstalledDllVersion("bin/component-" + i + ".dll","1.0.0.0",true)).ToList(),null);
        Check(longList.Length <= 1024 && longList.Contains("more not listed"),"Long DLL metadata list was not bounded.");
        Check(BugReportSubmission.Build(game,"reporter","Crash on launch","issue",config.Settings.InjectorGuid,[],true).Attachments.All(file => file.Name != CrashReportAttachment.FileName),
            "An existing crash.dmp produced a dump attachment without an observed crash session.");
        Check(System.Text.RegularExpressions.Regex.IsMatch(report.Code,@"^[A-Z]{2}[0-9]{2}$"),"Report code format incorrect.");
        const string endpoint = "https://discord.com/api/webhooks/123/fake-not-a-real-token";
        var inGameHandler = new FakeHandler();
        using (var inGameClient = new HttpClient(inGameHandler)) {
            var inGame = report with {
                Code = "AB07", InGameSessionId = "13070", Title = "In-game road issue",
                ReportText = "Report number: AB07\nSession ID: 13070\n@everyone\n\nRoad issue.",
                Attachments = [report.Attachments[0] with { Name = "capture.png" }, report.Attachments[1] with { Name = "ab07_13070.zip" }]
            };
            Check(await BugReportSubmission.Send(endpoint,inGame,CancellationToken.None,inGameClient) == "123456","In-game message confirmation lost.");
            using var payload = JsonDocument.Parse(inGameHandler.Payload);
            Check(!payload.RootElement.TryGetProperty("applied_tags",out _),"In-game post sent Discord forum tags.");
            Check(payload.RootElement.GetProperty("thread_name").GetString() == "#AB07 [13070] [In-game road issue]","In-game thread title changed.");
            Check(payload.RootElement.GetProperty("content").GetString() == inGame.ReportText && !payload.RootElement.TryGetProperty("embeds",out _),"In-game post did not use report.txt as its body.");
            Check(payload.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength() == 0,"In-game report could ping Discord.");
            Check(inGameHandler.Calls == 1 && inGameHandler.Url == endpoint + "?wait=true" && inGameHandler.Method == HttpMethod.Post,"In-game thread was not submitted in a single confirmed POST.");
            var uploaded = payload.RootElement.GetProperty("attachments");
            Check(uploaded.GetArrayLength() == inGame.Attachments.Count && inGameHandler.FileCount == inGame.Attachments.Count,"Wrong number of in-game attachments.");
            for (int i = 0; i < inGame.Attachments.Count; i++) {
                var file = inGame.Attachments[i];
                Check(uploaded[i].GetProperty("id").GetInt32() == i && uploaded[i].GetProperty("filename").GetString() == file.Name
                    && inGameHandler.Files.TryGetValue(file.Name,out var bytes) && file.Bytes.SequenceEqual(bytes),"In-game attachment name, index or contents changed.");
            }
            var longer = inGame with { InGameSessionId = new string('s',92) + "🚦", ReportText = new string('x',1999) + "🚦more" };
            await BugReportSubmission.Send(endpoint,longer,CancellationToken.None,inGameClient);
            using var limited = JsonDocument.Parse(inGameHandler.Payload);
            Check(limited.RootElement.GetProperty("thread_name").GetString() == "#AB07 [" + new string('s',92)
                && limited.RootElement.GetProperty("content").GetString() == new string('x',1999),"Discord truncation split a Unicode character or changed the prefix.");
        }
        var handler = new FakeHandler(); using var client = new HttpClient(handler);
        Check(await BugReportSubmission.Send(endpoint,report,CancellationToken.None,client) == "123456","Message confirmation lost.");
        Check(report.Attachments.All(file => handler.Files.TryGetValue(file.Name,out var bytes) && bytes.SequenceEqual(file.Bytes)),"Multipart transport lost or altered individual files.");
        Check(handler.Calls == 1 && handler.Url == endpoint + "?wait=true" && handler.Method == HttpMethod.Post,"Incorrect request or retry.");
        using (var doc = JsonDocument.Parse(handler.Payload)) {
            Check(doc.RootElement.GetProperty("thread_name").GetString() == report.DisplayTitle+" — reporter.test","Forum report has no thread name.");
            Check(doc.RootElement.GetProperty("embeds")[0].GetProperty("fields")[2].GetProperty("value").GetString() == typeof(BugReportSubmission).Assembly.GetName().Version!.ToString(3),"Reported launcher version is stale.");
            Check(doc.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength() == 0,"User input can ping Discord.");
            Check(doc.RootElement.GetProperty("embeds")[0].GetProperty("description").GetString() == report.Description,"Description changed.");
            Check(handler.FileCount == 2 && doc.RootElement.GetProperty("attachments").GetArrayLength() == 2,"Attachments not uploaded.");
        }
        // Fake transport only: the branch, the installed DLL metadata and the dump
        // disclosure travel with the report; no dump exists without an observed crash.
        var metadataReport = BugReportSubmission.Build(game,"reporter","Crash on launch","details",config.Settings.InjectorGuid,[],true,new[]{"crash"},"beta");
        Check(await BugReportSubmission.Send(endpoint,metadataReport,CancellationToken.None,client) == "123456","Metadata report lost its confirmation.");
        Check(handler.Calls == 2,"Metadata report was retried or skipped.");
        using (var doc = JsonDocument.Parse(handler.Payload)) {
            var fields = doc.RootElement.GetProperty("embeds")[0].GetProperty("fields");
            Check(!doc.RootElement.TryGetProperty("applied_tags",out _) && fields[4].GetProperty("name").GetString() == "Categories" &&
                fields[4].GetProperty("value").GetString() == "crash","Launcher post must show the selected categories in the report and omit Discord forum tags.");
            Check(fields[5].GetProperty("name").GetString() == "Release branch" && fields[5].GetProperty("value").GetString() == "Beta","Release branch missing from the sent report.");
            Check(fields[6].GetProperty("name").GetString() == "Installed DLL versions" && fields[6].GetProperty("value").GetString()!.Contains("WorldOverhaulLoader.dll " + installedVersion),"Installed DLL versions missing from the sent report.");
            Check(fields[7].GetProperty("name").GetString() == "Crash dump" && fields[7].GetProperty("value").GetString()!.StartsWith("No crash dump is attached"),"Crash dump disclosure missing from the sent report.");
            Check(doc.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength() == 0 && doc.RootElement.GetProperty("attachments").GetArrayLength() == 1,"Metadata report suppressed mentions or changed the attachment set.");
        }
        // Discord also caps the whole embed at 6000 characters, so a maximum-length
        // description plus maximum-length metadata must still fit with the reporter's
        // own text intact and the shortened diagnostics marked explicitly.
        var maximum = new BugReportPayload("user",new string('t',80),new string('d',4000),config.Settings.InjectorGuid,[],
            new string('l',1024),null,new string('r',1024),new string('v',1024),new string('c',1024));
        Check(await BugReportSubmission.Send(endpoint,maximum,CancellationToken.None,client) == "123456","Maximum-length report lost its confirmation.");
        using (var doc = JsonDocument.Parse(handler.Payload)) {
            var embed = doc.RootElement.GetProperty("embeds")[0];
            string title = embed.GetProperty("title").GetString()!, description = embed.GetProperty("description").GetString()!;
            int total = title.Length + description.Length;
            foreach (var field in embed.GetProperty("fields").EnumerateArray()) {
                string name = field.GetProperty("name").GetString()!, value = field.GetProperty("value").GetString()!;
                Check(value.Length <= BugReportSubmission.MaxFieldValueChars,"Embed field exceeded Discord's per-field limit.");
                total += name.Length + value.Length;
            }
            Check(title == maximum.DisplayTitle && description == new string('d',4000),"Maximum-length reporter text was rewritten.");
            Check(total <= BugReportSubmission.MaxEmbedChars,"Embed exceeded Discord's 6000-character limit: " + total);
            Check(embed.GetProperty("fields").EnumerateArray().Any(field => field.GetProperty("value").GetString()!.Contains(BugReportSubmission.TruncationMarker)),"Shortened metadata was not marked as truncated.");
        }
        handler.Code = HttpStatusCode.BadRequest;
        handler.Body = "{\"message\":\"Webhooks posted to forum channels must have a thread_name or thread_id\",\"code\":220001}";
        try { await BugReportSubmission.Send(endpoint,report,CancellationToken.None,client); throw new Exception("Forum rejection accepted."); }
        catch (IOException ex) { Check(ex.Message.Contains("220001") && ex.Message.Contains("thread_name"),"Discord rejection details lost."); }
        handler.Body = JsonSerializer.Serialize(new { message = endpoint + " fake-not-a-real-token", code = 50035 });
        try { await BugReportSubmission.Send(endpoint,report,CancellationToken.None,client); throw new Exception("Rejection accepted."); }
        catch (IOException ex) { Check(!ex.Message.Contains("fake-not-a-real-token"),"Discord response leaked webhook token."); }
        handler.Body = "<html>gateway error</html>";
        try { await BugReportSubmission.Send(endpoint,report,CancellationToken.None,client); throw new Exception("Rejection accepted."); }
        catch (IOException ex) { Check(ex.Message.Contains("HTTP 400") && !ex.Message.Contains("<html>"),"Non-JSON rejection not handled."); }
        handler.Body = "{\"code\":\"unexpected string\",\"message\":\"Invalid request\"}";
        try { await BugReportSubmission.Send(endpoint,report,CancellationToken.None,client); throw new Exception("Rejection accepted."); }
        catch (IOException ex) { Check(ex.Message.Contains("Invalid request"),"Malformed error code hid rejection."); }
        foreach (var code in new[] { 429,413,404,500 }) {
            handler.Code = (HttpStatusCode)code;
            try { await BugReportSubmission.Send(endpoint,report,CancellationToken.None,client); throw new Exception("HTTP failure accepted."); }
            catch (IOException ex) { Check(!ex.Message.Contains("fake-not-a-real-token"),"Webhook leaked in error."); }
        }
        handler.Code = HttpStatusCode.OK; handler.Body = "{}";
        try { await BugReportSubmission.Send(endpoint,report,CancellationToken.None,client); throw new Exception("Missing confirmation accepted."); } catch (IOException) { }
        handler.Fail = true;
        using var transportLog = new SessionLog(Path.Combine(root,"transport-logging"));
        try { await BugReportSubmission.Send(endpoint,report,CancellationToken.None,client); throw new Exception("Network error accepted."); }
        catch (IOException ex) { Check(!ex.Message.Contains("fake-not-a-real-token"),"Network exception leaked webhook."); }
        Check(!transportLog.Text.Contains("fake-not-a-real-token"),"Automatic first-chance capture leaked webhook.");
        try { throw new InvalidOperationException("Capture resumed after report transport"); } catch (InvalidOperationException) { }
        Check(transportLog.Text.Contains("Capture resumed after report transport"),"Report suppression disabled later first-chance capture.");
        using (var first = new SessionLog(runtime)) first.Write("old-session-marker");
        using (var second = new SessionLog(runtime)) {
            Check(Path.GetFileName(second.FilePath) == "gui_injector.log" && !File.ReadAllText(second.FilePath).Contains("old-session-marker"),"Session log did not overwrite prior run.");
        }
        Console.WriteLine("PASS: bug-report username persistence/conflicts, filtered log ZIP, opt-out/missing logs, screenshots/limits, multipart/mentions, confirmed delivery and HTTP/network errors. Fake HTTP only. Session log overwritten.");
    }
    private static async Task CheckLauncherReport(string root)
    {
        string game = Directory.CreateDirectory(Path.Combine(root, "launcher-form-" + Guid.NewGuid().ToString("N"))).FullName;
        string runtime = Path.Combine(game, "WorldOverhaul");
        string logs = Directory.CreateDirectory(Path.Combine(runtime, "logs")).FullName;
        static string Read(ZipArchive zip, string entry)
        {
            using var reader = new StreamReader(zip.GetEntry(entry)!.Open(), Encoding.UTF8);
            return reader.ReadToEnd();
        }
        DateTime now = DateTime.UtcNow.AddSeconds(-10);
        string Evidence(string name, string contents, DateTime timestamp)
        {
            string file = Path.Combine(logs, name);
            File.WriteAllText(file, contents);
            File.SetLastWriteTimeUtc(file, timestamp);
            return file;
        }
        const string debug = "diagnostics#1#1000000#0#00:00:00#DEBUG#Session ID 13070: read from the save.\n";
        const string error = "core#2#60000000#1000#00:01:00#ERROR#Current issue #2\n";
        string loader = Evidence("world_overhaul_loader.txt", debug + error, now);
        Evidence("world_overhaul_loader_bugreport.txt", "Obsolete frozen Loader snapshot", now);
        Evidence("gui_injector.log", "current launcher log", now);
        Evidence("error_log.txt", "current error log", now);
        Evidence("crash.txt", "latest crash", now);
        string crashDump = Evidence("crash.dmp", "dump data", now);
        Evidence("crash_first.txt", "first crash details", now.AddSeconds(-3));
        Evidence("crash_second.txt", "second crash details", now.AddSeconds(-2));
        Evidence("crash_stale.txt", "unrelated older crash", now.AddDays(-5));
        File.WriteAllText(Path.Combine(game, "log.html"), "<b>v1.1.1.13 (64 bit DX11.1)</b>");
        string gameSession = Directory.CreateDirectory(Path.Combine(runtime, "reports", "13070")).FullName;
        File.WriteAllText(Path.Combine(gameSession, "keep.txt"), "belongs to the game session");
        string screenshot = Path.Combine(game, "screen.png");
        byte[] image = [137,80,78,71,13,10,26,10,9];
        File.WriteAllBytes(screenshot, image);
        string description = "Reproduction steps.\n" + new string('a', 2300);
        var guid = Guid.NewGuid();
        BugReportPayload Build(bool include, params string[] selected) =>
            LauncherBugReport.Build(game, "reporter.test", "crash", description, guid, selected, include, ["crash"], "experimental", null, CancellationToken.None);

        var report = Build(true, screenshot);
        string archiveName = report.Code.ToLowerInvariant() + "_13070.zip";
        Check(report.InGameSessionId == "13070" && report.Attachments.Count == 2 &&
            report.Attachments[0].Bytes.SequenceEqual(image) && report.Attachments[1].Name == archiveName,
            "Launcher report lost latest game session, direct screenshot or named ZIP.");
        Check(report.ReportText?.Contains(description) == true && File.Exists(report.LocalArchivePath), "Complete local launcher report lost.");
        using (var zip = ZipFile.OpenRead(report.LocalArchivePath!)) {
            Check(Read(zip, "report.txt") == report.ReportText && Read(zip, "gui_injector.log") == "current launcher log" &&
                Read(zip, "error_log.txt") == "current error log" && Read(zip, "log.html").Contains("v1.1.1.13"), "Missing current game or launcher diagnostics.");
            var high = Read(zip, InGameReportLog.SeverityName).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var tail = Read(zip, InGameReportLog.TailName).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Check(high.Length == 1 && tail.Length == 2 && high[0] == tail[1] && high[0].Contains("Current issue #2"), "Wrong Loader input or JSONL selection.");
            Check(Read(zip, "crash.txt") == "latest crash" && Read(zip, "crash_first.txt") == "first crash details" &&
                Read(zip,"crash_second.txt") == "second crash details" && Read(zip, "crash.dmp") == "dump data" &&
                zip.GetEntry("crash_stale.txt") == null && zip.GetEntry("world_overhaul_loader_bugreport.txt") == null, "Missing recent evidence or stale crash attached.");
            using var archivedImage = zip.GetEntry(report.Attachments[0].Name)!.Open();
            using var bytes = new MemoryStream();
            archivedImage.CopyTo(bytes);
            Check(bytes.ToArray().SequenceEqual(image), "Archived screenshot differs from direct attachment.");
        }
        var handler = new FakeHandler();
        using var client = new HttpClient(handler);
        const string webhook = "https://discord.com/api/webhooks/123/fake-report-endpoint";
        handler.Code = HttpStatusCode.TooManyRequests;
        try { await BugReportSubmission.Send(webhook, report, CancellationToken.None, client); throw new Exception("Unexpected delivery success"); }
        catch (IOException) { }
        Check(File.Exists(report.LocalArchivePath), "Upload failure discarded the prepared report.");
        handler.Code = HttpStatusCode.OK;
        Check(await BugReportSubmission.Send(webhook, report, CancellationToken.None, client) == "123456", "Launcher report confirmation lost.");
        using (var posted = JsonDocument.Parse(handler.Payload)) {
            Check(!posted.RootElement.TryGetProperty("applied_tags", out _) &&
                report.ReportText!.Contains("Categories: crash" + Environment.NewLine), "Launcher report lost its category text or sent Discord forum tags.");
            Check(posted.RootElement.GetProperty("thread_name").GetString() == $"#{report.Code} [13070] [crash]" &&
                posted.RootElement.GetProperty("content").GetString() == report.ReportText![..2000] &&
                handler.Files[archiveName].SequenceEqual(report.Attachments[1].Bytes), "Launcher post differs from its ZIP/report.txt.");
        }
        LauncherBugReport.ClearConfirmed(game, report);
        Check(!File.Exists(report.LocalArchivePath) && File.Exists(Path.Combine(gameSession, "keep.txt")) &&
            File.ReadAllText(loader) == debug + error && File.ReadAllText(crashDump) == "dump data" && File.ReadAllBytes(screenshot).SequenceEqual(image),
            "Confirmed launcher cleanup removed source evidence or retained its staging archive.");
        var optedOut = Build(false);
        using (var zip = ZipFile.OpenRead(optedOut.LocalArchivePath!))
            Check(optedOut.Attachments.Count == 1 && zip.Entries.Select(e => e.FullName).SequenceEqual(["report.txt"]),
                "Text-only report without logs or screenshots should include only report.txt.");
        File.Delete(Path.Combine(logs, "crash.txt"));
        var dumpOnly = Build(true);
        using (var zip = ZipFile.OpenRead(dumpOnly.LocalArchivePath!)) Check(zip.GetEntry("crash.dmp") != null, "Recent crash.dmp without crash.txt omitted.");
        File.SetLastWriteTimeUtc(crashDump, now.AddDays(-5));
        var stale = Build(true);
        using (var zip = ZipFile.OpenRead(stale.LocalArchivePath!)) Check(zip.GetEntry("crash.dmp") == null, "Stale crash.dmp included.");
        File.Delete(loader);
        var missing = Build(true);
        using (var zip = ZipFile.OpenRead(missing.LocalArchivePath!))
            Check(zip.GetEntry(InGameReportLog.SeverityName)?.Length == 0 && zip.GetEntry(InGameReportLog.TailName)?.Length == 0 &&
                Read(zip, "gui_injector.log") == "current launcher log", "Missing Loader log displaced available launcher diagnostics.");
        Console.WriteLine("PASS: launcher report ZIP, fresh crash files, two JSONL logs, diagnostics opt-out, mock Discord thread and scoped cleanup.");
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        internal int Calls, FileCount; internal string Url = "", Payload = "", Body = "{\"id\":\"123456\"}";
        internal HttpMethod? Method; internal HttpStatusCode Code = HttpStatusCode.OK; internal bool Fail;
        internal Dictionary<string,byte[]> Files = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            Calls++; Url = request.RequestUri!.ToString(); Method = request.Method;
            if (Fail) throw new HttpRequestException("Secret URL: " + Url);
            var parts = (MultipartFormDataContent)request.Content!;
            Payload = await parts.First(x => x.Headers.ContentDisposition!.Name!.Trim('"') == "payload_json").ReadAsStringAsync(token);
            FileCount = parts.Count() - 1;
            Files.Clear();
            foreach (var part in parts.Where(x => x.Headers.ContentDisposition?.FileName != null))
                Files.Add(part.Headers.ContentDisposition!.FileName!.Trim('"'),await part.ReadAsByteArrayAsync(token));
            return new(Code) { Content = new StringContent(Body) };
        }
    }
    internal static void RunUi()
    {
        string game = Path.Combine(AppContext.BaseDirectory,"test-work","bug-ui-" + Guid.NewGuid().ToString("N"));
        string runtime = Path.Combine(game,"WorldOverhaul");
        var config = InjectorConfiguration.LoadOrCreate(runtime); config.SaveDiscordUsername("remembered.name"); config.SaveUiMode(LauncherMode.Player);
        using var cleanup = new UiCleanup(new MainWindow(game, launcherOnly: true));
        var window = cleanup.Window; window.Show(); window.Navigate("bugreport"); Dispatcher.UIThread.RunJobs();
        T Find<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(x => x.Name == name);
        window.UpdateLayout();
        var submit = Find<Button>("BugSubmit");
        var form = (StackPanel)Find<TextBox>("BugDescription").Parent!;
        var corner = submit.TranslatePoint(new Point(submit.Bounds.Width, submit.Bounds.Height), form)!.Value;
        Check(submit.Classes.Contains("launcherAction") && submit.Classes.Contains("launcherSave") &&
            submit.Bounds.Width >= 155 && submit.Bounds.Height >= 40 && Math.Abs(corner.X - form.Bounds.Width) < 1 &&
            Math.Abs(corner.Y - form.Bounds.Height) < 1, "Submit should be a large primary action at the form’s bottom right.");
        Check(!Find<Border>("PreparationFooter").IsEffectivelyVisible, "Report form restored the Play bar.");
        Check(Find<CheckBox>("BugIncludeLogs").IsChecked == true,"Log checkbox not initially checked.");
        Check(Find<CheckBox>("BugIncludeLogs").Content as string == "Include launcher and game logs" &&
            window.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text?.Contains("gui_injector.log") == true),"Launcher log inclusion not disclosed in report form.");
        var username = Find<TextBox>("BugDiscordUsername"); Check(username.Text == "remembered.name","Username not prefilled.");
        username.Text = "updated.name"; Dispatcher.UIThread.RunJobs();
        Check(InjectorConfiguration.LoadOrCreate(runtime).Settings.DiscordUsername == "updated.name","UI username save disconnected.");
        Check(!window.GetVisualDescendants().OfType<TextBox>().Any(x => x.Name == "BugTitle"),"Obsolete issue title remains visible.");
        Find<TextBox>("BugDescription").Text = "Draft survives navigation"; Find<CheckBox>("BugIncludeLogs").IsChecked = false;
        Dispatcher.UIThread.RunJobs(); window.Navigate("home"); window.Navigate("bugreport"); Dispatcher.UIThread.RunJobs();
        Check(Find<TextBox>("BugDescription").Text == "Draft survives navigation" && Find<CheckBox>("BugIncludeLogs").IsChecked == false,"Draft/checkbox lost during navigation.");
        // The report page discloses the observed-session dump, and the logs opt-out
        // excludes it; both are visible before submitting.
        string logs = Path.Combine(runtime,"logs"); Directory.CreateDirectory(logs);
        var dumpStart = DateTimeOffset.UtcNow.AddMinutes(-1); var dumpEnd = DateTimeOffset.UtcNow;
        string crashText = "WorldOverhaulLoader unhandled exception report - format 2\r\nUTC timestamp: " + dumpStart.AddSeconds(10).ToString("yyyy-MM-ddTHH:mm:ss.fffZ",CultureInfo.InvariantCulture) + "\r\nProcess ID: 55; Thread ID: 2\r\nMinidump: written; error=0x00000000\r\nMinidump path: logs/crash.dmp (local; excluded from text report uploads)\r\n";
        File.WriteAllText(Path.Combine(logs,"crash.txt"),crashText,new UTF8Encoding(false));
        string dumpFile = Path.Combine(logs,"crash.dmp");
        File.WriteAllBytes(dumpFile,Enumerable.Range(0,4096).Select(i=>(byte)i).ToArray());
        var observed = CrashReportAttachment.Capture(game,GameSessionMonitor.Classify(55,unchecked((int)0xC0000005),dumpStart,dumpEnd,"earlier report",crashText) with { GameRoot = game });
        typeof(MainWindow).GetField("observedCrash",BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window,observed);
        Find<CheckBox>("BugIncludeLogs").IsChecked = true; Dispatcher.UIThread.RunJobs();
        window.Navigate("home"); window.Navigate("bugreport"); Dispatcher.UIThread.RunJobs();
        string disclosed = Find<TextBlock>("BugLogDetails").Text ?? "";
        Check(disclosed.Contains("crash.dmp") && disclosed.Contains("crash.txt") && !disclosed.Contains("crash-dump.zip"),"ZIP crash contents were not disclosed before submitting: " + disclosed);
        Check(!disclosed.Contains("Dumps are excluded"),"Stale dump-exclusion wording remains.");
        Find<CheckBox>("BugIncludeLogs").IsChecked = false; Dispatcher.UIThread.RunJobs();
        Check((Find<TextBlock>("BugLogDetails").Text ?? "").Contains("crash files are excluded"),"Logs opt-out did not disclose the dump exclusion.");
        Console.WriteLine("PASS: bug-report UI defaults, saved username, connected username persistence, draft/opt-out retention, observed-session dump disclosure. No submission sent.");
    }
    private sealed class UiCleanup(MainWindow window) : IDisposable { internal MainWindow Window = window; public void Dispose() => Window.Close(); }
}
