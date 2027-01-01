using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WorldOverhaul.Injector;

// A complete candidate is checked outside definition discovery before any live
// file is replaced. The parser supplies the dependency list used for cleanup.
internal sealed class DefinitionSave
{
    // Preview uses the production validator against a disposable candidate; it
    // never calls Commit or generates icons/blueprints in the live definition.
    internal static Task<string> ProjectCostsAsync(DefinitionDraft draft,string era)
    {
        string root=draft.Root,source=draft.Source.Path,text=draft.PreviewText(),sourceFolder=draft.AssetFolder;
        var assets=new Dictionary<string,byte[]>(draft.LayoutAssets,StringComparer.OrdinalIgnoreCase);
        // Road layouts publish renderer-owned icons through their own path.
        if(draft.Family!="roads"&&draft.Layout is not {Bridge:true}&&!draft.UsesRoadIconBase)text=WithDraftIcon(draft,text,assets);
        foreach(var model in draft.BridgeModels) {
            string name=draft.Get(model.Key)??throw new IOException("Missing bridge model filename: "+model.Key);
            if(assets.TryGetValue(name,out var existing)&&!existing.SequenceEqual(model.Value))throw new IOException("Conflicting assets named "+name);
            assets[name]=model.Value;
        }
        return Task.Run(()=> {
            if(era is not ("default" or "old" or "mid" or "late"))throw new IOException("Unknown viewing era.");
            string runtime=Directory.GetParent(root)!.Parent!.FullName;
            // Like Save, keep copied definition/profile assets beside the runtime.
            // The native reader expresses their C3D paths relative to game media;
            // Windows TEMP may be on a different drive and has no relative path.
            string stagingRoot=Path.Combine(runtime,"cache/gui_injector/definition-costs");
            string operation=Guid.NewGuid().ToString("N");
            string staging=Configuration.Within(stagingRoot,operation);
            string config=Path.Combine(staging,"config");
            try {
                string candidate=Configuration.Within(config,Path.GetRelativePath(root,source))+".candidate.bak";
                string folder=Path.GetDirectoryName(candidate)!;Directory.CreateDirectory(folder);
                if(Directory.Exists(sourceFolder))foreach(string asset in Directory.EnumerateFiles(sourceFolder).Where(IsAsset))File.Copy(asset,Path.Combine(folder,Path.GetFileName(asset)));
                foreach(var asset in assets)File.WriteAllBytes(Configuration.Within(folder,asset.Key),asset.Value);
                foreach(string profile in RegistryProfileFiles(root)) {
                    string target=Configuration.Within(config,Path.GetRelativePath(root,profile));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(profile,target);
                }
                File.WriteAllText(candidate,text);
                string report=Path.Combine(staging,"costs.json");
                string helper=Path.Combine(Path.GetDirectoryName(typeof(Program).Assembly.Location)!,"WorldOverhaul.DefinitionValidator.exe");
                var start=new ProcessStartInfo(helper){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
                foreach(string argument in new[]{"--costs",config,candidate,Path.Combine(runtime,"vfx/infrastructure"),Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet"),era,report})start.ArgumentList.Add(argument);
                using var process=Process.Start(start)??throw new IOException("Cannot start cost projection.");
                var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
                if(!process.WaitForExit(30000)){process.Kill();throw new IOException("Cost projection timed out.");}
                string error=stderr.GetAwaiter().GetResult();stdout.GetAwaiter().GetResult();
                if(process.ExitCode!=0)throw new IOException(error.Trim());
                return File.ReadAllText(report);
            } finally {
                if(Directory.Exists(staging)&&Path.GetFullPath(staging)==Configuration.Within(stagingRoot,operation))Directory.Delete(staging,true);
            }
        });
    }
    private readonly string root,source,original,text,family;
    private readonly string? firstSaveRoadIdentity;
    private readonly Dictionary<string,byte[]> assets;
    private readonly string? basicIcon;
    private readonly InfrastructureDefinition? copySource;
    private readonly InfrastructureDefinition? librarySource;
    private readonly (string Path,string Original)? bridgeCatalogueSource;
    private readonly bool newDefinition;
    private bool Creating=>newDefinition||copySource!=null||librarySource!=null;
    private static readonly HashSet<string> AssetExtensions=new(StringComparer.OrdinalIgnoreCase){".png",".dds",".mtl",".nmf",".nmfdebug"};
    private DefinitionSave(DefinitionDraft draft,string text,Dictionary<string,byte[]> assets,InfrastructureDefinition? copySource,(string Id,string Path)? firstSaveRoad)
    {root=draft.Root;family=draft.Family;source=firstSaveRoad?.Path??draft.Source.Path;firstSaveRoadIdentity=firstSaveRoad?.Id;original=draft.Source.Original;this.text=text;this.assets=assets;basicIcon=draft.Layout==null||draft.UsesRoadIconBase?draft.BasicIconName:null;this.copySource=copySource;librarySource=draft.LibrarySource;bridgeCatalogueSource=draft.BridgeCatalogueSource;newDefinition=draft.NewDefinition;}

    internal static DefinitionSave Prepare(DefinitionDraft draft,InfrastructureDefinition? copySource=null)
    {
        string candidate=draft.ValidateSave();
        string text=RoadLayoutDraft.WithPoleDefaults(InfrastructureEdit.WithModifier(InfrastructureCreation.ForSave(draft,candidate),InfrastructureEdit.Modifier(candidate)));
        (string Id,string Path)? firstSaveRoad=null;
        if(draft.NewDefinition&&draft.Family=="roads") {
            firstSaveRoad=RoadCreation.FirstSaveIdentity(draft.Root,draft.Get("NAME_STR")!);
            text=InfrastructureEdit.Set(text,"INTERNAL_NAME",firstSaveRoad.Value.Id);
        }
        text=draft.Layout?.NormalizeLightFacing(text)??text;
        if(draft.Family=="roads"&&draft.Get("PLACEMENT_CLEARANCE")==null)
            text=InfrastructureEdit.Set(text,"PLACEMENT_CLEARANCE",DefinitionFieldContract.RoadClearanceDefault);
        if(draft.Family=="roads"&&draft.Get("MAX_SLOPE_COMPONENT")==null)
            text=InfrastructureEdit.Set(text,"MAX_SLOPE_COMPONENT",DefinitionFieldContract.RoadSlopeDefault);
        // The format requires walking speed even for a road with no pedestrians.
        // ValidateSave requires an explicit value whenever a lane permits them.
        if(draft.NewDefinition&&draft.Family is "roads" or "road_bridges"&&draft.Get("MAX_WALKING_SPEED")==null)
            text=InfrastructureEdit.Set(text,"MAX_WALKING_SPEED","100");
        if(draft.Layout is {} crossingLayout)text=crossingLayout.WithCrossingDefaults(text);
        foreach(string prefix in new[]{"CATEGORY_","SUBCATEGORY_"})
            if(draft.Flag(prefix) is {Length:>0} flag)text=DefinitionDraft.WithFlag(text,prefix,flag);
        if(draft.Family=="roads")text=RoadLayoutDraft.WithAutomaticRoadClassification(text);
        if(draft.Layout is {Bridge:true} bridgeLayout)text=bridgeLayout.WithAutomaticBridgeClassification(DefinitionFieldContract.WithBridgeDefaults(draft,text));
        var assets=new Dictionary<string,byte[]>(draft.LayoutAssets,StringComparer.OrdinalIgnoreCase);
        if((draft.Family is "roads" or "footpaths")&&draft.Layout is {Bridge:false} layout&&(layout.Changed||draft.IsNew)) {
            assets["blueprint.dds"]=RoadBlueprint.Generate(layout);
            text=InfrastructureEdit.Set(text,"BLUEPRINT_TEXTURE","blueprint.dds");
        }
        if(draft.Family=="roads") {
            foreach(var preview in RoadLayoutRenderer.ExportTopPreviews(draft,text,includeIcon:true))assets[preview.Key]=preview.Value;
            text=InfrastructureEdit.Set(text,"ICON","icon.png");
        }
        else if(draft.UsesRoadIconBase) {
            var artwork=RoadLayoutRenderer.RenderStructure(draft,text);
            assets[draft.BasicIconName]=artwork.Base;
            assets["icon.png"]=artwork.Icon;
            text=InfrastructureEdit.Set(text,"ICON","icon.png");
        }
        else if(draft.Layout is {Bridge:true} iconBridge) {
            foreach(var preview in RoadLayoutRenderer.ExportBridgePreviews(draft,text,iconBridge.BridgeType?.IconStamp))assets[preview.Key]=preview.Value;
            text=InfrastructureEdit.Set(text,"ICON","icon.png");
        }
        else text=WithDraftIcon(draft,text,assets);
        foreach(var model in draft.BridgeModels) {
            string name=draft.Get(model.Key)??throw new IOException("Missing bridge model filename: "+model.Key);
            if(assets.TryGetValue(name,out var existing)&&!existing.SequenceEqual(model.Value))throw new IOException("Conflicting assets named "+name);
            assets[name]=model.Value;
        }
        return new(draft,text,assets,copySource,firstSaveRoad);
    }
    // Cost projection and Save must resolve detached icons identically. In
    // particular, a new definition can have a selected icon before any files
    // exist on disk. Existing unchanged icons keep their authored path.
    private static string WithDraftIcon(DefinitionDraft draft,string text,Dictionary<string,byte[]> assets)
    {
        if(draft.GeneratedLayoutIcon is {} generated){assets["icon.png"]=generated;text=InfrastructureEdit.Set(text,"ICON","icon.png");}
        else if(draft.BareIcon!=null || draft.Get("POWER_MODE")!=InfrastructureEdit.Value(draft.Source.Original,"POWER_MODE")) {
            byte[] bare=draft.PrepareBareIcon(),composite=bare;
            if(draft.Layout==null) {
                assets[draft.BasicIconName]=bare;
                if(draft.Get("POWER_MODE") is "OVERHEAD" or "INTEGRATED") {
                    string runtime=Directory.GetParent(draft.Root)!.Parent!.FullName;
                    composite=DefinitionIcon.Overlay(bare,File.ReadAllBytes(Path.Combine(runtime,"vfx/infrastructure/icon_overlays/electric.png")));
                }
            }
            assets["icon.png"]=composite;text=InfrastructureEdit.Set(text,"ICON","icon.png");
        }
        return text;
    }
    private static string Hash(string path){using var input=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(input));}
    private static bool IsAsset(string path)=>AssetExtensions.Contains(Path.GetExtension(path));
    private static IEnumerable<string> RegistryProfileFiles(string root)
    {
        foreach(string name in new[]{"builder_constants.ini"}) {
            string path=Configuration.Within(root,name);if(File.Exists(path))yield return path;
        }
        foreach(string directory in Directory.EnumerateDirectories(root)) {
            string name=Path.GetFileName(directory);
            string profiles=name is "_profiles" or "connections"?directory:Path.Combine(directory,"profiles");
            if(!Directory.Exists(profiles))continue;
            foreach(string file in Directory.EnumerateFiles(profiles,"*",SearchOption.AllDirectories))yield return file;
        }
    }
    private static void WriteAtomic(string path,byte[] data)
    {
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {File.WriteAllBytes(temp,data);File.Move(temp,path,true);}
        finally {if(File.Exists(temp))File.Delete(temp);}
    }
    private static Dictionary<string,string> Inventory(string folder,string definition)
    {
        var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string file in Directory.EnumerateFiles(folder).Where(p=>IsAsset(p)||Path.GetExtension(p).Equals(".ini",StringComparison.OrdinalIgnoreCase)||Path.GetFileName(p).Equals(definition,StringComparison.OrdinalIgnoreCase))) {
            string name=Path.GetFileName(file);Configuration.Within(folder,name);result.Add(name,Hash(file));
        }
        return result;
    }
    private static void Unchanged(string folder,string definition,Dictionary<string,string> expected)
    {
        var actual=Inventory(folder,definition);
        if(actual.Count!=expected.Count||expected.Any(p=>!actual.TryGetValue(p.Key,out var hash)||hash!=p.Value))
            throw new IOException("The definition or its assets changed outside the editor while saving. Reopen it before saving.");
    }
    internal string Commit()
    {
        string live=Configuration.Within(root,Path.GetRelativePath(root,source)),folder=Path.GetDirectoryName(live)!,filename=Path.GetFileName(live);
        if(!Creating) {
            if(File.ReadAllText(live)!=original)throw new IOException("The definition changed outside the editor. Reopen it before saving.");
        } else {
            if(Path.Exists(folder))throw new IOException("The new definition folder already exists. Choose another name and try again.");
            if(copySource!=null) {
                Configuration.Within(root,Path.GetRelativePath(root,copySource.Path));
                if(File.ReadAllText(copySource.Path)!=copySource.Original)throw new IOException("The source road changed outside the editor. Reopen it before creating a bridge.");
            }
        }
        string runtime=Directory.GetParent(root)!.Parent!.FullName;
        if(librarySource!=null) {
            string library=Path.Combine(runtime,"vfx/infrastructure/content/road_bridges");
            Configuration.Within(library,Path.GetRelativePath(library,librarySource.Path));
            if(File.ReadAllText(librarySource.Path)!=librarySource.Original)throw new IOException("The bridge library changed outside the editor. Reopen it before saving.");
        }
        void CheckBridgeCatalogue() {
            if(bridgeCatalogueSource is not {} catalogue)return;
            string library=Path.Combine(runtime,"vfx/infrastructure/content/road_bridges");
            Configuration.Within(library,Path.GetRelativePath(library,catalogue.Path));
            if(File.ReadAllText(catalogue.Path)!=catalogue.Original)throw new IOException("The bridge catalogue changed outside the editor. Reopen it before saving.");
        }
        CheckBridgeCatalogue();
        string operation=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N");
        string stagingRoot=Path.Combine(runtime,"cache/gui_injector/definition-saves");
        string staging=Configuration.Within(stagingRoot,operation),config=Path.Combine(staging,"config");
        string stagedFolder=Path.GetDirectoryName(Configuration.Within(config,Path.GetRelativePath(root,live)))!;
        string backup=Configuration.Within(Path.Combine(runtime,"backups/infrastructure"),operation);
        Directory.CreateDirectory(stagedFolder);
        try {
            var before=!Creating?Inventory(folder,filename):new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(string name in before.Keys.Where(n=>Path.GetExtension(n).Equals(".ini",StringComparison.OrdinalIgnoreCase)&&!n.Equals(filename,StringComparison.OrdinalIgnoreCase)))
                if(InfrastructureDefinitions.Directives(File.ReadAllText(Configuration.Within(folder,name))).Any(d=>d.Key=="$INTERNAL_NAME"))
                    throw new IOException("Each definition must have its own folder. Move this definition and its assets into a separate folder before saving.");
            foreach(string name in before.Keys.Where(IsAsset))File.Copy(Configuration.Within(folder,name),Configuration.Within(stagedFolder,name));
            string? libraryFolder=librarySource==null?null:Path.GetDirectoryName(librarySource.Path)!;
            var libraryBefore=librarySource==null?null:Inventory(libraryFolder!,Path.GetFileName(librarySource.Path));
            if(libraryBefore!=null)foreach(string name in libraryBefore.Keys.Where(IsAsset))File.Copy(Configuration.Within(libraryFolder!,name),Configuration.Within(stagedFolder,name));
            // New definitions may retain custom lane mesh/material dependencies
            // from their source. Only dependencies accepted by the parser are published.
            string? seedFolder=copySource==null?null:Path.GetDirectoryName(copySource.Path)!;
            var seedBefore=copySource==null?null:Inventory(seedFolder!,Path.GetFileName(copySource.Path));
            if(seedBefore!=null)foreach(string name in seedBefore.Keys.Where(IsAsset)) {
                string from=Configuration.Within(seedFolder!,name),to=Configuration.Within(stagedFolder,name);
                if(File.Exists(to)&&Hash(to)!=Hash(from)&&!assets.ContainsKey(name))throw new IOException("Bridge library and road have conflicting assets named "+name);
                File.Copy(from,to,true);
            }
            // Copy registry profiles and their explicit local texture dependencies,
            // never other definitions. Verify the originals again before publication.
            var profileBefore=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            void CopyProfile(string file) {
                Configuration.Within(root,Path.GetRelativePath(root,file));
                if(new FileInfo(file).Length>64*1024*1024)throw new IOException("Profile asset exceeds 64 MiB.");
                string hash=Hash(file),target=Configuration.Within(config,Path.GetRelativePath(root,file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target,true);
                if(Hash(target)!=hash)throw new IOException("Registry profile changed while staging.");
                profileBefore[file]=hash;
            }
            foreach(string profile in RegistryProfileFiles(root))CopyProfile(profile);
            bool bom=!Creating&&File.ReadAllBytes(live).AsSpan().StartsWith(new byte[]{239,187,191});
            byte[] iniBytes=Encoding.UTF8.GetBytes((bom?"\uFEFF":"")+text);
            foreach(var pair in assets) {
                if(!IsAsset(pair.Key)||Path.GetFileName(pair.Key)!=pair.Key)throw new IOException("Invalid definition asset filename: "+pair.Key);
                string target=Configuration.Within(stagedFolder,pair.Key);
                File.WriteAllBytes(target,pair.Value);
            }
            string candidate=Path.Combine(stagedFolder,filename+".candidate.bak");File.WriteAllBytes(candidate,iniBytes);
            var required=Validate(config,candidate,Path.Combine(runtime,"vfx/infrastructure"),Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet"),staging);
            // The bare editing base is deliberately not a runtime parser dependency.
            if(basicIcon!=null&&File.Exists(Configuration.Within(stagedFolder,basicIcon)))required.Add(basicIcon);
            // Top previews are editor companion assets, outside runtime INI dependencies.
            foreach(string name in RoadLayoutRenderer.TopPreviewFiles)
                if(assets.ContainsKey(name))required.Add(name);
            var desired=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){{filename,candidate}};
            foreach(string name in required) {
                if(!IsAsset(name)||Path.GetFileName(name)!=name)throw new IOException("Invalid asset dependency returned by the parser.");
                string file=Configuration.Within(stagedFolder,name);if(!File.Exists(file))throw new IOException("Parser dependency is missing: "+name);
                desired.Add(name,file);
            }
            foreach(var profile in profileBefore)if(!File.Exists(profile.Key)||Hash(profile.Key)!=profile.Value)throw new IOException("Registry profiles changed while saving. Reopen the definition.");
            CheckBridgeCatalogue();
            if(Creating) {
                if(copySource!=null) {
                    Unchanged(seedFolder!,Path.GetFileName(copySource.Path),seedBefore!);
                    if(File.ReadAllText(copySource.Path)!=copySource.Original)throw new IOException("The source road changed while creating the bridge. No bridge was created.");
                }
                if(librarySource!=null) {
                    Unchanged(libraryFolder!,Path.GetFileName(librarySource.Path),libraryBefore!);
                    if(File.ReadAllText(librarySource.Path)!=librarySource.Original)throw new IOException("The bridge library changed while saving. No bridge was created.");
                }
                string publication=Path.Combine(staging,"publish");Directory.CreateDirectory(publication);
                foreach(var item in desired) {
                    string target=Configuration.Within(publication,item.Key);File.Copy(item.Value,target);
                    if(Hash(target)!=Hash(item.Value))throw new IOException("New bridge verification failed: "+item.Key);
                }
                Configuration.Within(root,Path.GetRelativePath(root,folder));
                if(firstSaveRoadIdentity!=null)RoadCreation.CheckFirstSaveIdentity(root,firstSaveRoadIdentity);
                Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
                // A single directory rename publishes the validated definition and
                // its assets together. Existing destinations are never replaced.
                Directory.Move(publication,folder);
                return live;
            }
            var changed=desired.Where(p=>!before.TryGetValue(p.Key,out string? hash)||Hash(p.Value)!=hash).Select(p=>p.Key).ToArray();
            var obsolete=before.Keys.Where(n=>IsAsset(n)&&!desired.ContainsKey(n)).ToArray();
            Unchanged(folder,filename,before);
            if(changed.Length==0&&obsolete.Length==0)return live;
            Directory.CreateDirectory(backup);
            foreach(string name in changed.Concat(obsolete).Distinct(StringComparer.OrdinalIgnoreCase).Where(before.ContainsKey)) {
                string saved=Configuration.Within(backup,name);File.Copy(Configuration.Within(folder,name),saved);
                if(Hash(saved)!=before[name])throw new IOException("A file changed while making the save backup.");
            }
            void Journal(string state)=>File.WriteAllText(Path.Combine(backup,"save.json"),JsonSerializer.Serialize(new{state,definition=live,parser="launcher parser passed",changed,obsolete,before},new JsonSerializerOptions{WriteIndented=true}));
            Journal("prepared");Unchanged(folder,filename,before);
            var applied=new List<string>();
            try {
                // Assets first, INI last, then remove obsolete assets. Roll back every
                // completed mutation if any later write/delete fails.
                foreach(string name in changed.OrderBy(n=>n.Equals(filename,StringComparison.OrdinalIgnoreCase)?1:0)) {
                    WriteAtomic(Configuration.Within(folder,name),File.ReadAllBytes(desired[name]));applied.Add(name);
                }
                foreach(string name in obsolete){File.Delete(Configuration.Within(folder,name));applied.Add(name);}
                foreach(var pair in desired)if(Hash(Configuration.Within(folder,pair.Key))!=Hash(pair.Value))throw new IOException("Saved file verification failed: "+pair.Key);
                Journal("committed");
            } catch(Exception failure) {
                var rollbackErrors=new List<Exception>();
                foreach(string name in applied.AsEnumerable().Reverse())try {
                    string target=Configuration.Within(folder,name);
                    if(before.ContainsKey(name))WriteAtomic(target,File.ReadAllBytes(Configuration.Within(backup,name)));
                    else File.Delete(target);
                }catch(Exception error){rollbackErrors.Add(error);}
                Journal(rollbackErrors.Count==0?"rolled back":"rollback incomplete");
                if(rollbackErrors.Count>0)throw new IOException("Save failed and some files could not be restored. Backup: "+backup,new AggregateException(rollbackErrors.Prepend(failure)));
                throw new IOException("Save failed; the original definition and assets were restored. "+failure.Message,failure);
            }
            return live;
        } finally {
            // Only the unique directory created by this operation is removed.
            try {if(Directory.Exists(staging)&&Path.GetFullPath(staging)==Configuration.Within(stagingRoot,operation))Directory.Delete(staging,true);}
            catch(IOException) { /* Disposable staging may be removed after a temporary file lock clears. */ }
            catch(UnauthorizedAccessException) { /* A successful live commit remains successful. */ }
        }
    }
    internal static HashSet<string> Validate(string config,string candidate,string vfx,string media,string staging)
    {
        string helper=Path.Combine(Path.GetDirectoryName(typeof(Program).Assembly.Location)!,"WorldOverhaul.DefinitionValidator.exe");
        if(!File.Exists(helper))throw new IOException("The definition parser is missing from the launcher installation. No files were saved.");
        string report=Path.Combine(staging,"required-assets.txt");
        var start=new ProcessStartInfo(helper){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        foreach(string argument in new[]{config,candidate,vfx,media,report})start.ArgumentList.Add(argument);
        using var process=Process.Start(start)??throw new IOException("Cannot start the definition parser.");
        var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
        if(!process.WaitForExit(30000)){process.Kill();process.WaitForExit(5000);throw new IOException("Definition parser timed out. No files were saved.");}
        string details=stderr.GetAwaiter().GetResult();stdout.GetAwaiter().GetResult();
        if(process.ExitCode!=0)throw new IOException("The definition did not pass the parser. No files were saved.\n"+details.Trim());
        if(!File.Exists(report))throw new IOException("The definition parser returned no validation result. No files were saved.");
        string[] lines=File.ReadAllLines(report);
        if(lines.Length==0||lines[0]!="WORLDOVERHAUL_DEFINITION_VALIDATION_V1")throw new IOException("Invalid definition parser result. No files were saved.");
        return new(lines.Skip(1),StringComparer.OrdinalIgnoreCase);
    }
}
