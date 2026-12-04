namespace WorldOverhaul.Injector;

// The launcher payload is published through one common Workshop update channel. The launcher
// only ever prompts once that item is downloaded and its identity matches the
// feed's HTTPS digest, so this type resolves the requirement, verifies the local
// payload and classifies the change against durable state: the installer's
// immutable baseline marker and the updater-owned installed-payload receipt.
// Applying the payload stays the updater's job.
internal sealed record LauncherUpdatePlan(InjectorUpdateKind Kind, InjectorPayload? Payload, string Detail);

internal static class LauncherUpdate
{
    internal static LauncherUpdatePlan Plan(InjectorSettings settings, InjectorVersionInfo? feed, string? payloadFolder, string installRoot, Action<string>? report = null)
    {
        if (settings.IsDev) return new(InjectorUpdateKind.None, null, "Development mode preserves the locally built launcher.");
        var requirement = InjectorUpdate.Requirement(settings, feed);
        if (requirement is null) return new(InjectorUpdateKind.None, null, "No launcher payload is published.");
        if (string.IsNullOrEmpty(payloadFolder) || !Directory.Exists(payloadFolder))
            return new(InjectorUpdateKind.Unavailable, null, $"Launcher payload {requirement.WorkshopId} is not downloaded yet.");
        InjectorPayload payload;
        try
        {
            payload = InjectorPackage.Read(payloadFolder, requirement);
            InjectorPackage.Verify(payload, report);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            // A partially downloaded or unverified item is not ready; never prompt.
            SessionLog.Current?.WriteException($"HANDLED Launcher payload {requirement.WorkshopId} is not verified yet", ex);
            return new(InjectorUpdateKind.Unavailable, null, $"Launcher payload {requirement.WorkshopId} failed verification: {ex.Message}");
        }
        // The installer baseline marker is only the dependency floor: it records
        // which installer shipped this installation and gates the payload's
        // minimumInstallerVersion. It is not the installed launcher version. A
        // missing baseline marker or updater means this installation cannot update
        // itself through the Workshop yet and needs the installer once.
        var baseline = InjectorState.ReadBaseline(installRoot);
        if (baseline is null || !InjectorHandoff.UpdaterPresent(installRoot))
            return new(InjectorUpdateKind.InstallerRequired, payload, "Launcher " + payload.Manifest.Version + " needs the WorldOverhaul installer " + payload.Manifest.MinimumInstallerVersion + " once.");
        var installer = baseline.Value;
        if (ReleaseVersions.ParseInjector(payload.Manifest.MinimumInstallerVersion) > ReleaseVersions.ParseInjector(installer.Version))
            return new(InjectorUpdateKind.InstallerRequired, payload, "Launcher " + payload.Manifest.Version + " needs the WorldOverhaul installer " + payload.Manifest.MinimumInstallerVersion + " once.");
        // What the payload is compared against: the running launcher version is
        // authority (an MSI upgrade or reinstall replaces worldOverhaul.exe outside
        // the updater transaction), and the receipt supplies the installed branch
        // and applied digest only while it names that same version.
        var (branch, version, manifestSha256) = InjectorState.Installed(installRoot, InjectorBuild.Display);
        var kind = InjectorUpdate.Decide(branch, version, manifestSha256, payload);
        bool repair = kind == InjectorUpdateKind.None && !InstalledFilesMatch(payload,installRoot);
        if(repair) kind = InjectorUpdateKind.Upgrade;
        string targetVersion = payload.Manifest.Version;
        bool sameVersion = ReleaseVersions.ParseInjector(version) == ReleaseVersions.ParseInjector(targetVersion);
        string detail = kind switch
        {
            InjectorUpdateKind.Upgrade or InjectorUpdateKind.Downgrade when branch != payload.Requirement.Branch =>
                $"Move this installation to the common launcher update channel.\n\nInstalled version: {version}\nPublished version: {targetVersion}\n\nYour selected mod branch stays unchanged.",
            InjectorUpdateKind.Upgrade when sameVersion =>
                $"A revised launcher package is ready.\n\nVersion: {version} (unchanged)\n\nThe published package has changed since the installed package was recorded.",
            InjectorUpdateKind.Upgrade => $"A newer launcher is ready.\n\nInstalled version: {version}\nNew version: {targetVersion}",
            InjectorUpdateKind.Downgrade => $"An older launcher is ready to install.\n\nInstalled version: {version}\nPublished version: {targetVersion}\n\nApplying this change will roll back the launcher to the published version.",
            _ => $"Launcher {version} is current."
        };
        if(repair) detail = "The launcher update is incomplete or its files differ. Reapply the verified package to finish updating.";
        return new(kind, kind == InjectorUpdateKind.None ? null : payload, detail);
    }
    // An interrupted direct copy may already have replaced the version-bearing DLL.
    // Check files before treating that version as a completed update; no journal needed.
    private static bool InstalledFilesMatch(InjectorPayload payload,string installRoot)
    {
        try
        {
            foreach(var op in payload.Manifest.Operations)
            {
                if(op.Operation == "appendSetting") continue;
                string path = PackagePaths.Resolve(installRoot,op.Destination);
                if(op.Operation == "remove") { if(File.Exists(path) || Directory.Exists(path)) return false; }
                else if(!File.Exists(path) || InjectorPackage.Hash(path) != op.Sha256) return false;
            }
            return true;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SessionLog.Current?.Write("Launcher installed-file check: " + ex.Message);
            return false;
        }
    }}
