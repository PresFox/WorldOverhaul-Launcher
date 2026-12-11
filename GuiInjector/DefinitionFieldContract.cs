using System.Globalization;

namespace WorldOverhaul.Injector;

// Editor affordances for optional fields in the launcher-owned native reader.
// The native save validator remains authoritative for combinations and assets.
internal static class DefinitionFieldContract
{
    private static readonly string[] Curve=["MINIMUM_RADIUS","INITIAL_CURVE_RADIUS","MAXIMUM_SELECTABLE_RADIUS"];
    private static readonly string[] Bridge=["MAX_END_HEIGHT","MIN_HEIGHT","PILLAR_END_CLEARANCE","DECK_VERTICAL_OFFSET","MESH_WIDTH_FACTOR","CROSSING_HEIGHT_TOLERANCE"];
    private static readonly string[] Tunnel=["TUNNEL_MINIMUM_COVER","TUNNEL_APPROACH_LENGTH","PORTAL_TERRAIN_THRESHOLD","TUNNEL_BOTTOM_OFFSET","TUNNEL_TUBE_WIDTH","TUNNEL_TUBE_HEIGHT","TUNNEL_MAXIMUM_GRADE","TUNNEL_MAXIMUM_END_DEPTH","TUNNEL_UNDERGROUND_END_DEPTH","TUBE_TEXTURE_U_SCALE"];
    // Road manager placement fallbacks (registry_queries::NativePlacement),
    // plus validator_rules::DeriveKinkAngleLimit for an omitted turn limit.
    // Displaying defaults must not author overrides. Clearance and maximum slope
    // are explicit editor defaults requested by the user, materialised on Save.
    internal const string RoadClearanceDefault="0.5";
    internal const string RoadSlopeDefault="0.225";
    internal static readonly string[] BridgeDefaultKeys=["CROSSING_HEIGHT_TOLERANCE","BRIDGE_MAXIMUM_GRADE","BRIDGE_MINIMUM_RADIUS","MIN_HEIGHT","MAX_END_HEIGHT","PILLAR_END_CLEARANCE"];
    internal static bool CurvedBridge(DefinitionDraft draft)=>draft.Layout?.BridgeType is {} type
        ?type.BridgeType.Equals("curved",StringComparison.OrdinalIgnoreCase):draft.Get("CURVED_ALIGNMENT")!=null;
    internal static string? BridgeDefault(DefinitionDraft draft,string key)
    {
        if(draft.Layout?.BridgeType?.EditorDefaults.TryGetValue(key,out var configured)==true)return configured;
        // Editor defaults follow the installed native bridge definitions; fields
        // absent there use the structure planner's defaults. No radius cap is invented.
        return key switch {
            "CROSSING_HEIGHT_TOLERANCE" or "MIN_HEIGHT"=>"0",
            "MAX_END_HEIGHT"=>"35",
            "BRIDGE_MINIMUM_RADIUS"=>"17",
            "BRIDGE_MAXIMUM_GRADE"=>"19.35252383",
            "PILLAR_END_CLEARANCE"=>CurvedBridge(draft)||(draft.Get("MAINTYPE")=="10"&&draft.Get("SUBTYPE")=="4")?"0":"10",
            _=>null
        };
    }
    internal static string WithBridgeDefaults(DefinitionDraft draft,string text)
    {
        if(draft.Family!="road_bridges"||draft.Get("IS_RAMP")!=null)return text;
        foreach(string key in BridgeDefaultKeys) {
            if(key=="BRIDGE_MINIMUM_RADIUS"&&!CurvedBridge(draft))continue;
            if(string.IsNullOrWhiteSpace(InfrastructureEdit.Value(text,key))&&BridgeDefault(draft,key) is {} value)
                text=InfrastructureEdit.Set(text,key,value);
        }
        return text;
    }
    internal static string RoadSlopeDisplay(string component)
    {
        if(!double.TryParse(component,NumberStyles.Float,CultureInfo.InvariantCulture,out double value)||!double.IsFinite(value)||value<0)return component;
        if(value>=1)return "Unlimited";
        return (100*value/Math.Sqrt(1-value*value)).ToString("0.###",CultureInfo.InvariantCulture);
    }
    internal static bool TryRoadSlopeComponent(string text,out string component)
    {
        component="";
        if(!double.TryParse(text.Trim().TrimEnd('%').TrimEnd(),NumberStyles.Float,CultureInfo.InvariantCulture,out double percent)||!double.IsFinite(percent)||percent<0||percent>float.MaxValue)return false;
        double grade=percent/100;
        double value=grade/Math.Sqrt(1+grade*grade);
        if(!double.IsFinite(value)||(float)value>=1)return false;
        component=value.ToString("R",CultureInfo.InvariantCulture);
        return true;
    }
    internal static string? RoadDefault(DefinitionDraft draft,string key)
    {
        if(draft.Family=="road_bridges")return BridgeDefault(draft,key);
        double Number(string token,double fallback)=>double.TryParse(draft.Get(token),NumberStyles.Float,CultureInfo.InvariantCulture,out double n)&&double.IsFinite(n)?n:fallback;
        double minimum=Number("MINIMUM_RADIUS",Number("MAINTYPE",0)==8?9:17);
        double maximum=Math.Max(minimum,Number("MAXIMUM_SELECTABLE_RADIUS",2500));
        double? value=key switch {
            "MINIMUM_RADIUS"=>Number("MAINTYPE",0)==8?9:17,
            "INITIAL_CURVE_RADIUS"=>Math.Clamp(25,minimum,maximum),
            "MAXIMUM_SELECTABLE_RADIUS"=>Math.Max(minimum,2500),
            "MAX_SAMPLE_TURN_ANGLE"=>2*Math.Asin(Math.Min(1,Number("SAMPLE_DISTANCE",4)/(2*minimum))),
            "EARTHWORK_SLOPE_ANGLE"=>0.1,
            "MAX_CROSS_SLOPE_ANGLE"=>0.25,
            _=>null
        };
        return key switch {
            "MAX_SLOPE_COMPONENT"=>RoadSlopeDisplay(RoadSlopeDefault),
            "PLACEMENT_CLEARANCE"=>RoadClearanceDefault,
            _=>value?.ToString("0.#######",CultureInfo.InvariantCulture)
        };
    }
    internal static string? RoadHelp(string key)=>key switch {
        "DefinitionName"=>"The road name shown in the construction menu.",
        "Category"=>"The road's main classification and group in the construction menu. Choose the group that matches its intended use.",
        "Subcategory"=>"The road's subgroup within its main category, used to organise the construction menu.",
        "MAX_SPEED" or "MAX_DRIVING_SPEED"=>"Maximum driving speed in kilometres per hour. A vehicle's own speed limit and traffic conditions can make it travel more slowly.",
        "MAX_WALKING_SPEED"=>"Pedestrian walking speed as a percentage of normal speed. 100 means normal speed; lower values slow pedestrians on this road.",
        "MINIMUM_RADIUS"=>"Smallest allowed curve radius in metres. Larger values require gentler bends.",
        "INITIAL_CURVE_RADIUS"=>"Starting curve radius in metres when selecting a curve in the road builder. It must be between the minimum and maximum selectable radii.",
        "MAXIMUM_SELECTABLE_RADIUS"=>"Largest curve radius offered by the road builder, in metres. A larger radius gives a gentler curve; this is not a road-length limit.",
        "PLACEMENT_CLEARANCE"=>"The amount of clearance other infrastructure will keep from this road",
        "MAX_SLOPE_COMPONENT"=>"Maximum uphill or downhill slope. A slope of 10% rises or falls 10 metres for every 100 metres measured horizontally. Clear the field to restore the default of 23.092%.",
        "BRIDGE_MAXIMUM_GRADE"=>"Maximum bridge slope. A slope of 10% rises or falls 10 metres over 100 metres measured horizontally. Zero permits only level bridges. Leave empty to use the bridge type's default.",
        "BRIDGE_MINIMUM_RADIUS"=>"Smallest allowed horizontal curve radius, in metres. Larger values require gentler bends. Leave empty to use the bridge type's default.",
        "CROSSING_HEIGHT_TOLERANCE"=>"Extra vertical range, in metres, used to detect nearby infrastructure crossings. Zero adds no extra range.",
        "MIN_HEIGHT"=>"Minimum bridge-end height above the local ground or water level, in metres. Zero removes this minimum.",
        "MAX_END_HEIGHT"=>"Maximum selectable height of a free bridge end above the local ground or water level, in metres.",
        "PILLAR_END_CLEARANCE"=>"Distance kept free of pillars near bridge ends that meet the ground or connect to infrastructure, in metres.",
        "MAX_SAMPLE_TURN_ANGLE"=>"Maximum direction change at a joined road end, in radians. Smaller values require gentler joins. Clear the field to use automatic limits.",
        "EARTHWORK_SLOPE_ANGLE"=>"Terrain cross-slope threshold, in radians, used to mark road pieces as steep for earthworks. This is the ground's tilt across the road, not the road's uphill grade.",
        "MAX_CROSS_SLOPE_ANGLE"=>"Base terrain cross-slope warning threshold, in radians. It measures the ground's tilt across the road; endpoint guidance adjusts the threshold near connections.",
        "ConstructionViewingEra"=>"Era used to view catalogue contributions and the 3D preview. It does not change the road's saved base construction recipe.",
        "CostModifier"=>"Multiplier applied to the construction recipe. 100% keeps its amounts unchanged; 200% doubles them. Base recipe amounts remain editable separately.",
        _=>null
    };
    internal static IEnumerable<string> OptionalScalars(string family,string? form,string? subcategory)
    {
        bool underground=subcategory?.Contains("UNDERGROUND",StringComparison.OrdinalIgnoreCase)==true;
        string[] values=family switch {
            "roads"=>[..Curve,"SAMPLE_DISTANCE","VERTICAL_OFFSET","PLACEMENT_CLEARANCE","MAX_SLOPE_COMPONENT","MAX_SAMPLE_TURN_ANGLE","MAX_CROSS_SLOPE_ANGLE","EARTHWORK_SLOPE_ANGLE","TEXTURE_V_SCALE"],
            "footpaths"=>[..Curve,"SAMPLE_DISTANCE","VERTICAL_OFFSET","PLACEMENT_CLEARANCE","MAX_SLOPE_COMPONENT","MAX_SAMPLE_TURN_ANGLE","MAX_CROSS_SLOPE_ANGLE","TEXTURE_V_SCALE"],
            "road_bridges"=>[..Bridge,"BRIDGE_MAXIMUM_GRADE","BRIDGE_MINIMUM_RADIUS","TEXTURE_V_SCALE","MAX_SLOPE_COMPONENT","MAX_SAMPLE_TURN_ANGLE"],
            "foot_bridges"=>[..Bridge,"TEXTURE_V_SCALE","MAX_SLOPE_COMPONENT","MAX_SAMPLE_TURN_ANGLE"],
            "rail_bridges"=>[..Bridge,"TRACK_VERTICAL_OFFSET","TEXTURE_V_SCALE"],
            "rails" when string.Equals(form,"TUNNEL",StringComparison.OrdinalIgnoreCase)=>[..Tunnel,"TUNNEL_MINIMUM_SAMPLES","TUNNEL_MINIMUM_SAMPLES_ONE_UNDERGROUND_END","TUNNEL_MINIMUM_SAMPLES_BOTH_UNDERGROUND_ENDS","TUNNEL_UNDERGROUND_APPROACH_THRESHOLD","TUNNEL_UNDERGROUND_APPROACH_LENGTH","TEXTURE_V_SCALE"],
            "rails"=>["TEXTURE_V_SCALE"],
            "road_tunnels" or "foot_tunnels"=>[..Curve,..Tunnel,"TEXTURE_V_SCALE","TUNNEL_MINIMUM_CHORD_LENGTH","TUNNEL_MINIMUM_CHORD_ONE_UNDERGROUND_END","TUNNEL_MINIMUM_CHORD_BOTH_UNDERGROUND_ENDS","MAX_SLOPE_COMPONENT","MAX_SAMPLE_TURN_ANGLE","PLACEMENT_CLEARANCE"],
            "pipes"=>[..Curve,"SAMPLE_DISTANCE","PLACEMENT_CLEARANCE","HEAD_LIMIT","TRANSFER_FACTOR","TIME_BASE","TIME_MULTIPLIER","PUMP_ENERGY_REFERENCE_RADIUS","UNDERGROUND_OFFSET","GRAVITY_HEIGHT_TOLERANCE","MAX_END_HEIGHT","MIN_HEIGHT","PILLAR_END_CLEARANCE"],
            "heating"=>[..Curve,"SAMPLE_DISTANCE","VERTICAL_OFFSET","PLACEMENT_CLEARANCE","PORTAL_TERRAIN_THRESHOLD","PILLAR_STACK_LIMIT","MAX_RUN_LENGTH","MAX_END_HEIGHT","MIN_HEIGHT","PILLAR_END_CLEARANCE"],
            "electricity" when underground=>[..Curve,"SAMPLE_DISTANCE","UNDERGROUND_OFFSET","PORTAL_TERRAIN_THRESHOLD","PLACEMENT_CLEARANCE"],
            "electricity"=>[..Curve,"VERTICAL_OFFSET","MAX_END_HEIGHT","MIN_HEIGHT","PILLAR_END_CLEARANCE","PLACEMENT_CLEARANCE"],
            "fences"=>["TEXTURE_V_SCALE"],
            "conveyors"=>[..Curve,"VERTICAL_OFFSET","PILLAR_DISTANCE","PILLAR_SPACING","DECK_VERTICAL_OFFSET","MESH_WIDTH_FACTOR","MAX_END_HEIGHT","MIN_HEIGHT"],
            "factory_connections"=>["WIDTH","VERTICAL_OFFSET","MAX_CROSS_SLOPE_ANGLE"],
            "industrial_pipes"=>["VERTICAL_OFFSET","PRESSURE_RESEARCH_MULTIPLIER","PILLAR_INTERVAL_COUNT","PILLAR_STACK_LIMIT","PILLAR_DISTANCE","PILLAR_SPACING","PILLAR_END_CLEARANCE","DECK_VERTICAL_OFFSET","MESH_WIDTH_FACTOR","MAX_END_HEIGHT","MIN_HEIGHT","UNDERGROUND_OFFSET","PORTAL_MAX_DEPTH"],
            "cableways"=>["TEXTURE_V_SCALE","WIDTH","VERTICAL_OFFSET"],
            "airports"=>["SAMPLE_DISTANCE","VERTICAL_OFFSET","LIGHT_SIDE_OFFSET","LIGHT_HEIGHT","LIGHT_INTERVAL","SIDE_LIGHT_SIZE","SIDE_LIGHT_VERTICAL_OFFSET","END_LIGHT_SIZE","END_LIGHT_VERTICAL_OFFSET","END_LIGHT_COUNT_PER_SIDE","END_LIGHT_SPACING","APPROACH_LENGTH","APPROACH_HALF_WIDTH","APPROACH_RISE","APPROACH_HEIGHT","MAX_EMPTY_WEIGHT_EXCLUSIVE"],
            _=>[]
        };
        return values;
    }
    internal static string[] EnumChoices(string family,string key)=>(family,key) switch {
        ("pipes","NETWORK_KIND")=>["WATER","SEWAGE"],
        ("fences","FENCE_STYLE")=>["MESH","PANEL"],
        ("conveyors","TRANSPORT_FAMILY")=>["AGGREGATE","BULK"],
        ("industrial_pipes","PIPE_MEDIUM")=>["LIQUID","STEAM"],
        ("airports","AIRPORT_KIND")=>["TAXIWAY","RUNWAY"],
        ("airports","SURFACE_CLASS")=>["PAVED","MUD"],
        _=>[]
    };
    internal static bool ValidNumber(string key,string? value)
    {
        if(!double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)||!double.IsFinite(n)||Math.Abs(n)>float.MaxValue)return false;
        bool signed=key is "UNDERGROUND_OFFSET" or "DECK_VERTICAL_OFFSET" or "SURFACE_VERTICAL_OFFSET" or "TRACK_VERTICAL_OFFSET" or "VERTICAL_OFFSET" or "TUNNEL_BOTTOM_OFFSET" or "PILLAR_VERTICAL_OFFSET" or "CARGO_VERTICAL_OFFSET" or "LIGHT_SIDE_OFFSET" or "LIGHT_HEIGHT" or "SIDE_LIGHT_VERTICAL_OFFSET" or "END_LIGHT_VERTICAL_OFFSET";
        if(n<0&&!signed)return false;
        if(key=="CONNECTOR_ANGLE_LIMIT"&&(n<=0||n>180))return false;
        if(key is "MIN_CURVE_RADIUS" or "DEFAULT_CURVE_RADIUS" or "MAX_CURVE_RADIUS" or "CENTERLINE_SAMPLE_SPACING" or "CARGO_VISUAL_SCALE" or "PILLAR_FOOTPRINT_FACTOR" or "PRESSURE_RESEARCH_MULTIPLIER" && n<=0)return false;
        bool integer=key is "PILLAR_STACK_LIMIT" or "MAX_SAMPLES" or "FORKLIFT_MAX_SAMPLES" or "END_LIGHT_COUNT_PER_SIDE" or "PILLAR_INTERVAL_COUNT" or "TUNNEL_MINIMUM_SAMPLES" or "TUNNEL_MINIMUM_SAMPLES_ONE_UNDERGROUND_END" or "TUNNEL_MINIMUM_SAMPLES_BOTH_UNDERGROUND_ENDS";
        bool positive=integer||key is "WIDTH" or "SAMPLE_DISTANCE" or "TEXTURE_V_SCALE" or "TUBE_TEXTURE_U_SCALE" or "TUNNEL_TUBE_WIDTH" or "TUNNEL_TUBE_HEIGHT" or "TIME_BASE" or "TIME_MULTIPLIER" or "MAX_SPEED" or "MAX_DRIVING_SPEED" or "MAX_WALKING_SPEED" or "CAPACITY" or "CAPACITY_MW" or "EFFECTIVE_RADIUS" or "NOMINAL_FLOW_SCALE" or "PILLAR_DISTANCE" or "PILLAR_SPACING" or "SLEEPER_DISTANCE" or "MINIMUM_RADIUS" or "INITIAL_CURVE_RADIUS" or "MAXIMUM_SELECTABLE_RADIUS" or "BRIDGE_MINIMUM_RADIUS" or "TUNNEL_MINIMUM_CHORD_LENGTH" or "TUNNEL_MINIMUM_CHORD_ONE_UNDERGROUND_END" or "TUNNEL_MINIMUM_CHORD_BOTH_UNDERGROUND_ENDS" or "MESH_WIDTH_FACTOR" or "MODEL_EXTENT_FACTOR" or "TRANSFER_FACTOR" or "PUMP_ENERGY_REFERENCE_RADIUS" or "VISUAL_DIAMETER" or "PLACEMENT_WIDTH" or "MAX_RUN_LENGTH";
        return (!positive||n>0)&&(!integer||(n==Math.Truncate(n)&&n<=int.MaxValue));
    }
}
