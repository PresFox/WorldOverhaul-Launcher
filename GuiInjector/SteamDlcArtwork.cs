using Avalonia.Media.Imaging;
using System.Globalization;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class SteamDlcArtwork
{
    internal static async Task<Bitmap?> Load(string gameRoot,uint appId,CancellationToken token)
    {
        string id = appId.ToString(CultureInfo.InvariantCulture);
        string cache = Configuration.Within(gameRoot,$"WorldOverhaul/cache/gui_injector/dlc/{id}.jpg");
        try
        {
            if (File.Exists(cache))
            {
                using var stream = File.OpenRead(cache);
                if (stream.Length <= BackendFeed.MaxBytes) return Bitmap.DecodeToWidth(stream,400);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        { SessionLog.Current?.Write($"DLC {id} cached artwork unavailable: {ex.Message}"); }

        try
        {
            string address = await BackendFeed.Download(
                $"https://store.steampowered.com/api/appdetails?appids={id}&l=english&filters=basic",null,
                bytes => ArtworkAddress(bytes,id),token);
            byte[] image = await BackendFeed.DownloadImage(address,token);
            token.ThrowIfCancellationRequested();
            using var stream = new MemoryStream(image,false);
            var bitmap = Bitmap.DecodeToWidth(stream,400);
            // Only cache successfully decoded artwork. This cache is disposable;
            // it never stores installation state or the player's hide choices.
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                File.WriteAllBytes(cache,image);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { SessionLog.Current?.Write($"DLC {id} artwork cache could not be saved: {ex.Message}"); }
            return bitmap;
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is IOException or System.Net.Http.HttpRequestException
            or JsonException or ArgumentException or InvalidOperationException or OperationCanceledException or KeyNotFoundException or NotSupportedException)
        {
            SessionLog.Current?.Write($"DLC {id} Steam artwork unavailable: {ex.Message}");
            return null;
        }
    }

    private static string ArtworkAddress(byte[] bytes,string id)
    {
        using var json = JsonDocument.Parse(bytes);
        var result = json.RootElement.GetProperty(id);
        if (!result.GetProperty("success").GetBoolean()) throw new InvalidDataException("Steam Store has no DLC artwork.");
        var data = result.GetProperty("data");
        if (data.GetProperty("steam_appid").GetUInt32().ToString(CultureInfo.InvariantCulture) != id ||
            data.GetProperty("type").GetString() != "dlc" ||
            data.GetProperty("fullgame").GetProperty("appid").GetString() != SteamInventory.AppId.ToString(CultureInfo.InvariantCulture))
            throw new InvalidDataException("Steam Store returned a different product.");
        string address = data.GetProperty("header_image").GetString() ?? "";
        if (!Uri.TryCreate(address,UriKind.Absolute,out var uri) || uri.Scheme != "https" ||
            !(uri.Host.EndsWith(".steamstatic.com",StringComparison.OrdinalIgnoreCase) ||
              uri.Host.EndsWith(".steamcdn-a.akamaihd.net",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("DLC artwork is not hosted on Steam's image service.");
        return address;
    }
}
