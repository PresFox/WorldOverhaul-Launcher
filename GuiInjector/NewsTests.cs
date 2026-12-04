using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class NewsTests
{
    private static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }
    private static string Fixture => JsonSerializer.Serialize(new { schemaVersion = 1, items = new[] {
        new {id="older",title="Earlier development update",publishedAt="2026-09-10T12:00:00Z",summary="An earlier post appears below the latest news, separated by its own border and spacing."},
        new {id="pre-alpha",title="WorldOverhaul pre-alpha testing begins",publishedAt="2026-09-11T11:15:00Z",summary="Welcome to the WorldOverhaul pre-alpha test phase!\n\nThis is an unfinished development build. Many functions may not work properly yet, some features are incomplete, and you may encounter crashes, visual issues or unexpected behaviour. Please use a separate test installation and back up your saves.\n\nUse the Bug report page to tell us what happened and how to reproduce the issue. Screenshots and game logs help us investigate."}
    }});
    internal static async Task Run()
    {
        var posts = NewsFeed.Parse(Encoding.UTF8.GetBytes(Fixture));
        Check(posts.Count == 2 && posts[0].Id == "pre-alpha" && posts[0].Content.Contains("\n\n"),"News order or paragraphs changed.");
        foreach (string invalid in new[] {"{}", Fixture.Replace("schemaVersion\":1","schemaVersion\":2"),Fixture.Replace("2026-09-11T11:15:00Z","2026-09-11"),Fixture.Replace("2026-09-11T11:15:00Z","2026-02-30T11:15:00Z"),Fixture.Replace("\"older\"","\"pre-alpha\""),Fixture.Replace("\"summary\"","\"content\"")}) {
            try { NewsFeed.Parse(Encoding.UTF8.GetBytes(invalid)); throw new Exception("Malformed news accepted."); }
            catch (InvalidDataException) { } catch (JsonException) { }
        }
        var handler = new Handler(); using var client = new HttpClient(handler);
        var settings = new InjectorSettings { BackendUrl="https://primary.example/",NewsUrl="https://primary.example/news.json",BackupBackendUrl="https://backup.example/" };
        var downloaded = await NewsFeed.Download(settings,CancellationToken.None,client);
        Check(downloaded.Count == 2 && handler.Calls == 2,"News backup fallback failed.");
        handler.Empty = true;
        Check((await NewsFeed.Download(settings,CancellationToken.None,client)).Count == 0,"Valid empty news not accepted.");
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel(); int before = handler.Calls;
        try { await NewsFeed.Download(settings,cancelled.Token,client); throw new Exception("Cancelled news request accepted."); } catch (OperationCanceledException) { }
        Check(handler.Calls <= before + 1,"Cancellation retried backup.");
        Console.WriteLine("PASS: news parsing, newest-first order, paragraphs, invalid dates/schema/duplicate IDs, primary failure/backup, empty feed and cancellation. Fake HTTP only.");
    }
    private sealed class Handler : HttpMessageHandler
    {
        internal int Calls; internal bool Empty;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            Calls++; token.ThrowIfCancellationRequested();
            return Task.FromResult(request.RequestUri!.Host == "primary.example" ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) :
                new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Empty ? "{\"schemaVersion\":1,\"items\":[]}" : Fixture) });
        }
    }
    internal static void RunUi(string outputFolder)
    {
        var root = Path.Combine(AppContext.BaseDirectory,"test-work","news-ui-" + Guid.NewGuid().ToString("N"));
        var window = new MainWindow(root); window.Show();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        try {
            typeof(MainWindow).GetField("newsPosts",flags)!.SetValue(window,NewsFeed.Parse(Encoding.UTF8.GetBytes(Fixture)));
            typeof(MainWindow).GetField("installationReady",flags)!.SetValue(window,true);
            typeof(MainWindow).GetMethod("UpdatePlay",flags)!.Invoke(window,null);
            window.Navigate("home"); Dispatcher.UIThread.RunJobs();
            var cards = window.GetVisualDescendants().OfType<Border>().Where(x => x.Name == "NewsPost").ToArray();
            Check(cards.Length == 2,"News posts not rendered.");
            Check(cards[0].GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == "WorldOverhaul pre-alpha testing begins"),"Newest title missing.");
            Check(cards[1].Bounds.Top - cards[0].Bounds.Bottom >= 18,"News posts have no separation.");
            Check(cards[0].GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text?.Contains("\n\n") == true),"Body paragraph breaks missing.");
            Check(window.GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == "▶  PLAY").IsEnabled,"News rendering blocked Play.");
            using var bitmap = new RenderTargetBitmap(new PixelSize(1200,900),new Vector(96,96)); bitmap.Render(window); bitmap.Save(Path.Combine(outputFolder,"home-news.png"));
            Console.WriteLine("PASS: Home news cards, ordering, paragraph text and spacing; Play readiness retained. Fixture render only.");
        }
        finally { window.Close(); }
    }
}
