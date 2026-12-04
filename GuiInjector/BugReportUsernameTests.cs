using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Reflection;

namespace WorldOverhaul.Injector;

internal static class BugReportUsernameTests
{
    internal static int Run(string[] args)
    {
        try {
            string root = Path.Combine(Program.Argument(args,"--output") ?? Path.GetTempPath(),"bug-name-" + Guid.NewGuid().ToString("N"));
            SelfTests.SuppressSteamRefresh = true; SelfTests.SuppressRemoteFeeds = true;
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
            var window = new MainWindow(root); window.Show(); Dispatcher.UIThread.RunJobs();
            var method = typeof(MainWindow).GetMethod("PromptForBugReportUsernameAsync",BindingFlags.Instance | BindingFlags.NonPublic)!;
            Task Prompt() => (Task)method.Invoke(window,null)!;
            void Check(bool condition,string message) { if(!condition) throw new Exception(message); }
            var pending = Prompt(); Dispatcher.UIThread.RunJobs();
            var dialog = window.OwnedWindows.Single(x => x.Name == "BugReportUsernamePrompt");
            var input = dialog.GetVisualDescendants().OfType<TextBox>().Single(x => x.Name == "BugReportStartupUsername");
            var save = dialog.GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == "Save name");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Check(dialog.IsVisible,"Empty username dismissed the prompt.");
            input.Text = "reporter.test";
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Check(!dialog.IsVisible,"Valid username did not dismiss prompt.");
            Check(InjectorConfiguration.LoadOrCreate(Path.Combine(root,"WorldOverhaul")).Settings.DiscordUsername == "reporter.test","Username not persisted.");
            var skipped = Prompt(); Check(skipped.IsCompletedSuccessfully,"Saved username prompted again.");
            window.Close(); Dispatcher.UIThread.RunJobs();
            Console.WriteLine("PASS: startup username prompt, empty-name rejection, persisted name, existing-name skip. No network or game.");
            return 0;
        } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
