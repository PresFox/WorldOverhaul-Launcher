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
        var requirement = InjectorUpdate.Requirement(feed);
        if (requirement is null) return new(InjectorUpdateKind.None, null, "No launcher payload is published.");
        if (string.IsNullOrEmpty(payloadFolder) || !Directory.Exists(payloadFolder))
            return new(InjectorUpdateKind.Unavailable, null, $"Launcher payload {requirement.WorkshopId} is not downloaded yet.");
        InjectorPayload payload;
        IReadOnlyDictionary<string,ComponentSettings> defaults;
        try
        {
            payload = InjectorPackage.Read(payloadFolder, requirement);
            defaults = InjectorPackage.Verify(payload, report);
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
        if (baseline is null || !InjectorHandoff.UpdaterPresent(installRoot) ||
            ReleaseVersions.ParseInjector(payload.Manifest.MinimumInstallerVersion) > ReleaseVersions.ParseInjector(baseline.Value.Version))
            return new(InjectorUpdateKind.InstallerRequired,payload,
                $"Reinstall the launcher using installer {payload.Manifest.MinimumInstallerVersion} or later from the official WorldOverhaul distribution, then retry the Workshop update.");
        // What the payload is compared against: the running launcher version is
        // authority (an MSI upgrade or reinstall replaces worldOverhaul.exe outside
        // the updater transaction), and the receipt supplies the installed branch
        // and applied digest only while it names that same version.
        var (branch, version, manifestSha256) = InjectorState.Installed(installRoot, InjectorBuild.Display);
        var kind = InjectorUpdate.Decide(branch, version, manifestSha256, payload);
        var resets = payload.Manifest.Operations.Where(op => op.Operation == "remove-dir")
            .Select(op => op.Destination).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        // Matching files alone cannot prove that a recursive reset finished.
        // A matching receipt records the reset even if a folder has since returned.
        bool pendingReset = resets.Length > 0 && manifestSha256 is null;
        bool repair = kind == InjectorUpdateKind.None && (pendingReset || !InstalledFilesMatch(payload,installRoot,defaults));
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
        if(repair) detail = pendingReset
            ? "The launcher has no record of completing this folder reset."
            : "The launcher update is incomplete or its files differ. Reapply the verified package to finish updating.";
        if(kind != InjectorUpdateKind.None && resets.Length > 0)
        {
            string folders = string.Join(", ",resets.Take(4));
            if(resets.Length > 4) folders += $" and {resets.Length - 4} more";
            detail += $"\n\nThis update deletes these folders and their contents under WorldOverhaul, including local edits.\n{folders}";
        }
        return new(kind, kind == InjectorUpdateKind.None ? null : payload, detail);
    }
    // An interrupted direct copy may already have replaced the version-bearing DLL.
    // Check files before treating that version as a completed update; no journal needed.
    private static bool InstalledFilesMatch(InjectorPayload payload,string installRoot,IReadOnlyDictionary<string,ComponentSettings> defaults)
    {
        try
        {
            // Check the final contents, walking backwards past any reset.
            // A cleared folder can be recreated by later copies or by the
            // runtime itself (logs, cache, the updater receipt in state).
            var cleared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var op in payload.Manifest.Operations.AsEnumerable().Reverse())
            {
                if(op.Operation == "appendSetting") continue;
                if(op.Operation == "remove-dir")
                {
                    cleared.Add(op.Destination);
                    continue;
                }
                if(cleared.Count > 0 && ClearedLater(op.Destination)) continue;
                string path = PackagePaths.Resolve(installRoot,op.Destination);
                if(op.Operation == "create-dir")
                {
                    if(!Directory.Exists(path)) return false;
                    continue;
                }
                if(op.Operation == "compare")
                {
                    if(!File.Exists(path) || new ComponentSettings(File.ReadAllBytes(path),path).Merge(defaults[op.Destination]) != null)
                        return false;
                    continue;
                }
                if(op.Operation == "remove") { if(File.Exists(path) || Directory.Exists(path)) return false; }
                else if(!File.Exists(path) || InjectorPackage.Hash(path) != op.Sha256) return false;
            }
            return true;

            bool ClearedLater(string relative)
            {
                if(cleared.Contains(relative)) return true;
                for(int slash = relative.IndexOf('/'); slash >= 0; slash = relative.IndexOf('/',slash + 1))
                    if(cleared.Contains(relative[..slash])) return true;
                return false;
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SessionLog.Current?.Write("Launcher installed-file check: " + ex.Message);
            return false;
        }
    }
}
