using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Diagnostics;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private bool updatePromptShown;

    private async Task OfferReleaseUpdate(InjectorVersionInfo feed, InjectorConfiguration source)
    {
        var token = lifetime.Token;
        try {
            // Do not stack this dialog over preparation or a Steam connection error.
            while (busy) await Task.Delay(50,token);
            token.ThrowIfCancellationRequested();
            if (source.Settings.IsDev || updatePromptShown || !ReferenceEquals(source,injectorConfig) || feed.ReleaseUrl.Length == 0) return;
            var updates = ReleaseVersions.Newer(feed,
                typeof(MainWindow).Assembly.GetName().Version?.ToString(),
                ReleaseVersions.ReadFile(Path.Combine(RuntimeRoot,"WorldOverhaulLoader.dll")));
            if (updates.Count == 0) return;
            updatePromptShown = true;
            await ShowReleaseUpdate(updates,feed.ReleaseUrl);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (!token.IsCancellationRequested) log.WriteException("Update notification failed",ex); }
    }

    internal async Task ShowReleaseUpdate(IReadOnlyList<string> updates,string releaseUrl,Func<Uri,Task>? openBrowser = null)
    {
        InjectorConfiguration.ValidateHttpsUrl(releaseUrl);
        var dialog = new Window { Name = "ReleaseUpdateDialog", Title = "WorldOverhaul — Update available",
            Width = 520, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var content = new StackPanel { Margin = new(24), Spacing = 18 };
        content.Children.Add(new TextBlock { Text = "A new WorldOverhaul update is available.", TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = string.Join("\n",updates), TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = "Would you like to open the releases page?", TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 12 };
        bool accepted = false;
        buttons.Children.Add(StyleLauncherAction(ActionButton("Yes",() => { accepted = true; dialog.Close(); }), "launcherOperation"));
        buttons.Children.Add(StyleLauncherAction(ActionButton("No",dialog.Close)));
        content.Children.Add(buttons); dialog.Content = content;
        await dialog.ShowDialog(this);
        if (accepted && !lifetime.IsCancellationRequested) {
            var uri = new Uri(releaseUrl);
            if (openBrowser is not null) await openBrowser(uri);
            else {
                try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
                catch (Exception ex) { log.WriteException("Could not open releases page",ex); SetStatus("Could not open your browser. Releases: " + uri.AbsoluteUri); }
            }
        }
    }
}
