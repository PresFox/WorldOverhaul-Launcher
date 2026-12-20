using System.Collections.Immutable;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal static class WorkshopRulesTests
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Reject(Action action)
    {
        try { action(); } catch (Exception ex) when (ex is InvalidDataException or JsonException) { return; }
        throw new Exception("Invalid Workshop rules accepted.");
    }
    private const string CatalogueUrl = "https://example.test/version.json";
    private static byte[] Json(string required, string incompatible)
    {
        var catalogue = StableBetaFeedTests.Document();
        using var entries = JsonDocument.Parse(required);
        catalogue["requiredWorkshopIds"] = entries.RootElement.ValueKind == JsonValueKind.Array
            ? JsonSerializer.SerializeToNode(entries.RootElement.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String
                ? (object)new { id = e.GetString(), type = "content" } : e))
            : JsonNode.Parse(required);
        catalogue["incompatibleWorkshopIds"] = JsonNode.Parse(incompatible);
        return JsonSerializer.SerializeToUtf8Bytes(catalogue);
    }
    private static WorkshopRules Rules(byte[] json) => InjectorVersionFeed.Parse(json).WorkshopRules!;
    private static async Task<WorkshopRules> Download(HttpClient client,CancellationToken token = default)
    {
        var settings = new InjectorSettings { VersionUrl = CatalogueUrl };
        return (await InjectorVersionFeed.Download(settings,token,client)).WorkshopRules!;
    }
    private sealed class Handler(Func<HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Check(request.RequestUri!.AbsoluteUri == CatalogueUrl && request.Headers.Accept.Any(a => a.MediaType == "application/json"),"Unexpected feed request.");
            return Task.FromResult(response());
        }
    }

    internal static async Task Run(string root)
    {
        string configRoot = Path.Combine(root,"remote-rules");
        var config = InjectorConfiguration.LoadOrCreate(configRoot);
        var preservedComments = File.ReadAllLines(config.FilePath).Where(line => line.TrimStart().StartsWith('#')).ToArray();
        var first = Rules(Json("[\"42\",\"43\"]","[\"99\"]"));
        Check(config.SaveWorkshopRules(first),"Initial rules did not update INI.");
        string saved = File.ReadAllText(config.FilePath);
        Check(preservedComments.All(line => saved.Contains(line,StringComparison.Ordinal)) && saved.Contains("steam_auto_refresh=1") && config.Settings.RequiredWorkshopIds.SetEquals(new ulong[]{42,43}),"Sync lost comments/settings or failed to update memory.");
        var time = File.GetLastWriteTimeUtc(config.FilePath);
        Check(!config.SaveWorkshopRules(Rules(Json("[\"43\",\"42\"]","[\"99\"]"))) && File.GetLastWriteTimeUtc(config.FilePath) == time && File.ReadAllText(config.FilePath) == saved,"Equivalent lists rewrote the config.");
        // Branch packages supply the version when a local requirement becomes a component.
        var typed = first with {
            RequiredMods = first.RequiredMods.SetItem(42,RequiredWorkshopType.Component),
            ComponentVersions = first.ComponentVersions.Add(42,"1.0.0")
        };
        const string retired = """{"schemaVersion":4,"requiredWorkshopIds":[{"id":"42","type":"content"}],"incompatibleWorkshopIds":[]}""";
        Reject(() => Rules(Encoding.UTF8.GetBytes(retired)));
        Check(config.SaveWorkshopRules(typed),"Type-only change was ignored.");
        Check(File.ReadAllText(config.FilePath).Contains("required_workshop_id=42 COMPONENT") && InjectorConfiguration.LoadOrCreate(configRoot).Settings.RequiredWorkshopMods[42] == RequiredWorkshopType.Component,"Required type lost on INI round trip.");
        Check(!config.SaveWorkshopRules(typed),"Equal typed rules rewrote configuration.");
        var nextVersion = typed with { ComponentVersions = typed.ComponentVersions.SetItem(42,"1.0.1") };
        Check(config.SaveWorkshopRules(nextVersion) && InjectorConfiguration.LoadOrCreate(configRoot).Settings.ComponentVersions[42] == "1.0.1","Version-only change did not survive INI reload.");
        foreach (string badVersion in new[]{"[{\"id\":\"42\",\"type\":\"component\"}]","[{\"id\":\"42\",\"type\":\"content\",\"version\":\"1\"}]","[{\"id\":\"42\",\"type\":\"component\",\"version\":\"../bad\"}]"})
            Reject(() => Rules(Json(badVersion,"[]")));
        string typedSaved = File.ReadAllText(config.FilePath);
        foreach (string bad in new[]{"[{\"id\":\"42\"}]", "[{\"id\":\"42\",\"type\":null}]", "[{\"id\":\"42\",\"type\":\"unknown\"}]", "[{\"id\":\"42\",\"type\":\"Component\"}]", "[{\"id\":\"42\",\"type\":\"content\",\"type\":\"component\"}]", "[{\"id\":\"42\",\"type\":\"content\",\"extra\":true}]", "[{\"id\":\"42\",\"type\":\"content\"},{\"id\":\"42\",\"type\":\"component\"}]"})
            Reject(() => config.SaveWorkshopRules(Rules(Json(bad,"[]"))));
        Check(File.ReadAllText(config.FilePath) == typedSaved && config.Settings.RequiredWorkshopMods[42] == RequiredWorkshopType.Component,"Invalid type changed populated rules.");
        config.SaveFirstChance(true);
        Check(config.SaveWorkshopRules(Rules(Json("[\"99\"]","[\"42\"]"))) && config.Settings.FirstChance,"Replace/removal across both lists failed or changed a preference.");
        Check(config.Settings.RequiredWorkshopIds.SetEquals(new ulong[]{99}) && config.Settings.IncompatibleWorkshopIds.SetEquals(new ulong[]{42}),"Rule removals were merged instead of replaced.");
        Check(config.SaveWorkshopRules(Rules(Json("[]","[]"))) && config.Settings.RequiredWorkshopIds.Count == 0 &&
            config.Settings.IncompatibleWorkshopIds.Count == 0,"Empty remote rules failed to clear active entries.");
        foreach (string key in new[] { "required_workshop_id=", "incompatible_workshop_id=" })
            Check(File.ReadAllLines(config.FilePath).Where(l => l.StartsWith(key)).SequenceEqual([key]),
                "Clearing Workshop rules must leave one blank row for " + key);
        foreach (byte[] bad in new[]{Json("[42]","[]"),Json("[\"0\"]","[]"),Json("[\"01\"]","[]"),Json("[\"18446744073709551616\"]","[]"),Json("[\"42\",\"42\"]","[]"),Json("[\"42\"]","[\"42\"]"),Json("null","[]"),Json("[]","null"),Json("[]","[42]"),Json("[]","[\"99\",\"99\"]")})
            Reject(() => config.SaveWorkshopRules(Rules(bad)));
        Check(config.Settings.RequiredWorkshopIds.Count == 0,"Invalid JSON changed settings.");
        saved = File.ReadAllText(config.FilePath);
        Reject(() => config.SaveWorkshopRules(new(Enumerable.Range(1,10000).ToImmutableDictionary(i => (ulong)i,_ => RequiredWorkshopType.Content),ImmutableHashSet<ulong>.Empty)));
        Check(File.ReadAllText(config.FilePath) == saved,"Oversized INI update was written.");
        File.AppendAllText(config.FilePath,"# External edit\n");
        bool conflict = false; try { config.SaveWorkshopRules(first); } catch (IOException) { conflict = true; }
        Check(conflict && File.ReadAllText(config.FilePath) == saved + "# External edit\n","Sync overwrote an external edit.");
        using var success = new HttpClient(new Handler(() => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Json("[\"42\"]","[]")) }));
        Check((await Download(success)).Required.Contains(42),"HTTP feed parsing failed.");
        foreach (var code in new[]{HttpStatusCode.NotFound,HttpStatusCode.ServiceUnavailable,HttpStatusCode.Redirect})
        {
            using var client = new HttpClient(new Handler(() => new(code) { Content = new StringContent("Unavailable") }));
            bool rejected = false;
            try { await Download(client); } catch (HttpRequestException) { rejected = true; }
            Check(rejected,"Failed HTTP response accepted.");
        }
        using var large = new HttpClient(new Handler(() => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[BackendFeed.MaxBytes + 1]) }));
        bool tooLarge = false; try { await Download(large); } catch (InvalidDataException) { tooLarge = true; }
        Check(tooLarge,"Oversized HTTP body accepted.");
        bool cancelled = false; try { await Download(success,new CancellationToken(true)); } catch (OperationCanceledException) { cancelled = true; }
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
        var noRequired = JsonNode.Parse(Json("[]","[]"))!.AsObject();
        noRequired.Remove("requiredWorkshopIds");
        var noBranches = JsonNode.Parse(Json("[]","[]"))!.AsObject();
        noBranches.Remove("branches");
        foreach (string body in new[]{"", " ", "{}", "null", "[]", "<html>Unavailable</html>", noRequired.ToJsonString(), noBranches.ToJsonString(), Encoding.UTF8.GetString(Json("[]","null"))})
            failures.Add(() => new(HttpStatusCode.OK) { Content = new StringContent(body) });
        foreach (var failure in failures)
        {
            using var failedClient = new HttpClient(new Handler(failure));
            bool rejected = false;
            try
            {
                var downloaded = await Download(failedClient);
                config.SaveWorkshopRules(downloaded);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidDataException or JsonException) { rejected = true; }
            Check(rejected && config.Settings.RequiredWorkshopIds.SetEquals(first.Required) && config.Settings.IncompatibleWorkshopIds.SetEquals(first.Incompatible)
                  && File.ReadAllText(config.FilePath) == populated && File.GetLastWriteTimeUtc(config.FilePath) == populatedTime,
                  "Unreachable/invalid response cleared or rewrote populated rules.");
        }
        using var explicitlyEmpty = new HttpClient(new Handler(() => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Json("[]","[]")) }));
        Check(config.SaveWorkshopRules(await Download(explicitlyEmpty))
              && config.Settings.RequiredWorkshopIds.Count == 0 && config.Settings.IncompatibleWorkshopIds.Count == 0,
              "A reachable, valid JSON with explicit empty arrays did not clear the lists.");
        Console.WriteLine("PASS: populated rules survive unreachable, timeout, non-200, empty-body and incomplete JSON responses; only HTTP 200 with explicit empty arrays clears them.");
        Console.WriteLine("PASS: hosted-rule parsing, semantic no-op, additions/removals, empty clears, invalid/oversized/conflicting updates, HTTP failures and cancellation. Fake HTTP only.");
    }
}
