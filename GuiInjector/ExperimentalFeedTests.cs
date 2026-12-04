using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class ExperimentalFeedTests
{
    internal static void Run()
    {
        string hash = new('A',64);
        string json = $$$$"""
        {"schemaVersion":1,"components":{
          "core":{"workshopId":"101","version":"1.0.0","dlls":[
            {"path":"WorldOverhaulLoader.dll","version":"1.0.0","sha256":"{{{{hash}}}}"},
            {"path":"bin-exp/wo_core.dll","version":"1.0.0","sha256":"{{{{hash}}}}"}]},
          "future_package":{"workshopId":"102","version":"1.0.0","dlls":[
            {"path":"bin-exp/future.dll","version":"1.0.0","sha256":"{{{{hash}}}}"}]}}}
        """;
        void Check(bool condition,string message) { if(!condition)throw new Exception("Experimental feed: "+message); }
        void Reject(string invalid)
        {
            try { ExperimentalFeed.Parse(Encoding.UTF8.GetBytes(invalid)); }
            catch(Exception ex) when(ex is InvalidDataException or JsonException) { return; }
            throw new Exception("Experimental feed accepted invalid JSON: "+invalid);
        }
        var components = ExperimentalFeed.Parse(Encoding.UTF8.GetBytes(json));
        Check(components.Count==2&&!components.ContainsKey("infrastructure"),"arbitrary package set without infrastructure");
        Reject(json.Replace("WorldOverhaulLoader.dll","bin-exp/loader.dll"));
        Reject(json.Replace("\"core\":","\"not_core\":"));
        Reject(json.Replace("bin-exp/wo_core.dll","bin-exp/../core.dll"));
        Reject(json.Replace("bin-exp/", "bin/"));
        Reject(json.Replace("bin-exp/future.dll","bin-exp/wo_core.dll"));
        Reject(json.Replace("\"102\"","\"101\""));
        Reject(json.Replace("\"schemaVersion\":1","\"schemaVersion\":2"));
        Reject(json.Replace("\"components\":","\"unexpected\":true,\"components\":"));
        using(var document = JsonDocument.Parse("{\"stable\":{},\"beta\":{},\"experimental\":{}}"))
        {
            try { BranchReleases.Parse(document.RootElement,true); throw new Exception("Legacy feed accepted experimental branch"); }
            catch(InvalidDataException) { }
        }
        var stable = new BranchInjector(201,"1.2.3",hash);
        var normal = new InjectorVersionInfo("1.2.3","https://example.org/install","",BranchInjectors:new() { ["stable"] = stable, ["beta"] = new(202,"1.2.4",hash) });
        var combined = ExperimentalFeed.WithComponents(normal,components);
        Check(normal.Branches is null&&combined.Branches!["experimental"].Count==2,"normal feed is not mutated");
        var colliding=ExperimentalFeed.Parse(Encoding.UTF8.GetBytes(json.Replace("\"102\"","\"201\"")));
        try { ExperimentalFeed.WithComponents(normal,colliding); throw new Exception("Launcher item accepted as an experimental component"); }
        catch(InvalidDataException) { }
        var settings = new InjectorSettings { ReleaseBranch="experimental",VersionUrl="https://example.org/backend/version.json",BackendUrl="https://example.org/backend/",BackupBackendUrl="https://backup.example.org/backend/" };
        var requirement=InjectorUpdate.Requirement(settings,combined);
        Check(requirement?.WorkshopId==201&&requirement.Branch=="stable","experimental uses stable launcher protocol");
        Check(InjectorUpdate.Requirement(settings with { ReleaseBranch="beta" },normal)?.WorkshopId==201,"beta uses the same universal launcher");
        Check(ExperimentalFeed.Url(settings.VersionUrl)=="https://example.org/backend/experimental.json","sibling endpoint");
        using var handler = new Handler(json);
        using var client = new HttpClient(handler);
        ExperimentalFeed.Download(settings,CancellationToken.None,client).GetAwaiter().GetResult();
        Check(handler.Requests.SequenceEqual(new[] { "https://example.org/backend/experimental.json","https://backup.example.org/backend/experimental.json" }),"backup stays experimental");
        int count=handler.Requests.Count;
        try { ExperimentalFeed.Download(settings with { ReleaseBranch="stable" },CancellationToken.None,client).GetAwaiter().GetResult(); throw new Exception("Stable fetched experimental feed"); }
        catch(InvalidOperationException) { }
        Check(handler.Requests.Count==count,"stable makes no experimental request");
        handler.Missing=true;
        try { ExperimentalFeed.Download(settings,CancellationToken.None,client).GetAwaiter().GetResult(); throw new Exception("Missing feed silently succeeded"); }
        catch(HttpRequestException) { }
        Check(handler.Requests.Skip(count).All(u=>u.EndsWith("/experimental.json")),"missing feed never falls back to stable");
    }
    private sealed class Handler(string json):HttpMessageHandler
    {
        internal readonly List<string> Requests=[];
        internal bool Missing;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            string url=request.RequestUri!.AbsoluteUri;Requests.Add(url);
            return Task.FromResult(new HttpResponseMessage(Missing||request.RequestUri.Host=="example.org"?HttpStatusCode.NotFound:HttpStatusCode.OK)
            { Content=new StringContent(json,Encoding.UTF8,"application/json") });
        }
    }
}
