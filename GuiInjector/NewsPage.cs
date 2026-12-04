using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private IReadOnlyList<NewsPost> newsPosts = Array.Empty<NewsPost>();
    private string newsSource = "", newsStatus = "";
    private bool newsLoading, newsStarted;
    private CancellationTokenSource? newsCancellation;
    private StackPanel? newsPanel;
    private string NewsSource => RuntimeRoot + "|" + injectorConfig.Settings.NewsUrl;

    private void HomeNews()
    {
        if (newsSource != NewsSource) {
            newsCancellation?.Cancel();
            newsSource = NewsSource; newsPosts = Array.Empty<NewsPost>();
            newsStarted = false; newsLoading = false; newsStatus = "";
        }
        newsPanel = new StackPanel { Name = "HomeNews", Spacing = 18, Margin = new Thickness(0,12,0,0) };
        page.Children.Add(newsPanel); RenderNews();
        if (!newsStarted && !SelfTests.SuppressRemoteFeeds) _ = RefreshNews();
    }

    private void RenderNews()
    {
        if (currentPage != "home" || newsPanel == null) return;
        newsPanel.Children.Clear();
        if (injectorConfig.Settings.NewsUrl.Length == 0) return;
        var header = new Grid { ColumnDefinitions = new("*,Auto") };
        header.Children.Add(new TextBlock { Text = "Latest news", FontSize = 23, VerticalAlignment = VerticalAlignment.Center });
        var refresh = StyleLauncherAction(AsyncButton("Refresh news",RefreshNews), "launcherOperation"); refresh.IsEnabled = !newsLoading;
        UiAudience.SetMinimumMode(refresh, LauncherMode.Player);
        Grid.SetColumn(refresh,1); header.Children.Add(refresh); newsPanel.Children.Add(header);
        if (newsStatus.Length > 0) newsPanel.Children.Add(Text(newsStatus,true));
        foreach (var post in newsPosts) {
            var body = new StackPanel { Spacing = 12 };
            body.Children.Add(new TextBlock { Text = post.Title, FontSize = 22, TextWrapping = TextWrapping.Wrap });
            body.Children.Add(Text(post.PublishedAt.ToLocalTime().ToString("d MMMM yyyy"),true));
            body.Children.Add(Text(post.Content));
            var card = Panel(body); card.Name = "NewsPost"; newsPanel.Children.Add(card);
        }
        if (!newsLoading && newsPosts.Count == 0 && newsStatus.Length == 0) newsPanel.Children.Add(Text("No news posts yet.",true));
    }

    private async Task RefreshNews()
    {
        if (SelfTests.SuppressRemoteFeeds || injectorConfig.Settings.NewsUrl.Length == 0) return;
        newsCancellation?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        newsCancellation = request;
        string source = NewsSource; var settings = injectorConfig.Settings;
        newsStarted = true; newsLoading = true; newsStatus = "Loading news…"; RenderNews();
        try {
            var posts = await NewsFeed.Download(settings,request.Token);
            if (request.IsCancellationRequested || source != NewsSource) return;
            newsPosts = posts; newsStatus = "";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) {
            if (source != NewsSource || request.IsCancellationRequested) return;
            newsStatus = newsPosts.Count == 0 ? "News could not be loaded. Please try again later." : "News could not be refreshed. Showing the previously loaded posts.";
            log.WriteException("News refresh failed",ex);
        }
        finally {
            if (ReferenceEquals(newsCancellation,request)) {
                newsCancellation = null; newsLoading = false;
                if (!lifetime.IsCancellationRequested) RenderNews();
            }
        }
    }
}
