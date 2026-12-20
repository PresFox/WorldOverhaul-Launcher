namespace WorldOverhaul.Injector;

// Only the standalone updater reads launcher manifests. Carry the identity
// published in version.json unchanged, even if Steam has a stale download.
internal sealed record InjectorRequirement(ulong WorkshopId,string Branch,string Version,string ManifestSha256);
internal sealed record InjectorPayload(InjectorRequirement Requirement,string Folder);

internal enum InjectorUpdateKind { None, Upgrade, Downgrade, InstallerRequired, Unavailable }

internal static class InjectorUpdate
{
    internal static InjectorRequirement? Requirement(InjectorVersionInfo? feed)
    {
        var injector = feed?.LauncherPackage;
        return injector is null ? null : new(injector.WorkshopId,"stable",injector.Version,injector.ManifestSha256);
    }

    // Only the updater's successful receipt can confirm a republished build.
    internal static InjectorUpdateKind Decide(string installedBranch,string installedVersion,string? installedManifestSha256,InjectorRequirement published)
    {
        var current = ReleaseVersions.ParseInjector(installedVersion);
        var target = ReleaseVersions.ParseInjector(published.Version);
        if(target != current) return target > current ? InjectorUpdateKind.Upgrade : InjectorUpdateKind.Downgrade;
        if(installedBranch != published.Branch) return InjectorUpdateKind.Upgrade;
        if(installedManifestSha256 is null) return InjectorUpdateKind.None;
        return string.Equals(installedManifestSha256,published.ManifestSha256,StringComparison.OrdinalIgnoreCase) ? InjectorUpdateKind.None : InjectorUpdateKind.Upgrade;
    }
}
