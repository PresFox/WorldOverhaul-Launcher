using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WorldOverhaul.Injector;

// Only component identifiers and Workshop numbers are cached. Preparation still requires a freshly
// validated feed, and the cache never contains the catalogue's report hook.
internal sealed record SidebarCatalogue(string[] Stable, string[] Beta)
{
    // Older caches have names only. Their cards work without Workshop links
    // until the next successful feed refresh.
    public Dictionary<string, ulong>? WorkshopIds { get; init; }

    internal ulong WorkshopId(string branch, string id) =>
        WorkshopIds?.GetValueOrDefault(branch + "/" + id.ToLowerInvariant()) ?? 0;

    internal static SidebarCatalogue FromFeed(InjectorVersionInfo feed)
    {
        var branches = feed.Branches ?? throw new InvalidDataException("Release catalogue has no branches.");
        var ids = new Dictionary<string, ulong>();
        foreach (var (branch, components) in branches)
            foreach (var (id, component) in components)
                if (component.Published && component.WorkshopId != 0)
                    ids.Add(branch + "/" + id.ToLowerInvariant(), component.WorkshopId);
        return new(branches["stable"].Keys.ToArray(), branches["beta"].Keys.ToArray()) { WorkshopIds = ids };
    }

    internal IReadOnlyCollection<string> ForBranch(string branch) => branch switch
    {
        "stable" => Stable,
        "beta" => Beta,
        _ => Array.Empty<string>()
    };

    private static string CachePath(string runtimeRoot, string versionUrl)
    {
        // The configured URL is the catalogue identity even when its backup serves the request.
        string source = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(versionUrl)));
        return Configuration.Within(runtimeRoot, $"cache/gui_injector/sidebar-catalogue-v1-{source}.json");
    }

    internal void Save(string runtimeRoot, string versionUrl) =>
        Configuration.SaveAtomicBytes(CachePath(runtimeRoot, versionUrl), JsonSerializer.SerializeToUtf8Bytes(this));

    internal static SidebarCatalogue? Read(string runtimeRoot, string versionUrl)
    {
        if (versionUrl.Length == 0) return null;
        string path = CachePath(runtimeRoot, versionUrl);
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        if (stream.Length > BackendFeed.MaxBytes) throw new InvalidDataException("Sidebar catalogue cache exceeds 1 MiB.");
        var result = JsonSerializer.Deserialize<SidebarCatalogue>(stream);
        static bool ValidIds(string[]? ids) => ids != null && ids.Contains("core", StringComparer.OrdinalIgnoreCase) &&
            ids.All(id => id != null && ComponentSwitches.ValidId(id)) &&
            ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() == ids.Length;
        if (result == null || !ValidIds(result.Stable) || !ValidIds(result.Beta))
            throw new InvalidDataException("Invalid component IDs in sidebar catalogue cache.");
        return result;
    }
}

public sealed partial class MainWindow
{
    private (string Root, string Url)? sidebarCatalogueSource;
    private SidebarCatalogue? sidebarCatalogue;

    internal IReadOnlyCollection<string> SidebarComponentIds
    {
        get
        {
            var source = (Root: RuntimeRoot, Url: injectorConfig.Settings.VersionUrl);
            if (source != sidebarCatalogueSource)
            {
                sidebarCatalogueSource = source;
                sidebarCatalogue = null;
                try { sidebarCatalogue = SidebarCatalogue.Read(source.Root, source.Url); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
                {
                    log.WriteException("Sidebar catalogue cache could not be read", ex);
                }
            }
            return sidebarCatalogue?.ForBranch(injectorConfig.Settings.ReleaseBranch) ?? Array.Empty<string>();
        }
    }

    private void UpdateSidebarCatalogue(InjectorVersionInfo feed)
    {
        var previousIds = SidebarComponentIds;
        var previous = sidebarCatalogue;
        string branch = injectorConfig.Settings.ReleaseBranch;
        var next = SidebarCatalogue.FromFeed(feed);
        sidebarCatalogue = next;
        try { next.Save(RuntimeRoot, injectorConfig.Settings.VersionUrl); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            log.WriteException("Sidebar catalogue is available for this session but could not be cached", ex);
        }
        if (!previousIds.SequenceEqual(next.ForBranch(branch), StringComparer.Ordinal) ||
            previousIds.Any(id => previous?.WorkshopId(branch, id) != next.WorkshopId(branch, id)))
            BuildNavigation();
    }
}
