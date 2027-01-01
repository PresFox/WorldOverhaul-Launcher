using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class ComponentInstallRecordTests
{
    private static void Check(bool ok,string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { return; }
        throw new Exception("Invalid component installation accepted.");
    }

    internal static void Run(string root)
    {
        string runtime = Path.Combine(root,"WorldOverhaul");
        string receipt = Path.Combine(runtime,"include","installed.json");
        string core = Path.Combine(root,"core"), roads = Path.Combine(root,"roads");
        const string definition = "config/core/custom.ini", managed = "config/infrastructure/panels/roads.ini";
        string Target(string path) => Configuration.Within(runtime,path);
        static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        void Write(string path,string text) => Configuration.SaveAtomic(Target(path),text);
        void Manifest(string folder,string workshopId,string version,params object[] operations) =>
            Configuration.SaveAtomic(Path.Combine(folder,"manifest.json"),
                JsonSerializer.Serialize(new {schemaVersion=1,workshopId,version,operations}));
        void Core() => Manifest(core,"42","1.0",new {operation="remove-dir",destination="config/core"},
            new {operation="copy-only",source="default",destination=definition,sha256=Hash("default")},
            new {operation="compare",source="settings",destination="config/options.ini",sha256=Hash("hints=1\n")});
        void Roads(string version,string path=managed) => Manifest(roads,"43",version,
            new {operation="update",source="road",destination=path,sha256=Hash("new")});
        Configuration.SaveAtomic(Path.Combine(core,"default"),"default");
        Configuration.SaveAtomic(Path.Combine(core,"settings"),"hints=1\n");
        Configuration.SaveAtomic(Path.Combine(roads,"road"),"new");
        Core();
        Roads("1.0");
        var selected = new Dictionary<string,BranchComponent> { ["core"]=new(42,"1.0",[]), ["infrastructure"]=new(43,"1.0",[]) };
        var steam = new SteamResult(SteamInventory.AppId,"fixture",[new(42,5,core,0,0,0,0),new(43,5,roads,0,0,0,0)]);
        ComponentInstallRecord Record(bool force=false) => new(runtime,selected,force);
        List<ComponentPackage> Packages(ComponentInstallRecord record)
        {
            var settings = InjectorConfiguration.Parse("required_workshop_id=42 COMPONENT 1.0\nrequired_workshop_id=43 COMPONENT " + selected["infrastructure"].Version);
            return RequiredPreparation.Packages(settings,steam,record.Current);
        }
        ComponentInstaller? Plan(ComponentInstallRecord record) => record.Inspect(Packages(record),[],CancellationToken.None);
        void Finish(ComponentInstallRecord record,ComponentInstaller? plan,bool reset=false)
        {
            if (plan != null)
            {
                record.BeforeChanges();
                plan.Apply(_=>{},CancellationToken.None,reset);
            }
            record.Complete(plan);
        }

        var fresh = Record();
        var first = Plan(fresh);
        Check(first?.PlannedComponents.Count==2 && !File.Exists(receipt),"Missing components were recorded before installation.");
        Finish(fresh,first);
        Check(File.Exists(receipt) && Record().Current.SetEquals([42UL,43UL]),"Initial component record missing.");
        Write(definition,"player");
        Write("config/core/local.ini","keep");
        Write("config/options.ini","hints=0\n");
        File.Delete(receipt);
        var legacy = Record();
        Check(Plan(legacy)==null,"A launcher upgrade would replay commands for an existing installation.");
        legacy.Complete(null);
        Check(File.ReadAllText(Target(definition))=="player" && File.Exists(Target("config/core/local.ini")) &&
            File.ReadAllText(Target("config/options.ini"))=="hints=0\n","Adoption changed player files.");

        Write("include/installed.json","{broken");
        Write(managed,"outdated");
        var partial = Record();
        var pending = Plan(partial);
        Check(pending?.PlannedComponents.Keys.SequenceEqual([43UL])==true,"An outdated package was missed or a matching one was replayed.");
        Finish(partial,pending);
        Check(File.ReadAllText(Target(managed))=="new" && File.Exists(Target("config/core/local.ini")),"Partial adoption failed.");

        // Even a missing manifest cannot cause payload work on an unchanged launch.
        File.Delete(Path.Combine(core,"manifest.json"));
        File.Delete(Path.Combine(roads,"manifest.json"));
        File.SetLastWriteTimeUtc(receipt,new DateTime(2020,1,1,0,0,0,DateTimeKind.Utc));
        DateTime stamp = File.GetLastWriteTimeUtc(receipt);
        var same = Record();
        Check(Plan(same)==null,"Current components reached the installer.");
        same.Complete(null);
        Check(File.GetLastWriteTimeUtc(receipt)==stamp,"An unchanged launch rewrote installed.json.");
        var oldSteam = steam;
        steam = steam with { Items = [steam.Items[0] with { State=13 },steam.Items[1]] };
        Reject(()=>Plan(same));
        steam = oldSteam;
        selected["infrastructure"]=new(44,"1.0",[]);
        Check(Record().Current.SetEquals([42UL]),"A new Workshop ID at the same version was skipped.");
        selected["infrastructure"]=new(43,"2.0",[]);
        Roads("2.0","CONFIG/OPTIONS.INI");
        Reject(()=>Plan(Record()));
        Roads("2.0","config/core/other.ini");
        Reject(()=>Plan(Record()));
        Manifest(roads,"43","2.0",new {operation="remove-dir",destination="config"});
        Reject(()=>Plan(Record()));
        Roads("2.0");
        var upgrade = Record();
        var helper = SteamInventory.SelfStart(root,"--steam-prepare",currentComponents:upgrade.Current);
        Check(Program.Argument(helper.ArgumentList.ToArray(),"--current-components")=="42" &&
            !SteamInventory.SelfStart(root,"--steam-prepare",currentComponents:Record(force:true).Current).ArgumentList.Contains("--current-components"),
            "Steam helper would skip the wrong payloads during update or repair.");
        var change = Plan(upgrade)!;
        Check(change.PlannedComponents.Keys.SequenceEqual([43UL]),"An update selected an unchanged package.");
        upgrade.BeforeChanges();
        Configuration.SaveAtomic(Path.Combine(roads,"road"),"corrupt");
        Reject(()=>change.Apply(_=>{},CancellationToken.None));
        Check(Record().Current.SetEquals([42UL]),"A failed update was marked installed.");
        selected["infrastructure"]=new(43,"1.0",[]);
        Check(Record().Current.SetEquals([42UL]),"Interrupted changes left stale claims for the previous branch.");
        selected["infrastructure"]=new(43,"2.0",[]);
        Configuration.SaveAtomic(Path.Combine(roads,"road"),"new");
        var retry = Record();
        Finish(retry,Plan(retry));
        Check(Record().Current.Count==2,"A successful retry was not recorded.");
        selected["infrastructure"]=new(43,"1.0",[]);
        Roads("1.0");
        Check(Plan(Record())?.PlannedComponents.Keys.SequenceEqual([43UL])==true,"Downgrade ignored.");
        Core();
        var resync = Record(force:true);
        var all = Plan(resync);
        Check(all?.PlannedComponents.Count==2,"Resync skipped an unchanged package.");
        Finish(resync,all,reset:true);
        Check(!File.Exists(Target("config/core/local.ini")) && File.ReadAllText(Target(definition))=="default",
            "Forced reset failed to execute the selected manifest.");
        selected.Remove("infrastructure");
        Record().Complete(null);
        selected.Add("infrastructure",new(43,"1.0",[]));
        Check(Record().Current.SetEquals([42UL]),"A removed component was still recorded.");
        Console.WriteLine("PASS: include/installed.json, new install, adoption, partial repair, unchanged startup, conflicts, failed update, retry, downgrade, changed item, reset and retirement.");
    }
}
