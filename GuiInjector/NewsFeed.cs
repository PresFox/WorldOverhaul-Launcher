using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed record NewsPost(string Id, string Title, DateTimeOffset PublishedAt, string Content);

internal static class NewsFeed
{
    internal static Task<IReadOnlyList<NewsPost>> Download(InjectorSettings settings,CancellationToken token,HttpClient? client = null) =>
        BackendFeed.Download(settings.NewsUrl,settings.BackupFeedUrl(settings.NewsUrl),Parse,token,client);

    internal static IReadOnlyList<NewsPost> Parse(byte[] bytes)
    {
        if (bytes.Length > BackendFeed.MaxBytes) throw new InvalidDataException("News feed exceeds 1 MiB.");
        using var document = JsonDocument.Parse(bytes,new JsonDocumentOptions { MaxDepth = 8 });
        var root = document.RootElement; ComponentManifest.Fields(root,"schemaVersion","items");
        if (root.GetProperty("schemaVersion").ValueKind != JsonValueKind.Number || !root.GetProperty("schemaVersion").TryGetInt32(out int schema) || schema != 1) throw new InvalidDataException("Unsupported news schema.");
        var items = root.GetProperty("items");
        if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() > 100) throw new InvalidDataException("Invalid news item list.");
        var posts = new List<NewsPost>(); var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items.EnumerateArray()) {
            var fields = new List<string> {"id","title","publishedAt","summary"};
            if (item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid news item.");
            foreach (string optional in new[] {"articleUrl","imageUrl"}) {
                if (!item.TryGetProperty(optional,out _)) continue;
                fields.Add(optional);
                if (InjectorConfiguration.ValidateHttpsUrl(ComponentManifest.Text(item,optional)).Length == 0) throw new InvalidDataException("Empty news URL.");
            }
            ComponentManifest.Fields(item,fields.ToArray());
            string Text(string name,int limit) {
                string text = ComponentManifest.Text(item,name);
                if (string.IsNullOrWhiteSpace(text) || text.Length > limit || text.Contains('\0')) throw new InvalidDataException("Invalid news " + name + ".");
                return text;
            }
            string id = Text("id",120), title = Text("title",200), body = Text("summary",20000), date = Text("publishedAt",64);
            if (!ids.Add(id)) throw new InvalidDataException("Duplicate news ID.");
            if (!Regex.IsMatch(date,@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|[+-][0-9]{2}:[0-9]{2})\z")
                || !DateTimeOffset.TryParse(date,CultureInfo.InvariantCulture,DateTimeStyles.None,out var published)) throw new InvalidDataException("News date must be an ISO timestamp with timezone.");
            posts.Add(new(id,title,published,body));
        }
        return posts.OrderByDescending(x => x.PublishedAt).ThenBy(x => x.Id,StringComparer.Ordinal).ToArray();
    }
}
