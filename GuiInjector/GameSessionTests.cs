using System.Diagnostics;
using System.IO.Compression;
using System.Globalization;
using System.Text;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class GameSessionTests
{
    private static void Check(bool valid,string message) { if (!valid) throw new Exception(message); }
    internal static async Task Run(string root)
    {
        var start = new DateTimeOffset(2026,9,11,12,0,0,TimeSpan.Zero).AddMilliseconds(350);
        var end = start.AddMinutes(1);
        string Report(int pid,string time) => $"WorldOverhaulLoader unhandled exception report\r\nUTC timestamp: {time}\r\nProcess ID: {pid}\r\nException code: 0xC0000005\r\n";
        string current = Report(42,"20260911-120030");
        GameExit Classify(int code,string? before,string? after) => GameSessionMonitor.Classify(42,code,start,end,before,after);
        Check(!Classify(0,null,null).Crashed,"Normal exit classified as crash.");
        Check(!Classify(1,null,null).Crashed && !Classify(unchecked((int)0xC000013A),null,null).Crashed,"Unproven error/console close classified as crash.");
        Check(Classify(unchecked((int)0xC0000005),null,null).Crashed,"Access violation without a report was missed.");
        Check(Classify(0,null,current) is { Crashed: true, HasCurrentReport: true },"Matching crash report was missed.");
        Check(!Classify(0,current,current).Crashed,"Retained report triggered a new crash.");
        foreach (string invalid in new[] {Report(99,"20260911-120030"),Report(42,"20260911-115959"),Report(42,"20260911-120200"),Report(42,"bad timestamp"),"Process ID: 42\nUTC timestamp: 20260911-120030"})
            Check(!Classify(0,null,invalid).Crashed,"Wrong PID, stale/future or malformed report accepted.");
        Check(Classify(0,null,Report(42,"20260911-120000")).Crashed,"Second-precision startup crash was missed.");
        string game = Path.Combine(root,"game-monitor");
        string path = Configuration.Within(game,"WorldOverhaul/logs/crash.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path,current);
        Check(GameSessionMonitor.ReadReport(game) == current,"Crash report file not read.");
        File.WriteAllText(path,new string('x',65537)); Check(GameSessionMonitor.ReadReport(game) == null,"Oversized report accepted.");
        // Crash-dump association: only the dump the Loader wrote for the crash this
        // launcher observed itself may ever be offered to a report.
        string dumpGame = Path.Combine(root,"crash-dump-session"), dumpLogs = Path.Combine(dumpGame,"WorldOverhaul/logs");
        Directory.CreateDirectory(dumpLogs);
        var crashStart = new DateTimeOffset(2026,9,11,12,0,0,TimeSpan.Zero); var crashEnd = crashStart.AddSeconds(30);
        string crashText = "WorldOverhaulLoader unhandled exception report - format 2\r\nUTC timestamp: 2026-09-11T12:00:10.500Z\r\nProcess ID: 77; Thread ID: 1\r\nCollection started; missing completion marker means reporting was interrupted.\r\nMinidump: written; error=0x00000000\r\nMinidump path: logs/crash.dmp (local; excluded from text report uploads)\r\n";
        string dumpFile = Path.Combine(dumpLogs,"crash.dmp");
        File.WriteAllText(Path.Combine(dumpLogs,"crash.txt"),crashText,new UTF8Encoding(false));
        File.WriteAllBytes(dumpFile,Enumerable.Range(0,4096).Select(i=>(byte)i).ToArray());
        File.SetLastWriteTimeUtc(dumpFile,crashStart.AddSeconds(12).UtcDateTime);
        var crashExit = GameSessionMonitor.Classify(77,unchecked((int)0xC0000005),crashStart,crashEnd,null,crashText) with { GameRoot = dumpGame };
        Check(crashExit is { Crashed: true, HasCurrentReport: true },"Deployed ISO format-2 crash report was not classified.");
        CrashSessionEvidence evidence = CrashReportAttachment.Capture(dumpGame,crashExit) ?? throw new Exception("Observed crash produced no dump evidence.");
        Check(CrashReportAttachment.Inspect(dumpGame,evidence) is { State: CrashDumpState.Ready },"Observed crash dump was not offered.");
        if (OperatingSystem.IsWindows()) {
            using (var writer = new FileStream(dumpFile,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite | FileShare.Delete)) {
                Check(!CrashReportAttachment.Inspect(dumpGame,evidence).Ready,"Dump open for writing was treated as a stable attachment.");
                try { CrashReportAttachment.Build(dumpGame,evidence,out _); throw new Exception("Writable dump was attached."); }
                catch (InvalidDataException) { }
            }
            Check(CrashReportAttachment.Inspect(dumpGame,evidence).Ready,"Unchanged dump remained unavailable after its writer closed.");
        }
        var dumpAttachment = CrashReportAttachment.Build(dumpGame,evidence,out string dumpNote);
        using (var dumpZip = new ZipArchive(new MemoryStream(dumpAttachment.Bytes)))
            Check(dumpAttachment.Name == CrashReportAttachment.FileName && dumpZip.GetEntry("crash.dmp") != null && dumpNote.Contains("crash.dmp"),"Compressed crash dump lost the dump entry or disclosure.");
        Check(BugReportSubmission.Build(dumpGame,"reporter","Crash on launch","issue",Guid.NewGuid(),[],true,crashSession:evidence).Attachments.Any(file => file.Name == CrashReportAttachment.FileName),"Report for an observed crash omitted the dump.");
        Check(BugReportSubmission.Build(dumpGame,"reporter","Crash on launch","issue",Guid.NewGuid(),[],false,crashSession:evidence).Attachments.Count == 0,"Logs opt-out still attached the crash dump.");
        Check(BugReportSubmission.Build(Path.Combine(root,"other-installation"),"reporter","Crash on launch","issue",Guid.NewGuid(),[],true,crashSession:evidence).Attachments.All(file => file.Name != CrashReportAttachment.FileName),"Dump from another installation was attached.");
        // A dump that exists without an observed crash session is never uploaded.
        var orphan = BugReportSubmission.Build(dumpGame,"reporter","Crash on launch","issue",Guid.NewGuid(),[],true);
        Check(orphan.Attachments.All(file => file.Name != CrashReportAttachment.FileName) && orphan.CrashDump!.StartsWith("No crash dump is attached"),"Existing crash.dmp alone produced a dump attachment.");
        // Stale: written before the observed session.
        File.SetLastWriteTimeUtc(dumpFile,crashStart.AddHours(-1).UtcDateTime);
        Check(CrashReportAttachment.Inspect(dumpGame,CrashReportAttachment.Capture(dumpGame,crashExit)!).State == CrashDumpState.Stale,"Dump older than the session was offered.");
        // Missing: the Loader report survives but the dump does not.
        File.SetLastWriteTimeUtc(dumpFile,crashStart.AddSeconds(12).UtcDateTime);
        File.Delete(dumpFile);
        Check(CrashReportAttachment.Inspect(dumpGame,CrashReportAttachment.Capture(dumpGame,crashExit)!).State == CrashDumpState.Missing,"Missing dump was offered.");
        // Replaced: identical length and timestamp, different tail bytes.
        byte[] original = Enumerable.Range(0,4096).Select(i=>(byte)i).ToArray(); byte[] replaced = [..original]; replaced[^1]++;
        File.WriteAllBytes(dumpFile,original); File.SetLastWriteTimeUtc(dumpFile,crashStart.AddSeconds(12).UtcDateTime);
        var recorded = CrashReportAttachment.Capture(dumpGame,crashExit)!;
        Check(CrashReportAttachment.Inspect(dumpGame,recorded).State == CrashDumpState.Ready,"Unchanged dump was rejected.");
        File.WriteAllBytes(dumpFile,replaced); File.SetLastWriteTimeUtc(dumpFile,crashStart.AddSeconds(12).UtcDateTime);
        Check(CrashReportAttachment.Inspect(dumpGame,recorded).State == CrashDumpState.Replaced,"Replaced dump was offered.");
        // Content changed in the middle with the length and timestamp retained: the
        // cheap head/tail disclosure fingerprint cannot see it, so attaching must be
        // refused on the full content hash of the bytes that would be compressed.
        string middleGame = Path.Combine(root,"crash-dump-middle"), middleLogs = Path.Combine(middleGame,"WorldOverhaul/logs");
        Directory.CreateDirectory(middleLogs);
        File.WriteAllText(Path.Combine(middleLogs,"crash.txt"),crashText,new UTF8Encoding(false));
        string middleFile = Path.Combine(middleLogs,"crash.dmp");
        byte[] middleBody = Enumerable.Range(0,16 * 1024).Select(i=>(byte)i).ToArray();
        File.WriteAllBytes(middleFile,middleBody);
        File.SetLastWriteTimeUtc(middleFile,crashStart.AddSeconds(12).UtcDateTime);
        var middleRecorded = CrashReportAttachment.Capture(middleGame,crashExit with { GameRoot = middleGame })!;
        Check(CrashReportAttachment.Inspect(middleGame,middleRecorded).State == CrashDumpState.Ready,"Middle-change fixture dump was not recorded.");
        byte[] middleOnly = [..middleBody]; middleOnly[middleOnly.Length / 2]++;
        File.WriteAllBytes(middleFile,middleOnly);
        File.SetLastWriteTimeUtc(middleFile,crashStart.AddSeconds(12).UtcDateTime);
        Check(CrashReportAttachment.Inspect(middleGame,middleRecorded).State == CrashDumpState.Ready,"Cheap disclosure fingerprint unexpectedly saw a middle-only change.");
        try { CrashReportAttachment.Build(middleGame,middleRecorded,out _); throw new Exception("A dump edited in the middle after the crash was attached."); }
        catch (InvalidDataException ex) { Check(ex.Message.Contains("no longer matches"),"Middle-only dump edit was not refused on content."); }
        // Session mismatch: a newer Loader report invalidates the recording.
        string newerReport = "WorldOverhaulLoader unhandled exception report - format 2\r\nUTC timestamp: 2026-09-11T12:05:00.000Z\r\nProcess ID: 77; Thread ID: 1\r\nMinidump: written; error=0x00000000\r\n";
        File.WriteAllText(Path.Combine(dumpLogs,"crash.txt"),newerReport,new UTF8Encoding(false));
        Check(CrashReportAttachment.Inspect(dumpGame,recorded).State == CrashDumpState.ReportReplaced,"Replaced Loader report kept its dump.");
        string notWritten = crashText.Replace("Minidump: written; error=0x00000000","Previous crash.dmp remains (Win32 32); it does not belong to this report");
        File.WriteAllText(Path.Combine(dumpLogs,"crash.txt"),notWritten,new UTF8Encoding(false));
        Check(CrashReportAttachment.Inspect(dumpGame,CrashReportAttachment.Capture(dumpGame,crashExit with { CrashReportText = notWritten })!).State == CrashDumpState.NotWritten,"Foreign or failed Loader dump was offered.");
        Check(CrashReportAttachment.Inspect(dumpGame,null).State == CrashDumpState.NotObserved,"Dump without an observed crash was offered.");
        if (OperatingSystem.IsWindows()) {
            // Harmless owned child processes, not the game. Exercise real exit observation
            // and cancellation without injecting, crashing or killing any process.
            Process Child(string command) => Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell/v1.0/powershell.exe")) {
                UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "-NoProfile", "-NonInteractive", "-Command",command }
            })!;
            var normal = Child("exit 0");
            var launchFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var wait = GameSessionMonitor.Watch(normal,game,DateTimeOffset.UtcNow,null,launchFinished.Task,CancellationToken.None);
            await normal.WaitForExitAsync();
            Check(!wait.IsCompleted,"Observer released process before launch finished.");
            launchFinished.SetResult(); Check((await wait).ExitCode == 0,"Real process exit not observed.");
            using var cancelled = new CancellationTokenSource();
            var alive = Child("Start-Sleep -Milliseconds 800; exit 0");
            using var proof = Process.GetProcessById(alive.Id);
            var cancelWait = GameSessionMonitor.Watch(alive,game,DateTimeOffset.UtcNow,null,Task.CompletedTask,cancelled.Token);
            cancelled.Cancel();
            try { await cancelWait; throw new Exception("Cancelled monitor completed normally."); } catch (OperationCanceledException) { }
            Check(!proof.HasExited,"Cancelling observer terminated child."); await proof.WaitForExitAsync();
        }
        Console.WriteLine("PASS: game-exit classification, stale/wrong-session report rejection, exact owned process exit, launch handoff and non-terminating cancellation. No game or injection.");
    }
    internal static void RunUi(string outputFolder)
    {
        string root = Path.Combine(AppContext.BaseDirectory,"test-work","game-exit-ui-" + Guid.NewGuid().ToString("N"));
        InjectorConfiguration.LoadOrCreate(Path.Combine(root, "WorldOverhaul")).SaveUiMode(LauncherMode.Player);
        var window = new MainWindow(root, launcherOnly: true); window.Show(); window.Navigate("home"); Dispatcher.UIThread.RunJobs();
        var method = typeof(MainWindow).GetMethod("HandleGameExit",BindingFlags.Instance | BindingFlags.NonPublic)!;
        Task Exit(GameExit result) => (Task)method.Invoke(window,[result])!;
        try {
            Exit(new(42,0,false,false)).GetAwaiter().GetResult();
            Check(window.OwnedWindows.Count == 0,"Normal exit opened dialog.");
            var no = Exit(new(42,unchecked((int)0xC0000005),true,false)); Dispatcher.UIThread.RunJobs();
            var dialog = window.OwnedWindows.Single();
            Check(dialog.Name == "GameCrashDialog" && !no.IsCompleted,"Crash prompt not shown/awaited.");
            using (var bitmap = new RenderTargetBitmap(new PixelSize(450,190),new Vector(96,96))) {
                bitmap.Render(dialog); bitmap.Save(Path.Combine(outputFolder,"crash-prompt.png"));
            }
            dialog.GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == "No").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs(); Check(no.IsCompleted && window.OwnedWindows.Count == 0,"No did not dismiss dialog.");
            Check(!window.GetVisualDescendants().OfType<TextBox>().Any(x => x.Name == "BugDescription"),"No navigated to report.");
            var yes = Exit(new(42,1,true,true)); Dispatcher.UIThread.RunJobs();
            window.OwnedWindows.Single().GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == "Yes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Check(yes.IsCompleted && window.GetVisualDescendants().OfType<TextBox>().Any(x => x.Name == "BugDescription"),"Yes did not open bug report page.");
            Check(window.GetVisualDescendants().OfType<CheckBox>().Single(x => x.Name == "BugIncludeLogs").IsChecked == true,"Report logs not selected by default.");
            Check(!SessionLog.Current!.Text.Contains("Bug report submitted"),"Prompt submitted a report automatically.");
            // The production path records the dump for the crash it observed and the
            // report page discloses it before submitting.
            string gameLogs = Path.Combine(root,"WorldOverhaul","logs"); Directory.CreateDirectory(gameLogs);
            var uiStart = DateTimeOffset.UtcNow.AddSeconds(-30); var uiEnd = DateTimeOffset.UtcNow;
            string uiReport = "WorldOverhaulLoader unhandled exception report - format 2\r\nUTC timestamp: " + uiStart.AddSeconds(10).ToString("yyyy-MM-ddTHH:mm:ss.fffZ",CultureInfo.InvariantCulture) + "\r\nProcess ID: 99; Thread ID: 4\r\nMinidump: written; error=0x00000000\r\nMinidump path: logs/crash.dmp (local; excluded from text report uploads)\r\n";
            File.WriteAllText(Path.Combine(gameLogs,"crash.txt"),uiReport,new UTF8Encoding(false));
            string uiDump = Path.Combine(gameLogs,"crash.dmp");
            File.WriteAllBytes(uiDump,Enumerable.Range(0,8192).Select(i=>(byte)i).ToArray());
            File.SetLastWriteTimeUtc(uiDump,uiStart.AddSeconds(12).UtcDateTime);
            var uiExit = GameSessionMonitor.Classify(99,unchecked((int)0xC0000005),uiStart,uiEnd,null,uiReport) with { GameRoot = root };
            var dumpPrompt = Exit(uiExit); Dispatcher.UIThread.RunJobs();
            window.OwnedWindows.Single().GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == "Yes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Check(dumpPrompt.IsCompleted,"Crash dismissal did not complete the prompt.");
            string disclosure = window.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Name == "BugLogDetails").Text ?? "";
            Check(disclosure.Contains("crash.dmp") && disclosure.Contains("crash.txt") && !disclosure.Contains("crash-dump.zip"),"Observed crash evidence was not disclosed as report ZIP contents.");
            // A new session must not inherit the previous session's evidence: the
            // launcher clears it before monitoring the next run, so a later report
            // cannot auto-attach the previous crash's dump.
            var observedField = typeof(MainWindow).GetField("observedCrash",BindingFlags.Instance | BindingFlags.NonPublic)!;
            Check(observedField.GetValue(window) is not null,"Observed crash evidence was not recorded.");
            var nextSession = new TaskCompletionSource<GameExit>(TaskCreationOptions.RunContinuationsAsynchronously);
            typeof(MainWindow).GetMethod("ObserveGame",BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window,[nextSession.Task]);
            Check(observedField.GetValue(window) is null,"A new session kept the previous crash dump evidence.");
            // Simulate a newly overwritten Loader log. Its startup interval places the old dump before this run.
            string activeLoader = Path.Combine(gameLogs, "world_overhaul_loader.txt");
            File.WriteAllText(activeLoader, "core#3#1000#0#00:00:00#COMPLETED#new startup\n");
            nextSession.SetResult(new GameExit(100,0,false,false) with { GameRoot = root });
            Dispatcher.UIThread.RunJobs();
            window.Navigate("home"); window.Navigate("bugreport"); Dispatcher.UIThread.RunJobs();
            Check(!(window.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Name == "BugLogDetails").Text ?? "").Contains("crash.dmp"),"A new session left the previous crash dump offered.");
            File.Delete(Path.Combine(gameLogs,"crash.txt"));
            File.SetLastWriteTimeUtc(uiDump, File.GetLastWriteTimeUtc(activeLoader));
            var reportless = Exit(new(99,unchecked((int)0xC0000005),true,false)); Dispatcher.UIThread.RunJobs();
            window.OwnedWindows.Single().GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == "Yes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Check(reportless.IsCompleted,"Crash dismissal without a Loader report did not complete.");
            Check((window.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Name == "BugLogDetails").Text ?? "").Contains("crash.dmp"),"A recent standalone crash dump was missing from the report disclosure.");
            Console.WriteLine("PASS: crash Yes/No modal, no automatic submission, latest-session dump disclosure and stale dump exclusion.");
        }
        finally { window.Close(); }
    }
}
