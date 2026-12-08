using System.Collections.Immutable;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class WorkshopRulesTests
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Reject(Action action)
    {
        try { action(); } catch (Exception ex) when (ex is InvalidDataException or JsonException) { return; }
        throw new Exception("Invalid Workshop rules accepted.");
    }
    // Existing ID-only fixtures represent content; object fixtures exercise explicit types.
    private static byte[] Json(string required, string incompatible)
    {
        using var doc = JsonDocument.Parse(required);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
            required = JsonSerializer.Serialize(doc.RootElement.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String
                ? (object)new { id = e.GetString(), type = "content" } : e));
        return Encoding.UTF8.GetBytes("{\"schemaVersion\":4,\"requiredWorkshopIds\":" + required + ",\"incompatibleWorkshopIds\":" + incompatible + "}");
    }
    private sealed class Handler(Func<HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Check(request.RequestUri!.Scheme == "https" && request.Headers.Accept.Any(a => a.MediaType == "application/json"),"Unexpected feed request.");
            return Task.FromResult(response());
        }
    }

    internal static async Task Run(string root)
    {
        string configRoot = Path.Combine(root,"remote-rules");
        var config = InjectorConfiguration.LoadOrCreate(configRoot);
        var preservedComments = File.ReadAllLines(config.FilePath).Where(line => line.TrimStart().StartsWith('#')).ToArray();
        var first = WorkshopRulesFeed.Parse(Json("[\"42\",\"43\"]","[\"99\"]"));
        Check(config.SaveWorkshopRules(first),"Initial rules did not update INI.");
        string saved = File.ReadAllText(config.FilePath);
        Check(preservedComments.All(line => saved.Contains(line,StringComparison.Ordinal)) && saved.Contains("steam_auto_refresh=1") && config.Settings.RequiredWorkshopIds.SetEquals(new ulong[]{42,43}),"Sync lost comments/settings or failed to update memory.");
        var time = File.GetLastWriteTimeUtc(config.FilePath);
        Check(!config.SaveWorkshopRules(WorkshopRulesFeed.Parse(Json("[\"43\",\"42\"]","[\"99\"]"))) && File.GetLastWriteTimeUtc(config.FilePath) == time && File.ReadAllText(config.FilePath) == saved,"Equivalent lists rewrote the config.");
        // Combined local requirements are built from the two validated feeds.
        // Only version.json supplies the component type and package version.
        var typed = first with {
            RequiredMods = first.RequiredMods.SetItem(42,RequiredWorkshopType.Component),
            ComponentVersions = first.ComponentVersions.Add(42,"1.0.0")
        };
        const string retired = """{"schemaVersion":3,"requiredWorkshopIds":[{"id":"42","type":"component","version":"1.0.0"}],"incompatibleWorkshopIds":[]}""";
        Reject(() => WorkshopRulesFeed.Parse(Encoding.UTF8.GetBytes(retired)));
        Reject(() => WorkshopRulesFeed.Parse(Encoding.UTF8.GetBytes(retired.Replace("\"schemaVersion\":3","\"schemaVersion\":4"))));
        Check(config.SaveWorkshopRules(typed),"Type-only change was ignored.");
        Check(File.ReadAllText(config.FilePath).Contains("required_workshop_id=42 COMPONENT") && InjectorConfiguration.LoadOrCreate(configRoot).Settings.RequiredWorkshopMods[42] == RequiredWorkshopType.Component,"Required type lost on INI round trip.");
        Check(!config.SaveWorkshopRules(typed),"Equal typed rules rewrote configuration.");
        var nextVersion = typed with { ComponentVersions = typed.ComponentVersions.SetItem(42,"1.0.1") };
        Check(config.SaveWorkshopRules(nextVersion) && InjectorConfiguration.LoadOrCreate(configRoot).Settings.ComponentVersions[42] == "1.0.1","Version-only change did not survive INI reload.");
        foreach (string badVersion in new[]{"[{\"id\":\"42\",\"type\":\"component\"}]","[{\"id\":\"42\",\"type\":\"content\",\"version\":\"1\"}]","[{\"id\":\"42\",\"type\":\"component\",\"version\":\"../bad\"}]"})
            Reject(() => WorkshopRulesFeed.Parse(Json(badVersion,"[]")));
        string typedSaved = File.ReadAllText(config.FilePath);
        Reject(() => WorkshopRulesFeed.Parse(Encoding.UTF8.GetBytes("{\"schemaVersion\":2,\"requiredWorkshopIds\":[\"42\"],\"incompatibleWorkshopIds\":[]}")));
        foreach (string bad in new[]{"[{\"id\":\"42\"}]", "[{\"id\":\"42\",\"type\":null}]", "[{\"id\":\"42\",\"type\":\"unknown\"}]", "[{\"id\":\"42\",\"type\":\"Component\"}]", "[{\"id\":\"42\",\"type\":\"content\",\"type\":\"component\"}]", "[{\"id\":\"42\",\"type\":\"content\",\"extra\":true}]", "[{\"id\":\"42\",\"type\":\"content\"},{\"id\":\"42\",\"type\":\"component\"}]"})
            Reject(() => config.SaveWorkshopRules(WorkshopRulesFeed.Parse(Json(bad,"[]"))));
        Check(File.ReadAllText(config.FilePath) == typedSaved && config.Settings.RequiredWorkshopMods[42] == RequiredWorkshopType.Component,"Invalid type changed populated rules.");
        config.SaveFirstChance(true);
        Check(config.SaveWorkshopRules(WorkshopRulesFeed.Parse(Json("[\"99\"]","[\"42\"]"))) && config.Settings.FirstChance,"Replace/removal across both lists failed or changed a preference.");
        Check(config.Settings.RequiredWorkshopIds.SetEquals(new ulong[]{99}) && config.Settings.IncompatibleWorkshopIds.SetEquals(new ulong[]{42}),"Rule removals were merged instead of replaced.");
        Check(config.SaveWorkshopRules(WorkshopRulesFeed.Parse(Json("[]","[]"))) && config.Settings.RequiredWorkshopIds.Count == 0 && !File.ReadAllText(config.FilePath).Split('\n').Any(l => l.StartsWith("required_workshop_id=")),"Empty remote rules failed to clear active entries.");
        foreach (byte[] bad in new[]{Encoding.UTF8.GetBytes("{}"),Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"schemaVersion\":1,\"requiredWorkshopIds\":[],\"incompatibleWorkshopIds\":[]}"),Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"requiredWorkshopIds\":[],\"incompatibleWorkshopIds\":[]}"),Json("[42]","[]"),Json("[\"0\"]","[]"),Json("[\"01\"]","[]"),Json("[\"18446744073709551616\"]","[]"),Json("[\"42\",\"42\"]","[]"),Json("[\"42\"]","[\"42\"]"),Json("null","[]"),Encoding.UTF8.GetBytes("<html>Unavailable</html>")})
            Reject(() => config.SaveWorkshopRules(WorkshopRulesFeed.Parse(bad)));
        Check(config.Settings.RequiredWorkshopIds.Count == 0,"Invalid JSON changed settings.");
        saved = File.ReadAllText(config.FilePath);
        Reject(() => config.SaveWorkshopRules(new(Enumerable.Range(1,10000).ToImmutableDictionary(i => (ulong)i,_ => RequiredWorkshopType.Content),ImmutableHashSet<ulong>.Empty)));
        Check(File.ReadAllText(config.FilePath) == saved,"Oversized INI update was written.");
        File.AppendAllText(config.FilePath,"# External edit\n");
        bool conflict = false; try { config.SaveWorkshopRules(first); } catch (IOException) { conflict = true; }
        Check(conflict && File.ReadAllText(config.FilePath) == saved + "# External edit\n","Sync overwrote an external edit.");
        using var success = new HttpClient(new Handler(() => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Json("[\"42\"]","[]")) }));
        Check((await WorkshopRulesFeed.Download("https://example.test/workshop.json",CancellationToken.None,success)).Required.Contains(42),"HTTP feed parsing failed.");
        foreach (var code in new[]{HttpStatusCode.NotFound,HttpStatusCode.ServiceUnavailable,HttpStatusCode.Redirect})
        {
            using var client = new HttpClient(new Handler(() => new(code) { Content = new StringContent("Unavailable") }));
            bool rejected = false;
            try { await WorkshopRulesFeed.Download("https://example.test/workshop.json",CancellationToken.None,client); } catch (HttpRequestException) { rejected = true; }
            Check(rejected,"Failed HTTP response accepted.");
        }
        using var large = new HttpClient(new Handler(() => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[WorkshopRulesFeed.MaxBytes + 1]) }));
        bool tooLarge = false; try { await WorkshopRulesFeed.Download("https://example.test/workshop.json",CancellationToken.None,large); } catch (InvalidDataException) { tooLarge = true; }
        Check(tooLarge,"Oversized HTTP body accepted.");
        bool cancelled = false; try { await WorkshopRulesFeed.Download("https://example.test/workshop.json",new CancellationToken(true),success); } catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled,"Cancellation ignored.");
        // Start with populated rules: failed retrieval must preserve both disk and memory.
        config = InjectorConfiguration.LoadOrCreate(configRoot);
        config.SaveWorkshopRules(first);
        string populated = File.ReadAllText(config.FilePath);
        var populatedTime = File.GetLastWriteTimeUtc(config.FilePath);
        var failures = new List<Func<HttpResponseMessage>>
        {
            () => throw new HttpRequestException("Simulated DNS/connection failure"),
            () => throw new TaskCanceledException("Simulated timeout"),
        };
        foreach (var code in new[]{HttpStatusCode.NoContent,HttpStatusCode.PartialContent,HttpStatusCode.NotModified,HttpStatusCode.Forbidden,HttpStatusCode.NotFound,HttpStatusCode.TooManyRequests,HttpStatusCode.InternalServerError,HttpStatusCode.ServiceUnavailable})
            failures.Add(() => new(code) { Content = new ByteArrayContent(Json("[]","[]")) });
        foreach (string body in new[]{"", " ", "{}", "null", "[]", "<html>Unavailable</html>", "{\"schemaVersion\":1,\"requiredWorkshopIds\":[]}", "{\"schemaVersion\":1,\"requiredWorkshopIds\":[],\"incompatibleWorkshopIds\":null}"})
            failures.Add(() => new(HttpStatusCode.OK) { Content = new StringContent(body) });
        foreach (var failure in failures)
        {
            using var failedClient = new HttpClient(new Handler(failure));
            bool rejected = false;
            try
            {
                var downloaded = await WorkshopRulesFeed.Download("https://example.test/workshop.json",CancellationToken.None,failedClient);
                config.SaveWorkshopRules(downloaded);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidDataException or JsonException) { rejected = true; }
            Check(rejected && config.Settings.RequiredWorkshopIds.SetEquals(first.Required) && config.Settings.IncompatibleWorkshopIds.SetEquals(first.Incompatible)
                  && File.ReadAllText(config.FilePath) == populated && File.GetLastWriteTimeUtc(config.FilePath) == populatedTime,
                  "Unreachable/invalid response cleared or rewrote populated rules.");
        }
        using var explicitlyEmpty = new HttpClient(new Handler(() => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Json("[]","[]")) }));
        Check(config.SaveWorkshopRules(await WorkshopRulesFeed.Download("https://example.test/workshop.json",CancellationToken.None,explicitlyEmpty))
              && config.Settings.RequiredWorkshopIds.Count == 0 && config.Settings.IncompatibleWorkshopIds.Count == 0,
              "A reachable, valid JSON with explicit empty arrays did not clear the lists.");
        Console.WriteLine("PASS: populated rules survive unreachable, timeout, non-200, empty-body and incomplete JSON responses; only HTTP 200 with explicit empty arrays clears them.");
        Console.WriteLine("PASS: hosted-rule parsing, semantic no-op, additions/removals, empty clears, invalid/oversized/conflicting updates, HTTP failures and cancellation. Fake HTTP only.");
    }
}
