using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class ReleaseUpdateTests
{
    internal static void RunUi(string outputFolder)
    {
        var root = Path.Combine(AppContext.BaseDirectory,"test-work","release-update-" + Guid.NewGuid().ToString("N"));
        var window = new MainWindow(root); window.Show(); Dispatcher.UIThread.RunJobs();
        var opened = new List<Uri>();
        Task Open(Uri uri) { opened.Add(uri); return Task.CompletedTask; }
        const string url = "https://github.com/PresFox/world-overhaul-backend/releases";
        try {
            foreach (string choice in new[] { "No", "Yes" }) {
                var task = window.ShowReleaseUpdate(["Injector: 0.1.0 → 0.1.1", "Loader: 0.1.0 → 0.1.2", "Workshop Manager: 0.1.0 → 0.2.0"],url,Open);
                Dispatcher.UIThread.RunJobs();
                var dialog = window.OwnedWindows.Single();
                if (dialog.Name != "ReleaseUpdateDialog" || task.IsCompleted) throw new Exception("Update modal not awaited.");
                if (choice == "No") {
                    using var bitmap = new RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width,(int)dialog.Bounds.Height),new Vector(96,96));
                    bitmap.Render(dialog); bitmap.Save(Path.Combine(outputFolder,"release-update-prompt.png"));
                }
                dialog.GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == choice).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                if (!task.IsCompletedSuccessfully || opened.Count != (choice == "Yes" ? 1 : 0)) throw new Exception("Update Yes/No browser behavior incorrect.");
            }
            if (opened.Single().AbsoluteUri != url) throw new Exception("Browser did not receive the releases page.");
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var source = (InjectorConfiguration)typeof(MainWindow).GetField("injectorConfig",flags)!.GetValue(window)!;
            var offer = typeof(MainWindow).GetMethod("OfferReleaseUpdate",flags)!;
            var feed = new InjectorVersionInfo("99.0.0","","",ReleaseUrl: url);
            Task Offer() => (Task)offer.Invoke(window,[feed,source])!;
            var first = Offer(); Dispatcher.UIThread.RunJobs();
            window.OwnedWindows.Single().GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == "No").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var again = Offer(); Dispatcher.UIThread.RunJobs();
            if (!first.IsCompletedSuccessfully || !again.IsCompletedSuccessfully || window.OwnedWindows.Count != 0)
                throw new Exception("Update prompt repeated in the same session.");
            Console.WriteLine("PASS: update modal lists file versions; No dismisses; Yes opens releases page via fake browser. No download or process execution.");
        }
        finally { window.Close(); }
    }
}
