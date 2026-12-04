using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class BackendFeed
{
    internal const int MaxBytes = 1024 * 1024;
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = Timeout.InfiniteTimeSpan };

    // A missing optional feed is not a broken feed: callers that probe a newer
    // schema need to distinguish "not published yet" from "published and wrong".
    internal sealed class NotFound(string address) : HttpRequestException($"Feed not found: {address}",null,HttpStatusCode.NotFound);

    internal static async Task<T> Download<T>(string url, string? backupUrl, Func<byte[],T> parse, CancellationToken token, HttpClient? client = null)
    {
        try { return parse(await Read(url,token,client)); }
        catch (Exception ex) when (!token.IsCancellationRequested && !string.IsNullOrEmpty(backupUrl) && backupUrl != url &&
                                   ex is HttpRequestException or IOException or InvalidDataException or JsonException or OperationCanceledException)
        {
            SessionLog.Current?.Write("Primary backend feed unavailable or invalid; trying configured backup: " + backupUrl);
            return parse(await Read(backupUrl,token,client));
        }
    }

    // Returns null only when the primary and its backup both answer HTTP 404.
    // Any other failure, and any published-but-invalid document, is reported to
    // the caller so a newer feed schema cannot silently degrade to an older one.
    internal static async Task<byte[]?> TryDownload(string url,string? backupUrl,CancellationToken token,HttpClient? client = null)
    {
        try { return await Read(url,token,client); }
        catch (NotFound) { }
        if (string.IsNullOrEmpty(backupUrl) || backupUrl == url) return null;
        try { return await Read(backupUrl,token,client); }
        catch (NotFound) { return null; }
    }

    internal static Task<byte[]> DownloadImage(string address,CancellationToken token) =>
        Read(address,token,null,"image/jpeg,image/png");

    private static async Task<byte[]> Read(string address,CancellationToken token,HttpClient? client,string accept = "application/json")
    {
        string validated = InjectorConfiguration.ValidateHttpsUrl(address);
        if (validated.Length == 0) throw new InvalidDataException("No backend feed URL configured.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get,validated);
        request.Headers.Accept.ParseAdd(accept);
        request.Headers.UserAgent.ParseAdd("WorldOverhaul-Injector/" + InjectorBuild.Display);
        using var response = await (client ?? Client).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound) throw new NotFound(validated);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException("Backend feeds require a complete HTTP 200 response.");
        if (response.Content.Headers.ContentLength > MaxBytes) throw new InvalidDataException("Backend feed exceeds 1 MiB.");
        await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var bytes = new MemoryStream(); var buffer = new byte[8192];
        int read;
        while ((read = await source.ReadAsync(buffer,timeout.Token)) != 0)
        {
            if (bytes.Length + read > MaxBytes) throw new InvalidDataException("Backend feed exceeds 1 MiB.");
            bytes.Write(buffer,0,read);
        }
        token.ThrowIfCancellationRequested();
        return bytes.ToArray();
    }
}
