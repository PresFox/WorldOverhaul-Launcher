using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed record BranchDll(ulong WorkshopId,string Path,string Version,string Sha256);
internal sealed record BranchComponent(ulong WorkshopId,string Version,List<BranchDll> Dlls,bool Published = true);
// The updater applies this shared launcher Workshop package on both channels.
internal sealed record BranchInjector(ulong WorkshopId,string Version,string ManifestSha256);

internal static class BranchReleases
{
    internal static ulong Id(string value)=>Regex.IsMatch(value,@"\A[1-9][0-9]*\z")&&ulong.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var id)?id:throw new InvalidDataException("Expected a positive Workshop ID string.");
    internal static BranchDll Dll(ulong id,string path,string version,string hash,bool published = true)
    {
        PackagePaths.Validate(path);
        if(!(path.Equals("WorldOverhaulLoader.dll",StringComparison.OrdinalIgnoreCase)||path.StartsWith("bin/",StringComparison.OrdinalIgnoreCase)||path.StartsWith("bin-exp/",StringComparison.OrdinalIgnoreCase))||!path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||path.Any(char.IsWhiteSpace))throw new InvalidDataException("Branch DLL must be the Loader or a DLL under bin/ or bin-exp/.");
        if(published || version.Length != 0) ReleaseVersions.Parse(version);
        if((published || hash.Length != 0) && !Regex.IsMatch(hash,@"\A[0-9a-fA-F]{64}\z"))throw new InvalidDataException("Expected a DLL SHA-256 digest.");
        return new(id,path,version,hash.ToUpperInvariant());
    }
    internal static BranchDll ParseDllSetting(string value)
    {
        var fields=value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        if(fields.Length!=4)throw new InvalidDataException("Expected Workshop ID, DLL path, version and SHA-256.");
        return Dll(Id(fields[0]),fields[1],fields[2],fields[3]);
    }
    internal static Dictionary<string,Dictionary<string,BranchComponent>> Parse(JsonElement branches, BranchInjector? launcher)
    {
        ComponentManifest.Fields(branches,"stable","beta");
        var result=new Dictionary<string,Dictionary<string,BranchComponent>>();
        foreach(var branch in branches.EnumerateObject()) {
            ComponentManifest.Fields(branch.Value,"components");
            result.Add(branch.Name,Components(branch.Value.GetProperty("components")));
        }
        var shared = new Dictionary<ulong,KeyValuePair<string,BranchComponent>>();
        foreach (var branch in result.Values)
        foreach (var item in branch)
        {
            var component = item.Value;
            if (component.WorkshopId == 0) continue;
            if (launcher?.WorkshopId == component.WorkshopId)
                throw new InvalidDataException("A launcher Workshop item cannot also be a branch component.");
            if (!shared.TryAdd(component.WorkshopId,item))
            {
                var previous = shared[component.WorkshopId];
                if (previous.Key != item.Key || !SamePackage(previous.Value,component))
                    throw new InvalidDataException($"Workshop {component.WorkshopId} describes different component packages across branches.");
            }
        }
        return result;
    }

    private static bool SamePackage(BranchComponent a,BranchComponent b) =>
        a.Published == b.Published && a.Version == b.Version &&
        a.Dlls.Select(d => (d.Path.ToUpperInvariant(),d.Version,d.Sha256)).ToHashSet()
            .SetEquals(b.Dlls.Select(d => (d.Path.ToUpperInvariant(),d.Version,d.Sha256)));

    private static Dictionary<string,BranchComponent> Components(JsonElement components)
    {
        if(components.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Expected branch components.");
        var items=new Dictionary<string,BranchComponent>(StringComparer.OrdinalIgnoreCase);
        var ids=new HashSet<ulong>();
        var binaries=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in components.EnumerateObject()) {
            if(!ComponentSwitches.ValidId(item.Name))throw new InvalidDataException("Invalid component identifier.");
            var value=item.Value;
            if (value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected a branch component.");
            bool published = true;
            if (value.TryGetProperty("published",out var status)) {
                ComponentManifest.Fields(value,"workshopId","version","dlls","published");
                if (status.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new InvalidDataException("Component published must be true or false.");
                published = status.GetBoolean();
            } else ComponentManifest.Fields(value,"workshopId","version","dlls");
            string itemId=ComponentManifest.Text(value,"workshopId");
            ulong id=(!published && itemId.Length == 0) ? 0 : Id(itemId);
            if(id != 0 && !ids.Add(id))throw new InvalidDataException("Duplicate branch Workshop ID.");
            string version=ComponentManifest.Text(value,"version");
            if(published || version.Length != 0) WorkshopRulesFeed.ValidateVersion(version);
            var array=value.GetProperty("dlls");if(array.ValueKind!=JsonValueKind.Array||array.GetArrayLength()==0)throw new InvalidDataException("Component must list its DLLs.");
            var dlls=new List<BranchDll>();
            foreach(var entry in array.EnumerateArray()) {
                ComponentManifest.Fields(entry,"path","version","sha256");
                var dll=Dll(id,ComponentManifest.Text(entry,"path"),ComponentManifest.Text(entry,"version"),ComponentManifest.Text(entry,"sha256"),published);
                if(dll.Path.Count(c => c == '/') > 1) throw new InvalidDataException("Component DLLs must be directly in bin/ or bin-exp/.");
                string binary = Path.GetFileName(dll.Path);
                if (binary.Equals("WorkshopManager.dll",StringComparison.OrdinalIgnoreCase) || binary.Equals("WorldOverhaul.dll",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Retired component DLL in branch catalogue: " + dll.Path);
                if(!binaries.Add(binary))throw new InvalidDataException("Duplicate branch DLL name.");
                dlls.Add(dll);
            }
            if(!items.TryAdd(item.Name,new(id,version,dlls,published)))throw new InvalidDataException("Duplicate branch component.");
        }
        if (!items.TryGetValue("core",out var core) || !core.Dlls.Any(d => d.Path.Equals("WorldOverhaulLoader.dll",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("The Core package must include WorldOverhaulLoader.dll.");
        if (!core.Dlls.Any(d => d.Path.Contains('/')))
            throw new InvalidDataException("The Core package must include its registered component DLL.");
        return items;
    }

    internal static Dictionary<string,BranchComponent> PreparationComponents(InjectorSettings settings,InjectorVersionInfo feed)
    {
        if (feed.Branches == null || !feed.Branches.TryGetValue(settings.ReleaseBranch,out var components))
            throw new InvalidDataException($"The version feed is missing packages for {settings.ReleaseBranch}.");
        if (!settings.IsDev)
        {
            var unavailable = components.Where(p => !p.Value.Published).Select(p => p.Key).ToArray();
            if (unavailable.Length != 0)
                throw new InvalidDataException($"The {settings.ReleaseBranch} packages are awaiting Workshop publication: {string.Join(", ",unavailable)}.");
        }
        return components;
    }
    // An unpublished launcher package uses three empty strings; a partially filled entry
    // cannot be applied and is rejected instead of guessed.
    internal static BranchInjector? Injector(JsonElement value)
    {
        ComponentManifest.Fields(value,"workshopId","version","manifestSha256");
        string id=ComponentManifest.Text(value,"workshopId"),version=ComponentManifest.Text(value,"version"),hash=ComponentManifest.Text(value,"manifestSha256");
        if(id.Length==0&&version.Length==0&&hash.Length==0)return null;
        return new BranchInjector(Id(id),ReleaseVersions.ValidateInjectorVersion(version),
            Regex.IsMatch(hash,@"\A[0-9a-fA-F]{64}\z")?hash.ToUpperInvariant():throw new InvalidDataException("Expected an injector manifest SHA-256 digest."));
    }
    internal static IEnumerable<(string Source,string Destination,string Hash)> Files(ComponentPackage package)
    {
        foreach(var op in package.Manifest.Operations.Where(o=>o.Operation is "copy-only" or "update" or "copy" or "compare")) {
            if(op.Files is {} files)foreach(var f in files)yield return (PackagePaths.Resolve(package.Folder,op.Source+"/"+f.Path),op.Destination+"/"+f.Path,f.Sha256);
            else yield return (PackagePaths.Resolve(package.Folder,op.Source!),op.Destination,op.Sha256!);
        }
    }
    internal static void VerifyDll(string file,BranchDll dll)
    {
        string? version=dll.Path.Equals("WorldOverhaulLoader.dll",StringComparison.OrdinalIgnoreCase)
            ? ReleaseVersions.ReadFile(file) : DllInspector.ReadComponentVersion(file);
        if(version==null||ReleaseVersions.Parse(version)!=ReleaseVersions.Parse(dll.Version))throw new InvalidDataException($"{dll.Path}: expected DLL version {dll.Version}, found {version??"missing/unversioned"}.");
        using var stream=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(Convert.ToHexString(SHA256.HashData(stream))!=dll.Sha256)throw new InvalidDataException($"{dll.Path}: DLL hash does not match the selected branch.");
    }
    internal static void VerifyPackage(ComponentPackage package,IEnumerable<BranchDll> dlls)
    {
        var files=Files(package).ToArray();
        foreach(var dll in dlls.Where(d=>d.WorkshopId==package.Manifest.WorkshopId)) {
            var matches=files.Where(f=>f.Destination.Equals(dll.Path,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(matches.Length!=1||matches[0].Hash!=dll.Sha256)throw new InvalidDataException($"Workshop {dll.WorkshopId}: manifest does not match branch DLL {dll.Path}.");
            VerifyDll(matches[0].Source,dll);
        }
    }
    internal static void VerifyInstalled(string root,InjectorSettings settings)
    {
        if(settings.IsDev)return;
        foreach(var dll in settings.BranchDlls) {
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
        // Keep a slot for each managed key already present when its last value goes away.
        foreach (string key in new[] { "branch_dll", "retired_workshop_id", "injector_workshop_id", "retired_injector_workshop_id" })
            if (HasSetting(original,key) && !HasSetting(text,key)) text += key + "=" + nl;
        if(System.Text.Encoding.UTF8.GetByteCount(text)>64*1024)throw new InvalidDataException("Branch metadata exceeds configuration limit.");
        return text;
    }
    private void SaveBranchSettings(IEnumerable<BranchDll> dlls,IEnumerable<ulong> retired,string branch,ulong injectorId,IEnumerable<ulong> retiredInjectors)
    {
        SaveText(BranchSettings(dlls,retired,branch,injectorId,retiredInjectors));
    }
    internal void SelectBranch(string branch)
    {
        if(branch is not ("stable" or "beta"))throw new InvalidDataException("Unknown release branch.");
        SaveBranchSettings(Settings.BranchDlls,Settings.RetiredWorkshopIds,branch,Settings.InjectorWorkshopId,Settings.RetiredInjectorWorkshopIds);
    }
    internal void SaveBranchRules(InjectorVersionInfo feed)
    {
        var components=BranchReleases.PreparationComponents(Settings,feed);
        var content=feed.WorkshopRules;
        var allComponents=feed.Branches!.Values.SelectMany(b=>b.Values).ToArray();
        ulong injectorId=feed.LauncherPackage?.WorkshopId??0;
        var required=content.RequiredMods.ToBuilder();var versions=ImmutableDictionary.CreateBuilder<ulong,string>();
        foreach(var component in components.Values) {
            if(!component.Published) continue;
            required.Add(component.WorkshopId,RequiredWorkshopType.Component);
            versions.Add(component.WorkshopId,component.Version);
        }
        var assignedDraftIds=allComponents.Where(c=>!c.Published && c.WorkshopId!=0).Select(c=>c.WorkshopId);
        var protectedIds=required.Keys.Concat(assignedDraftIds).Append(injectorId).ToHashSet();
        var retired=Settings.RetiredWorkshopIds.Union(Settings.RequiredWorkshopMods.Where(p=>p.Value==RequiredWorkshopType.Component).Select(p=>p.Key)).Except(protectedIds).ToArray();
        var dlls=components.Values.Where(c=>c.Published).SelectMany(c=>c.Dlls).ToArray();
        // The injector payload is tracked in its own pair of settings so it can
        // never reach the component installer or the content whitelist.
        var retiredInjectors=Settings.RetiredInjectorWorkshopIds;
        if(Settings.InjectorWorkshopId!=0&&Settings.InjectorWorkshopId!=injectorId)retiredInjectors=retiredInjectors.Add(Settings.InjectorWorkshopId);
        // Requirements, expected binaries and pending retirement are one atomic snapshot.
        SaveWorkshopRules(new(required.ToImmutable(),content.Incompatible){ComponentVersions=versions.ToImmutable()},
            BranchSettings(dlls,retired,Settings.ReleaseBranch,injectorId,retiredInjectors.Except(protectedIds)));
    }
    internal void ClearRetired()=>SaveBranchSettings(Settings.BranchDlls,[],Settings.ReleaseBranch,Settings.InjectorWorkshopId,[]);
}
