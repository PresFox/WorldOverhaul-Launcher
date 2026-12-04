using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WorldOverhaul.Injector;

// Isolated integration of the ready handshake against the shipping
// worldoverhaul_updater.exe. Test-only: it builds a throwaway install root and
// package inside --work, starts the real updater and validates the document the
// updater actually writes with the same InjectorHandoff.IsReady the launcher
// runs. The updater requires its parent's image to be exactly
// <install root>\worldOverhaul.exe, so a short-lived stand-in is copied there;
// the isolated root is checked writable first, so the updater never raises UAC.
// The real installation is never touched.
internal static class HandoffIntegration
{
    internal static int Run(string[] args)
    {
        string updater = Program.Argument(args,"--updater") ?? throw new ArgumentException("--updater is required");
        string work = Program.Argument(args,"--work") ?? throw new ArgumentException("--work is required");
        Directory.CreateDirectory(work);
        string root = Path.Combine(work,"install");
        string package = Path.Combine(work,"package");
        Directory.CreateDirectory(Path.Combine(root,"include"));
        Directory.CreateDirectory(Path.Combine(root,"cache","gui_injector"));
        Directory.CreateDirectory(Path.Combine(package,"payload"));
        // A root that already needs elevation would make the updater raise UAC,
        // which this headless test must never do.
        string probe = Path.Combine(root,"probe.tmp");
        try { File.WriteAllText(probe,"1"); File.Delete(probe); }
        catch (Exception ex) { Console.Error.WriteLine("SKIP: the isolated install root is not writable: " + ex.Message); return 2; }
        File.WriteAllText(Path.Combine(root,"launcher-baseline.json"),"{\"schemaVersion\":1,\"version\":\"0.1.8\"}",new UTF8Encoding(false));
        string payload = Path.Combine(package,"payload","a.dll");
        File.WriteAllBytes(payload,new byte[]{1,2,3,4});
        string fileSha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(payload))).ToLowerInvariant();
        File.Copy(updater,Path.Combine(package,InjectorManifest.UpdaterName),true);
        string updaterSha = InjectorPackage.Hash(Path.Combine(package,InjectorManifest.UpdaterName));
        string manifest = JsonSerializer.Serialize(new{
            schemaVersion = 1,type = "injector",branch = "stable",version = "0.1.9",minimumInstallerVersion = "0.1.8",
            operations = new object[]{ new{ operation = "copy",source = "payload/a.dll",destination = "include/a.dll",sha256 = fileSha } }});
        File.WriteAllText(Path.Combine(package,"manifest.json"),manifest,new UTF8Encoding(false));
        string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(manifest))).ToLowerInvariant();
        var requirement = new InjectorRequirement(42,"stable","0.1.9",digest.ToUpperInvariant());
        InjectorHandoff.RefreshUpdater(root,package,CancellationToken.None);
        InjectorPackage.Verify(InjectorPackage.Read(package,requirement));
        updater = InjectorHandoff.UpdaterPath(root);
        if(InjectorPackage.Hash(updater) != updaterSha || File.Exists(Path.Combine(root,"include","a.dll"))) return 1;
        string oldJournal = Path.Combine(root,"logs","updater","transaction.json");
        Directory.CreateDirectory(Path.GetDirectoryName(oldJournal)!);
        const string staleRecord = "{\"state\":\"applying\",\"old\":\"deliberately unusable recovery record\"}";
        File.WriteAllText(oldJournal,staleRecord);
        string ready = Path.Combine(root,"cache","gui_injector","launcher-update-" + Guid.NewGuid().ToString("N") + ".ready");
        // The parent identity the updater verifies is the image path plus the
        // creation stamp, so the stand-in is a copy of a system executable that
        // lives at <install root>\worldOverhaul.exe for a few seconds. Restarting
        // it afterwards (the updater does that once the parent exits) only prints
        // that program's own usage text.
        string standin = Path.Combine(root,"worldOverhaul.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory,"ping.exe"),standin,true);
        var parentStart = new ProcessStartInfo(standin) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = root,
            Arguments = "-n 15 127.0.0.1", RedirectStandardOutput = true, RedirectStandardError = true };
        using Process parent = Process.Start(parentStart) ?? throw new IOException("the stand-in parent did not start");
        long startTicks;
        using(Process self = Process.GetProcessById(parent.Id)) startTicks = self.StartTime.ToUniversalTime().Ticks;
        var request = new HandoffRequest(updater,package,root,digest,"stable","0.1.9",ready,parent.Id,startTicks);
        ProcessStartInfo command = InjectorHandoff.CommandLine(request);
        // The isolated root is user-writable, so elevation is never needed: a
        // non-shell launch keeps this test headless and turns a surprising
        // elevation request into a failure instead of a prompt.
        command.UseShellExecute = false;
        using Process? updaterProcess = Process.Start(command);
        if(updaterProcess is null) { Console.Error.WriteLine("FAIL: the updater did not start."); return 1; }
        var clock = Stopwatch.StartNew();
        string? content = null;
        while(clock.Elapsed < TimeSpan.FromSeconds(60))
        {
            if(File.Exists(ready))
            {
                try { content = File.ReadAllText(ready); } catch (IOException) { }
                if(content is not null) break;
            }
            if(updaterProcess.HasExited) break;
            Thread.Sleep(200);
        }
        bool accepted = content is not null && InjectorHandoff.IsReady(content,request);
        Console.WriteLine("updater exit: " + (updaterProcess.HasExited ? updaterProcess.ExitCode.ToString() : "still waiting for the parent"));
        Console.WriteLine("ready document: " + (content ?? "<missing>").Replace("\r","").Replace("\n"," "));
        if(!accepted || File.Exists(Path.Combine(root,"include","a.dll"))) return 1;
        updaterProcess.WaitForExit(30000);
        Console.WriteLine("updater finished: " + (updaterProcess.HasExited ? updaterProcess.ExitCode.ToString() : "still running"));
        if(!updaterProcess.HasExited || updaterProcess.ExitCode != 0 ||
            !File.ReadAllBytes(Path.Combine(root,"include","a.dll")).SequenceEqual(File.ReadAllBytes(payload)) ||
            File.ReadAllText(oldJournal) != staleRecord ||
            !File.Exists(Path.Combine(root,"state","gui_injector","injector-update-receipt.json")))
            return 1;
        Console.WriteLine("PASS: updater installed first, direct Workshop copy after parent exit, receipt, and stale journal left untouched.");
        Console.WriteLine("PASS: the shipping updater's ready document satisfies the launcher handshake (isolated root).");
        return 0;
    }
}