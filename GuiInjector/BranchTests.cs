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
            StableBetaFeedTests.Run();
            ExperimentalPackagesTests.Run();
            StableBetaBranchTests.Run();
            ExperimentalInstallTests.Run();
            string dllFile=typeof(BranchTests).Assembly.Location,hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dllFile))),version=ReleaseVersions.ReadFile(dllFile)!;
            object Component(string id,params string[] paths) => new
            {
                workshopId = id,
                version = "1.0.0",
                dlls = paths.Select(path => new {path,version,sha256=hash})
            };
            object Branch(string infrastructureId) => new
            {
                components = new
                {
                    core = Component("1","WorldOverhaulLoader.dll","bin/wo_core.dll"),
                    infrastructure = Component(infrastructureId,"bin/wo_infrastructure.dll")
                }
            };
            var json = JsonSerializer.SerializeToUtf8Bytes(new
            {
                schemaVersion = 5,
                injector = new {version="0.1.8",downloadUrl="https://example.com/setup.msi"},
                launcherPackage = new {workshopId="7",version="0.1.8",manifestSha256=hash},
                releaseUrl = "https://example.com/release",
                backupBackendUrl = "https://example.com/site/",
                branches = new {stable=Branch("2"),beta=Branch("4")}
            });
            var feed = InjectorVersionFeed.Parse(json);
            string published = Encoding.UTF8.GetString(json);
            foreach (string retired in new[] {"bin/workshopManager.dll","bin/WorldOverhaul.dll"})
                Reject(()=>InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(published.Replace("bin/wo_infrastructure.dll",retired))));
            var oldLayout = System.Text.Json.Nodes.JsonNode.Parse(json)!;
            oldLayout["branches"]!["beta"]!["components"]!["core"]!["dlls"]!.AsArray().RemoveAt(1);
            Reject(()=>InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(oldLayout.ToJsonString())));
            foreach (int previous in new[]{1,2,3,4})
                Reject(()=>InjectorVersionFeed.Parse(Encoding.UTF8.GetBytes(published.Replace("\"schemaVersion\":5",$"\"schemaVersion\":{previous}"))));
            const string contentJson="""{"schemaVersion":4,"requiredWorkshopIds":[{"id":"10","type":"content"}],"incompatibleWorkshopIds":["20"]}""";
            var content=WorkshopRulesFeed.Parse(Encoding.UTF8.GetBytes(contentJson));
            Reject(()=>WorkshopRulesFeed.Parse(Encoding.UTF8.GetBytes(contentJson.Replace("\"10\"","10"))));
            Reject(()=>WorkshopRulesFeed.Parse(Encoding.UTF8.GetBytes(contentJson.Replace("content","component"))));
            string runtime = Path.Combine(root,"game/WorldOverhaul");
            var config = InjectorConfiguration.LoadOrCreate(runtime);
            Check(config.Settings.ReleaseBranch=="stable","default branch");
            config.SaveBranchRules(feed,content);
            Check(config.Settings.RequiredWorkshopIds.SetEquals(new ulong[]{1,2,10}) && config.Settings.BranchDlls.Length==3,
                "Stable preparation must merge its two component packages and required content.");
            Check(config.Settings.InjectorWorkshopId==7 && !config.Settings.ComponentVersions.ContainsKey(7),
                "The shared launcher package must have a separate Workshop requirement.");
            config.SelectBranch("beta");
            config.SaveBranchRules(feed,content);
            config = InjectorConfiguration.LoadOrCreate(runtime);
            Check(config.Settings.ReleaseBranch=="beta" && config.Settings.RetiredWorkshopIds.SetEquals(new ulong[]{2})
                && config.Settings.RequiredWorkshopIds.SetEquals(new ulong[]{1,4,10}),"Switching to Beta must retire only the replaced package.");
            Check(config.Settings.InjectorWorkshopId==7 && config.Settings.RetiredInjectorWorkshopIds.Count==0,
                "Switching runtime branch must preserve the shared launcher package.");
            string branchSettings=File.ReadAllText(config.FilePath);
            Check(config.FilePath==InjectorConfiguration.SettingsPath(runtime) && branchSettings.Contains("release_branch=beta") && branchSettings.Contains("branch_dll=") && !branchSettings.Split('\n').Any(line=>line.TrimStart().StartsWith('$')),"Branch settings have an unexpected location or format.");
            config.SelectBranch("stable");
            config.SaveBranchRules(feed,content);
            Check(config.Settings.RetiredWorkshopIds.SetEquals(new ulong[]{4}),"Returning to Stable must cancel retirement of its package.");
            config.ClearRetired();
            Check(config.Settings.RetiredWorkshopIds.Count==0 && config.Settings.InjectorWorkshopId==7,"Clearing retirement lost the launcher selection.");
            foreach(string invalid in new[]{"required_workshop_id=42 COMPONENT 1.0.0\ninjector_workshop_id=42","incompatible_workshop_id=42\ninjector_workshop_id=42","injector_workshop_id=42\nretired_injector_workshop_id=42","injector_workshop_id=0"})Reject(()=>InjectorConfiguration.Parse(invalid));
            string package=Path.Combine(root,"package");Directory.CreateDirectory(package);File.Copy(dllFile,Path.Combine(package,"source.dll"));File.WriteAllText(Path.Combine(package,"definition.ini"),"factory");
            var dll = config.Settings.BranchDlls.Single(d => d.Path=="bin/wo_infrastructure.dll");
            var manifest = new ComponentManifest(dll.WorkshopId,"1.0.0",[
                new("copy-only",dll.Path,"source.dll",hash,null),
                new("copy-only","config/example.ini","definition.ini",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("factory"))),null)
            ]);
            var pkg = new ComponentPackage(package,manifest);
            BranchReleases.VerifyPackage(pkg,[dll]);
            Reject(()=>BranchReleases.VerifyPackage(pkg,[dll with {Path="bin/absent.dll"}]));
            Directory.CreateDirectory(Path.Combine(runtime,"bin"));File.Copy(typeof(JsonDocument).Assembly.Location,Path.Combine(runtime,dll.Path));
            Check(ReleaseVersions.Parse(ReleaseVersions.ReadFile(Path.Combine(runtime,dll.Path))!)>ReleaseVersions.Parse(version),"downgrade fixture is not newer");
            Directory.CreateDirectory(Path.Combine(runtime,"config"));File.WriteAllText(Path.Combine(runtime,"config/example.ini"),"user edited");
            ComponentInstaller.Inspect(runtime,[pkg],[dll]).Apply(_=>{},CancellationToken.None);BranchReleases.VerifyDll(Path.Combine(runtime,dll.Path),dll);
            Check(File.ReadAllText(Path.Combine(runtime,"config/example.ini"))=="user edited","resync overwrote copy-only definition");
            File.AppendAllText(Path.Combine(package,"source.dll"),"corrupt");Reject(()=>BranchReleases.VerifyPackage(pkg,[dll]));
            var steam=new Unsubscriber();RetiredSubscriptions.Remove(new ulong[]{3,4,99},steam,TimeSpan.FromSeconds(1));Check(steam.Requests.SequenceEqual(new ulong[]{3,4}),"retirement requested unsubscribed item");steam.Result=2;Reject(()=>RetiredSubscriptions.Remove(new ulong[]{3},steam,TimeSpan.FromSeconds(1)));
            var installed = config.Settings with { BranchDlls = ImmutableArray.Create(dll) };
            BranchReleases.VerifyInstalled(runtime,installed);
            Reject(()=>BranchReleases.VerifyInstalled(runtime,installed with {BranchDlls=ImmutableArray.Create(dll with {Path="bin/absent.dll"})}));
            File.WriteAllText(config.FilePath,File.ReadAllText(config.FilePath).Replace("is_dev=0","is_dev=1"));config=InjectorConfiguration.LoadOrCreate(runtime);BranchReleases.VerifyInstalled(runtime,config.Settings);
            Console.WriteLine("PASS: schema 5, shared Workshop items, persisted branch switching/retry, retired IDs, exact DLL downgrade with definition preservation, corrupt-source refusal, unsubscribe failure and development exception.");
            InjectorVersionTests.Run(root).GetAwaiter().GetResult();ComponentPreparationTests.Run(root);WorkshopRulesTests.Run(root).GetAwaiter().GetResult();
            SelfTests.SuppressRemoteFeeds=true;SelfTests.SuppressSteamRefresh=true;
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
            var window=new MainWindow(Path.Combine(root,"game"));window.Show();window.Navigate("settings");Dispatcher.UIThread.RunJobs();
            var selector=window.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.Name=="ReleaseBranch");
            Check(selector.Items.Cast<string>().SequenceEqual(new[]{"Stable","Beta"})&&selector.SelectedIndex==0,"branch selector must offer Stable and Beta with Stable selected");
            var resync=window.GetVisualDescendants().OfType<Button>().Single(c=>c.Name=="Resync");
            Check(!resync.IsEffectivelyVisible,"Home footer appeared on Settings");
            window.Navigate("home");Dispatcher.UIThread.RunJobs();
            Check(resync.IsEffectivelyVisible&&resync.IsEnabled,"Home Resync not available");window.Close();
            Console.WriteLine("PASS: Stable and Beta settings selector and Home Resync.");
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}

