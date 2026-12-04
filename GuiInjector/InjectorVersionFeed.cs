using System.Net.Http;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal sealed record InjectorBanner(bool Enabled, string Img, string Href, int Height);
internal sealed record FileRelease(string Version, string DownloadUrl);
internal sealed record InjectorVersionInfo(string Version, string DownloadUrl, string BackupBackendUrl, InjectorBanner? Banner = null, string Bughook = "",
    FileRelease? Loader = null, FileRelease? WorkshopManager = null, string ReleaseUrl = "", Dictionary<string,Dictionary<string,BranchComponent>>? Branches = null,
    int SchemaVersion = 3, Dictionary<string,BranchInjector?>? BranchInjectors = null);

internal static class InjectorVersionFeed
{
    // Schema 4 publishes the injector payload per branch beside the legacy
    // projection. Prefer it, but fall back only on HTTP 404: a v4 document that
    // exists and is invalid must fail instead of silently reverting to legacy
    // branch metadata that cannot describe the Workshop launcher payload.
    internal static async Task<InjectorVersionInfo> Download(InjectorSettings settings, CancellationToken token, HttpClient? client = null)
    {
        if (V4Url(settings.VersionUrl) is string v4)
        {
            var published = await BackendFeed.TryDownload(v4,settings.BackupFeedUrl(v4),token,client);
            if (published != null)
            {
                var info = Parse(published);
                if (info.SchemaVersion != 4) throw new InvalidDataException($"version-v4.json must publish schema 4; found schema {info.SchemaVersion}.");
                SessionLog.Current?.Write($"Launcher feed: schema 4 loaded from {v4}");
                return info;
            }
            SessionLog.Current?.Write($"Launcher feed: {v4} returned HTTP 404; using the legacy schema projection {settings.VersionUrl}");
        }
        return await BackendFeed.Download(settings.VersionUrl,settings.BackupFeedUrl(settings.VersionUrl),Parse,token,client);
    }

    // The v4 document is a sibling of the configured legacy projection. Custom
    // feed URLs keep their existing meaning and are never rewritten.
    internal static string? V4Url(string versionUrl) =>
        versionUrl.EndsWith("/version.json",StringComparison.OrdinalIgnoreCase)
            ? string.Concat(versionUrl.AsSpan(0,versionUrl.Length - "version.json".Length),"version-v4.json")
            : null;

    internal static void Validate(InjectorVersionInfo info)
    {
        WorkshopRulesFeed.ValidateVersion(info.Version);
        InjectorConfiguration.ValidateHttpsUrl(info.DownloadUrl);
        InjectorConfiguration.ValidateHttpsUrl(info.BackupBackendUrl,directory: true);
        InjectorConfiguration.ValidateHttpsUrl(info.Bughook);
        InjectorConfiguration.ValidateHttpsUrl(info.ReleaseUrl);
        foreach (var file in new[] { info.Loader, info.WorkshopManager })
            if (file is not null) {
                ReleaseVersions.Parse(file.Version);
                InjectorConfiguration.ValidateHttpsUrl(file.DownloadUrl);
            }
        if (info.Banner is { } banner)
        {
            if (banner.Height is < 0 or > 800) throw new InvalidDataException("Banner height must be between 0 and 800.");
            BannerUrl(banner.Img); BannerUrl(banner.Href);
            if (banner.Enabled && banner.Img.Length == 0) throw new InvalidDataException("An enabled banner requires an image.");
        }
        // Schema 4 carries one launcher payload per branch beside the component
        // packages; a missing or partial entry cannot describe a Workshop item.
        if (info.SchemaVersion >= 4)
        {
            if (info.Branches is null || info.BranchInjectors is null || !info.BranchInjectors.Keys.ToHashSet().SetEquals(new[] { "stable", "beta" })
                || !info.Branches.Keys.ToHashSet().SetEquals(new[] { "stable", "beta" }))
                throw new InvalidDataException("Schema 4 must publish both branches and their launcher payloads.");
            foreach (var (branch, injector) in info.BranchInjectors)
            {
                if (injector is not { } entry) continue;
                ReleaseVersions.Parse(entry.Version);
                BranchReleases.Id(entry.WorkshopId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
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
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected version JSON object.");
        var properties = root.EnumerateObject().Select(p => p.Name).ToArray();
        if (!root.TryGetProperty("schemaVersion",out var schemaValue) || schemaValue.ValueKind != JsonValueKind.Number || !schemaValue.TryGetInt32(out int schema) || schema is not (1 or 2 or 3 or 4))
            throw new InvalidDataException("Unsupported version feed schema.");
        var expected = schema == 1
            ? new HashSet<string> { "schemaVersion", "version", "downloadUrl", "backupBackendUrl" }
            : schema == 2 ? new HashSet<string> { "schemaVersion", "injector", "loader", "workshopManager", "releaseUrl", "backupBackendUrl" }
            : new HashSet<string> { "schemaVersion", "injector", "branches", "releaseUrl", "backupBackendUrl" };
        if (root.TryGetProperty("banner",out var banner)) expected.Add("banner");
        if (root.TryGetProperty("Bughook",out _)) expected.Add("Bughook");
        // Schema 4 carries component versions inside branches; tolerate the
        // schema 3 file-release fields when a publisher keeps them for legacy
        // clients, and read them as-is instead of ignoring published values.
        if (schema >= 4)
        {
            if (root.TryGetProperty("loader",out _)) expected.Add("loader");
            if (root.TryGetProperty("workshopManager",out _)) expected.Add("workshopManager");
        }
        if (properties.Length != expected.Count || !properties.ToHashSet().SetEquals(expected))
            throw new InvalidDataException("Version feed has missing, duplicate or unexpected fields.");
        string Text(string name) => root.GetProperty(name).ValueKind == JsonValueKind.String
            ? root.GetProperty(name).GetString()! : throw new InvalidDataException(name + " must be a string.");
        FileRelease File(string name) {
            var file = root.GetProperty(name);
            ComponentManifest.Fields(file,"version","downloadUrl");
            var release = new FileRelease(ComponentManifest.Text(file,"version"),ComponentManifest.Text(file,"downloadUrl"));
            ReleaseVersions.Parse(release.Version);
            InjectorConfiguration.ValidateHttpsUrl(release.DownloadUrl);
            return release;
        }
        var injector = schema >= 2 ? File("injector") : new FileRelease(Text("version"),Text("downloadUrl"));
        var info = new InjectorVersionInfo(injector.Version,injector.DownloadUrl,Text("backupBackendUrl"));
        if (schema == 2) {
            if (Text("releaseUrl").Length == 0) throw new InvalidDataException("A releases page is required.");
            info = info with { Loader = File("loader"), WorkshopManager = File("workshopManager"), ReleaseUrl = Text("releaseUrl") };
        }
        if (schema >= 3)
        {
            var (components,injectors) = BranchReleases.Parse(root.GetProperty("branches"),schema >= 4);
            info = info with { ReleaseUrl = Text("releaseUrl"), Branches = components, BranchInjectors = injectors };
        }
        if (schema >= 4 && (expected.Contains("loader") || expected.Contains("workshopManager")))
            info = info with {
                Loader = expected.Contains("loader") ? File("loader") : null,
                WorkshopManager = expected.Contains("workshopManager") ? File("workshopManager") : null };
        if (expected.Contains("Bughook")) info = info with { Bughook = Text("Bughook") };
        if (expected.Contains("banner"))
        {
            ComponentManifest.Fields(banner,"enabled","img","href","height");
            if (banner.GetProperty("enabled").ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                || banner.GetProperty("height").ValueKind != JsonValueKind.Number
                || !banner.GetProperty("height").TryGetInt32(out int height)) throw new InvalidDataException("Invalid banner enabled or height value.");
            info = info with { Banner = new(banner.GetProperty("enabled").GetBoolean(),
                ComponentManifest.Text(banner,"img"),ComponentManifest.Text(banner,"href"),height) };
        }
        Validate(info);
        return info with { SchemaVersion = schema, BackupBackendUrl = InjectorConfiguration.ValidateHttpsUrl(info.BackupBackendUrl,directory: true) };
    }
}
