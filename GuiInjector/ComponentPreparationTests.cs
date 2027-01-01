using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class ComponentPreparationTests
{
    private static void Check(bool condition,string message) { if (!condition) throw new Exception(message); }
    private static void Reject(Action action)
    {
        try { action(); } catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or JsonException) { return; }
        throw new Exception("Invalid preparation accepted.");
    }
    internal static void Run(string root)
    {
        root = Path.Combine(root,"preparation");
        CompareSettings(Path.Combine(root,"compare"));
        SharedDirectories(Path.Combine(root,"shared"));
        ComponentInstallRecordTests.Run(Path.Combine(root,"receipts"));
        string package = Path.Combine(root,"package"), runtime = Path.Combine(root,"runtime");
        void Write(string folder,string path,string value) => Configuration.SaveAtomic(Configuration.Within(folder,path),value);
        static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        Write(package,"payload/defs/edited.ini","default"); Write(package,"payload/defs/new.ini","new default"); Write(package,"payload/core.dll","release 2");
        Write(runtime,"config/example/edited.ini","user custom"); Write(runtime,"bin/core.dll","release 1"); Write(runtime,"vfx/old/a.txt","old"); Write(runtime,"vfx/keep.txt","untouched");
        var operations = new List<ManifestOperation>
        {
            new("copy-only","config/example","payload/defs",null,[new("edited.ini",Hash("default")),new("new.ini",Hash("new default"))]),
            new("update","bin/core.dll","payload/core.dll",Hash("release 2"),null),
            new("remove","vfx/old",null,null,null)
        };
        var manifest = new ComponentManifest(42,"2.0",operations);
        var packages = new[]{new ComponentPackage(package,manifest)};
        var plan = ComponentInstaller.Inspect(runtime,packages);
        Check(!InjectorConfiguration.Parse("#is_dev=1\n").IsDev && InjectorConfiguration.Parse("is_dev=1\n").IsDev,"Development presence flag parsing failed");
        Write(runtime,"config/launcher/settings.ini","is_dev=1\n");
        plan.Apply(_=>{},CancellationToken.None);plan.Apply(_=>{},CancellationToken.None,overwriteCopyOnly:true);
        Check(File.ReadAllText(Path.Combine(runtime,"config/example/edited.ini"))=="user custom" && File.ReadAllText(Path.Combine(runtime,"bin/core.dll"))=="release 1" && File.Exists(Path.Combine(runtime,"vfx/old/a.txt")) && !File.Exists(Path.Combine(runtime,"config/example/new.ini")),"Development mode mutated manifest files");
        Check(RequiredPreparation.Packages(new InjectorSettings { IsDev=true, RequiredWorkshopMods=ImmutableDictionary<ulong,RequiredWorkshopType>.Empty.Add(42,RequiredWorkshopType.Component) },new(SteamInventory.AppId,"fixture",[])).Count==0,"Development mode required a published component manifest");
        Write(runtime,"config/launcher/settings.ini","#is_dev=1\n");
        const string roadState = "state/infrastructure/roads/type_ids.state";
        Write(runtime,roadState,"obsolete IDs");
        Write(runtime,"state/infrastructure/roads/keep.state","keep");
        Write(package,"payload/type_ids.state","new IDs");
        var stateUpdate = ComponentInstaller.Inspect(runtime,[new(package,new(42,"2.0",[new("update",roadState,"payload/type_ids.state",Hash("new IDs"),null)]))]);
        stateUpdate.Apply(_=>{},CancellationToken.None);
        stateUpdate.Apply(_=>{},CancellationToken.None);
        Check(File.ReadAllText(Path.Combine(runtime,roadState))=="new IDs" && File.ReadAllText(Path.Combine(runtime,"state/infrastructure/roads/keep.state"))=="keep","Road state update affected unrelated state.");
        foreach (string resetPath in new[]{"config/infrastructure/roads","config/infrastructure/road_bridges","vfx/infrastructure","config/other","src","logs","state/test"})
        {
            Write(runtime,resetPath+"/edited.ini","custom");
            Write(runtime,resetPath+"/obsolete/sub.ini","obsolete");
            Write(runtime,"config/infrastructure/rails/keep.ini","keep");
            var resetOps = new List<ManifestOperation> {
                new("remove",resetPath,null,null,null),
                new("copy-only",resetPath,"payload/defs",null,[new("edited.ini",Hash("default")),new("new.ini",Hash("new default"))]) };
            var reset = ComponentInstaller.Inspect(runtime,[new(package,new(42,"2.0",resetOps))]);
            Write(package,"payload/defs/new.ini","corrupt");
            Reject(()=>reset.Apply(_=>{},CancellationToken.None));
            Check(File.Exists(Path.Combine(runtime,resetPath+"/obsolete/sub.ini")),"Reset deleted before payload verification.");
            Write(package,"payload/defs/new.ini","new default");
            reset.Apply(_=>{},CancellationToken.None);
            reset.Apply(_=>{},CancellationToken.None);
            reset.Verify();
            Check(File.ReadAllText(Path.Combine(runtime,resetPath+"/edited.ini"))=="default" && !Directory.Exists(Path.Combine(runtime,resetPath+"/obsolete")) && File.ReadAllText(Path.Combine(runtime,"config/infrastructure/rails/keep.ini"))=="keep","Directory reset failed or affected adjacent definitions.");
            ComponentInstaller.Inspect(runtime,[new(package,new(42,"2.0",[resetOps[0]]))]);
            Reject(()=>ComponentInstaller.Inspect(runtime,[new(package,new(42,"2.0",resetOps.AsEnumerable().Reverse().ToList()))]));
        }
        plan.Apply(_ => {},CancellationToken.None); plan.Apply(_ => {},CancellationToken.None);
        Check(File.ReadAllText(Path.Combine(runtime,"config/example/edited.ini")) == "user custom","Definition overwritten.");
        Check(File.ReadAllText(Path.Combine(runtime,"config/example/new.ini")) == "new default" && File.ReadAllText(Path.Combine(runtime,"bin/core.dll")) == "release 2","Missing definitions/update failed.");
        Check(!Directory.Exists(Path.Combine(runtime,"vfx/old")) && File.Exists(Path.Combine(runtime,"vfx/keep.txt")),"Removal affected unrelated files.");
        string controlRoot = Path.Combine(root,"managed-config");
        Write(controlRoot,"config/infrastructure/settings.ini","edited control");
        Write(controlRoot,"config/gui/edited.ini","edited GUI");
        Write(controlRoot,"config/gui/local.ini","unlisted GUI");
        Write(controlRoot,"config/definitions/edited.ini","user definition");
        var controls = ComponentInstaller.Inspect(controlRoot,[new(package,new(42,"2.0",[
            new("update","config/infrastructure/settings.ini","payload/defs/edited.ini",Hash("default"),null),
            new("update","config/gui","payload/defs",null,[new("edited.ini",Hash("default")),new("new.ini",Hash("new default"))]),
            new("copy-only","config/definitions","payload/defs",null,[new("edited.ini",Hash("default")),new("new.ini",Hash("new default"))])]))]);
        controls.Apply(_ => {},CancellationToken.None); controls.Verify();
        Check(File.ReadAllText(Path.Combine(controlRoot,"config/infrastructure/settings.ini")) == "default" &&
            File.ReadAllText(Path.Combine(controlRoot,"config/gui/edited.ini")) == "default" &&
            File.ReadAllText(Path.Combine(controlRoot,"config/gui/new.ini")) == "new default" &&
            File.ReadAllText(Path.Combine(controlRoot,"config/gui/local.ini")) == "unlisted GUI" &&
            File.ReadAllText(Path.Combine(controlRoot,"config/definitions/edited.ini")) == "user definition",
            "Managed config updates failed or overwrote unrelated/copy-only definitions.");
        PackagePaths.Destination("configuration.ini");
        Console.WriteLine("PASS: explicit config file/directory updates during normal preparation; copy-only edits/unlisted files retained; root configuration.ini permitted.");
        Reject(() => ComponentInstaller.Inspect(runtime,packages.Concat(packages)));
        foreach (string destination in new[]{"../escape","C:/escape","config/../escape","bin/CON.dll","bin/x:ads"})
            Reject(() => ComponentInstaller.Inspect(runtime,[new(package,new(42,"2.0",[new("update",destination,"payload/core.dll",Hash("release 2"),null)]))]));
        foreach(string protectedPath in new[]{".migrated","launcher-baseline.json","worldoverhaul_updater.exe","state/gui_injector/injector-update-receipt.json","wo_packages.ini","WO_PACKAGES.INI/nested",
            "include/installed.json","INCLUDE/INSTALLED.JSON/child","include"})
            Reject(()=>PackagePaths.Destination(protectedPath));
        PackagePaths.Destination("include",directory:true);
        PackagePaths.Destination("include/buildingGraph.dll");
        Write(package,"manifest.json",JsonSerializer.Serialize(new { schemaVersion = 1, workshopId = "42", version = "2.0", operations = new object[] {
            new { operation="remove-dir", destination="cache/old" },
            new { operation="remove-dir", destination="cache/rebuild" },
            new { operation="create-dir", destination="cache/rebuild" },
            new { operation="create-dir", destination="cache/rebuild/empty" },
            new { operation="copy-only", destination="cache/rebuild/nested/a", source="payload/defs/edited.ini", sha256=Hash("default") },
            new { operation="remove-dir", destination="cache/implicit" },
            new { operation="update", destination="cache/implicit/b", source="payload/defs/new.ini", sha256=Hash("new default") },
            new { operation="copy", destination="cache/existing", source="payload/defs/edited.ini", sha256=Hash("default") }
        }}));
        Write(runtime,"cache/old/sub/a","obsolete");
        Write(runtime,"cache/rebuild/nested/a","stale");
        Write(runtime,"cache/implicit/obsolete","obsolete");
        Write(runtime,"cache/existing","stale");
        var cachePackage = new ComponentPackage(package,ComponentManifest.Read(package,42,"2.0"));
        Check(BranchReleases.Files(cachePackage).Count()==3,"Directory actions counted as branch payloads.");
        var cachePlan = ComponentInstaller.Inspect(runtime,[cachePackage]);
        Reject(()=>ComponentInstaller.Inspect(runtime,[cachePackage,new(package,new(43,"2.0",[new("create-dir","CACHE/rebuild/other",null,null,null)]))]));
        cachePlan.Apply(_=>{},CancellationToken.None);
        cachePlan.Apply(_=>{},CancellationToken.None);
        Check(!Directory.Exists(Path.Combine(runtime,"cache/old")) && Directory.Exists(Path.Combine(runtime,"cache/rebuild/empty")) &&
            !File.Exists(Path.Combine(runtime,"cache/implicit/obsolete")) && File.ReadAllText(Path.Combine(runtime,"cache/rebuild/nested/a"))=="default" &&
            File.ReadAllText(Path.Combine(runtime,"cache/existing"))=="default","Component directory operations or copy overwrite failed.");
        Write(runtime,"cache/old","regular file");
        Reject(()=>ComponentInstaller.Inspect(runtime,[cachePackage]));
        Reject(()=>cachePlan.Apply(_=>{},CancellationToken.None));
        Check(File.ReadAllText(Path.Combine(runtime,"cache/old"))=="regular file","remove-dir deleted a file.");
        Write(package,"payload/empty.ini","# test settings\n");
        foreach(string path in new[]{"config/launcher/settings.ini","navigation.ini","configuration.ini",".metadata","src/test","logs/test","state/x.state","bin/workshopManager.dll"}) {
            var inside=ComponentInstaller.Inspect(runtime,[new(package,new(42,"2.0",[new("update",path,"payload/empty.ini",Hash("# test settings\n"),null)]))]);
            inside.Apply(_=>{},CancellationToken.None);inside.Verify();
            var remove=ComponentInstaller.Inspect(runtime,[new(package,new(42,"2.0",[new("remove",path,null,null,null)]))]);
            remove.Apply(_=>{},CancellationToken.None);remove.Verify();
        }
        Write(package,"payload/core.dll","corrupt"); Write(runtime,"vfx/old/a.txt","old");
        Reject(() => plan.Apply(_ => {},CancellationToken.None));
        Check(File.Exists(Path.Combine(runtime,"vfx/old/a.txt")) && File.ReadAllText(Path.Combine(runtime,"bin/core.dll")) == "release 2","Corruption mutated runtime before validation.");
        Write(package,"payload/core.dll","release 2");
        Reject(() => plan.Apply(_ => {},new CancellationToken(true)));
        Check(File.Exists(Path.Combine(runtime,"vfx/old/a.txt")),"Cancellation applied removal.");
        Write(runtime,"bin/core.dll","release 1");
        using (var locked = File.Open(Path.Combine(runtime,"bin/core.dll"),FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            Reject(() => plan.Apply(_ => {},CancellationToken.None));
        plan.Apply(_ => {},CancellationToken.None);
        var partialRuntime = Path.Combine(root,"interrupted");
        var partialPlan = ComponentInstaller.Inspect(partialRuntime,packages);
        Reject(() => partialPlan.Apply(message => { if (message.StartsWith("Installing")) throw new IOException("Simulated interruption"); },CancellationToken.None));
        partialPlan.Apply(_ => {},CancellationToken.None); partialPlan.Verify();
        // Explicit refresh restores both directory and single-file defaults, for this run only.
        string refreshRoot = Path.Combine(root,"refresh");
        var refreshOperations = new List<ManifestOperation>(operations)
        {
            new("copy-only","config/single.ini","payload/defs/edited.ini",Hash("default"),null)
        };
        var refresh = ComponentInstaller.Inspect(refreshRoot,[new(package,new(42,"2.0",refreshOperations))]);
        Write(refreshRoot,"config/example/edited.ini","custom"); Write(refreshRoot,"config/single.ini","custom single");
        Write(refreshRoot,"config/example/local.ini","unlisted"); Write(refreshRoot,"bin/core.dll","old");
        Write(refreshRoot,"vfx/old/a.txt","obsolete");
        Reject(() => refresh.Apply(_ => {},new CancellationToken(true),overwriteCopyOnly:true));
        Write(package,"payload/core.dll","corrupt");
        Reject(() => refresh.Apply(_ => {},CancellationToken.None,overwriteCopyOnly:true));
        Write(package,"payload/core.dll","release 2");
        using (var locked = File.Open(Path.Combine(refreshRoot,"config/single.ini"),FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            Reject(() => refresh.Apply(_ => {},CancellationToken.None,overwriteCopyOnly:true));
        Check(File.ReadAllText(Path.Combine(refreshRoot,"config/example/edited.ini")) == "custom" &&
            File.ReadAllText(Path.Combine(refreshRoot,"bin/core.dll")) == "old" && File.Exists(Path.Combine(refreshRoot,"vfx/old/a.txt")),
            "Rejected refresh changed runtime files.");
        refresh.Apply(_ => {},CancellationToken.None,overwriteCopyOnly:true); refresh.Verify(verifyCopyOnly:true);
        Check(File.ReadAllText(Path.Combine(refreshRoot,"config/example/edited.ini")) == "default" &&
            File.ReadAllText(Path.Combine(refreshRoot,"config/single.ini")) == "default" &&
            File.ReadAllText(Path.Combine(refreshRoot,"config/example/local.ini")) == "unlisted" &&
            File.ReadAllText(Path.Combine(refreshRoot,"bin/core.dll")) == "release 2" && !Directory.Exists(Path.Combine(refreshRoot,"vfx/old")),
            "Refresh failed to restore defaults, update/remove, or preserve unlisted files.");
        Write(refreshRoot,"config/single.ini","edited again");
        refresh.Apply(_ => {},CancellationToken.None); refresh.Verify();
        Check(File.ReadAllText(Path.Combine(refreshRoot,"config/single.ini")) == "edited again","Refresh override leaked into normal preparation.");
        Reject(() => refresh.Verify(verifyCopyOnly:true));
        Console.WriteLine("PASS: one-shot force refresh of directory/single copy-only files, normal edit preservation, strict verification, corruption/lock/cancellation before mutation, and unlisted-file preservation.");
        Write(package,"manifest.json",JsonSerializer.Serialize(new { schemaVersion = 1, workshopId = "42",version = "2.0", operations = new[]{new {operation = "update",source = "payload/core.dll", destination = "bin/core.dll",sha256 = Hash("release 2")}} }));
        Check(ComponentManifest.Read(package,42,"2.0").Operations.Count == 1,"Manifest parse failed.");
        Reject(() => ComponentManifest.Read(package,42,"1.0")); Reject(() => ComponentManifest.Read(package,43,"2.0"));
        string content = Path.Combine(root,"content");
        Write(content,"workshopconfig.ini","$ITEM_ID 43\n$ITEM_NAME \"Content test\"\n$ITEM_TYPE WORKSHOP_ITEMTYPE_VEHICLE\n");
        var settings = InjectorConfiguration.Parse("required_workshop_id=42 COMPONENT 2.0\nrequired_workshop_id=43 CONTENT");
        var inventory = new SteamResult(SteamInventory.AppId,"test",[new(42,5,package,0,0,0,0),new(43,5,content,0,0,0,0)]);
        Check(RequiredPreparation.Packages(settings,inventory).Count == 1,"Content required a manifest or became a component package.");
        foreach (uint state in new uint[]{0,1,4,7,13,21,37})
        {
            Check(!SteamInventory.Current(state),"Noncurrent Steam state was ready.");
            Reject(() => RequiredPreparation.Packages(settings,inventory with { Items = [inventory.Items[0],inventory.Items[1] with { State = state }] }));
        }
        Write(runtime,"config/workshopmanager/workshop_manager.ini","$ENABLED 0\n$MODE WHITELIST\n$LOAD_WORKSHOP_WIP 1\n$WORKSHOP_ID 43\n$WORKSHOP_ID 98\n$WORKSHOP_ID 99\n");
        RequiredPreparation.SyncRequiredContent(runtime,settings);
        var whitelist = Configuration.ReadWorkshop(File.ReadAllText(Path.Combine(runtime,"config/workshopmanager/workshop_manager.ini")));
        Check(!whitelist.Enabled && whitelist.LoadWorkshopWip && whitelist.Ids.SequenceEqual(new ulong[]{98,99}) && whitelist.RequiredContentIds.SetEquals(new ulong[]{43}),"Required content was not separated from optional IDs or changed WIP/native gates.");
        string policyPath = Path.Combine(runtime,"config/workshopmanager/workshop_manager.ini");
        settings = settings with { IncompatibleWorkshopIds = ImmutableHashSet.Create(98UL) };
        RequiredPreparation.SyncRequiredContent(runtime,settings);
        var reconciled = Configuration.ReadWorkshop(File.ReadAllText(policyPath));
        Check(reconciled.Ids.SequenceEqual(new ulong[]{99}) && reconciled.RequiredContentIds.SetEquals(new ulong[]{43}) &&
            reconciled.LoadWorkshopWip && !reconciled.Enabled,"A new incompatibility left a previously selected item enabled or changed unrelated Workshop policy.");
        var policyTime = File.GetLastWriteTimeUtc(policyPath);
        RequiredPreparation.SyncRequiredContent(runtime,settings);
        Check(File.GetLastWriteTimeUtc(policyPath) == policyTime,"Unchanged required policy was rewritten.");
        RequiredPreparation.SyncRequiredContent(runtime,settings with { RequiredWorkshopMods = ImmutableDictionary<ulong,RequiredWorkshopType>.Empty });
        var cleared = Configuration.ReadWorkshop(File.ReadAllText(policyPath));
        Check(cleared.RequiredContentIds.Count == 0 && cleared.Ids.SequenceEqual(new ulong[]{99}) && cleared.LoadWorkshopWip && !cleared.Enabled,"Removed requirements remained or changed optional/WIP policy.");
        Check(!File.Exists(Path.Combine(content,"manifest.json")),"Content folder mutated.");
        int pumps = 0, requests = 0;
        DownloadCompletion.Wait(42,() => { requests++; return true; },() => pumps++,() => pumps == 2 ? 1 : null,() => pumps >= 4,() => pumps > 6,() => {},() => {});
        Check(pumps == 4 && requests == 1,"Download did not wait for both callback and current installed state.");
        pumps = 0;
        Reject(() => DownloadCompletion.Wait(42,() => true,() => pumps++,() => null,() => true,() => pumps >= 3,() => {},() => {}));
        Check(pumps == 3,"Installed state without download callback was treated as success.");
        Reject(() => DownloadCompletion.Wait(42,() => false,() => {},() => null,() => true,() => false,() => {},() => {}));
        Reject(() => DownloadCompletion.Wait(42,() => true,() => {},() => 9,() => true,() => false,() => {},() => {}));
        Console.WriteLine("PASS: download request rejection, failed callback, callback-before-install, installed-without-callback timeout, and one request per attempt (fake Steam).");
        Console.WriteLine("PASS: manifest version/ID, copy-only preservation and new defaults, hashed updates, explicit removal, conflicts, paths, corruption, locks, cancellation, interrupted retry, content without manifest and disabled whitelist gate.");
    }

    private static void SharedDirectories(string root)
    {
        string package = Path.Combine(root,"package"), runtime = Path.Combine(root,"runtime");
        const string folder = "config/infrastructure";
        const string road = folder + "/panels/roads.ini";
        static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        void Write(string path,string value) => Configuration.SaveAtomic(Configuration.Within(runtime,path),value);
        ComponentPackage Package(ulong id,params ManifestOperation[] ops) => new(package,new(id,"2.0",[..ops]));
        Configuration.SaveAtomic(Configuration.Within(package,"defaults/custom.ini"),"default");
        Configuration.SaveAtomic(Configuration.Within(package,"defaults/panels/roads.ini"),"new");
        Configuration.SaveAtomic(Configuration.Within(package,"defaults/settings.ini"),"enabled=1\nhints=1\n");
        var keep = new ManifestOperation("copy-only",folder,"defaults",null,[new("custom.ini",Hash("default"))]);
        var update = new ManifestOperation("update",road,"defaults/panels/roads.ini",Hash("new"),null);
        var compare = new ManifestOperation("compare",folder+"/settings.ini","defaults/settings.ini",Hash("enabled=1\nhints=1\n"),null);
        var sameFolder = new ManifestOperation("update",folder,"defaults",null,[new("panels/roads.ini",Hash("new"))]);
        var nestedFolder = new ManifestOperation("update",folder+"/panels","defaults/panels",null,[new("roads.ini",Hash("new"))]);
        foreach (var managed in new[]{update,sameFolder,nestedFolder})
        foreach (bool reverse in new[]{false,true})
        {
            Write(folder+"/custom.ini","edited");
            Write(road,"old");
            Write(folder+"/settings.ini","enabled=0\n");
            var manifest = reverse ? Package(42,compare,managed,keep) : Package(42,keep,managed,compare);
            ComponentInstaller.Inspect(runtime,[manifest]).Apply(_=>{},CancellationToken.None);
            Check(File.ReadAllText(Path.Combine(runtime,folder,"custom.ini"))=="edited" &&
                File.ReadAllText(Path.Combine(runtime,road))=="new" &&
                File.ReadAllLines(Path.Combine(runtime,folder,"settings.ini")).SequenceEqual(new[]{"enabled=0","hints=1"}),
                "Sharing a directory changed a file's copy or merge policy.");
        }
        string empty = Path.Combine(root,"empty");
        ComponentInstaller.Inspect(empty,[Package(42,keep),Package(43,update,compare)]);
        Reject(()=>ComponentInstaller.Inspect(empty,[Package(42,sameFolder),Package(43,update with { Destination=road.ToUpperInvariant() })]));
        Reject(()=>ComponentInstaller.Inspect(empty,[Package(42,keep,update with { Destination=folder+"/custom.ini/child" })]));
        Reject(()=>ComponentInstaller.Inspect(empty,[Package(42,keep,update with { Destination=folder })]));
        var reset = new ManifestOperation("remove-dir",folder,null,null,null);
        Reject(()=>ComponentInstaller.Inspect(empty,[Package(42,update,reset)]));
        Reject(()=>ComponentInstaller.Inspect(empty,[Package(42,reset,keep),Package(43,update)]));
    }

    private static void CompareSettings(string root)
    {
        string package = Path.Combine(root,"package"), runtime = Path.Combine(root,"runtime");
        const string destination = "config/example/settings.ini";
        const string supplied = "# Defaults\ntutorials=1\nhideDLC=all\nhints=1\nurl=one=two\n#disabled=1\n";
        const string original = "\uFEFF# My settings\r\n Tutorials = 0\r\nold=1\r\nhideDLC=\r\n;hints=0\r\nOLD=2";
        const string expected = "\uFEFF# My settings\r\n Tutorials = 0\r\nhideDLC=\r\n;hints=0\r\nhints=1\r\nurl=one=two\r\n";
        string target = Configuration.Within(runtime,destination);
        string source = Configuration.Within(package,"payload/0001");
        static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        void CheckFile(string text) => Check(File.ReadAllBytes(target).SequenceEqual(Encoding.UTF8.GetBytes(text)),
            "Compare changed a local value, comment, encoding or line ending, or missed a setting.");
        void Manifest(params object[] operations) => Configuration.SaveAtomic(Path.Combine(package,"manifest.json"),
            JsonSerializer.Serialize(new { schemaVersion = 1, workshopId = "42", version = "2.0", operations }));
        ComponentPackage Read() => new(package,ComponentManifest.Read(package,42,"2.0"));
        ComponentInstaller Plan() => ComponentInstaller.Inspect(runtime,[Read()]);

        Configuration.SaveAtomic(source,supplied);
        var compare = new { operation="compare", source="payload/0001", destination, sha256=Hash(supplied) };
        Manifest(compare);
        Check(BranchReleases.Files(Read()).Single().Destination == destination,"Compare source missing from package inventory.");
        var plan = Plan();
        Reject(()=>plan.Apply(_=>Configuration.SaveAtomic(target,"created=1\n"),CancellationToken.None));
        CheckFile("created=1\n");
        File.Delete(target);
        plan.Apply(_=>{},CancellationToken.None);
        CheckFile(supplied);
        Configuration.SaveAtomic(target,original);
        Reject(()=>plan.Verify());
        plan.Apply(_=>{},CancellationToken.None,overwriteCopyOnly:true);
        CheckFile(expected);
        File.SetLastWriteTimeUtc(target,new DateTime(2020,1,1,0,0,0,DateTimeKind.Utc));
        DateTime stamp = File.GetLastWriteTimeUtc(target);
        plan.Apply(_=>{},CancellationToken.None);
        Plan().Verify(verifyCopyOnly:true);
        CheckFile(expected);
        Check(stamp == File.GetLastWriteTimeUtc(target),"Compare rewrote a complete settings file.");
        Configuration.SaveAtomic(source,"corrupt");
        Reject(()=>plan.Apply(_=>{},CancellationToken.None));
        CheckFile(expected);
        Configuration.SaveAtomic(source,supplied);
        Configuration.SaveAtomic(target,original);
        Reject(()=>plan.Apply(_=>Configuration.SaveAtomic(target,"tutorials=0\nexternal=1\n"),CancellationToken.None));
        CheckFile("tutorials=0\nexternal=1\n");
        plan.Apply(message=>{ if (message.StartsWith("Verifying")) Configuration.SaveAtomic(source,"changed=1"); },CancellationToken.None);
        const string refreshed = "tutorials=0\nhideDLC=all\nhints=1\nurl=one=two\n";
        CheckFile(refreshed);
        Configuration.SaveAtomic(target,refreshed + "retired=1\n");
        Reject(()=>plan.Verify());
        Configuration.SaveAtomic(source,supplied);

        const string tokens = "$ENABLED ON\n$SPEED 10\n";
        const string sections = "top=1\n[Traffic]\nmode=auto\nlimit=50\n[Rail]\nmode=auto\n[New]\nflag=1\n";
        Configuration.SaveAtomic(Path.Combine(package,"defaults/traffic.ini"),tokens);
        Configuration.SaveAtomic(Path.Combine(package,"defaults/render.ini"),sections);
        string traffic = Configuration.Within(runtime,"config/example/traffic.ini");
        string render = Configuration.Within(runtime,"config/example/render.ini");
        Configuration.SaveAtomic(traffic,"$enabled OFF\n$RETIRED 3\n");
        File.WriteAllText(render,"[traffic]\nmode=manual\n[Rail]\nlimit=8\n; note",Encoding.Unicode);
        var directory = new { operation="compare", source="defaults", destination="config/example",
            files=new[] { new { path="traffic.ini", sha256=Hash(tokens) }, new { path="render.ini", sha256=Hash(sections) } } };
        var other = new { operation="update", source="defaults", destination="config/example",
            files=new[] { new { path="traffic.ini", sha256=Hash(tokens) } } };
        Manifest(directory,compare);
        Plan().Apply(_=>{},CancellationToken.None);
        Check(File.ReadAllText(traffic)=="$enabled OFF\n$SPEED 10\n" &&
            File.ReadAllBytes(render).AsSpan().StartsWith(Encoding.Unicode.GetPreamble()) &&
            File.ReadAllText(render)=="top=1\n[traffic]\nmode=manual\nlimit=50\n[Rail]\n; note\nmode=auto\n[New]\nflag=1\n",
            "Compare lost a token, section identity or encoding.");
        Manifest(other,compare);
        Plan().Apply(_=>{},CancellationToken.None);
        Check(File.ReadAllText(traffic)==tokens,"A sibling update did not apply.");
        CheckFile(refreshed);
        Manifest(directory,other);
        Reject(()=>Plan());
        Manifest(new { operation="remove-dir", destination="config/example" },compare);
        Reject(()=>Plan());
        Manifest(new { operation="compare", source="payload/0001", destination });
        Reject(()=>Read());
        const string duplicated = "hints=1\nHINTS=0\n";
        Configuration.SaveAtomic(source,duplicated);
        Configuration.SaveAtomic(traffic,"$ENABLED OFF\n");
        Manifest(other,new { operation="compare", source="payload/0001", destination, sha256=Hash(duplicated) });
        Reject(()=>Plan().Apply(_=>{},CancellationToken.None));
        Check(File.ReadAllText(traffic)=="$ENABLED OFF\n","Invalid defaults allowed an earlier update to run.");
        CheckFile(refreshed);
        Configuration.SaveAtomic(source,supplied);
        Manifest(compare);
        Configuration.SaveAtomic(target,"bad\0data");
        Reject(()=>Plan().Apply(_=>{},CancellationToken.None));
        CheckFile("bad\0data");
        Console.WriteLine("PASS: compare preserves values on refresh, adds missing keys, removes obsolete keys, verifies staged defaults, protects concurrent edits and checks sectioned and token settings.");
    }
}
