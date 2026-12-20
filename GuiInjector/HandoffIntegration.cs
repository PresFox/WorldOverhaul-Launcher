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
        File.Copy(updater,Path.Combine(package,InjectorHandoff.UpdaterName),true);
        byte[] updaterSha = SHA256.HashData(File.ReadAllBytes(updater));
        string version = InjectorBuild.Display == "0.1.9" ? "0.1.10" : "0.1.9";
        string manifest = JsonSerializer.Serialize(new{
            schemaVersion = 1,type = "injector",branch = "stable",version,minimumInstallerVersion = "0.1.8",
            operations = new object[]{ new{ operation = "copy",source = "payload/a.dll",destination = "include/a.dll",sha256 = fileSha } }});
        string Publish(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            File.WriteAllBytes(Path.Combine(package,"manifest.json"),bytes);
            return Convert.ToHexString(SHA256.HashData(bytes));
        }
        string digest = Publish(manifest);
        InjectorHandoff.RefreshUpdater(root,package,CancellationToken.None);
        updater = InjectorHandoff.UpdaterPath(root);
        string target = Path.Combine(root,"include","a.dll");
        string receipt = Path.Combine(root,"state","gui_injector","injector-update-receipt.json");
        if(!SHA256.HashData(File.ReadAllBytes(updater)).SequenceEqual(updaterSha) || File.Exists(target) || File.Exists(receipt)) return 1;
        string oldJournal = Path.Combine(root,"logs","updater","transaction.json");
        Directory.CreateDirectory(Path.GetDirectoryName(oldJournal)!);
        const string staleRecord = "{\"state\":\"applying\",\"old\":\"deliberately unusable recovery record\"}";
        File.WriteAllText(oldJournal,staleRecord);
        // The parent identity the updater verifies is the image path plus the
        // creation stamp, so the stand-in is a copy of a system executable that
        // lives at <install root>\worldOverhaul.exe for a few seconds. Restarting
        // it afterwards (the updater does that once the parent exits) only prints
        // that program's own usage text.
        string standin = Path.Combine(root,"worldOverhaul.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory,"ping.exe"),standin,true);
        var parentStart = new ProcessStartInfo(standin) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = root,
            Arguments = "-n 60 127.0.0.1", RedirectStandardOutput = true, RedirectStandardError = true };
        using Process parent = Process.Start(parentStart) ?? throw new IOException("the stand-in parent did not start");
        try
        {
            long startTicks = parent.StartTime.ToUniversalTime().Ticks;
            HandoffRequest Request(string feedDigest)
            {
                var feed = new InjectorVersionInfo("",LauncherPackage:new(42,version,feedDigest));
                var plan = LauncherUpdate.Plan(new InjectorSettings(),feed,package,root);
                if (plan.Payload is null) throw new Exception("Launcher did not offer the update: " + plan.Detail);
                return InjectorHandoff.CreateRequest(plan.Payload,root,InjectorHandoff.ReadyFile(root),parent.Id,startTicks);
            }

            // Even a manifest this launcher cannot understand reaches native
            // preflight. Rejection must leave the parent and installation intact.
            void ExpectRejection(string feedDigest,string reason)
            {
                var attempt = Request(feedDigest);
                using var rejected = StartUpdater(attempt);
                if (!rejected.WaitForExit(10000) || rejected.ExitCode != InjectorHandoff.PreflightFailed || parent.HasExited ||
                    File.Exists(attempt.ReadyFile) || File.Exists(target) || File.Exists(receipt))
                {
                    StopFixtureProcess(rejected);
                    throw new Exception("Expected native rejection before readiness for " + reason);
                }
                Console.WriteLine("PASS: native preflight rejected " + reason + " before readiness.");
            }
            ExpectRejection((digest[0] == '0' ? "1" : "0") + digest[1..],"the wrong feed digest");
            ExpectRejection(Publish(manifest.Replace("\"copy\"","\"future-operation\"")),"an unsupported operation");
            ExpectRejection(Publish(manifest.Replace("\"0.1.8\"","\"0.1.9\"")),"an insufficient installer baseline");
            var request = Request(Publish(manifest));
            string ready = request.ReadyFile;
            using Process updaterProcess = StartUpdater(request);
            var clock = Stopwatch.StartNew();
            string? content = null;
            while(clock.Elapsed < TimeSpan.FromSeconds(15))
            {
                if(File.Exists(ready))
                {
                    try { content = File.ReadAllText(ready); } catch (IOException) { }
                    if(content is not null) break;
                }
                if(updaterProcess.WaitForExit(50)) break;
            }
            Console.WriteLine("ready document: " + (content ?? "<missing>").Replace("\r","").Replace("\n"," "));
            if(content is null || !InjectorHandoff.IsReady(content,request) || parent.HasExited ||
                File.Exists(target) || File.Exists(receipt))
            {
                StopFixtureProcess(updaterProcess);
                return 1;
            }
            StopFixtureProcess(parent);
            if(!updaterProcess.WaitForExit(30000))
            {
                StopFixtureProcess(updaterProcess);
                Console.Error.WriteLine("FAIL: updater timed out after parent exit.");
                return 1;
            }
            Console.WriteLine("updater finished: " + updaterProcess.ExitCode);
            if(updaterProcess.ExitCode != 0 ||
                !File.ReadAllBytes(target).SequenceEqual(File.ReadAllBytes(payload)) ||
                File.ReadAllText(oldJournal) != staleRecord ||
                InjectorState.ReadReceipt(root) != new InjectorReceipt("stable",version,digest))
                return 1;
        }
        finally { StopFixtureProcess(parent); }
        Console.WriteLine("PASS: updater installed first, direct Workshop copy after parent exit, receipt, and stale journal left untouched.");
        Console.WriteLine("PASS: the shipping updater's ready document satisfies the launcher handshake (isolated root).");
        return 0;
    }

    private static Process StartUpdater(HandoffRequest request)
    {
        ProcessStartInfo command = InjectorHandoff.CommandLine(request);
        command.CreateNoWindow = true;
        command.UseShellExecute = false; // Fail instead of prompting for elevation.
        return Process.Start(command) ?? throw new IOException("the updater did not start");
    }

    private static void StopFixtureProcess(Process process)
    {
        if(process.HasExited) return;
        process.Kill();
        if(!process.WaitForExit(5000)) throw new TimeoutException("Fixture process did not exit.");
    }
}
