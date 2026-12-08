using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class LauncherWorkflowTests
{
    private static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }
    internal static void Run()
    {
        var saved = new[]{"SteamAppId","SteamGameId"}.ToDictionary(k=>k,Environment.GetEnvironmentVariable);
        try {
            foreach(string? inherited in new string?[]{null,"1234567890123456789","784150"}) {
                foreach(string key in saved.Keys)Environment.SetEnvironmentVariable(key,inherited);
                var gameStart = GameLaunch.CreateStartInfo(Path.GetTempPath());
                Check(gameStart.Environment["SteamAppId"] == "784150" && gameStart.Environment["SteamGameId"] == "784150", "Game inherited shortcut identity.");
                Check(saved.Keys.All(k => Environment.GetEnvironmentVariable(k) == inherited), "Game launch altered parent Steam identity.");
                Check(gameStart.FileName == Path.Combine(Path.GetTempPath(), "SOVIET64.exe") && gameStart.WorkingDirectory == Path.GetTempPath() && !gameStart.UseShellExecute, "Game launch context changed.");
                foreach(string command in new[]{"--steam-prepare-launcher","--steam-inventory","--steam-ensure-required","--steam-prepare","--steam-retire-branch"}) {
                    var start=SteamInventory.SelfStart(Path.GetTempPath(),command);
                    Check(start.Environment["SteamAppId"]=="784150"&&start.Environment["SteamGameId"]=="784150","Helper inherited shortcut identity.");
                    Check(saved.Keys.All(k=>Environment.GetEnvironmentVariable(k)==inherited),"Helper altered parent Steam identity.");
                    Check(start.WorkingDirectory==Path.GetTempPath()&&!start.UseShellExecute,"Helper launch context changed.");
                }
            }
        } finally {foreach(var entry in saved)Environment.SetEnvironmentVariable(entry.Key,entry.Value);}
        Console.WriteLine("PASS: Game launch and Steam helper pin game identity for absent, shortcut and correct inherited IDs without changing parent environment. No Steam calls.");
        var launcherStart = SteamInventory.SelfStart(Path.GetTempPath(),"--steam-prepare-launcher",42);
        Check(Program.Argument(launcherStart.ArgumentList.ToArray(),"--launcher-workshop-id") == "42","Launcher helper lost the current feed Workshop ID.");
        var queued = new DownloadInactivity();
        Check(!queued.Expired(TimeSpan.FromSeconds(59),false,0),"Queued item expired early.");
        Check(queued.Expired(TimeSpan.FromSeconds(60),false,0),"Queued item did not expire.");
        var active = new DownloadInactivity();
        for (int seconds = 1; seconds < 180; seconds++)
            Check(!active.Expired(TimeSpan.FromSeconds(seconds),true,(ulong)seconds),"Progressing download expired.");
        Check(!active.Expired(TimeSpan.FromSeconds(238),false,0),"Lost download info reset byte history.");
        Check(active.Expired(TimeSpan.FromSeconds(239),true,179),"Unchanged bytes did not expire.");
        var reset = new DownloadInactivity();
        reset.Expired(TimeSpan.Zero,true,500);
        Check(reset.Expired(TimeSpan.FromSeconds(60),true,100),"Regressing bytes prolonged a stalled download.");
        foreach (bool callbackReceived in new[] { false, true }) {
            var stalled = new DownloadInactivity();
            int ticks = 0;
            bool rejected = false;
            try {
                DownloadCompletion.Wait(42,() => true,() => {},() => callbackReceived ? 1 : null,
                    () => false,() => ticks > 70,() => ticks++,() => {
                        if (stalled.Expired(TimeSpan.FromSeconds(ticks),true,0))
                            throw new SteamOperationException("No download progress for 60 seconds.");
                    });
            } catch (SteamOperationException) { rejected = true; }
            Check(rejected && ticks == 60,"Download wait bypassed inactivity deadline while awaiting completion.");
        }
        var failure = SteamFailure.FromException(new SteamOperationException("Steam made no download progress for 60 seconds."));
        Check(!failure.RequiresSteamLogin && failure.Message.Contains("60 seconds"),"Stall incorrectly requires login/exit.");
        Console.WriteLine("PASS: 60-second queued/stalled downloads, byte progress resets, unknown/regressing samples and retryable failure.");
    }

    internal static void CheckPreparationInputLock(MainWindow window)
    {
        var route = typeof(MainWindow).GetField("currentPage",BindingFlags.Instance | BindingFlags.NonPublic)!;
        string originalPage = (string)route.GetValue(window)!;
        static void Click(Window host, Button button)
        {
            host.UpdateLayout();
            var point = button.TranslatePoint(new Point(button.Bounds.Width / 2,button.Bounds.Height / 2),host)
                ?? throw new Exception("Test button is detached: " + button.Name);
            host.MouseMove(point,RawInputModifiers.None);
            host.MouseDown(point,MouseButton.Left,RawInputModifiers.None);
            host.MouseUp(point,MouseButton.Left,RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }

        window.Navigate("settings"); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
        var home = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "Navigation_home");
        var share = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "Navigation_share_content");
        var back = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SettingsBack");
        var mode = window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "LauncherModeChoice");
        var footerPlay = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "▶  PLAY");
        var status = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PreparationStatus");
        static double VisibleOpacity(Visual visual) => visual.GetVisualAncestors().Aggregate(visual.Opacity,(opacity,parent) => opacity * parent.Opacity);
        static Border Face(Button button) => button.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ButtonFace");
        static bool HasColor(IBrush? brush,string color) => brush is ISolidColorBrush solid && solid.Color == Color.Parse(color);
        var backPresenter = back.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter");
        var originalBackForeground = backPresenter.Foreground;
        var originalShareFace = Face(share).Background;
        var actions = new[]{home,share,back,footerPlay};
        var originalOpacities = actions.Select(VisibleOpacity).ToArray();
        double statusOpacity = VisibleOpacity(status);
        bool playWasEnabled = footerPlay.IsEffectivelyEnabled;
        Check(home.Focus(),"Could not focus sidebar button before preparation.");
        var finish = new TaskCompletionSource();
        Task locked = window.WithPreparationInputLocked(() => finish.Task);
        try
        {
            Check(!locked.IsCompleted && !home.IsEffectivelyEnabled && !mode.IsEffectivelyEnabled && !footerPlay.IsEffectivelyEnabled,
                "Preparation left the sidebar, Settings or footer enabled.");
            foreach (var button in actions)
                Check(Math.Abs(button.Opacity - 0.70) < 0.001,$"Preparation did not dim the whole {button.Name ?? button.Content?.ToString()} button.");
            Check(HasColor(Face(home).Background,"#454947") && HasColor(Face(share).Background,"#454947"),
                "The sidebar template still draws an active or locally coloured button face during preparation.");
            var homeLabel = home.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter");
            Check(HasColor(homeLabel.Foreground,"#EEF0EA"),"The disabled Home label lost contrast against the sidebar.");
            Check(HasColor(backPresenter.Foreground,"#635949"),"The Settings action presenter still draws an active label during preparation.");
            Check(VisibleOpacity(status) == statusOpacity,"Preparation dimmed its status text.");
            Check(!mode.Focus(),"A disabled setting took keyboard focus during preparation.");
            window.KeyPressQwerty(PhysicalKey.Enter,RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter,RawInputModifiers.None);
            Click(window,home);
            Check((string?)route.GetValue(window) == "settings","Keyboard or pointer input navigated during preparation.");
            window.Close();
            Check(window.IsVisible,"A window close request interrupted preparation.");

            var decision = window.ConfirmLauncherUpdate(new(InjectorUpdateKind.Upgrade,null,"Test launcher update"));
            Dispatcher.UIThread.RunJobs();
            var prompt = window.OwnedWindows.Single(w => w.Name == "LauncherUpdateDialog");
            var postpone = prompt.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "Not now");
            Check(postpone.IsEffectivelyEnabled && VisibleOpacity(postpone) == 1,"Preparation disabled or dimmed its update dialog.");
            Click(prompt,postpone);
            Check(decision.IsCompletedSuccessfully && !decision.Result && !home.IsEffectivelyEnabled,
                "The update prompt must accept a decision and leave the main window locked.");
        }
        finally { finish.SetResult(); Dispatcher.UIThread.RunJobs(); }
        Check(locked.IsCompletedSuccessfully && home.IsEffectivelyEnabled && mode.IsEffectivelyEnabled && footerPlay.IsEffectivelyEnabled == playWasEnabled,
            "Preparation completion did not restore the controls' existing enabled states.");
        Check(actions.Select(VisibleOpacity).SequenceEqual(originalOpacities) && !share.IsEffectivelyEnabled &&
            Equals(Face(share).Background,originalShareFace) && Equals(backPresenter.Foreground,originalBackForeground),
            "Unlocking did not restore ordinary button styling, including the locally coloured unavailable action.");
        var canceled = window.WithPreparationInputLocked(() => Task.FromCanceled(new CancellationToken(true)));
        Check(canceled.IsCanceled && home.IsEffectivelyEnabled,"Programmatic cancellation left the main window locked.");
        Click(window,home);
        Check((string?)route.GetValue(window) == "home","Sidebar click failed after preparation unlocked.");
        window.Navigate(originalPage); Dispatcher.UIThread.RunJobs();
    }

    internal static void RunUi()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        string root = Path.Combine(AppContext.BaseDirectory,"test-work","workflow-" + Guid.NewGuid().ToString("N"));
        var window = new MainWindow(root); window.Show(); Dispatcher.UIThread.RunJobs();
        object? Call(string name,params object[] args) => typeof(MainWindow).GetMethod(name,flags)!.Invoke(window,args);
        void Set(string name,object value) => typeof(MainWindow).GetField(name,flags)!.SetValue(window,value);
        IEnumerable<Button> Buttons() => window.GetVisualDescendants().OfType<Button>();
        var play = Buttons().Single(x => x.Content as string == "▶  PLAY");
        try {
            Check(!Buttons().Any(x => x.Content as string is "Components" or "Easy Start"),"Removed navigation visible.");
            window.Navigate("settings"); Dispatcher.UIThread.RunJobs();
            Check(!Buttons().Any(x => x.Content as string is "Validate installation" or "Sync Workshop rules" or "Reload navigation catalogue" or "Reload launcher configuration"),"Redundant Settings controls remain.");
            Check(!Buttons().Any(x => x.Content is "Cancel preparation"),"The main window still contains a redundant preparation cancellation button.");
            CheckPreparationInputLock(window);
            Check(!Buttons().Single(x => x.Content as string == "Use this installation").IsEffectivelyVisible,"Installation editor not collapsed.");
            Buttons().Single(x => x.Content as string == "Change installation…").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Check(Buttons().Single(x => x.Content as string == "Use this installation").IsEffectivelyVisible,"Change installation did not reveal editor.");
            var confirmation = (Task)Call("ConfirmResetDefinitions")!; Dispatcher.UIThread.RunJobs();
            var dialog = window.OwnedWindows.Single();
            Check(dialog.Name == "ResetDefinitionsDialog" && !confirmation.IsCompleted,"Reset ran without confirmation.");
            dialog.GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == "Cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Check(confirmation.IsCompleted && !SessionLog.Current!.Text.Contains("Force refresh:"),"Cancelled reset performed preparation.");
            Set("installationReady",true); Call("UpdatePlay"); Check(play.IsEnabled,"Prepared Play disabled.");
            int starts = 0;
            Func<Task<int>> launch = () => { starts++; return Task.FromResult(42); };
            ((Task)Call("StartPreparedGame",launch)!).GetAwaiter().GetResult();
            Check(starts == 1 && play.IsEnabled && !SessionLog.Current!.Text.Contains("Preparation: gameRoot="),"Play repeated preparation or discarded readiness.");
            var exit = new TaskCompletionSource<GameExit>();
            Call("ObserveGame",exit.Task); Check(!play.IsEnabled,"Play enabled while monitoring game.");
            exit.SetResult(new(42,0,false,false)); Dispatcher.UIThread.RunJobs();
            Check(play.IsEnabled,"Normal exit left Play disabled.");
            Call("InvalidatePreparation");
            ((Task)Call("HandleGameExit",new GameExit(42,0,false,false))!).GetAwaiter().GetResult();
            Call("UpdatePlay"); Check(!play.IsEnabled,"Normal exit revived invalid preparation.");
            try { ((Task)Call("StartPreparedGame",launch)!).GetAwaiter().GetResult(); throw new Exception("Unprepared launch accepted."); }
            catch (IOException) { }
            Check(starts == 1,"Unprepared launcher invoked game start.");
            window.Navigate("diagnostics"); Dispatcher.UIThread.RunJobs();
            Check(Buttons().Any(x => x.Content as string == "Reload launcher configuration"),"Diagnostics reload missing.");
            // A verified launcher payload offers the restart dialog and a decline
            // keeps the launcher open; a current or unpublished launcher never prompts.
            var updateWork = Path.Combine(root,"launcher-update"); Directory.CreateDirectory(Path.Combine(updateWork,"payload"));
            File.WriteAllText(Path.Combine(updateWork,"payload","worldOverhaul.exe"),"binary");
            string binaryHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("binary")));
            File.WriteAllText(Path.Combine(updateWork,"manifest.json"),JsonSerializer.Serialize(new{schemaVersion=1,type="injector",branch="stable",version="0.1.9",minimumInstallerVersion="0.1.8",operations=new object[]{new{operation="copy",source="payload/worldOverhaul.exe",destination="worldOverhaul.exe",sha256=binaryHash}}}));
            string manifestDigest = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(updateWork,"manifest.json"))));
            var updatePayload = InjectorPackage.Read(updateWork,new InjectorRequirement(42,"stable","0.1.9",manifestDigest));
            var gateConfig = (InjectorConfiguration)typeof(MainWindow).GetField("injectorConfig",flags)!.GetValue(window)!;
            var gateFeed = new InjectorVersionInfo("",LauncherPackage:new(42,"0.1.9",manifestDigest));
            var blockedGate = (Task<bool>)Call("EnsureLauncherCurrent",gateConfig,gateFeed,new SteamResult(SteamInventory.AppId,"fake",[]))!;
            var gateWait = System.Diagnostics.Stopwatch.StartNew();
            while (!blockedGate.IsCompleted && gateWait.Elapsed.TotalSeconds < 5) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(1); }
            Check(blockedGate.IsCompleted,"Launcher readiness check timed out.");
            Check(!blockedGate.GetAwaiter().GetResult(),"Missing launcher payload allowed component preparation.");
            var offerReady = (Task)Call("OfferLauncherUpdate",new LauncherUpdatePlan(InjectorUpdateKind.Upgrade,updatePayload,"Launcher update 0.1.8 to 0.1.9 is ready."))!;
            Dispatcher.UIThread.RunJobs();
            var updateDialog = window.OwnedWindows.Single(x => x.Name == "LauncherUpdateDialog");
            Check(!offerReady.IsCompleted,"Verified launcher payload did not prompt for the update.");
            updateDialog.GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == "Not now").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs(); offerReady.GetAwaiter().GetResult();
            Check(!(bool)typeof(MainWindow).GetField("launcherUpdateApplied",flags)!.GetValue(window)!,"Declined launcher update closed the launcher.");
            // Accepting the update still runs the close guards before any payload
            // is staged or applied: an in-flight definition save postpones it.
            Set("savingDefinition",true);
            bool guarded = ((Task<bool>)Call("ConfirmLauncherUpdateCanClose")!).GetAwaiter().GetResult();
            Check(!guarded && !(bool)typeof(MainWindow).GetField("launcherUpdateApplied",flags)!.GetValue(window)!,"Close guard applied the launcher update while a definition save was in flight.");
            Set("savingDefinition",false);
            Check(((Task<bool>)Call("ConfirmLauncherUpdateCanClose")!).GetAwaiter().GetResult(),"Close guard blocked an otherwise idle launcher.");
            ((Task)Call("OfferLauncherUpdate",new LauncherUpdatePlan(InjectorUpdateKind.None,null,"Launcher 0.1.8 is current."))!).GetAwaiter().GetResult();
            Check(!window.OwnedWindows.Any(x => x.Name == "LauncherUpdateDialog"),"Current launcher prompted for an update.");
            const string reinstall = "Reinstall the launcher from the official WorldOverhaul distribution.";
            ((Task)Call("OfferLauncherUpdate",new LauncherUpdatePlan(InjectorUpdateKind.InstallerRequired,updatePayload,reinstall))!).GetAwaiter().GetResult();
            Dispatcher.UIThread.RunJobs();
            var status = (TextBlock)typeof(MainWindow).GetField("status",flags)!.GetValue(window)!;
            Check(status.Text == reinstall && window.OwnedWindows.Count == 0,"Reinstall guidance must be visible in the launcher.");
            Console.WriteLine("PASS: compact Settings, reset cancellation, removed Components, prepared launch reuse, normal exit restores Play and invalid readiness stays disabled. No Steam/game calls.");
        } finally { window.Close(); }
    }
}
