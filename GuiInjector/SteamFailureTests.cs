using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class SteamFailureTests
{
    private static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }
    internal static void Run()
    {
        const string stderr = "Steam_SetMinidumpSteamID: [API loaded no]\nDetailed native failure\n   at Example()";
        var original = new SteamOperationException(SteamFailure.StartSteam,new IOException("BLoggedOn false"),true);
        var failure = SteamFailure.FromProcess(1,JsonSerializer.Serialize(SteamFailure.FromException(original)),stderr);
        Check(failure is SteamOperationException { RequiresSteamLogin: true } && failure.Message == SteamFailure.StartSteam,"Lost Steam connection error across helper boundary.");
        Check(failure.ToString().Contains(stderr) && !failure.Message.Contains("Example"),"Diagnostics lost or leaked into user message.");
        foreach (var input in new string?[]{null,"invalid JSON", "null", JsonSerializer.Serialize(new SteamFailure(new string('x',400))), JsonSerializer.Serialize(new SteamFailure("bad\nmessage",true))})
            Check(SteamFailure.FromProcess(1,input,stderr) is SteamOperationException { RequiresSteamLogin: false },"Malformed helper output triggered shutdown.");
        var metadata = SteamFailure.FromProcess(1,JsonSerializer.Serialize(SteamFailure.FromException(new IOException("Component manifest ID mismatch."))),stderr);
        Check(metadata is SteamOperationException { RequiresSteamLogin: false },"Metadata failure misclassified as Steam connectivity.");
        foreach (int code in new[]{3,21,15})
        {
            try { DownloadCompletion.Wait(42,() => true,() => {},() => code,() => false,() => false,() => {},() => {}); throw new Exception("Accepted failed download."); }
            catch (SteamOperationException ex) { Check(ex.RequiresSteamLogin == (code is 3 or 21),"Wrong download failure classification."); }
        }
        try { DownloadCompletion.Wait(42,() => false,() => {},() => null,() => false,() => false,() => {},() => {}); throw new Exception("Accepted rejected download."); }
        catch (SteamOperationException ex) { Check(!ex.RequiresSteamLogin,"Queue rejection alone cannot prove lost connection."); }
        Console.WriteLine("PASS: Steam failure transport, retained diagnostics, malformed output, and connection versus metadata/download errors. No Steam calls.");
    }

    internal static void RunUi(MainWindow window)
    {
        var run = typeof(MainWindow).GetMethod("RunOperation",BindingFlags.Instance | BindingFlags.NonPublic)!;
        Task Fail(Exception error) => (Task)run.Invoke(window,[new Func<Task>(() => Task.FromException(error)),"test.failure"])!;
        var footer = window.GetVisualDescendants().OfType<Border>().Single(x => x.Name == "PreparationFooter");
        double height = footer.Bounds.Height;
        Fail(new IOException(string.Concat(Enumerable.Repeat("long diagnostic line\n",100)))).GetAwaiter().GetResult();
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
        Check(window.IsVisible && window.OwnedWindows.Count == 0,"Ordinary error closed launcher or showed Steam dialog.");
        Check(footer.Bounds.Height == height && height == 100,"Long error expanded Play footer.");
        bool closed = false; window.Closed += (_,_) => closed = true;
        const string detail = "Synthetic Steam native failure retained in session log";
        var error = SteamFailure.FromProcess(1,JsonSerializer.Serialize(new SteamFailure(SteamFailure.StartSteam,true)),detail);
        var pending = Fail(error);
        Dispatcher.UIThread.RunJobs();
        var dialog = window.OwnedWindows.Single();
        Check(!pending.IsCompleted && !closed,"Launcher did not wait for acknowledgement.");
        Check(dialog.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == "Please make sure Steam is running and logged in"),"Steam dialog wording differs.");
        Check(SessionLog.Current!.Text.Contains(detail),"Connection diagnostics not logged.");
        dialog.Close(); Check(dialog.IsVisible,"Dialog dismissed without OK.");
        var ok = dialog.GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == "OK");
        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Check(pending.IsCompleted && closed && !window.IsVisible,"OK did not close the launcher.");
        pending.GetAwaiter().GetResult();
        Console.WriteLine("PASS: actual operation failure shows exact Steam dialog, waits for OK, then closes launcher; other errors keep fixed footer.");
    }
}
