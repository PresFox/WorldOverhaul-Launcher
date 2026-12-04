using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed record BranchDll(ulong WorkshopId,string Path,string Version,string Sha256);
internal sealed record BranchComponent(ulong WorkshopId,string Version,List<BranchDll> Dlls);
// The common launcher Workshop item uses the legacy stable slot. It is never a
// component or content requirement: the updater owns applying it.
internal sealed record BranchInjector(ulong WorkshopId,string Version,string ManifestSha256);

internal static class BranchReleases
{
    internal static ulong Id(string value)=>Regex.IsMatch(value,@"\A[1-9][0-9]*\z")&&ulong.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var id)?id:throw new InvalidDataException("Expected a positive Workshop ID string.");
    internal static BranchDll Dll(ulong id,string path,string version,string hash)
    {
        PackagePaths.Validate(path);
        if(!(path.Equals("WorldOverhaulLoader.dll",StringComparison.OrdinalIgnoreCase)||path.StartsWith("bin/",StringComparison.OrdinalIgnoreCase)||path.StartsWith("bin-exp/",StringComparison.OrdinalIgnoreCase))||!path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||path.Any(char.IsWhiteSpace))throw new InvalidDataException("Branch DLL must be the Loader or a DLL under bin/ or bin-exp/.");
        ReleaseVersions.Parse(version);
        if(!Regex.IsMatch(hash,@"\A[0-9a-fA-F]{64}\z"))throw new InvalidDataException("Expected a DLL SHA-256 digest.");
        return new(id,path,version,hash.ToUpperInvariant());
    }
    internal static BranchDll ParseDllSetting(string value)
    {
        var fields=value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        if(fields.Length!=4)throw new InvalidDataException("Expected Workshop ID, DLL path, version and SHA-256.");
        return Dll(Id(fields[0]),fields[1],fields[2],fields[3]);
    }
    internal static (Dictionary<string,Dictionary<string,BranchComponent>> Components,Dictionary<string,BranchInjector?> Injectors) Parse(JsonElement branches,bool schema4)
    {
        ComponentManifest.Fields(branches,"stable","beta");
        var result=new Dictionary<string,Dictionary<string,BranchComponent>>();
        var injectors=new Dictionary<string,BranchInjector?>();
        foreach(var branch in branches.EnumerateObject()) {
            ComponentManifest.Fields(branch.Value,schema4?["components","injector"]:["components"]);var components=branch.Value.GetProperty("components");
            var items=Components(components);
            injectors.Add(branch.Name,schema4?Injector(branch.Value.GetProperty("injector"),items):null);
            result.Add(branch.Name,items);
        }
        return (result,injectors);
    }
    internal static Dictionary<string,BranchComponent> Components(JsonElement components,bool experimental = false)
    {
        if(components.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Expected branch components.");
        var items=new Dictionary<string,BranchComponent>();var ids=new HashSet<ulong>();var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in components.EnumerateObject()) {
            if(!ComponentSwitches.ValidId(item.Name))throw new InvalidDataException("Invalid component identifier.");
            var value=item.Value;ComponentManifest.Fields(value,"workshopId","version","dlls");
            ulong id=Id(ComponentManifest.Text(value,"workshopId"));if(!ids.Add(id))throw new InvalidDataException("Duplicate branch Workshop ID.");
            string version=WorkshopRulesFeed.ValidateVersion(ComponentManifest.Text(value,"version"));
            var array=value.GetProperty("dlls");if(array.ValueKind!=JsonValueKind.Array||array.GetArrayLength()==0)throw new InvalidDataException("Component must list its DLLs.");
            var dlls=new List<BranchDll>();
            foreach(var entry in array.EnumerateArray()) {
                ComponentManifest.Fields(entry,"path","version","sha256");var dll=Dll(id,ComponentManifest.Text(entry,"path"),ComponentManifest.Text(entry,"version"),ComponentManifest.Text(entry,"sha256"));
                if(!dll.Path.Equals("WorldOverhaulLoader.dll",StringComparison.OrdinalIgnoreCase)&&!dll.Path.StartsWith(experimental?"bin-exp/":"bin/",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("DLL directory does not match the runtime branch.");
                if(!paths.Add(dll.Path))throw new InvalidDataException("Duplicate branch DLL destination.");dlls.Add(dll);
            }
            if(!items.TryAdd(item.Name,new(id,version,dlls)))throw new InvalidDataException("Duplicate branch component.");
        }
        if(experimental) {
            if(!items.TryGetValue("core",out var core)||!core.Dlls.Any(d=>d.Path.StartsWith("bin-exp/",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Experimental requires a core component with a DLL under bin-exp/.");
            if(!paths.Contains("WorldOverhaulLoader.dll"))throw new InvalidDataException("Experimental requires WorldOverhaulLoader.dll.");
        }
        else if(!items.ContainsKey("core")||!items.ContainsKey("infrastructure"))throw new InvalidDataException("Branch requires Core and Infrastructure.");
        return items;
    }
    // An unpublished branch uses three empty strings; a partially filled entry
    // cannot be applied and is rejected instead of guessed.
    internal static BranchInjector? Injector(JsonElement value,IDictionary<string,BranchComponent> components)
    {
        ComponentManifest.Fields(value,"workshopId","version","manifestSha256");
        string id=ComponentManifest.Text(value,"workshopId"),version=ComponentManifest.Text(value,"version"),hash=ComponentManifest.Text(value,"manifestSha256");
        if(id.Length==0&&version.Length==0&&hash.Length==0)return null;
        var injector=new BranchInjector(Id(id),WorkshopRulesFeed.ValidateVersion(version),
            Regex.IsMatch(hash,@"\A[0-9a-fA-F]{64}\z")?hash.ToUpperInvariant():throw new InvalidDataException("Expected an injector manifest SHA-256 digest."));
        if(components.Values.Any(c=>c.WorkshopId==injector.WorkshopId))
            throw new InvalidDataException("The branch injector package cannot also be a branch component.");
        return injector;
    }
    internal static IEnumerable<(string Source,string Destination,string Hash)> Files(ComponentPackage package)
    {
        foreach(var op in package.Manifest.Operations.Where(o=>o.Operation!="remove")) {
            if(op.Files is {} files)foreach(var f in files)yield return (PackagePaths.Resolve(package.Folder,op.Source+"/"+f.Path),op.Destination+"/"+f.Path,f.Sha256);
            else yield return (PackagePaths.Resolve(package.Folder,op.Source!),op.Destination,op.Sha256!);
        }
    }
    internal static void VerifyDll(string file,BranchDll dll)
    {
        string? version=ReleaseVersions.ReadFile(file);
        if(version==null||ReleaseVersions.Parse(version)!=ReleaseVersions.Parse(dll.Version))throw new InvalidDataException($"{dll.Path}: expected DLL version {dll.Version}, found {version??"missing/unversioned"}.");
        using var stream=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(Convert.ToHexString(SHA256.HashData(stream))!=dll.Sha256)throw new InvalidDataException($"{dll.Path}: DLL hash does not match the selected branch.");
    }
    internal static void VerifyPackage(ComponentPackage package,IEnumerable<BranchDll> dlls)
    {
        var files=Files(package).ToArray();
        foreach(var dll in dlls.Where(d=>d.WorkshopId==package.Manifest.WorkshopId)) {
            // Cached metadata from before the standalone Workshop Manager retired can
            // still name its reserved path; skipping that exact path keeps a stale
            // entry from failing package verification. Every other DLL must still
            // match the manifest destination and the branch version/hash.
            if(PackagePaths.IsRetiredWorkshopManager(dll.Path))continue;
            var matches=files.Where(f=>f.Destination.Equals(dll.Path,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(matches.Length!=1||matches[0].Hash!=dll.Sha256)throw new InvalidDataException($"Workshop {dll.WorkshopId}: manifest does not match branch DLL {dll.Path}.");
            VerifyDll(matches[0].Source,dll);
        }
    }
    internal static void VerifyInstalled(string root,InjectorSettings settings)
    {
        if(settings.IsDev)return;
        foreach(var dll in settings.BranchDlls) {
            // Stale cached branch_dll metadata still naming the retired standalone
            // Workshop Manager must not block startup. Only that exact reserved path
            // is skipped; every other DLL keeps full version and hash validation.
            if(PackagePaths.IsRetiredWorkshopManager(dll.Path))continue;
            VerifyDll(PackagePaths.Resolve(root,dll.Path),dll);
        }
    }
}

internal sealed partial class InjectorConfiguration
{
    private string BranchSettings(IEnumerable<BranchDll> dlls,IEnumerable<ulong> retired,string branch,ulong injectorId,IEnumerable<ulong> retiredInjectors)
    {
        string text=Regex.Replace(original,@"(?mi)^[\t ]*(?:branch_dll|retired_workshop_id|retired_injector_workshop_id|injector_workshop_id|release_branch)[\t ]*=[^\r\n]*(?:\r?\n|$)","");
        string nl=original.Contains("\r\n")?"\r\n":"\n";
        text+=(text.Length==0||text.EndsWith('\n')?"":nl)+"release_branch="+branch+nl;
        foreach(var dll in dlls)text+=$"branch_dll={dll.WorkshopId} {dll.Path} {dll.Version} {dll.Sha256}"+nl;
        foreach(ulong id in retired.Order())text+="retired_workshop_id="+id.ToString(CultureInfo.InvariantCulture)+nl;
        if(injectorId!=0)text+="injector_workshop_id="+injectorId.ToString(CultureInfo.InvariantCulture)+nl;
        foreach(ulong id in retiredInjectors.Where(x=>x!=injectorId).Order())text+="retired_injector_workshop_id="+id.ToString(CultureInfo.InvariantCulture)+nl;
        if(System.Text.Encoding.UTF8.GetByteCount(text)>64*1024)throw new InvalidDataException("Branch metadata exceeds configuration limit.");
        return text;
    }
    private void SaveBranchSettings(IEnumerable<BranchDll> dlls,IEnumerable<ulong> retired,string branch,ulong injectorId,IEnumerable<ulong> retiredInjectors)
    {
        SaveText(BranchSettings(dlls,retired,branch,injectorId,retiredInjectors));
    }
    internal void SelectBranch(string branch)
    {
        if(branch is not ("stable" or "beta" or "experimental"))throw new InvalidDataException("Unknown release branch.");
        SaveBranchSettings(Settings.BranchDlls,Settings.RetiredWorkshopIds,branch,Settings.InjectorWorkshopId,Settings.RetiredInjectorWorkshopIds);
    }
    internal void SaveBranchRules(InjectorVersionInfo feed,WorkshopRules content)
    {
        var components=feed.Branches?[Settings.ReleaseBranch]??throw new InvalidDataException("Version feed must provide schema 3 branch packages.");
        var required=content.RequiredMods.ToBuilder();var versions=ImmutableDictionary.CreateBuilder<ulong,string>();
        foreach(var component in components.Values) {
            if(!required.TryAdd(component.WorkshopId,RequiredWorkshopType.Component)||content.Incompatible.Contains(component.WorkshopId))throw new InvalidDataException("Branch component conflicts with Workshop content or incompatibility rules.");
            versions.Add(component.WorkshopId,component.Version);
        }
        var retired=Settings.RetiredWorkshopIds.Union(Settings.RequiredWorkshopMods.Where(p=>p.Value==RequiredWorkshopType.Component).Select(p=>p.Key)).Except(required.Keys).ToArray();
        var dlls=components.Values.SelectMany(c=>c.Dlls).ToArray();
        // The injector payload is tracked in its own pair of settings so it can
        // never reach the component installer or the content whitelist.
        ulong injectorId=InjectorUpdate.Requirement(Settings,feed)?.WorkshopId??0;
        var retiredInjectors=Settings.RetiredInjectorWorkshopIds;
        if(Settings.InjectorWorkshopId!=0&&Settings.InjectorWorkshopId!=injectorId)retiredInjectors=retiredInjectors.Add(Settings.InjectorWorkshopId);
        if(injectorId!=0)retiredInjectors=retiredInjectors.Remove(injectorId);
        // Requirements, expected binaries and pending retirement are one atomic snapshot.
        SaveWorkshopRules(new(required.ToImmutable(),content.Incompatible){ComponentVersions=versions.ToImmutable()},
            BranchSettings(dlls,retired,Settings.ReleaseBranch,injectorId,retiredInjectors));
    }
    internal void ClearRetired()=>SaveBranchSettings(Settings.BranchDlls,[],Settings.ReleaseBranch,Settings.InjectorWorkshopId,[]);
}
