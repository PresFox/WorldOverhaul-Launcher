using System.Globalization;
using System.Text.RegularExpressions;
namespace WorldOverhaul.Injector;

// Editing is detached from live files until a parser-validated Save commits it.
internal sealed class DefinitionDraft
{
    internal readonly InfrastructureDefinition Source;
    internal readonly string Root, Family;
    private string text="";
    internal event Action? TextChanged;
    internal string Text {get=>text;set{if(text==value)return;text=value;TextChanged?.Invoke();}}
    internal byte[]? BareIcon;
    internal byte[]? GeneratedLayoutIcon;
    internal RoadLayoutDraft? Layout;
    internal InfrastructureDefinition? LibrarySource;
    internal (string Path,string Original)? BridgeCatalogueSource;
    internal bool NewDefinition;
    internal bool IsNew=>NewDefinition||LibrarySource!=null;
    internal bool IsEmptyNewRoad=>NewDefinition&&Family=="roads"&&(Layout==null||Layout.Lanes.Count==0);
    internal bool IsEmptyNewLayout=>IsNew&&(Family is "roads" or "road_bridges")&&
        (Layout!=null?Layout.Lanes.Count==0:!RoadText.Tokens(Text).Any(t=>t.Key=="LANE_ADD"));
    internal string AssetFolder=>Path.GetDirectoryName((LibrarySource??Source).Path)!;
    internal Dictionary<string,byte[]> LayoutAssets = new(StringComparer.OrdinalIgnoreCase);
    // Detached source assets survive layout regeneration until an explicit Save.
    internal Dictionary<string,byte[]> ImportedAssets = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string,byte[]> MaterialOriginals = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string,byte[]> BridgeModels = new();
    internal void ResizeBridge(double width) {
        if(Family != "road_bridges")throw new IOException("Only road bridges can be widened.");
        var originals=new Dictionary<string,byte[]>();
        foreach(string key in new[]{"PRIMARY_MODEL","SECONDARY_MODEL","PILLAR_MODEL"}) {string? name=Get(key);if(string.IsNullOrEmpty(name))continue;string path=Configuration.Within(Path.GetDirectoryName(Source.Path)!,name);if(new FileInfo(path).Length>64*1024*1024)throw new IOException("NMF exceeds 64 MiB.");originals[key]=File.ReadAllBytes(path);}
        if(!originals.TryGetValue("PRIMARY_MODEL",out var primary))throw new IOException("Missing primary bridge model.");
        double current=NmfDimensions.Parse(primary).Width;if(current<=0||width<=0)throw new IOException("Bridge width must be positive.");
        double factor=width/current;var staged=new Dictionary<string,byte[]>();
        if(Math.Abs(factor-1)>0.000001)foreach(var model in originals)staged[model.Key]=NmfDimensions.ScaleWidth(model.Value,factor);
        BridgeModels=staged;
    }
    internal bool Dirty => IsNew || Text != Source.Original || BareIcon != null || GeneratedLayoutIcon != null || BridgeModels.Count>0 || MaterialOriginals.Count>0 || Layout?.Changed==true || Layout?.ControlValidation?.Invoke()!=null;
    internal DefinitionDraft(string root,string family,InfrastructureDefinition source) {Root=root;Family=family;Source=source;Text=source.Original;}
    internal static string Label(string key) => key switch { "BRIDGE_MAXIMUM_GRADE" => "Maximum slope (%)", "BRIDGE_MINIMUM_RADIUS" => "Minimum turn radius (m)", "MAX_SPEED" or "MAX_DRIVING_SPEED" => "Maximum speed (km/h)", "MAX_WALKING_SPEED" => "Walking speed (%)", "CAPACITY_MW" => "Capacity (MW)", "SLEEPER_DISTANCE" => "Sleeper spacing (m)", "PILLAR_DISTANCE" or "PILLAR_SPACING" => "Pillar distance (m)", "CENTERLINE_SAMPLE_SPACING" => "Sample spacing (m)", "PLACEMENT_CLEARANCE_RADIUS" => "Clearance radius (m)", "VERTICAL_OFFSET" => "Vertical offset (m)", "MINIMUM_RADIUS" => "Minimum radius (m)", "MAXIMUM_SELECTABLE_RADIUS" => "Maximum selectable radius (m)", "INITIAL_CURVE_RADIUS" => "Initial curve radius (m)", _ => Humanize(key) };
    private static string Humanize(string key) => key switch {
        "NGRAIL_LAYING" => "Narrow-gauge track laying",
        "NGRAIL_WIRING" => "Narrow-gauge wiring",
        _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key.ToLowerInvariant().Replace('_',' '))
    };
    internal string? Get(string key) => InfrastructureDefinitions.Directives(Text).FirstOrDefault(d=>d.Key=="$"+key).Value;
    internal string PreviewText(string? text=null)
    {
        string preview=text??DefinitionPricing.BaseText(this);
        preview=Layout?.NormalizeLightFacing(preview)??preview;
        if(Layout is { } layout&&(layout.Bridge||layout.IsGroundFootpath))preview=layout.WithCrossingDefaults(preview);
        preview=DefinitionFieldContract.WithBridgeDefaults(this,preview);
        if(!NewDefinition||Family is not ("roads" or "road_bridges" or "footpaths"))return preview;
        // The renderer and cost parser require a name and speeds even while the
        // new-road fields are blank. These private fallbacks never fill the inputs
        // or change the definition that Save validates and writes.
        if(string.IsNullOrWhiteSpace(InfrastructureEdit.Value(preview,"NAME_STR"))&&
            string.IsNullOrWhiteSpace(InfrastructureEdit.Value(preview,"NAME")))
            preview=InfrastructureEdit.Set(preview,"NAME_STR",Family switch {"road_bridges"=>"\"Bridge preview\"","footpaths"=>"\"Footpath preview\"",_=>"\"Road preview\""});
        if(InfrastructureEdit.Value(preview,"MAX_DRIVING_SPEED")==null)preview=InfrastructureEdit.Set(preview,"MAX_DRIVING_SPEED",Family=="footpaths"?"35":RoadText.Number(Math.Min(90,Layout?.DrivingSpeedLimit()??90)));
        if(InfrastructureEdit.Value(preview,"MAX_WALKING_SPEED")==null)preview=InfrastructureEdit.Set(preview,"MAX_WALKING_SPEED","100");
        return preview;
    }
    internal void Set(string key,string value)
    {
        if(key=="MAX_DRIVING_SPEED")Layout?.ValidateBridgeSpeed(value);
        if(value.Any(c=>c=='\r'||c=='\n'||c=='#'||c=='"')||value.Contains("//"))throw new IOException("Invalid value for "+Label(key));
        var regex=new Regex(@"^(?<prefix>[ \t]*\$"+Regex.Escape(key)+@"\b)[^\r\n]*",RegexOptions.Multiline|RegexOptions.IgnoreCase);
        if(regex.Matches(Text).Count>1)throw new IOException("Repeated property cannot be edited: "+Label(key));
        // Pricing is derived from the complete selection after the edit. Never
        // subtract one catalogue entry from an old definition's amounts.
        DefinitionCatalogueReferences.ValidateReference(this,key,value);
        string line="$"+key+(value.Length>0?" "+value:"");
        if(regex.IsMatch(Text))Text=regex.Replace(Text,m=> {
            int comment=m.Value.IndexOf('#');
            int slash=m.Value.IndexOf("//",StringComparison.Ordinal);
            if(slash>=0&&(comment<0||slash<comment))comment=slash;
            return line+(comment>=0?" "+m.Value[comment..]:"");
        });
        else Text+=(Text.EndsWith('\n')?"":Newline)+line+Newline;
    }
    internal string Newline => Source.Original.Contains("\r\n")?"\r\n":"\n";
    internal IEnumerable<string> OptionalScalars()=>DefinitionFieldContract.OptionalScalars(Family,Get("FORM"),Flag("SUBCATEGORY_"))
        .Where(key=>Family!="airports"||Get("AIRPORT_KIND")=="RUNWAY"||key is not ("APPROACH_LENGTH" or "APPROACH_HALF_WIDTH" or "APPROACH_RISE" or "APPROACH_HEIGHT" or "MAX_EMPTY_WEIGHT_EXCLUSIVE"));
    internal void Remove(string key)
    {
        if(!Regex.IsMatch(key,@"^[A-Z][A-Z0-9_]*$"))throw new IOException("Invalid setting name.");
        var regex=new Regex(@"(?im)^[ \t]*\$"+Regex.Escape(key)+@"\b[^\r\n]*(?:\r?\n|$)");
        if(regex.Matches(Text).Count>1)throw new IOException("Repeated property cannot be edited: "+Label(key));
        Text=regex.Replace(Text,m=> {
            int hash=m.Value.IndexOf('#'),slash=m.Value.IndexOf("//",StringComparison.Ordinal);
            int comment=hash<0?slash:slash<0?hash:Math.Min(hash,slash);
            return comment<0?"":m.Value[comment..];
        });
    }
    internal void SetPresence(string key,bool enabled)
    {
        if(key!="CURVED_ALIGNMENT"||Family is not ("road_bridges" or "rail_bridges"))
            throw new IOException("Unsupported definition presence flag.");
        if(enabled)Set(key,"");else Remove(key);
    }
    internal void SetRailBridgeSpan(bool enabled,string? value)
    {
        if(Family!="rail_bridges")throw new IOException("Building-to-building spans belong to rail bridges only.");
        if(enabled&&(!double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)||!double.IsFinite(n)||n<0||n>float.MaxValue))
            throw new IOException("Maximum span length must be a finite nonnegative length; zero means unlimited.");
        string before=Text;
        try {
            if(enabled){Set("PILLARS_INSIDE_BUILDINGS_ONLY","");Set("MAX_SPAN_LENGTH",value!.Trim());}
            else {Remove("PILLARS_INSIDE_BUILDINGS_ONLY");Remove("MAX_SPAN_LENGTH");}
        }catch{Text=before;throw;}
    }
    internal string Flag(string prefix) {
        string token=prefix.TrimEnd('_');
        var d=InfrastructureDefinitions.Directives(Text).FirstOrDefault(d=>d.Key=="$"+token||d.Key.StartsWith("$"+prefix,StringComparison.OrdinalIgnoreCase));
        return d.Key==null?"":d.Key=="$"+token?prefix+d.Value.ToUpperInvariant():d.Key.TrimStart('$');
    }
    internal void SetFlag(string prefix,string flag)
    {
        if(!Regex.IsMatch(flag,"^"+Regex.Escape(prefix)+"[A-Z0-9_]+$",RegexOptions.IgnoreCase))throw new IOException("Invalid category.");
        Text=WithFlag(Text,prefix,flag.ToUpperInvariant());
    }
    internal static string WithFlag(string text,string prefix,string flag)
    {
        bool written=false;string nl=text.Contains("\r\n")?"\r\n":"\n";
        string token=Regex.Escape(prefix.TrimEnd('_'));
        text=Regex.Replace(text,@"^[ \t]*\$"+token+@"(?:_[A-Z0-9_]+)?\b[^\r\n]*(?:\r?\n|$)",m=>{
            int hash=m.Value.IndexOf('#'),slash=m.Value.IndexOf("//",StringComparison.Ordinal);
            int comment=hash<0?slash:slash<0?hash:Math.Min(hash,slash);
            string tail=comment<0?"":m.Value[comment..].TrimEnd('\r','\n');
            if(written)return tail.Length==0?"":tail+nl;
            written=true;return "$"+flag+(tail.Length==0?"":" "+tail)+nl;
        },RegexOptions.Multiline|RegexOptions.IgnoreCase);
        return written?text:text+(text.EndsWith('\n')?"":nl)+"$"+flag+nl;
    }
    internal static readonly string[] Scalars=["TIME_BASE","TUNNEL_MINIMUM_SAMPLES","TUNNEL_MINIMUM_SAMPLES_ONE_UNDERGROUND_END","TUNNEL_MINIMUM_SAMPLES_BOTH_UNDERGROUND_ENDS","TUNNEL_UNDERGROUND_APPROACH_THRESHOLD","TUNNEL_UNDERGROUND_APPROACH_LENGTH","WIDTH","SAMPLE_DISTANCE","PORTAL_TERRAIN_THRESHOLD","PILLAR_STACK_LIMIT","MAX_RUN_LENGTH","TRACK_VERTICAL_OFFSET","CROSSING_HEIGHT_TOLERANCE","TEXTURE_V_SCALE","TUNNEL_TUBE_WIDTH","TUNNEL_TUBE_HEIGHT","TUNNEL_MAXIMUM_GRADE","TUNNEL_MAXIMUM_END_DEPTH","TUNNEL_UNDERGROUND_END_DEPTH","TUBE_TEXTURE_U_SCALE","CENTERLINE_SAMPLE_SPACING","PLACEMENT_CLEARANCE_RADIUS","VERTICAL_OFFSET","MINIMUM_RADIUS","MAXIMUM_SELECTABLE_RADIUS","INITIAL_CURVE_RADIUS","MAX_SPEED","MAX_DRIVING_SPEED","MAX_WALKING_SPEED","CAPACITY_MW","CAPACITY","PILLAR_DISTANCE","PILLAR_SPACING","SLEEPER_DISTANCE","BRIDGE_MAXIMUM_GRADE","BRIDGE_MINIMUM_RADIUS","MAX_SLOPE_COMPONENT","MAX_SAMPLE_TURN_ANGLE","MODEL_EXTENT_FACTOR","DECK_VERTICAL_OFFSET","PLACEMENT_CLEARANCE","MESH_WIDTH_FACTOR","EFFECTIVE_RADIUS","NOMINAL_FLOW_SCALE","HEAD_LIMIT","TRANSFER_FACTOR","VISUAL_DIAMETER","PLACEMENT_WIDTH","UNDERGROUND_OFFSET","GRAVITY_HEIGHT_TOLERANCE","PUMP_ENERGY_REFERENCE_RADIUS","TIME_MULTIPLIER","ACTIVE_FROM_YEAR","ACTIVE_BEFORE_YEAR","APPROACH_HALF_WIDTH","APPROACH_HEIGHT","APPROACH_LENGTH","APPROACH_RISE","CARGO_VERTICAL_OFFSET","CARGO_VISUAL_SCALE","CONNECTOR_ANGLE_LIMIT","DEFAULT_CURVE_RADIUS","EARTHWORK_SLOPE_ANGLE","END_LIGHT_COUNT_PER_SIDE","END_LIGHT_SIZE","END_LIGHT_SPACING","END_LIGHT_VERTICAL_OFFSET","FORKLIFT_MAX_SAMPLES","LIGHT_HEIGHT","LIGHT_INTERVAL","LIGHT_SIDE_OFFSET","MAX_CROSS_SLOPE_ANGLE","MAX_CURVE_RADIUS","MAX_EMPTY_WEIGHT_EXCLUSIVE","MAX_END_HEIGHT","MAX_ROUTE_LENGTH","MAX_SAMPLES","MIN_CURVE_RADIUS","MIN_HEIGHT","MIN_LENGTH","MIN_TERRAIN_CLEARANCE","PILLAR_END_CLEARANCE","PILLAR_FOOTPRINT_FACTOR","PILLAR_INTERVAL_COUNT","PILLAR_VERTICAL_OFFSET","PORTAL_MAX_DEPTH","PRESSURE_RESEARCH_MULTIPLIER","ROPE_HALF_WIDTH_HEAVY","ROPE_HALF_WIDTH_LIGHT","SAG_COEFFICIENT","SIDE_LIGHT_SIZE","SIDE_LIGHT_VERTICAL_OFFSET","TUNNEL_APPROACH_LENGTH","TUNNEL_BOTTOM_OFFSET","TUNNEL_MINIMUM_CHORD_BOTH_UNDERGROUND_ENDS","TUNNEL_MINIMUM_CHORD_LENGTH","TUNNEL_MINIMUM_CHORD_ONE_UNDERGROUND_END","TUNNEL_MINIMUM_COVER"];
    internal static bool IsBridgeLimit(string key)=>key is "BRIDGE_MAXIMUM_GRADE" or "BRIDGE_MINIMUM_RADIUS";
    internal void SetBridgeLimit(string key,string? value)
    {
        if(Family!="road_bridges"||!IsBridgeLimit(key))throw new IOException("Bridge limits belong to road bridges or shared rail classes.");
        if(string.IsNullOrWhiteSpace(value)) {
            Text=Regex.Replace(Text,@"(?m)^[ \t]*\$"+key+@"\b[^\r\n]*(?:\r?\n|$)",m=>{
                int comment=m.Value.IndexOf('#'),slash=m.Value.IndexOf("//",StringComparison.Ordinal);
                if(slash>=0&&(comment<0||slash<comment))comment=slash;
                return comment<0?"":m.Value[comment..];
            });return;
        }
        if(!double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out double number)||!double.IsFinite(number)||number>float.MaxValue||number<0||(key=="BRIDGE_MINIMUM_RADIUS"&&number==0))throw new IOException("Invalid "+Label(key));
        Set(key,value.Trim());
    }
    internal bool IsBasic(string key)=> key is "MAX_SPEED" or "MAX_DRIVING_SPEED" or "MAX_WALKING_SPEED" or "CAPACITY_MW" or "CAPACITY" or "EFFECTIVE_RADIUS" or "NOMINAL_FLOW_SCALE" || (Family is "road_bridges" or "rail_bridges" && key is "PILLAR_DISTANCE" or "PILLAR_SPACING");
    internal static string? Extension(string key)=>key.Contains("BLUEPRINT")?null:key.EndsWith("TEXTURE")?".dds":key.EndsWith("MATERIAL")?".mtl":key.EndsWith("MODEL")?".nmf":null;
    internal RailClassEntry? ReadRailClass(string? id = null)
    {
        string path = Path.Combine(Root, "rails", "profiles", "rail_classes.ini");
        return File.Exists(path) ? RailClassLibrary.Parse(File.ReadAllText(path))
            .FirstOrDefault(entry => entry.Id.Equals(id ?? Get("RAIL_CLASS"), StringComparison.OrdinalIgnoreCase)) : null;
    }

    internal void ApplyRailClass(RailClassEntry railClass, RailBridgeTypeEntry? bridgeType, bool initializeSpeed = false, bool updateRecipe = true)
    {
        if (Get("RAIL_CLASS") is { Length: > 0 } current && !current.Equals(railClass.Id, StringComparison.OrdinalIgnoreCase) &&
            !MainWindow.SharesUpgradeCategory(railClass, ReadRailClass(current)))
            throw new IOException("Choose a rail class in the same upgrade category as " + current + ".");
        string next = InfrastructureEdit.Set(Text, "RAIL_CLASS", railClass.Id);
        if (updateRecipe)
            next = RailConstructionRecipe.Update(this, next);
        Text = ApplyRailSelection(next, railClass, bridgeType, initializeSpeed);
    }

    internal void Electrify(bool electric) => Electrify(electric ? "OVERHEAD" : "NONE");

    internal void Electrify(string powerMode, RailBridgeTypeEntry? bridgeType = null)
    {
        if (Family is not ("rails" or "rail_bridges")) return;
        string next = InfrastructureEdit.Set(Text, "POWER_MODE", powerMode);
        var railClass = ReadRailClass();
        next = RailConstructionRecipe.Update(this, next);
        Text = ApplyRailSelection(next, railClass, bridgeType);
    }

    string ApplyRailSelection(string text, RailClassEntry? railClass, RailBridgeTypeEntry? bridgeType, bool initializeSpeed = false)
    {
        string? form = InfrastructureEdit.Value(text, "FORM")?.ToUpperInvariant();
        string prefix = Family == "rail_bridges" ? "CATEGORY_RAIL_BRIDGE_" : form == "TUNNEL" ? "CATEGORY_RAIL_TUNNEL_" : "CATEGORY_RAIL_";
        string? suffix = InfrastructureEdit.Value(text, "RAIL_CLASS")?.ToUpperInvariant() switch {
            "CONVENTIONAL_WOOD" or "CONVENTIONAL_CONCRETE" => "CONVENTIONAL",
            "MAGLEV" or "HSR" => "HSR",
            "NARROW_GAUGE" => "NARROW_GAUGE",
            "METRO" => "METRO",
            "MONORAIL" => "MONORAIL",
            _ => null
        };
        if (suffix != null && Flag("CATEGORY_") != prefix + suffix)
            text = WithFlag(text, "CATEGORY_", prefix + suffix);
        string subcategory = InfrastructureEdit.Value(text, "POWER_MODE")?.ToUpperInvariant() is "OVERHEAD" or "INTEGRATED"
            ? "SUBCATEGORY_ELECTRIC" : "SUBCATEGORY_FUEL";
        if (Flag("SUBCATEGORY_") != subcategory) text = WithFlag(text, "SUBCATEGORY_", subcategory);
        return ClampRailSpeed(text, railClass, bridgeType, initializeSpeed);
    }

    internal static string ClampRailSpeed(string text, RailClassEntry? railClass, RailBridgeTypeEntry? bridgeType, bool initializeSpeed = false)
    {
        double? limit = railClass == null ? null : MainWindow.RailClassMaximumTrackSpeed(railClass);
        if (bridgeType?.MaxSpeedKmh is {} typeLimit) limit = limit is {} classLimit ? Math.Min(typeLimit, classLimit) : typeLimit;
        if (limit is not {} maximum) return text;
        string? speed = RoadText.Get(text, "MAX_SPEED");
        string limitText = maximum.ToString("R", CultureInfo.InvariantCulture);
        if (initializeSpeed && string.IsNullOrWhiteSpace(speed))
            return InfrastructureEdit.Set(BridgeStructure.Remove(text, "MAX_SPEED"), "MAX_SPEED", limitText);
        if (double.TryParse(speed, NumberStyles.Float, CultureInfo.InvariantCulture, out double current) && current > maximum)
            return InfrastructureEdit.Set(text, "MAX_SPEED", limitText);
        return text;
    }
    internal IEnumerable<string> OtherDefinitions()=>Directory.Exists(Path.GetDirectoryName(Source.Path))?Directory.EnumerateFiles(Path.GetDirectoryName(Source.Path)!,"*.ini")
        .Where(p=>!Path.GetFullPath(p).Equals(Path.GetFullPath(Source.Path),StringComparison.OrdinalIgnoreCase)&&InfrastructureDefinitions.Directives(File.ReadAllText(p)).Any(d=>d.Key=="$INTERNAL_NAME")):[];
    internal string BasicIconName=>"icon_basic.png";
    internal bool IsRoadRamp=>(Family is "roads" or "road_bridges")&&Get("IS_RAMP")!=null;
    internal bool UsesRoadIconBase=>Family=="road_tunnels"||IsRoadRamp;
    internal byte[] PrepareBareIcon() => DefinitionIcon.Prepare(LoadBare(),
        keepFrame: RailDefinitionKind.IsElevatedGuideway(Family,Get("RAIL_CLASS")));
    internal byte[] LoadBare() {
        if(BareIcon!=null)return BareIcon;
        string basic=Configuration.Within(AssetFolder,BasicIconName);
        if(File.Exists(basic))return File.ReadAllBytes(basic);
        if(File.Exists(Source.Icon))return File.ReadAllBytes(Source.Icon);
        string runtime=Directory.GetParent(Root)!.Parent!.FullName,media=Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet");
        string name=Get("ICON")??throw new IOException("Definition icon is missing.");
        foreach(string folder in new[]{Path.Combine(runtime,"vfx/infrastructure"),Path.Combine(media,"paths"),Path.Combine(media,"editor/models"),Path.Combine(media,"editor"),Path.Combine(media,"buildings"),media}) {
            string file=Configuration.Within(folder,name);if(File.Exists(file))return File.ReadAllBytes(file);
        }
        throw new IOException("Definition icon is missing: "+name);
    }
    private static void WriteIcon(string path,byte[] bytes) {if(File.Exists(path)){if(!File.ReadAllBytes(path).SequenceEqual(bytes))throw new IOException("Review icon conflict.");return;}using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write);file.Write(bytes);}
    internal string Save()
    {
        return DefinitionSave.Prepare(this).Commit();
    }
    internal Task<string> SaveAsync()
    {
        var prepared=DefinitionSave.Prepare(this);
        return Task.Run(prepared.Commit);
    }
    internal string ValidateSave()
    {
        if(NewDefinition&&Family is not ("roads" or "road_bridges")&&string.IsNullOrWhiteSpace(Get("NAME_STR")))
            throw new IOException("Enter a name before saving.");
        if(NewDefinition&&Family=="road_bridges"&&!BridgeCreation.ValidName(Get("NAME_STR")))
            throw new IOException("Enter a bridge name in Settings before saving.");
        if(NewDefinition&&Family is "roads" or "road_bridges" or "footpaths") {
            if(string.IsNullOrWhiteSpace(Get("NAME_STR")))throw new IOException("Enter a road name before saving.");
            if(!DefinitionFieldContract.ValidNumber("MAX_DRIVING_SPEED",Get("MAX_DRIVING_SPEED")))throw new IOException("Enter a maximum driving speed greater than zero before saving.");
            if(Layout?.Lanes.Any(l=>l.Pedestrians)==true&&!DefinitionFieldContract.ValidNumber("MAX_WALKING_SPEED",Get("MAX_WALKING_SPEED")))
                throw new IOException("Enter a walking speed greater than zero for the pedestrian lanes before saving.");
        }
        foreach(var original in MaterialOriginals)
            if(!File.ReadAllBytes(Configuration.Within(AssetFolder,original.Key)).SequenceEqual(original.Value))
                throw new IOException("Sleeper material changed outside the editor. Reopen the railway before saving.");
        if(OtherDefinitions().Any())throw new IOException("Each definition must have its own folder. Move this definition and its assets into a separate folder before saving.");
        Layout?.ValidateSave();
        if (Family == "rail_bridges" && !RailDefinitionKind.IsGuidewayClass(Get("RAIL_CLASS")) &&
            RailBridgeClearance.Calculate(this).WidthError(RailBridgeWidth.Read(this).WidthMetres) is {} widthError)
            throw new IOException(widthError);
        RailBridgeTypeApplication.ValidateSelectedType(this);
        string candidate=DefinitionPricing.BaseText(this);
        // Catalogue-owned families have no editable definition recipe.
        if(Family is not ("conveyors" or "factory_connections")&&Get("INSTANT_CONSTRUCTION")==null&&!ConstructionResourceEdits.HasWorkers(candidate))
            throw new IOException("The selected catalogue entries need construction phases with positive workdays.");
        if(Family=="fences") {
            // The native fence reader supplies these values when a definition omits them.
            double Number(string key,double fallback) {
                if(Get(key) is not {} text)return fallback;
                if(!DefinitionFieldContract.ValidNumber(key,text))throw new IOException("Invalid "+Label(key));
                return double.Parse(text,CultureInfo.InvariantCulture);
            }
            Number("PLACEMENT_CLEARANCE",0.5);Number("CENTERLINE_SAMPLE_SPACING",2);Number("VERTICAL_OFFSET",-0.05);
            double initial=Number("INITIAL_CURVE_RADIUS",10);
            if(Number("MINIMUM_RADIUS",0.1)>initial||initial>Number("MAXIMUM_SELECTABLE_RADIUS",200))
                throw new IOException("Fence radii must satisfy minimum ≤ initial ≤ maximum.");
        }
        return candidate;
    }
    internal string SaveReview()
    {
        string candidate=ValidateSave();
        string path=Configuration.Within(Root,Path.GetRelativePath(Root,Source.Path));
        if(File.ReadAllText(path)!=Source.Original)throw new IOException("The definition changed outside the editor. Reopen it before saving.");
        string text=RoadLayoutDraft.WithPoleDefaults(InfrastructureEdit.WithModifier(candidate,InfrastructureEdit.Modifier(candidate)));
        text=Layout?.NormalizeLightFacing(text)??text;
        if(Family=="roads"&&Get("PLACEMENT_CLEARANCE")==null)
            text=InfrastructureEdit.Set(text,"PLACEMENT_CLEARANCE",DefinitionFieldContract.RoadClearanceDefault);
        if(Family=="roads"&&Get("MAX_SLOPE_COMPONENT")==null)
            text=InfrastructureEdit.Set(text,"MAX_SLOPE_COMPONENT",DefinitionFieldContract.RoadSlopeDefault);
        if(Layout is {} crossingLayout)text=crossingLayout.WithCrossingDefaults(text);
        if(Family=="roads")text=RoadLayoutDraft.WithAutomaticRoadClassification(text);
        if(Layout is {Bridge:true} bridgeLayout) {
            text=bridgeLayout.WithAutomaticBridgeClassification(DefinitionFieldContract.WithBridgeDefaults(this,text));
            GeneratedLayoutIcon=RoadLayoutRenderer.BridgeIcon(this,text,bridgeLayout.BridgeType?.IconStamp);
        }
        string destination=Path.Combine(Path.GetDirectoryName(path)!,Path.GetFileNameWithoutExtension(path)+"_injector.bak");
        // Content-addressed review PNGs preserve live icon.png and icon_basic.png.
        byte[]? reviewIcon=UsesRoadIconBase?RoadLayoutRenderer.RenderStructure(this,text).Icon:GeneratedLayoutIcon;
        if(reviewIcon!=null) {
            string icon="layout_"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(reviewIcon))[..16].ToLowerInvariant()+"_icon.png";
            WriteIcon(Configuration.Within(Path.GetDirectoryName(path)!,icon),reviewIcon);
            text=InfrastructureEdit.Set(text,"ICON",icon);
        } else if(BareIcon!=null || Get("POWER_MODE")!=InfrastructureEdit.Value(Source.Original,"POWER_MODE")) {
            byte[] bare=PrepareBareIcon();
            string runtime=Directory.GetParent(Root)!.Parent!.FullName;
            byte[] composite=Get("POWER_MODE") is "OVERHEAD" or "INTEGRATED"?DefinitionIcon.Overlay(bare,File.ReadAllBytes(Path.Combine(runtime,"vfx/infrastructure/icon_overlays/electric.png"))):bare;
            string stem=Path.GetFileNameWithoutExtension(path)+"_injector_";
            string hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(composite))[..12];
            string icon=stem+hash+"_icon.png",basic=stem+hash+"_icon_basic.png";
            WriteIcon(Configuration.Within(Path.GetDirectoryName(path)!,icon),composite);
            WriteIcon(Configuration.Within(Path.GetDirectoryName(path)!,basic),bare);
            text=InfrastructureEdit.Set(text,"ICON",icon);
        }
        foreach(var model in BridgeModels) {
            string filename="bridge_"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(model.Value))[..16].ToLowerInvariant()+".nmf";
            WriteIcon(Configuration.Within(Path.GetDirectoryName(path)!,filename),model.Value);
            text=InfrastructureEdit.Set(text,model.Key,filename);
        }
        // Explicit test/review exports remain detached from live assets. Normal
        // saves use DefinitionSave and retain asset filenames instead.
        var reviewNames=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string ReviewAsset(string name) {
            if(reviewNames.TryGetValue(name,out var found))return found;
            byte[] bytes=LayoutAssets[name];
            if(Path.GetExtension(name).Equals(".mtl",StringComparison.OrdinalIgnoreCase)) {
                string material=System.Text.Encoding.UTF8.GetString(bytes);
                material=Regex.Replace(material,@"(?mi)^([ \t]*\$TEXTURE_(?:NOMIP_)?MTL[ \t]+\d+[ \t]+)(\S+)",m=>m.Groups[1].Value+(LayoutAssets.ContainsKey(m.Groups[2].Value)?ReviewAsset(m.Groups[2].Value):m.Groups[2].Value));
                bytes=System.Text.Encoding.UTF8.GetBytes(material);
            }
            string renamed="layout_"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..16].ToLowerInvariant()+Path.GetExtension(name);
            WriteIcon(Configuration.Within(Path.GetDirectoryName(path)!,renamed),bytes);reviewNames[name]=renamed;return renamed;
        }
        foreach(string name in LayoutAssets.Keys)ReviewAsset(name);
        text=Regex.Replace(text,@"(?<!\S)[^\s]+",m=>reviewNames.GetValueOrDefault(m.Value,m.Value));
        bool bom=File.ReadAllBytes(path).AsSpan().StartsWith(new byte[]{239,187,191});
        Configuration.SaveAtomic(destination,(bom?"\uFEFF":"")+text,File.Exists(destination)?File.ReadAllText(destination):null);
        return destination;
    }
}
