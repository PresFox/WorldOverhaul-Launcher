using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed record InjectorSetting(string Path,string Section,string Key,string? Value);
internal sealed record InjectorOperation(string Operation,string? Source,string Destination,string? Sha256,InjectorSetting? Setting);

// The launcher payload manifest published by the releaser inside the Workshop
// item selected by the branch feed. It is deliberately not a ComponentManifest:
// the injector package is never installed as a component and never carries
// content requirements.
internal sealed record InjectorManifest(string Branch,string Version,string MinimumInstallerVersion,List<InjectorOperation> Operations)
{
    internal const string FileName = "manifest.json";
    internal const string UpdaterName = "worldoverhaul_updater.exe";
    internal const string SettingsFile = InjectorConfiguration.SettingsRelativePath;

    private static string Digest(string value) => Regex.IsMatch(value,@"\A[0-9a-fA-F]{64}\z")
        ? value.ToUpperInvariant() : throw new InvalidDataException("Expected SHA-256 hex digest.");

    // The launcher owns worldOverhaul.exe, include/** and navigation.ini.
    // Everything else in the install root belongs to another owner.
    private static void Owned(string destination)
    {
        PackagePaths.Validate(destination);
        if(destination.Split('/').Last().Equals(UpdaterName,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The updater is supplied separately and cannot be managed by the launcher manifest.");
        string first = destination.Split('/')[0];
        if(first.Equals(UpdaterName,StringComparison.OrdinalIgnoreCase) || first.Equals("configuration.ini",StringComparison.OrdinalIgnoreCase)
            || (first is "injector" or "src" or "state" or "cache" or "logs") || first.StartsWith('.'))
            throw new InvalidDataException("The launcher payload cannot replace " + destination + ".");
        if(destination.Equals("worldOverhaul.exe",StringComparison.OrdinalIgnoreCase)) return;
        if(destination.Equals("navigation.ini",StringComparison.OrdinalIgnoreCase)) return;
        if(destination.StartsWith("include/",StringComparison.OrdinalIgnoreCase) && destination.Length > "include/".Length) return;
        throw new InvalidDataException("The launcher payload cannot manage " + destination + ".");
    }

    public static InjectorManifest Parse(byte[] json,string expectedBranch)
    {
        if (json.Length > 4 * 1024 * 1024) throw new InvalidDataException("Launcher manifest exceeds 4 MiB.");
        using var doc = JsonDocument.Parse(json,new JsonDocumentOptions { MaxDepth = 12 });
        var root = doc.RootElement;
        ComponentManifest.Fields(root,"schemaVersion","type","branch","version","minimumInstallerVersion","operations");
        if(root.GetProperty("schemaVersion").ValueKind != JsonValueKind.Number || !root.GetProperty("schemaVersion").TryGetInt32(out int schema) || schema != 1)
            throw new InvalidDataException("Unsupported launcher manifest schema.");
        if(ComponentManifest.Text(root,"type") != "injector") throw new InvalidDataException("Expected an injector manifest.");
        string branch = ComponentManifest.Text(root,"branch");
        if(branch is not ("stable" or "beta")) throw new InvalidDataException("Launcher manifest branch must be stable or beta.");
        if(branch != expectedBranch) throw new InvalidDataException($"Launcher manifest is published for the {branch} branch, not {expectedBranch}.");
        // The launcher payload uses the contract's x.y.z form so the feed, the
        // manifest, the receipt and the update decision order the same parts.
        string version = ReleaseVersions.ValidateInjectorVersion(ComponentManifest.Text(root,"version"));
        string minimum = ReleaseVersions.ValidateInjectorVersion(ComponentManifest.Text(root,"minimumInstallerVersion"));
        var operations = root.GetProperty("operations");
        if(operations.ValueKind != JsonValueKind.Array || operations.GetArrayLength() > 10000) throw new InvalidDataException("Invalid launcher manifest operations list.");
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<InjectorOperation> result = [];
        foreach(var op in operations.EnumerateArray())
        {
            if(op.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected launcher manifest operation.");
            string action = ComponentManifest.Text(op,"operation");
            switch(action)
            {
                case "copy":
                    ComponentManifest.Fields(op,"operation","source","destination","sha256");
                    string source = ComponentManifest.Text(op,"source"); PackagePaths.Validate(source);
                    string copyDestination = ComponentManifest.Text(op,"destination"); Owned(copyDestination);
                    if(!destinations.Add(copyDestination)) throw new InvalidDataException("Duplicate launcher manifest destination: " + copyDestination);
                    result.Add(new(action,source,copyDestination,Digest(ComponentManifest.Text(op,"sha256")),null));
                    break;
                case "remove":
                    ComponentManifest.Fields(op,"operation","destination");
                    string removal = ComponentManifest.Text(op,"destination"); Owned(removal);
                    if(!destinations.Add(removal)) throw new InvalidDataException("Duplicate launcher manifest destination: " + removal);
                    result.Add(new(action,null,removal,null,null));
                    break;
                case "appendSetting":
                    ComponentManifest.Fields(op,"operation","path","section","key","value");
                    string path = ComponentManifest.Text(op,"path");
                    if(path != SettingsFile) throw new InvalidDataException("Launcher settings additions are limited to " + SettingsFile + ".");
                    string section = ComponentManifest.Text(op,"section");
                    if(section.Length > 0) throw new InvalidDataException("Launcher settings use the unnamed section only.");
                    string key = ComponentManifest.Text(op,"key");
                    if(!Regex.IsMatch(key,@"\A[A-Za-z][A-Za-z0-9_]{0,119}\z")) throw new InvalidDataException("Invalid launcher settings key: " + key);
                    key = key.ToLowerInvariant();
                    var value = op.GetProperty("value");
                    string? text = value.ValueKind switch
                    {
                        JsonValueKind.String => value.GetString()!,
                        _ => throw new InvalidDataException("Launcher settings values must be strings; use an empty string for an empty value.")
                    };
                    if(text != null && (text.Length > 1024 || text.Any(c => c is '\r' or '\n' or '\0')))
                        throw new InvalidDataException("Launcher settings values must be a single line of at most 1024 characters.");
                    result.Add(new(action,null,path,null,new(SettingsFile,section,key,text)));
                    break;
                default: throw new InvalidDataException("Unknown launcher manifest operation: " + action);
            }
        }
        return new(branch,version,minimum,result);
    }
}

internal sealed record InjectorRequirement(ulong WorkshopId,string Branch,string Version,string ManifestSha256);
internal sealed record InjectorPayload(InjectorRequirement Requirement,string Folder,InjectorManifest Manifest,string ManifestSha256);

internal static class InjectorPackage
{
    internal static string Hash(string path)
    {
        using var stream = File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    // Identity of a downloaded launcher payload: the feed's HTTPS digest must
    // match the manifest bytes and the manifest must agree with the branch
    // metadata the feed published.
    internal static InjectorPayload Read(string folder,InjectorRequirement requirement)
    {
        string path = PackagePaths.Resolve(folder,InjectorManifest.FileName);
        if(!File.Exists(path)) throw new IOException($"Workshop {requirement.WorkshopId} has no launcher manifest.");
        string digest = Hash(path);
        if(digest != requirement.ManifestSha256) throw new InvalidDataException($"Workshop {requirement.WorkshopId}: launcher manifest hash {digest} does not match the published digest.");
        var manifest = InjectorManifest.Parse(File.ReadAllBytes(path),requirement.Branch);
        if(ReleaseVersions.ParseInjector(manifest.Version) != ReleaseVersions.ParseInjector(requirement.Version))
            throw new InvalidDataException($"Workshop {requirement.WorkshopId}: launcher manifest version {manifest.Version} does not match the published version {requirement.Version}.");
        return new(requirement,Path.GetFullPath(folder),manifest,digest);
    }

    // Every referenced payload file must already match its published digest;
    // otherwise the item is not ready and the user is not prompted.
    internal static void Verify(InjectorPayload payload,Action<string>? report = null)
    {
        int checkedFiles = 0;
        foreach(var operation in payload.Manifest.Operations)
        {
            if(operation.Operation == "remove")
            {
                PackagePaths.Resolve(payload.Folder,operation.Destination);
                continue;
            }
            if(operation.Operation == "appendSetting") continue;
            string source = PackagePaths.Resolve(payload.Folder,operation.Source!);
            if(!File.Exists(source)) throw new IOException("Launcher package is missing " + operation.Source + ".");
            if(Hash(source) != operation.Sha256) throw new InvalidDataException("Launcher package hash mismatch: " + operation.Source);
            report?.Invoke($"Verifying launcher package · {++checkedFiles}");
        }
    }
}

internal enum InjectorUpdateKind { None, Upgrade, Downgrade, InstallerRequired, Unavailable }

internal static class InjectorUpdate
{
    internal static InjectorRequirement? Requirement(InjectorSettings settings,InjectorVersionInfo? feed)
    {
        // One launcher channel serves every runtime branch. Keep reading the stable
        // slot as a compatibility adapter for the unchanged v4 feed/updater.
        const string launcherBranch = "stable";
        var injector = feed?.BranchInjectors?.GetValueOrDefault(launcherBranch);
        return injector is null ? null : new(injector.WorkshopId,launcherBranch,injector.Version,injector.ManifestSha256);
    }

    // A schema 4 feed publishes a launcher payload per branch, and the Workshop
    // branch prompt describes exactly that change. The legacy top-level release
    // prompt would duplicate it (and can disagree about stable vs beta), so it is
    // kept only for a feed with no branch injector at all.
    internal static bool LegacyReleasePrompt(InjectorSettings settings,InjectorVersionInfo feed)
        => Requirement(settings,feed) is null;

    // The comparison is anchored to the updater's receipt, never to the running
    // process: a declined prompt, a restart or a rolled-back update leaves the
    // receipt unchanged and therefore keeps prompting. The same version on
    // another branch is still a different payload, and so is the same branch and
    // version republished with a different authenticated manifest digest: the
    // receipt's digest is compared too. Only the installer baseline fallback has
    // no digest, in which case an equal version is treated as already installed.
    internal static InjectorUpdateKind Decide(string installedBranch,string installedVersion,string? installedManifestSha256,InjectorPayload payload)
    {
        var current = ReleaseVersions.ParseInjector(installedVersion);
        var published = ReleaseVersions.ParseInjector(payload.Manifest.Version);
        if(published != current) return published > current ? InjectorUpdateKind.Upgrade : InjectorUpdateKind.Downgrade;
        if(installedBranch != payload.Requirement.Branch) return InjectorUpdateKind.Upgrade;
        if(installedManifestSha256 is null) return InjectorUpdateKind.None;
        return string.Equals(installedManifestSha256,payload.ManifestSha256,StringComparison.OrdinalIgnoreCase) ? InjectorUpdateKind.None : InjectorUpdateKind.Upgrade;
    }
}
