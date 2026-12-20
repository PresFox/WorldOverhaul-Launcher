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
        var installed = InjectorBuild.Installed;
        string current = installed.ToString(3);
        string upgradeVersion = $"{installed.Major}.{installed.Minor}.{installed.Build + 1}";
        string lowerVersion = installed.Build > 0 ? $"{installed.Major}.{installed.Minor}.{installed.Build - 1}" :
            installed.Minor > 0 ? $"{installed.Major}.{installed.Minor - 1}.0" : $"{Math.Max(0,installed.Major - 1)}.0.0";
        string Fixture(string name,bool updater = true)
        {
            string dir = Path.Combine(work,name);
            Directory.CreateDirectory(dir);
            if(updater) File.WriteAllText(InjectorHandoff.UpdaterPath(dir),"updater");
            return dir;
        }
        string Baseline(string name,string version,bool updater = true)
        {
            string dir = Fixture(name,updater);
            File.WriteAllText(Path.Combine(dir,InjectorState.BaselineFileName),JsonSerializer.Serialize(new{schemaVersion=1,version}));
            return dir;
        }
        void Receipt(string dir,string branch,string version,string hash) =>
            Configuration.SaveAtomic(Path.Combine(dir,InjectorState.ReceiptRelativePath),
                JsonSerializer.Serialize(new{schemaVersion=1,branch,version,manifestSha256=hash}));

        var settings = new InjectorSettings { ReleaseBranch = "stable", InjectorWorkshopId = 42 };
        string digest = Hash("feed digest");
        var feed = new InjectorVersionInfo("",LauncherPackage:new(42,upgradeVersion,digest));
        string fresh = Baseline("fresh",current);
        string folder = Fixture("workshop",false);
        Check(LauncherUpdate.Plan(settings,feed,null,fresh).Kind == InjectorUpdateKind.Unavailable,"Missing payload folder prompted.");
        Check(LauncherUpdate.Plan(settings,feed,Path.Combine(work,"absent"),fresh).Kind == InjectorUpdateKind.Unavailable,"Absent payload folder prompted.");
        Check(LauncherUpdate.Plan(settings,null,folder,fresh).Kind == InjectorUpdateKind.None,"Unpublished feed prompted.");
        Check(LauncherUpdate.Plan(settings with { IsDev = true },feed,folder,fresh).Kind == InjectorUpdateKind.None,"Development mode prompted.");
        var launcherSettings = SteamInventory.LauncherOnlySettings(settings with { RequiredWorkshopMods = settings.RequiredWorkshopMods.SetItem(123,RequiredWorkshopType.Component), InjectorWorkshopId = 99 },42);
        Check(launcherSettings.RequiredWorkshopIds.Count == 0 && launcherSettings.InjectorWorkshopId == 42,"Launcher preparation must exclude mods and use the fresh feed item.");
        Check(LauncherUpdate.Plan(settings,feed,folder,Fixture("no-marker")).Kind == InjectorUpdateKind.InstallerRequired,"Missing baseline marker did not require the installer.");
        Check(LauncherUpdate.Plan(settings,feed,folder,Baseline("no-updater",current,false)).Kind == InjectorUpdateKind.InstallerRequired,"Missing updater did not require the installer.");

        // Neither the prompt nor the handoff should need a readable manifest.
        // In particular, never substitute a digest or version from a stale item.
        string manifest = Path.Combine(folder,"manifest.json");
        void CheckHandoff()
        {
            var plan = LauncherUpdate.Plan(settings,feed,folder,fresh);
            Check(plan.Kind == InjectorUpdateKind.Upgrade && plan.Detail.Contains(upgradeVersion),"Update offer depended on the Workshop manifest.");
            var handoff = InjectorHandoff.CreateRequest(plan.Payload!,fresh,InjectorHandoff.ReadyFile(fresh),4242,100);
            Check(handoff.Version == upgradeVersion && handoff.Branch == "stable" && handoff.ManifestSha256 == digest &&
                  handoff.PackageFolder == Path.GetFullPath(folder) && handoff.UpdaterPath == InjectorHandoff.UpdaterPath(fresh) &&
                  plan.Payload!.Requirement.WorkshopId == 42,"Handoff identity must come from the feed and Steam.");
        }
        CheckHandoff();
        File.WriteAllText(manifest,"{invalid");
        CheckHandoff();
        File.WriteAllText(manifest,"{\"schemaVersion\":999,\"version\":\"0.0.1\",\"operations\":[{\"operation\":\"future-operation\"}]}");
        CheckHandoff();
        using (File.Open(manifest,FileMode.Open,FileAccess.Read,FileShare.None)) CheckHandoff();
        Check(!File.Exists(Path.Combine(fresh,InjectorState.ReceiptRelativePath)),"Offering an update wrote a receipt.");
        Check(!SteamInventory.LauncherNeedsDownload(5,false) && SteamInventory.LauncherNeedsDownload(5,true) &&
              SteamInventory.LauncherNeedsDownload(13,false),"Steam retry must refresh an apparently current item after preflight failure.");
        Check(SteamInventory.SelfStart(fresh,"--steam-prepare-launcher",42,true).ArgumentList.Contains("--refresh-launcher") &&
              !SteamInventory.SelfStart(fresh,"--steam-prepare-launcher",42).ArgumentList.Contains("--refresh-launcher") &&
              !SteamInventory.SelfStart(fresh,"--steam-prepare",0,true).ArgumentList.Contains("--refresh-launcher"),
              "Refresh request leaked outside the launcher retry.");

        var same = feed with { LauncherPackage = new(42,current,digest) };
        var republished = feed with { LauncherPackage = new(42,current,Hash("revised")) };
        var rollback = feed with { LauncherPackage = new(42,lowerVersion,Hash("rollback")) };
        Check(LauncherUpdate.Plan(settings,same,folder,fresh).Kind == InjectorUpdateKind.None,"Fresh same-version installation prompted.");
        string applied = Baseline("installed",lowerVersion);
        Receipt(applied,"stable",current,digest);
        foreach (string branch in new[]{"stable","beta"})
        {
            var selected = settings with { ReleaseBranch=branch };
            Check(LauncherUpdate.Plan(selected,same,folder,applied).Kind == InjectorUpdateKind.None,"Applied release prompted again.");
            Check(LauncherUpdate.Plan(selected,feed,folder,applied).Kind == InjectorUpdateKind.Upgrade,"Shared launcher upgrade skipped.");
            Check(LauncherUpdate.Plan(selected,republished,folder,applied).Kind == InjectorUpdateKind.Upgrade,"Same-version revision skipped.");
        }
        Receipt(applied,"stable",current,Hash("revised"));
        Check(LauncherUpdate.Plan(settings,republished,folder,applied).Kind == InjectorUpdateKind.None,"Revised receipt prompted again.");
        Receipt(applied,"beta",current,digest);
        Check(LauncherUpdate.Plan(settings,same,folder,applied).Kind == InjectorUpdateKind.Upgrade,"Previous launcher channel was ignored.");
        if (lowerVersion != current)
        {
            string partial = Baseline("partial",lowerVersion);
            Check(LauncherUpdate.Plan(settings,same,folder,partial).Kind == InjectorUpdateKind.Upgrade,"Missing completion receipt suppressed retry.");
            Receipt(partial,"stable",lowerVersion,Hash("rollback"));
            Check(LauncherUpdate.Plan(settings,rollback,folder,partial).Kind == InjectorUpdateKind.Downgrade,"Stale receipt suppressed rollback.");
            Check(LauncherUpdate.Plan(settings,same,folder,partial).Kind == InjectorUpdateKind.Upgrade,"Stale receipt suppressed retry.");
            File.WriteAllText(Path.Combine(partial,InjectorState.ReceiptRelativePath),"{invalid");
            Check(LauncherUpdate.Plan(settings,same,folder,partial).Kind == InjectorUpdateKind.Upgrade,"Malformed receipt suppressed retry.");
            Receipt(partial,"stable",current,digest);
            Check(LauncherUpdate.Plan(settings,same,folder,partial).Kind == InjectorUpdateKind.None,"Completed retry prompted again.");
        }

        string updaterPackage = Fixture("standalone-updater-package",false);
        string bootstrapRoot = Fixture("standalone-updater-install",false);
        string sourceUpdater = Path.Combine(updaterPackage,InjectorHandoff.UpdaterName);
        string installedUpdater = Path.Combine(bootstrapRoot,InjectorHandoff.UpdaterName);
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

        var rejected = await InjectorHandoff.WaitForReady(request,() => null,() => (true,InjectorHandoff.PreflightFailed),
            TimeSpan.Zero,CancellationToken.None);
        Check(!rejected.Ready && rejected.Detail.Contains("Resync"),"Failed preflight needs retry guidance.");
        Console.WriteLine("PASS: launcher update offers and handoff use feed identity without opening manifests, Steam retry, updater refresh, receipts, ready/exit/timeout/cancel outcomes. Local files only.");
    }
}
