using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Formats;
using SkiaSharp;

namespace WorldOverhaul.Injector;

internal enum RoadContentKind { Lights, Barriers, TreeHoles, Props, TramPoles, TrolleyPoles }
internal sealed record RoadContentEntry(RoadContentKind Kind,string Id,string Name,string Folder,string PreviewPath,bool IsCustom,JsonObject Data);
internal sealed class RoadContentDraft
{
    internal RoadContentKind Kind;
    internal RoadContentEntry? Existing;
    // A copy owns a source snapshot without treating that source as its save destination.
    internal RoadContentEntry? CopySource;
    internal RoadContentEntry? AssetSource=>Existing??CopySource;
    internal Dictionary<string,byte[]> CopiedFiles=new(StringComparer.OrdinalIgnoreCase);
    internal JsonObject Data=new();
    internal static readonly string[] EraNames=["default","old","mid","late"];
    internal Dictionary<string,RoadContentDraft> Eras=new();
    private string selectedEra="default";
    internal string SelectedEra {
        get=>selectedEra;
        set=>selectedEra=value=="default"&&Eras.ContainsKey("mid")?"mid":value;
    }
    internal string AssetSuffix="";
    internal bool EraSupported,UseMid;
    internal bool UsingMid=>InheritsMid(SelectedEra);
    internal RoadContentDraft Active=>Eras.GetValueOrDefault(UsingMid?"mid":SelectedEra)??this;
    internal JsonObject ActiveData=>Active.Data;
    internal bool InheritsMid(string era)=>Existing==null&&(era is "old" or "late")&&Eras.GetValueOrDefault(era)?.UseMid==true;
    internal IEnumerable<(string Era,RoadContentDraft Appearance)> DistinctAppearances()
    {
        if(Eras.Count==0){yield return ("default",this);yield break;}
        foreach(string era in new[]{"mid","old","late"})
            if(!InheritsMid(era))yield return (era,Eras[era]);
    }
    private string modelPath="",materialPath="",previewPath="",previewTopPath="";
    internal System.Numerics.Vector3? PendingModelOrigin;
    internal LightModelPlacement.ModelInfo? LightModelInfo;
    internal string ModelPath {
        get => Active == this ? modelPath : Active.ModelPath;
        set {
            if (Active != this) { Active.ModelPath = value; return; }
            if (!string.Equals(modelPath, value, StringComparison.OrdinalIgnoreCase)) {
                LightModelInfo = null;
                PendingModelOrigin = null;
            }
            modelPath = value;
        }
    }
    internal string MaterialPath {get=>Active==this?materialPath:Active.MaterialPath;set{if(Active==this)materialPath=value;else Active.MaterialPath=value;}}
    internal string PreviewPath {get=>Active==this?previewPath:Active.PreviewPath;set{if(Active==this)previewPath=value;else Active.PreviewPath=value;}}
    internal string PreviewTopPath {get=>Active==this?previewTopPath:Active.PreviewTopPath;set{if(Active==this)previewTopPath=value;else Active.PreviewTopPath=value;}}
    internal sealed record SeasonMaterial(string Path,string OriginalPath,bool Imported);
    internal string SelectedSeason="grow";
    internal string MaterialRole => Data["material_variants"] is JsonObject ? SelectedSeason : "default";
    internal Dictionary<string,SeasonMaterial> SeasonalMaterials=new();
    internal void SelectSeason(string season)
    {
        if(Active!=this){Active.SelectSeason(season);return;}
        if(Data["material_variants"] is not JsonObject)return;
        if(season is not ("grow" or "harvest" or "winter"))throw new ArgumentException("Invalid season.");
        SeasonalMaterials[SelectedSeason]=new(MaterialPath,CatalogueMaterialPath,MaterialImported);
        if(!SeasonalMaterials.TryGetValue(season,out var next))throw new IOException("Missing seasonal material: "+season);
        SelectedSeason=season;MaterialPath=next.Path;CatalogueMaterialPath=next.OriginalPath;MaterialImported=next.Imported;
    }
    internal string CatalogueMaterialPath="";
    internal string? ImportedModelMaterial;
    internal readonly HashSet<string> EditedMaterials = new(StringComparer.OrdinalIgnoreCase);
    internal bool MaterialImported,SharedMaterial,SharedModel;
    internal HashSet<string> SharedSeasonalPaths=new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string,byte[]> OriginalFiles=new(StringComparer.OrdinalIgnoreCase);
    internal byte[]? OriginalCatalogue;
}

// Exported definitions own their asset copies. Propagation matches both placement filenames
// and original model bytes because native side and centre lamps share material filenames.
internal sealed partial class RoadContentLibrary
{
    readonly string root,runtime,media;
    static string Category(RoadContentKind kind)=>kind switch {
        RoadContentKind.Lights=>"lights",RoadContentKind.Barriers=>"barriers",RoadContentKind.TreeHoles=>"tree_holes",RoadContentKind.Props=>"props",RoadContentKind.TramPoles=>"tram_poles",RoadContentKind.TrolleyPoles=>"trolley_poles",
        _=>throw new ArgumentOutOfRangeException(nameof(kind))
    };
    internal static bool IsPole(RoadContentKind kind)=>kind is RoadContentKind.TramPoles or RoadContentKind.TrolleyPoles;
    internal const double DefaultWireHeight=5.0;
    static string ContentFolder(RoadContentKind kind)=>IsPole(kind)?"poles":Category(kind);
    string Catalogue(RoadContentKind kind)=>Configuration.Within(root,ContentFolder(kind)+"/"+Category(kind)+".json");
    static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerOptions.Default){WriteIndented=true};
    internal RoadContentLibrary(string runtimeRoot)
    {
        runtime=Path.GetFullPath(runtimeRoot);root=Configuration.Within(runtime,"vfx/infrastructure/content");
        media=Path.Combine(Path.GetDirectoryName(runtime)!,"media_soviet");
    }
    internal IReadOnlyList<RoadContentEntry> Load(RoadContentKind kind)
    {
        var entries=new List<RoadContentEntry>();
        string catalogue=Catalogue(kind);
        if(!File.Exists(catalogue))return entries;
        var doc=ReadJson(catalogue);
        _=CatalogueIdentity.EraSupported(doc);_=CatalogueIdentity.NextId(doc[Category(kind)]!.AsArray());
        foreach(var node in doc[Category(kind)]?.AsArray()??throw new IOException("Missing "+Category(kind)+" list.")) {
            var data=node?.AsObject()??throw new IOException("Invalid catalogue entry.");
            string folder=Configuration.Within(Configuration.Within(root,ContentFolder(kind)),Text(data,"asset_directory"));
            RequireItemFolder(kind,folder); entries.Add(Entry(kind,folder,data));
        }
        if(entries.Select(e=>e.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=entries.Count)throw new IOException("Duplicate catalogue identifiers.");
        return entries.OrderBy(e=>e.Name,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    void RequireItemFolder(RoadContentKind kind,string folder)
    {
        string parent=Path.GetDirectoryName(folder)!;
        bool valid=parent.Equals(Configuration.Within(root,ContentFolder(kind)),StringComparison.OrdinalIgnoreCase);
        if(!valid)throw new IOException("Each library entry must own a separate folder directly under its library.");
    }
    static RoadContentEntry Entry(RoadContentKind kind,string folder,JsonObject data)
    {
        string id=CatalogueIdentity.Reference(data);
        var normalized=(JsonObject)data.DeepClone();
        if(!normalized.ContainsKey("source"))normalized["source"]=CatalogueIdentity.Source(data);
        
        var appearance=data["era"] is JsonObject eras?eras["default"]!.AsObject():data;
        return new(kind,id,Text(data,"name"),folder,PreviewPath(folder,appearance),!IsNative(data),normalized);
    }
    internal static bool IsNative(JsonObject data)=>CatalogueIdentity.Source(data).Equals("Native",StringComparison.OrdinalIgnoreCase);
    static void InitializeSeasons(RoadContentDraft draft,string folder)
    {
        if(draft.Data["material_variants"] is not JsonObject variants)return;
        foreach(string season in new[]{"grow","harvest","winter"}){
            string path=Configuration.Within(folder,Text(variants,season));
            draft.SeasonalMaterials[season]=new(path,path,false);
        }
    }
    static string PreviewPath(string folder,JsonObject data)=>data["preview"] is JsonValue preview?Configuration.Within(folder,preview.GetValue<string>()):"";
    internal static string AppearanceMaterial(JsonObject data)=>data["material_variants"] is JsonObject variants?Text(variants,"grow"):Text(data,"material");
    internal RoadContentDraft NewDraft(RoadContentKind kind,string propType="barrier")
    {
        if(kind==RoadContentKind.Props)propType="other";
        if(kind==RoadContentKind.Barriers&&propType!="barrier")throw new ArgumentException("Create street furniture in the props catalogue.",nameof(propType));
        var draft=new RoadContentDraft{Kind=kind,EraSupported=File.Exists(Catalogue(kind))?CatalogueIdentity.EraSupported(ReadJson(Catalogue(kind))):kind is RoadContentKind.Lights or RoadContentKind.TreeHoles or RoadContentKind.TramPoles or RoadContentKind.TrolleyPoles,Data=new(){["name"]="",["source"]="Custom"}};
        if(kind is RoadContentKind.Barriers or RoadContentKind.Props)draft.Data["type"]=propType;
        if(IsPole(kind)){
            draft.Data["category"]=kind==RoadContentKind.TramPoles?"tram":"trolley";
            draft.Data["wire_height"]=DefaultWireHeight;
        }
        var template=TypeTemplate(kind,propType);
        draft.Data["construction_phases"]=(template?["era"]?["mid"]?["construction_phases"]??template?["construction_phases"])?.DeepClone()??new JsonArray();
        if(kind==RoadContentKind.Lights)draft.Data["lamps"]=new JsonArray(new JsonObject{["offset_x"]=0,["offset_y"]=5,["offset_z"]=0,["radius"]=5});
        if(kind==RoadContentKind.TreeHoles){draft.Data["category"]="tree_hole";draft.Data["verticalOffset"]=0;}
        else draft.Data["render_channel"]=4;
        if(File.Exists(Catalogue(kind)))draft.OriginalCatalogue=ReadBytes(Catalogue(kind),2*1024*1024);
        if(draft.EraSupported)InitializeEras(draft);
        return draft;
    }
    internal RoadContentDraft Edit(RoadContentEntry entry)
    {
        var actual=Load(entry.Kind).SingleOrDefault(e=>e.Id==entry.Id)??throw new IOException("This item no longer exists.");
        if(actual.Data.ToJsonString()!=entry.Data.ToJsonString())throw new IOException("The catalogue changed. Refresh it before editing.");
        var draft=new RoadContentDraft{Kind=entry.Kind,EraSupported=CatalogueIdentity.EraSupported(ReadJson(Catalogue(entry.Kind))),Existing=entry,Data=(JsonObject)entry.Data.DeepClone(),
            OriginalFiles=Snapshot(entry.Folder),OriginalCatalogue=ReadBytes(Catalogue(entry.Kind),2*1024*1024)};
        if(draft.EraSupported)InitializeEras(draft);
        else {draft.ModelPath=Configuration.Within(entry.Folder,Text(entry.Data,"model"));draft.MaterialPath=Configuration.Within(entry.Folder,AppearanceMaterial(entry.Data));draft.PreviewPath=entry.PreviewPath;draft.PreviewTopPath=entry.Data["preview_top"] is JsonValue top?Configuration.Within(entry.Folder,top.GetValue<string>()):"";draft.CatalogueMaterialPath=draft.MaterialPath;InitializeSeasons(draft,entry.Folder);}
        return draft;
    }
    static readonly string[] EraFields=["model","material","material_variants",CatalogueMaterialTuning.Key,LightModelPlacement.Key,"preview","preview_top","textures","dimensions","lamps","construction_phases","verticalOffset","wire_height"];
    void InitializeEras(RoadContentDraft draft)
    {
        var eras=draft.Data["era"] as JsonObject;
        if(eras==null){eras=new JsonObject();foreach(string era in RoadContentDraft.EraNames){var values=new JsonObject();foreach(string key in EraFields)if(draft.Data[key]!=null)values[key]=draft.Data[key]!.DeepClone();eras[era]=values;}draft.Data["era"]=eras;foreach(string key in EraFields)draft.Data.Remove(key);}
        var appearances=RoadContentDraft.EraNames.Select(era=>eras[era]?.AsObject()??throw new IOException("Missing content era: "+era)).ToArray();
        // Default always follows Mid at publication. Only independently editable
        // appearances can require a private light mesh or material when they share an asset.
        var editableAppearances=RoadContentDraft.EraNames.Where(era=>era!="default").Select(era=>eras[era]!.AsObject()).ToArray();
        var sharedSeasonalPaths=editableAppearances.Where(a=>a["material_variants"] is JsonObject)
            .SelectMany(a=>a["material_variants"]!.AsObject().Select(p=>p.Value!.GetValue<string>()))
            .GroupBy(path=>path,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(string era in RoadContentDraft.EraNames){
            var values=eras[era]?.AsObject()??throw new IOException("Missing content era: "+era);
            var child=new RoadContentDraft{Kind=draft.Kind,Data=values,AssetSuffix=era+"/",OriginalFiles=draft.OriginalFiles};
            child.SharedSeasonalPaths=sharedSeasonalPaths;
            if(draft.Existing is {} entry){
                child.ModelPath=Configuration.Within(entry.Folder,Text(values,"model"));child.MaterialPath=Configuration.Within(entry.Folder,AppearanceMaterial(values));child.PreviewPath=PreviewPath(entry.Folder,values);child.PreviewTopPath=values["preview_top"] is JsonValue top?Configuration.Within(entry.Folder,top.GetValue<string>()):"";child.CatalogueMaterialPath=child.MaterialPath;InitializeSeasons(child,entry.Folder);
                var modelUsers=draft.Kind==RoadContentKind.Lights?editableAppearances:appearances;
                child.SharedModel=modelUsers.Count(a=>string.Equals(Text(a,"model"),Text(values,"model"),StringComparison.OrdinalIgnoreCase))>1;
                child.SharedMaterial=editableAppearances.Count(a=>string.Equals(AppearanceMaterial(a),AppearanceMaterial(values),StringComparison.OrdinalIgnoreCase))>1;
                var original=(JsonObject)values.DeepClone();original["id"]=entry.Data["id"]!.DeepClone();original["internal_name"]=entry.Data["internal_name"]?.DeepClone();original["category"]=entry.Data["category"]?.DeepClone();original["name"]=entry.Name;original["source"]=draft.Data["source"]?.DeepClone();
                child.Existing=entry with {Data=original};
            }
            draft.Eras[era]=child;
        }
        draft.SelectedEra="mid";
    }

    internal RoadContentDraft CopyDraft(RoadContentEntry entry)
    {
        var draft=Edit(entry);
        draft.Data.Remove("id");draft.Data.Remove("internal_name");draft.Data["name"]=entry.Name[..Math.Min(entry.Name.Length,113)]+" - Copy";
        draft.Data["native"]=false;CatalogueIdentity.ApplyAssetMetadata(draft.Data,null);draft.Data.Remove("asset_directory");
        draft.CopySource=draft.Existing;draft.CopiedFiles=draft.OriginalFiles;
        draft.Existing=null;draft.OriginalFiles=new(StringComparer.OrdinalIgnoreCase);
        foreach(var era in draft.Eras.Values){
            era.CopySource=era.Existing;era.Existing=null;
            era.CopiedFiles=draft.CopiedFiles;era.OriginalFiles=draft.OriginalFiles;
        }
        return draft;
    }
    internal string? Validate(RoadContentDraft draft)
    {
        try{Prepare(draft);return null;}catch(Exception e)when(e is IOException or ArgumentException or InvalidOperationException or JsonException or OverflowException){return e.Message;}
    }
    JsonObject? TypeTemplate(RoadContentKind kind,string type)
    {
        string file=Catalogue(kind);
        return (kind is RoadContentKind.Barriers or RoadContentKind.Props)&&File.Exists(file)
            ?ReadJson(file)["lane_types"]?.AsArray().OfType<JsonObject>().FirstOrDefault(e=>e["id"]?.GetValue<string>()==type):null;
    }
    internal void SetPropType(RoadContentDraft draft,string type)
    {
        if(type is not ("barrier" or "other"))throw new ArgumentException("Invalid prop type.",nameof(type));
        if(draft.Kind!=(type=="barrier"?RoadContentKind.Barriers:RoadContentKind.Props))throw new ArgumentException("An item's catalogue kind cannot change.",nameof(type));
        if(draft.Data["type"]?.GetValue<string>()==type)return;
        draft.Data["type"]=type;
        var defaults=TypeTemplate(draft.Kind,type);
        foreach(string key in new[]{"lane_token","render_channel","construction_phases"}){
            if(defaults?[key]!=null)draft.Data[key]=defaults[key]!.DeepClone();else draft.Data.Remove(key);
        }
        draft.Data["construction_phases"]??=new JsonArray();
        if(type is "tram" or "trolley"){
            draft.Data["lane_token"]??=type=="tram"?"$LANE_SPECIAL_TRAM":"$LANE_SPECIAL_TROLLEY";
            draft.Data["render_channel"]??=4;
        }
    }
    internal string OriginalMaterialText(RoadContentDraft draft)
    {
        draft=draft.Active;
        bool imported=draft.MaterialImported||draft.CatalogueMaterialPath.Length==0||!draft.MaterialPath.Equals(draft.CatalogueMaterialPath,StringComparison.OrdinalIgnoreCase);
        return imported && !draft.EditedMaterials.Contains(draft.MaterialPath)
            ? ReadMaterial(draft.MaterialPath) : ReadAuthoredMaterial(draft.MaterialPath);
    }
    internal string MaterialText(RoadContentDraft draft) => CatalogueMaterialBlocks.ApplyColours(
        OriginalMaterialText(draft), CatalogueMaterialTuning.Records(draft.Active.Data,draft.Active.MaterialRole));

    internal IReadOnlyDictionary<string,CatalogueNormalAdjustment>? NormalMaps(RoadContentDraft draft)
    {
        var appearance = draft.Active;
        var settings = CatalogueMaterialTuning.Records(appearance.Data,appearance.MaterialRole);
        return settings == null ? null : CatalogueMaterialTuning.NormalMaps(settings,OriginalMaterialText(appearance),
            appearance.MaterialPath,appearance.AssetSource?.Folder,media);
    }
    internal void ApplyTextureEdit(RoadContentDraft draft, string path)
    {
        if (draft.UsingMid) throw new InvalidOperationException("Select the editable appearance before changing a texture.");
        var appearance = draft.Active;
        ValidateMaterial(path, preserveSlots:true);
        string previous = appearance.MaterialPath;
        CatalogueMaterialTuning.RetainForTextureEdit(appearance.Data, appearance.MaterialRole, previous, path, media);
        if (previous == appearance.ImportedModelMaterial) appearance.ImportedModelMaterial = path;
        appearance.MaterialPath = path;
        appearance.MaterialImported = true;
        appearance.EditedMaterials.Add(path);
        if (appearance.SeasonalMaterials.Count > 0) appearance.SelectSeason(appearance.SelectedSeason);
    }

    internal void ValidateMaterial(string path, bool preserveSlots = false)
    {
        string material=preserveSlots?ReadAuthoredMaterial(path):ReadMaterial(path);
        if (preserveSlots) _ = NormalizeMaterial(material);
        foreach(Match match in CatalogueMaterialTuning.TextureLine.Matches(material)){
            string file=CatalogueMaterialTuning.TexturePath(match,path,media);
            RequireExtension(file,".dds");var bytes=ReadBytes(file,64*1024*1024);
            ModelTextureImport.ValidateDds(bytes,file,checkAspect:false);
        }
    }
    internal static string ReadAuthoredMaterial(string path)
    {
        RequireExtension(path,".mtl");
        return Encoding.UTF8.GetString(ReadBytes(path,2*1024*1024));
    }
    static string ReadMaterial(string path)=>NormalizeMaterial(ReadAuthoredMaterial(path));
    static string NormalizeMaterial(string text)
    {
        var result=new StringBuilder();var slots=new HashSet<int>();string? block=null;int blocks=0;
        void Finish(){
            if(block==null)return;
            if(!slots.Contains(0))throw new IOException("Material "+block+" requires a diffuse texture in slot 0 ($TEXTURE_MTL 0).");
            if(!slots.Contains(1))result.AppendLine("$TEXTURE 1 buildings/blankspecular.dds");
            if(!slots.Contains(2))result.AppendLine("$TEXTURE 2 buildings/blankbump.dds");
            block=null;slots.Clear();
        }
        foreach(string raw in text.Replace("\r\n","\n").Split('\n')){
            string line=raw.Trim().TrimStart('\uFEFF');
            var parts=line.Split((char[]?)null,2,StringSplitOptions.RemoveEmptyEntries);
            string token=parts.Length==0?"":parts[0].ToUpperInvariant();
            if(token=="$SUBMATERIAL"){
                Finish();block=parts.Length>1?parts[1].Trim():"";
                if(block.Length==0)throw new IOException("A submaterial needs a name.");blocks++;
            }else if(token=="$END")Finish();
            else if(token.StartsWith("$TEXTURE",StringComparison.Ordinal)){
                if(block==null)throw new IOException("Texture must belong to a submaterial.");
                if(!Regex.IsMatch(token,@"^\$(TEXTURE(?:_MTL)?(?:_NOMIP)?|TEXTURE_NOMIP_MTL)$"))throw new IOException("Unsupported texture directive: "+token);
                var fields=parts.Length>1?parts[1].Split((char[]?)null,2,StringSplitOptions.RemoveEmptyEntries):Array.Empty<string>();
                if(fields.Length!=2||!int.TryParse(fields[0],out int slot)||slot<0||!slots.Add(slot))throw new IOException("Invalid or repeated texture slot in material "+block+".");
            }
            result.AppendLine(token.StartsWith("$TEXTURE",StringComparison.Ordinal)?token+" "+parts[1]:raw.TrimStart('\uFEFF'));
        }
        Finish();if(blocks==0)throw new IOException("The material must contain at least one $SUBMATERIAL block.");
        return result.ToString();
    }
    sealed record Prepared(JsonObject Data,Dictionary<string,byte[]> Assets);
    Prepared Prepare(RoadContentDraft draft,IReadOnlyDictionary<RoadContentDraft,LightPreviewImages>? captured=null)
    {
        var imageNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(draft.Eras.Count==0)return PrepareFlat(draft,captured?[draft],imageNames);
        string name=Text(draft.Data,"name"),id=Text(draft.Data,"id");
        if(string.IsNullOrWhiteSpace(name)||name.Length>120||name.Any(char.IsControl))throw new IOException("Enter a name (maximum 120 characters).");
        if(draft.Existing!=null&&id!=draft.Existing.Id)throw new IOException("An existing content identifier cannot change.");
        
        var data=(JsonObject)draft.Data.DeepClone();var assets=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach(string era in new[]{"mid","old","late"}){
            var child=draft.Eras[era];
            // Only a deliberate choice on a new item or copy aliases this era.
            if(draft.InheritsMid(era)){
                data["era"]![era]=data["era"]!["mid"]!.DeepClone();
                continue;
            }
            if(draft.Existing==null&&RoadContentRequirements.Era(draft,era) is {} issue)
                throw new IOException($"{DefinitionDraft.Label(era)}: {issue}");
            foreach(string key in new[]{"id","internal_name","category","name","source","native"}){if(draft.Data[key]!=null)child.Data[key]=draft.Data[key]!.DeepClone();else child.Data.Remove(key);}
            Prepared prepared;
            try{prepared=PrepareFlat(child,captured?[child],imageNames);}
            finally{foreach(string key in new[]{"id","internal_name","category","name","source","native"})child.Data.Remove(key);}
            foreach(string key in new[]{"id","internal_name","category","name","source","native"})prepared.Data.Remove(key);
            data["era"]![era]=prepared.Data;
            foreach(var asset in prepared.Assets){if(assets.TryGetValue(asset.Key,out var prior)&&!prior.AsSpan().SequenceEqual(asset.Value))throw new IOException("Content eras must not share different asset bytes: "+asset.Key);assets[asset.Key]=asset.Value;}
        }
        // The game reads the default slot with eras disabled. Both records reference the
        // same published assets, including seasonal materials and generated DDS files.
        data["era"]!["default"]=data["era"]!["mid"]!.DeepClone();
        return new(data,assets);
    }
    Prepared PrepareFlat(RoadContentDraft draft,LightPreviewImages? captured,HashSet<string> imageNames)
    {
        string id=Text(draft.Data,"id"),name=Text(draft.Data,"name");
        if(draft.Existing==null&&id.Length==0)id="unsaved_000";
        
        if(string.IsNullOrWhiteSpace(name)||name.Length>120||name.Any(char.IsControl))throw new IOException("Enter a name (maximum 120 characters).");
        if(draft.Existing!=null&&(id!=draft.Existing.Id||draft.Kind!=draft.Existing.Kind))throw new IOException("An existing item's identifier and type cannot change.");
        var current=Load(draft.Kind);if(current.Any(e=>e.Id.Equals(id,StringComparison.OrdinalIgnoreCase)&&e.Id!=draft.Existing?.Id))throw new IOException("This identifier already exists.");
        var data=(JsonObject)draft.Data.DeepClone();
        CatalogueRecipeEditor.Validate(data);
        if(IsPole(draft.Kind))Number(data,"wire_height",0.01,1000);
        
        if(draft.Existing==null)data.Remove("native");else if(draft.Existing.Data.ContainsKey("native"))data["native"]=draft.Existing.Data["native"]?.DeepClone();else data.Remove("native");
        if(draft.Kind==RoadContentKind.Lights) {
            var lamps=data["lamps"]?.AsArray();if(lamps==null||lamps.Count>64)throw new IOException("Use at most 64 lamp points.");
            foreach(var lamp in lamps){var l=lamp?.AsObject()??throw new IOException("Invalid lamp point.");foreach(string key in new[]{"offset_x","offset_y","offset_z"})Number(l,key,-1000,1000);Number(l,"radius",0.01,1000);if(l["strength"]!=null)Number(l,"strength",1,5);if(l["color"] is JsonArray color){if(color.Count!=3||color.Any(c=>c==null||!c.AsValue().TryGetValue<int>(out var v)||v<0||v>255))throw new IOException("Lamp color needs three integers from 0 to 255.");}}

        }
        RequireExtension(draft.ModelPath,".nmf");RequireExtension(draft.MaterialPath,".mtl");
        if(captured==null&&(draft.PreviewPath.Length>0||RoadContentRequirements.RequiresImages(draft.Kind)))RequireExtension(draft.PreviewPath,".png");
        byte[] modelBytes=ReadBytes(draft.ModelPath,64*1024*1024);var model=NmfReader.Read(modelBytes,draft.ModelPath);var extent=model.Bounds.Extent;
        if(model.Bounds.IsEmpty||!float.IsFinite(extent.X)||!float.IsFinite(extent.Y)||!float.IsFinite(extent.Z)||extent.X<=0||extent.Z<=0||extent.Y<0||(extent.Y==0&&draft.Kind!=RoadContentKind.TreeHoles))throw new IOException("The model must have nonzero finite dimensions (tree holes may be flat).");
        if(draft.Kind==RoadContentKind.TreeHoles&&data["verticalOffset"]!=null)Number(data,"verticalOffset",-1000,1000);
        var assetSource=draft.AssetSource;
        bool TuningChanged(string role) => !JsonNode.DeepEquals(CatalogueMaterialTuning.Records(draft.Data,role),
            assetSource == null ? null : CatalogueMaterialTuning.Records(assetSource.Data,role));
        if(assetSource==null||draft.ModelPath!=Configuration.Within(assetSource.Folder,Text(assetSource.Data,"model")))data["dimensions"]=new JsonObject{["width_m"]=(double)extent.X,["height_m"]=(double)extent.Y,["length_m"]=(double)extent.Z};
        byte[]? png=null;
        if(captured==null&&draft.PreviewPath.Length>0){
        png=ReadBytes(draft.PreviewPath,8*1024*1024);
        if(!png.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10}))throw new IOException("Choose a PNG preview image.");
        using(var codec=SKCodec.Create(new SKMemoryStream(png)))if(codec==null||codec.Info.Width<=0||codec.Info.Height<=0||codec.Info.Width>4096||codec.Info.Height>4096)throw new IOException("Preview must be a valid PNG up to 4096 pixels per side.");
        }
        string modelName=assetSource==null?draft.AssetSuffix+"model.nmf":Text(assetSource.Data,"model"),materialName=assetSource==null?draft.AssetSuffix+"material.mtl":AppearanceMaterial(assetSource.Data);
        bool seasonal=data["material_variants"] is JsonObject;
        if(seasonal){draft.SelectSeason(draft.SelectedSeason);materialName=Text(data["material_variants"]!.AsObject(),draft.SelectedSeason);}
        string IndependentAsset(string stem,string extension){
            // Keep other appearances and unrelated source files byte-exact. A
            // newly imported shared asset belongs to this era from now on.
            var files=draft.CopySource==null?draft.OriginalFiles:draft.CopiedFiles;
            var existing=files.Keys.Select(p=>p.Replace('\\','/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string candidate=draft.AssetSuffix+stem+extension;int suffix=2;
            while(existing.Contains(candidate)||imageNames.Contains(candidate))candidate=draft.AssetSuffix+stem+"_"+(suffix++)+extension;
            return candidate;
        }
        if(assetSource!=null&&draft.AssetSuffix.Length>0){
            if(draft.SharedModel&&(draft.ModelPath!=Configuration.Within(assetSource.Folder,modelName)||
                draft.Kind==RoadContentKind.Lights&&LightModelPlacement.MeshShift(draft)!=System.Numerics.Vector3.Zero))
                modelName=IndependentAsset("model",".nmf");
            if(!seasonal&&draft.SharedMaterial&&(draft.MaterialImported||draft.MaterialPath!=draft.CatalogueMaterialPath||TuningChanged("default")))
                materialName=IndependentAsset("material",".mtl");
        }
        string? pairedMaterial=null;
        if(draft.ImportedModelMaterial!=null)
        {
            // A replacement may share its source filename with a different era or another
            // local file. Reserve both names together so the model and MTL stay a pair.
            string stem=Path.GetFileNameWithoutExtension(draft.ModelPath);
            var originalFiles=draft.CopySource==null?draft.OriginalFiles:draft.CopiedFiles;
            bool Occupied(string relative,string? original,bool shared) =>
                originalFiles.ContainsKey(relative.Replace('/',Path.DirectorySeparatorChar)) &&
                (shared || !string.Equals(original,relative,StringComparison.OrdinalIgnoreCase));
            string? oldModel=assetSource==null?null:Text(assetSource.Data,"model");
            string? oldMaterial=assetSource==null?null:AppearanceMaterial(assetSource.Data);
            string pair=draft.AssetSuffix+stem;
            for(int i=2;Occupied(pair+".nmf",oldModel,draft.SharedModel) ||
                Occupied(pair+".mtl",oldMaterial,draft.SharedMaterial||seasonal);i++)
                pair=draft.AssetSuffix+stem+"_"+i;
            modelName=pair+".nmf";
            pairedMaterial=pair+".mtl";
            if(!seasonal&&draft.MaterialPath==draft.ImportedModelMaterial)materialName=pairedMaterial;
        }
        string previewName=assetSource?.Data["preview"]?.GetValue<string>()??draft.AssetSuffix+"preview.png";
        if(captured==null&&assetSource!=null&&draft.AssetSuffix.Length>0&&draft.PreviewPath.Length>0&&draft.PreviewPath!=PreviewPath(assetSource.Folder,assetSource.Data))previewName=IndependentAsset("preview",".png");
        Configuration.Within(root,modelName);Configuration.Within(root,materialName);
        data["model"]=modelName;
        if(seasonal){data.Remove("material");data["material_variants"]![draft.SelectedSeason]=materialName;}else data["material"]=materialName;
        var assets=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase){[modelName]=modelBytes};
        if(draft.Kind==RoadContentKind.Lights)LightModelPlacement.Pack(draft,data,assets,modelName);
        if(png!=null){data["preview"]=previewName;assets[previewName]=png;}else data.Remove("preview");
        if(captured!=null){
            void PublishImage(string key,byte[] pixels){
                int limit=key=="preview_top"?LaneTopPreview.MaximumPngBytes:8*1024*1024;
                if(pixels.Length==0||pixels.Length>limit)throw new InvalidDataException($"A light preview PNG must be between 1 byte and {limit/(1024*1024)} MiB.");
                NativeCataloguePreviewPng.Validate(pixels);
                // Retain an appearance's existing catalogue filename. Split an old
                // shared PNG on first save so independently edited eras can differ.
                string? previous=assetSource?.Data[key]?.GetValue<string>()?.Replace('\\','/');
                string filename=!string.IsNullOrWhiteSpace(previous)&&!imageNames.Contains(previous)?previous:IndependentAsset(key,".png");
                RequireExtension(filename,".png");
                imageNames.Add(filename);
                data[key]=filename;
                assets.Add(filename,pixels);
            }
            PublishImage("preview",captured.Side);
            PublishImage("preview_top",captured.Top);
        }else if(!string.IsNullOrWhiteSpace(draft.PreviewTopPath)||RoadContentRequirements.RequiresImages(draft.Kind)){
            string top=draft.PreviewTopPath;
            if(string.IsNullOrWhiteSpace(top)&&data["preview_top"]!=null)top=Configuration.Within(Path.GetDirectoryName(draft.ModelPath)!,Text(data,"preview_top"));
            RequireExtension(top,".png");byte[] topBytes=ReadBytes(top,draft.Kind==RoadContentKind.Lights?LaneTopPreview.MaximumPngBytes:8*1024*1024);
            using var topCodec=SKCodec.Create(new SKMemoryStream(topBytes));
            if(!topBytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10})||topCodec==null||topCodec.Info.Width<=0||topCodec.Info.Height<=0||topCodec.Info.Width>4096||topCodec.Info.Height>4096)throw new IOException("Choose a valid top preview PNG up to 4096 pixels per side.");
            string topName=assetSource?.Data["preview_top"]?.GetValue<string>()??draft.AssetSuffix+"preview_top.png";if(assetSource!=null&&draft.AssetSuffix.Length>0&&top!=Configuration.Within(assetSource.Folder,topName))topName=IndependentAsset("preview_top",".png");data["preview_top"]=topName;assets[topName]=topBytes;
        }
        // C3D SelectSubMaterial resolves an NMF name (range index -> NMF name table).
        // A single MTL record applies to every range; unmatched names fall back to
        // the first record. MTL record count therefore need not cover NMF indexes.
        var textures=new JsonArray();var textureNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);bool replaceTextureList=false;
        void AddAsset(string name,byte[] bytes){
            Configuration.Within(root,name);
            if(assets.TryGetValue(name,out var existing)&&!existing.AsSpan().SequenceEqual(bytes))throw new IOException("Content assets must not share different bytes: "+name);
            assets[name]=bytes;
        }
        void Material(string path,string target,string text,bool retainedSource,string texturePrefix,string role){
            RequireExtension(path,".mtl");RequireExtension(target,".mtl");
            var settings=CatalogueMaterialTuning.Records(data,role);
            bool textureEdited=draft.EditedMaterials.Contains(path);
            bool tuningChanged=TuningChanged(role)||textureEdited;
            string originalText=text;
            if(tuningChanged)text=CatalogueMaterialBlocks.ApplyColours(text,settings);
            _=NormalizeMaterial(text);
            var definitions=MtlMaterials.Parse(text.Replace("$TEXTURE_NOMIP_MTL","$TEXTURE_MTL").Replace("$TEXTURE_MTL_NOMIP","$TEXTURE_MTL").Replace("$TEXTURE_NOMIP","$TEXTURE"));
            if(definitions.Count==0||definitions.Select(m=>m.Name.Trim('"')).Distinct(StringComparer.Ordinal).Count()!=definitions.Count)throw new IOException("The material must contain at least one uniquely named submaterial: "+Path.GetFileName(path));
            int textureIndex=0;
            bool changed=text!=originalText;
            string targetFolder=Path.GetDirectoryName(target)?.Replace('\\','/')??"";
            string Sibling(string file)=>targetFolder.Length==0?file:targetFolder+"/"+file;
            bool sameDirectory=assetSource!=null&&string.Equals(Path.GetDirectoryName(Configuration.Within(assetSource.Folder,target)),Path.GetDirectoryName(path),StringComparison.OrdinalIgnoreCase);
            string material=CatalogueMaterialBlocks.Map(text,(submaterial,body)=>CatalogueMaterialTuning.TextureLine.Replace(body,match=>{
                string token=match.Groups["kind"].Value.ToUpperInvariant(),slot=match.Groups["slot"].Value;
                string texture=CatalogueMaterialTuning.TexturePath(match,path,media);
                RequireExtension(texture,".dds");byte[] bytes=ReadBytes(texture,64*1024*1024);
                ModelTextureImport.ValidateDds(bytes,texture,checkAspect:false);
                bool retained=retainedSource&&sameDirectory&&token.Contains("MTL");
                string local=retained?Path.GetRelativePath(assetSource!.Folder,texture).Replace('\\','/'):Sibling(texturePrefix+"texture_"+textureIndex+".dds");
                if(path==draft.ImportedModelMaterial||textureEdited)
                    local=Sibling("map_"+Convert.ToHexString(SHA256.HashData(bytes))[..20].ToLowerInvariant()+".dds");
                if(slot=="2"&&tuningChanged&&CatalogueMaterialTuning.PackNormal(settings?[submaterial] as JsonObject,assetSource?.Folder,texture,AddAsset) is {} derived){
                    bytes=derived;
                    // This material slot owns one derivative across repeated saves.
                    string identity=target+"\n"+submaterial;
                    local=Sibling("wo_normal_"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..20].ToLowerInvariant()+".dds");
                    retained=false;
                }
                textureIndex++;AddAsset(local,bytes);if(textureNames.Add(local))textures.Add(local);
                if(retained)return match.Value;
                changed=true;
                return match.Groups["indent"].Value+(token.Contains("NOMIP")?"$TEXTURE_NOMIP_MTL ":"$TEXTURE_MTL ")+slot+" "+Path.GetFileName(local)+match.Groups["tail"].Value;
            }));
            if(textureIndex==0)throw new IOException("Material must reference at least one DDS texture.");
            replaceTextureList|=!retainedSource||changed;
            AddAsset(target,retainedSource&&!changed?ReadBytes(path,2*1024*1024):Encoding.UTF8.GetBytes(material));
        }
        if(!seasonal)Material(draft.MaterialPath,materialName,OriginalMaterialText(draft),assetSource!=null&&!draft.MaterialImported&&draft.MaterialPath==draft.CatalogueMaterialPath,"","default");
        else {
            var variants=data["material_variants"]!.AsObject();
            foreach(string season in new[]{"grow","harvest","winter"}){
                var state=draft.SeasonalMaterials[season];
                bool retained=assetSource!=null&&!state.Imported&&state.Path==state.OriginalPath;
                string relative=Text(variants,season);
                // An imported season owns a new MTL and textures, even if authored
                // eras/seasons previously shared the same material reference.
                bool shared=draft.SharedSeasonalPaths.Contains(relative)||draft.SeasonalMaterials.Values.Count(s=>s.OriginalPath.Equals(state.OriginalPath,StringComparison.OrdinalIgnoreCase))>1;
                if(!retained||shared&&TuningChanged(season))relative=IndependentAsset(season+"_material",".mtl");
                if(pairedMaterial!=null&&state.Path==draft.ImportedModelMaterial)relative=pairedMaterial;
                string text=retained||draft.EditedMaterials.Contains(state.Path)
                    ?ReadAuthoredMaterial(state.Path):ReadMaterial(state.Path);
                Material(state.Path,relative,text,retained,Path.GetFileNameWithoutExtension(relative)+"_",season);
                variants[season]=relative;
            }
        }
        if(replaceTextureList)data["textures"]=textures;data.Remove("material_definition");
        return new(data,assets);
    }
    internal RoadContentEntry Save(RoadContentDraft draft,bool updateDefinitions=false,
        IReadOnlyDictionary<RoadContentDraft,LightPreviewImages>? lightPreviews=null)
    {
        using var writer=CatalogueIdentity.OpenWriter(Path.GetDirectoryName(Catalogue(draft.Kind))!);
        if(draft.Existing==null){
            CheckCatalogue(draft.Kind,draft.OriginalCatalogue);
            var current=File.Exists(Catalogue(draft.Kind))?ReadJson(Catalogue(draft.Kind))[Category(draft.Kind)]!.AsArray():new JsonArray();
            CatalogueIdentity.AssignNew(draft.Data,current,CatalogueIdentity.NameSegment(Text(draft.Data,"name")),draft.Data["category"]?.GetValue<string>());
        }
        var prepared=Prepare(draft,lightPreviews);string id=Text(prepared.Data,"id");
        string folder=draft.Existing?.Folder??Configuration.Within(root,ContentFolder(draft.Kind)+"/"+id);
        CheckUnchanged(draft,folder);
        string operation=DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff")+"-"+Guid.NewGuid().ToString("N");
        string stage=Configuration.Within(runtime,"cache/gui_injector/road-content/"+operation),backup=Configuration.Within(runtime,"backups/road-content/"+operation);
        Directory.CreateDirectory(stage);Directory.CreateDirectory(backup);
        foreach(var p in draft.CopySource==null?draft.OriginalFiles:draft.CopiedFiles){string path=Configuration.Within(stage,p.Key);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,p.Value);}
        foreach(var p in prepared.Assets){string path=Configuration.Within(stage,p.Key);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,p.Value);}
        string catalogue=Catalogue(draft.Kind),category=Category(draft.Kind);
        prepared.Data["asset_directory"]=Path.GetRelativePath(Configuration.Within(root,ContentFolder(draft.Kind)),folder).Replace('\\','/');
        var document=draft.OriginalCatalogue==null?new JsonObject{["eraSupported"]=draft.EraSupported?1:0,[category]=new JsonArray()}:JsonNode.Parse(draft.OriginalCatalogue)!.AsObject();
        var list=document[category]!.AsArray();int index=FindIndex(list,id);
        CatalogueIdentity.ApplyAssetMetadata(prepared.Data,draft.Existing==null?null:list[index]!.AsObject());
        if(index<0)list.Add(prepared.Data.DeepClone());else list[index]=prepared.Data.DeepClone();
        byte[] json=JsonBytes(document);
        // Tree holes and seasonal props consume their complete catalogue rows;
        // seasonal furniture has no single local material to propagate.
        bool seasonalProp=draft.Kind==RoadContentKind.Props&&(draft.Data["seasonal"]?.GetValue<bool>()==true||draft.ActiveData["material_variants"] is JsonObject);
        var changes=updateDefinitions&&draft.Kind!=RoadContentKind.TreeHoles&&!seasonalProp?PrepareDefinitionUpdates(draft,prepared,stage+"-definitions"):new List<SurfaceLibrary.SurfaceFolderUpdate>();
        changes.Add(new(folder,stage,draft.Existing==null?null:draft.OriginalFiles));
        bool cataloguePublished=false;
        if(json!=null&&draft.OriginalCatalogue!=null)File.WriteAllBytes(Path.Combine(backup,Category(draft.Kind)+".json"),draft.OriginalCatalogue);
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        SurfaceLibrary.CommitFolders(changes,backup,()=>{
            CheckCopySourceUnchanged(draft);
            if(json!=null){WriteCatalogue(draft.Kind,json,draft.OriginalCatalogue);cataloguePublished=true;}
        },()=>{
            if(cataloguePublished){
                if(draft.OriginalCatalogue!=null)WriteCatalogue(draft.Kind,draft.OriginalCatalogue,json);
                else {CheckCatalogue(draft.Kind,json);File.Delete(catalogue);}
            }
        });
        return Entry(draft.Kind,folder,prepared.Data);
    }
    internal void Remove(RoadContentEntry entry)
    {
        if(!entry.IsCustom)throw new IOException("Native library entries cannot be removed.");
        using var writer=CatalogueIdentity.OpenWriter(Path.GetDirectoryName(Catalogue(entry.Kind))!);
        var draft=Edit(entry);CheckUnchanged(draft,entry.Folder);
        string definitions=Configuration.Within(runtime,"config/infrastructure");
        if(Directory.Exists(definitions))foreach(string file in Files(definitions).Where(f=>Path.GetExtension(f).Equals(".ini",StringComparison.OrdinalIgnoreCase))){
            if(RoadText.Tokens(RoadText.BoundedText(file)).Any(t=>t.Value.Trim('"').Equals(entry.Id,StringComparison.OrdinalIgnoreCase)))
                throw new IOException("This content is referenced by an infrastructure definition or profile. Remove that use first.");
        }
        string backup=Configuration.Within(runtime,"backups/road-content/removed-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(backup);
        var document=JsonNode.Parse(draft.OriginalCatalogue!)!.AsObject();
        var list=document[Category(entry.Kind)]!.AsArray();list.RemoveAt(FindIndex(list,entry.Id));
        byte[] json=JsonBytes(document);File.WriteAllBytes(Path.Combine(backup,Category(entry.Kind)+".json"),draft.OriginalCatalogue!);
        Directory.Move(entry.Folder,Path.Combine(backup,"assets"));
        try{if(json!=null)WriteCatalogue(draft.Kind,json,draft.OriginalCatalogue);}catch{Directory.Move(Path.Combine(backup,"assets"),entry.Folder);throw;}
    }
    void WriteCatalogue(RoadContentKind kind,byte[] json,byte[]? before)
    {
        string catalogue=Catalogue(kind);CheckCatalogue(kind,before);Directory.CreateDirectory(Path.GetDirectoryName(catalogue)!);string pending=catalogue+"."+Guid.NewGuid().ToString("N")+".tmp";File.WriteAllBytes(pending,json);
        try{CheckCatalogue(kind,before);File.Move(pending,catalogue,true);}finally{if(File.Exists(pending))File.Delete(pending);}
    }
    void CheckCatalogue(RoadContentKind kind,byte[]? before){string catalogue=Catalogue(kind);if(before==null?File.Exists(catalogue):!File.Exists(catalogue)||!ReadBytes(catalogue,2*1024*1024).AsSpan().SequenceEqual(before))throw new IOException("The content catalogue changed outside the editor. Reopen it before saving.");}
    void CheckUnchanged(RoadContentDraft draft,string folder)
    {
        Configuration.Within(root,Path.GetRelativePath(root,folder)); RequireItemFolder(draft.Kind,folder);
        CheckCatalogue(draft.Kind,draft.OriginalCatalogue);
        CheckCopySourceUnchanged(draft);
        if(draft.Existing==null){if(Path.Exists(folder))throw new IOException("The destination folder already exists.");return;}
        var actual=Snapshot(folder);if(actual.Count!=draft.OriginalFiles.Count||draft.OriginalFiles.Any(p=>!actual.TryGetValue(p.Key,out var bytes)||!bytes.AsSpan().SequenceEqual(p.Value)))throw new IOException("Library files changed outside the editor. Reopen before saving.");
        if(Load(draft.Kind).Any(e=>e.Id!=draft.Existing.Id&&e.Folder.Equals(folder,StringComparison.OrdinalIgnoreCase)))throw new IOException("Two entries share an asset folder; separate their folders before editing.");
    }
    static void CheckCopySourceUnchanged(RoadContentDraft draft)
    {
        if(draft.CopySource==null)return;
        var actual=Snapshot(draft.CopySource.Folder);
        if(actual.Count!=draft.CopiedFiles.Count||draft.CopiedFiles.Any(p=>!actual.TryGetValue(p.Key,out var bytes)||!bytes.AsSpan().SequenceEqual(p.Value)))
            throw new IOException("The copied item's source files changed outside the editor. Reopen before saving.");
    }
    static int FindIndex(JsonArray a,string id){for(int i=0;i<a.Count;i++)if(a[i] is JsonObject item&&CatalogueIdentity.Reference(item)==id)return i;return -1;}
    static string Text(JsonObject data,string key)=>key=="id"?(data["id"]==null?"":CatalogueIdentity.Reference(data)):data[key]?.GetValue<string>()??throw new IOException("Missing "+key+".");
    static bool ValidId(string id)=>Regex.IsMatch(id,@"^[a-z][a-z0-9_]{0,63}$")&&!new[]{"con","prn","aux","nul","com1","com2","com3","com4","com5","com6","com7","com8","com9","lpt1","lpt2","lpt3","lpt4","lpt5","lpt6","lpt7","lpt8","lpt9"}.Contains(id);
    static void Number(JsonObject obj,string key,double min,double max){double n=obj[key]?.Deserialize<double>()??throw new IOException("Missing "+key);if(!double.IsFinite(n)||n<min||n>max)throw new IOException(key+" must be between "+min+" and "+max+".");}
    static void RequireExtension(string path,string ext){if(!Path.GetExtension(path).Equals(ext,StringComparison.OrdinalIgnoreCase))throw new IOException("Choose a "+ext+" file.");}
    static byte[] ReadBytes(string path,int limit){Configuration.Within(Path.GetDirectoryName(Path.GetFullPath(path))!,Path.GetFileName(path));var f=new FileInfo(path);if(!f.Exists||f.Length>limit)throw new IOException("Missing or oversized asset: "+Path.GetFileName(path));return File.ReadAllBytes(path);}
    static JsonObject ReadJson(string path)=>JsonNode.Parse(ReadBytes(path,2*1024*1024))?.AsObject()??throw new IOException("Invalid catalogue.");
    static byte[] JsonBytes(JsonObject data)=>Encoding.UTF8.GetBytes(data.ToJsonString(JsonOptions)+Environment.NewLine);
    static IEnumerable<string> Files(string folder){Configuration.Within(Path.GetDirectoryName(folder)!,Path.GetFileName(folder));foreach(string p in Directory.EnumerateFileSystemEntries(folder)){if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked assets are not supported.");if(Directory.Exists(p)){foreach(string f in Files(p))yield return f;}else yield return p;}}
    static Dictionary<string,byte[]> Snapshot(string folder){var result=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);long total=0;foreach(string file in Files(folder)){byte[] data=ReadBytes(file,64*1024*1024);total+=data.Length;if(total>256L*1024*1024)throw new IOException("Asset folder exceeds 256 MiB.");result.Add(Path.GetRelativePath(folder,file),data);}return result;}
}



