using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed record BugAttachment(string Name, byte[] Bytes, string MediaType);
internal sealed record BugReportPayload(string Username, string Title, string Description, Guid InjectorGuid, IReadOnlyList<BugAttachment> Attachments, string LogSummary, string[]? Categories = null, string[]? TagIds = null, string? ReleaseBranch = null, string? DllVersions = null, string? CrashDump = null)
{
    // Keep the same reference when this payload is tagged or retried.
    internal string Code { get; init; } = NewCode();
    internal string? InGameSessionId { get; init; }
    internal string? ReportText { get; init; }
    internal string? LocalArchivePath { get; init; }
    internal InGameReportCleanup? LauncherCleanup { get; init; }

    internal static string NewCode() => string.Concat(
        (char)('A' + System.Security.Cryptography.RandomNumberGenerator.GetInt32(26)),
        (char)('A' + System.Security.Cryptography.RandomNumberGenerator.GetInt32(26)),
        (char)('0' + System.Security.Cryptography.RandomNumberGenerator.GetInt32(10)),
        (char)('0' + System.Security.Cryptography.RandomNumberGenerator.GetInt32(10)));
    internal string DisplayTitle => "[#" + Code + "] " + Title;
}

internal static class BugReportSubmission
{
    internal const int MaxFileBytes = 8 * 1024 * 1024;
    internal const int MaxScreenshots = 9;
    // Discord rejects an embed whose title, description and fields exceed 6000
    // characters together, and one field value is limited to 1024 characters.
    internal const int MaxEmbedChars = 6000;
    internal const int MaxFieldValueChars = 1024;
    internal const string TruncationMarker = "… (truncated)";
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };

    internal static string ScreenshotExtension(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".png" or ".jpg" or ".jpeg" or ".webp" or ".gif")) throw new InvalidDataException("Choose PNG, JPEG, WebP or GIF screenshots.");
        return extension;
    }
    internal static byte[] Snapshot(string path, int limit)
    {
        using var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete);
        if (file.Length > limit) throw new IOException(Path.GetFileName(path) + " exceeds the attachment size limit.");
        using var result = new MemoryStream();
        var buffer = new byte[81920]; int read;
        while ((read = file.Read(buffer)) > 0) {
            if (result.Length + read > limit) throw new IOException(Path.GetFileName(path) + " grew beyond the attachment size limit.");
            result.Write(buffer,0,read);
        }
        return result.ToArray();
    }
    internal static BugAttachment Screenshot(string path, int index)
    {
        string extension = ScreenshotExtension(path);
        byte[] bytes = Snapshot(path,MaxFileBytes);
        bool valid = extension switch {
            ".png" => bytes.AsSpan().StartsWith(new byte[] {137,80,78,71,13,10,26,10}),
            ".jpg" or ".jpeg" => bytes.AsSpan().StartsWith(new byte[] {255,216,255}),
            ".gif" => bytes.AsSpan().StartsWith("GIF87a"u8) || bytes.AsSpan().StartsWith("GIF89a"u8),
            ".webp" => bytes.Length >= 12 && bytes.AsSpan(0,4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8,4).SequenceEqual("WEBP"u8),
            _ => false
        };
        if (!valid) throw new InvalidDataException(Path.GetFileName(path) + " is not a supported screenshot image.");
        return new($"screenshot-{index + 1}{extension}",bytes,extension is ".jpg" or ".jpeg" ? "image/jpeg" : "image/" + extension[1..]);
    }
    internal static IReadOnlyList<(string Name,string Path)> LogFiles(string gameRoot, string? loaderLogSnapshot = null)
    {
        string runtime = Configuration.Within(gameRoot,"WorldOverhaul");
        string launcher = Configuration.Within(runtime,"logs/gui_injector.log");
        string loader = loaderLogSnapshot ?? Configuration.Within(runtime,"logs/world_overhaul_loader.txt");
        if (loaderLogSnapshot != null && !File.Exists(loader)) throw new IOException("The in-game report's Loader log snapshot is missing.");
        string c3d = Configuration.Within(gameRoot,"log.html");
        var files = new List<(string,string)>();
        if (File.Exists(launcher)) files.Add(("gui_injector.log",launcher));
        if (File.Exists(loader)) files.Add(("world_overhaul_loader.txt",loader));
        if (File.Exists(c3d)) files.Add(("log.html",c3d));
        string folder = Configuration.Within(runtime,"logs");
        if (Directory.Exists(folder)) {
            // Fixed reports are independent attachments. A newer dated report
            // must never displace the Loader's canonical crash.txt.
            string crashReport = Configuration.Within(runtime,"logs/crash.txt");
            if (File.Exists(crashReport)) files.Add(("crash.txt",crashReport));
            string crashLog = Configuration.Within(runtime,"logs/crash.log");
            if (File.Exists(crashLog)) files.Add(("crash.log",crashLog));
            string? crash = Directory.EnumerateFiles(folder,"crash-*.txt",SearchOption.TopDirectoryOnly)
                .OrderByDescending(File.GetLastWriteTimeUtc).ThenBy(x => x,StringComparer.Ordinal).FirstOrDefault();
            if (crash != null) files.Add((Path.GetFileName(crash),Configuration.Within(runtime,"logs/" + Path.GetFileName(crash))));
        }
        return files;
    }
    internal static BugReportPayload Build(string gameRoot, string username, string title, string description, Guid guid, IReadOnlyList<string> screenshots, bool includeLogs, string[]? categories = null, string? releaseBranch = null, CrashSessionEvidence? crashSession = null, string? loaderLogSnapshot = null)
    {
        username = InjectorConfiguration.ValidateDiscordUsername(username);
        if (username.Length == 0) throw new InvalidDataException("Enter your Discord username.");
        title = title.Trim();
        if (title.Length is < 1 or > 80 || title.Any(char.IsControl)) throw new InvalidDataException("Give the issue a short title using 1 to 80 characters on one line.");
        description = description.Trim();
        if (description.Length is < 1 or > 4000) throw new InvalidDataException("Describe the issue using 1 to 4,000 characters.");
        if (screenshots.Count > MaxScreenshots) throw new InvalidDataException("Attach up to nine screenshots.");
        var attachments = screenshots.Select(Screenshot).ToList();
        string summary = "Not included";
        string dump = "Not included: launcher and game logs were unchecked, which also excludes the crash dump.";
        if (includeLogs) {
            var archive = BugLogArchive.Build(gameRoot,out summary,loaderLogSnapshot: loaderLogSnapshot);
            if (archive != null) attachments.Add(archive);
            // The dump stays a separate attachment so the text-log ZIP keeps its own
            // 10 MB budget. It is offered only for a crash this launcher observed.
            var inspection = CrashReportAttachment.Inspect(gameRoot,crashSession);
            dump = inspection.Detail;
            if (inspection.Ready) attachments.Add(CrashReportAttachment.Build(gameRoot,crashSession!,out dump));
        }
        if (attachments.Count > 10) throw new InvalidDataException("A report can include up to 10 files, including logs and the crash dump. Remove some screenshots or uncheck Include launcher and game logs.");
        if (attachments.Sum(x => (long)x.Bytes.Length) > 24 * 1024 * 1024) throw new InvalidDataException("Attachments exceed the 24 MiB report limit. Remove some screenshots, or uncheck Include launcher and game logs to leave out the log ZIP and crash dump.");
        categories ??= [];
        if (categories.Length > 5 || categories.Distinct().Count() != categories.Length || categories.Any(c => !BugCategories.Names.Contains(c))) throw new InvalidDataException("Select up to five bug categories.");
        return new(username,title,description,guid,attachments,summary,categories,ReleaseBranch:ReleaseBranchSummary(releaseBranch),DllVersions:DescribeInstalledDlls(gameRoot),CrashDump:dump);
    }

    // The selected branch and the installed component versions come from this
    // installation's own files (launcher settings and the DLL resources/configuration),
    // never from the version feed, and unreadable metadata is reported as such.
    internal static string ReleaseBranchSummary(string? branch) => branch switch
    {
        "stable" => "Stable",
        "beta" => "Beta",
        "experimental" => "Experimental",
        null or "" => "Unavailable: no release branch is recorded in config/launcher/settings.ini",
        _ => "Unavailable: config/launcher/settings.ini records an unrecognized release branch"
    };

    internal static string DescribeInstalledDlls(string gameRoot)
    {
        try {
            string root=Configuration.Within(gameRoot,"WorldOverhaul");
            string ini=InjectorConfiguration.SettingsPath(root);
            string branch=File.Exists(ini)?InjectorConfiguration.Parse(File.ReadAllText(ini)).ReleaseBranch:"stable";
            var snapshot = InstalledDllVersions.Read(root,branch);
            return DllVersionSummary(snapshot.Files,snapshot.Warning);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { return "Unavailable: " + ex.Message; }
    }

    internal static string DllVersionSummary(IReadOnlyList<InstalledDllVersion> files, string? warning)
    {
        if (files.Count == 0) return "Unavailable: the selected installation lists no DLL files.";
        // Discord embed field values are limited to 1024 characters.
        const int limit = 1024;
        var lines = new List<string>(); int length = 0;
        for (int i = 0; i < files.Count; i++) {
            string line = files[i].RelativePath + " " + files[i].DisplayVersion;
            if (length + line.Length + 1 > limit - 40) { lines.Add($"… {files.Count - i} more not listed"); break; }
            lines.Add(line); length += line.Length + 1;
        }
        if (warning != null) lines.Add("Unavailable: " + warning);
        return string.Join("\n",lines);
    }
    internal static async Task<string> Send(string webhook, BugReportPayload report, CancellationToken token, HttpClient? client = null)
    {
        using var captureSuppression = SessionLog.SuppressFirstChance();
        if (!Regex.IsMatch(webhook,@"\Ahttps://discord\.com/api/webhooks/[0-9]+/[A-Za-z0-9_-]+\z"))
            throw new InvalidDataException("The bug-report webhook is not configured as a valid Discord endpoint.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        using var request = new HttpRequestMessage(HttpMethod.Post,webhook + "?wait=true");
        using var multipart = new MultipartFormDataContent();
        request.Content = multipart;
        string json = DiscordPost(report);
        multipart.Add(new StringContent(json,Encoding.UTF8,"application/json"),"payload_json");
        for (int i = 0; i < report.Attachments.Count; i++) {
            var file = report.Attachments[i]; var content = new ByteArrayContent(file.Bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue(file.MediaType);
            multipart.Add(content,$"files[{i}]",file.Name);
        }
        try {
            using var response = await (client ?? Client).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new IOException("Discord is rate-limiting reports. Please wait before submitting again.");
            if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge)
                throw new IOException(report.InGameSessionId is null
                    ? "Discord rejected the attachment size. Remove screenshots or disable logs and try again."
                    : "Discord rejected the size of the report ZIP or its screenshots.");
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound) throw new IOException("The bug-report webhook is unavailable. Please contact the mod team.");
            if (response.StatusCode != HttpStatusCode.OK) {
                string detail = await RejectionDetail(response.Content,webhook,timeout.Token);
                throw new IOException($"Discord returned HTTP {(int)response.StatusCode}{detail}. Your draft has been kept.");
            }
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var body = new MemoryStream(); var buffer = new byte[4096]; int read;
            while ((read = await stream.ReadAsync(buffer,timeout.Token)) != 0) {
                if (body.Length + read > 64 * 1024) throw new IOException("Discord's confirmation was too large. Check the channel before retrying.");
                body.Write(buffer,0,read);
            }
            using var doc = JsonDocument.Parse(body.ToArray());
            if (!doc.RootElement.TryGetProperty("id",out var id) || id.ValueKind != JsonValueKind.String || !ulong.TryParse(id.GetString(),out _))
                throw new IOException("Discord did not provide a message confirmation. Check the channel before retrying.");
            return id.GetString()!;
        }
        catch (OperationCanceledException) { throw new IOException("Submission was cancelled or timed out. Delivery is uncertain; check Discord before retrying. Your draft has been kept."); }
        catch (HttpRequestException) { throw new IOException("Could not confirm delivery to Discord. Check your connection and the channel before retrying. Your draft has been kept."); }
        catch (JsonException) { throw new IOException("Discord's confirmation could not be read. Check the channel before retrying."); }
    }

    private static string DiscordPost(BugReportPayload report)
    {
        var applied_tags = report.TagIds ?? Array.Empty<string>();
        var allowed_mentions = new { parse = Array.Empty<string>() };
        var attachments = report.Attachments.Select((file, index) => new { id = index, filename = file.Name }).ToArray();
        if (report.InGameSessionId is { } sessionId)
        {
            string body = report.ReportText ?? throw new InvalidDataException("The in-game report text is missing.");
            return JsonSerializer.Serialize(new {
                thread_name = DiscordPrefix($"#{report.Code} [{sessionId}] [{report.Title}]", 100),
                content = DiscordPrefix(body, 2000),
                applied_tags, allowed_mentions, attachments
            });
        }
        return JsonSerializer.Serialize(new {
            thread_name = string.Concat((report.DisplayTitle + " — " + report.Username).EnumerateRunes().Take(100).Select(r => r.ToString())),
            applied_tags, allowed_mentions,
            embeds = new[] { new { title = report.DisplayTitle, description = report.Description,
                timestamp = DateTimeOffset.UtcNow.ToString("O"),
                fields = Fields(report) } },
            attachments
        });
    }

    private static string DiscordPrefix(string text, int limit)
    {
        if (text.Length <= limit) return text;
        int end = char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit;
        return text[..end];
    }

    private static object[] Fields(BugReportPayload report)
    {
        var fields = new List<(string Name, string Value, bool Verbose)>
        {
            ("Discord username", FieldValue(report.Username), false),
            ("Launcher ID", report.InjectorGuid.ToString("D"), false),
            ("Launcher version", typeof(BugReportSubmission).Assembly.GetName().Version?.ToString(3) ?? "unknown", false),
            ("Logs", FieldValue(report.LogSummary), true),
            ("Categories", report.Categories is { Length: > 0 } ? FieldValue(string.Join(", ",report.Categories)) : "Not specified", false),
            ("Release branch", FieldValue(report.ReleaseBranch), false),
            ("Installed DLL versions", FieldValue(report.DllVersions), true),
            ("Crash dump", FieldValue(report.CrashDump), false)
        };
        FitEmbed(report.DisplayTitle,report.Description,fields);
        return fields.Select(field => (object)new { name = field.Name, value = field.Value }).ToArray();
    }

    // Keep the whole embed inside Discord's character budget by shortening the
    // verbose diagnostics, longest first, with an explicit marker. The reporter's
    // title and description are never rewritten: their validation already bounds
    // them, and the remaining budget always covers every field name plus a marker.
    private static void FitEmbed(string title, string description, List<(string Name, string Value, bool Verbose)> fields)
    {
        int budget = MaxEmbedChars - title.Length - description.Length;
        int Total() => fields.Sum(field => field.Name.Length + field.Value.Length);
        var order = Enumerable.Range(0,fields.Count)
            .OrderBy(index => fields[index].Verbose ? 0 : 1)
            .ThenByDescending(index => fields[index].Value.Length)
            .ThenBy(index => fields[index].Name,StringComparer.Ordinal)
            .ToArray();
        foreach (int index in order)
        {
            int excess = Total() - budget;
            if (excess <= 0) return;
            var (name,value,verbose) = fields[index];
            int keep = Math.Max(0,value.Length - excess - TruncationMarker.Length);
            string trimmed = keep == 0 ? TruncationMarker : value[..keep] + TruncationMarker;
            if (trimmed.Length >= value.Length) continue;
            fields[index] = (name,trimmed,verbose);
        }
    }

    private static string FieldValue(string? value)
    {
        string text = string.IsNullOrWhiteSpace(value) ? "Unavailable" : value;
        return text.Length <= MaxFieldValueChars ? text : text[..(MaxFieldValueChars - TruncationMarker.Length)] + TruncationMarker;
    }

    private static async Task<string> RejectionDetail(HttpContent content, string webhook, CancellationToken token)
    {
        await using var stream = await content.ReadAsStreamAsync(token);
        using var body = new MemoryStream(); var buffer = new byte[4096]; int read;
        while ((read = await stream.ReadAsync(buffer,token)) != 0) {
            if (body.Length + read > 64 * 1024) return "";
            body.Write(buffer,0,read);
        }
        try {
            using var doc = JsonDocument.Parse(body.ToArray());
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return "";
            string code = doc.RootElement.TryGetProperty("code",out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? $" (code {number})" : "";
            if (!doc.RootElement.TryGetProperty("message",out var message) || message.ValueKind != JsonValueKind.String) return code;
            string text = (message.GetString() ?? "").Replace(webhook,"[webhook]",StringComparison.Ordinal)
                .Replace(webhook[(webhook.LastIndexOf('/') + 1)..],"[redacted]",StringComparison.Ordinal);
            text = Regex.Replace(text,@"https://discord(?:app)?\.com/api/webhooks/[^\s""<>]+","[webhook]");
            text = new string(text.Where(c => !char.IsControl(c)).ToArray());
            return code + (text.Length == 0 ? "" : ": " + text[..Math.Min(text.Length,400)]);
        }
        catch (JsonException) { return ""; }
    }
}
