using System.Text.Json;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal sealed partial class SurfaceLibrary
{
    private string CentralPath=>Path.Combine(catalogueRoot,"surfaces.json");
    private static string AssetName(string value)
    {
        if(string.IsNullOrWhiteSpace(value)||Path.IsPathRooted(value)||value.Replace('\\','/').Split('/').Any(p=>p is ".." or "" or ".")||value.Any(char.IsControl))
            throw new InvalidDataException("Surface assets must use relative paths inside their entry directory.");
        return value;
    }
    private static string MaterialName(SurfaceDraft d)=>AssetName(d.MaterialName.Length>0?d.MaterialName:d.Id.Trim()+".mtl");
    private static string DiffuseName(SurfaceDraft d)=>AssetName(d.DiffuseName.Length>0?d.DiffuseName:d.Id.Trim()+".dds");
    private static string SpecName(SurfaceDraft d)=>AssetName(d.SpecularName.Length>0?d.SpecularName:d.Id.Trim()+"_spec.dds");
    private static string BumpName(SurfaceDraft d)=>AssetName(d.BumpName.Length>0?d.BumpName:d.Id.Trim()+"_bump.dds");
    private byte[] ReadCentralBytes()
    {
        if(!File.Exists(CentralPath))throw new IOException("The surface catalogue surfaces.json is not installed.");
        RejectLink(CentralPath);
        if(new FileInfo(CentralPath).Length>MaxJsonBytes)throw new IOException("The surface catalogue exceeds 2 MiB.");
        return File.ReadAllBytes(CentralPath);
    }
    private static JsonObject CentralDocument(byte[] bytes)
    {
        var root=JsonNode.Parse(bytes) as JsonObject??throw new InvalidDataException("Invalid surface catalogue.");
        if(root["surfaces"] is not JsonArray)throw new InvalidDataException("The catalogue needs a surfaces array.");
        return root;
    }
    private string CentralFolder(JsonObject node)
    {
        string relative=(string?)node["asset_directory"]??CatalogueIdentity.Reference(node);
        if(string.IsNullOrWhiteSpace(relative))throw new InvalidDataException("Missing surface asset directory.");
        string folder=Configuration.Within(catalogueRoot,relative);
        if(folder.Equals(catalogueRoot,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("A surface must have its own asset directory.");
        return folder;
    }
    private SurfaceEntry CentralEntry(JsonObject node)
    {
        string id=CatalogueIdentity.Reference(node);
        if(!IsValidId(id))throw new InvalidDataException("Invalid surface identifier: "+id);
        string folder=CentralFolder(node);
        return new(folder,id,(string?)node["name"]??id,Configuration.Within(folder,AssetName((string?)node["preview"]??"preview.png")),node["source"] is JsonValue source?!string.Equals(source.GetValue<string>(),"Native",StringComparison.OrdinalIgnoreCase):node["native"] is JsonValue n&&n.TryGetValue<bool>(out bool native)&&!native)
            {Source=(string?)node["source"]??"Native"};
    }
    private IReadOnlyList<SurfaceEntry> LoadCentral()
    {
        var root=CentralDocument(ReadCentralBytes());
        _=CatalogueIdentity.NextId((JsonArray)root["surfaces"]!);
        var entries=((JsonArray)root["surfaces"]!).Select(n=>CentralEntry(n as JsonObject??throw new InvalidDataException("Invalid surface entry."))).ToArray();
        if(entries.Select(e=>e.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=entries.Length)throw new InvalidDataException("Duplicate surface identifier.");
        return entries.OrderBy(e=>e.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
    private JsonDocument ReadEntry(SurfaceEntry entry)
    {
        var root=CentralDocument(ReadCentralBytes());
        return JsonDocument.Parse(FindCentral(root,entry.Id).ToJsonString());
    }
    private static JsonObject FindCentral(JsonObject root,string id)=>((JsonArray)root["surfaces"]!).OfType<JsonObject>().SingleOrDefault(n=>string.Equals(CatalogueIdentity.Reference(n),id,StringComparison.OrdinalIgnoreCase))??throw new IOException("The surface no longer exists. Reload the catalogue.");
    private void ExclusiveFolder(JsonObject root,SurfaceEntry entry)
    {
        foreach(var other in ((JsonArray)root["surfaces"]!).OfType<JsonObject>())
            if(!string.Equals(CatalogueIdentity.Reference(other),entry.Id,StringComparison.OrdinalIgnoreCase)){
                string a=Path.TrimEndingDirectorySeparator(CentralFolder(other))+Path.DirectorySeparatorChar,b=Path.TrimEndingDirectorySeparator(entry.Folder)+Path.DirectorySeparatorChar;
                if(a.StartsWith(b,StringComparison.OrdinalIgnoreCase)||b.StartsWith(a,StringComparison.OrdinalIgnoreCase))throw new IOException("Surface asset directories must not overlap.");
            }
    }
    private SurfaceDraft EditCentral(SurfaceEntry entry)
    {
        byte[] bytes=ReadCentralBytes();var root=CentralDocument(bytes);var node=FindCentral(root,entry.Id);var current=CentralEntry(node);
        if(!current.Folder.Equals(entry.Folder,StringComparison.OrdinalIgnoreCase))throw new IOException("Surface changed outside the editor. Reload it.");
        ExclusiveFolder(root,current);
        using var doc=JsonDocument.Parse(node.ToJsonString());
        var d=new SurfaceDraft{Id=current.Id,Name=current.Name,Source=current.Source,Existing=current,OriginalCatalogue=bytes,OriginalEntry=System.Text.Encoding.UTF8.GetBytes(node.ToJsonString()),
            RenderChannel=Int(doc.RootElement,"render_channel",2),Phases=ReadPhases(doc.RootElement),OriginalFiles=Snapshot(current.Folder),
            MaterialName=AssetName((string?)node["material"]??current.Id+".mtl"),DiffuseName=AssetName((string?)node["diffuse"]??current.Id+".dds"),SpecularName=AssetName((string?)node["spec"]??current.Id+"_spec.dds"),BumpName=AssetName((string?)node["bump"]??current.Id+"_bump.dds"),PreviewName=AssetName((string?)node["preview"]??"preview.png")};
        d.MaterialTemplate=Utf8NoBom.GetBytes(CatalogueMaterial.Read(node,current.Folder));
        ReadMaterial(d,current.Folder);
        // Texture paths are owned by this catalogue entry; appearance is read from its MTL.
        d.DiffusePath=Configuration.Within(current.Folder,d.DiffuseName);
        d.SpecularPath=Configuration.Within(current.Folder,d.SpecularName);
        d.BumpPath=Configuration.Within(current.Folder,d.BumpName);
        if(ReadTextureFile(d.DiffusePath,out var originalTexture,out _)==null)
            DescribeDds(originalTexture,out d.OriginalTextureWidth,out d.OriginalTextureHeight,out _);
        if(node["blueprint"] is JsonValue blueprint){d.BlueprintName=AssetName(blueprint.GetValue<string>());d.BlueprintPath=Configuration.Within(current.Folder,d.BlueprintName);}
        d.OriginalAppearance=AppearanceSnapshot(d);
        if(File.Exists(current.PreviewPath))d.OriginalPreview=File.ReadAllBytes(current.PreviewPath);
        return d;
    }
    private static SurfaceDraft AppearanceSnapshot(SurfaceDraft d)=>new(){
        DiffusePath=d.DiffusePath,SpecularPath=d.SpecularPath,BumpPath=d.BumpPath,
        DiffuseColor=d.DiffuseColor.ToArray(),SpecularColor=d.SpecularColor.ToArray(),AmbientColor=d.AmbientColor.ToArray(),
        DiffuseStrength=d.DiffuseStrength,SpecularStrength=d.SpecularStrength,AmbientStrength=d.AmbientStrength,SpecularPower=d.SpecularPower
    };
    internal static byte[] SavedPreview(SurfaceDraft d)
    {
        var old=d.OriginalAppearance;
        bool sameTextures=old!=null&&string.Equals(old.DiffusePath,d.DiffusePath,StringComparison.OrdinalIgnoreCase)
            &&string.Equals(old.SpecularPath,d.SpecularPath,StringComparison.OrdinalIgnoreCase)&&string.Equals(old.BumpPath,d.BumpPath,StringComparison.OrdinalIgnoreCase);
        bool sameAppearance=sameTextures&&old!.DiffuseColor.SequenceEqual(d.DiffuseColor)&&old.SpecularColor.SequenceEqual(d.SpecularColor)
            &&old.AmbientColor.SequenceEqual(d.AmbientColor)&&old.DiffuseStrength==d.DiffuseStrength&&old.SpecularStrength==d.SpecularStrength
            &&old.AmbientStrength==d.AmbientStrength&&old.SpecularPower==d.SpecularPower;
        // Preserve the authored image byte-for-byte for identity/construction-only saves.
        if(sameAppearance&&d.OriginalPreview!=null)return d.OriginalPreview;
        using var renderer=new SurfaceMaterialPreview();
        var current=renderer.Render(d);
        if(sameTextures&&d.OriginalPreview!=null){
            // Older catalogues may contain an incomplete/missing image. It is not
            // a usable lighting reference, but must not block an appearance save.
            SkiaSharp.SKBitmap? reference=null;
            try{reference=SkiaSharp.SKBitmap.Decode(d.OriginalPreview);}catch(ArgumentException){ }
            using(reference){if(reference!=null)return SurfaceMaterialPreview.AdjustReference(d.OriginalPreview,renderer.Render(old!),current);}
        }
        return current;
    }
    private void CheckCatalogue(byte[] before)
    {
        if(!File.Exists(CentralPath)||!ReadCentralBytes().AsSpan().SequenceEqual(before))throw new IOException("The surface catalogue changed outside the editor. Reopen it before saving.");
    }
    private void ReplaceCatalogue(byte[] bytes)
    {
        string temp=CentralPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temp,bytes);File.Move(temp,CentralPath,true);}finally{if(File.Exists(temp))File.Delete(temp);}
    }
    private SurfaceEntry SaveCentral(SurfaceDraft d,bool updateRoads)
    {
        string? problem=Validate(d);if(problem!=null)throw new InvalidDataException(problem);
        byte[] before=d.OriginalCatalogue??throw new IOException("Reopen this surface before saving.");CheckCatalogue(before);
        var root=CentralDocument(before);bool editing=d.Existing!=null;
        JsonObject node=JsonNode.Parse(BuildSurfaceJson(d,d.OriginalEntry))!.AsObject();
        if(!editing)d.Id=CatalogueIdentity.AssignNew(node,(JsonArray)root["surfaces"]!,CatalogueIdentity.NameSegment(d.Name),(string?)node["category"]);
        string folder=editing?ResolveFolder(d.Existing!.Folder):Configuration.Within(catalogueRoot,d.Id);
        node["asset_directory"]=Path.GetRelativePath(catalogueRoot,folder).Replace('\\','/');
        node["material"]=MaterialName(d);node["diffuse"]=DiffuseName(d);node["spec"]=SpecName(d);node["bump"]=BumpName(d);node["preview"]=AssetName(d.PreviewName);

        if(!string.IsNullOrWhiteSpace(d.BlueprintPath)){d.BlueprintName=AssetName(d.BlueprintName.Length>0?d.BlueprintName:"blueprint.dds");node["blueprint"]=d.BlueprintName;}else node.Remove("blueprint");
        var entry=CentralEntry(node);ExclusiveFolder(root,entry);
        var names=new[]{MaterialName(d),DiffuseName(d),SpecName(d),BumpName(d),AssetName(d.PreviewName)}.Concat(d.BlueprintPath.Length>0?new[]{d.BlueprintName}:Array.Empty<string>()).ToArray();
        if(names.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=names.Length)throw new InvalidDataException("Surface material, texture and preview roles must use distinct filenames.");
        var array=(JsonArray)root["surfaces"]!;
        if(editing){if(d.Id!=d.Existing!.Id)throw new InvalidDataException("The identifier is fixed after creation.");RequireUnchanged(d,folder);array[array.IndexOf(FindCentral(root,d.Id))]=node;}
        else {if(Path.Exists(folder))throw new IOException("The asset directory already exists.");array.Add(node);}
        string operation=OperationId(),stagingRoot=Path.Combine(runtimeRoot,"cache/gui_injector/surface-saves"),staging=Configuration.Within(stagingRoot,operation),publication=Path.Combine(staging,"surface");
        bool published=false;
        try{
            Directory.CreateDirectory(publication);
            if(editing)CopyUnrelated(folder,publication,new HashSet<string>(new[]{"surface.json",MaterialName(d),DiffuseName(d),SpecName(d),BumpName(d),d.PreviewName},StringComparer.OrdinalIgnoreCase));
            if(!editing&&d.CopyFolder!=null){RequireUnchanged(d,d.CopyFolder);CopyUnrelated(d.CopyFolder,publication,new HashSet<string>(StringComparer.OrdinalIgnoreCase));}
            foreach(string name in names)Directory.CreateDirectory(Path.GetDirectoryName(Configuration.Within(publication,name))!);
            File.WriteAllText(Path.Combine(publication,MaterialName(d)),MaterialText(d),Utf8NoBom);
            foreach(var pair in new[]{(DiffuseName(d),d.DiffusePath,false),(SpecName(d),d.SpecularPath,true),(BumpName(d),d.BumpPath,true)}){
                string target=Path.Combine(publication,pair.Item1);File.Copy(pair.Item2,target,true);RequireStaged(target,pair.Item2,pair.Item3,pair.Item1,d.OriginalTextureWidth>0||IsRetainedTexture(d,pair.Item2));
            }
            if(d.BlueprintPath.Length>0){string target=Configuration.Within(publication,d.BlueprintName);File.Copy(d.BlueprintPath,target,true);RequireStaged(target,d.BlueprintPath,true,"blueprint",true);}
            File.WriteAllBytes(Path.Combine(publication,d.PreviewName),SavedPreview(d));
            var changes=updateRoads?PrepareRoadUpdates(d,publication,staging):new List<SurfaceFolderUpdate>();
            changes.Add(new(folder,publication,editing?d.OriginalFiles:null));
            byte[] after=System.Text.Encoding.UTF8.GetBytes(root.ToJsonString(Indented)+"\n");
            string backup=Path.Combine(runtimeRoot,"backups/surfaces",operation);Directory.CreateDirectory(backup);File.WriteAllBytes(Path.Combine(backup,"surfaces.json"),before);
            CommitFolders(changes,backup,()=>{CheckCatalogue(before);if(!editing&&d.CopyFolder!=null)RequireUnchanged(d,d.CopyFolder);ReplaceCatalogue(after);published=true;},()=>{if(published)ReplaceCatalogue(before);});
            return entry;
        }finally{Cleanup(stagingRoot,operation);}
    }
    private void RemoveCentral(SurfaceEntry entry)
    {
        byte[] before=ReadCentralBytes();var root=CentralDocument(before);var node=FindCentral(root,entry.Id);var current=CentralEntry(node);
        if(!entry.IsCustom||!current.IsCustom)throw new InvalidDataException("Native surfaces cannot be removed.");
        if(!current.Folder.Equals(entry.Folder,StringComparison.OrdinalIgnoreCase))throw new IOException("Surface changed. Reload it.");
        ExclusiveFolder(root,current);
        string definitions=Configuration.Within(runtimeRoot,"config/infrastructure");
        if(Directory.Exists(definitions))foreach(string file in EnumerateTree(definitions).Where(f=>Path.GetExtension(f).Equals(".ini",StringComparison.OrdinalIgnoreCase))){
            if(RoadText.Tokens(RoadText.BoundedText(file)).Any(t=>t.Value.Trim('"').Equals(current.Id,StringComparison.OrdinalIgnoreCase)))
                throw new IOException("This surface is referenced by an infrastructure definition or profile. Remove that use first.");
        }
        var array=(JsonArray)root["surfaces"]!;array.Remove(node);
        string backup=Path.Combine(runtimeRoot,"backups/surfaces",OperationId());Directory.CreateDirectory(backup);
        string saved=Path.Combine(backup,Path.GetFileName(current.Folder));
        ResolveFolder(current.Folder);RejectLink(current.Folder);CheckCatalogue(before);
        File.WriteAllBytes(Path.Combine(backup,"surfaces.json"),before);
        Directory.Move(current.Folder,saved);
        try{CheckCatalogue(before);ReplaceCatalogue(System.Text.Encoding.UTF8.GetBytes(root.ToJsonString(Indented)+"\n"));}
        catch{Directory.Move(saved,current.Folder);throw;}
    }
}
