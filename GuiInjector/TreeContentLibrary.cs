using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal sealed record TreeContentEntry(long Id,string InternalName,string Name,string Location,string Folder,
    string ModelPath,string MaterialPath,string PreviewPath,string TopPreviewPath,double MatureHeight,JsonObject Data)
{
    internal string Reference=>InternalName+"_"+Id.ToString(CultureInfo.InvariantCulture);
    internal bool IsNative=>Location.Equals("native",StringComparison.OrdinalIgnoreCase);
}
internal sealed record TreeContentFamily(string Key,string Name,IReadOnlyList<TreeContentEntry> Variants);
internal sealed class TreeContentDraft
{
    internal TreeContentEntry? Existing {get;init;}
    internal TreeContentEntry? Template {get;init;}
    internal JsonObject Data {get;init;}=new();
    internal byte[] OriginalCatalogue {get;init;}=[];
    internal Dictionary<string,byte[]> OriginalAssets {get;}=new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string,string> Assets {get;}=new(StringComparer.OrdinalIgnoreCase);
    internal bool AssetsChanged {get;set;}
    internal HashSet<string> EditedMaterials {get;}=new(StringComparer.Ordinal);
    internal byte[]? GeneratedPreview {get;set;}
    internal bool IsNew=>Existing==null;
    internal string Name {get=>Data["name"]?.GetValue<string>()??"";set=>Data["name"]=value;}
    internal bool Seasonal {get=>Data["seasons"]?["seasons"]?.GetValue<bool>()??false;set{if(Data["seasons"] is not JsonObject)Data["seasons"]=new JsonObject();Data["seasons"]!["seasons"]=value;}}
}

// Tree identities and paths follow Core's tree_types_composer contract, rather
// than the infrastructure catalogues' asset_directory/source convention.
internal sealed class TreeContentLibrary
{
    readonly string root,media,catalogue,cache;
    internal string RuntimeRoot {get;}
    static readonly UTF8Encoding Utf8=new(false,true);
    static readonly Regex Texture=new(@"(?im)^(?<indent>[ \t]*)(?<token>\$TEXTURE(?:_NOMIP_MTL|_MTL_NOMIP|_NOMIP|_MTL)?)(?<slot>[ \t]+\d+[ \t]+)(?<path>""[^""\r\n]+""|[^\s;#]+)",RegexOptions.CultureInvariant);
    internal TreeContentLibrary(string runtimeRoot)
    {
        string runtime=Path.GetFullPath(runtimeRoot);
        RuntimeRoot=runtime;
        root=Configuration.Within(runtime,"vfx/core/trees");catalogue=Configuration.Within(root,"trees.json");
        cache=Configuration.Within(runtime,"cache/core/trees");
        media=Path.Combine(Path.GetDirectoryName(runtime)!,"media_soviet");
    }
    internal IReadOnlyList<TreeContentEntry> Load(bool includeBushes=false)
    {
        var document=Parse(Read());ValidateIdentities(Items(document));
        return Items(document).OfType<JsonObject>().Where(n=>Text(n,"type")=="tree"||includeBushes&&Text(n,"type")=="bush").Select(Entry).ToArray();
    }
    internal TreeContentEntry? Resolve(string reference)=>Load().FirstOrDefault(e=>e.InternalName==reference||e.Reference==reference);
    internal IReadOnlyList<TreeContentFamily> Families()=>Load().GroupBy(FamilyKey).Select(g=>new TreeContentFamily(g.Key,FamilyName(g.Key,g.First().Name),g.ToArray())).ToArray();
    static string FamilyKey(TreeContentEntry e)
    {
        if(!e.IsNative)return e.Reference;
        return e.InternalName switch {
            "afghan_leaved1a" or "afghan_leaved2a" or "afghan_leaved1b" or "afghan_leaved2b"=>"afghan_broadleaf",
            "pine1" or "pine2" or "pine3" or "pine4"=>"pine",
            "afghan_pine1" or "afghan_pine2"=>"afghan_pine",
            "bananapalm1" or "bananapalm2"=>"banana_palm",
            "cocoapalm1" or "cocoapalm2"=>"cocoa_palm",
            "jungletree1" or "jungletree2"=>"jungle_tree",
            "oldpine1" or "oldpine2" or "oldpine3"=>"old_pine",
            "palma1" or "palma2a" or "palma2b"=>"palm",
            _=>e.Reference
        };
    }
    static string FamilyName(string key,string fallback)=>key switch {
        "afghan_broadleaf"=>"Afghan broadleaf","pine"=>"Pine","afghan_pine"=>"Afghan pine","banana_palm"=>"Banana palm",
        "cocoa_palm"=>"Cocoa palm","jungle_tree"=>"Jungle tree","old_pine"=>"Old pine","palm"=>"Palm",_=>fallback};
    TreeContentEntry Entry(JsonObject data)
    {
        long id=data["id"]!.GetValue<long>();string name=Text(data,"internal_name"),location=Text(data,"location").ToLowerInvariant();
        if(location is not ("native" or "local"))throw new IOException("Tree location must be native or local.");
        string folder=Configuration.Within(root,name+"_"+id);
        string Asset(string key)=>ResolveAsset(data,key,folder,location);
        string preview=data["preview"] is JsonValue p&&!string.IsNullOrWhiteSpace(p.GetValue<string>())?Configuration.Within(root,p.GetValue<string>()):"";
        string top=data["preview_top"] is JsonValue t&&!string.IsNullOrWhiteSpace(t.GetValue<string>())?Configuration.Within(root,t.GetValue<string>()):"";
        double height=data["mature_height_m"] is {} heightNode?Number(heightNode,"mature_height_m"):0;
        return new(id,name,Text(data,"name"),location,folder,Asset("model"),Asset("material"),preview,top,height,(JsonObject)data.DeepClone());
    }
    string ResolveAsset(JsonObject owner,string key,string folder,string location)
    {
        string relative=Text(owner,key);
        if(location=="local"&&Path.GetFileName(relative)!=relative)throw new IOException("Local tree assets must be filenames: "+relative);
        return Configuration.Within(location=="native"?media:folder,relative);
    }
    internal TreeContentDraft Edit(TreeContentEntry entry)=>Draft(entry,!entry.IsNative);
    internal TreeContentDraft EditShared(TreeContentEntry entry)=>Draft(entry,true);
    internal TreeContentDraft CopyDraft(TreeContentEntry entry)=>NewDraft(entry);
    internal TreeContentDraft NewDraft(TreeContentEntry? template=null)
    {
        if(template!=null){var copy=Draft(template,false);copy.Name=template.Name+" copy";return copy;}
        return new(){OriginalCatalogue=Read(),Data=new JsonObject{
            ["name"]="",["source"]="Custom",["type"]="tree",["location"]="local",["model"]="",["material"]="",
            ["seasons"]=new JsonObject{["seasons"]=false},["scale"]=new JsonArray(.85,1.2),["mature_height_m"]=10,
            ["color"]=new JsonArray(.95,1.15),["billboard_distance"]=200,["clip_offset_high"]=.25,["clip_offset_billboard"]=.7,
            ["clip_offset_shot_diff"]=.42,["clip_offset_shot_bump"]=.42,["optimization_clip_x"]=1,["optimization_clip_y"]=1,
            ["billboard_variations"]=1,["color_variation"]=new JsonArray(1,1,1),["wind_factor"]=.85}};
    }
    TreeContentDraft Draft(TreeContentEntry entry,bool edit)
    {
        byte[] snapshot=Read();var entries=Items(Parse(snapshot));ValidateIdentities(entries);
        var current=entries.OfType<JsonObject>().SingleOrDefault(n=>n["id"]!.GetValue<long>()==entry.Id);
        if(current==null||!JsonNode.DeepEquals(current,entry.Data))throw new IOException("Tree catalogue changed. Refresh before editing.");
        var draft=new TreeContentDraft{Existing=edit?entry:null,Template=entry,OriginalCatalogue=snapshot,Data=(JsonObject)entry.Data.DeepClone()};
        if(!edit)CatalogueIdentity.ApplyAssetMetadata(draft.Data,null);
        draft.Assets["model"]=entry.ModelPath;draft.Assets["material"]=entry.MaterialPath;
        if(entry.PreviewPath.Length>0)draft.Assets["preview"]=entry.PreviewPath;
        if(entry.TopPreviewPath.Length>0)draft.Assets["preview_top"]=entry.TopPreviewPath;
        foreach(string key in new[]{"material_fall","material_winter"})if(draft.Data["seasons"]?[key] is JsonValue)draft.Assets[key]=ResolveAsset(draft.Data["seasons"]!.AsObject(),key,entry.Folder,entry.Location);
        CaptureAssets(draft);
        string billboardFolder=entry.IsNative?Path.Combine(media,"trees"):entry.Folder;
        if(Directory.Exists(billboardFolder))foreach(string path in Directory.EnumerateFiles(billboardFolder,"*.dds"))
            if(IsBillboard(Path.GetFileName(path),entry.InternalName))Capture(draft,path);
        return draft;
    }
    internal void ImportAsset(TreeContentDraft draft,string key,string path)
    {
        if(key is not ("model" or "material" or "material_fall" or "material_winter" or "preview" or "preview_top"))throw new IOException("Unknown tree asset role.");
        string extension=Path.GetExtension(path).ToLowerInvariant();
        if((key=="model"&&extension!=".nmf")||(key.StartsWith("material",StringComparison.Ordinal)&&extension!=".mtl")||(key.StartsWith("preview",StringComparison.Ordinal)&&extension is not (".png" or ".dds")))throw new IOException("Choose the correct asset file type.");
        string file=Path.GetFullPath(path);Capture(draft,file);
        if(key.StartsWith("material",StringComparison.Ordinal))CaptureMaterial(draft,file);
        draft.Assets[key]=file;draft.AssetsChanged=true;
        if(key=="preview")draft.GeneratedPreview=null;
    }
    internal void ImportModelPair(TreeContentDraft draft,string model,string material,string materialRole)
    {
        var selection=new TreeContentDraft();
        ImportAsset(selection,"model",model);
        ImportAsset(selection,materialRole,material);
        foreach(var asset in selection.OriginalAssets)draft.OriginalAssets.TryAdd(asset.Key,asset.Value);
        foreach(var asset in selection.Assets)draft.Assets[asset.Key]=asset.Value;
        draft.AssetsChanged=true;
    }

    internal void ImportSeasonMaterial(TreeContentDraft draft,string role,string materialPath)
    {
        string season=role switch
        {
            "material"=>"Grow",
            "material_fall" when draft.Seasonal=>"Fall",
            "material_winter" when draft.Seasonal=>"Winter",
            _=>throw new IOException("Choose an active tree season.")
        };
        if(!draft.Assets.TryGetValue("model",out var model) || !draft.Assets.ContainsKey(role))
            throw new IOException("Choose this season's model and material first.");
        var selection=new TreeContentDraft();
        ImportAsset(selection,role,materialPath);
        string path=selection.Assets[role];
        ValidateMaterial(selection,path,season,RequiredModelSlots(draft,model));
        foreach(var asset in selection.OriginalAssets)draft.OriginalAssets.TryAdd(asset.Key,asset.Value);
        draft.Assets[role]=path;
        draft.EditedMaterials.Add(role);
    }

    void CaptureAssets(TreeContentDraft draft)
    {
        foreach(var pair in draft.Assets){Capture(draft,pair.Value);if(pair.Key.StartsWith("material",StringComparison.Ordinal))CaptureMaterial(draft,pair.Value);}
    }
    void Capture(TreeContentDraft draft,string path)
    {
        if(draft.OriginalAssets.ContainsKey(path))return;
        path=Configuration.Within(Path.GetDirectoryName(path)!,Path.GetFileName(path));
        var info=new FileInfo(path);if(!info.Exists||info.Length==0||info.Length>64*1024*1024)throw new IOException("Missing or oversized tree asset: "+path);
        draft.OriginalAssets[path]=File.ReadAllBytes(path);
    }
    void CaptureMaterial(TreeContentDraft draft,string path)
    {
        string text=ActiveMaterial(draft,path);
        var matches=Texture.Matches(text);if(matches.Count==0)throw new IOException("Tree material has no textures: "+path);
        foreach(Match match in matches)Capture(draft,TexturePath(path,match));
    }
    internal static string ActiveMaterial(TreeContentDraft draft,string path) =>
        MaterialBody(Utf8.GetString(draft.OriginalAssets[path]),path);
    // The native material loader stops at the first $END. The existing managed
    // reader is line based and also accepts blocks after $END, so bound its input
    // and reject unsupported token forms before capturing or rewriting assets.
    static string MaterialBody(string text,string source)
    {
        int offset=0;bool material=false;var slots=new HashSet<int>();
        void Finish(){if(material&&!slots.Contains(0))throw new IOException("Every tree submaterial needs a diffuse texture in slot 0: "+source);}
        foreach(string raw in text.Split('\n')){
            string line=raw.TrimStart('\uFEFF').Trim();bool quoted=false;int directiveCount=0;
            for(int i=0;i<line.Length;i++){
                if(line[i]=='"')quoted=!quoted;
                if(quoted)continue;
                if(line[i] is '#' or ';'||(line[i]=='/'&&i+1<line.Length&&line[i+1]=='/')){line=line[..i].TrimEnd();break;}
                if(line[i]=='$')directiveCount++;
            }
            if(quoted)throw new IOException("Unterminated material quote: "+source);
            if(directiveCount>1||(directiveCount==1&&!line.StartsWith('$')))throw new IOException("Put each tree material directive on its own line: "+source);
            var parts=line.Split((char[]?)null,2,StringSplitOptions.RemoveEmptyEntries);
            string token=parts.Length==0?"":parts[0].ToUpperInvariant();
            if(token=="$END"){
                if(parts.Length!=1)throw new IOException("Invalid material end directive: "+source);
                Finish();return text[..Math.Min(text.Length,offset+raw.Length+1)];
            }
            if(token=="$SUBMATERIAL"){
                Finish();material=true;slots.Clear();
                if(parts.Length!=2||string.IsNullOrWhiteSpace(parts[1].Trim('"')))throw new IOException("Missing tree submaterial name: "+source);
            }else if(token.StartsWith("$TEXTURE",StringComparison.Ordinal)){
                if(token is not ("$TEXTURE" or "$TEXTURE_MTL" or "$TEXTURE_NOMIP" or "$TEXTURE_NOMIP_MTL" or "$TEXTURE_MTL_NOMIP"))throw new IOException("Unsupported tree texture directive: "+token);
                Match match=Texture.Match(line);
                if(!material||!match.Success||match.Index!=0||match.Length!=line.Length||!int.TryParse(match.Groups["slot"].Value.Trim(),out int slot)||slot<0||!slots.Add(slot))throw new IOException("Invalid or duplicate tree material texture slot: "+source);
            }
            offset+=raw.Length+1;
        }
        Finish();return text;
    }
    string TexturePath(string material,Match match)=>Configuration.Within(match.Groups["token"].Value.Contains("MTL",StringComparison.OrdinalIgnoreCase)?Path.GetDirectoryName(material)!:media,match.Groups["path"].Value.Trim('"'));
    static void CheckAssets(TreeContentDraft draft)
    {
        foreach(var pair in draft.OriginalAssets)if(!File.Exists(pair.Key)||!File.ReadAllBytes(pair.Key).AsSpan().SequenceEqual(pair.Value))throw new IOException("Tree asset changed outside the editor. Reopen before saving: "+pair.Key);
    }
    internal TreeContentEntry Save(TreeContentDraft draft)
    {
        using var writer=CatalogueIdentity.OpenWriter(root);
        Check(draft);CheckAssets(draft);Validate(draft);
        var document=Parse(draft.OriginalCatalogue);var items=Items(document);ValidateIdentities(items);
        var data=(JsonObject)draft.Data.DeepClone();string? createdFolder=null,stageFolder=null;var createdFiles=new List<string>();
        CatalogueIdentity.ApplyAssetMetadata(data,draft.Existing?.Data);
        var retiredBillboards=new List<(string Path,string Backup)>();bool committed=false;
        bool appearanceChanged=AppearanceChanged(draft);
        bool assetsChanged=draft.AssetsChanged||draft.EditedMaterials.Count>0;
        string folder;
        if(draft.Existing is {} existing){
            foreach(string key in new[]{"id","internal_name","location","type"})data[key]=existing.Data[key]?.DeepClone();
            folder=existing.Folder;
            // Shared edits retain the catalogue identity. Imported assets become
            // local inputs for that identity without replacing native media files.
            if(existing.IsNative&&assetsChanged)data["location"]="local";
        }else{
            if(items.Count>=256)throw new IOException("C3D supports at most 256 tree and bush types in one catalogue.");
            long id=items.OfType<JsonObject>().Select(n=>n["id"]!.GetValue<long>()).DefaultIfEmpty().Max()+1;
            if(id>999999)throw new IOException("Tree catalogue identifiers are exhausted.");
            string stem=CatalogueIdentity.NameSegment(draft.Name);if(stem.Length>24)stem=stem[..24];
            var names=items.OfType<JsonObject>().Select(n=>Text(n,"internal_name")).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string internalName=stem;for(int i=2;names.Contains(internalName);i++)internalName=stem+"_"+i.ToString(CultureInfo.InvariantCulture);
            data["id"]=id;data["internal_name"]=internalName;data["location"]="local";data["type"]="tree";
            folder=Configuration.Within(root,internalName+"_"+id);
            if(Directory.Exists(folder)||File.Exists(folder))throw new IOException("The new tree asset directory already exists. Reopen before saving.");
        }
        if(!draft.IsNew&&!assetsChanged&&draft.GeneratedPreview==null&&JsonNode.DeepEquals(draft.Existing!.Data,data))return draft.Existing;
        try{
            if(draft.IsNew||assetsChanged){
                // Publish all independent files before the catalogue reference; imported
                // files receive fresh names so a failed save never overwrites live assets.
                string suffix=draft.IsNew?"":"_"+Guid.NewGuid().ToString("N")[..8];
                var files=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
                var mapped=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                // Native trees pull prepared billboards from media_soviet/trees. Their
                // first appearance edit must localize the type so C3D regenerates them.
                bool packAll=draft.IsNew||draft.AssetsChanged||draft.Existing!.IsNative;
                string Add(string source,byte[]? bytes=null){
                    if(mapped.TryGetValue(source,out string? known))return known;
                    string stem=Path.GetFileNameWithoutExtension(source),ext=Path.GetExtension(source),name=stem+suffix+ext;
                    for(int i=2;files.ContainsKey(name);i++)name=stem+suffix+"_"+i+ext;
                    string enginePath=Path.GetRelativePath(media,Path.Combine(folder,name)).Replace('\\','/');
                    if(enginePath.Length>=127||enginePath.Any(c=>c<33||c>126))throw new IOException("Tree asset name is too long or contains characters C3D cannot read: "+name);
                    files.Add(name,bytes??draft.OriginalAssets[source]);mapped[source]=name;return name;
                }
                string Material(string source,string role){
                    if(mapped.TryGetValue(source,out string? known))return known;
                    string text=Utf8.GetString(draft.OriginalAssets[source]);
                    string body=MaterialBody(text,source);
                    string Localize(Match m)=>m.Groups["indent"].Value+(m.Groups["token"].Value.Contains("NOMIP",StringComparison.OrdinalIgnoreCase)?"$TEXTURE_NOMIP_MTL":"$TEXTURE_MTL")+m.Groups["slot"].Value+Add(TexturePath(source,m));
                    string packed=packAll ? Texture.Replace(body,Localize) : PackEditedMaterial(draft,role,source,body,Localize);
                    return Add(source,Utf8.GetBytes(packed+text[body.Length..]));
                }
                if(packAll)data["model"]=Add(draft.Assets["model"]);
                foreach(string key in new[]{"material","material_fall","material_winter"}){
                    if((!packAll&&!draft.EditedMaterials.Contains(key))||!draft.Assets.TryGetValue(key,out string? materialPath))continue;
                    var owner=key=="material"?data:data["seasons"]!.AsObject();
                    owner[key]=Material(materialPath,key);
                }
                if(draft.IsNew||draft.AssetsChanged){
                    if(draft.GeneratedPreview==null&&draft.Assets.TryGetValue("preview",out string? preview))data["preview"]=Path.GetFileName(folder)+"/"+Add(preview);
                    if(draft.Assets.TryGetValue("preview_top",out string? top))data["preview_top"]=Path.GetFileName(folder)+"/"+Add(top);
                }
                if((draft.IsNew||draft.Existing?.IsNative==true)&&draft.Template is {} template)foreach(var asset in draft.OriginalAssets){
                    string filename=Path.GetFileName(asset.Key);
                    if(IsBillboard(filename,template.InternalName)&&(!appearanceChanged||!IsGeneratedBillboard(filename,template.InternalName))){
                        string output=Text(data,"internal_name")+filename[template.InternalName.Length..];
                        if(draft.IsNew||!File.Exists(Configuration.Within(folder,output)))files.TryAdd(output,asset.Value);
                    }
                }
                string destination=folder;
                if(draft.IsNew){stageFolder=Configuration.Within(root,".tree-stage-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(stageFolder);destination=stageFolder;}
                else if(!Directory.Exists(folder)){Directory.CreateDirectory(folder);createdFolder=folder;}
                foreach(var file in files){string target=Configuration.Within(destination,file.Key);using var stream=new FileStream(target,FileMode.CreateNew,FileAccess.Write);createdFiles.Add(target);stream.Write(file.Value);}
                if(stageFolder!=null){
                    Check(draft);CheckAssets(draft);
                    Directory.Move(stageFolder,folder);createdFolder=folder;stageFolder=null;
                    createdFiles=createdFiles.Select(p=>Path.Combine(folder,Path.GetFileName(p))).ToList();
                }
            }
            if(draft.GeneratedPreview is {} generated){
                // Publish a new front image atomically with the catalogue reference. A
                // preview-only edit keeps native model paths, top views and billboards.
                if(!Directory.Exists(folder)){Directory.CreateDirectory(folder);createdFolder=folder;}
                string filename="preview_"+Guid.NewGuid().ToString("N")[..12]+".png";
                string path=Configuration.Within(folder,filename);
                using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write)){createdFiles.Add(path);stream.Write(generated);}
                data["preview"]=Path.GetFileName(folder)+"/"+filename;
            }
            string[] obsolete=draft.Existing is {} owned&&appearanceChanged?GeneratedBillboards(owned).ToArray():[];
            if(!draft.AssetsChanged&&obsolete.Length>0){
                var dependencies=new HashSet<string>(StringComparer.OrdinalIgnoreCase){draft.Assets["model"]};
                foreach(string material in draft.Assets.Where(p=>p.Key.StartsWith("material",StringComparison.Ordinal)).Select(p=>p.Value))
                    foreach(Match match in Texture.Matches(ActiveMaterial(draft,material)))dependencies.Add(TexturePath(material,match));
                if(obsolete.Any(dependencies.Contains))throw new IOException("A tree texture uses a generated billboard filename. Import it under a different filename before changing billboard settings.");
                // If a preview explicitly aliases a derived billboard, retain the
                // editable image under a distinct name before retiring that output.
                foreach(string role in new[]{"preview","preview_top"})if(draft.Assets.TryGetValue(role,out string? preview)&&obsolete.Contains(preview,StringComparer.OrdinalIgnoreCase)){
                    string target=Configuration.Within(folder,role+"_"+Guid.NewGuid().ToString("N")+Path.GetExtension(preview));
                    using(var stream=new FileStream(target,FileMode.CreateNew,FileAccess.Write)){createdFiles.Add(target);stream.Write(draft.OriginalAssets[preview]);}
                    data[role]=Path.GetFileName(folder)+"/"+Path.GetFileName(target);
                }
            }
            if(draft.Existing is {} old){int index=Enumerable.Range(0,items.Count).Single(i=>items[i]!["id"]!.GetValue<long>()==old.Id);items[index]=data;}else items.Add(data);
            TreeContentEntry saved=Entry(data);byte[] encoded=Encode(document,draft.OriginalCatalogue);
            Check(draft);CheckAssets(draft);
            // Core copies ready-made outputs from the owned folder into its shared
            // cache by internal_name. Retire both before publishing changed inputs,
            // with same-directory rollback names that Core cannot mistake for DDS.
            foreach(string path in obsolete){
                string backup=Configuration.Within(Path.GetDirectoryName(path)!,Path.GetFileName(path)+".tree-stale-"+Guid.NewGuid().ToString("N"));
                File.Move(path,backup);retiredBillboards.Add((path,backup));
            }
            Check(draft);Configuration.SaveAtomicBytes(catalogue,encoded);committed=true;
            return saved;
        }catch(Exception failure){
            var rollbackErrors=new List<Exception>();
            void Restore(Action action){try{action();}catch(Exception error)when(error is IOException or UnauthorizedAccessException){rollbackErrors.Add(error);}}
            foreach(var retired in retiredBillboards.AsEnumerable().Reverse())Restore(()=>{if(File.Exists(retired.Backup))File.Move(retired.Backup,retired.Path);});
            foreach(string path in createdFiles)Restore(()=>{if(File.Exists(path))File.Delete(path);});
            Restore(()=>{if(createdFolder!=null&&Directory.Exists(createdFolder)&&!Directory.EnumerateFileSystemEntries(createdFolder).Any())Directory.Delete(createdFolder);});
            Restore(()=>{if(stageFolder!=null&&Directory.Exists(stageFolder)&&!Directory.EnumerateFileSystemEntries(stageFolder).Any())Directory.Delete(stageFolder);});
            if(rollbackErrors.Count>0)throw new IOException("Tree save failed and some files could not be restored. Preserve the .tree-stale backups and reopen the editor.",new AggregateException(new[]{failure}.Concat(rollbackErrors)));
            throw;
        }finally{
            if(committed)foreach(var retired in retiredBillboards){
                // A cleanup failure leaves an inert backup, never a stale engine
                // filename or a falsely reported failure after catalogue commit.
                try{File.Delete(retired.Backup);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
    string PackEditedMaterial(TreeContentDraft draft,string role,string source,string body,MatchEvaluator localize)
    {
        var existing=draft.Existing!;
        var owner=role=="material"?existing.Data:existing.Data["seasons"]!.AsObject();
        string original=ResolveAsset(owner,role,existing.Folder,existing.Location);
        var blocks=CatalogueMaterialBlocks.Read(ActiveMaterial(draft,original));
        return CatalogueMaterialBlocks.Map(body,(name,block)=>
        {
            if(!blocks.TryGetValue(name,out string? before))return Texture.Replace(block,localize);
            var slots=Texture.Matches(before).ToDictionary(m=>m.Groups["slot"].Value.Trim());
            return Texture.Replace(block,line=>
            {
                if(slots.TryGetValue(line.Groups["slot"].Value.Trim(),out var prior))
                {
                    // The importer stages every DDS. Keep an unedited binding's authored
                    // token and path, including a media-relative texture shared elsewhere.
                    string path=TexturePath(original,prior);
                    if(!IsGeneratedBillboard(Path.GetFileName(path),existing.InternalName) &&
                        draft.OriginalAssets[path].AsSpan().SequenceEqual(draft.OriginalAssets[TexturePath(source,line)]))
                        return prior.Value;
                }
                return localize(line);
            });
        });
    }

    bool AppearanceChanged(TreeContentDraft draft)
    {
        if(draft.Template is not {} source)return true;
        if(!draft.Assets["model"].Equals(source.ModelPath,StringComparison.OrdinalIgnoreCase)||!draft.Assets["material"].Equals(source.MaterialPath,StringComparison.OrdinalIgnoreCase))return true;
        foreach(string key in new[]{"billboard_variations","clip_offset_shot_diff","clip_offset_shot_bump"})if(!JsonNode.DeepEquals(draft.Data[key],source.Data[key]))return true;
        bool seasons=source.Data["seasons"]?["seasons"]?.GetValue<bool>()??false;
        if(draft.Seasonal!=seasons)return true;
        if(draft.Seasonal)foreach(string key in new[]{"material_fall","material_winter"})
            if(!draft.Assets[key].Equals(ResolveAsset(source.Data["seasons"]!.AsObject(),key,source.Folder,source.Location),StringComparison.OrdinalIgnoreCase))return true;
        return false;
    }
    IEnumerable<string> GeneratedBillboards(TreeContentEntry entry)
    {
        foreach(string folder in new[]{entry.Folder,cache})if(Directory.Exists(folder))
            foreach(string path in Directory.EnumerateFiles(folder,"*.dds"))
                // _light is an authored fallback input; _top is an authored view.
                if(IsGeneratedBillboard(Path.GetFileName(path),entry.InternalName))
                    yield return Configuration.Within(folder,Path.GetFileName(path));
    }
    void Validate(TreeContentDraft draft)
    {
        if(string.IsNullOrWhiteSpace(draft.Name))throw new IOException("Enter a tree name.");
        var issues=RequiredAssetIssues(draft);
        if(issues.Count>0)throw new IOException(issues.Values.First());
        // Dormant authored materials may also be copied into a new local folder.
        if(!draft.Seasonal)foreach(string key in new[]{"material_fall","material_winter"})
            if(draft.Assets.TryGetValue(key,out var path))
                ValidateTreeTextures(draft,path,ActiveMaterial(draft,path));
        ValidateRenderingValues(draft.Data);
    }
    internal Dictionary<string,string> RequiredAssetIssues(TreeContentDraft draft)
    {
        var issues=new Dictionary<string,string>();
        int requiredSlots=0;
        if(!draft.Assets.TryGetValue("model",out string? modelPath))issues["model"]="Choose a tree model.";
        else try{requiredSlots=RequiredModelSlots(draft,modelPath);}
        catch(Exception e)when(e is IOException or InvalidDataException or ArgumentException){issues["model"]=e.Message;}
        foreach(var (role,season) in new[]{("material","Grow"),("material_fall","Fall"),("material_winter","Winter")}){
            if(!draft.Seasonal&&role!="material")continue;
            if(!draft.Assets.TryGetValue(role,out string? path)){issues[role]="Choose the "+season+" material.";continue;}
            try{ValidateMaterial(draft,path,season,requiredSlots);}
            catch(Exception e)when(e is IOException or InvalidDataException or ArgumentException){issues[role]=e.Message;}
        }
        return issues;
    }
    static int RequiredModelSlots(TreeContentDraft draft,string path)
    {
        var model=NmfReader.Read(draft.OriginalAssets[path],path);var extent=model.Bounds.Extent;
        if(model.Bounds.IsEmpty||!float.IsFinite(extent.X)||!float.IsFinite(extent.Y)||!float.IsFinite(extent.Z)||extent.Y<=0||(extent.X<=0&&extent.Z<=0)||!model.Meshes.Any(m=>m.Indices.Length>=3))
            throw new IOException("The tree model must contain triangles with finite, nonzero dimensions.");
        int required=model.Meshes.SelectMany(m=>m.Ranges).Select(r=>r.MaterialIndex+1).DefaultIfEmpty(0).Max();
        if(required>model.MaterialNames.Count)throw new IOException("The tree model references a material outside its NMF material table.");
        return required;
    }
    void ValidateMaterial(TreeContentDraft draft,string path,string season,int requiredSlots)
    {
        string body=ActiveMaterial(draft,path);
        var materials=MtlMaterials.Parse(body.TrimStart('\uFEFF').Replace("$TEXTURE_MTL_NOMIP","$TEXTURE_NOMIP_MTL",StringComparison.OrdinalIgnoreCase));
        if(materials.Count==0||materials.Count<requiredSlots||materials.Any(m=>string.IsNullOrWhiteSpace(m.DiffuseTexture))||materials.Select(m=>m.Name.Trim('"')).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=materials.Count)
            throw new IOException("The "+season+" material needs a named submaterial and diffuse texture for each model slot.");
        ValidateTreeTextures(draft,path,body);
    }
    void ValidateTreeTextures(TreeContentDraft draft,string path,string body)
    {
        foreach(Match match in Texture.Matches(body)){
            string texture=TexturePath(path,match);
            ValidateTexture(draft.OriginalAssets[texture],texture);
        }
    }
    internal static void ValidateRenderingValues(JsonObject data)
    {
        foreach(string key in new[]{"mature_height_m","billboard_distance","wind_factor","clip_offset_high","clip_offset_billboard",
            "clip_offset_shot_diff","clip_offset_shot_bump","optimization_clip_x","optimization_clip_y","scale","color","color_variation","billboard_variations"})
            ValidateRenderingValue(data,key);
    }
    internal static void ValidateRenderingValue(JsonObject data,string key)
    {
        if(key is "scale" or "color" or "color_variation"){
            int count=key=="color_variation"?3:2;
            var a=data[key] as JsonArray??throw new IOException("Missing or invalid "+key);if(a.Count!=count)throw new IOException("Invalid "+key);
            foreach(var n in a)if(Number(n,key)<0)throw new IOException(key+" must not be negative.");
            if(count==2&&Number(a[0],key)>Number(a[1],key))throw new IOException(key+" minimum must not exceed maximum.");
            return;
        }
        // Signed native clip and optimization parameters only require a finite number.
        double value=Number(data[key],key);
        if(key is "mature_height_m" or "billboard_distance" or "wind_factor" && value<0)throw new IOException(key+" must not be negative.");
        if(key=="billboard_variations"&&(value<1||value>5||value!=Math.Truncate(value)))throw new IOException("Billboard variations must be an integer from 1 to 5.");
    }
    static void ValidateTexture(byte[] bytes,string path)
    {
        if(!Path.GetExtension(path).Equals(".dds",StringComparison.OrdinalIgnoreCase))throw new IOException("Tree material textures must be DDS files: "+path);
        ModelTextureImport.ValidateDds(bytes,path,checkAspect:false);
    }
    void Check(TreeContentDraft draft){if(!Read().AsSpan().SequenceEqual(draft.OriginalCatalogue))throw new IOException("Tree catalogue changed outside the editor. Reopen before saving.");}
    byte[] Read(){var info=new FileInfo(catalogue);if(!info.Exists||info.Length>1024*1024)throw new IOException("Missing or oversized tree catalogue: "+catalogue);return File.ReadAllBytes(Configuration.Within(root,"trees.json"));}
    static JsonObject Parse(byte[] bytes)=>JsonNode.Parse(Utf8.GetString(bytes).TrimStart('\uFEFF'))?.AsObject()??throw new IOException("Invalid tree catalogue.");
    static JsonArray Items(JsonObject doc)=>doc["trees"]?.AsArray()??throw new IOException("Missing trees array.");
    static string Text(JsonObject node,string key)=>node[key]?.GetValue<string>()??throw new IOException("Missing tree "+key+".");
    internal static double Number(JsonNode? value,string key)
    {
        if(value==null||value.GetValueKind()!=JsonValueKind.Number||!double.TryParse(value.ToJsonString(),NumberStyles.Float,CultureInfo.InvariantCulture,out double result)||!double.IsFinite(result))throw new IOException(key+" must be a finite number.");
        return result;
    }
    static bool IsBillboard(string filename,string name)=>Regex.IsMatch(filename,"^"+Regex.Escape(name)+@"_(diffuse|alpha|bump|light|top)[0-9]*(_fall|_winter)?\.dds$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static bool IsGeneratedBillboard(string filename,string name)=>Regex.IsMatch(filename,"^"+Regex.Escape(name)+@"_(diffuse|alpha|bump)[0-9]*(_fall|_winter)?\.dds$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static void ValidateIdentities(JsonArray entries)
    {
        var ids=new HashSet<long>();var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in entries.OfType<JsonObject>()){
            long id=item["id"]?.GetValue<long>()??-1;string name=Text(item,"internal_name");
            if(id<0||id>999999||!ids.Add(id)||!Regex.IsMatch(name,@"^[A-Za-z0-9_-]{1,31}$")||!names.Add(name))throw new IOException("Invalid or duplicate tree identity.");
        }
        if(entries.Any(n=>n is not JsonObject))throw new IOException("Invalid tree catalogue entry.");
    }
    static byte[] Encode(JsonObject document,byte[] original)
    {
        string newline=Utf8.GetString(original).Contains("\r\n",StringComparison.Ordinal)?"\r\n":"\n";
        string text=document.ToJsonString(new JsonSerializerOptions(JsonSerializerOptions.Default){WriteIndented=true}).Replace("\r\n","\n").Replace("\n",newline)+newline;
        byte[] bytes=Utf8.GetBytes(text);return original.AsSpan().StartsWith(new byte[]{239,187,191})?new byte[]{239,187,191}.Concat(bytes).ToArray():bytes;
    }
}
