using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed record RoadPhase(string Token,string Basis,int? Show,string Role,Dictionary<string,double> Cost)
{
    // Null occurrence means the contribution is not bound to an authored phase.
    // Only a unique matching phase may receive it; never guess across duplicates.
    internal int? Occurrence {get;init;}
    internal string[] Shows {get;init;}=[];
    internal string? ActiveFromYear {get;init;}
    internal string? ActiveBeforeYear {get;init;}
    internal IEnumerable<string> ShowValues=>Shows.Length>0?Shows:Show is int channel?[channel.ToString(CultureInfo.InvariantCulture)]:[];
    internal string Signature=>JsonSerializer.Serialize(new {Token,Basis,Shows=ShowValues.Order(StringComparer.Ordinal),ActiveFromYear,ActiveBeforeYear});
    internal static RoadPhase FromBlock(string block,Dictionary<string,double> cost,int? occurrence=null)=>new(RoadText.Get(block,"PHASE")!,RoadText.Get(block,"AMOUNT_BASIS")??"SEGMENT_LENGTH",null,"",cost) {
        Shows=RoadText.Tokens(block).Where(t=>t.Key=="SHOW").Select(t=>t.Value).ToArray(),
        ActiveFromYear=RoadText.Get(block,"ACTIVE_FROM_YEAR"),ActiveBeforeYear=RoadText.Get(block,"ACTIVE_BEFORE_YEAR"),Occurrence=occurrence
    };
    internal RoadPhase Scale(double scale)=>this with {Cost=Cost.ToDictionary(p=>p.Key,p=>p.Value*scale)};
    internal string Write(string newline)=>"$PHASE "+Token+newline+(Basis.Length==0?"":"$AMOUNT_BASIS "+Basis+newline)+string.Concat(ShowValues.Select(value=>"$SHOW "+value+newline))+(ActiveFromYear is {} from?"$ACTIVE_FROM_YEAR "+from+newline:"")+(ActiveBeforeYear is {} before?"$ACTIVE_BEFORE_YEAR "+before+newline:"")+string.Join("",Cost.Select(p=>"$COST_RESOURCE "+p.Key+" "+RoadText.Number(p.Value)+newline));
}
internal sealed record RoadMarking(string Token,string Preview,string Color,string Style,string ColourName)
{
    internal string Id {get;init;}="";
    internal string Name {get;init;}="";
    internal double? Width {get;init;}
}
internal sealed record RoadSurface(string Id,string Name,string Material,string Preview,int? Channel,List<RoadPhase> Phases)
{
    internal string InternalName {get;init;}=Id;
}
internal sealed record RoadSpecial(string Id,string Token,string Preview,int Channel,List<RoadPhase> Phases);
internal sealed record RoadLamp(double X,double Y,double Z,double Radius);
internal sealed record RoadLightPreset(string Id,string Name,string Model,string Material,double Offset,List<RoadLamp> Lamps)
{
    internal string Source {get;init;}="Unknown";
    internal string Preview {get;init;}="";
    internal string PreviewTop {get;init;}="";
    internal string[] Positions {get;init;}=[];
    internal double? Distance {get;init;}
    internal string ConstructionKey {get;init;}="lights";
}
internal sealed record RoadBarrier(string Id,string Name,string Model,string Material,string Preview,double Width,double Length) { internal string Source {get;init;}="Unknown"; internal string PreviewTop {get;init;}=Preview; }
internal sealed record RoadProp(string Id,string Name,string Type,string Source,string Model,string Material,string Preview,double Width,double Length) { internal string PreviewTop {get;init;}=""; internal List<RoadPhase> Phases {get;init;}=[]; internal bool EraSupported {get;init;} }
internal sealed record RoadBridgePreset(string Id,string Name,string Folder,Dictionary<string,string> Models,Dictionary<string,string> Materials,Dictionary<string,string> Geometry,double Width,List<RoadPhase> Phases,string Icon)
{
    internal string? DefinitionFile {get;init;}
    internal string DefinitionOriginal {get;init;}="";
    internal string DefinitionText {get;init;}="";
    internal (string Path,string Original)? CatalogueSource {get;init;}
    internal string? CataloguePreview {get;init;}
    internal string? IconStamp {get;init;}
    internal Dictionary<string,string> EditorDefaults {get;init;}=[];
    internal string MaterialName {get;init;}="";
    internal string BridgeType {get;init;}="";
    // Maximum combined lane width, excluding the template's unusable deck edges.
    internal double? MaxWidthMetres {get;init;}
    internal double UsableDeck {get;init;}=1;
    internal double? MaxSpeedKmh {get;init;}
    internal double StandardWidthMetres {get;init;}
    internal double? WidthCostFactor {get;init;}
    internal bool CanMergeAndSplit {get;init;}
    internal bool CanCarryTramsAndTrolleys {get;init;}
}

internal static class RoadText
{
    internal static string Number(double n)=>n.ToString("0.#########",CultureInfo.InvariantCulture);
    internal static double Numeric(string value)=>double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var n)&&double.IsFinite(n)?n:throw new IOException("Invalid number: "+value);
    internal static List<(string Key,string Value)> Tokens(string text)=>InfrastructureDefinitions.Directives(text).Select(t=>(t.Key[1..],t.Value)).ToList();
    internal static string? Get(string text,string key)=>Tokens(text).FirstOrDefault(t=>t.Key==key).Value;
    internal static string Asset(string folder,string name)
    {
        if(string.IsNullOrWhiteSpace(name)||Path.GetFileName(name)!=name||name.Contains('/')||name.Contains('\\')||name.Any(char.IsWhiteSpace))throw new IOException("Expected an asset filename: "+name);
        return Configuration.Within(folder,name);
    }
    internal static string BoundedText(string path)
    {
        if(new FileInfo(path).Length>2*1024*1024)throw new IOException("Catalogue or definition exceeds 2 MiB: "+Path.GetFileName(path));
        return File.ReadAllText(path);
    }
}

internal sealed class RoadCatalogue
{
    internal readonly string Folder, Runtime;
    internal string ViewingEra {get;private set;}
    internal readonly List<RoadSurface> Surfaces=[];
    internal readonly Dictionary<string,RoadSpecial> Specials=new(StringComparer.Ordinal);
    internal readonly List<RoadLightPreset> Lights=[];
    internal readonly List<RoadBarrier> Barriers=[];
    internal readonly List<RoadProp> Props=[];
    private readonly Lazy<List<RoadBridgePreset>> bridges;
    internal List<RoadBridgePreset> Bridges=>bridges.Value;
    internal readonly Dictionary<string,RoadMarking> Markings=[];
    internal readonly Dictionary<string,string> MaterialDefinitions=new(StringComparer.OrdinalIgnoreCase);
    internal readonly string DirectionArrowPreview="";
    internal bool Footpath {get;}
    internal bool LegacySurfaces {get;private set;}
    internal bool LegacyBarriers {get;private set;}
    internal IReadOnlyList<RoadContentEntry> BarrierChoices {get;private set;}=[];
    internal RoadCatalogue(string runtime,string viewingEra="default",bool requireTopPreviews=true,bool footpath=false)
    {
        Runtime=runtime;ViewingEra=viewingEra;Footpath=footpath;Folder=Path.Combine(runtime,"vfx/infrastructure/content");
        // Road editing and era/preview refreshes do not consume bridge assets.
        // Read templates only when a bridge picker or bridge layout requests them.
        bridges=new(()=>BridgePresetCatalogue.Read(Runtime));
        string surfaceRoot=Path.Combine(Folder,"surfaces"),lightRoot=Path.Combine(Folder,"lights");
        if(!Directory.Exists(Folder))throw new IOException("The road surface catalogue is not installed.");
        ReadBarriers(viewingEra,requireTopPreviews);
        if(!Footpath)DirectionArrowPreview=ReadDrivingAssets(viewingEra,requireTopPreviews);
        string surfaceCatalogue=Path.Combine(surfaceRoot,"surfaces.json");
        if(File.Exists(surfaceCatalogue)) {
            using var doc=Read(surfaceCatalogue);
            foreach(var j in doc.RootElement.GetProperty("surfaces").EnumerateArray()) {
                string dir=Local(surfaceRoot,String(j,"asset_directory"));
                AddSurface(j,dir);
            }
        } else throw new IOException("Missing surfaces.json catalogue.");
        if(Surfaces.Count==0||Surfaces.Select(s=>s.Id).Distinct().Count()!=Surfaces.Count)throw new IOException("Missing or duplicate road surfaces.");
        using(var doc=Read(Path.Combine(lightRoot,"lights.json")))foreach(var j in doc.RootElement.GetProperty("lights").EnumerateArray()) {
            string dir=Local(lightRoot,String(j,"asset_directory"));
            var era=SelectEra(j,viewingEra);
            var lamps=era.GetProperty("lamps").EnumerateArray().Select(l=>new RoadLamp(Num(l,"offset_x"),Num(l,"offset_y"),Num(l,"offset_z"),Num(l,"radius"))).ToList();
            string model=Local(dir,String(era,"model")),material=Local(dir,String(era,"material"));RequireFile(model);RequireFile(material);
            string id=Footpath?CatalogueIdentity.FootpathReference(j):CatalogueIdentity.Reference(j);
            string preview=era.TryGetProperty("preview",out var image)?Local(dir,image.GetString()!):"";
            // Authored previews are optional display assets; the picker shows a
            // placeholder when one is missing. Models and materials remain required.
            string construction="light:"+id;
            Specials.Add(construction,new(construction,"",preview,4,CatalogueIdentity.EraSupported(doc.RootElement)?[]:Phases(era)));
            if(!Specials.ContainsKey("lights"))Specials.Add("lights",Specials[construction] with {Preview=doc.RootElement.TryGetProperty("layout_preview",out var layoutPreview)?Local(lightRoot,layoutPreview.GetString()!):preview});
            if(Lights.Any(p=>p.Id==id))throw new IOException("Duplicate lighting preset: "+id);
            string top=era.TryGetProperty("preview_top",out var topImage)?Local(dir,topImage.GetString()!):"";
            Lights.Add(new(id,String(j,"name"),model,material,0,lamps){Preview=preview,PreviewTop=top,ConstructionKey=construction,Positions=["LEFT","CENTER","RIGHT"],Source=j.TryGetProperty("source",out var source)?source.GetString()??"Unknown":"Unknown"});
        }
    }
    private void ReadBarriers(string viewingEra,bool requireTopPreviews)
    {
        var choices=new List<RoadContentEntry>();
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var file in CatalogueFiles.Read(Runtime,"barriers",footpath:Footpath))
        foreach(var j in file.Entries.EnumerateArray()) {
            var appearance=SelectEra(j,viewingEra);
            string dir=Local(file.Folder,String(j,"asset_directory"));
            string id=Footpath?CatalogueIdentity.FootpathReference(j):CatalogueIdentity.Reference(j);
            if(!ids.Add(id))throw new IOException("Duplicate barrier reference: "+id);
            string model=Local(dir,String(appearance,"model")),material=Local(dir,String(appearance,"material")),preview=Local(dir,String(appearance,"preview"));
            string top=appearance.TryGetProperty("preview_top",out var topImage)?Local(dir,topImage.GetString()!):"";
            foreach(string asset in new[]{model,material,preview})RequireFile(asset);
            if(requireTopPreviews)RequireFile(top);
            var dimensions=appearance.GetProperty("dimensions");string source=String(j,"source");
            double width=Num(dimensions,"width_m"),length=Num(dimensions,"length_m");
            string name=String(j,"name");
            Props.Add(new(id,name,"barrier",source,model,material,preview,width,length){PreviewTop=top,Phases=Phases(appearance),EraSupported=file.EraSupported});
            Barriers.Add(new(id,name,model,material,preview,width,length){Source=source,PreviewTop=top});
            if(Footpath) {
                var data=JsonNode.Parse(j.GetRawText())!.AsObject();
                choices.Add(new(RoadContentKind.Barriers,id,name,dir,preview,!RoadContentLibrary.IsNative(data),data));
                LegacyBarriers|=j.GetProperty("id").ValueKind==JsonValueKind.String;
            }
        }
        BarrierChoices=choices.OrderBy(entry=>entry.Name,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    private string ReadDrivingAssets(string viewingEra,bool requireTopPreviews)
    {
        // Furniture is a separate production catalogue consumed by PROP_MODEL.
        // Do not force unrelated road editing to load a missing/legacy prop list.
        string propRoot=Path.Combine(Folder,"props"),propFile=Path.Combine(propRoot,"props.json");
        if(File.Exists(propFile)) {
            using var doc=Read(propFile);
            foreach(var j in doc.RootElement.GetProperty("props").EnumerateArray()) {
                if(!j.TryGetProperty("id",out var identifier)||identifier.ValueKind!=JsonValueKind.Number)continue;
                var appearance=SelectEra(j,viewingEra);
                string dir=Local(propRoot,String(j,"asset_directory"));
                string model=Local(dir,String(appearance,"model")),material=Local(dir,appearance.TryGetProperty("material",out var directMaterial)?directMaterial.GetString()!:String(appearance.GetProperty("material_variants"),"grow"));
                string preview=appearance.TryGetProperty("preview",out var front)?Local(dir,front.GetString()!):"";
                string top=appearance.TryGetProperty("preview_top",out var image)?Local(dir,image.GetString()!):"";
                foreach(string asset in new[]{model,material})RequireFile(asset);
                var bounds=WorldOverhaul.BuildingEditor.Formats.NmfReader.Read(model).Bounds;
                double width=appearance.TryGetProperty("dimensions",out var dimensions)?Num(dimensions,"width_m"):bounds.Max.X-bounds.Min.X;
                double length=dimensions.ValueKind==JsonValueKind.Object?Num(dimensions,"length_m"):bounds.Max.Z-bounds.Min.Z;
                Props.Add(new(CatalogueIdentity.Reference(j),String(j,"name"),"other",String(j,"source"),model,material,preview,width,length){PreviewTop=top,Phases=Phases(appearance),EraSupported=CatalogueIdentity.EraSupported(doc.RootElement)});
            }
        }
        string overlayRoot=Path.Combine(Folder,"overlays");
        using(var doc=Read(Path.Combine(overlayRoot,"overlays.json")))foreach(var j in doc.RootElement.GetProperty("overlays").EnumerateArray()) {
            string dir=Local(overlayRoot,String(j,"asset_directory")),type=String(j,"internal_name"),preview=Local(dir,String(j,"preview"));RequireFile(preview);
            Specials.Add(type,new(CatalogueIdentity.Reference(j),String(j,"lane_token"),preview,j.GetProperty("render_channel").GetInt32(),Phases(j)));
        }
        // Road lanes consume only their own split pole catalogues. A missing or
        // malformed rail-catenary catalogue must not prevent editing a road.
        foreach(var kind in new[]{(Catalogue:"tram_poles",Type:"tram"),(Catalogue:"trolley_poles",Type:"trolley")})
        foreach(var file in CatalogueFiles.Read(Runtime,kind.Catalogue))foreach(var j in file.Entries.EnumerateArray()) {
            string type=String(j,"category");
            if(type!=kind.Type)throw new IOException("Unexpected pole category in "+kind.Catalogue+": "+type);
            var era=SelectEra(j,viewingEra);string dir=Local(file.Folder,String(j,"asset_directory"));
            string model=Local(dir,String(era,"model")),material=Local(dir,String(era,"material")),preview=Local(dir,String(era,"preview"));
            string top=era.TryGetProperty("preview_top",out var topImage)?Local(dir,topImage.GetString()!):"";
            foreach(string asset in new[]{model,material,preview})RequireFile(asset);
            if(requireTopPreviews)RequireFile(top);
            var dimensions=era.GetProperty("dimensions");
            string id=CatalogueIdentity.Reference(j);
            if(Props.Any(p=>p.Id==id))throw new IOException("Duplicate road pole reference: "+id);
            Props.Add(new(id,String(j,"name"),type,String(j,"source"),model,material,preview,Num(dimensions,"width_m"),Num(dimensions,"length_m")){PreviewTop=top,Phases=Phases(era),EraSupported=file.EraSupported});
        }
        string markingRoot=Path.Combine(Folder,"markings"),arrowPreview="";
        using(var doc=Read(Path.Combine(markingRoot,"markings.json")))foreach(var j in doc.RootElement.GetProperty("markings").EnumerateArray()) {
            if(String(j,"internal_name")=="direction_arrow") {
                arrowPreview=Local(Local(markingRoot,String(j,"asset_directory")),String(j,"preview"));RequireFile(arrowPreview);continue;
            }
            if(!j.TryGetProperty("token",out var token)||token.ValueKind!=JsonValueKind.String)continue;
            string preview=Local(Local(markingRoot,String(j,"asset_directory")),String(j,"preview"));RequireFile(preview);
            string id=CatalogueIdentity.Reference(j);
            string style=j.TryGetProperty("style",out var kind)?kind.GetString()!:id[(id.IndexOf('_')+1)..];
            string colour=j.TryGetProperty("color_name",out var colourName)?colourName.GetString()!:id[..id.IndexOf('_')];
            Markings.Add(id,new(token.GetString()!,preview,String(j,"color"),style,colour){Id=id,Name=j.TryGetProperty("name",out var label)?label.GetString()!:id,Width=j.TryGetProperty("width_m",out var width)?width.GetDouble():null});
        }
        if(arrowPreview.Length==0)throw new IOException("Missing direction arrow preview in the road markings catalogue.");
        return arrowPreview;
    }
    private void AddSurface(JsonElement j,string directory)
    {
        string material=Local(directory,String(j,"material")),preview=Local(directory,String(j,"preview"));
        RequireFile(material);RequireFile(preview);
        string id=Footpath?CatalogueIdentity.FootpathReference(j):CatalogueIdentity.Reference(j);
        LegacySurfaces|=j.GetProperty("id").ValueKind==JsonValueKind.String;
        Surfaces.Add(new(id,String(j,"name"),material,preview,j.TryGetProperty("render_channel",out var channel)?channel.GetInt32():null,Phases(j)) {
            InternalName=j.TryGetProperty("internal_name",out var name)?name.GetString()!:id
        });
    }
    internal RoadProp? MatchPole(string type,string model,string material,string definitionFolder)
    {
        var reference=Props.FirstOrDefault(p=>p.Type==type&&p.Id==model);if(reference!=null)return reference;
        if(model.Length==0||material.Length==0)return null;
        var candidates=Props.Where(p=>p.Type==type&&AssetNameMatches(p.Model,model)&&AssetNameMatches(p.Material,material)).ToList();
        string installed=RoadText.Asset(definitionFolder,model);
        if(File.Exists(installed)) {
            using var stream=File.OpenRead(installed);byte[] hash=System.Security.Cryptography.SHA256.HashData(stream);
            candidates=candidates.Where(p=>{using var file=File.OpenRead(p.Model);return System.Security.Cryptography.SHA256.HashData(file).SequenceEqual(hash);}).ToList();
        }
        return candidates.Count==1?candidates[0]:null;
    }
    private static bool AssetNameMatches(string path,string name)
    {
        if(Path.GetFileName(path).Equals(name,StringComparison.OrdinalIgnoreCase))return true;
        string stem=Path.GetFileNameWithoutExtension(path),extension=Path.GetExtension(path);
        return Regex.IsMatch(name,"^"+Regex.Escape(stem)+"_[0-9a-f]{12}"+Regex.Escape(extension)+"$",RegexOptions.IgnoreCase);
    }
    internal static string Local(string root,string relative)=>Configuration.Within(root,relative.Replace('/',Path.DirectorySeparatorChar));
    private static void RequireFile(string path){if(!File.Exists(path))throw new IOException("Missing catalogue asset: "+path);}
    private static JsonDocument Read(string path)=>JsonDocument.Parse(RoadText.BoundedText(path));
    private static JsonElement SelectEra(JsonElement entry,string era)=>entry.TryGetProperty("era",out var eras)&&eras.ValueKind==JsonValueKind.Object?eras.GetProperty(era):entry;
    internal void ViewEra(string era)
    {
        if(era is not ("default" or "old" or "mid" or "late"))throw new IOException("Unknown viewing era.");
        var view=new RoadCatalogue(Runtime,era,footpath:Footpath);
        // Replace display lookup rows only. Definition selection identifiers and
        // authored lamp values remain untouched.
        Lights.Clear();Lights.AddRange(view.Lights);Props.Clear();Props.AddRange(view.Props);Barriers.Clear();Barriers.AddRange(view.Barriers);
        BarrierChoices=view.BarrierChoices;LegacyBarriers=view.LegacyBarriers;
        foreach(string key in Specials.Keys.Where(k=>k=="lights"||k.StartsWith("light:",StringComparison.Ordinal)).ToArray())Specials.Remove(key);
        foreach(var pair in view.Specials.Where(p=>p.Key=="lights"||p.Key.StartsWith("light:",StringComparison.Ordinal)))Specials.Add(pair.Key,pair.Value);
        ViewingEra=era;
    }
    private static string String(JsonElement e,string key)=>e.GetProperty(key).GetString()??throw new IOException("Missing "+key);
    private static double Num(JsonElement e,string key){double n=e.GetProperty(key).GetDouble();if(!double.IsFinite(n))throw new IOException("Invalid "+key);return n;}
    internal static List<RoadPhase> Phases(JsonElement j)=>!j.TryGetProperty("construction_phases",out var phases)?[]:phases.EnumerateArray().Select(p=>new RoadPhase(String(p,"phase"),p.TryGetProperty("amount_basis",out var basis)?basis.GetString()!:"SEGMENT_LENGTH",p.TryGetProperty("show_channel",out var show)?show.GetInt32():null,p.TryGetProperty("role",out var role)?role.GetString()!:"",p.GetProperty("cost").EnumerateObject().ToDictionary(v=>v.Name,v=>{double n=v.Value.GetDouble();if(!double.IsFinite(n)||n<0)throw new IOException("Invalid construction coefficient.");return n;})) {
        Shows=p.TryGetProperty("show_channels",out var channels)?channels.EnumerateArray().Select(c=>c.ToString()).ToArray():[],
        ActiveFromYear=p.TryGetProperty("active_from_year",out var from)?from.ToString():null,
        ActiveBeforeYear=p.TryGetProperty("active_before_year",out var before)?before.ToString():null
    }).ToList();
    internal RoadSurface? MatchSurface(string path,string definition)
    {
        var reference=Surfaces.FirstOrDefault(s=>s.Id==path);if(reference!=null)return reference;
        var byName=Surfaces.FirstOrDefault(s=>Path.GetFileName(s.Material).Equals(Path.GetFileName(path),StringComparison.OrdinalIgnoreCase));if(byName!=null)return byName;
        string name=Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        string? alias=name switch {"asphalt"=>"asphalt_lane","brick"=>"brick_lane","gravel"=>"gravel_lane","mud"=>"mud_lane","panel"=>"panel_lane",_=>null};
        if(alias==null&&name=="surface") {
            string sub=RoadText.Tokens(definition).FirstOrDefault(t=>t.Key.StartsWith("SUBCATEGORY_")).Key??"";
            alias=sub switch {"SUBCATEGORY_ASPHALT"=>"asphalt_lane","SUBCATEGORY_BRICK"=>"brick_lane","SUBCATEGORY_GRAVEL"=>"gravel_lane","SUBCATEGORY_MUD"=>"mud_lane",_=>null};
        }
        return Surfaces.FirstOrDefault(s=>s.Id==alias);
    }
}
