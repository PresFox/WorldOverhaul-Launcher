using System.Net.Http;
using System.Text.Json;

namespace WorldOverhaul.Injector;

// Separate from version-v4.json so old launchers can always read their update
// metadata. Call only after the normal launcher update gate has succeeded.
internal static class ExperimentalFeed
{
    internal static string Url(string versionUrl)
    {
        if (InjectorConfiguration.ValidateHttpsUrl(versionUrl).Length == 0)
            throw new InvalidDataException("A version feed URL is required for Experimental.");
        return new Uri(new Uri(versionUrl), "experimental.json").AbsoluteUri;
    }

    internal static Task<Dictionary<string,BranchComponent>> Download(InjectorSettings settings,CancellationToken token,HttpClient? client = null)
    {
        if (settings.ReleaseBranch != "experimental")
            throw new InvalidOperationException("The experimental feed is only read for the Experimental branch.");
        string url = Url(settings.VersionUrl);
        // Same endpoint on the configured backup is allowed; another branch is not.
        return BackendFeed.Download(url,settings.BackupFeedUrl(url),Parse,token,client);
    }

    internal static Dictionary<string,BranchComponent> Parse(byte[] json)
    {
        if (json.Length > BackendFeed.MaxBytes) throw new InvalidDataException("Experimental feed exceeds 1 MiB.");
        using var document = JsonDocument.Parse(json,new JsonDocumentOptions { MaxDepth = 12 });
        var root = document.RootElement;
        ComponentManifest.Fields(root,"schemaVersion","components");
        if (root.GetProperty("schemaVersion").ValueKind != JsonValueKind.Number
            || !root.GetProperty("schemaVersion").TryGetInt32(out int schema) || schema != 1)
            throw new InvalidDataException("Unsupported experimental feed schema.");
        return BranchReleases.Components(root.GetProperty("components"),experimental:true);
    }

    internal static InjectorVersionInfo WithComponents(InjectorVersionInfo normalFeed,Dictionary<string,BranchComponent> components)
    {
        if (normalFeed.BranchInjectors?.GetValueOrDefault("stable") is { } launcher
            && components.Values.Any(c=>c.WorkshopId==launcher.WorkshopId))
            throw new InvalidDataException("The experimental component packages cannot include the stable launcher Workshop item.");
        var branches = normalFeed.Branches is null ? new Dictionary<string,Dictionary<string,BranchComponent>>()
            : new Dictionary<string,Dictionary<string,BranchComponent>>(normalFeed.Branches);
        branches.Add("experimental",components);
        return normalFeed with { Branches = branches };
    }
}
