using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal static class InjectorVersionTests
{
    private const string PublicVersionUrl = "https://presfox.github.io/WorldOverhaul-Launcher/version.json";
    private const string Backup = "https://backup.example/site/";
    private static void Check(bool success, string detail) { if (!success) throw new Exception(detail); }

    private sealed class Handler(Func<string,HttpResponseMessage> respond) : HttpMessageHandler
    {
        internal List<string> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Check(request.Method == HttpMethod.Get && request.Headers.Authorization == null,
                "Public feed reads must be anonymous GET requests.");
            string address = request.RequestUri!.AbsoluteUri;
            Requests.Add(address);
            return Task.FromResult(respond(address));
        }
    }

    private static InjectorVersionInfo Parse(JsonObject document) =>
        InjectorVersionFeed.Parse(JsonSerializer.SerializeToUtf8Bytes(document));

    private static void Reject(string json, string detail)
    {
        try { InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(json)); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException) { return; }
        throw new Exception("Invalid release metadata accepted: " + detail);
    }

    internal static async Task Run(string root)
    {
        InstalledDllVersionTests.Run(root);
        var document = StableBetaFeedTests.Document();
        document["requiredWorkshopIds"] = JsonNode.Parse("""[{"id":"301","type":"content"}]""");
        document["incompatibleWorkshopIds"] = JsonNode.Parse("""["302"]""");
        var info = Parse(document);
        Check(info.LauncherPackage is { WorkshopId: 201, Version: "1.2.3" }
            && info.Branches!.Keys.ToHashSet().SetEquals(new[]{"stable","beta"}), "Shared launcher or branch catalogues were lost.");
        Check(ReleaseVersions.Parse("0.10.0") > ReleaseVersions.Parse("0.9.0"),"Versions compared lexically.");
        Check(ReleaseVersions.ReadFile(Path.Combine(root,"missing.dll")) is null,"Missing file has a fabricated version.");

        var unpublished = document.DeepClone().AsObject();
        foreach (string field in new[]{ "workshopId","version","manifestSha256" }) unpublished["launcherPackage"]![field] = "";
        var empty = Parse(unpublished);
        Check(empty.LauncherPackage is null,"An unpublished launcher was advertised as an available update.");
        foreach (string field in new[]{ "injector","releaseUrl","version","downloadUrl" })
        {
            var invalid = document.DeepClone().AsObject();
            invalid[field] = field == "injector" ? JsonSerializer.SerializeToNode(new { version="1.2.3", downloadUrl="" }) : JsonValue.Create("");
            Reject(invalid.ToJsonString(),"retired installer field " + field);
        }

        Check(info.Banner is null && info.Bughook == "", "Optional banner and report destination should default to empty.");
        var optional = document.DeepClone().AsObject();
        optional["Bughook"] = "https://reports.example/intake";
        optional["banner"] = JsonSerializer.SerializeToNode(new { enabled=true, img="images/banner.png", href="https://example.test/news", height=160 });
        var decorated = Parse(optional);
        Check(decorated.Banner == new InjectorBanner(true,"images/banner.png","https://example.test/news",160)
            && decorated.Bughook == "https://reports.example/intake","Optional release metadata did not round-trip.");
        foreach (string invalidBanner in new[]{ "null","{}","{\"enabled\":true,\"img\":\"\",\"href\":\"\",\"height\":100}",
            "{\"enabled\":true,\"img\":\"../image.png\",\"href\":\"\",\"height\":100}",
            "{\"enabled\":false,\"img\":\"\",\"href\":\"\",\"height\":801}" })
        {
            optional["banner"] = JsonNode.Parse(invalidBanner);
            Reject(optional.ToJsonString(),"banner");
        }
        foreach (string invalidHook in new[]{ "null","42","\"http://example.test/hook\"" })
        {
            var invalid = document.DeepClone().AsObject();
            invalid["Bughook"] = JsonNode.Parse(invalidHook);
            Reject(invalid.ToJsonString(),"report destination");
        }
        foreach (string invalidUrl in new[]{ "http://example.test/","https://u:p@example.test/","https://example.test/?q=1" })
        {
            var invalid = document.DeepClone().AsObject();
            invalid["backupBackendUrl"] = invalidUrl;
            Reject(invalid.ToJsonString(),"backup URL");
        }
        string json = document.ToJsonString();
        foreach (string invalid in new[]{ "", "null", "{}", json.Replace("\"schemaVersion\":5","\"schemaVersion\":\"5\""),
            json.Replace("\"schemaVersion\":5","\"schemaVersion\":5,\"schemaVersion\":5") }) Reject(invalid,"document/schema");

        string runtime = Path.Combine(root,"version-feed");
        var config = InjectorConfiguration.LoadOrCreate(runtime);
        Check(config.Settings.VersionUrl == PublicVersionUrl,"Fresh launcher did not select the public version.json.");
        await CheckFetch(config.Settings,_ => Json(json), [PublicVersionUrl]);
        await CheckFetch(config.Settings,_ => new(HttpStatusCode.NotFound), [PublicVersionUrl],typeof(HttpRequestException));
        foreach (var legacy in RetiredDocuments())
        {
            Reject(legacy,"retired schema");
            await CheckFetch(config.Settings,_ => Json(legacy), [PublicVersionUrl],typeof(InvalidDataException));
        }
        string custom = "https://other.example/feeds/current.json";
        await CheckFetch(config.Settings with { VersionUrl=custom },_ => Json(json),[custom]);

        // A refresh changes only the backup setting and preserves installed files'
        // old cache rows verbatim. Fresh installations have no such rows.
        string initial = File.ReadAllText(config.FilePath);
        Check(!new[]{ "latest_injector_version=","injector_download_url=","compatibility_url=","updates_url=" }.Any(initial.Contains),
            "Fresh settings seeded retired feed or installer metadata.");
        File.AppendAllText(config.FilePath,"; archive\nLATEST_INJECTOR_VERSION = \"0.3.7\"\ninjector_download_url=https://archives.example/installer.msi\n"
            + "compatibility_url=https://archives.example/rules.json\nupdates_url=https://archives.example/updates.json\n");
        config = InjectorConfiguration.LoadOrCreate(runtime);
        string before = File.ReadAllText(config.FilePath);
        document["backupBackendUrl"] = Backup;
        var withBackup = Parse(document);
        Check(config.SaveVersion(withBackup),"Released metadata was not saved.");
        string expected = before.Replace("backup_backend_url=","backup_backend_url=" + Backup);
        string saved = File.ReadAllText(config.FilePath);
        Check(saved == expected && config.Settings.BackupFeedUrl(config.Settings.NewsUrl) == Backup + "news.json"
            && config.Settings.BackupFeedUrl(custom) is null,"Saving a release changed personal settings or remapped an external feed.");
        var stamp = File.GetLastWriteTimeUtc(config.FilePath);
        Check(!config.SaveVersion(withBackup) && File.GetLastWriteTimeUtc(config.FilePath) == stamp,"Unchanged metadata rewrote settings.");
        await CheckFetch(config.Settings,url => url == PublicVersionUrl ? new(HttpStatusCode.ServiceUnavailable) : Json(json),
            [PublicVersionUrl,Backup + "version.json"]);
        await CheckFetch(config.Settings,_ => new(HttpStatusCode.NotFound),[PublicVersionUrl,Backup + "version.json"],typeof(HttpRequestException));
        await CheckFetch(config.Settings with { VersionUrl=custom },_ => new(HttpStatusCode.NotFound),[custom],typeof(HttpRequestException));
        await CheckFetch(config.Settings,_ => Json(json),[],typeof(OperationCanceledException),new CancellationToken(true));
        Check(File.ReadAllText(config.FilePath) == saved,"A failed or cancelled feed read changed saved metadata.");
        File.AppendAllText(config.FilePath,"# External edit\n");
        bool conflict = false;
        try { config.SaveVersion(info); } catch (IOException) { conflict = true; }
        Check(conflict && File.ReadAllText(config.FilePath) == saved + "# External edit\n" && config.Settings.BackupBackendUrl == Backup,
            "Version refresh overwrote an external edit.");
        Console.WriteLine("PASS: schema 5 version.json, shared launcher, anonymous public GET, custom endpoints and backups, metadata preservation and cancellation. Mock HTTP only.");
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };

    private static IEnumerable<string> RetiredDocuments()
    {
        var installer = new { version="1.0.0", downloadUrl="" };
        const string release = "https://example.test/release";
        yield return JsonSerializer.Serialize(new { schemaVersion=1,installer.version,installer.downloadUrl,backupBackendUrl="" });
        yield return JsonSerializer.Serialize(new { schemaVersion=2,injector=installer,loader=installer,workshopManager=installer,
            releaseUrl=release,backupBackendUrl="" });
        string hash = new string('A',64);
        object Package(string id,string path) => new { workshopId=id,version="1.0.0",dlls=new[]{ new { path,version="1.0.0",sha256=hash } } };
        object Components(string core,string infra) => new { core=Package(core,"WorldOverhaulLoader.dll"),infrastructure=Package(infra,"bin/WorldOverhaul.dll") };
        object Branch4(string core,string infra,string launcher) => new { components=Components(core,infra),
            injector=new { workshopId=launcher,version="1.0.0",manifestSha256=hash } };
        yield return JsonSerializer.Serialize(new { schemaVersion=3,injector=installer,releaseUrl=release,backupBackendUrl="",
            branches=new { stable=new { components=Components("1","2") },beta=new { components=Components("3","4") } } });
        yield return JsonSerializer.Serialize(new { schemaVersion=4,injector=installer,releaseUrl=release,backupBackendUrl="",
            branches=new { stable=Branch4("1","2","5"),beta=Branch4("3","4","6") } });
    }

    private static async Task CheckFetch(InjectorSettings settings,Func<string,HttpResponseMessage> respond,string[] expectedUrls,
        Type? expectedFailure = null,CancellationToken token = default)
    {
        using var handler = new Handler(respond);
        using var client = new HttpClient(handler);
        try
        {
            var release = await InjectorVersionFeed.Download(settings,token,client);
            Check(expectedFailure == null && release.LauncherPackage?.WorkshopId == 201
                && release.WorkshopRules.Required.SetEquals(new ulong[]{301}) && release.WorkshopRules.Incompatible.SetEquals(new ulong[]{302}),
                "The catalogue request did not return the launcher package and Workshop rules.");
        }
        catch (Exception ex) when (expectedFailure?.IsInstanceOfType(ex) == true) { }
        Check(handler.Requests.SequenceEqual(expectedUrls),"Unexpected feed request sequence: " + string.Join(", ",handler.Requests));
    }
}
