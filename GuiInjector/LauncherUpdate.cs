namespace WorldOverhaul.Injector;

internal sealed record LauncherUpdatePlan(InjectorUpdateKind Kind, InjectorPayload? Payload, string Detail);

internal static class LauncherUpdate
{
    // Do not open the Workshop manifest here. The updater can implement a new
    // operation or schema without first shipping a launcher that understands it.
    internal static LauncherUpdatePlan Plan(InjectorSettings settings, InjectorVersionInfo? feed, string? payloadFolder, string installRoot)
    {
        if (settings.IsDev) return new(InjectorUpdateKind.None, null, "Development mode preserves the locally built launcher.");
        var requirement = InjectorUpdate.Requirement(feed);
        if (requirement is null) return new(InjectorUpdateKind.None, null, "No launcher payload is published.");
        if (string.IsNullOrEmpty(payloadFolder) || !Directory.Exists(payloadFolder))
            return new(InjectorUpdateKind.Unavailable, null, $"Launcher payload {requirement.WorkshopId} is not downloaded yet.");

        // The native updater checks the minimum installer version during preflight.
        var baseline = InjectorState.ReadBaseline(installRoot);
        if (baseline is null || !InjectorHandoff.UpdaterPresent(installRoot))
            return new(InjectorUpdateKind.InstallerRequired,null,
                "The installer record or updater is missing or invalid. Reinstall the launcher from the official WorldOverhaul distribution.");

        var (branch, version, manifestSha256) = InjectorState.Installed(installRoot, InjectorBuild.Display);
        var kind = InjectorUpdate.Decide(branch, version, manifestSha256, requirement);
        // A fresh installer has no receipt. Outside that baseline a partial
        // update may have replaced the running DLL before committing its receipt.
        bool interrupted = kind == InjectorUpdateKind.None && manifestSha256 is null &&
            ReleaseVersions.ParseInjector(baseline.Value.Version) != ReleaseVersions.ParseInjector(version);
        if (interrupted) kind = InjectorUpdateKind.Upgrade;
        if (kind == InjectorUpdateKind.None) return new(kind, null, $"Launcher {version} is current.");

        string targetVersion = requirement.Version;
        string detail = kind switch
        {
            _ when interrupted => "A previous launcher update has no completion record. Reapply the update to finish installation.",
            _ when branch != requirement.Branch =>
                $"Move this installation to the common launcher update channel.\n\nInstalled version: {version}\nPublished version: {targetVersion}\n\nYour selected mod branch stays unchanged.",
            InjectorUpdateKind.Downgrade =>
                $"An older launcher is ready to install.\n\nInstalled version: {version}\nPublished version: {targetVersion}\n\nApplying this change will roll back the launcher to the published version.",
            _ when ReleaseVersions.ParseInjector(version) == ReleaseVersions.ParseInjector(targetVersion) =>
                $"A revised launcher package is available.\n\nVersion: {version} (unchanged)\n\nThe published package has changed since the installed package was recorded.",
            _ => $"A newer launcher is available.\n\nInstalled version: {version}\nNew version: {targetVersion}"
        };
        return new(kind, new InjectorPayload(requirement,Path.GetFullPath(payloadFolder)), detail);
    }
}
