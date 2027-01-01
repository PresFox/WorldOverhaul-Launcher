using System.Globalization;
using System.Text.RegularExpressions;
namespace WorldOverhaul.Injector;

internal sealed record InfrastructureDefinition(string Path, string Name, string Icon, string Info, bool Disabled, string Original, string? Error = null);
internal sealed record InfrastructureEditorGroup(string Id, string Label, string[] Families, string[] TileNames, string Description);
internal static class InfrastructureDefinitions
{
    internal const int PageSize = 50;
    internal static readonly InfrastructureEditorGroup[] EditorGroups =
    [
        new("roads_footpaths", "Roads, footpaths & road bridges", ["roads", "road_tunnels", "footpaths", "foot_tunnels", "road_bridges"], ["road", "pedestrian", "road_bridge"],
            "Lay out a tree-lined avenue, take a footpath underground or carry a tram line across a river. Choose lanes and surfaces for the approach, then set the deck and piers for the crossing."),
        new("railways", "Railways & railway bridges", ["rails", "rail_bridges"], ["rail", "rail_bridge"],
            "Design a narrow-gauge freight line, a metro tunnel or a high-speed crossing over a valley. Choose the track class and electrification, then set the spacing of the bridge piers."),
        new("electricity", "Electricity", ["electricity"], ["high_voltage", "low_voltage"],
            "Bring power across open country on tall pylons or tuck cables beneath a city street. Design high- and low-voltage lines and decide how much power each can carry."),
        new("plumbing", "Plumbing", ["pipes", "heating"], ["water", "sewage", "heating"],
            "Design the water mains, sewers and heating pipes that keep a city running. Size each line for the job and choose whether district heating runs above or below ground."),
        new("industrial", "Industrial", ["conveyors", "factory_connections", "industrial_pipes"], ["conveyor", "cargo_connection", "industrial_pipes"],
            "Keep materials moving from one factory to the next. Create conveyors for bulk cargo, connections for forklifts, and pipelines that carry liquids or steam across an industrial district."),
        new("transport", "Air, land & sea", ["airports"], ["airplane", "helicopter", "ship"],
            "Design runways and taxiways for a muddy airfield or a busy paved airport. Choose the surface, set the width and add lights to guide pilots after dark."),
        new("cableway_fence", "Cableway & Fence", ["cableways", "fences"], ["cableway", "fence"],
            "Set how low a cableway sags and how much clearance it needs to cross a valley. At ground level, design anything from an ornate park fence to a solid factory wall.")
    ];
    internal static readonly (string Id, string Label)[] Families = [("roads","Roads"),("road_bridges","Road bridges"),("footpaths","Footpaths"),("foot_bridges","Foot bridges"),("rails","Rails"),("rail_bridges","Rail bridges"),("electricity","Electricity"),("heating","Heating"),("pipes","Pipes"),("fences","Fences"),("airports","Airports"),("cableways","Cableways"),("conveyors","Conveyors"),("factory_connections","Factory connections"),("industrial_pipes","Industrial pipes"),("foot_tunnels","Foot tunnels"),("road_tunnels","Road tunnels")];
    internal static readonly Regex DisabledLine = new(@"^(?<indent>[ \t]*)(?<comment>#?)(?<flag>\$DISABLED)(?<tail>[ \t]*(?:(?:#|//)[^\r\n]*)?)(?=\r?$)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
    // Counts only: stream relevant directives without creating definitions, resolving
    // icon paths, computing summaries or sorting the catalogue. DISABLED may occur
    // anywhere in a definition, so stopping at the header would give wrong totals.
    internal static (int Enabled,int Total) Count(string root,string family,CancellationToken token=default)
    {
        if(!Families.Any(f=>f.Id==family))throw new InvalidDataException("Unknown infrastructure family.");
        token.ThrowIfCancellationRequested();
        string folder=Configuration.Within(root,family);
        if(!Directory.Exists(folder))return (0,0);
        int enabled=0,total=0;
        foreach(string file in Directory.EnumerateFiles(folder,"*.ini",new EnumerationOptions {RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint,MatchCasing=MatchCasing.CaseInsensitive})) {
            token.ThrowIfCancellationRequested();
            try {
                Configuration.Within(root,Path.GetRelativePath(root,file));
                if(new FileInfo(file).Length>1024*1024)throw new IOException("Definition exceeds 1 MiB.");
                bool identity=false,identitySeen=false,disabled=false;
                using var reader=new StreamReader(file);
                while(reader.ReadLine() is string line) {
                    token.ThrowIfCancellationRequested();
                    var trimmed=line.AsSpan().TrimStart();
                    if(!trimmed.StartsWith("$INTERNAL_NAME",StringComparison.OrdinalIgnoreCase)&&!trimmed.StartsWith("$DISABLED",StringComparison.OrdinalIgnoreCase))continue;
                    foreach(var directive in Directives(line)) {
                        if(directive.Key=="$INTERNAL_NAME"&&!identitySeen){identity=directive.Value.Length>0;identitySeen=true;}
                        if(directive.Key=="$DISABLED")disabled=true;
                    }
                }
                if(identity){total++;if(!disabled)enabled++;}
            } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException){total++;}
        }
        return (enabled,total);
    }
    internal static List<InfrastructureDefinition> Read(string root, string family, bool forListing = false)
    {
        if (!Families.Any(f => f.Id == family)) throw new InvalidDataException("Unknown infrastructure family.");
        string folder = Configuration.Within(root,family);
        if (!Directory.Exists(folder)) return [];
        var result = new List<InfrastructureDefinition>();
        foreach (string file in Directory.EnumerateFiles(folder,"*.ini",new EnumerationOptions { RecurseSubdirectories=true, AttributesToSkip=FileAttributes.ReparsePoint, MatchCasing=MatchCasing.CaseInsensitive })) {
            try {
                Configuration.Within(root,Path.GetRelativePath(root,file));
                using var reader = File.OpenText(file);
                if (reader.BaseStream.Length > 1024*1024) {
                    if (forListing && DefinitionListing.IsExcluded(reader)) continue;
                    throw new IOException("Definition exceeds 1 MiB.");
                }
                string text = reader.ReadToEnd();
                if (forListing && DefinitionListing.IsExcluded(text)) continue;
                var definition=Parse(file,text,family);
                if (definition != null) result.Add(definition);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) {
                result.Add(new(file,Path.GetFileNameWithoutExtension(file),"","",false,"",ex.Message));
            }
        }
        return LogicalOrder(result,family);
    }
    internal static List<InfrastructureDefinition> LogicalOrder(IEnumerable<InfrastructureDefinition> definitions,string family)
    {
        return definitions.Select(d=> {
            var facets=InfrastructureFilters.Values(d,family);
            string Facet(string key)=>facets.GetValueOrDefault(key,"");
            string[] keys=family switch {
                "electricity"=>["Voltage","Placement"], "pipes"=>["Network"], "heating"=>["Placement"],
                "rails" or "rail_bridges"=>["Rail class","Electrified"],
                "roads" or "road_bridges"=>["Vehicle lanes","Direction","Tram","Trolley"], _=>["Surface"] };
            string Group(string key)=>Facet(key) switch {"Low voltage" or "Water" or "Above ground" or "No"=>"0", "High voltage" or "Sewage" or "Underground" or "Yes"=>"1",var value=>int.TryParse(value,out int n)?n.ToString("D4"):value};
            string valueKey=family switch {"electricity"=>"CAPACITY_MW","heating"=>"CAPACITY","pipes"=>"NOMINAL_FLOW_SCALE","fences"=>"CENTERLINE_SAMPLE_SPACING","rails" or "rail_bridges"=>"MAX_SPEED","footpaths" or "foot_bridges"=>"MAX_WALKING_SPEED",_=>"MAX_DRIVING_SPEED"};
            string raw=Directives(d.Original).FirstOrDefault(v=>v.Key=="$"+valueKey).Value??"";
            double number=double.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out var parsed)?parsed:double.MaxValue;
            return (Definition:d,Group:string.Join("|",keys.Select(Group)),Number:number);
        }).OrderBy(x=>x.Group,StringComparer.Ordinal).ThenBy(x=>x.Number).ThenBy(x=>x.Definition.Name,StringComparer.CurrentCultureIgnoreCase).ThenBy(x=>x.Definition.Path,StringComparer.Ordinal).Select(x=>x.Definition).ToList();
    }
    internal static InfrastructureDefinition? Parse(string file,string original,string family)
    {
        var directives = Directives(original);
        string Get(string key) => directives.FirstOrDefault(d=>d.Key=="$"+key).Value ?? "";
        if (Get("INTERNAL_NAME").Length==0) return null; // Exclude profiles and family settings.
        var info=new List<string>();
        void Add(string key,string label,string unit="") {var value=Get(key);if(value.Length>0) info.Add(label+": "+value+unit);}
        if(family is "roads" or "road_bridges" or "footpaths" or "foot_bridges") {
            if(family is "footpaths" or "foot_bridges") Add("MAX_WALKING_SPEED","Walking speed","%");
            else Add("MAX_DRIVING_SPEED","Speed"," km/h");
            int lanes=0; double width=0,laneWidth=0; bool inLane=false,vehicle=false;
            foreach(var d in directives) {
                if(d.Key=="$LANE"||d.Key.StartsWith("$LANE_SPECIAL_",StringComparison.Ordinal)) {inLane=true;laneWidth=0;vehicle=false;}
                else if(inLane && d.Key=="$WIDTH") double.TryParse(d.Value,NumberStyles.Float,CultureInfo.InvariantCulture,out laneWidth);
                else if(inLane && d.Key=="$SUPPORTS") vehicle=d.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Any(s=>s is "ROAD_VEHICLES" or "ALL" or "TRAMS" or "TROLLEYBUSES");
                else if(inLane && d.Key=="$LANE_ADD") {width+=laneWidth;if(vehicle)lanes++;inLane=false;}
            }
            if(lanes>0) info.Add("Vehicle lanes: "+lanes);
            if(width>0) info.Add("Width: "+width.ToString("0.##",CultureInfo.InvariantCulture)+" m");
        } else if(family is "rails" or "rail_bridges") {Add("MAX_SPEED","Speed"," km/h");Add("RAIL_CLASS","Class");Add("POWER_MODE","Power");}
        else if(family=="electricity") Add("CAPACITY_MW","Capacity"," MW");
        else if(family=="fences") {Add("CENTERLINE_SAMPLE_SPACING","Sample spacing"," m");Add("PLACEMENT_CLEARANCE_RADIUS","Clearance radius"," m");Add("VERTICAL_OFFSET","Vertical offset"," m");}
        else if(family=="heating") Add("CAPACITY","Capacity");
        else {Add("NETWORK_KIND","Network");Add("EFFECTIVE_RADIUS","Effective radius"," m");Add("NOMINAL_FLOW_SCALE","Nominal flow scale");}
        string icon="";
        try {if(Get("ICON").Length>0) icon=Configuration.Within(Path.GetDirectoryName(file)!,Get("ICON"));} catch(Exception) { }
        bool disabled=directives.Any(d=>d.Key=="$DISABLED");
        string? error=directives.Any(d=>d.Key=="$DISABLED" && d.Value.Length>0)?"$DISABLED must not have a value.":null;
        return new(file,Get("NAME_STR").Length>0?Get("NAME_STR"):Get("INTERNAL_NAME"),icon,string.Join(" · ",info),disabled,original,error);
    }
    internal static List<(string Key,string Value)> Directives(string original)
    {
        var directives = new List<(string Key,string Value)>();
        foreach (string raw in original.Split('\n')) {
            string line=raw.Trim();
            if (!line.StartsWith('$')) continue;
            bool quoted=false; int end=line.Length;
            for (int i=1;i<line.Length;i++) {
                if(line[i]=='"') quoted=!quoted;
                if(!quoted && (line[i]=='#' || (line[i]=='/' && i+1<line.Length && line[i+1]=='/'))) {end=i;break;}
            }
            var parts=line[..end].Trim().Split((char[]?)null,2,StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length>0) directives.Add((parts[0].ToUpperInvariant(),parts.Length>1?parts[1].Trim().Trim('"'):""));
        }
        return directives;
    }
    internal static string SetEnabled(string original,bool enabled)
    {
        bool found=DisabledLine.IsMatch(original);
        string changed=DisabledLine.Replace(original,m=>m.Groups["indent"].Value+(enabled?"#":"")+m.Groups["flag"].Value+m.Groups["tail"].Value);
        if(!found && !enabled) {string nl=original.Contains("\r\n")?"\r\n":"\n";changed+=(original.Length>0 && !original.EndsWith('\n')?nl:"")+"$DISABLED"+nl;}
        return changed;
    }
    internal static void Save(string root,InfrastructureDefinition definition,bool enabled)
    {
        if(definition.Error!=null) throw new IOException(definition.Error);
        string path=Configuration.Within(root,Path.GetRelativePath(root,definition.Path));
        string contents=SetEnabled(definition.Original,enabled);
        // Keep an existing UTF-8 BOM as well as all untouched lines and line endings.
        byte[] bytes=File.ReadAllBytes(path);
        bool bom=bytes.Length>=3 && bytes[0]==239 && bytes[1]==187 && bytes[2]==191;
        Configuration.SaveAtomic(path,(bom?"\uFEFF":"")+contents,definition.Original);
    }
}
