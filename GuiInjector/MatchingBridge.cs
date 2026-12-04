using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class MatchingBridge
{
    internal static RoadLayoutDraft Open(string root,string path,RoadCatalogue catalogue)
    {
        var source=InfrastructureDefinitions.Parse(path,File.ReadAllText(path),"roads")??throw new IOException("The saved road is unavailable.");
        var draft=new DefinitionDraft(root,"roads",source);return draft.Layout=new RoadLayoutDraft(draft,catalogue);
    }
    internal static bool SameLayout(RoadLayoutDraft road,RoadLayoutDraft bridge)
    {
        // Reuse the editor's lane interpretation. Materials, models, costs, lights,
        // line markings, crossing permissions and other appearance settings do not participate.
        static string Access(IEnumerable<string> values)=>string.Join(' ',values.Select(v=>v.ToUpperInvariant()).Distinct().Order(StringComparer.Ordinal));
        static string Direction(RoadLane lane)=>lane.VehicleLane?lane.Direction.ToUpperInvariant():"BOTH";
        return road.Lanes.Count==bridge.Lanes.Count&&road.Lanes.Zip(bridge.Lanes).All(pair=> {
            var (a,b)=pair;
            return Math.Abs(a.Width-b.Width)<0.00001&&Direction(a)==Direction(b)&&a.Special==b.Special
                &&a.Vehicles==b.Vehicles&&a.Pedestrians==b.Pedestrians&&Access(a.OtherSupports)==Access(b.OtherSupports);
        });
    }
    internal static bool Exists(RoadLayoutDraft road)
    {
        foreach(var source in InfrastructureDefinitions.Read(road.Draft.Root,"road_bridges")) {
            if(source.Error!=null)continue;
            try {
                var draft=new DefinitionDraft(road.Draft.Root,"road_bridges",source);
                if(SameLayout(road,new RoadLayoutDraft(draft,road.Catalogue)))return true;
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or FormatException) { /* An unreadable layout is not a match. */ }
        }
        return false;
    }
    internal static IReadOnlyList<string> CompatibilityIssues(RoadLayoutDraft road,RoadBridgePreset type)
    {
        var issues=new List<string>();
        // MaxWidthMetres already describes the usable combined lane width.
        // UsableDeck affects only the physical deck width used for model scaling.
        if(type.MaxWidthMetres is double maximum&&road.TotalWidth>maximum+0.00001)
            issues.Add(type.Name+" allows at most "+RoadText.Number(maximum)+" m of combined lane width; this road uses "+RoadText.Number(road.TotalWidth)+" m.");
        if(type.MaxSpeedKmh is double speedLimit&&double.TryParse(road.Draft.Get("MAX_DRIVING_SPEED"),
            System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var speed)&&speed>speedLimit)
            issues.Add(type.Name+" allows at most "+RoadText.Number(speedLimit)+" km/h; this road uses "+RoadText.Number(speed)+" km/h.");
        bool electric=road.Lanes.Any(l=>l.Special is "tram" or "trolley"||
            l.OtherSupports.Any(s=>s.Equals("TRAMS",StringComparison.OrdinalIgnoreCase)||s.Equals("TROLLEYBUSES",StringComparison.OrdinalIgnoreCase)));
        if(electric&&!type.CanCarryTramsAndTrolleys)issues.Add(type.Name+" cannot carry this road's tram or trolley lanes.");
        return issues;
    }

    private static readonly Regex LayoutBlock=new(@"(?ms)^[ \t]*\$ROAD_LAYOUT_START[^\r\n]*\r?\n.*?^[ \t]*\$ROAD_LAYOUT_END[^\r\n]*(?:\r?\n|$)");
    private static readonly Regex LaneBlock=new(@"(?ms)^[ \t]*\$LANE(?:_SPECIAL_[A-Z_]+)?[ \t]*\r?\n.*?^[ \t]*\$LANE_ADD[^\r\n]*(?:\r?\n|$)");
    private static readonly Regex TreeBlock=new(@"(?ms)^[ \t]*\$TREE[ \t]*\r?\n.*?^[ \t]*\$TREE_ADD[^\r\n]*(?:\r?\n|$)");
    private static readonly Regex ObjectBlock=new(@"(?ms)^[ \t]*\$(?<kind>LIGHTS|MESH)[ \t]*\r?\n.*?^[ \t]*\$\k<kind>_ADD[^\r\n]*(?:\r?\n|$)");

    private static (string Layout,string OutsideObjects) CopyLayout(RoadLayoutDraft road)
    {
        // All current editor fields are serialized through its preservation path:
        // this keeps per-boundary markings and unknown nested placement directives,
        // which cannot be recovered by copying only the RoadLane scalar fields.
        road.Apply();
        string text=TreeBlock.Replace(road.Draft.Text,"");
        var blocks=LayoutBlock.Matches(text);
        if(blocks.Count>1)throw new IOException("The road contains more than one lane layout.");
        string layout;
        if(blocks.Count==1)layout=blocks[0].Value;
        else {
            var lanes=LaneBlock.Matches(text);
            if(lanes.Count!=road.Lanes.Count)throw new IOException("The road lane layout could not be copied completely.");
            var block=new StringBuilder("$ROAD_LAYOUT_START"+road.Draft.Newline);
            for(int i=0;i<=lanes.Count;i++) {
                foreach(var marking in road.MarkingsAtBoundary(i))block.Append(marking.Token).Append(road.Draft.Newline);
                if(i<lanes.Count)block.Append(lanes[i].Value);
            }
            layout=block.Append("$ROAD_LAYOUT_END").Append(road.Draft.Newline).ToString();
        }
        // Older authored road-relative placements remain outside the layout;
        // the bridge serializer can associate their lights with the right lane.
        string outside=LaneBlock.Replace(LayoutBlock.Replace(text,""),"");
        return (layout,string.Concat(ObjectBlock.Matches(outside).Select(m=>m.Value)));
    }

    private static void StageRoadAssets(RoadLayoutDraft road,DefinitionDraft bridge,string layout,bool retainForEditing=false)
    {
        var visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Copy(string name) {
            if(!visited.Add(name))return;
            string path=Configuration.Within(road.Draft.AssetFolder,name);
            byte[] bytes;
            if(road.Draft.LayoutAssets.TryGetValue(name,out var staged))bytes=staged;
            else {
                if(!File.Exists(path))throw new IOException("The source road asset is missing: "+name);
                if(new FileInfo(path).Length>64*1024*1024)throw new IOException("Road asset exceeds 64 MiB: "+name);
                bytes=File.ReadAllBytes(path);
            }
            if(bridge.LayoutAssets.TryGetValue(name,out var existing)&&!existing.SequenceEqual(bytes))
                throw new IOException("The bridge structure and road use different assets named "+name+". Rename the road asset before copying.");
            // A template model may not have needed scaling, so it can still be
            // supplied directly from the library rather than LayoutAssets.
            string library=Configuration.Within(bridge.AssetFolder,name);
            if(!bridge.LayoutAssets.ContainsKey(name)&&File.Exists(library)&&!File.ReadAllBytes(library).SequenceEqual(bytes))
                throw new IOException("The bridge library and road use different assets named "+name+". Rename the road asset before copying.");
            bridge.LayoutAssets[name]=bytes;
            if(retainForEditing)bridge.ImportedAssets[name]=bytes;
            if(Path.GetExtension(name).Equals(".mtl",StringComparison.OrdinalIgnoreCase))
                foreach(var token in RoadText.Tokens(Encoding.UTF8.GetString(bytes)).Where(t=>t.Key is "TEXTURE_MTL" or "TEXTURE_NOMIP_MTL" or "TEXTURE_MTL_NOMIP")) {
                    var parts=token.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
                    if(parts.Length>=2)Copy(parts[1].Trim('"'));
                }
        }
        // A completed one-shot draft has already staged its local lights. An
        // editable draft retains all original dependencies before serialization.
        if(!retainForEditing)layout=ObjectBlock.Replace(layout,m=>m.Groups["kind"].Value=="LIGHTS"?"":m.Value);
        foreach(var token in RoadText.Tokens(layout)) {
            if(token.Key is not ("MODEL" or "MATERIAL")&&DefinitionDraft.Extension(token.Key)==null)continue;
            foreach(string value in token.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)) {
                string name=value.Trim('"');
                if(Path.GetExtension(name).ToLowerInvariant() is ".nmf" or ".mtl" or ".dds" or ".png")Copy(name);
            }
        }
    }

    internal static DefinitionDraft Draft(RoadLayoutDraft road,RoadBridgePreset type,string name)=>CreateDraft(road,type,name,false);

    internal static DefinitionDraft EditableDraft(RoadLayoutDraft road,RoadBridgePreset type)
    {
        var draft=CreateDraft(road,type,"",true);
        // The structure and copied lane settings are ready, but the author must
        // review and provide this new definition's identity and speeds in Settings.
        foreach(string key in new[]{"NAME_STR","NAME","MAX_DRIVING_SPEED","MAX_WALKING_SPEED"})draft.Remove(key);
        return draft;
    }

    private static DefinitionDraft CreateDraft(RoadLayoutDraft road,RoadBridgePreset type,string name,bool editable)
    {
        if(road.Footpath||road.Bridge)throw new IOException("Choose a road to create its matching bridge.");
        road.ValidateSave();
        var issues=CompatibilityIssues(road,type);
        if(issues.Count>0)throw new IOException(string.Join(Environment.NewLine,issues));
        var copied=CopyLayout(road);
        var draft=BridgeCreation.New(road.Draft.Root,road.Catalogue,type,name);
        foreach(string key in new[]{"MAX_DRIVING_SPEED","MAX_WALKING_SPEED"})draft.Set(key,road.Draft.Get(key)??throw new IOException("The road is missing "+DefinitionDraft.Label(key)));
        if(!editable)draft.Text=InfrastructureDefinitions.SetEnabled(draft.Text,!RoadText.Tokens(road.Draft.Text).Any(t=>t.Key=="DISABLED"));
        // The template still owns the structure and its settings. The road owns
        // the complete lane block; TREE includes its tree-hole binding, so both
        // are removed together without disturbing other props or barriers.
        draft.Text=RoadLayoutDraft.WithoutLaneContent(draft.Text).TrimEnd()+draft.Newline+copied.Layout+copied.OutsideObjects;
        if(editable)StageRoadAssets(road,draft,copied.Layout+copied.OutsideObjects,retainForEditing:true);
        var layout=draft.Layout=new RoadLayoutDraft(draft,road.Catalogue);
        layout.BridgeType=type;layout.BridgeWidth=layout.RequiredBridgeWidth;layout.AutoFitBridgeWidth=true;
        // Editable copies resolve against their retained bytes, under the draft's
        // asset folder; they must not reread mutable original road files on Apply.
        // One-shot copies still use the source folder while staging their lights.
        string lightFolder=editable?draft.AssetFolder:road.Draft.AssetFolder;
        foreach(var light in layout.Lights.Where(l=>l.CatalogueId.Length==0)) {
            light.Model=Configuration.Within(lightFolder,Path.GetFileName(light.Model));
            light.Material=Configuration.Within(lightFolder,Path.GetFileName(light.Material));
        }
        layout.Apply();
        layout.ResetConstructionCosts();
        if(!editable)draft.Set("COST_BUILD_MODIFY",InfrastructureEdit.Modifier(road.Draft.Text).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture));
        draft.Text=layout.WithAutomaticBridgeClassification(layout.WithCrossingDefaults(draft.Text));
        if(!editable)StageRoadAssets(road,draft,copied.Layout+copied.OutsideObjects);
        using var renderer=new RoadLayoutRenderer();layout.GenerateIcon(renderer);
        return draft;
    }
    internal static DefinitionSave Prepare(RoadLayoutDraft road,RoadBridgePreset type,string name)=>DefinitionSave.Prepare(Draft(road,type,name),road.Draft.Source);
}
