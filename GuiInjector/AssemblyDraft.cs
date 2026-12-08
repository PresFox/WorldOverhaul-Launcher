using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal sealed class AssemblyDraft : IDisposable
{
    internal AssemblyCatalogue Catalogue { get; }
    internal JsonObject Data { get; }
    internal bool IsNew { get; }
    internal bool IsBlank { get; }
    internal readonly string OriginalId, Folder;
    internal readonly Dictionary<string,byte[]> OriginalFiles;
    readonly JsonObject original;
    readonly JsonObject? blankTemplate;
    readonly string scratch=Path.Combine(Path.GetTempPath(),"wo-catalogue",Guid.NewGuid().ToString("N"));
    readonly Dictionary<string,byte[]> pending=new(StringComparer.OrdinalIgnoreCase);
    string Media => Path.Combine(Catalogue.GameRoot,"media_soviet");

    internal AssemblyDraft(AssemblyCatalogue catalogue,JsonObject entry,bool copy=false,bool blank=false)
    {
        Catalogue=catalogue; IsBlank=blank; IsNew=copy||blank;
        if (IsNew && catalogue.Family=="road_bridges") throw new IOException("Bridge type creation requires a definition template.");
        OriginalId=blank?"":catalogue.Id(entry); Folder=blank?scratch:catalogue.Folder(entry);
        OriginalFiles=blank?new():SurfaceLibrary.Snapshot(Folder);
        original=entry.DeepClone().AsObject(); Data=entry.DeepClone().AsObject();
        if (!IsNew) return;
        Data.Remove("id"); Data.Remove("asset_directory"); Data.Remove("internal_name");
        Data["source"]="Custom";
        Data["name"]=copy?entry["name"]!.GetValue<string>()+" - Copy":"";
        if (!blank) return;
        Data["description"]=""; Data["set"]="";
        if(catalogue.Family=="junctions")
        {
            Data["era"]=new JsonObject { ["old"]=JunctionSignalsEditor.Blank(),["mid"]=JunctionSignalsEditor.Blank(),["late"]=JunctionSignalsEditor.Blank() };
            blankTemplate=Data.DeepClone().AsObject();
            return;
        }
        foreach (var (_,view) in Appearances(Data))
        {
            foreach (var part in catalogue.Parts(view))
            {
                if (part.ModelKey!=null) part.ModelOwner![part.ModelKey]="";
                part.MaterialOwner[part.MaterialKey]="";
                part.MaterialOwner.Remove("material_definition");
                if (part.MaterialOwner.ContainsKey("textures")) part.MaterialOwner["textures"]=new JsonArray();
            }
            foreach(string field in new[]{"dimensions","model_dimensions","preview","preview_top",CatalogueMaterialTuning.Key})
                view.Remove(field);
            if(view.ContainsKey("textures")) view["textures"]=new JsonArray();
            if(view.ContainsKey("construction_phases")) view["construction_phases"]=new JsonArray();
        }
        if(Data["era"] is JsonObject eras) eras.Remove("default");
        blankTemplate=Data.DeepClone().AsObject();
    }

    static IEnumerable<(string Era,JsonObject View)> Appearances(JsonObject data)
    {
        if(data["era"] is JsonObject eras)
        {
            foreach(var pair in eras)
                if(pair.Key!="default" && pair.Value is JsonObject view) yield return (pair.Key,view);
        }
        else yield return ("mid",data);
    }
    static JsonObject Appearance(JsonObject data,string era) =>
        data["era"] is JsonObject eras ? (eras[era=="default"?"mid":era] ?? eras["default"])!.AsObject() : data;
    internal JsonObject Appearance(string era)=>Appearance(Data,era);
    internal IReadOnlyList<AssemblyPart> Parts(string era)=>Catalogue.Parts(Appearance(era));
    internal string NewPhaseBasis(string era,string phase)
    {
        var authored=Appearance(original,era)["construction_phases"] as JsonArray;
        var matching=authored?.OfType<JsonObject>().FirstOrDefault(p=>(string?)p["phase"]==phase);
        if((matching?["amount_basis"]??matching?["basis"]) is JsonValue value) return value.GetValue<string>();
        return Catalogue.Family switch
        {
            "fences"=>"FENCE_MESH_QUANTITY",
            "foot_bridges" when (string?)Data["category"]=="pillar"=>"BRIDGE_PILLAR_QUANTITY",
            "foot_bridges" when (string?)Data["category"]=="primary"=>"BRIDGE_SUPPORT_QUANTITY",
            "industrial_pipes"=>"RAW_TAG0_COUNT",
            _=>"SEGMENT_LENGTH"
        };
    }
    internal string Resolve(string relative)=>Configuration.Within(pending.ContainsKey(relative)?scratch:Folder,relative);

    internal CatalogueMaterialSelection? Selection(string era,AssemblyPart part)
    {
        if(string.IsNullOrEmpty(part.Material)) return null;
        var view=Appearance(era);
        string path=Resolve(part.Material);
        return new(view,part.Role(view),path,RoadText.BoundedText(path));
    }
    internal NativeAssetScene? Scene(string era,AssemblyPart part)
    {
        if(Selection(era,part) is not {} selection) return null;
        var records=CatalogueMaterialTuning.Records(selection.Appearance,selection.Role);
        string mtl=CatalogueMaterialBlocks.ApplyColours(selection.Material,records);
        var normals=CatalogueMaterialTuning.NormalMaps(records,selection.Material,selection.Path,Folder,Media);
        if(part.ModelKey==null)
            return new([],RoadSurface:new(selection.Path,mtl,normals?.Values.FirstOrDefault()));
        if(string.IsNullOrEmpty(part.Model)) return null;
        return new([new("part",Resolve(part.Model),selection.Path,mtl,Position:new(0,10,0),NormalMaps:normals)]);
    }

    static byte[] ReadAsset(string path,string extension)
    {
        if (!Path.GetExtension(path).Equals(extension,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a "+extension+" file.");
        var info=new FileInfo(Configuration.Within(Path.GetDirectoryName(Path.GetFullPath(path))!,Path.GetFileName(path)));
        if(!info.Exists || info.Length is <=0 or >64*1024*1024) throw new IOException("Missing or oversized asset: "+info.Name);
        return File.ReadAllBytes(info.FullName);
    }
    static string AssetName(byte[] bytes,string extension)=>
        "a_"+Convert.ToHexString(SHA256.HashData(bytes))[..20].ToLowerInvariant()+extension;

    void Stage(string relative,byte[] bytes)
    {
        var path=Configuration.Within(scratch,relative);
        if(pending.TryGetValue(relative,out var existing) && existing.AsSpan().SequenceEqual(bytes)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path,bytes); pending[relative]=bytes;
    }
    internal void ImportModel(string era,AssemblyPart part,string path)
    {
        if(part.ModelKey==null) throw new IOException("This part has procedural geometry.");
        var bytes=ReadAsset(path,".nmf");
        var bounds=NmfReader.Read(bytes,path).Bounds;
        var size=bounds.Extent;
        if(bounds.IsEmpty || !float.IsFinite(size.X)||!float.IsFinite(size.Y)||!float.IsFinite(size.Z))
            throw new IOException("The model has invalid bounds.");
        string name=AssetName(bytes,".nmf");
        Stage(name,bytes); part.ModelOwner![part.ModelKey]=name;
        var view=Appearance(era);
        var dimensions=new JsonObject{["width_m"]=size.X,["height_m"]=size.Y,["length_m"]=size.Z};
        if(ReferenceEquals(view["models"],part.ModelOwner))
            (view["model_dimensions"] ??= new JsonObject())[part.ModelKey]=dimensions;
        else if(part.ModelKey=="model" && ReferenceEquals(view,part.ModelOwner)) view["dimensions"]=dimensions;
    }
    internal void ImportMaterial(string era,AssemblyPart part,string path)
    {
        string text=Encoding.UTF8.GetString(ReadAsset(path,".mtl")).TrimStart('\uFEFF');
        ElectricityContentLibrary.ValidateMaterialText(text);
        var view=Appearance(era);
        var assets=new Dictionary<string,byte[]>();
        Package(view,part,path,text,null,(name,bytes)=>assets[name]=bytes);
        foreach(var asset in assets) Stage(asset.Key,asset.Value);
        CatalogueMaterialTuning.Clear(view,part.Role(view));
    }
    internal void SetPreview(string era,byte[] bytes)
    {
        if(bytes.Length<24 || !bytes.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))
            throw new IOException("The viewer did not return a PNG.");
        string name=AssetName(bytes,".png");
        Stage(name,bytes); Appearance(era)["preview"]=name;
    }
    internal string ImportTexture(string path)
    {
        byte[] bytes=ReadAsset(path,".dds");
        ElectricityContentLibrary.ValidateTexture(bytes,path);
        string name=AssetName(bytes,".dds");
        Stage(name,bytes); return name;
    }

    // Keep imported/tuned files local and give each distinct material its own path.
    // Some bridge definitions only accept bare filenames; DDS references stay portable too.
    void Package(JsonObject view,AssemblyPart part,string path,string text,JsonObject? settings,Action<string,byte[]> store)
    {
        var textures=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        text=CatalogueMaterialBlocks.Map(CatalogueMaterialBlocks.ApplyColours(text,settings),(name,body)=>
            CatalogueMaterialTuning.TextureLine.Replace(body,line=>{
                string source=CatalogueMaterialTuning.TexturePath(line,path,Media);
                byte[] bytes=line.Groups["slot"].Value=="2" && settings?[name] is JsonObject record
                    ? CatalogueMaterialTuning.PackNormal(record,Folder,source,store) ?? ReadAsset(source,".dds")
                    : ReadAsset(source,".dds");
                ElectricityContentLibrary.ValidateTexture(bytes,source);
                string file=AssetName(bytes,".dds"); store(file,bytes); textures.Add(file);
                string token=line.Groups["kind"].Value.Contains("NOMIP",StringComparison.OrdinalIgnoreCase)?"$TEXTURE_NOMIP_MTL":"$TEXTURE_MTL";
                return line.Groups["indent"].Value+token+" "+line.Groups["slot"].Value+" "+file+line.Groups["tail"].Value;
            }));
        var material=new UTF8Encoding(false).GetBytes(text);
        string materialName=AssetName(material,".mtl");
        store(materialName,material); part.MaterialOwner[part.MaterialKey]=materialName;
        if(part.MaterialOwner.ContainsKey("material_definition")) CatalogueMaterial.Set(part.MaterialOwner,text);
        // A junction sign assembly lists the pole, sign and emissive maps together.
        foreach(var all in new[]{part.MaterialOwner["textures"],view["textures"]}.OfType<JsonArray>().Distinct())
            foreach(string file in textures) if(!all.Any(node=>node?.GetValue<string>()==file)) all.Add(file);
    }

    internal void CheckOriginalFiles()
    {
        var now=SurfaceLibrary.Snapshot(Folder);
        if(now.Count!=OriginalFiles.Count||OriginalFiles.Any(kv=>!now.TryGetValue(kv.Key,out var value)||!value.AsSpan().SequenceEqual(kv.Value)))
            throw new IOException("The source assets changed. Reopen this item before saving.");
    }
    internal void Save()
    {
        var data=Data.DeepClone().AsObject();
        string name=data["name"]?.GetValue<string>()?.Trim()??"";
        if(name.Length is 0 or >120 || name.Any(char.IsControl)) throw new IOException("Enter a name of up to 120 characters.");
        data["name"]=name;
        var assets=new Dictionary<string,byte[]>(OriginalFiles,StringComparer.OrdinalIgnoreCase);
        foreach(var pair in pending) assets[pair.Key.Replace('/',Path.DirectorySeparatorChar)]=pair.Value;
        void Keep(string path,byte[] bytes)=>assets[path.Replace('/',Path.DirectorySeparatorChar)]=bytes;
        var inherited=new List<string>();
        foreach(var (era,view) in Appearances(data).ToArray())
        {
            var before=Appearance(original,era);
            var parts=Catalogue.Parts(view);
            if(blankTemplate!=null && era!="mid" && JsonNode.DeepEquals(view,Appearance(blankTemplate,era)))
            {
                inherited.Add(era);
                continue;
            }
            if(Catalogue.Family=="junctions")
                JunctionSignalsEditor.Validate(view,relative=>File.Exists(Resolve(relative)));
            if(IsNew || !JsonNode.DeepEquals(before["construction_phases"],view["construction_phases"])) CatalogueRecipeEditor.Validate(view);
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var part in parts)
            {
                if(part.ModelKey!=null && (string.IsNullOrEmpty(part.Model)||!File.Exists(Resolve(part.Model))))
                    throw new IOException("Choose the assets for "+part.Label+" ("+era+").");
                var role=part.Role(view);
                if(!seen.Add(role)) continue;
                if(part.Material.Length==0 || !File.Exists(Resolve(part.Material)))
                    throw new IOException("Choose the material for "+part.Label+" ("+era+").");
                var settings=CatalogueMaterialTuning.Records(view,role);
                if(settings!=null && !JsonNode.DeepEquals(settings,CatalogueMaterialTuning.Records(before,role)))
                {
                    string path=Resolve(part.Material);
                    Package(view,part,path,RoadText.BoundedText(path),settings,Keep);
                }
            }
        }
        if(data["era"] is JsonObject eras)
        {
            foreach(string era in inherited) eras[era]=eras["mid"]!.DeepClone();
            eras["default"]=eras["mid"]!.DeepClone();
        }
        if(Catalogue.Family=="road_bridges") AssemblySpecialParts.ValidateBridge(data,Folder,assets);
        Catalogue.Publish(this,data,assets);
    }
    public void Dispose()
    {
        if(Directory.Exists(scratch)) Directory.Delete(scratch,true);
    }
}
