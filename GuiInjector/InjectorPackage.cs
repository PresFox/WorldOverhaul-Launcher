using System.Security.Cryptography;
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
    internal const int MaxBytes = 4 * 1024 * 1024;

    private static string Digest(string value) => Regex.IsMatch(value,@"\A[0-9a-fA-F]{64}\z")
        ? value.ToUpperInvariant() : throw new InvalidDataException("Expected SHA-256 hex digest.");

    public static InjectorManifest Parse(byte[] json,string expectedBranch)
    {
        if (json.Length > MaxBytes) throw new InvalidDataException("Launcher manifest exceeds 4 MiB.");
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
        var destinations = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        // A directory may be cleared, recreated and populated. Each file has
        // one writer, except for individual settings in the same file.
        void Claim(string path,string kind)
        {
            if(destinations.TryAdd(path,kind)) return;
            if((kind is "directory" or "appendSetting") && destinations[path] == kind) return;
            throw new InvalidDataException("Conflicting launcher manifest destination: " + path);
        }
        List<InjectorOperation> result = [];
        foreach(var op in operations.EnumerateArray())
        {
            if(op.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected launcher manifest operation.");
            string action = ComponentManifest.Text(op,"operation");
            string path = ComponentManifest.Text(op,action == "appendSetting" ? "path" : "destination");
            bool directory = action is "create-dir" or "remove-dir";
            PackagePaths.UpdateDestination(path,directory);
            Claim(path,directory ? "directory" : action);
            for(int slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/',slash + 1))
                Claim(path[..slash],"directory");
            switch(action)
            {
                case "copy":
                case "compare":
                    if(action == "compare" && (path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) ||
                        path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException("Compare requires a settings file: " + path);
                    ComponentManifest.Fields(op,"operation","source","destination","sha256");
                    string source = ComponentManifest.Text(op,"source"); PackagePaths.Validate(source);
                    result.Add(new(action,source,path,Digest(ComponentManifest.Text(op,"sha256")),null));
                    break;
                case "remove":
                case "create-dir":
                case "remove-dir":
                    ComponentManifest.Fields(op,"operation","destination");
                    result.Add(new(action,null,path,null,null));
                    break;
                case "appendSetting":
                    ComponentManifest.Fields(op,"operation","path","section","key","value");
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
                    result.Add(new(action,null,path,null,new(path,section,key,text)));
                    break;
                default: throw new InvalidDataException("Unknown launcher manifest operation: " + action);
            }
        }
        // A reset would erase the player's settings in either operation order.
        var resets = result.Where(op => op.Operation == "remove-dir")
            .Select(op => op.Destination).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var op in result.Where(op => op.Operation == "compare"))
        {
            string path = op.Destination;
            for(int slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/',slash + 1))
                if(resets.Contains(path[..slash]))
                    throw new InvalidDataException("Cannot reset and compare the same settings: " + path);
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
        using var stream = File.OpenRead(path);
        if(stream.Length > InjectorManifest.MaxBytes) throw new InvalidDataException("Launcher manifest exceeds 4 MiB.");
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        string digest = Convert.ToHexString(SHA256.HashData(bytes));
        if(digest != requirement.ManifestSha256) throw new InvalidDataException($"Workshop {requirement.WorkshopId}: launcher manifest hash {digest} does not match the published digest.");
        var manifest = InjectorManifest.Parse(bytes,requirement.Branch);
        if(ReleaseVersions.ParseInjector(manifest.Version) != ReleaseVersions.ParseInjector(requirement.Version))
            throw new InvalidDataException($"Workshop {requirement.WorkshopId}: launcher manifest version {manifest.Version} does not match the published version {requirement.Version}.");
        return new(requirement,Path.GetFullPath(folder),manifest,digest);
    }

    // Every referenced payload file must already match its published digest;
    // otherwise the item is not ready and the user is not prompted.
    internal static IReadOnlyDictionary<string,ComponentSettings> Verify(InjectorPayload payload,Action<string>? report = null)
    {
        var defaults = new Dictionary<string,ComponentSettings>(StringComparer.OrdinalIgnoreCase);
        int checkedFiles = 0;
        foreach(var operation in payload.Manifest.Operations)
        {
            if(operation.Operation is not ("copy" or "compare")) continue;
            string source = PackagePaths.Resolve(payload.Folder,operation.Source!);
            if(!File.Exists(source)) throw new IOException("Launcher package is missing " + operation.Source + ".");
            // Use the very bytes we authenticated for the installed-key check.
            byte[]? bytes = operation.Operation == "compare" ? File.ReadAllBytes(source) : null;
            string digest = bytes == null ? Hash(source) : Convert.ToHexString(SHA256.HashData(bytes));
            if(digest != operation.Sha256) throw new InvalidDataException("Launcher package hash mismatch: " + operation.Source);
            if(bytes != null) defaults.Add(operation.Destination,new ComponentSettings(bytes,source,defaults:true));
            report?.Invoke($"Verifying launcher package · {++checkedFiles}");
        }
        return defaults;
    }
}

internal enum InjectorUpdateKind { None, Upgrade, Downgrade, InstallerRequired, Unavailable }

internal static class InjectorUpdate
{
    internal static InjectorRequirement? Requirement(InjectorVersionInfo? feed)
    {
        var injector = feed?.LauncherPackage;
        return injector is null ? null : new(injector.WorkshopId,"stable",injector.Version,injector.ManifestSha256);
    }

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
