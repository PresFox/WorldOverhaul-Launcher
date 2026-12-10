using System.Text.Json;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

// Card metadata and creation templates share one installation-owned catalogue.
// The blank INI supplies editable defaults; the selected catalogue entry supplies
// required assets/geometry and the structural construction recipe.
internal static class BridgePresetCatalogue
{
    private static readonly string[] GeometryTokens=["FORM","CONVERSION_GROUP","CURVED_ALIGNMENT","PLACEMENT_CLEARANCE",
        "CROSSING_HEIGHT_TOLERANCE","DECK_VERTICAL_OFFSET","SURFACE_VERTICAL_OFFSET","MESH_WIDTH_FACTOR","PILLAR_DISTANCE","PILLAR_SPACING",
        "PILLAR_END_CLEARANCE","PILLAR_VERTICAL_OFFSET","MIN_HEIGHT","MAX_END_HEIGHT","MIN_LENGTH",
        "BRIDGE_MINIMUM_RADIUS","BRIDGE_MAXIMUM_GRADE","MAX_SLOPE_COMPONENT","MAX_SAMPLE_TURN_ANGLE",
        "ALLOW_MERGE","SIDE_OFFSETS"];
    private static readonly HashSet<string> RequiredTokens=new(
        GeometryTokens.Concat(BridgeStructure.ModelTokens).Concat(BridgeStructure.ModelTokens.Select(key=>key.Replace("MODEL","MATERIAL"))),
        StringComparer.Ordinal);

    internal static List<RoadBridgePreset> Read(string runtime)
    {
        string root=Configuration.Within(runtime,"vfx/infrastructure/content/road_bridges");
        string path=Configuration.Within(root,"bridges.json");
        if(!File.Exists(path))return [];
        string catalogueText=RoadText.BoundedText(path);
        using var document=JsonDocument.Parse(catalogueText,new JsonDocumentOptions {AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip});
        double standardWidth=Limit(document.RootElement,"standard_width_m")??throw new IOException("Bridge catalogue is missing standard_width_m.");
        var result=new List<RoadBridgePreset>();
        var native=NativeDefinitions(runtime);
        foreach(var item in document.RootElement.GetProperty("bridges").EnumerateArray()) {
            string directory=Text(item,"directory"),folder=RoadCatalogue.Local(root,directory);
            string id=Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
            if(!Regex.IsMatch(id,@"^[A-Za-z0-9_-]+$")||result.Any(p=>p.Id==id))throw new IOException("Invalid or repeated bridge identity: "+id);
            string definition=RoadText.Asset(folder,Text(item,"definition_template"));
            string original=RoadText.BoundedText(definition);
            string template=WithRequiredTokens(original,item.GetProperty("requiredToken"));
            string surfaceOffset=RoadText.Get(template,"SURFACE_VERTICAL_OFFSET")??"0";
            if(!DefinitionFieldContract.ValidNumber("SURFACE_VERTICAL_OFFSET",surfaceOffset))
                throw new IOException("Bridge surface vertical offset must be a finite number: "+id);
            // Materialize the default so changing away from a raised surface
            // cannot retain the previously selected bridge's offset.
            template=InfrastructureEdit.Set(template,"SURFACE_VERTICAL_OFFSET",surfaceOffset);
            var models=new Dictionary<string,string>();var materials=new Dictionary<string,string>();
            foreach(string key in BridgeStructure.ModelTokens) {
                string? model=RoadText.Get(template,key);
                if(string.IsNullOrWhiteSpace(model))continue;
                string materialKey=key.Replace("MODEL","MATERIAL");
                string material=RoadText.Get(template,materialKey)??throw new IOException("Bridge template is missing $"+materialKey);
                models[key]=RoadText.Asset(folder,model);materials[materialKey]=RoadText.Asset(folder,material);
            }
            foreach(string key in new[]{"PRIMARY_MODEL","SECONDARY_MODEL","PILLAR_MODEL"})
                if(!models.ContainsKey(key))throw new IOException("Bridge template is missing $"+key);
            foreach(string asset in models.Values.Concat(materials.Values))
                if(!File.Exists(asset))throw new IOException("Missing bridge template asset: "+asset);
            var geometry=new Dictionary<string,string>();
            foreach(string key in GeometryTokens) {
                string? value=RoadText.Get(template,key);
                if(value!=null&&(value.Length>0||key is "ALLOW_MERGE" or "CURVED_ALIGNMENT"))geometry[key]=value;
            }
            geometry["CONVERSION_GROUP"]=id;
            var reference=native.FirstOrDefault(d=>RoadText.Get(d.Original,"CONVERSION_GROUP")==id)
                ??native.FirstOrDefault(d=>Path.GetFileName(RoadText.Get(d.Original,"PRIMARY_MODEL"))==Path.GetFileName(models["PRIMARY_MODEL"]));
            var deck=NmfReader.Read(models["PRIMARY_MODEL"]).Bounds;
            double width=deck.Max.X-deck.Min.X;
            if(!double.IsFinite(width)||width<=0)throw new IOException("Bridge template has no positive deck width: "+id);
            if(models.TryGetValue("PRIMARY_MODEL_SIDE",out var sideModel)&&!geometry.ContainsKey("SIDE_OFFSETS"))
                geometry["SIDE_OFFSETS"]=SideOffsets(native,models["PRIMARY_MODEL"],sideModel,deck);
            BridgeStructure.ValidateSides(geometry,models,materials);
            var phases=RoadCatalogue.Phases(item).Select((phase,index)=>phase with {Occurrence=index,Role="bridge structure"}).ToList();
            string nl=template.Contains("\r\n")?"\r\n":"\n";
            template=ConstructionResourceEdits.Phases.Replace(template,"");
            template+=(template.EndsWith('\n')?"":nl)+string.Concat(phases.Select(phase=>phase.Write(nl)));
            var defaults=new Dictionary<string,string>();
            foreach(string key in DefinitionFieldContract.BridgeDefaultKeys) {
                string? value=RoadText.Get(template,key);
                if(string.IsNullOrWhiteSpace(value)&&reference!=null)value=RoadText.Get(reference.Original,key);
                if(!string.IsNullOrWhiteSpace(value)&&DefinitionFieldContract.ValidNumber(key,value))defaults[key]=value;
            }
            result.Add(new(id,Text(item,"name"),folder,models,materials,geometry,width,phases,RoadText.Asset(folder,Text(item,"source_icon"))) {
                DefinitionFile=definition,DefinitionOriginal=original,DefinitionText=template,CatalogueSource=(path,catalogueText),
                CataloguePreview=item.TryGetProperty("preview",out var preview) && preview.ValueKind==JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(preview.GetString()) ? Configuration.Within(folder,preview.GetString()!) : null,
                EditorDefaults=defaults,
                IconStamp=item.TryGetProperty("icon_stamp",out var stamp)&&stamp.ValueKind!=JsonValueKind.Null
                    ?RoadText.Asset(folder,stamp.GetString()??""):null,
                MaterialName=Text(item,"material"),BridgeType=Text(item,"bridge_type"),
                StandardWidthMetres=standardWidth,WidthCostFactor=Limit(item,"width_cost_factor",allowZero:true),
                MaxWidthMetres=Limit(item,"max_width_m"),UsableDeck=UsableDeck(item),MaxSpeedKmh=Limit(item,"max_speed_kmh"),
                CanMergeAndSplit=item.TryGetProperty("can_merge_and_split",out var merge)&&merge.ValueKind==JsonValueKind.True,
                CanCarryTramsAndTrolleys=item.TryGetProperty("can_carry_trams_and_trolleys",out var electric)&&electric.ValueKind==JsonValueKind.True
            });
        }
        return result;
    }

    internal static InfrastructureDefinition[] NativeDefinitions(string runtime) =>
        InfrastructureDefinitions.Read(Path.Combine(runtime,"config/infrastructure"),"road_bridges")
            .Where(d=>Path.GetRelativePath(Path.Combine(runtime,"config/infrastructure/road_bridges"),d.Path).Replace('\\','/').StartsWith("native/",StringComparison.OrdinalIgnoreCase)).ToArray();

    internal static string SideOffsets(IEnumerable<InfrastructureDefinition> native,string deckModel,string sideModel,
        WorldOverhaul.BuildingEditor.Viewport.Bounds3 deck)
    {
        // Prefer the placement authored for this deck and railing pair. Gross bounds
        // can include mesh tips beyond the usable slab. Both rails use the same mesh.
        var sideReference=native.FirstOrDefault(d=>
            string.Equals(Path.GetFileName(RoadText.Get(d.Original,"PRIMARY_MODEL")),Path.GetFileName(deckModel),StringComparison.OrdinalIgnoreCase)&&
            string.Equals(Path.GetFileName(RoadText.Get(d.Original,"PRIMARY_MODEL_SIDE")),Path.GetFileName(sideModel),StringComparison.OrdinalIgnoreCase)&&
            !string.IsNullOrWhiteSpace(RoadText.Get(d.Original,"SIDE_OFFSETS")));
        if(sideReference!=null)return RoadText.Get(sideReference.Original,"SIDE_OFFSETS")!;
        var side=NmfReader.Read(sideModel).Bounds;
        return RoadText.Number(deck.Min.X-side.Min.X)+" "+RoadText.Number(deck.Max.X-side.Max.X);
    }

    private static string WithRequiredTokens(string template,JsonElement tokens)
    {
        string nl=template.Contains("\r\n")?"\r\n":"\n";
        foreach(var token in tokens.EnumerateObject()) {
            string key=token.Name.TrimStart('$');
            // Catalogues may carry settings for newer consumers. Ignore unknown
            // keys, including structured values, before interpreting their value.
            if(!RequiredTokens.Contains(key))continue;
            string? value=token.Value.ValueKind switch {
                JsonValueKind.True=>"",JsonValueKind.False or JsonValueKind.Null=>null,
                JsonValueKind.String=>token.Value.GetString(),
                JsonValueKind.Number=>RoadText.Number(token.Value.GetDouble()),
                _=>throw new IOException("Invalid value for bridge token "+token.Name)
            };
            if(value!=null&&value.Any(c=>c=='\r'||c=='\n'))throw new IOException("Invalid line break in bridge token "+token.Name);
            template=BridgeStructure.Remove(template,key);
            if(value!=null)template+=(template.EndsWith('\n')?"":nl)+"$"+key+(value.Length>0?" "+value:"")+nl;
        }
        return template;
    }

    private static string Text(JsonElement item,string key)=>item.GetProperty(key).GetString()??throw new IOException("Bridge catalogue is missing "+key);
    private static double UsableDeck(JsonElement item)
    {
        if(!item.TryGetProperty("usableDeck",out var value))return 1;
        if(value.ValueKind!=JsonValueKind.Number||!value.TryGetDouble(out double fraction)||
            !double.IsFinite(fraction)||fraction<=0||fraction>1)
            throw new IOException("Bridge catalogue usableDeck must be a number greater than zero and at most one.");
        return fraction;
    }
    private static double? Limit(JsonElement item,string key,bool allowZero=false)
    {
        if(!item.TryGetProperty(key,out var value)||value.ValueKind==JsonValueKind.Null)return null;
        double number=value.GetDouble();
        if(!double.IsFinite(number)||number<0||(!allowZero&&number==0))throw new IOException("Bridge catalogue has an invalid "+key);
        return number;
    }
}
