using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class InjectorVersionTests
{
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    private const string Valid = """
        {"schemaVersion":1,"version":"0.1.0","downloadUrl":"","backupBackendUrl":"https://backup.example/site/"}
        """;
    private sealed class Handler(Func<HttpRequestMessage,HttpResponseMessage> response) : HttpMessageHandler
    {
        internal List<string> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Requests.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(response(request));
        }
    }
    internal static async Task Run(string root)
    {
        InstalledDllVersionTests.Run(root);
        const string files = """
            {"schemaVersion":2,"injector":{"version":"0.1.0","downloadUrl":""},"loader":{"version":"0.2.0","downloadUrl":""},"workshopManager":{"version":"0.3.0","downloadUrl":""},"releaseUrl":"https://github.com/PresFox/world-overhaul-backend/releases","backupBackendUrl":""}
            """;
        var releases = InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(files));
        Check(releases.Loader?.Version == "0.2.0" && releases.WorkshopManager?.Version == "0.3.0", "Legacy file-release metadata was not parsed.");
        Check(ReleaseVersions.Newer(releases,"0.1.0.0","0.1.0.0").Count == 1,"DLL-only update not detected.");
        Check(ReleaseVersions.Newer(releases,"0.0.9","0.1.0").Count == 2,"Combined updates not detected.");
        Check(ReleaseVersions.Newer(releases,"0.1.0.0","0.2.0.0").Count == 0,"Equivalent three/four-part versions differ.");
        Check(ReleaseVersions.Newer(releases,"1.0.0","1.0.0").Count == 0,"Newer installed versions offered a downgrade.");
        Check(ReleaseVersions.Newer(releases,null,null).Count == 0,"Missing files guessed to be old versions.");
        // The retired standalone Workshop Manager is still parsed so a legacy
        // feed stays valid, but it is never an installed component or an update.
        var managerOnly = InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(files.Replace("\"version\":\"0.3.0\"","\"version\":\"9.9.9\"")));
        Check(managerOnly.WorkshopManager?.Version == "9.9.9","Retired Workshop Manager metadata was not retained for compatibility.");
        Check(ReleaseVersions.Newer(managerOnly,"0.1.0.0","0.2.0.0").Count == 0,"Retired Workshop Manager metadata produced an update.");
        Check(ReleaseVersions.Parse("0.10.0") > ReleaseVersions.Parse("0.9.0"),"Versions compared lexically.");
        Check(ReleaseVersions.ReadFile(Path.Combine(root,"missing.dll")) is null,"Missing DLL has a fabricated version.");
        foreach (var bad in new[] { files.Replace("0.2.0","latest"), files.Replace("https://github.com","http://github.com"), files.Replace("\"loader\":", "\"unknown\":"), files.Replace("\"version\":\"0.2.0\"", "\"version\":\"0.2.0\",\"version\":\"0.3.0\""), files.Replace("\"downloadUrl\":\"\"", "\"downloadUrl\":42") }) {
            bool rejected = false;
            try { InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(bad)); } catch (InvalidDataException) { rejected = true; }
            Check(rejected,"Invalid file-release metadata accepted.");
        }
        var info = InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(Valid));
        Check(info.Version == "0.1.0" && info.DownloadUrl == "", "Unpublished download not supported.");
        string WithBughook(string value) => Valid.TrimEnd()[..^1] + ",\"Bughook\":" + value + "}";
        Check(info.Bughook == "" && InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(WithBughook("\"https://discord.com/api/webhooks/123/fixture\""))).Bughook.EndsWith("/fixture"),"Optional Bughook not accepted.");
        foreach (string bad in new[] { "null", "42", "\"http://example.com/hook\"" }) {
            bool rejected = false;
            try { InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(WithBughook(bad))); } catch (InvalidDataException) { rejected = true; }
            Check(rejected,"Invalid Bughook accepted.");
        }
        string WithBanner(string banner) => Valid.TrimEnd()[..^1] + ",\"banner\":" + banner + "}";
        const string disabled = """{"enabled":false,"img":"","href":"","height":0}""";
        Check(info.Banner is null, "Older feeds must remain supported.");
        Check(InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(WithBanner(disabled))).Banner == new InjectorBanner(false,"","",0), "Disabled banner metadata rejected.");
        Check(InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(WithBanner("""{"enabled":true,"img":"images/banner.png","href":"https://example.com/news","height":160}"""))).Banner?.Enabled == true, "Valid banner metadata rejected.");
        foreach (string banner in new[] { "null", "{}", disabled.Replace("false","\"false\""), disabled.Replace("0}","\"0\"}"), disabled.Replace("0}","801}"), disabled.Replace("false","true"), disabled.Replace("\"img\":\"\"","\"img\":\"../image.png\""), disabled.Replace("\"href\":\"\"","\"href\":\"http://example.com\""), disabled.Replace("\"height\":0","\"height\":0,\"height\":0") })
        {
            bool rejected = false;
            try { InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(WithBanner(banner))); } catch (InvalidDataException) { rejected = true; }
            Check(rejected,"Invalid banner metadata accepted: " + banner);
        }
        foreach (string json in new[] { "", "null", "{}", Valid.Replace("\"schemaVersion\":1","\"schemaVersion\":\"1\""), Valid.Replace("\"version\":\"0.1.0\"","\"version\":null"), Valid.Replace("0.1.0","../bad"), Valid.Replace("https://backup.example/site/","http://backup.example/site/"), Valid.Replace("https://backup.example/site/","https://user:pass@backup.example/site/"), Valid.Replace("https://backup.example/site/","https://backup.example/site/?query"), Valid.Replace("\"schemaVersion\":1","\"schemaVersion\":1,\"schemaVersion\":1") })
        {
            bool rejected = false;
            try { InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(json)); } catch (Exception ex) when (ex is JsonException or InvalidDataException) { rejected = true; }
            Check(rejected,"Invalid version metadata accepted: " + json);
        }
        string configRoot = Path.Combine(root,"version-feed");
        var config = InjectorConfiguration.LoadOrCreate(configRoot);
        string before = File.ReadAllText(config.FilePath);
        Check(config.SaveVersion(info),"First version save did not change config.");
        string saved = File.ReadAllText(config.FilePath);
        Check(saved.Contains("version_url=version.json") && saved.Contains("news_url=news.json") && config.Settings.BackupBackendUrl == info.BackupBackendUrl && config.Settings.LatestInjectorVersion == info.Version, "Metadata save lost relative paths or metadata.");
        string expected = System.Text.RegularExpressions.Regex.Replace(before,@"(?m)^backup_backend_url=(?=\r?$)","backup_backend_url=https://backup.example/site/");
        expected = System.Text.RegularExpressions.Regex.Replace(expected,@"(?m)^latest_injector_version=(?=\r?$)","latest_injector_version=0.1.0");
        Check(saved == expected,"Metadata save changed unrelated settings.");
        var timestamp = File.GetLastWriteTimeUtc(config.FilePath);
        Check(!config.SaveVersion(info) && File.GetLastWriteTimeUtc(config.FilePath) == timestamp,"Unchanged metadata rewrote config.");
        Check(config.Settings.BackupFeedUrl(config.Settings.CompatibilityUrl) == "https://backup.example/site/workshop.json", "Workshop fallback path incorrect.");
        Check(config.Settings.BackupFeedUrl("https://external.example/custom.json") == null,"Explicit external feed incorrectly remapped.");
        // Schema 4 publishes the branch launcher payload beside the legacy
        // projection. It is preferred, and the legacy file is used only when the
        // sibling answers HTTP 404.
        string hash64 = new string('A',64);
        object Components(string core,string infra) => new Dictionary<string,object>{
            {"core",new{workshopId=core,version="1.0.0",dlls=new[]{new{path="WorldOverhaulLoader.dll",version="1.0.0",sha256=hash64}}}},
            {"infrastructure",new{workshopId=infra,version="1.0.0",dlls=new[]{new{path="bin/WorldOverhaul.dll",version="1.0.0",sha256=hash64}}}}};
        object Branch4(string core,string infra,string injector) => new{components=Components(core,infra),injector=new{workshopId=injector,version="0.1.8",manifestSha256=hash64}};
        object Branch3(string core,string infra) => new{components=Components(core,infra)};
        string legacy3 = JsonSerializer.Serialize(new{schemaVersion=3,injector=new{version="0.1.4",downloadUrl=""},releaseUrl="https://example.com/release",backupBackendUrl="",branches=new{stable=Branch3("1","2"),beta=Branch3("3","4")},banner=new{enabled=false,img="",href="",height=0},Bughook=""});
        string v4 = JsonSerializer.Serialize(new{schemaVersion=4,injector=new{version="0.1.4",downloadUrl=""},releaseUrl="https://example.com/release",backupBackendUrl="",branches=new{stable=Branch4("1","2","5"),beta=Branch4("3","4","6")},banner=new{enabled=false,img="",href="",height=0},Bughook=""});
        var v4Info = InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(v4));
        Check(v4Info.SchemaVersion == 4 && v4Info.BranchInjectors!["stable"]!.WorkshopId == 5 && v4Info.BranchInjectors["beta"]!.Version == "0.1.8","Schema 4 branch launcher payload missing.");
        // An unreleased injector is exactly three empty strings and is allowed
        // independently of whether Core/Infrastructure are released; a partial
        // triplet can never describe a Workshop item and is always rejected.
        object Unreleased(string core,string infra) => new{components=Components(core,infra),injector=new{workshopId="",version="",manifestSha256=""}};
        string v4Unreleased = JsonSerializer.Serialize(new{schemaVersion=4,injector=new{version="0.1.4",downloadUrl=""},releaseUrl="https://example.com/release",backupBackendUrl="",branches=new{stable=Unreleased("1","2"),beta=Unreleased("3","4")},banner=new{enabled=false,img="",href="",height=0},Bughook=""});
        var unreleased = InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(v4Unreleased));
        Check(unreleased.SchemaVersion == 4 && unreleased.BranchInjectors!["stable"] is null && unreleased.BranchInjectors["beta"] is null
            && unreleased.Branches!["stable"].ContainsKey("core") && unreleased.Branches["beta"].ContainsKey("infrastructure"),
            "Released components with an unreleased injector were rejected.");
        foreach (string bad in new[] {
            v4.Replace("\"version\":\"0.1.8\",\"manifestSha256\":\"" + hash64 + "\"","\"version\":\"\",\"manifestSha256\":\"\""),
            v4.Replace("\"workshopId\":\"6\"","\"workshopId\":\"3\""),
            v4Unreleased.Replace("\"workshopId\":\"\",\"version\":\"\",\"manifestSha256\":\"\"","\"workshopId\":\"5\",\"version\":\"\",\"manifestSha256\":\"\""),
            v4Unreleased.Replace("\"workshopId\":\"\",\"version\":\"\",\"manifestSha256\":\"\"","\"workshopId\":\"\",\"version\":\"0.1.8\",\"manifestSha256\":\"\""),
            v4Unreleased.Replace("\"workshopId\":\"\",\"version\":\"\",\"manifestSha256\":\"\"","\"workshopId\":\"\",\"version\":\"\",\"manifestSha256\":\"" + hash64 + "\"") })
        {
            bool rejected = false;
            try { InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(bad)); } catch (InvalidDataException) { rejected = true; }
            Check(rejected,"Invalid schema 4 launcher payload accepted.");
        }
        string v4Primary = "https://presfox.github.io/world-overhaul-backend/version-v4.json";
        using (var handler = new Handler(r => r.RequestUri!.AbsoluteUri == v4Primary
            ? new(HttpStatusCode.OK) { Content = new StringContent(v4) }
            : new(HttpStatusCode.NotFound)))
        using (var client = new HttpClient(handler))
            Check((await InjectorVersionFeed.Download(config.Settings,CancellationToken.None,client)).SchemaVersion == 4
                && handler.Requests.Count == 1 && handler.Requests[0] == v4Primary,"Schema 4 sibling was not preferred.");
        using (var handler = new Handler(_ => new(HttpStatusCode.OK) { Content = new StringContent(legacy3) }))
        using (var client = new HttpClient(handler))
        {
            bool failed = false;
            try { await InjectorVersionFeed.Download(config.Settings,CancellationToken.None,client); } catch (InvalidDataException) { failed = true; }
            Check(failed && handler.Requests.Count == 1 && handler.Requests[0] == v4Primary,"Invalid schema 4 silently fell back to the legacy projection.");
        }
        using (var handler = new Handler(r => r.RequestUri!.AbsoluteUri == v4Primary || r.RequestUri.AbsoluteUri.EndsWith("version-v4.json")
            ? new(HttpStatusCode.NotFound)
            : new(HttpStatusCode.OK) { Content = new StringContent(legacy3) }))
        using (var client = new HttpClient(handler))
            Check((await InjectorVersionFeed.Download(config.Settings,CancellationToken.None,client)).SchemaVersion == 3
                && handler.Requests.Count == 3 && handler.Requests[0].EndsWith("version-v4.json") && handler.Requests[2] == "https://presfox.github.io/world-overhaul-backend/version.json","Missing schema 4 did not fall back to the legacy projection.");
        using (var handler = new Handler(_ => new(HttpStatusCode.OK) { Content = new StringContent(legacy3) }))
        using (var client = new HttpClient(handler))
            Check((await InjectorVersionFeed.Download(config.Settings with { VersionUrl = "https://external.example/custom.json" },CancellationToken.None,client)).SchemaVersion == 3
                && handler.Requests.Count == 1 && handler.Requests[0] == "https://external.example/custom.json","Custom version URL was rewritten.");
        var legacySettings = config.Settings with { VersionUrl = "https://presfox.github.io/world-overhaul-backend/feeds/legacy.json" };
        using (var handler = new Handler(r => r.RequestUri!.Host == "backup.example"
            ? new(HttpStatusCode.OK) { Content = new StringContent(legacy3) }
            : new(HttpStatusCode.ServiceUnavailable)))
        using (var client = new HttpClient(handler))
            Check((await InjectorVersionFeed.Download(legacySettings,CancellationToken.None,client)).SchemaVersion == 3
                && handler.Requests.Count == 2 && handler.Requests[1] == "https://backup.example/site/feeds/legacy.json","Legacy primary/backup fallback did not recover.");
        using (var handler = new Handler(_ => new(HttpStatusCode.ServiceUnavailable)))
        using (var client = new HttpClient(handler))
        {
            bool failed = false;
            try { await InjectorVersionFeed.Download(legacySettings,CancellationToken.None,client); } catch (HttpRequestException) { failed = true; }
            Check(failed && handler.Requests.Count == 2 && File.ReadAllText(config.FilePath) == saved,"Both-backend failure lost configuration.");
            int count = handler.Requests.Count;
            try { await InjectorVersionFeed.Download(legacySettings,new CancellationToken(true),client); throw new Exception("Cancellation ignored"); } catch (OperationCanceledException) { }
            Check(handler.Requests.Count == count,"Cancellation retried the backup.");
        }
        using (var handler = new Handler(r => r.RequestUri!.Host == "backup.example"
            ? new(HttpStatusCode.OK) { Content = new StringContent("{\"schemaVersion\":3,\"requiredWorkshopIds\":[],\"incompatibleWorkshopIds\":[]}") }
            : new(HttpStatusCode.ServiceUnavailable)))
        using (var client = new HttpClient(handler))
        {
            var rules = await WorkshopRulesFeed.Download(config.Settings.CompatibilityUrl,CancellationToken.None,client,config.Settings.BackupFeedUrl(config.Settings.CompatibilityUrl));
            Check(rules.Required.Count == 0 && handler.Requests.Count == 2,"Valid empty Workshop fallback rejected.");
        }
        File.AppendAllText(config.FilePath,"# External edit\n");
        bool conflict = false;
        try { config.SaveVersion(info with { Version = "0.2.0" }); } catch (IOException) { conflict = true; }
        Check(conflict && File.ReadAllText(config.FilePath) == saved + "# External edit\n" && config.Settings.LatestInjectorVersion == "0.1.0", "Version sync overwrote external changes.");
        Console.WriteLine("PASS: version schema, metadata preservation/no-op/conflicts, backend fallback, failed primary/backup and cancellation. Fake HTTP only.");
    }
}
