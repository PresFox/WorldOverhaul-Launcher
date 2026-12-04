using System.Diagnostics;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class LauncherLogTests
{
    private static void Check(bool value,string message) { if (!value) throw new Exception(message); }
    internal static async Task Run(string root)
    {
        string runtime = Path.Combine(root,"logging");
        Directory.CreateDirectory(Path.Combine(runtime,"logs"));
        string path = Path.Combine(runtime,"logs/gui_injector.log");
        File.WriteAllText(path,"previous-session-marker");
        using (var log = new SessionLog(runtime))
        {
            Check(!File.ReadAllText(path).Contains("previous-session-marker"),"Old session was not overwritten.");
            await log.RunAsync("test.preparation",async () =>
            {
                await Task.Yield();
                await log.RunAsync("test.download",async () => { await Task.Yield(); log.Write("context-after-await"); });
                log.Write("parent-context-restored");
            });
            var expected = new IOException("failure-marker",new System.ComponentModel.Win32Exception(5));
            try { await log.RunAsync("test.failure",() => Task.FromException(expected)); }
            catch (IOException caught) { Check(ReferenceEquals(caught,expected),"Logging replaced the original exception."); log.WriteException("HANDLED test failure",caught); }
            log.Changed += () => throw new InvalidOperationException("observer failure");
            log.Write("observer-test");
            string text = log.Text;
            Check(text.Contains("stage=test.download] context-after-await") && text.Contains("stage=test.preparation] parent-context-restored"),"Async stage context lost or leaked.");
            Check(text.Contains("ERROR durationMs=") && text.Contains("HResult=0x") && text.Contains("HANDLED test failure") && text.Contains("System.ComponentModel.Win32Exception"),"Exception outcome/inner exception missing.");
            Check(text.Contains("FIRST_CHANCE") && text.Contains("throwing call path") && text.Contains("pid="),"First-chance/process context missing.");
            using (SessionLog.SuppressFirstChance())
                try { throw new IOException("suppressed-transport-secret"); } catch (IOException) { }
            Check(!log.Text.Contains("suppressed-transport-secret"),"Transport suppression regressed.");
            log.Write("https://discord.com/api/webhooks/123/webhook-secret?wait=true https://user:pass@example.org/feed.json?token=query-secret#fragment");
            Check(!log.Text.Contains("webhook-secret") && !log.Text.Contains("query-secret") && !log.Text.Contains("user:pass") && log.Text.Contains("example.org/feed.json"),"URL credentials leaked or useful endpoint lost.");
        }
        string beforeHelper = File.ReadAllText(path);
        var sink = new List<string>();
        using (var helper = new SessionLog(runtime,sink.Add)) helper.Write("helper-only-marker");
        Check(File.ReadAllText(path) == beforeHelper && sink.Any(x => x.Contains("helper-only-marker")),"Helper truncated/wrote the parent log.");

        var binding = new ComponentBinding(42,["gui","buildings"],"fixture");
        try { ComponentSwitches.Read("[component.gui]\r\npackage=world_overhaul\r\n",binding,"fixture/configuration.ini"); throw new Exception("Accepted missing flags."); }
        catch (InvalidDataException ex)
        {
            Check(ex.Message.Contains("fixture/configuration.ini") && ex.Message.Contains("[component.gui] has no enabled") && ex.Message.Contains("missing [component.buildings] section"),"Missing component/flag not identified.");
        }
        try { ComponentSwitches.Read("# comment\r\n[component.gui]\r\nenabled=true\r\n",binding,"fixture.ini"); throw new Exception("Accepted invalid flag."); }
        catch (InvalidDataException ex) { Check(ex.Message.Contains("line 3") && ex.Message.Contains("[component.gui]"),"Config error lacks section/line."); }

        var download = new SteamDownloadDiagnostics(42);
        string first = download.Update(TimeSpan.Zero,17,false,true,230,240,100)!;
        Check(first.Contains("0x00000011") && first.Contains("Downloading") && first.Contains("230/240"),"Steam snapshot missing flags/bytes.");
        Check(download.Update(TimeSpan.FromSeconds(1),17,false,true,230,240,99) == null,"Unchanged polling flooded diagnostics.");
        string waiting = download.Update(TimeSpan.FromSeconds(2),5,false,false,0,0,98)!;
        Check(waiting.Contains("waitingFor=DownloadItemResult callback;") && waiting.Contains("lastReportedBytes=230/240") && waiting.Contains("downloadInfoAvailable=False"),"Lost callback or vanished byte counter cannot be diagnosed.");
        string heartbeat = download.Update(TimeSpan.FromSeconds(32),5,false,false,0,0,68)!;
        Check(heartbeat.Contains("unchangedSeconds=30.0"),"Stall heartbeat missing.");
        Check(download.Update(TimeSpan.FromSeconds(33),13,true,false,0,0,67)!.Contains("waitingFor=current installed state;"),"Callback-before-install not distinguished.");
        int pumps = 0;
        try { DownloadCompletion.Wait(42,() => true,() => pumps++,() => null,() => true,() => pumps >= 2,() => {},() => {}); throw new Exception("Accepted missing callback."); }
        catch (IOException ex) { Check(ex.Message.Contains("callbackConfirmed=False; installedCurrent=True"),"Timeout lost completion predicates."); }

        var messages = new List<string>();
        var progress = new List<string>();
        var capture = new SteamHelperCapture(messages.Add,progress.Add);
        capture.Output("DIAGNOSTIC " + JsonSerializer.Serialize("callback awaiting\nstate=5"));
        capture.Output("PROGRESS downloading"); capture.Output("{\"AppId\":784150}");
        capture.Output("ERROR " + JsonSerializer.Serialize(new SteamFailure("fixture failed")));
        capture.Error("stderr-before-exit");
        Check(messages.Any(x => x.Contains("callback awaiting")) && messages.Any(x => x.Contains("stderr-before-exit")) && progress.SequenceEqual(["downloading"]) && capture.FinalJson!.Contains("784150") && capture.FailureReport != null,"Helper diagnostics/progress/result mixed or lost.");
        capture.Error(new string('x',SteamHelperCapture.TailLimit + 100)); capture.Error("tail-marker");
        Check(capture.StderrTail.Length <= SteamHelperCapture.TailLimit && capture.StderrTail.Contains("tail-marker"),"Helper stderr retention unbounded or lost latest output.");

        if (OperatingSystem.IsWindows()) await CheckProcessCapture(Path.Combine(root,"helper-capture"));
        Console.WriteLine("PASS: launcher stage/exception context, log overwrite and helper isolation, redaction/suppression, missing component IDs/lines, Steam wait predicates/heartbeat, live helper stderr and cancellation/timeout evidence. No Steam/game calls.");
    }

    private static async Task CheckProcessCapture(string root)
    {
        // Harmless owned PowerShell children exercise actual redirected pipes and
        // timeout cleanup. They never load Steam or start/inject the game.
        ProcessStartInfo Child(string script) => new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell/v1.0/powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command",script }
        };
        using var log = new SessionLog(root);
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        void StopOnEvidence() { if (log.Text.Contains("HELPER_STDERR fixture-stderr-ready")) cancel.Cancel(); }
        log.Changed += StopOnEvidence;
        try
        {
            await SteamInventory.QueryHelper(Child("[Console]::Out.WriteLine('DIAGNOSTIC \"fixture-waiting\"'); [Console]::Error.WriteLine('fixture-stderr-ready'); Start-Sleep -Seconds 20"),"test-cancel",cancel.Token,15,false);
            throw new Exception("Fixture was not cancelled.");
        }
        catch (IOException ex)
        {
            Check(ex.Message.Contains("cancelled by caller") && ex.Message.Contains("stopped=True") && ex.ToString().Contains("fixture-stderr-ready") && log.Text.Contains("fixture-waiting"),"Cancellation lost streamed/tail evidence or misclassified timeout.");
        }
        finally { log.Changed -= StopOnEvidence; }
        try
        {
            await SteamInventory.QueryHelper(Child("[Console]::Error.WriteLine('fixture-timeout'); Start-Sleep -Seconds 20"),"test-timeout",CancellationToken.None,2,false);
            throw new Exception("Fixture did not time out.");
        }
        catch (IOException ex) { Check(ex.Message.Contains("timed out after 2s") && ex.ToString().Contains("fixture-timeout"),"Timeout lost stderr or reason."); }
        var result = await SteamInventory.QueryHelper(Child("[Console]::Error.WriteLine('fixture-success-stderr'); [Console]::Out.WriteLine('{\"AppId\":784150,\"Interface\":\"test\",\"Items\":[]}')"),"test-success",CancellationToken.None,10,false);
        Check(result.AppId == 784150 && log.Text.Contains("fixture-success-stderr") && log.Text.Contains("exitCode=0"),"Successful helper stderr/result/exit diagnostics missing.");
    }
}
