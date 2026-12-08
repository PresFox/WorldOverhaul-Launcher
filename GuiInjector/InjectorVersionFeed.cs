using System.Net.Http;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal sealed record InjectorBanner(bool Enabled, string Img, string Href, int Height);
internal sealed record InjectorVersionInfo(string Version, string DownloadUrl, string BackupBackendUrl, InjectorBanner? Banner = null,
    string Bughook = "", string ReleaseUrl = "", Dictionary<string,Dictionary<string,BranchComponent>>? Branches = null,
    BranchInjector? LauncherPackage = null);

internal static class InjectorVersionFeed
{
    internal static Task<InjectorVersionInfo> Download(InjectorSettings settings, CancellationToken token, HttpClient? client = null) =>
        BackendFeed.Download(settings.VersionUrl,settings.BackupFeedUrl(settings.VersionUrl),Parse,token,client);

    internal static void Validate(InjectorVersionInfo info)
    {
        if (info.Version.Length > 0) ReleaseVersions.ValidateInjectorVersion(info.Version);
        else if (info.DownloadUrl.Length != 0) throw new InvalidDataException("A launcher download requires an installer version.");
        InjectorConfiguration.ValidateHttpsUrl(info.DownloadUrl);
        InjectorConfiguration.ValidateHttpsUrl(info.BackupBackendUrl,directory:true);
        InjectorConfiguration.ValidateHttpsUrl(info.Bughook);
        InjectorConfiguration.ValidateHttpsUrl(info.ReleaseUrl);
        if (info.Banner is { } banner)
        {
            if (banner.Height is < 0 or > 800) throw new InvalidDataException("Banner height must be between 0 and 800.");
            BannerUrl(banner.Img);
            BannerUrl(banner.Href);
            if (banner.Enabled && banner.Img.Length == 0) throw new InvalidDataException("An enabled banner requires an image.");
        }
    }

    private static void BannerUrl(string value)
    {
        if (value.Length == 0) return;
        if (Uri.TryCreate(value,UriKind.Absolute,out _)) { InjectorConfiguration.ValidateHttpsUrl(value); return; }
        string decoded = Uri.UnescapeDataString(value);
        if (value.Length > 2048 || decoded.StartsWith('/') || decoded.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '\\' or '"' or ':' or '#')
            || decoded.Split('?',2)[0].Split('/').Any(p => p is "." or ".."))
            throw new InvalidDataException("Banner URLs must be HTTPS or relative backend paths.");
    }

    internal static InjectorVersionInfo Parse(byte[] json)
    {
        if (json.Length > BackendFeed.MaxBytes) throw new InvalidDataException("Version feed exceeds 1 MiB.");
        using var doc = JsonDocument.Parse(json,new JsonDocumentOptions { MaxDepth = 12 });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion",out var schema)
            || schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out int version) || version != 5)
            throw new InvalidDataException("The version feed must use schema 5.");

        var fields = new List<string> { "schemaVersion","injector","launcherPackage","branches","releaseUrl","backupBackendUrl" };
        bool hasBanner = root.TryGetProperty("banner",out var banner);
        bool hasHook = root.TryGetProperty("Bughook",out _);
        if (hasBanner) fields.Add("banner");
        if (hasHook) fields.Add("Bughook");
        ComponentManifest.Fields(root,fields.ToArray());

        var injector = root.GetProperty("injector");
        ComponentManifest.Fields(injector,"version","downloadUrl");
        var launcher = BranchReleases.Injector(root.GetProperty("launcherPackage"));
        var components = BranchReleases.Parse(root.GetProperty("branches"),launcher);
        InjectorBanner? parsedBanner = null;
        if (hasBanner)
        {
            ComponentManifest.Fields(banner,"enabled","img","href","height");
            if (banner.GetProperty("enabled").ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                || banner.GetProperty("height").ValueKind != JsonValueKind.Number
                || !banner.GetProperty("height").TryGetInt32(out int height))
                throw new InvalidDataException("Invalid banner enabled or height value.");
            parsedBanner = new(banner.GetProperty("enabled").GetBoolean(),ComponentManifest.Text(banner,"img"),ComponentManifest.Text(banner,"href"),height);
        }
        var info = new InjectorVersionInfo(ComponentManifest.Text(injector,"version"),ComponentManifest.Text(injector,"downloadUrl"),
            InjectorConfiguration.ValidateHttpsUrl(ComponentManifest.Text(root,"backupBackendUrl"),directory:true),parsedBanner,
            hasHook ? ComponentManifest.Text(root,"Bughook") : "", ComponentManifest.Text(root,"releaseUrl"),components,launcher);
        Validate(info);
        return info;
    }
}
