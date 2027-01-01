using System.Globalization;
using System.Text;

namespace WorldOverhaul.Injector;

// Blank drafts use the family's starting layout. Required inputs and the
// selected catalogue assets are validated before the new folder is published.
internal static class InfrastructureCreation
{
    internal static string Noun(string family)=>family switch {
        "roads"=>"road", "road_bridges"=>"road bridge", "footpaths"=>"footpath", "foot_bridges"=>"foot bridge",
        "rails"=>"railway", "rail_bridges"=>"rail bridge", "electricity"=>"electricity line", "heating"=>"heating pipe",
        "pipes"=>"water or sewage pipe", "fences"=>"fence", "airports"=>"airport connection", "cableways"=>"cableway",
        "conveyors"=>"conveyor", "factory_connections"=>"factory connection", "industrial_pipes"=>"industrial pipe",
        "foot_tunnels"=>"foot tunnel", "road_tunnels"=>"road tunnel", _=>throw new IOException("Unknown infrastructure family.")
    };

    internal static string ForSave(DefinitionDraft draft,string candidate)
    {
        if(!draft.NewDefinition||draft.Family is "roads" or "road_bridges")return candidate;
        var fields=DefinitionDraft.Scalars.ToHashSet(StringComparer.Ordinal);
        return System.Text.RegularExpressions.Regex.Replace(candidate,@"(?m)^[ \t]*\$(?<key>[A-Z_]+)[ \t]*(?:\r?\n|$)",match=> {
            string key=match.Groups["key"].Value;
            bool valueField=fields.Contains(key)||DefinitionCatalogueReferences.IsReference(draft.Family,key)||
                DefinitionDraft.Extension(key)!=null||key.EndsWith("BLUEPRINT_MATERIAL",StringComparison.Ordinal);
            return valueField?"":match.Value;
        });
    }

    internal static DefinitionDraft Empty(string root,string family)
    {
        string noun=Noun(family),runtime=Directory.GetParent(root)!.Parent!.FullName;
        string gameRoot=Directory.GetParent(runtime)!.FullName;
        if(family=="roads")return RoadCreation.Empty(gameRoot);
        if(family=="road_bridges")throw new IOException("Choose a bridge type first.");
        string parent=Configuration.Within(root,family+"/custom");
        var identities=InfrastructureDefinitions.Families.SelectMany(f=>InfrastructureDefinitions.Read(root,f.Id))
            .Select(d=>InfrastructureEdit.Value(d.Original,"INTERNAL_NAME")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string id=Enumerable.Range(1,10000).Select(n=>"new_"+family+"_"+n.ToString("000",CultureInfo.InvariantCulture))
            .FirstOrDefault(value=>!identities.Contains(value)&&!Path.Exists(Configuration.Within(parent,value)))
            ??throw new IOException("No unused definition identity is available.");
        var text=new StringBuilder();
        void Set(string key,string value="")=>text.Append('$').Append(key).Append(value.Length==0?"":" "+value).Append('\n');
        void EmptyFields(params string[] fields){foreach(string key in fields)Set(key);}
        void Classify(string category,string subcategory=""){Set("CATEGORY_"+category);if(subcategory.Length>0)Set("SUBCATEGORY_"+subcategory);}
        Set("INTERNAL_NAME",id);Set("ICON","icon.png");
        string icon=family switch {
            "road_tunnels"=>"tool_road_tunel.png",
            "rails" or "rail_bridges"=>"bottomtab_railways.png", "electricity"=>"bottomtab_electric.png",
            "heating"=>"bottomtab_heatpipes.png", "pipes"=>"bottomtab_water.png", "industrial_pipes"=>"bottomtab_pipelines.png",
            "cableways"=>"bottomtab_cableways.png", "conveyors"=>"bottomtab_conveyors.png", "factory_connections"=>"bottomtab_factorycons.png",
            _=>"bottomtab_roads.png"
        };
        RoadCatalogue? catalogue=null;
        switch(family) {
            case "rails": case "rail_bridges":
                Classify(family=="rails"?"RAIL_CONVENTIONAL":"RAIL_BRIDGE_CONVENTIONAL","FUEL");
                Set("FORM",family=="rails"?"SURFACE":"BRIDGE");Set("POWER_MODE","NONE");EmptyFields("MAX_SPEED");
                if(family=="rail_bridges")EmptyFields("PRIMARY_MODEL","PRIMARY_MATERIAL","SECONDARY_MODEL","SECONDARY_MATERIAL","PILLAR_MODEL","PILLAR_MATERIAL");
                break;
            case "footpaths":
                catalogue=new RoadCatalogue(runtime,footpath:true);
                string Surface(string internalName)=>catalogue.Surfaces.FirstOrDefault(s=>s.InternalName==internalName)?.Id
                    ??throw new IOException("Missing footpath surface in the catalogue: "+internalName);
                Classify("PEDESTRIAN","ASPHALT");
                Set("FOUNDATION_SURFACE",Surface("road_foundation"));
                Set("LANE");Set("WIDTH","2");Set("DIRECTION","BOTH");Set("SURFACE",Surface("asphalt_lane"));
                Set("SUPPORTS",RoadLayoutDraft.FootpathAccess);Set("CROSSING",RoadLayoutDraft.FootpathAccess);Set("LANE_ADD");
                break;
            case "foot_bridges":
                Classify("PEDESTRIAN","BRIDGE");
                EmptyFields("MAX_DRIVING_SPEED","MAX_WALKING_SPEED","FOUNDATION_SURFACE");
                Set("FORM","BRIDGE");EmptyFields("PRIMARY_MODEL","SECONDARY_MODEL","PILLAR_MODEL");
                Set("ROAD_LAYOUT_START");
                Set("LANE");Set("WIDTH","2");Set("DIRECTION","BOTH");Set("SURFACE");
                Set("SUPPORTS","PEDESTRIANS");Set("CROSSING","NONE");Set("LANE_ADD");
                Set("ROAD_LAYOUT_END");break;
            case "electricity":
                Classify("ELECTRICITY_HIGH_VOLTAGE","OVERHEAD");EmptyFields("CAPACITY_MW","PILLAR_DISTANCE","ELECTRICITY_MODEL");break;
            case "heating":
                Classify("HEATING","ABOVE_GROUND");EmptyFields("CAPACITY","HEATING_MODEL");break;
            case "pipes":
                Classify("PLUMBING","WATER");Set("NETWORK_KIND","WATER");
                EmptyFields("EFFECTIVE_RADIUS","NOMINAL_FLOW_SCALE","VISUAL_DIAMETER","PLACEMENT_WIDTH","PRIMARY_MODEL","SECONDARY_MODEL","PILLAR_MODEL","CHANNEL_MODEL","PORTAL_MODEL","ALTERNATE_MODEL");break;
            case "fences":
                Classify("FENCE","INDUSTRIAL");Set("FENCE_STYLE","PANEL");
                EmptyFields("FENCE_MODEL","CENTERLINE_SAMPLE_SPACING","PLACEMENT_CLEARANCE_RADIUS","VERTICAL_OFFSET","MINIMUM_RADIUS","INITIAL_CURVE_RADIUS","MAXIMUM_SELECTABLE_RADIUS");break;
            case "airports":
                Classify("AIRPORT","TAXIWAY");Set("AIRPORT_KIND","TAXIWAY");Set("SURFACE_CLASS","PAVED");
                EmptyFields("MAX_SPEED","WIDTH","MIN_LENGTH","MIN_CURVE_RADIUS","DEFAULT_CURVE_RADIUS","MAX_CURVE_RADIUS","MAX_SLOPE_COMPONENT","MAX_CROSS_SLOPE_ANGLE","EARTHWORK_SLOPE_ANGLE","BASE_SURFACE","SURFACE");break;
            case "cableways":
                Set("INSTANT_CONSTRUCTION");
                EmptyFields("WIRES_MATERIAL","ROPE_HALF_WIDTH_LIGHT","ROPE_HALF_WIDTH_HEAVY","MAX_ROUTE_LENGTH","MIN_TERRAIN_CLEARANCE","SAG_COEFFICIENT","SAMPLE_DISTANCE");break;
            case "conveyors":
                Classify("CONVEYORS","AGGREGATE");Set("TRANSPORT_FAMILY","AGGREGATE");
                EmptyFields("CONVEYOR_MODEL","PILLAR_VERTICAL_OFFSET","PILLAR_FOOTPRINT_FACTOR","PILLAR_END_CLEARANCE","SAMPLE_DISTANCE","MAX_SAMPLES","PLACEMENT_CLEARANCE","CONNECTOR_ANGLE_LIMIT","CARGO_VERTICAL_OFFSET","CARGO_VISUAL_SCALE");break;
            case "factory_connections":
                Classify("FACTORY_CONNECTION");
                EmptyFields("FACTORY_CONNECTION_MODEL","SAMPLE_DISTANCE","PLACEMENT_CLEARANCE","MIN_CURVE_RADIUS","DEFAULT_CURVE_RADIUS","MAX_CURVE_RADIUS","MAX_SAMPLES","FORKLIFT_MAX_SAMPLES","MAX_SLOPE_COMPONENT");break;
            case "industrial_pipes":
                Classify("INDUSTRIAL_PIPES","LIQUID_SURFACE");Set("PIPE_MEDIUM","LIQUID");
                EmptyFields("INDUSTRIAL_PIPE_MODEL","SAMPLE_DISTANCE","PLACEMENT_CLEARANCE","MIN_CURVE_RADIUS","DEFAULT_CURVE_RADIUS","MAX_CURVE_RADIUS","MAX_RUN_LENGTH","PILLAR_INTERVAL_COUNT","PILLAR_STACK_LIMIT");break;
            case "foot_tunnels": case "road_tunnels":
                Classify(family=="foot_tunnels"?"PEDESTRIAN":"ROAD_TUNNEL_RESIDENTIAL",family=="foot_tunnels"?"TUNNEL":"REGULAR");
                EmptyFields("MAX_DRIVING_SPEED","MAX_WALKING_SPEED","ENTRANCE_MODEL","ENTRANCE_MATERIAL","TUNNEL_MATERIAL","TUNNEL_BLUEPRINT_MATERIAL");
                Set("ROAD_LAYOUT_START");
                if(family=="foot_tunnels") {
                    Set("LANE");Set("WIDTH","2");Set("DIRECTION","BOTH");Set("SURFACE");
                    Set("SUPPORTS","PEDESTRIANS");Set("CROSSING","NONE");Set("LANE_ADD");
                }
                Set("ROAD_LAYOUT_END");break;
        }
        string path=Configuration.Within(parent,Path.Combine(id,"definition.ini"));
        var source=(InfrastructureDefinitions.Parse(path,text.ToString(),family)??throw new IOException("Cannot create a definition draft.")) with {Name="New "+noun};
        var draft=new DefinitionDraft(root,family,source){NewDefinition=true};
        string iconPath=Configuration.Within(Path.Combine(gameRoot,"media_soviet/editor"),icon);
        if(File.Exists(iconPath))draft.BareIcon=File.ReadAllBytes(iconPath);
        if(family is "footpaths" or "foot_bridges" or "foot_tunnels" or "road_tunnels")draft.Layout=new RoadLayoutDraft(draft,catalogue??new RoadCatalogue(runtime));
        if(family=="footpaths")draft.Layout!.Apply();
        return draft;
    }
}
