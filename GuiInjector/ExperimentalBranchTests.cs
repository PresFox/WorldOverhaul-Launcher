using System.Collections.Immutable;
using System.Text;

namespace WorldOverhaul.Injector;

internal static class ExperimentalBranchTests
{
    internal static void Run()
    {
        string root=Path.Combine(Path.GetTempPath(),"wo-experimental-branch-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            void Check(bool condition,string detail) { if(!condition)throw new IOException("Experimental branch: "+detail); }
            string hash=new('A',64);
            BranchComponent Component(ulong id,string path)=>new(id,"1.0.0",[new(id,path,"1.0.0",hash)]);
            var stable=new Dictionary<string,BranchComponent> { ["core"]=Component(1,"WorldOverhaulLoader.dll"),["infrastructure"]=Component(2,"bin/WorldOverhaul.dll") };
            var beta=new Dictionary<string,BranchComponent> { ["core"]=Component(3,"WorldOverhaulLoader.dll"),["infrastructure"]=Component(4,"bin/WorldOverhaul.dll") };
            var experimental=new Dictionary<string,BranchComponent> { ["core"]=new(5,"1.0.0",[new(5,"WorldOverhaulLoader.dll","1.0.0",hash),new(5,"bin-exp/wo_core.dll","1.0.0",hash)]),["additional"]=Component(6,"bin-exp/extra.dll") };
            var normal=new InjectorVersionInfo("1.0.0","https://example.org/setup.msi","https://example.org/backup/",Branches:new() { ["stable"]=stable,["beta"]=beta },SchemaVersion:4,
                BranchInjectors:new() { ["stable"]=new(7,"1.0.0",hash),["beta"]=new(8,"2.0.0",hash) });
            var expanded=ExperimentalFeed.WithComponents(normal,experimental);
            var content=new WorkshopRules(ImmutableDictionary<ulong,RequiredWorkshopType>.Empty.Add(10,RequiredWorkshopType.Content),ImmutableHashSet<ulong>.Empty);
            string legacyPath=Path.Combine(root,"configuration.ini"),registry=Path.Combine(root,"wo_packages.ini");
            File.WriteAllText(legacyPath,"# untouched stable registry\n[component.core]\nenabled=true\n");
            File.WriteAllText(registry,"# untouched experimental registry\n$SCHEMA 1\n");
            byte[] legacyBytes=File.ReadAllBytes(legacyPath),packageBytes=File.ReadAllBytes(registry);
            var config=InjectorConfiguration.LoadOrCreate(root);
            config.SaveBranchRules(normal,content);
            Check(config.Settings.RequiredWorkshopIds.SetEquals(new ulong[]{1,2,10})&&config.Settings.InjectorWorkshopId==7,"initial stable snapshot");
            config.SelectBranch("experimental");config.SaveBranchRules(expanded,content);
            Check(config.Settings.RequiredWorkshopIds.SetEquals(new ulong[]{5,6,10}),"experimental component requirements");
            Check(config.Settings.RetiredWorkshopIds.SetEquals(new ulong[]{1,2})&&config.Settings.InjectorWorkshopId==7&&config.Settings.RetiredInjectorWorkshopIds.Count==0,"stable launcher preserved while components retire");
            config=InjectorConfiguration.LoadOrCreate(root);
            Check(config.Settings.ReleaseBranch=="experimental"&&config.Settings.BranchDlls.Length==3,"restart preserves experimental selection and DLLs");
            config.SaveVersion(normal);
            Check(InjectorConfiguration.LoadOrCreate(root).Settings.ReleaseBranch=="experimental","normal launcher feed refresh preserves experimental selection");
            string before=File.ReadAllText(config.FilePath);
            try { ExperimentalFeed.Parse(Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"components\":{}}")); throw new Exception("Invalid experimental feed accepted"); }
            catch(InvalidDataException) { }
            Check(File.ReadAllText(config.FilePath)==before,"malformed feed preserves configuration");
            // The stable updater receipt and payload stay stable even when runtime
            // selection is Experimental; no experimental updater protocol is needed.
            var requirement=InjectorUpdate.Requirement(config.Settings,normal)!;
            var payload=new InjectorPayload(requirement,root,new("stable","1.0.0","1.0.0",[]),hash);
            Check(InjectorUpdate.Decide("beta","2.0.0",hash,payload)==InjectorUpdateKind.Downgrade,"beta to experimental uses stable launcher downgrade");
            Check(InjectorUpdate.Decide("stable","1.0.0",hash,payload)==InjectorUpdateKind.None,"stable receipt avoids repeated update after restart");
            Check(InjectorConfiguration.LoadOrCreate(root).Settings.ReleaseBranch=="experimental","update decision does not change selected runtime branch");
            config.SelectBranch("stable");config.SaveBranchRules(normal,content);
            Check(config.Settings.RequiredWorkshopIds.SetEquals(new ulong[]{1,2,10})&&config.Settings.RetiredWorkshopIds.SetEquals(new ulong[]{5,6}),"return to stable retires only experimental components");
            Check(config.Settings.InjectorWorkshopId==7&&config.Settings.RetiredInjectorWorkshopIds.Count==0,"return keeps stable launcher");
            config.ClearRetired();config.SelectBranch("beta");config.SaveBranchRules(normal,content);config.ClearRetired();
            config.SelectBranch("experimental");config.SaveBranchRules(expanded,content);
            Check(config.Settings.InjectorWorkshopId==7&&config.Settings.RetiredInjectorWorkshopIds.Count==0,"switching beta to experimental retains the universal launcher item");
            Check(File.ReadAllBytes(legacyPath).SequenceEqual(legacyBytes)&&File.ReadAllBytes(registry).SequenceEqual(packageBytes),"branch metadata never rewrites either package registry");
        }
        finally { Directory.Delete(root,true); }
    }
}
