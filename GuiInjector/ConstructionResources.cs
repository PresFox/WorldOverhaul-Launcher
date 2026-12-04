namespace WorldOverhaul.Injector;

// Picker identifiers only. Recipe compatibility remains the native validator's job.
internal static class ConstructionResources
{
    internal sealed record Resource(string Id,string Name,string IconPath);
    internal static bool CanAdd(string id)=>!string.IsNullOrEmpty(id)&&id.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_');

    internal static IReadOnlyList<Resource> LoadAllowed(string gameRoot)
    {
        var prices=ConstructionStartPrices.Load(gameRoot);
        return Load(gameRoot).Where(resource=>prices.Contains(resource.Id)).ToArray();
    }

    internal static IReadOnlyList<Resource> Load(string gameRoot)
    {
        string configRoot=Configuration.Within(gameRoot,"WorldOverhaul/config");
        var found=new Dictionary<string,Resource>(StringComparer.OrdinalIgnoreCase);
        foreach(string tier in new[]{"native","custom"}) {
            string directory=Configuration.Within(configRoot,"resources/"+tier);
            if(!Directory.Exists(directory)) {
                if(tier=="native")throw new IOException("The native resource definitions are missing: "+directory);
                continue;
            }
            var options=new EnumerationOptions{RecurseSubdirectories=tier=="custom",AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=false};
            foreach(string file in Directory.EnumerateFiles(directory,"*.ini",options).Order(StringComparer.OrdinalIgnoreCase)) {
                string text=CoreCatalogueValidation.Read(configRoot,Path.GetRelativePath(configRoot,file));
                string? identity=SettingsTokens.Read(text,"INTERNAL_NAME");
                if(identity==null)continue;
                string id=identity.Trim('"');
                if(!CanAdd(id))throw new InvalidDataException("Invalid resource identifier in "+file);
                string name=SettingsTokens.Read(text,"NAME_STR")?.Trim('"')??"";
                if(name.Length==0)name=id=="rawgravel"?"Raw stone":DefinitionDraft.Label(id);
                string icon=SettingsTokens.Read(text,"ICON")?.Trim('"')??"";
                string iconPath="";
                if(icon.Length>0) {
                    foreach(string root in new[]{Path.GetDirectoryName(file)!,Configuration.Within(gameRoot,"media_soviet/resources"),Configuration.Within(gameRoot,"WorldOverhaul/vfx/resources")}) {
                        string candidate=Configuration.Within(root,icon);
                        if(File.Exists(candidate)){iconPath=candidate;break;}
                    }
                }
                if(!found.TryAdd(id,new(id,name,iconPath)))throw new InvalidDataException("Duplicate resource identifier: "+id);
            }
        }
        return found.Values.OrderBy(resource=>resource.Name,StringComparer.CurrentCultureIgnoreCase).ThenBy(resource=>resource.Id,StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
