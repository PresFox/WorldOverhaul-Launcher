using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class InjectorPackageTests
{
    private static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }
    private static void Reject(Action action,string name)
    {
        try { action(); } catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException) { return; }
        throw new Exception("Accepted invalid launcher package: " + name);
    }
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    internal static async Task Run(string root)
    {
        string work = Path.Combine(root,"injector-package"); Directory.CreateDirectory(work);
        string exeHash = Hash("launcher-binary"), iniHash = Hash("settings");
        // Fixture versions track the running launcher so a future version bump
        // cannot silently change which classification a case exercises.
        var installed = InjectorBuild.Installed;
        string current = installed.ToString(3);
        string upgradeVersion = $"{installed.Major}.{installed.Minor}.{installed.Build + 1}";
        string lowerVersion = $"{installed.Major}.{installed.Minor}.{Math.Max(0,installed.Build - 1)}";
        string higherVersion = $"{installed.Major}.{installed.Minor + 1}.0";
        const string model = "vfx/launcher/trainmodels/METRO/train.nmf";
        string manifest = JsonSerializer.Serialize(new{
            schemaVersion=1,type="injector",branch="stable",version=upgradeVersion,minimumInstallerVersion=current,
            operations=new object[]{
                new{operation="copy",source="payload/worldOverhaul.exe",destination="worldOverhaul.exe",sha256=exeHash},
                new{operation="copy",source="payload/core.ini",destination="include/core.ini",sha256=iniHash},
                new{operation="remove",destination="include/old.ini"},
                new{operation="appendSetting",path="config/launcher/settings.ini",section="",key="new_flag",value="1"},
                new{operation="remove-dir",destination="vfx/launcher"},
                new{operation="create-dir",destination="vfx/launcher"},
                new{operation="copy",source="payload/"+model,destination=model,sha256=Hash("model")},
                new{operation="create-dir",destination="cache/empty"},
                new{operation="remove-dir",destination="state"},
                new{operation="remove",destination="config/obsolete.ini"},
                new{operation="appendSetting",path="config/example/settings.ini",section="",key="enabled",value="1"}
            }});
        var parsed = InjectorManifest.Parse(Encoding.UTF8.GetBytes(manifest),"stable");
        Check(parsed.Version == upgradeVersion && parsed.MinimumInstallerVersion == current && parsed.Operations.Count == 11 &&
              parsed.Operations[3].Setting?.Value == "1" && parsed.Operations[^1].Setting?.Path == "config/example/settings.ini",
            "Launcher manifest fields lost.");
        foreach (string bad in new[]{
            manifest.Replace("\"branch\":\"stable\"","\"branch\":\"beta\""),
            manifest.Replace("\"type\":\"injector\"","\"type\":\"component\""),
            manifest.Replace($"\"version\":\"{upgradeVersion}\"","\"version\":\"latest\""),
            manifest.Replace("\"destination\":\"worldOverhaul.exe\"","\"destination\":\"../worldOverhaul.exe\""),
            manifest.Replace("\"destination\":\"worldOverhaul.exe\"","\"destination\":\"launcher-baseline.json\""),
            manifest.Replace("\"destination\":\"include/old.ini\"","\"destination\":\"worldoverhaul_updater.exe\""),
            manifest.Replace("\"destination\":\"worldOverhaul.exe\"","\"destination\":\"include/worldoverhaul_updater.exe\""),
            manifest.Replace("\"destination\":\"vfx/launcher\"","\"destination\":\"../vfx\""),
            manifest.Replace("\"destination\":\"state\"","\"destination\":\".migrated\""),
            manifest.Replace("cache/empty","STATE/gui_injector/injector-update-receipt.json"),
            manifest.Replace("cache/empty","include/core.ini/subdir"),
            manifest.Replace("cache/empty","/"),
            manifest.Replace("\"destination\":\"include/core.ini\"","\"destination\":\"worldOverhaul.exe\""),
            manifest.Replace("\"path\":\"config/launcher/settings.ini\"","\"path\":\"../configuration.ini\""),
            manifest.Replace("\"key\":\"new_flag\"","\"key\":\"bad key\""),
            manifest.Replace("\"operation\":\"remove\"","\"operation\":\"execute\""),
            manifest.Replace("\"value\":\"1\"","\"value\":\"line\\nbreak\""),
            manifest.Replace(exeHash,"bad")})
            Reject(() => InjectorManifest.Parse(Encoding.UTF8.GetBytes(bad),"stable"),bad);

        // Only flat key=value additions are valid; producer and updater agree.
        var lowerKey = InjectorManifest.Parse(Encoding.UTF8.GetBytes(manifest.Replace("\"key\":\"new_flag\"","\"key\":\"NEW_FLAG\"")),"stable");
        Check(lowerKey.Operations[3].Setting?.Key == "new_flag","Settings key was not normalized.");
        var emptyValue = InjectorManifest.Parse(Encoding.UTF8.GetBytes(manifest.Replace("\"value\":\"1\"","\"value\":\"\"")),"stable");
        Check(emptyValue.Operations[3].Setting?.Value == "","Empty settings value was lost.");
        foreach (string bad in new[]{
            manifest.Replace("\"path\":\"config/launcher/settings.ini\"","\"path\":\"include/core.ini\""),
            manifest.Replace("\"value\":\"1\"","\"value\":null"),
            manifest.Replace("\"key\":\"new_flag\"","\"key\":\"$new_flag\""),
            manifest.Replace("\"key\":\"new_flag\"","\"key\":\"1flag\""),
            manifest.Replace("\"key\":\"new_flag\"","\"key\":\"bad=key\""),
            manifest.Replace("\"key\":\"new_flag\"","\"key\":\"bad.key\""),
            manifest.Replace("\"key\":\"new_flag\"","\"key\":\"\""),
            manifest.Replace("\"section\":\"\"","\"section\":\"Launcher\""),
            manifest.Replace("\"section\":\"\"","\"section\":\"[Bad]\"")})
            Reject(() => InjectorManifest.Parse(Encoding.UTF8.GetBytes(bad),"stable"),bad);
        int sequence = 0;
        (string Folder,string Digest) Publish(string version,string minimum,string branch="stable",string key="new_flag")
        {
            // Every publish is its own directory: the corrupt/missing fixtures
            // must not mutate the verified payload later cases reuse.
            string target = Path.Combine(work,"item-"+sequence+++"-"+branch+"-"+version+"-"+minimum);
            Directory.CreateDirectory(Path.Combine(target,"payload"));
            File.WriteAllText(Path.Combine(target,"payload","worldOverhaul.exe"),"launcher-binary");
            File.WriteAllText(Path.Combine(target,"payload","core.ini"),"settings");
            string asset = Path.Combine(target,"payload",model);
            Directory.CreateDirectory(Path.GetDirectoryName(asset)!);
            File.WriteAllText(asset,"model");
            File.WriteAllText(Path.Combine(target,"manifest.json"),manifest
                .Replace("\"branch\":\"stable\"","\"branch\":\""+branch+"\"")
                .Replace($"\"version\":\"{upgradeVersion}\"","\"version\":\""+version+"\"")
                .Replace($"\"minimumInstallerVersion\":\"{current}\"","\"minimumInstallerVersion\":\""+minimum+"\"")
                .Replace("\"key\":\"new_flag\"","\"key\":\""+key+"\""));
            return (target,Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(target,"manifest.json")))));
        }
        var (folder,digest) = Publish(upgradeVersion,current);
        var requirement = new InjectorRequirement(42,"stable",upgradeVersion,digest);
        var payload = InjectorPackage.Read(folder,requirement);
        Check(payload.Manifest.Branch == "stable" && payload.Folder == Path.GetFullPath(folder),"Launcher payload identity lost.");
        InjectorPackage.Verify(payload);
        var damagedAsset = Publish(upgradeVersion,current);
        File.AppendAllText(Path.Combine(damagedAsset.Folder,"payload",model),"changed");
        Reject(() => InjectorPackage.Verify(InjectorPackage.Read(damagedAsset.Folder,requirement)),"VFX hash mismatch");
        Reject(() => InjectorPackage.Read(folder,requirement with { ManifestSha256 = Hash("other") }),"manifest digest mismatch");
        Reject(() => InjectorPackage.Read(folder,requirement with { Version = higherVersion }),"manifest version mismatch");
        var corrupt = Publish(upgradeVersion,current);
        File.AppendAllText(Path.Combine(corrupt.Folder,"payload","core.ini"),"tampered");
        Reject(() => InjectorPackage.Verify(InjectorPackage.Read(corrupt.Folder,requirement)),"payload hash mismatch");
        var missing = Publish(upgradeVersion,current);
        File.Move(Path.Combine(missing.Folder,"payload","worldOverhaul.exe"),Path.Combine(missing.Folder,"payload","moved.exe"));
        Reject(() => InjectorPackage.Verify(InjectorPackage.Read(missing.Folder,requirement)),"missing payload file");

        // Prompt only when a downloaded payload verifies and reports a real
        // change. The comparison is anchored to durable on-disk state: the
        // installer's immutable launcher-baseline.json marker and the
        // updater-owned receipt. Neither is process memory, so a declined prompt,
        // a restart or a rolled-back update keeps offering the same payload.
        var settings = new InjectorSettings { ReleaseBranch = "stable", InjectorWorkshopId = 42 };
        string Fixture(string name,bool updater=true) { string dir = Path.Combine(work,"root-"+name); Directory.CreateDirectory(dir); if(updater) File.WriteAllText(Path.Combine(dir,"worldoverhaul_updater.exe"),"updater"); return dir; }
        string Baseline(string installRoot,string version) { File.WriteAllText(Path.Combine(installRoot,"launcher-baseline.json"),JsonSerializer.Serialize(new{schemaVersion=1,version})); return installRoot; }
        void Receipt(string installRoot,string branch,string version,string hash) { string dir = Path.Combine(installRoot,"state","gui_injector"); Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir,"injector-update-receipt.json"),JsonSerializer.Serialize(new{schemaVersion=1,branch,version,manifestSha256=hash})); }
        var older = Publish(lowerVersion,lowerVersion);
        var newer = Publish(higherVersion,higherVersion);
        var same = Publish(current,current);
        // The same branch and version published again with different settings is
        // a different authenticated manifest digest.
        var republished = Publish(current,current,key:"OtherFlag");
        var betaSamePayload = Publish(current,current,"beta");
        Check(same.Digest != republished.Digest,"Republished fixture did not change the manifest digest.");
        string fresh = Baseline(Fixture("fresh"),current);
        string installedCurrent = Baseline(Fixture("installed-current"),current); Receipt(installedCurrent,"stable",current,same.Digest);
        string betaApplied = Baseline(Fixture("beta-applied"),current); Receipt(betaApplied,"beta",current,betaSamePayload.Digest);
        string malformed = Baseline(Fixture("malformed-receipt"),current);
        string receiptDir = Path.Combine(malformed,"state","gui_injector"); Directory.CreateDirectory(receiptDir);
        File.WriteAllText(Path.Combine(receiptDir,"injector-update-receipt.json"),"{not json");
        var feed = new InjectorVersionInfo("",LauncherPackage:new(42,upgradeVersion,digest));
        Check(LauncherUpdate.Plan(settings,feed,null,fresh).Kind == InjectorUpdateKind.Unavailable,"Missing payload folder prompted.");
        Check(LauncherUpdate.Plan(settings,feed,Path.Combine(work,"absent"),fresh).Kind == InjectorUpdateKind.Unavailable,"Absent payload folder prompted.");
        Check(LauncherUpdate.Plan(settings,feed,corrupt.Folder,fresh).Kind == InjectorUpdateKind.Unavailable,"Tampered payload prompted.");
        Check(LauncherUpdate.Plan(settings,null,folder,fresh).Kind == InjectorUpdateKind.None,"Unpublished feed prompted.");
        Check(LauncherUpdate.Plan(settings with { IsDev = true },feed,folder,fresh).Kind == InjectorUpdateKind.None,"Development mode prompted.");
        var launcherSettings = SteamInventory.LauncherOnlySettings(settings with { RequiredWorkshopMods = settings.RequiredWorkshopMods.SetItem(123,RequiredWorkshopType.Component), InjectorWorkshopId = 99 },42);
        Check(launcherSettings.RequiredWorkshopIds.Count == 0 && launcherSettings.InjectorWorkshopId == 42,"Launcher preparation must exclude mods and use the fresh feed item.");
        var upgrade = LauncherUpdate.Plan(settings,feed,folder,fresh);
        Check(upgrade.Kind == InjectorUpdateKind.Upgrade && upgrade.Payload is not null && upgrade.Detail.Contains(upgradeVersion),"Ready upgrade not classified.");
        Check(LauncherUpdate.Plan(settings,feed,folder,fresh).Kind == InjectorUpdateKind.Upgrade,"Declined upgrade stopped prompting after a restart.");
        // Without the baseline marker or the updater the installation cannot
        // update itself through the Workshop yet and needs the installer once.
        Check(LauncherUpdate.Plan(settings,feed,folder,Fixture("no-marker")).Kind == InjectorUpdateKind.InstallerRequired,"Missing baseline marker did not require the installer.");
        Check(LauncherUpdate.Plan(settings,feed,folder,Baseline(Fixture("no-updater",false),current)).Kind == InjectorUpdateKind.InstallerRequired,"Missing updater did not require the installer.");
        var rollbackFeed = feed with { LauncherPackage = new(42,lowerVersion,older.Digest) };
        var rollback = LauncherUpdate.Plan(settings,rollbackFeed,older.Folder,fresh);
        Check(rollback.Kind == InjectorUpdateKind.Downgrade,"Branch rollback not allowed.");
        var installer = LauncherUpdate.Plan(settings,feed with { LauncherPackage = new(42,higherVersion,newer.Digest) },newer.Folder,fresh);
        Check(installer.Kind == InjectorUpdateKind.InstallerRequired,"Newer installer baseline not required.");
        // A reset requires a receipt even if the surviving files already match.
        void InstallCopies(string packageFolder,string destination)
        {
            var manifest = InjectorManifest.Parse(File.ReadAllBytes(Path.Combine(packageFolder,"manifest.json")),"stable");
            foreach(var op in manifest.Operations.Where(op => op.Operation == "create-dir"))
                Directory.CreateDirectory(PackagePaths.Resolve(destination,op.Destination));
            foreach(var op in manifest.Operations.Where(op => op.Operation == "copy"))
            {
                string target = PackagePaths.Resolve(destination,op.Destination);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(PackagePaths.Resolve(packageFolder,op.Source!),target,true);
            }
        }
        InstallCopies(same.Folder,fresh);
        InstallCopies(same.Folder,installedCurrent);
        InstallCopies(same.Folder,malformed);
        var sameVersionFeed = feed with { LauncherPackage = new(42,current,same.Digest) };
        var reset = LauncherUpdate.Plan(settings,sameVersionFeed,same.Folder,fresh);
        Check(reset.Kind == InjectorUpdateKind.Upgrade && reset.Detail.Contains("vfx/launcher"),"An unconfirmed reset was skipped or not disclosed.");
        var ordinary = Publish(current,current);
        string ordinaryManifest = Path.Combine(ordinary.Folder,"manifest.json");
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(ordinaryManifest))!;
        var actions = document["operations"]!.AsArray();
        foreach(var action in actions.Where(a => a!["operation"]!.GetValue<string>() == "remove-dir").ToArray()) actions.Remove(action);
        File.WriteAllText(ordinaryManifest,document.ToJsonString());
        var ordinaryFeed = feed with { LauncherPackage = new(42,current,InjectorPackage.Hash(ordinaryManifest)) };
        Check(LauncherUpdate.Plan(settings,ordinaryFeed,ordinary.Folder,fresh).Kind == InjectorUpdateKind.None,"Initial stable baseline prompted for an ordinary matching package.");

        // Compare authenticates the Workshop file and checks the installed key set, ignoring values.
        const string defaultsText = "flag=1\n[editor]\nspeed=10\n";
        const string comparePath = "config/tool/options.ini";
        object Compare(string destination) => new { operation="compare", source="defaults.ini", destination, sha256=Hash(defaultsText) };
        string CompareManifest(params object[] operations) => JsonSerializer.Serialize(new {
            schemaVersion=1,type="injector",branch="stable",version=current,minimumInstallerVersion=current,operations });
        var compare = Compare(comparePath);
        var clearConfig = new { operation="remove-dir", destination="CONFIG" };
        foreach(string bad in new[] {
            CompareManifest(Compare("tool.EXE")), CompareManifest(Compare("include/tool.Dll")),
            CompareManifest(compare,Compare("CONFIG/tool/options.ini")),
            CompareManifest(compare,clearConfig), CompareManifest(clearConfig,compare),
            CompareManifest(compare).Replace(Hash(defaultsText),"bad"),
            CompareManifest(compare).Replace("defaults.ini","../defaults.ini") })
            Reject(() => InjectorManifest.Parse(Encoding.UTF8.GetBytes(bad),"stable"),bad);

        string compareFolder = Fixture("compare-item",false);
        string compareRoot = Baseline(Fixture("compare-installed"),current);
        string defaultsFile = Path.Combine(compareFolder,"defaults.ini");
        string localFile = Path.Combine(compareRoot,comparePath);
        string compareJson = CompareManifest(compare);
        LauncherUpdatePlan ComparePlan(string json)
        {
            File.WriteAllText(Path.Combine(compareFolder,"manifest.json"),json);
            return LauncherUpdate.Plan(settings,feed with { LauncherPackage = new(42,current,Hash(json)) },compareFolder,compareRoot);
        }
        Check(ComparePlan(compareJson).Kind == InjectorUpdateKind.Unavailable,"Missing defaults prompted.");
        File.WriteAllText(defaultsFile,"flag=2");
        Check(ComparePlan(compareJson).Kind == InjectorUpdateKind.Unavailable,"Modified defaults prompted.");
        const string invalidDefaults = "flag=1\nFLAG=2";
        File.WriteAllText(defaultsFile,invalidDefaults);
        Check(ComparePlan(compareJson.Replace(Hash(defaultsText),Hash(invalidDefaults))).Kind == InjectorUpdateKind.Unavailable,
            "Malformed defaults with matching hash prompted.");
        File.WriteAllText(defaultsFile,defaultsText);
        Receipt(compareRoot,"stable",current,Hash(compareJson));
        Check(ComparePlan(compareJson).Kind == InjectorUpdateKind.Upgrade,"Missing settings file was ignored.");
        Directory.CreateDirectory(Path.GetDirectoryName(localFile)!);
        const string edited = "# mine\nFLAG=0\n[Editor]\n";
        File.WriteAllText(localFile,edited);
        Check(ComparePlan(compareJson).Kind == InjectorUpdateKind.Upgrade && File.ReadAllText(localFile) == edited,
            "Missing section key must request repair without editing the installation.");
        File.AppendAllText(localFile,"Speed=7\n");
        Check(ComparePlan(compareJson).Kind == InjectorUpdateKind.None,"Edited settings repeatedly triggered repair.");
        File.AppendAllText(localFile,"other=2\n");
        Check(ComparePlan(compareJson).Kind == InjectorUpdateKind.Upgrade && File.ReadAllText(localFile).Contains("other=2"),
            "Unsupported setting must request repair without editing the installation.");
        File.WriteAllText(localFile,edited + "Speed=7\n");
        Check(ComparePlan(compareJson).Kind == InjectorUpdateKind.None,"Repair repeated after removing the unsupported key.");
        // A republished payload for the same branch and version carries a new
        // authenticated digest: the receipt records the applied digest, so the
        // change is still offered until it is applied, and a decline or restart
        // does not advance the receipt.
        var republishedFeed = feed with { LauncherPackage = new(42,current,republished.Digest) };
        Check(LauncherUpdate.Plan(settings,republishedFeed,republished.Folder,installedCurrent).Kind == InjectorUpdateKind.Upgrade,"Republished same-version manifest was ignored.");
        Check(LauncherUpdate.Plan(settings,republishedFeed,republished.Folder,installedCurrent).Kind == InjectorUpdateKind.Upgrade,"Declined republished manifest stopped prompting.");
        Check(LauncherUpdate.Plan(settings,sameVersionFeed,same.Folder,installedCurrent).Kind == InjectorUpdateKind.None,"Applied same-version digest prompted again.");
        File.Delete(Path.Combine(installedCurrent,model));
        Check(LauncherUpdate.Plan(settings,sameVersionFeed,same.Folder,installedCurrent).Kind == InjectorUpdateKind.Upgrade,"Missing VFX did not trigger a repair.");
        InstallCopies(same.Folder,installedCurrent);
        Directory.Delete(Path.Combine(installedCurrent,"cache/empty"));
        Check(LauncherUpdate.Plan(settings,sameVersionFeed,same.Folder,installedCurrent).Kind == InjectorUpdateKind.Upgrade,"Missing requested directory did not trigger a repair.");
        InstallCopies(same.Folder,installedCurrent);
        // Missing or malformed durable state falls back to the known stable
        // baseline instead of guessing a branch or advancing the receipt.
        Check(LauncherUpdate.Plan(settings,ordinaryFeed,ordinary.Folder,malformed).Kind == InjectorUpdateKind.None,"Malformed receipt did not fall back to the baseline.");
        Check(LauncherUpdate.Plan(settings,sameVersionFeed,same.Folder,malformed).Kind == InjectorUpdateKind.Upgrade,"Malformed receipt suppressed a folder reset.");
        Check(LauncherUpdate.Plan(settings,rollbackFeed,older.Folder,malformed).Kind == InjectorUpdateKind.Downgrade,"Malformed receipt blocked a legitimate rollback.");
        Check(InjectorUpdate.Requirement(sameVersionFeed)?.WorkshopId==42,"Shared launcher package lost its Workshop ID.");
        foreach(string runtimeBranch in new[]{"stable","beta"}) {
            var selected=settings with { ReleaseBranch=runtimeBranch };
            Check(LauncherUpdate.Plan(selected,sameVersionFeed,same.Folder,installedCurrent).Kind==InjectorUpdateKind.None,"Runtime branch switch triggered a launcher change.");
            Check(LauncherUpdate.Plan(selected,feed,folder,installedCurrent).Kind==InjectorUpdateKind.Upgrade,"Universal launcher upgrade was skipped on a runtime branch.");
        }

        // The running launcher version is authority, not the receipt. An MSI
        // upgrade or reinstall replaces worldOverhaul.exe outside the updater
        // transaction and can leave a receipt for the previous version, so a
        // stale receipt whose recorded version no longer names the running
        // launcher is discarded instead of suppressing the selected branch.
        var staleNewerInstaller = Baseline(Fixture("stale-receipt-newer-installer"),lowerVersion);
        Receipt(staleNewerInstaller,"stable",lowerVersion,older.Digest);
        var staleRollback = LauncherUpdate.Plan(settings,rollbackFeed,older.Folder,staleNewerInstaller);
        Check(staleRollback.Kind == InjectorUpdateKind.Downgrade,$"Stale receipt {lowerVersion} suppressed the rollback to the running launcher {current}: {staleRollback.Kind}");
        // The baseline marker is only the dependency floor: a running launcher
        // newer than the baseline marker, with no receipt at all, must still offer
        // the selected branch instead of treating the baseline as current.
        var missingReceiptNewerApp = Baseline(Fixture("missing-receipt-newer-app"),lowerVersion);
        var missingRollback = LauncherUpdate.Plan(settings,rollbackFeed,older.Folder,missingReceiptNewerApp);
        Check(missingRollback.Kind == InjectorUpdateKind.Downgrade,$"A missing receipt with a running launcher newer than the baseline suppressed the rollback: {missingRollback.Kind}");
        // Equal version with a different published digest stays pending until the
        // receipt records the applied digest for the running version, and only a
        // receipt that names the running version can clear it (the republished
        // feed defined above already carries the same running version).
        Check(LauncherUpdate.Plan(settings,republishedFeed,republished.Folder,installedCurrent).Kind == InjectorUpdateKind.Upgrade,$"Equal-version republished digest was not pending: {republished.Digest}");
        var republishedApplied = Baseline(Fixture("republished-applied"),current); Receipt(republishedApplied,"stable",current,republished.Digest);
        InstallCopies(republished.Folder,republishedApplied);
        Check(LauncherUpdate.Plan(settings,republishedFeed,republished.Folder,republishedApplied).Kind == InjectorUpdateKind.None,"An applied republished digest for the running version still prompted.");

        File.WriteAllText(Path.Combine(republishedApplied,"worldOverhaul.exe"),"partial update");
        Check(LauncherUpdate.Plan(settings,republishedFeed,republished.Folder,republishedApplied).Kind == InjectorUpdateKind.Upgrade,"Partial update with current version and receipt was not retryable.");
        string updaterPackage = Fixture("standalone-updater-package",false);
        string bootstrapRoot = Fixture("standalone-updater-install",false);
        string sourceUpdater = Path.Combine(updaterPackage,InjectorManifest.UpdaterName);
        string installedUpdater = Path.Combine(bootstrapRoot,InjectorManifest.UpdaterName);
        InjectorHandoff.RefreshUpdater(bootstrapRoot,updaterPackage,CancellationToken.None);
        Check(!File.Exists(installedUpdater),"Missing Workshop updater should be ignored.");
        File.WriteAllText(sourceUpdater,"new updater");
        Version SourceNewer(string path) => new Version(path == sourceUpdater ? 2 : 1,0);
        InjectorHandoff.RefreshUpdater(bootstrapRoot,updaterPackage,CancellationToken.None,SourceNewer);
        Check(File.ReadAllText(installedUpdater) == "new updater","Unlisted updater did not bootstrap without a manifest.");
        File.WriteAllText(installedUpdater,"old updater");
        InjectorHandoff.RefreshUpdater(bootstrapRoot,updaterPackage,CancellationToken.None,_ => new Version(2,0));
        Check(File.ReadAllText(installedUpdater) == "old updater","Equal-version updater was overwritten.");
        InjectorHandoff.RefreshUpdater(bootstrapRoot,updaterPackage,CancellationToken.None,path => new Version(path == sourceUpdater ? 1 : 2,0));
        Check(File.ReadAllText(installedUpdater) == "old updater","Updater was downgraded.");
        using(var lockedUpdater = File.Open(installedUpdater,FileMode.Open,FileAccess.Read,FileShare.Read))
            Reject(() => InjectorHandoff.RefreshUpdater(bootstrapRoot,updaterPackage,CancellationToken.None,SourceNewer),"locked updater replacement");
        Check(File.ReadAllText(installedUpdater) == "old updater","Failed replacement damaged updater.");
        InjectorHandoff.RefreshUpdater(bootstrapRoot,updaterPackage,CancellationToken.None,SourceNewer);
        Check(File.ReadAllText(installedUpdater) == "new updater","Newer updater was not copied.");
        // Handoff: exact CLI identity, unique ready path, identity handshake and
        // the wait outcomes that keep the launcher open.
        var request = new HandoffRequest(@"C:\root\worldoverhaul_updater.exe",@"C:\root\cache\gui_injector\staging\x\package",@"C:\root",digest,"stable","0.1.9",@"C:\root\cache\gui_injector\ready.ready",4242,638000000000000000L);
        var start = InjectorHandoff.CommandLine(request);
        Check(start.UseShellExecute && start.WorkingDirectory == @"C:\root","Updater launch context changed.");
        Check(start.Arguments.Contains("--package \"" + request.PackageFolder + "\"") && start.Arguments.Contains("--install-root \"" + request.InstallRoot + "\"")
            && start.Arguments.Contains("--parent-pid 4242") && start.Arguments.Contains("--parent-start-ticks 638000000000000000")
            && start.Arguments.Contains("--manifest-sha256 " + digest) && start.Arguments.Contains("--branch stable")
            && start.Arguments.Contains("--version 0.1.9") && start.Arguments.Contains("--ready-file \"" + request.ReadyFile + "\""),"Updater command line changed.");
        Reject(() => InjectorHandoff.CommandLine(request with { InstallRoot = "" }),"empty handoff argument");
        Reject(() => InjectorHandoff.CommandLine(request with { Branch = "stable\"" }),"quoted handoff argument");
        var wineRequest = request with {
            UpdaterPath = @"S:\Steam Games\WorldOverhaul\worldoverhaul_updater.exe",
            InstallRoot = @"S:\Steam Games\WorldOverhaul",
            PackageFolder = @"S:\Steam Games\Workshop & Mods\3854896036",
            ReadyFile = @"S:\Steam Games\WorldOverhaul\cache\gui_injector\update.ready"
        };
        var direct = InjectorHandoff.CommandLine(wineRequest);
        var wine = WineUpdaterHandoff.CommandLine(direct).ToString();
        Check(direct.WorkingDirectory == wineRequest.InstallRoot
            && wine == "\"" + wineRequest.UpdaterPath + "\" " + direct.Arguments,
            "Wine must start the verified updater directly with its complete argument list.");
        var attempts = new List<uint>();
        WineUpdaterHandoff.CreateWithJobFallback(flags => { attempts.Add(flags); return default; });
        Check(attempts.SequenceEqual(new uint[] { 0x01000208 }),"Successful Wine creation must launch only once.");
        attempts.Clear();
        WineUpdaterHandoff.CreateWithJobFallback(flags => {
            attempts.Add(flags);
            if (attempts.Count == 1) throw new Win32Exception(5);
            return default;
        });
        Check(attempts.SequenceEqual(new uint[] { 0x01000208,0x00000208 }),"Access denied must retry without job breakaway.");
        foreach (int code in new[] { 2,5 })
        {
            attempts.Clear();
            try
            {
                WineUpdaterHandoff.CreateWithJobFallback(flags => { attempts.Add(flags); throw new Win32Exception(code); });
                throw new Exception("Wine creation failure was ignored.");
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == code) { }
            Check(attempts.Count == (code == 5 ? 2 : 1),"Wine must retry only access denied and only once.");
        }
        Check(WineUpdaterHandoff.CommandLine(new ProcessStartInfo(wineRequest.UpdaterPath)).ToString()
            == "\"" + wineRequest.UpdaterPath + "\"","Wine updater path must be quoted even without arguments.");
        Reject(() => WineUpdaterHandoff.CommandLine(new ProcessStartInfo(wineRequest.UpdaterPath + "\"")),"quoted updater path");
        Check(InjectorHandoff.ReadyFile(root) != InjectorHandoff.ReadyFile(root) && InjectorHandoff.ReadyFile(root).EndsWith(".ready"),"Ready handshake path is not unique per attempt.");
        // The ready file is the updater's full 11-field document: every member is
        // required, the payload identity must match this attempt, the parent must
        // match when the launcher knows it, and the named updater process must
        // still be running the staged executable.
        Dictionary<string,object?> Ready(int pid = 4242,string stamp = "2026-09-27T21:57:00.123Z") => new()
        {
            ["schemaVersion"] = 1,["status"] = "ready",["updaterPid"] = pid,
            ["parentPid"] = 4242,["parentStartTicks"] = 638000000000000000L,
            ["installRoot"] = request.InstallRoot,["packageRoot"] = request.PackageFolder,
            ["branch"] = "stable",["version"] = "0.1.9",["manifestSha256"] = digest,["readyUtc"] = stamp
        };
        string Doc(Dictionary<string,object?> fields) => JsonSerializer.Serialize(fields);
        // The production path reads the real process table, which no isolated
        // self-test can satisfy, so the resolver is injectable here.
        Func<int,string?> liveUpdater = pid => pid == 4242 ? request.UpdaterPath : null;
        bool Rejected(Action<Dictionary<string,object?>> mutate)
        {
            var fields = Ready(); mutate(fields);
            return !InjectorHandoff.IsReady(Doc(fields),request,liveUpdater);
        }
        string readyDoc = Doc(Ready());
        Check(InjectorHandoff.IsReady(readyDoc,request,liveUpdater),"Structured ready handshake rejected.");
        Check(InjectorHandoff.IsReady(Doc(Ready(Environment.ProcessId)),request,pid => pid == Environment.ProcessId ? request.UpdaterPath : null),"Live updater identity was rejected.");
        foreach(string absent in new[]{"schemaVersion","status","updaterPid","parentPid","parentStartTicks","installRoot","packageRoot","branch","version","manifestSha256","readyUtc"})
        {
            var fields = Ready(); fields.Remove(absent);
            Check(!InjectorHandoff.IsReady(Doc(fields),request,liveUpdater),$"Ready handshake without {absent} accepted.");
        }
        Check(Rejected(f => f["unexpected"] = 1),"Ready handshake with an extra member accepted.");
        Check(Rejected(f => f["manifestSha256"] = Hash("x")),"Mismatched digest handshake accepted.");
        Check(Rejected(f => f["version"] = "0.1.8"),"Mismatched version handshake accepted.");
        Check(Rejected(f => f["branch"] = "beta"),"Mismatched branch handshake accepted.");
        Check(Rejected(f => f["schemaVersion"] = 2),"Wrong schema handshake accepted.");
        Check(Rejected(f => f["status"] = "done"),"Non-ready status handshake accepted.");
        Check(Rejected(f => f["parentPid"] = 7),"Wrong parent pid handshake accepted.");
        Check(Rejected(f => f["parentStartTicks"] = 1),"Wrong parent start ticks handshake accepted.");
        Check(Rejected(f => f["installRoot"] = @"C:\other"),"Wrong install root handshake accepted.");
        Check(Rejected(f => f["packageRoot"] = @"C:\other"),"Wrong package root handshake accepted.");
        Check(Rejected(f => f["readyUtc"] = "not a time"),"Malformed ready timestamp accepted.");
        Check(Rejected(f => f["readyUtc"] = 1),"Non-string ready timestamp accepted.");
        Check(Rejected(f => f["updaterPid"] = 0),"Zero updater pid accepted.");
        Check(Rejected(f => f["updaterPid"] = -5),"Negative updater pid accepted.");
        Check(Rejected(f => f["updaterPid"] = "4242"),"Non-numeric updater pid accepted.");
        // A PID that names no process, or a process that is not the staged
        // updater, is a stale or forged handshake.
        Check(!InjectorHandoff.IsReady(Doc(Ready(int.MaxValue)),request),"A ready handshake naming a dead process was accepted.");
        Check(!InjectorHandoff.IsReady(Doc(Ready()),request,pid => null),"A ready handshake with no live updater process was accepted.");
        Check(!InjectorHandoff.IsReady(Doc(Ready()),request,pid => @"C:\root\other.exe"),"A ready handshake naming a foreign executable was accepted.");
        Check(!InjectorHandoff.IsReady(Doc(Ready()),request,pid => @"C:\root\worldoverhaul_updater.exe.old"),"A ready handshake naming a look-alike executable was accepted.");
        // A bare process name is not the exact executable identity: the ready
        // handshake fails closed rather than matching a look-alike updater by name,
        // and only a fully qualified image path can satisfy it.
        Check(!InjectorHandoff.IsReady(Doc(Ready()),request,pid => "worldoverhaul_updater"),"A bare updater process name was accepted.");
        Check(!InjectorHandoff.IsReady(Doc(Ready()),request,pid => "worldoverhaul_updater.exe"),"A process name without a full path was accepted.");
        Check(!InjectorHandoff.IsReady(Doc(Ready()),request,pid => "another_updater"),"A foreign process name was accepted.");
        Check(!InjectorHandoff.IsReady("",request) && !InjectorHandoff.IsReady("done",request) && !InjectorHandoff.IsReady("ready",request) && !InjectorHandoff.IsReady("{\"ready\":true}",request),"Empty, legacy or unknown handshake accepted.");
        Check(!InjectorHandoff.IsReady(readyDoc.Replace("\"schemaVersion\":1,","\"schemaVersion\":1,\"schemaVersion\":1,"),request,liveUpdater),"Duplicate member handshake accepted.");
        Check(!InjectorHandoff.IsReady("[1,2,3]",request) && !InjectorHandoff.IsReady("null",request),"Non-object handshake accepted.");
        // Windows parses a backslash run before a closing quote as an escape, so a
        // trailing backslash in a quoted argument must be doubled to survive intact.
        Check(InjectorHandoff.CommandLine(request with { ReadyFile = "C:\\root\\dir\\" }).Arguments.Contains("\"C:\\root\\dir\\\\\""),"Trailing backslash in a handoff argument was not quoted correctly.");
        int polls = 0;
        var ready = await InjectorHandoff.WaitForReady(request,() => ++polls >= 2 ? readyDoc : null,() => (false,null),TimeSpan.FromSeconds(5),CancellationToken.None,liveUpdater);
        Check(ready.Ready && polls == 2,"Handshake readiness not detected.");
        var exited = await InjectorHandoff.WaitForReady(request,() => null,() => (true,7),TimeSpan.FromSeconds(5),CancellationToken.None);
        Check(!exited.Ready && exited.ExitCode == 7,"Early updater exit was treated as ready.");
        var early = await InjectorHandoff.WaitForReady(request,() => readyDoc,() => (true,0),TimeSpan.Zero,CancellationToken.None,liveUpdater);
        Check(!early.Ready,"An early direct updater exit must still block restart.");
        var clock = Stopwatch.StartNew();
        var timeout = await InjectorHandoff.WaitForReady(request,() => null,() => (false,null),TimeSpan.FromMilliseconds(300),CancellationToken.None);
        Check(!timeout.Ready && timeout.ExitCode is null && clock.Elapsed >= TimeSpan.FromMilliseconds(200),"Handshake timeout did not keep the launcher open.");
        bool cancelled = false;
        try { await InjectorHandoff.WaitForReady(request,() => null,() => (false,null),TimeSpan.FromSeconds(5),new CancellationToken(true)); } catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled,"Cancellation ignored.");

        // Handoff uses Workshop in place without changing files or attributes.
        var sourcePayload = InjectorPackage.Read(folder,requirement);
        var beforeFiles = Directory.GetFiles(folder,"*",SearchOption.AllDirectories)
            .ToDictionary(p => p,p => (InjectorPackage.Hash(p),File.GetAttributes(p)));
        var verified = InjectorHandoff.RecheckManifest(sourcePayload,CancellationToken.None);
        Check(verified.Folder == sourcePayload.Folder,"Handoff moved the Workshop source.");
        Check(!Directory.Exists(Path.Combine(root,"cache/gui_injector/staging")),"Handoff created a duplicate payload.");
        Check(beforeFiles.Count == Directory.GetFiles(folder,"*",SearchOption.AllDirectories).Length &&
            beforeFiles.All(pair => pair.Value == (InjectorPackage.Hash(pair.Key),File.GetAttributes(pair.Key))),"Verification modified Workshop files.");
        bool sourceCancelled = false;
        try { InjectorHandoff.RecheckManifest(sourcePayload,new CancellationToken(true)); }
        catch(OperationCanceledException) { sourceCancelled = true; }
        Check(sourceCancelled,"Source verification ignored cancellation.");
        string sourceFile = PackagePaths.Resolve(folder,InjectorManifest.FileName);
        byte[] originalSource = File.ReadAllBytes(sourceFile);
        File.WriteAllText(sourceFile,"changed after prompt");
        Reject(() => InjectorHandoff.RecheckManifest(sourcePayload,CancellationToken.None),"changed Workshop manifest after prompt");
        File.Delete(sourceFile);
        Reject(() => InjectorHandoff.RecheckManifest(sourcePayload,CancellationToken.None),"missing Workshop manifest after prompt");
        File.WriteAllBytes(sourceFile,originalSource);
        Console.WriteLine("PASS: launcher manifest path and hash rules, directory resets, nested VFX copies and repair, prompt classification, handoff CLI identity, ready/exit/timeout/cancel outcomes, in-place Workshop verification and source revalidation. Fake HTTP/local files only.");
    }
}
