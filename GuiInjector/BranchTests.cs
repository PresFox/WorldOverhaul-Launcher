using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class BranchTests
{
    private static void Check(bool ok,string message){if(!ok)throw new IOException(message);}
    private static void Reject(Action action){try{action();}catch(Exception ex)when(ex is IOException or InvalidDataException){return;}throw new IOException("Invalid branch input accepted");}
    private sealed class Unsubscriber : ISubscriptionConnection
    {
        internal readonly List<ulong> Requests=[];internal int Result=1;
        public void Pump(){} public bool IsSubscribed(ulong id)=>id!=99;
        public ulong Subscribe(ulong id){Requests.Add(id);return id;}
        public SubscriptionReply? Poll(ulong handle)=>new(false,Result,handle);
    }
    internal static int Run(string[] args)
    {
        try {
            string root=Path.GetFullPath(Program.Argument(args,"--output")??throw new IOException("--output required"));
            if(Directory.Exists(root))throw new IOException("Use a new test output folder.");Directory.CreateDirectory(root);
            string dllFile=typeof(BranchTests).Assembly.Location,hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dllFile))),version=ReleaseVersions.ReadFile(dllFile)!;
            object Component(string id,string path)=>new {workshopId=id,version="1.0.0",dlls=new[]{new{path,version,sha256=hash}}};
            object Branch(string core,string infra)=>new {components=new Dictionary<string,object>{{"core",Component(core,"WorldOverhaulLoader.dll")},{"infrastructure",Component(infra,"bin/WorldOverhaul.dll")}}};
            string json=JsonSerializer.Serialize(new {schemaVersion=3,injector=new{version="0.1.4",downloadUrl="https://example.com/setup.msi"},releaseUrl="https://example.com/release",backupBackendUrl="https://example.com/site/",branches=new{stable=Branch("1","2"),beta=Branch("3","4")},banner=new{enabled=false,img="",href="",height=0},Bughook=""});
            var feed=InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(json));Check(feed.Branches!.Count==2&&feed.Banner!=null,"schema 3 fields missing");
            foreach(string invalid in new[]{json.Replace(hash,"bad"),json.Replace("bin/WorldOverhaul.dll","../escape.dll"),json.Replace("\"workshopId\":\"1\"","\"workshopId\":1"),json.Replace("\"core\":","\"unknown\":"),json.Replace("\"beta\":","\"stable\":" )})Reject(()=>InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(invalid)));
            const string contentJson="""{"schemaVersion":4,"requiredWorkshopIds":[{"id":"10","type":"content"}],"incompatibleWorkshopIds":["20"]}""";
            var content=WorkshopRulesFeed.Parse(Encoding.UTF8.GetBytes(contentJson));Reject(()=>WorkshopRulesFeed.Parse(Encoding.UTF8.GetBytes(contentJson.Replace("\"10\"","10"))));Reject(()=>WorkshopRulesFeed.Parse(Encoding.UTF8.GetBytes(contentJson.Replace("content","component"))));
            string runtime=Path.Combine(root,"game/WorldOverhaul");var config=InjectorConfiguration.LoadOrCreate(runtime);
            Check(config.Settings.ReleaseBranch=="stable","default branch");config.SaveBranchRules(feed,content);
            Check(config.Settings.RequiredWorkshopIds.SetEquals(new ulong[]{1,2,10})&&config.Settings.BranchDlls.Length==2,"merged requirements");
            config.SelectBranch("beta");config.SaveBranchRules(feed,content);
            config=InjectorConfiguration.LoadOrCreate(runtime);Check(config.Settings.ReleaseBranch=="beta"&&config.Settings.RetiredWorkshopIds.SetEquals(new ulong[]{1,2})&&config.Settings.RequiredWorkshopIds.SetEquals(new ulong[]{3,4,10}),"persisted branch switch");
            string branchSettings=File.ReadAllText(config.FilePath);
            Check(config.FilePath==InjectorConfiguration.SettingsPath(runtime) && branchSettings.Contains("release_branch=beta") && branchSettings.Contains("branch_dll=") && !branchSettings.Split('\n').Any(line=>line.TrimStart().StartsWith('$')),"Branch selection wrote legacy tokens or used the old settings location");
            config.SelectBranch("stable");config.SaveBranchRules(feed,content);Check(config.Settings.RetiredWorkshopIds.SetEquals(new ulong[]{3,4}),"switch back protected current branch");
            config.ClearRetired();Check(config.Settings.RetiredWorkshopIds.Count==0,"retirement clear");
            // Schema 4 tracks the per-branch launcher payload in its own pair of
            // settings, never as a component or content requirement.
            object Branch4(string core,string infra,string injector)=>new{components=new Dictionary<string,object>{{"core",Component(core,"WorldOverhaulLoader.dll")},{"infrastructure",Component(infra,"bin/WorldOverhaul.dll")}},injector=new{workshopId=injector,version="0.1.8",manifestSha256=hash}};
            string json4=JsonSerializer.Serialize(new{schemaVersion=4,injector=new{version="0.1.8",downloadUrl="https://example.com/setup.msi"},releaseUrl="https://example.com/release",backupBackendUrl="https://example.com/site/",branches=new{stable=Branch4("1","2","7"),beta=Branch4("3","4","8")},banner=new{enabled=false,img="",href="",height=0},Bughook=""});
            foreach(string invalid4 in new[]{
                json4.Replace("\"workshopId\":\"8\"","\"workshopId\":\"3\""),
                json4.Replace("\"workshopId\":\"8\",\"version\":\"0.1.8\",\"manifestSha256\":\""+hash+"\"","\"workshopId\":\"8\",\"version\":\"\",\"manifestSha256\":\"\""),
                json4.Replace("\"workshopId\":\"8\",\"version\":\"0.1.8\",\"manifestSha256\":\""+hash+"\"","\"workshopId\":\"8\",\"version\":\"0.1.8\",\"manifestSha256\":\"\"")})Reject(()=>InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(invalid4)));
            var feed4=InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(json4));
            Check(feed4.SchemaVersion==4&&feed4.BranchInjectors!["stable"]!.WorkshopId==7&&feed4.BranchInjectors["beta"]!.Version=="0.1.8","schema 4 launcher payload missing");
            string runtime4=Path.Combine(root,"game4/WorldOverhaul");var config4=InjectorConfiguration.LoadOrCreate(runtime4);config4.SaveBranchRules(feed4,content);
            Check(config4.Settings.InjectorWorkshopId==7&&!config4.Settings.RequiredWorkshopIds.Contains(7)&&!config4.Settings.ComponentVersions.ContainsKey(7),"branch launcher payload classified as a component or content requirement");
            config4.SelectBranch("beta");config4.SaveBranchRules(feed4,content);
            Check(config4.Settings.InjectorWorkshopId==7&&config4.Settings.RetiredInjectorWorkshopIds.Count==0,"branch switch changed the universal launcher payload");
            config4=InjectorConfiguration.LoadOrCreate(runtime4);
            Check(config4.Settings.InjectorWorkshopId==7&&config4.Settings.RetiredInjectorWorkshopIds.Count==0,"persisted universal launcher selection lost");
            config4.ClearRetired();Check(config4.Settings.RetiredInjectorWorkshopIds.Count==0&&config4.Settings.InjectorWorkshopId==7,"launcher retirement clear lost the selected payload");
            foreach(string invalid in new[]{"required_workshop_id=42 COMPONENT 1.0.0\ninjector_workshop_id=42","incompatible_workshop_id=42\ninjector_workshop_id=42","injector_workshop_id=42\nretired_injector_workshop_id=42","injector_workshop_id=0"})Reject(()=>InjectorConfiguration.Parse(invalid));
            string package=Path.Combine(root,"package");Directory.CreateDirectory(package);File.Copy(dllFile,Path.Combine(package,"source.dll"));File.WriteAllText(Path.Combine(package,"definition.ini"),"factory");
            var dll=new BranchDll(1,"bin/workshopManager.dll",version,hash);
            // A normal branch DLL keeps the corrupt-source check meaningful because
            // the retired reserved path is deliberately not verified below.
            var other=new BranchDll(1,"bin/other.dll",version,hash);
            var manifest=new ComponentManifest(1,"1.0.0",[new("copy-only",dll.Path,"source.dll",hash,null),new("copy-only",other.Path,"source.dll",hash,null),new("copy-only","config/example.ini","definition.ini",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("factory"))),null)]);
            var pkg=new ComponentPackage(package,manifest);BranchReleases.VerifyPackage(pkg,[dll,other]);
            // A cached branch entry naming the retired standalone Workshop Manager is
            // ignored even when the manifest no longer lists it, while any other stale
            // or mismatched entry is still rejected.
            var manifestNoManager=new ComponentManifest(1,"1.0.0",[new("copy-only","config/example.ini","definition.ini",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("factory"))),null)]);
            BranchReleases.VerifyPackage(new(package,manifestNoManager),[dll]);
            Reject(()=>BranchReleases.VerifyPackage(new(package,manifestNoManager),[new BranchDll(1,"bin/other.dll",version,hash)]));
            Directory.CreateDirectory(Path.Combine(runtime,"bin"));File.Copy(typeof(JsonDocument).Assembly.Location,Path.Combine(runtime,dll.Path));
            Check(ReleaseVersions.Parse(ReleaseVersions.ReadFile(Path.Combine(runtime,dll.Path))!)>ReleaseVersions.Parse(version),"downgrade fixture is not newer");
            Directory.CreateDirectory(Path.Combine(runtime,"config"));File.WriteAllText(Path.Combine(runtime,"config/example.ini"),"user edited");
            ComponentInstaller.Inspect(runtime,[pkg],[dll]).Apply(_=>{},CancellationToken.None);BranchReleases.VerifyDll(Path.Combine(runtime,dll.Path),dll);
            Check(File.ReadAllText(Path.Combine(runtime,"config/example.ini"))=="user edited","resync overwrote copy-only definition");
            File.AppendAllText(Path.Combine(package,"source.dll"),"corrupt");Reject(()=>BranchReleases.VerifyPackage(pkg,[other]));
            var steam=new Unsubscriber();RetiredSubscriptions.Remove(new ulong[]{3,4,99},steam,TimeSpan.FromSeconds(1));Check(steam.Requests.SequenceEqual(new ulong[]{3,4}),"retirement requested unsubscribed item");steam.Result=2;Reject(()=>RetiredSubscriptions.Remove(new ulong[]{3},steam,TimeSpan.FromSeconds(1)));
            // Startup validation skips only the exact retired reserved path, so a cached
            // entry for the removed standalone DLL no longer blocks launch; a missing
            // unrelated branch DLL is still a hard failure.
            string staleRoot=Path.Combine(root,"stale-game/WorldOverhaul");Directory.CreateDirectory(staleRoot);
            BranchReleases.VerifyInstalled(staleRoot,config.Settings with { BranchDlls = ImmutableArray.Create(dll) });
            Reject(()=>BranchReleases.VerifyInstalled(staleRoot,config.Settings with { BranchDlls = ImmutableArray.Create(new BranchDll(1,"bin/absent.dll",version,hash)) }));
            File.WriteAllText(config.FilePath,File.ReadAllText(config.FilePath).Replace("is_dev=0","is_dev=1"));config=InjectorConfiguration.LoadOrCreate(runtime);BranchReleases.VerifyInstalled(runtime,config.Settings);
            Console.WriteLine("PASS: schema 3/4, metadata validation, persisted branch switching/retry, retired IDs, exact DLL downgrade with definition preservation, corrupt-source refusal, unsubscribe failure and development exception.");
            InjectorVersionTests.Run(root).GetAwaiter().GetResult();ComponentPreparationTests.Run(root);WorkshopRulesTests.Run(root).GetAwaiter().GetResult();
            SelfTests.SuppressRemoteFeeds=true;SelfTests.SuppressSteamRefresh=true;
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
            var window=new MainWindow(Path.Combine(root,"game"));window.Show();window.Navigate("settings");Dispatcher.UIThread.RunJobs();
            Check(window.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.Name=="ReleaseBranch").SelectedIndex==0,"branch selector missing/current selection wrong");
            var resync=window.GetVisualDescendants().OfType<Button>().Single(c=>c.Name=="Resync");Check(resync.IsEffectivelyVisible&&resync.IsEnabled,"resync not available");window.Close();
            Console.WriteLine("PASS: Settings branch selector and footer Resync rendered; existing version/Workshop/installer checks passed.");
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}

