using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;

namespace WorldOverhaul.Injector;

internal sealed class RoadLane
{
    internal const string UnwiredTram="tram_unwired";
    internal const string UnwiredToken="LANE_SPECIAL_TRAM_UNWIRED";
    internal static string SpecialFromToken(string token)=>token switch {
        "LANE_SPECIAL_TRAM"=>"tram",UnwiredToken=>UnwiredTram,"LANE_SPECIAL_TROLLEY"=>"trolley",_=>"none"
    };
    internal bool IsTram=>Special is "tram" or UnwiredTram;
    internal static bool UsesOverhead(string special)=>special is "tram" or "trolley";
    internal bool HasOverhead=>UsesOverhead(Special);
    // Both tram types use the same track artwork and per-metre rail recipe.
    internal string Overlay=>IsTram?"tram":Special;
    internal bool NeedsTramOrTrolleySupport=>IsTram||Special=="trolley"||
        OtherSupports.Any(s=>s.Equals("TRAMS",StringComparison.OrdinalIgnoreCase)||s.Equals("TROLLEYBUSES",StringComparison.OrdinalIgnoreCase));
    internal double Width;
    internal int? RenderChannel;
    internal string Direction="BOTH",Special="none",Surface="",Barrier="",Pole="",PolePosition="LEFT";
    internal double PoleRotation;
    internal double PoleSpacingMeters
    {
        get
        {
            string? row=Extra.FirstOrDefault(line=>Regex.IsMatch(line,@"^[ \t]*\$DISTANCE\b"));
            double value=RoadText.Numeric(row==null?"20":RoadText.Get(row,"DISTANCE")??"20");
            if(!double.IsFinite(value)||value<=0)throw new IOException("Pole spacing must be a positive number.");
            return value;
        }
        set
        {
            if(!double.IsFinite(value)||value<=0)throw new IOException("Pole spacing must be a positive number.");
            var rows=Extra.Select((line,index)=>(line,index)).Where(r=>Regex.IsMatch(r.line,@"^[ \t]*\$DISTANCE\b")).ToArray();
            if(rows.Length<=1&&PoleSpacingMeters==value)return;
            int insert=rows.Length>0?rows[0].index:Extra.Count;
            var comments=rows.Select(r=>RoadLight.PlacementComment(r.line)).Where(c=>c.Length>0).ToList();
            foreach(var row in rows.Reverse())Extra.RemoveAt(row.index);
            Extra.Insert(insert++,"$DISTANCE "+RoadText.Number(value)+(comments.Count>0?" "+comments[0]:""));
            if(comments.Count>0)comments.RemoveAt(0);
            Extra.InsertRange(insert,comments);
        }
    }
    internal double PoleStartSpacingMeters
    {
        get=>RoadLight.ReadStartSpacing(Extra);
        set=>RoadLight.SetStartSpacing(Extra,value);
    }
    internal string? ExtensionLaneToken;
    internal string? BarrierSpacing;
    internal string BarrierSpacingId="";
    internal bool Vehicles,Pedestrians,Junctions;
    internal bool IsDivider;
    internal bool BridgePedestrianCrossing;
    internal bool VehicleLane=>Vehicles||Special!="none"||OtherSupports.Contains("TRAMS");
    internal bool CarriesRoadTraffic=>!IsDivider&&(VehicleLane||OtherSupports.Any(s=>s is
        "VEHICLES" or "SERVICE_VEHICLES" or "EMERGENCY_VEHICLES" or "TROLLEYBUSES"));
    internal bool Divider=>IsDivider&&!VehicleLane&&!Pedestrians&&OtherSupports.Count==0;
    internal double MinimumWidth=>Divider ? .01 : 1;
    internal bool TramsOnly=>IsTram&&!Vehicles&&!Pedestrians&&OtherSupports.Count==0;
    internal List<string> OtherSupports=[],OtherCrossing=[],Extra=[];
    internal void SetTramsOnly(bool enabled){if(!IsTram)return;RoadLayoutDraft.ValidateLaneWidth(Width,false);Vehicles=!enabled;if(enabled){Pedestrians=false;OtherSupports.Clear();}}
    // Extra holds each nested mesh or tree as one string. Only inspect the first
    // directive so a prop's own placement survives removing the overhead line.
    internal static bool IsOverheadLine(string line,bool includePlacement=true)=>Regex.IsMatch(line,@"^[ \t]*\$(POLE_MODEL|POLE_MATERIAL|WIRES_TEXTURE)\b")
        ||includePlacement&&Regex.IsMatch(line,@"^[ \t]*\$(POSITION|ROTATION|DISTANCE|START_SPACING)\b");
    internal void SetSpecial(string special)
    {
        bool only=TramsOnly;
        if(Special!=special) {
            Pole="";
            Special=special;
            if(!HasOverhead){PolePosition="LEFT";PoleRotation=0;}
            for(int i=Extra.Count-1;i>=0;i--) {
                if(!IsOverheadLine(Extra[i],includePlacement:!HasOverhead))continue;
                string comment=RoadLight.PlacementComment(Extra[i]);
                if(comment.Length==0)Extra.RemoveAt(i);else Extra[i]=comment;
            }
        }
        if(special!="none")IsDivider=false;
        OtherSupports.RemoveAll(s=>s is "TRAMS" or "TROLLEYBUSES");
        if(only&&!IsTram)Vehicles=true;
    }
    internal RoadLane Copy()=>new(){Width=Width,IsDivider=IsDivider,ExtensionLaneToken=ExtensionLaneToken,RenderChannel=RenderChannel,Direction=Direction,Special=Special,Surface=Surface,Barrier=Barrier,BarrierSpacing=BarrierSpacing,BarrierSpacingId=BarrierSpacingId,Pole=Pole,PolePosition=PolePosition,PoleRotation=PoleRotation,Vehicles=Vehicles,Pedestrians=Pedestrians,Junctions=Junctions,BridgePedestrianCrossing=BridgePedestrianCrossing,OtherSupports=[..OtherSupports],OtherCrossing=[..OtherCrossing],Extra=[..Extra]};
}
internal sealed class RoadLight
{
    internal string Position="LEFT",Model="",Material="",CatalogueId="";
    internal RoadLane? Lane;
    internal double Offset;
    internal double StartSpacingMeters
    {
        get=>ReadStartSpacing(Extra);
        set=>SetStartSpacing(Extra,value);
    }
    internal static double ValidateStartSpacing(double value)
    {
        if(!double.IsFinite(value)||value<0)throw new IOException("Start spacing must be a nonnegative number.");
        return value;
    }
    internal static double ReadStartSpacing(List<string> lines)
    {
        // Only direct directives: lane Extra also contains complete nested blocks.
        string? row=lines.FirstOrDefault(line=>Regex.IsMatch(line,@"^[ \t]*\$START_SPACING\b"));
        return ValidateStartSpacing(RoadText.Numeric(row==null?"0":RoadText.Get(row,"START_SPACING")??"0"));
    }
    internal static void SetStartSpacing(List<string> lines,double value)
    {
        ValidateStartSpacing(value);
        var rows=lines.Select((line,index)=>(line,index)).Where(r=>Regex.IsMatch(r.line,@"^[ \t]*\$START_SPACING\b")).ToArray();
        if(rows.Length<=1&&ReadStartSpacing(lines)==value)return;
        int insert=rows.Length>0?rows[0].index:lines.Count;
        var comments=rows.Select(r=>PlacementComment(r.line)).Where(s=>s.Length>0).ToList();
        foreach(var row in rows.Reverse())lines.RemoveAt(row.index);
        if(value!=0) {
            lines.Insert(insert++,"$START_SPACING "+RoadText.Number(value)+(comments.Count>0?" "+comments[0]:""));
            if(comments.Count>0)comments.RemoveAt(0);
        }
        lines.InsertRange(insert,comments);
    }
    internal List<RoadLamp> Lamps=[];
    internal string? OriginalBlock,OriginalState;
    internal string State()=>JsonSerializer.Serialize(new {Position,Model,Material,CatalogueId,Offset,Lamps,Extra});
    internal List<string> Extra=[];
    // Keep spacing in the preserved placement lines so older callers and the
    // original-block comparison retain the authored directive and its comments.
    internal double? Spacing
    {
        get=>RoadText.Get(string.Join('\n',Extra),"DISTANCE") is string value?RoadText.Numeric(value):null;
        set
        {
            if(value is double spacing&&(!double.IsFinite(spacing)||spacing<=0))throw new IOException("Light spacing must be a positive number.");
            var rows=Extra.Select((line,index)=>(line,index)).Where(r=>Regex.IsMatch(r.line,@"^[ \t]*\$DISTANCE\b")).ToArray();
            if(rows.Length<=1&&Spacing==value)return;
            int insert=rows.Length>0?rows[0].index:Extra.Count;
            var comments=rows.Select(r=>PlacementComment(r.line)).Where(s=>s.Length>0).ToList();
            foreach(var row in rows.Reverse())Extra.RemoveAt(row.index);
            if(value.HasValue) {
                Extra.Insert(insert++,"$DISTANCE "+RoadText.Number(value.Value)+(comments.Count>0?" "+comments[0]:""));
                if(comments.Count>0)comments.RemoveAt(0);
            }
            Extra.InsertRange(insert,comments);
        }
    }
    internal static string PlacementComment(string line)
    {
        int hash=line.IndexOf('#'),slash=line.IndexOf("//",StringComparison.Ordinal);
        int start=hash<0?slash:slash<0?hash:Math.Min(hash,slash);
        return start<0?"":line[start..].TrimEnd('\r','\n');
    }
    internal RoadLight Copy()=>new(){Position=Position,Model=Model,Material=Material,CatalogueId=CatalogueId,Lane=Lane,Offset=Offset,Lamps=[..Lamps],Extra=[..Extra],OriginalBlock=OriginalBlock,OriginalState=OriginalState};
}

// Owns repeated blocks only. Scalar settings and unrelated mesh/identity blocks stay with DefinitionDraft.
internal sealed partial class RoadLayoutDraft
{
    internal readonly DefinitionDraft Draft;
    internal readonly RoadCatalogue Catalogue;
    internal readonly List<RoadLane> Lanes=[];
    internal readonly List<RoadLight> Lights=[];
    internal readonly bool Footpath,Bridge;
    internal const string FootpathAccess = "PEDESTRIANS SERVICE_VEHICLES";
    internal bool IsGroundFootpath => Draft.Family == "footpaths";
    private readonly bool enclosedLayout;
    internal string Outside="none",LaneLines="none";
    internal string OutsideStyle="solid",LaneLineStyle="dashed";
    internal string OutsideMarkingId="",LaneMarkingId="";
    internal RoadMarking Marking(string colour,string style,string? id=null)=>id!=null&&Catalogue.Markings.TryGetValue(id,out var selected)&&selected.ColourName==colour&&selected.Style==style?selected:Catalogue.Markings.Values.First(m=>m.ColourName==colour&&m.Style==style);
    internal bool PedestrianCrossings;
    internal bool RainSensitive,NoMarkings;
    internal RoadBridgePreset? BridgeType;
    internal double BridgeWidth;
    internal bool AutoFitBridgeWidth;
    internal double TotalWidth=>Lanes.Sum(l=>l.Width);
    internal string AutomaticCategory=>Bridge?AutomaticBridgeCategory():AutomaticClassification(Lanes.Select(l=>(l.Pedestrians,l.Special))).Category;
    internal string AutomaticSubcategory=>AutomaticClassification(Lanes.Select(l=>(l.Pedestrians,l.Special))).Subcategory;
    private string AutomaticBridgeCategory()
    {
        if(Lanes.Any(l=>l.Pedestrians))return "CATEGORY_ROAD_BRIDGE_RESIDENTIAL";
        var traffic=Lanes.Where(l=>l.VehicleLane).ToArray();
        bool oneWay=traffic.Length>0&&traffic[0].Direction is "A_TO_B" or "B_TO_A"&&traffic.All(l=>l.Direction==traffic[0].Direction);
        return "CATEGORY_ROAD_BRIDGE_"+(oneWay?"ONEWAY":"TWOWAY")+"_"+(traffic.Length>2?"LARGE":"SMALL");
    }
    internal string WithAutomaticBridgeClassification(string text)
    {
        // Some native bridges carry a separate power flag. Do not leave TRAM
        // behind when converting their last wired lane to a self-powered tram.
        if(RoadText.Get(text,"POWER_MODE") is {} current) {
            bool tram=Lanes.Any(l=>l.Special=="tram"),trolley=Lanes.Any(l=>l.Special=="trolley");
            string mode=(tram,trolley) switch {
                (true,true) when current=="TROLLEY"=>"TROLLEY",
                (true,_)=>"TRAM",(_,true)=>"TROLLEY",_=>"NONE"
            };
            if(mode!=current)text=InfrastructureEdit.Set(text,"POWER_MODE",mode);
        }
        return DefinitionDraft.WithFlag(DefinitionDraft.WithFlag(text,"CATEGORY_",AutomaticCategory),"SUBCATEGORY_",AutomaticSubcategory);
    }
    internal double? DrivingSpeedLimit(RoadBridgePreset? type=null)
    {
        double? limit=Bridge?(type??BridgeType)?.MaxSpeedKmh:null;
        if(!Footpath&&Lanes.Any(l=>l.Pedestrians&&l.VehicleLane))limit=Math.Min(limit??80,80);
        return limit;
    }
    internal void ValidateDrivingSpeed(string? value,RoadBridgePreset? type=null)
    {
        if(DrivingSpeedLimit(type) is double limit&&double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var speed)&&speed>limit)
            throw new IOException("This layout allows a maximum speed of "+RoadText.Number(limit)+" km/h.");
    }
    internal void ClampDrivingSpeed()
    {
        if(DrivingSpeedLimit() is double limit&&double.TryParse(Draft.Get("MAX_DRIVING_SPEED"),NumberStyles.Float,CultureInfo.InvariantCulture,out var speed)&&speed>limit)
            Draft.Set("MAX_DRIVING_SPEED",RoadText.Number(limit));
    }
    internal void ValidateBridgeSpeed(string? value,RoadBridgePreset? type=null)=>ValidateDrivingSpeed(value,type);
    internal void ClampBridgeSpeed()=>ClampDrivingSpeed();
    private static (string Category,string Subcategory) AutomaticClassification(IEnumerable<(bool Pedestrians,string Special)> lanes)
    {
        bool pedestrians=false,electric=false,unwired=false;
        foreach(var lane in lanes) {
            pedestrians|=lane.Pedestrians;
            electric|=RoadLane.UsesOverhead(lane.Special);
            unwired|=lane.Special==RoadLane.UnwiredTram;
        }
        return (pedestrians?"CATEGORY_RESIDENTIAL":"CATEGORY_HIGHWAY",
            electric?"SUBCATEGORY_ELECTRIC":unwired?"SUBCATEGORY_TRAM_UNWIRED":"SUBCATEGORY_REGULAR");
    }
    internal static string WithAutomaticRoadClassification(string text)
    {
        var lanes=LaneBlock.Matches(text).Cast<Match>().ToArray();
        if(lanes.Length==0)throw new IOException("This road has no lane layout to classify.");
        var classification=AutomaticClassification(lanes.Select(lane=>{
            var tokens=RoadText.Tokens(RepeatedBlock.Replace(lane.Value,""));
            var supports=(tokens.FirstOrDefault(t=>t.Key=="SUPPORTS").Value??"").Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            return (supports.Contains("PEDESTRIANS")||supports.Contains("ALL"),RoadLane.SpecialFromToken(lane.Groups[1].Value));
        }));
        return DefinitionDraft.WithFlag(DefinitionDraft.WithFlag(text,"CATEGORY_",classification.Category),"SUBCATEGORY_",classification.Subcategory);
    }
    internal double RequiredBridgeWidth=>TotalWidth/(BridgeType?.UsableDeck??1);
    internal string? BridgeLaneWidthError(double width,RoadBridgePreset? type=null)
    {
        var bridge=type??BridgeType;
        return Bridge&&bridge?.MaxWidthMetres is double maximum&&width>maximum+0.00001
            ?bridge.Name+" allows at most "+RoadText.Number(maximum)+" m of combined lane width. This layout would use "+RoadText.Number(width)+" m.":null;
    }
    internal void ValidateBridgeLaneWidth(double width,RoadBridgePreset? type=null)
    {
        if(BridgeLaneWidthError(width,type) is string error)throw new IOException(error);
    }
    internal bool ShowPedestrianCrossings=>Draft.Family=="roads";
    internal string? LaneObjectUnavailableReason=>Draft.Family is "road_tunnels" or "foot_tunnels"?"Lane objects are unavailable in tunnels.":null;
    internal string? LaneTreeUnavailableReason(RoadLane lane)=>LaneObjectUnavailableReason??TreeUnavailableReason(lane,Draft.Family is "road_bridges" or "foot_bridges");
    internal bool CanEditPedestrianCrossings=>ShowPedestrianCrossings&&Lanes.Any(l=>!l.Pedestrians&&(l.Divider||l.VehicleLane||l.OtherSupports.Count>0));
    internal bool EffectivePedestrianCrossings=>ShowPedestrianCrossings&&(!CanEditPedestrianCrossings||PedestrianCrossings);
    internal bool HasNonstandardVehicleWidths=>!Footpath&&Lanes.Any(l=>l.VehicleLane&&Math.Abs(l.Width-4.6)>0.000001);
    internal bool Changed=>Snapshot()!=initial;
    internal string? ValidationError;
    internal Func<string?>? ControlValidation;
    private readonly string initial,sourceFolder;
    private string sourceText;
    private string? laneLightBaselineState;
    private readonly string initialIconState;
    private string? generatedIconState;
    internal bool IconNeedsRefresh=>IconState()!=(Draft.GeneratedLayoutIcon!=null?generatedIconState:initialIconState);
    internal void GenerateIcon(RoadLayoutRenderer renderer)
    {
        if(IsGroundFootpath)throw new InvalidOperationException("Capture the footpath icon in the 3D viewer.");
        SetGeneratedIcon(Bridge?RoadLayoutRenderer.BridgeIcon(Draft,Draft.Text,BridgeType?.IconStamp):renderer.Icon(this));
    }
    internal void SetGeneratedIcon(byte[] bytes)
    {
        string state=IconState();
        Draft.GeneratedLayoutIcon=bytes;
        if(!Draft.UsesRoadIconBase)Draft.BareIcon=null;
        generatedIconState=state;
    }
    private string IconState()=>JsonSerializer.Serialize(new {
        bridge=BridgeType?.Id,bridgeStamp=BridgeType?.IconStamp,
        signs=IconSigns,
        lanes=Lanes.Select(l=>new {l.Width,direction=l.VehicleLane?l.Direction:"BOTH",l.Special,l.Surface,l.Barrier,l.Vehicles,l.Pedestrians,supports=l.OtherSupports.Order(StringComparer.Ordinal)}),
        lights=Lights.Select(l=>new {l.Position,l.Offset,l.CatalogueId,l.Model,l.Material,l.Lamps}),Outside,LaneLines,OutsideStyle,LaneLineStyle,OutsideMarkingId,LaneMarkingId,
        markings=Enumerable.Range(0,Lanes.Count+1).Select(i=>MarkingsAtBoundary(i).Select(m=>m.Id).ToArray()).ToArray()
    });
    private readonly string? originalBridgeId;
    private readonly double originalBridgeWidth;
    private string lastWritten;
    private readonly List<(RoadLane? Lane,bool AtEnd,string Text,RoadMarking? Marking)> layoutExtensions=[];
    private string initialOutsideMarking="",initialLaneMarking="";
    private readonly Dictionary<string,string?> scalarEdits=[];
    private readonly Dictionary<string,string> originalModels=[];
    private static readonly Regex LaneBlock=new(@"(?ms)^[ \t]*\$(LANE(?:_SPECIAL_[A-Z_]+)?)[ \t]*\r?\n.*?^[ \t]*\$LANE_ADD[^\r\n]*(?:\r?\n|$)");
    private static readonly Regex RepeatedBlock=new(@"(?ms)^[ \t]*\$(?<kind>LIGHTS|MESH|TREE)[ \t]*\r?\n.*?^[ \t]*\$\k<kind>_ADD[^\r\n]*(?:\r?\n|$)");
    private static readonly Regex LightBlock=new(@"(?ms)^[ \t]*\$LIGHTS[ \t]*\r?\n.*?^[ \t]*\$LIGHTS_ADD[^\r\n]*(?:\r?\n|$)");
    private static readonly Regex LayoutBlock=new(@"(?ms)^[ \t]*\$ROAD_LAYOUT_START[^\r\n]*\r?\n.*?^[ \t]*\$ROAD_LAYOUT_END[^\r\n]*(?:\r?\n|$)");
    // Include unknown extension lines between a phase header and its last
    // recognized member, but never swallow trailing identity/layout directives.
    private static readonly Regex PhaseBlock=ConstructionResourceEdits.Phases;
    internal RoadIconSigns IconSigns=>Footpath||Draft.IsRoadRamp?default:RoadIconSigns.Select(Lanes,Draft.Family,EffectivePedestrianCrossings);

    // Of the structures with authored artwork, only tunnels take signs.
    internal static RoadIconSigns StructureSigns(string text,string family)
    {
        if(family!="road_tunnels")return default;
        var lanes=LaneBlock.Matches(text).Select(m=>ReadAccess(m.Groups[1].Value,
            RoadText.Tokens(RepeatedBlock.Replace(m.Value,"")))).ToArray();
        return RoadIconSigns.Select(lanes,family,false);
    }

    private static RoadLane ReadAccess(string token,List<(string Key,string Value)> tokens)
    {
        string Value(string key,string fallback="")=>tokens.FirstOrDefault(t=>t.Key==key).Value??fallback;
        var supports=Value("SUPPORTS").Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        var crossing=Value("CROSSING").Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        var lane=new RoadLane {
            IsDivider=token=="LANE_SPECIAL_DIVIDER",Direction=Value("DIRECTION","BOTH"),Special=RoadLane.SpecialFromToken(token),
            Vehicles=supports.Contains("ROAD_VEHICLES")||supports.Contains("ALL"),
            Pedestrians=supports.Contains("PEDESTRIANS")||supports.Contains("ALL"),
            Junctions=crossing.Contains("ROAD_VEHICLES")||crossing.Contains("ALL"),
            BridgePedestrianCrossing=crossing.Contains("PEDESTRIANS")||crossing.Contains("ALL"),
            OtherSupports=supports.Where(s=>s is not ("ROAD_VEHICLES" or "PEDESTRIANS" or "NONE" or "ALL")).ToList(),
            OtherCrossing=crossing.Where(s=>s is not ("ROAD_VEHICLES" or "PEDESTRIANS" or "NONE" or "ALL")).ToList()
        };
        if(lane.IsTram)lane.OtherSupports.RemoveAll(s=>s=="TRAMS");
        if(lane.Special=="trolley")lane.OtherSupports.RemoveAll(s=>s=="TROLLEYBUSES");
        return lane;
    }
    internal RoadLayoutDraft(DefinitionDraft draft,RoadCatalogue catalogue)
    {
        Draft=draft;Catalogue=catalogue;Footpath=draft.Family is "footpaths" or "foot_bridges" or "foot_tunnels";Bridge=draft.Family=="road_bridges";
        sourceText=draft.Text;lastWritten=sourceText;sourceFolder=draft.AssetFolder;
        enclosedLayout=!IsGroundFootpath&&(LayoutBlock.IsMatch(sourceText)||!Footpath);
        RainSensitive=draft.Get("RAIN_SENSITIVE")!=null;
        // The shared crossing option governs the lanes that pedestrians cannot
        // already traverse. Sidewalk crossing permissions must not turn it back
        // on after a road-wide opt-out is saved and reopened.
        PedestrianCrossings=ShowPedestrianCrossings;
        if(IsGroundFootpath&&IsDecoratedPedestrianPath(sourceText))footpathSupports="PEDESTRIANS";
        string editorText=IsGroundFootpath?FootpathLaneText(sourceText):sourceText;
        var sourceLanes=LaneBlock.Matches(editorText).Cast<Match>().ToList();
        foreach(Match m in sourceLanes) {
            var tokens=RoadText.Tokens(RepeatedBlock.Replace(m.Value,""));string Value(string k,string fallback="")=>tokens.FirstOrDefault(t=>t.Key==k).Value??fallback;
            string material=Value("SURFACE",Value("SURFACE_TEXTURE"));
            var surface=catalogue.MatchSurface(material,sourceText);
            string surfaceId=surface?.Id??material;
            var lane=ReadAccess(m.Groups[1].Value,tokens);
            lane.Width=RoadText.Numeric(Value("WIDTH"));lane.Surface=surfaceId;
            if(lane.Special=="none"&&m.Groups[1].Value is not ("LANE" or "LANE_SPECIAL_DIVIDER"))lane.ExtensionLaneToken=m.Groups[1].Value;
            if(int.TryParse(Value("RENDER_CHANNEL"),out int channel))lane.RenderChannel=channel;
            if(Footpath)lane.Pedestrians=true;
            string[] managed=["WIDTH","DIRECTION","SURFACE","SURFACE_TEXTURE","RENDER_CHANNEL","SUPPORTS","CROSSING","LANE_ADD"];
            lane.Extra=PreservedLaneLines(m.Value,managed.Append(m.Groups[1].Value));
            if(lane.HasOverhead){_ = lane.PoleSpacingMeters;_ = lane.PoleStartSpacingMeters;lane.Pole=catalogue.MatchPole(lane.Special,Value("POLE_MODEL"),Value("POLE_MATERIAL"),sourceFolder)?.Id??"";lane.PolePosition=Value("POSITION","LEFT");lane.PoleRotation=RoadText.Numeric(Value("ROTATION","0"));lane.Extra.RemoveAll(t=>Regex.IsMatch(t,@"^\$(POSITION|ROTATION)\b"));}
            Lanes.Add(lane);
            if(!lane.Pedestrians&&(lane.Divider||lane.VehicleLane||lane.OtherSupports.Count>0)&&tokens.Any(t=>t.Key=="CROSSING")&&!lane.BridgePedestrianCrossing)PedestrianCrossings=false;
        }
        NoMarkings=!Footpath&&Lanes.Count>0&&Lanes.All(l=>l.Extra.Contains("$NO_MARKINGS"));
        if(Lanes.Count==0&&!draft.NewDefinition)throw new IOException("This definition has no lane layout to edit.");
        if(Footpath&&Lanes.Count!=1)throw new IOException("Footpath editing requires a single lane; the existing definition was preserved.");
        int completedLanes=0;
        foreach(var token in RoadText.Tokens(LayoutBlock.Match(sourceText).Value)) {
            if(token.Key=="LANE_ADD")completedLanes++;
            if(token.Key!="ADD_LINES")continue;
            var marking=catalogue.Markings.Values.FirstOrDefault(m=>m.Token=="$ADD_LINES "+token.Value);
            if(marking==null)continue;
            if(completedLanes==0||completedLanes==Lanes.Count){Outside=marking.ColourName;OutsideStyle=marking.Style;OutsideMarkingId=marking.Id;}
            else {LaneLines=marking.ColourName;LaneLineStyle=marking.Style;LaneMarkingId=marking.Id;}
        }
        foreach(Match m in LightBlock.Matches(editorText)) {
            string Value(string key,string fallback="")=>RoadText.Get(m.Value,key)??fallback;
            string lightId=Value("LIGHT_MODEL");var preset=catalogue.Lights.FirstOrDefault(p=>p.Id==lightId);
            if(lightId.Length>0&&preset==null)throw new IOException("Unknown lighting catalogue reference: "+lightId);
            int owner=sourceLanes.FindIndex(l=>m.Index>=l.Index&&m.Index+m.Length<=l.Index+l.Length);
            var light=new RoadLight {Lane=owner>=0?Lanes[owner]:null,Position=Value("POSITION","LEFT"),Offset=RoadText.Numeric(Value("OFFSET","0")),CatalogueId=lightId,Model=preset?.Model??RoadText.Asset(sourceFolder,Value("MODEL")),Material=preset?.Material??RoadText.Asset(sourceFolder,Value("MATERIAL"))};
            if(preset!=null)light.Lamps=preset.Lamps.ToList();
            foreach(Match lamp in Regex.Matches(m.Value,@"(?ms)^\s*\$LAMP[ \t]*\r?\n.*?^\s*\$LAMP_ADD[^\r\n]*")) {
                double Number(string k)=>RoadText.Numeric(RoadText.Get(lamp.Value,k)??"0");
                light.Lamps.Add(new(Number("OFFSET_X"),Number("OFFSET_Y"),Number("OFFSET_Z"),Number("RADIUS")));
            }
            var outsideLamps=Regex.Replace(m.Value,@"(?ms)^\s*\$LAMP[ \t]*\r?\n.*?^\s*\$LAMP_ADD[^\r\n]*","");
            light.Extra=PreservedLines(outsideLamps,["LIGHTS","LIGHTS_ADD","POSITION","OFFSET","LIGHT_MODEL","MODEL","MATERIAL"]);
            _ = light.StartSpacingMeters;light.OriginalBlock=m.Value;light.OriginalState=light.State();
            Lights.Add(light);
        }
        if(Bridge) {
            BridgeType=catalogue.Bridges.FirstOrDefault(b=>b.Id==draft.Get("CONVERSION_GROUP")||b.Geometry.GetValueOrDefault("CONVERSION_GROUP")==draft.Get("CONVERSION_GROUP"))??catalogue.Bridges.FirstOrDefault(b=>Path.GetFileName(b.Models["PRIMARY_MODEL"])==draft.Get("PRIMARY_MODEL"));
            // Prefab ramp meshes have their own names. Their deck material
            // identifies the structural catalogue entry shared by both widths.
            if(BridgeType==null&&draft.Get("IS_RAMP")!=null&&
                Path.GetFileName(draft.Get("PRIMARY_MATERIAL"))=="onelane_prefab.mtl")
                BridgeType=catalogue.Bridges.SingleOrDefault(b=>b.Id=="road_bridge_prefab");
            foreach(string key in BridgeStructure.ModelTokens)if(draft.Get(key) is string name)originalModels[key]=RoadText.Asset(sourceFolder,name);
            if(draft.IsNew&&BridgeType!=null)BridgeWidth=BridgeType.Width;
            else if(originalModels.TryGetValue("PRIMARY_MODEL",out var primary)&&File.Exists(primary))BridgeWidth=NmfDimensions.Read(primary).Width;
        }
        ReadBarriers();
        ReadLayoutExtensions();
        initialOutsideMarking=OutsideMarkingState();initialLaneMarking=LaneMarkingState();
        originalBridgeId=BridgeType?.Id;originalBridgeWidth=BridgeWidth;initial=Snapshot();initialIconState=IconState();
    }
    private string Snapshot()=>JsonSerializer.Serialize(new {lanes=Lanes.Select(l=>new {l.Width,l.IsDivider,l.RenderChannel,l.ExtensionLaneToken,l.Direction,l.Special,l.Surface,l.Barrier,l.BarrierSpacing,l.BarrierSpacingId,l.Pole,l.PolePosition,l.PoleRotation,l.Vehicles,l.Pedestrians,l.Junctions,l.BridgePedestrianCrossing,l.OtherSupports,l.OtherCrossing,l.Extra}),lights=Lights.Select(l=>new{lane=l.Lane==null?-1:Lanes.IndexOf(l.Lane),l.Position,l.Offset,l.CatalogueId,l.Model,l.Material,l.Lamps,l.Extra}),Outside,LaneLines,OutsideStyle,LaneLineStyle,OutsideMarkingId,LaneMarkingId,NoMarkings,PedestrianCrossings,bridge=BridgeType?.Id,BridgeWidth,boundaries=Enumerable.Range(0,Lanes.Count+1).Select(i=>ExtensionsAtBoundary(i).Select(e=>e.Text).ToArray()).ToArray()});
    internal void SetNoMarkings(bool value)
    {
        NoMarkings=value;
        foreach(var lane in Lanes)lane.Extra.RemoveAll(t=>t=="$NO_MARKINGS");
        if(value)Outside=LaneLines="none";
    }
    internal RoadSurface? Surface(RoadLane lane)=>Catalogue.Surfaces.FirstOrDefault(s=>s.Id==lane.Surface);
    internal string PreviewLaneSurface(RoadLane lane,string surfaceId)
    {
        int index=Lanes.IndexOf(lane);
        if(index<0)throw new IOException("The selected lane no longer exists.");
        if(!Catalogue.Surfaces.Any(surface=>surface.Id==surfaceId))throw new IOException("This surface is no longer available.");
        var lanes=LaneBlock.Matches(Draft.Text);
        if(lanes.Count!=Lanes.Count)throw new IOException("The road layout changed. Reopen this selector.");
        var original=lanes[index];
        var token=new Regex(@"(?m)^(?<indent>[ \t]*)\$SURFACE(?:_TEXTURE)?\b[^\r\n]*");
        if(token.Matches(original.Value).Count!=1)throw new IOException("This lane needs one surface reference before it can be previewed.");
        string block=token.Replace(original.Value,match=>{
            string comment=RoadLight.PlacementComment(match.Value);
            return match.Groups["indent"].Value+"$SURFACE "+surfaceId+(comment.Length>0?" "+comment:"");
        });
        string text=Draft.Text.Remove(original.Index,original.Length).Insert(original.Index,block);
        return RepriceLayout(text, previewSurfaceLane:lane, previewSurfaceId:surfaceId);
    }
    internal void ReplaceFootpathSurface(RoadLane lane,string surfaceId)
    {
        string text=FootpathLaneText(PreviewLaneSurface(lane,surfaceId));
        string previous=lane.Surface;
        lane.Surface=surfaceId;
        try { CommitLaneEdit(text); }
        catch { lane.Surface=previous;throw; }
    }
    internal RoadLane AddDefaultLane(string? preferredSurfaceId=null)
    {
        if(Footpath)throw new IOException("Footpaths use one lane.");
        if(Lanes.Count>=128)throw new IOException("A layout supports 1–128 lanes.");
        ValidateBridgeLaneWidth(TotalWidth+2);
        var surface=Catalogue.Surfaces.FirstOrDefault(s=>s.Id==preferredSurfaceId)
            ??Catalogue.Surfaces.FirstOrDefault(s=>s.Id==Lanes.LastOrDefault()?.Surface)
            ??Catalogue.Surfaces.FirstOrDefault(s=>s.Id=="asphalt_lane")
            ??Catalogue.Surfaces.FirstOrDefault()
            ??throw new IOException("No lane surfaces are available.");
        var lane=new RoadLane{Width=2,Surface=surface.Id,Direction="NONE"};
        Lanes.Add(lane);
        return lane;
    }
    internal static void ValidateLaneWidth(double width,bool divider)
    {
        double minimum=divider ? .01 : 1;
        if(!double.IsFinite(width)||width<minimum||width>1000)
            throw new IOException(divider?"Divider width must be between 0.01 and 1000 metres.":"General, tram and trolley lanes must be at least 1 metre wide (up to 1000 metres).");
    }
    internal void SetLaneWidth(RoadLane lane,double width)
    {
        ValidateLaneWidth(width,lane.Divider);
        ValidateBridgeLaneWidth(TotalWidth-lane.Width+width);
        if(IsGroundFootpath&&Lanes.Count==1&&ReferenceEquals(lane,Lanes[0])) {
            // Keep the complete authored placement sequence while adjusting this scalar.
            string text=FootpathLaneText(Draft.Text,width);
            double previous=lane.Width;lane.Width=width;
            try {CommitLaneEdit(text);}
            catch {lane.Width=previous;throw;}
        }else lane.Width=width;
    }
    internal void StandardizeVehicleWidths()
    {
        ValidateBridgeLaneWidth(Lanes.Sum(l=>l.VehicleLane?4.6:l.Width));
        foreach(var lane in Lanes.Where(l=>l.VehicleLane))lane.Width=4.6;
    }
    internal void SetPedestrians(RoadLane lane,bool enabled)
    {
        if(IsGroundFootpath&&!enabled)throw new IOException("Pedestrians always have access to footpaths.");
        ValidateLaneWidth(lane.Width,lane.IsDivider&&!lane.VehicleLane&&!enabled&&lane.OtherSupports.Count==0);
        if(enabled&&!IsGroundFootpath)ClearLaneBarrier(lane);
        lane.Pedestrians=enabled;if(enabled)lane.IsDivider=false;if(!lane.VehicleLane)lane.Direction=enabled?"BOTH":"NONE";
        ClampDrivingSpeed();
    }
    internal void SetVehicles(RoadLane lane,bool enabled)
    {
        if(IsGroundFootpath)throw new IOException("Footpath access is fixed.");
        if(enabled)ValidateBridgeLaneWidth(TotalWidth-lane.Width+4.6);
        if(!enabled)ValidateLaneWidth(lane.Width,lane.IsDivider&&!lane.Pedestrians&&lane.OtherSupports.Count==0);
        if(enabled)ClearLaneBarrier(lane);
        lane.Vehicles=enabled;
        if(enabled){lane.IsDivider=false;lane.Width=4.6;if(lane.Direction is "NONE" or "BOTH")lane.Direction="A_TO_B";}
        else if(!lane.IsTram){
            if(lane.HasOverhead)lane.SetSpecial("none");
            lane.Direction=lane.Pedestrians?"BOTH":"NONE";
        }
        ClampDrivingSpeed();
    }
    internal void SetLight(string position,bool enabled)
    {
        if(!enabled){Lights.RemoveAll(l=>l.Position==position);return;}
        var preset=Catalogue.Lights.First(p=>p.Positions.Contains(position));
        SelectLight(position,preset);
    }
    internal void SelectLight(string position,RoadLightPreset? preset)
    {
        if(position is not ("LEFT" or "CENTER" or "RIGHT")||Footpath&&position=="CENTER")throw new IOException("Unsupported light position.");
        if(preset!=null&&(!Catalogue.Lights.Contains(preset)||!preset.Positions.Contains(position)))throw new IOException("This light cannot be placed at that position.");
        var previous=Lights.FirstOrDefault(l=>l.Position==position)??(Footpath?Lights.FirstOrDefault():null);
        Lights.RemoveAll(l=>l.Position==position);
        if(preset==null)return;
        if(Footpath)Lights.Clear();
        Lights.Add(new(){Lane=previous?.Lane??LightLane(position),Position=position,CatalogueId=preset.Id,Model=preset.Model,Material=preset.Material,Offset=previous?.Offset??(position=="CENTER"?0:.3),Lamps=preset.Lamps.Select(l=>Footpath?l with {Radius=3}:l).ToList(),Extra=previous?.Extra.ToList()??[]});
    }
    private RoadLane LightLane(string position)=>position switch {
        "LEFT"=>Lanes[0],"RIGHT"=>Lanes[^1],
        _=>Lanes.FirstOrDefault(l=>Math.Abs(LaneCenter(l))<=l.Width/2+1e-8)??Lanes[0]
    };
    internal double LightCenter(RoadLight light)
    {
        var lane=light.Lane;
        if(lane==null)return light.Position switch {"LEFT"=>-TotalWidth/2+light.Offset,"RIGHT"=>TotalWidth/2-light.Offset,_=>light.Offset};
        return LaneCenter(lane)+(light.Position switch {"LEFT"=>-lane.Width/2+light.Offset,"RIGHT"=>lane.Width/2-light.Offset,_=>light.Offset});
    }
    private void AppendLight(StringBuilder target,RoadLight light,string newline)
    {
        _ = light.StartSpacingMeters;
        light=EffectiveLightPlacement(light);
        if(light.OriginalBlock!=null&&light.State()==light.OriginalState){target.Append(light.OriginalBlock);return;}
        target.Append("$LIGHTS"+newline+"$POSITION "+light.Position+newline+"$OFFSET "+RoadText.Number(light.Offset)+newline);
        if(light.CatalogueId.Length>0)target.Append("$LIGHT_MODEL "+light.CatalogueId+newline);
        else target.Append("$MODEL "+Stage(light.Model)+newline+"$MATERIAL "+Stage(light.Material)+newline);
        foreach(string extra in light.Extra)target.Append(extra+newline);
        if(light.CatalogueId.Length==0)foreach(var lamp in light.Lamps)target.Append("$LAMP"+newline+"$OFFSET_X "+RoadText.Number(lamp.X)+newline+"$OFFSET_Y "+RoadText.Number(lamp.Y)+newline+"$OFFSET_Z "+RoadText.Number(lamp.Z)+newline+"$RADIUS "+RoadText.Number(Footpath?3:lamp.Radius)+newline+"$LAMP_ADD"+newline);
        target.Append("$LIGHTS_ADD"+newline);
    }
    internal void RemoveLane(int index)
    {
        if(IsGroundFootpath)throw new IOException("Footpaths use one lane.");
        var lane=Lanes[index];Lights.RemoveAll(l=>ReferenceEquals(l.Lane,lane));Lanes.RemoveAt(index);
    }
    internal void DuplicateLane(int index)
    {
        if(IsGroundFootpath)throw new IOException("Footpaths use one lane.");
        ValidateBridgeLaneWidth(TotalWidth+Lanes[index].Width);
        var source=Lanes[index];var copy=source.Copy();Lanes.Insert(index+1,copy);
        foreach(var light in Lights.Where(l=>ReferenceEquals(l.Lane,source)).ToArray())Lights.Add(new(){Lane=copy,Position=light.Position,Model=light.Model,Material=light.Material,CatalogueId=light.CatalogueId,Offset=light.Offset,Lamps=light.Lamps.ToList(),Extra=light.Extra.ToList(),OriginalBlock=light.OriginalBlock,OriginalState=light.OriginalState});
    }
    internal RoadLightPreset? LightPreset(RoadLight light)=>Catalogue.Lights.FirstOrDefault(p=>p.Id==light.CatalogueId)??Catalogue.Lights.FirstOrDefault(p=>
        p.Positions.Contains(light.Position)&&Path.GetFileName(p.Model).Equals(Path.GetFileName(light.Model),StringComparison.OrdinalIgnoreCase));
    internal RoadProp? PoleFor(RoadLane lane)=>lane.HasOverhead?Catalogue.Props.FirstOrDefault(p=>p.Id==lane.Pole&&p.Type==lane.Special):null;
    internal void SelectPole(RoadLane lane,string id)
    {
        if(!Catalogue.Props.Any(p=>p.Id==id&&p.Type==lane.Special))throw new IOException("Choose a pole for this lane's support type.");
        lane.Pole=id;
    }
    internal void SelectBridge(RoadBridgePreset preset)
    {
        ValidateBridgeLaneWidth(TotalWidth,preset);
        BridgeType=preset;BridgeWidth=Lanes.Count>0?RequiredBridgeWidth:preset.Width;
        ClampBridgeSpeed();
        Draft.BridgeCatalogueSource=preset.CatalogueSource;
    }
    private string Stage(string source)
    {
        bool imported=Draft.ImportedAssets.TryGetValue(Path.GetRelativePath(Draft.AssetFolder,source),out var retained);
        bool catalogueMaterial=Catalogue.MaterialDefinitions.TryGetValue(source,out var definition);
        if(!imported&&!catalogueMaterial&&!File.Exists(source))throw new IOException("Missing asset: "+source);
        if(!imported&&!catalogueMaterial&&new FileInfo(source).Length>64*1024*1024)throw new IOException("Asset exceeds 64 MiB.");
        byte[] bytes=imported?retained!:catalogueMaterial?Encoding.UTF8.GetBytes(definition!):File.ReadAllBytes(source);
        if(Path.GetExtension(source).Equals(".mtl",StringComparison.OrdinalIgnoreCase)) {
            string material=Encoding.UTF8.GetString(bytes);
            material=Regex.Replace(material,@"(?mi)^([ \t]*\$TEXTURE_(?:NOMIP_)?MTL[ \t]+\d+[ \t]+)(\S+)",m=>m.Groups[1].Value+Stage(RoadText.Asset(Path.GetDirectoryName(source)!,m.Groups[2].Value)));
            bytes=Encoding.UTF8.GetBytes(material);
        }
        string filename=Path.GetFileName(source);
        if(Draft.LayoutAssets.TryGetValue(filename,out var staged)&&!staged.SequenceEqual(bytes)) {
            // Different library models can use different textures with the same name.
            // Keep original filenames unless a collision requires an explicit alias.
            filename=Path.GetFileNameWithoutExtension(source)+"_"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..12].ToLowerInvariant()+Path.GetExtension(source);
            if(Draft.LayoutAssets.TryGetValue(filename,out staged)&&!staged.SequenceEqual(bytes))throw new IOException("Conflicting asset: "+filename);
        }
        Draft.LayoutAssets[filename]=bytes;return filename;
    }
    internal string Crossing(RoadLane lane)
    {
        if(IsGroundFootpath)return FootpathAccess;
        if(Bridge)return "NONE";
        if(!lane.Divider&&!lane.VehicleLane&&!lane.Pedestrians&&lane.OtherSupports.Count==0)return "NONE";
        bool divider=!lane.VehicleLane&&!lane.Pedestrians;
        // Tunnel crossings are authored per lane. Changing the tram supply
        // must not open a road crossing through a tunnel.
        bool tunnel=Draft.Family=="road_tunnels";
        bool pedestrians=tunnel?lane.BridgePedestrianCrossing:lane.Pedestrians||PedestrianCrossings;
        if(divider)return (lane.Junctions,pedestrians) switch {(true,true)=>"ALL",(true,false)=>"ROAD_VEHICLES",(false,true)=>"PEDESTRIANS",_=>"NONE"};
        var categories=lane.OtherCrossing.Where(s=>s!="PEDESTRIANS").ToList();
        if(tunnel?lane.Junctions:lane.Vehicles||lane.IsTram||lane.OtherSupports.Contains("TRAMS"))categories.Add("ROAD_VEHICLES");
        if(pedestrians)categories.Add("PEDESTRIANS");
        return categories.Count>0?string.Join(' ',categories.Distinct()):"NONE";
    }
    internal List<RoadPhase> Recipe() => Recipe(Draft.Text);

    private List<RoadPhase> Recipe(string text,RoadLane? previewSurfaceLane=null,string? previewSurfaceId=null,
        IEnumerable<RoadLight>? previewLights=null)
    {
        var result=new List<RoadPhase>();
        void Add(RoadPhase p) {
            int existing=result.FindIndex(q=>q.Signature==p.Signature&&q.Occurrence==p.Occurrence);
            if(existing<0){result.Add(p.Scale(1));return;}
            foreach(var pair in p.Cost)result[existing].Cost[pair.Key]=result[existing].Cost.GetValueOrDefault(pair.Key)+pair.Value;
        }
        if(Bridge) {
            if(BridgeType==null) {
                var legacy=DefinitionPricing.LegacyBridgeStructure(Draft,BridgeWidth);
                if(legacy.Count==0)throw new IOException("No construction recipe is available for this bridge model.");
                foreach(var phase in legacy)Add(phase);
            }else {
                if(BridgeType.Phases.Count==0)throw new IOException("No catalogue construction recipe is available for this bridge type.");
                foreach(var phase in BridgeType.Phases)Add(phase.Scale(BridgeWidth/BridgeType.Width));
            }
        }
        foreach(var lane in Lanes) {
            string? reference=ReferenceEquals(lane,previewSurfaceLane)?previewSurfaceId:lane.Surface;
            var surface=Catalogue.Surfaces.FirstOrDefault(entry=>entry.Id==reference)
                ??throw new IOException("Choose a catalogue surface for each lane before changing the layout.");
            foreach(var phase in surface.Phases)Add(phase.Scale(lane.Width));
        }
        var shared=new HashSet<string>(StringComparer.Ordinal);
        void AddShared(RoadPhase phase) {
            string key=JsonSerializer.Serialize(new {phase.Signature,phase.Occurrence,Cost=phase.Cost.OrderBy(p=>p.Key)});
            if(shared.Add(key))Add(phase.Scale(1) with {Role="shared poles and footings"});
        }
        foreach(var light in previewLights??Lights) {
            var preset=LightPreset(light)??throw new IOException("No catalogue construction recipe is available for a legacy light.");
            foreach(var phase in Catalogue.Specials[preset.ConstructionKey].Phases)AddShared(phase);
        }
        foreach(var lane in Lanes.Where(l=>l.Special!="none")) {
            // Overlay construction is a non-era base contribution; era poles are
            // appended by the registry and must never enter the saved recipe.
            foreach(var phase in Catalogue.Specials[lane.Overlay].Phases)Add(phase);
            if(!lane.HasOverhead)continue;
            var pole=PoleFor(lane);
            if(pole==null&&lane.Extra.Any(line=>RoadText.Get(line,"POLE_MODEL")!=null||RoadText.Get(line,"POLE_MATERIAL")!=null))
                throw new IOException("No catalogue construction recipe is available for a legacy pole.");
            if(pole is {EraSupported:false})foreach(var phase in pole.Phases)Add(phase);
        }
        foreach(Match mesh in MeshBlock.Matches(text)) {
            string? furniture=RoadText.Get(mesh.Value,"PROP_MODEL");
            string? barrier=RoadText.Get(mesh.Value,"BARRIER_MODEL");
            if(furniture==null&&barrier==null&&IsLaneProp(mesh.Value,LanePropKind.Barrier))
                barrier=Catalogue.Barriers.First(entry=>Path.GetFileName(entry.Model)==RoadText.Get(mesh.Value,"MODEL")&&
                    Path.GetFileName(entry.Material)==RoadText.Get(mesh.Value,"MATERIAL")).Id;
            if(barrier!=null) {
                var prop=PropFor(LanePropKind.Barrier,barrier)
                    ??throw new IOException("No catalogue construction recipe is available for barrier "+barrier+".");
                if(!prop.EraSupported)foreach(var phase in prop.Phases)Add(phase);
            }
            if(furniture!=null) {
                if(PropFor(LanePropKind.Furniture,furniture) is {} prop) {
                    if(!prop.EraSupported)foreach(var phase in prop.Phases)Add(phase);
                }else {
                    // The footpath catalogue does not load the road furniture geometry.
                    foreach(var phase in FlatComponentPhases("props",furniture))Add(phase);
                }
            }
        }
        foreach(var token in RoadText.Tokens(text).Where(token=>token.Key=="TREE_HOLE_MODEL"))
            foreach(var phase in FlatComponentPhases("tree_holes",token.Value))Add(phase);
        return result;
    }

    private List<RoadPhase> FlatComponentPhases(string catalogue,string reference)
    {
        var matches=CatalogueFiles.Read(Catalogue.Runtime,catalogue)
            .SelectMany(file=>file.Entries.EnumerateArray().Select(entry=>(Entry:entry,file.EraSupported)))
            .Where(item=>(IsGroundFootpath&&catalogue=="tree_holes"?CatalogueIdentity.FootpathReference(item.Entry):
                CatalogueIdentity.Reference(item.Entry))==reference).ToArray();
        if(matches.Length!=1)throw new IOException("No catalogue construction recipe is available for "+reference+".");
        return matches[0].EraSupported?[]:RoadCatalogue.Phases(matches[0].Entry);
    }

    private string RepriceLayout(string text,RoadLane? previewSurfaceLane=null,string? previewSurfaceId=null,
        IEnumerable<RoadLight>? previewLights=null)
    {
        // Footbridges and tunnels also need the structural prices assembled by DefinitionPricing.
        if(Lanes.Count==0||Draft.Family is "foot_bridges" or "road_tunnels" or "foot_tunnels")return text;
        List<RoadPhase> recipe;
        try {recipe=Recipe(text,previewSurfaceLane,previewSurfaceId,previewLights);}
        catch(IOException) {return text;} // A partial catalogue recipe would erase unpriced work.
        if(recipe.Count==0)return text;
        return ConstructionResourceEdits.ReplacePhases(text,string.Concat(recipe.Select(phase=>phase.Write(Draft.Newline))));
    }

    internal void Apply()
    {
        try {ApplyCore();Draft.Text=NormalizeLightFacing(Draft.Text);if(Bridge){Draft.Text=WithCrossingDefaults(Draft.Text);if(Lanes.Count>0)Draft.Text=WithAutomaticBridgeClassification(Draft.Text);}lastWritten=Draft.Text;ValidationError=null;}catch(Exception e) when(e is IOException or InvalidOperationException or ArgumentException){ValidationError=e.Message;throw;}
    }
    internal void ResetConstructionCosts()
    {
        try {ResetConstructionCostsCore();ValidationError=null;}
        catch(Exception e) when(e is IOException or InvalidOperationException or ArgumentException){ValidationError=e.Message;throw;}
    }
    private void ResetConstructionCostsCore()
    {
        string text=InfrastructureEdit.WithModifier(RepriceLayout(Draft.Text),1m);
        // Capture pending scalar edits before advancing the recipe baseline.
        // Keep sourceText as the geometric/structural source for bridge scaling.
        ScalarBaseline();
        scalarEdits["COST_BUILD_MODIFY"]=Regex.Match(text,@"(?m)^[ \t]*\$COST_BUILD_MODIFY\b[^\r\n]*").Value;
        scalarEdits["BUILD_COST_MODIFY"]=null;
        Draft.Text=text;lastWritten=text;
    }
    internal static string WithPoleDefaults(string text)=>LaneBlock.Replace(text,match=>{
        if(match.Groups[1].Value is not ("LANE_SPECIAL_TRAM" or "LANE_SPECIAL_TROLLEY"))return match.Value;
        string nl=match.Value.Contains("\r\n")?"\r\n":"\n",added="";
        if(RoadText.Get(match.Value,"POSITION")==null)added+="$POSITION LEFT"+nl;
        if(RoadText.Get(match.Value,"ROTATION")==null)added+="$ROTATION 0"+nl;
        return Regex.Replace(match.Value,@"(?m)^(?<indent>[ \t]*)\$LANE_ADD",m=>added+m.Value);
    });
    internal string WithCrossingDefaults(string text)
    {
        if(IsGroundFootpath)return FootpathLaneText(text);
        if(Bridge)return LaneBlock.Replace(text,match=>{
            string nl=match.Value.Contains("\r\n")?"\r\n":"\n";
            var crossing=new Regex(@"(?m)^(?<indent>[ \t]*)\$CROSSING\b[^\r\n]*");
            if(crossing.IsMatch(match.Value))return crossing.Replace(match.Value,m=>{
                string comment=RoadLight.PlacementComment(m.Value);
                return m.Groups["indent"].Value+"$CROSSING NONE"+(comment.Length>0?" "+comment:"");
            });
            return Regex.Replace(match.Value,@"(?m)^(?<indent>[ \t]*)\$LANE_ADD",m=>m.Groups["indent"].Value+"$CROSSING NONE"+nl+m.Value);
        });
        // Opening a definition must preserve its bytes. On explicit Save only,
        // make the editor's default-on choice real for the native parser, whose
        // omitted CROSSING otherwise inherits only the lane's support classes.
        if(!ShowPedestrianCrossings||!PedestrianCrossings)return text;
        return LaneBlock.Replace(text,match=>{
            var tokens=RoadText.Tokens(RepeatedBlock.Replace(match.Value,""));
            if(tokens.Any(t=>t.Key=="CROSSING"))return match.Value;
            var supports=(tokens.FirstOrDefault(t=>t.Key=="SUPPORTS").Value??"").Split(' ',StringSplitOptions.RemoveEmptyEntries);
            if(supports.Contains("PEDESTRIANS")||supports.Contains("ALL"))return match.Value;
            string nl=match.Value.Contains("\r\n")?"\r\n":"\n";
            return Regex.Replace(match.Value,@"(?m)^(?<indent>[ \t]*)\$LANE_ADD",m=>m.Groups["indent"].Value+"$CROSSING PEDESTRIANS"+nl+m.Value);
        });
    }
    private void ApplyCore()
    {
        if((Lanes.Count==0&&!Draft.NewDefinition)||Lanes.Count>128)throw new IOException("A layout supports 1–128 lanes.");
        foreach(var lane in Lanes){ValidateLaneWidth(lane.Width,lane.Divider);if(lane.HasOverhead){_ = lane.PoleSpacingMeters;_ = lane.PoleStartSpacingMeters;}}
        if(Footpath&&(Lanes.Count!=1||Lights.Count>1||Lights.Any(l=>l.Position=="CENTER")))throw new IOException("Footpaths use one lane and at most one left or right light row.");
        if(Lanes.Any(l=>l.Special=="trolley"&&!l.Vehicles))throw new IOException("Trolley support requires a vehicle lane.");
        if(Lanes.Any(l=>l.HasOverhead&&(l.PolePosition is not ("LEFT" or "RIGHT")||!double.IsFinite(l.PoleRotation))))throw new IOException("Choose a valid pole placement.");
        ValidateBridgeLaneWidth(TotalWidth);
        ValidateBridgeSpeed(Draft.Get("MAX_DRIVING_SPEED"));
        if(Bridge&&AutoFitBridgeWidth&&Lanes.Count>0)BridgeWidth=RequiredBridgeWidth;
        if(Bridge&&(!double.IsFinite(BridgeWidth)||BridgeWidth<=0))throw new IOException("Enter a valid bridge width.");
        foreach(var light in Lights)if(!double.IsFinite(light.Offset)||(light.CatalogueId.Length==0&&light.Lamps.Count==0)||light.Lamps.Any(l=>!double.IsFinite(l.X)||!double.IsFinite(l.Y)||!double.IsFinite(l.Z)||!double.IsFinite(l.Radius)||l.Radius<=0))throw new IOException("Each light needs a valid lamp position and a positive radius.");
        string nl=Draft.Newline;
        string basis=ScalarBaseline();
        if(Draft.Family=="roads") {
            bool existing=RoadText.Tokens(basis).Any(t=>t.Key=="RAIN_SENSITIVE");
            if(existing!=RainSensitive) {
                basis=Regex.Replace(basis,@"(?m)^[ \t]*\$RAIN_SENSITIVE\b[^\r\n]*(?:\r?\n|$)","");
                if(RainSensitive)basis+=(basis.EndsWith('\n')?"":nl)+"$RAIN_SENSITIVE"+nl;
            }
        }
        // A lane picker commits an already serialized, surgical replacement.
        // Save/refresh must not subsequently rebuild every untouched lane merely
        // because that edit differs from the opening snapshot.
        if(Draft.NewDefinition&&Lanes.Count==0){Draft.Text=basis;lastWritten=basis;return;}
        if(laneLightBaselineState!=null&&laneLightBaselineState==Snapshot()) {
            basis=RepriceLayout(basis);
            Draft.Text=basis;sourceText=basis;lastWritten=basis;scalarEdits.Clear();return;
        }
        laneLightBaselineState=null;
        Draft.LayoutAssets.Clear();Draft.BridgeModels.Clear();
        foreach(var asset in Draft.ImportedAssets)Draft.LayoutAssets[asset.Key]=asset.Value;
        if(!Changed&&!Draft.IsNew){
            Draft.Text=basis;lastWritten=basis;return;
        }
        var layout=new StringBuilder(enclosedLayout?"$ROAD_LAYOUT_START"+nl:"");
        AppendLayoutExtensions(layout,0,nl);
        AppendGeneratedMarkings(layout,0,nl);
        for(int i=0;i<Lanes.Count;i++) {
            var lane=Lanes[i];var surface=Surface(lane)??throw new IOException("Unknown surface catalogue reference: "+lane.Surface);bool divider=lane.Divider;
            string token=lane.Special switch {
                RoadLane.UnwiredTram=>"$"+RoadLane.UnwiredToken,
                "none"=>lane.ExtensionLaneToken!=null?"$"+lane.ExtensionLaneToken:divider?"$LANE_SPECIAL_DIVIDER":"$LANE",
                _=>Catalogue.Specials[lane.Special].Token
            };
            layout.Append(token+nl);
            layout.Append("$WIDTH "+RoadText.Number(lane.Width)+nl+"$DIRECTION "+(lane.VehicleLane?lane.Direction:lane.Pedestrians?"BOTH":"NONE")+nl);
            layout.Append("$SURFACE "+surface.Id+nl);
            if((lane.RenderChannel??surface.Channel) is int renderChannel)layout.Append("$RENDER_CHANNEL "+renderChannel+nl);
            var supports=lane.OtherSupports.Where(s=>s is not ("TRAMS" or "TROLLEYBUSES")).ToList();if(lane.Vehicles)supports.Add("ROAD_VEHICLES");if(lane.Pedestrians)supports.Add("PEDESTRIANS");if(lane.IsTram)supports.Add("TRAMS");if(lane.Special=="trolley")supports.Add("TROLLEYBUSES");
            layout.Append("$SUPPORTS "+(IsGroundFootpath?footpathSupports:supports.Count==0?"NONE":string.Join(' ',supports.Distinct()))+nl+"$CROSSING "+Crossing(lane)+nl);
            if(lane.HasOverhead)layout.Append("$POSITION "+lane.PolePosition+nl+"$ROTATION "+RoadText.Number(lane.PoleRotation)+nl);
            var pole=PoleFor(lane);
            if(pole!=null)layout.Append("$POLE_MODEL "+pole.Id+nl);
            foreach(string extra in lane.Extra) {
                if(!lane.HasOverhead&&RoadLane.IsOverheadLine(extra,includePlacement:lane.IsTram))continue;
                if(pole!=null&&Regex.IsMatch(extra,@"^\$(POLE_MODEL|POLE_MATERIAL)\b"))continue;
                if(!NoMarkings||extra!="$NO_MARKINGS")layout.Append(extra+nl);
            }
            if(NoMarkings)layout.Append("$NO_MARKINGS"+nl);
            AppendBarrier(layout,lane,nl);
            foreach(var light in Lights.Where(l=>ReferenceEquals(l.Lane??LightLane(l.Position),lane)))AppendLight(layout,light,nl);
            layout.Append("$LANE_ADD"+nl);
            AppendLayoutExtensions(layout,i+1,nl);
            AppendGeneratedMarkings(layout,i+1,nl);
        }
        if(enclosedLayout)layout.Append("$ROAD_LAYOUT_END"+nl);
        string text=ReplaceManaged(RemoveManagedBarriers(basis),layout.ToString(),"","");
        if(Bridge) {
            bool typeChanged=BridgeType!=null&&BridgeType.Id!=originalBridgeId;
            if(typeChanged) {
                foreach(string key in BridgeStructure.SideTokens)text=BridgeStructure.Remove(text,key);
                if(!BridgeType!.Geometry.ContainsKey("CURVED_ALIGNMENT"))text=Regex.Replace(text,@"(?m)^\$CURVED_ALIGNMENT[^\r\n]*(?:\r?\n|$)","");
                foreach(var geometry in BridgeType.Geometry) {
                    if(geometry.Key=="PILLAR_DISTANCE"&&RoadText.Get(text,"PILLAR_DISTANCE")!=null)continue;
                    if(geometry.Value.Length==0) {if(!RoadText.Tokens(text).Any(t=>t.Key==geometry.Key))text+=(text.EndsWith('\n')?"":nl)+"$"+geometry.Key+nl;}
                    else text=geometry.Key=="SIDE_OFFSETS"?BridgeStructure.WithOffsets(text,geometry.Value):InfrastructureEdit.Set(text,geometry.Key,geometry.Value);
                }
                foreach(var material in BridgeType.Materials)text=InfrastructureEdit.Set(text,material.Key,Stage(material.Value));
            }
            double factor=BridgeWidth/(typeChanged?BridgeType!.Width:originalBridgeWidth);
            string? offsets=typeChanged?BridgeType!.Geometry.GetValueOrDefault("SIDE_OFFSETS"):RoadText.Get(sourceText,"SIDE_OFFSETS");
            if(offsets!=null)text=BridgeStructure.WithOffsets(text,BridgeStructure.ScaleOffsets(offsets,factor));
            foreach(var model in typeChanged?BridgeType!.Models:originalModels) {
                bool side=model.Key.EndsWith("_SIDE");
                if(!typeChanged&&(side||Math.Abs(factor-1)<1e-7))continue;
                byte[] bytes=File.ReadAllBytes(model.Value);if(!side&&Math.Abs(factor-1)>1e-7)bytes=NmfDimensions.ScaleWidth(bytes,factor);
                string name=Path.GetFileName(model.Value);
                if(Draft.LayoutAssets.TryGetValue(name,out var staged)&&!staged.SequenceEqual(bytes))throw new IOException("Bridge models use the same filename with different contents: "+name);
                Draft.LayoutAssets[name]=bytes;text=InfrastructureEdit.Set(text,model.Key,name);
            }
        }
        if(Draft.Family=="roads")text=WithAutomaticRoadClassification(text);
        if(Draft.Family=="road_tunnels")text=DefinitionDraft.WithFlag(text,"SUBCATEGORY_",AutomaticSubcategory);
        text=RepriceLayout(text);
        Draft.Text=text;lastWritten=text;
    }
    internal void ValidateSave()
    {
        if(IsGroundFootpath&&(Lanes.Count!=1||Lanes[0] is not {Special:"none",IsDivider:false,ExtensionLaneToken:null,Direction:"BOTH",Pedestrians:true,Vehicles:false}
            ||!Lanes[0].OtherSupports.SequenceEqual(footpathSupports==FootpathAccess?["SERVICE_VEHICLES"]:[])||!Lanes[0].OtherCrossing.SequenceEqual(["SERVICE_VEHICLES"])))
            throw new IOException("A footpath requires one two-way General lane with its fixed pedestrian and service vehicle permissions.");
        if(Lanes.Count==0)throw new IOException("Add at least one lane before saving the road.");
        ValidateBridgeLaneWidth(TotalWidth);
        ValidateBridgeSpeed(Draft.Get("MAX_DRIVING_SPEED"));
        foreach(var lane in Lanes){ValidateLaneWidth(lane.Width,lane.Divider);if(lane.HasOverhead){_ = lane.PoleSpacingMeters;_ = lane.PoleStartSpacingMeters;}}
        foreach(var lane in Lanes)if(BarrierFor(lane) is {} barrier&&lane.Width+0.00001<barrier.Width)throw new IOException(BarrierWidthMessage(barrier.Width,barrier.Name));
        if(ControlValidation?.Invoke() is string invalid)throw new IOException(invalid);
        if(ValidationError!=null)throw new IOException(ValidationError);
        if(Bridge&&BridgeWidth+0.00001<RequiredBridgeWidth)throw new IOException("The usable part of the bridge deck must fit the combined lane width.");
    }
    private string ScalarBaseline()
    {
        // The rest of the editor can change name, costs and basic fields between lane edits.
        // Replay those exact lines onto the original before replacing repeated blocks, so
        // repeated edits never accumulate whitespace or lose an unrelated scalar change.
        IEnumerable<string> TopLevelKeys(string text)
        {
            text=LayoutBlock.Replace(text,"");text=LaneBlock.Replace(text,"");
            text=RepeatedBlock.Replace(text,"");text=PhaseBlock.Replace(text,"");
            return RoadText.Tokens(text).Select(t=>t.Key);
        }
        // Asset references and optional geometry are edited alongside lanes.
        // Replay singleton top-level changes too (e.g. FOUNDATION_SURFACE,
        // FOUNDATION_TEXTURE and CURVED_ALIGNMENT), never nested lane values.
        string[] keys=DefinitionDraft.Scalars.Concat(TopLevelKeys(lastWritten)).Concat(TopLevelKeys(Draft.Text))
            .Concat(new[]{"NAME_STR","ICON","COST_BUILD_MODIFY"}).Distinct().ToArray();
        foreach(string key in keys) {
            var regex=new Regex(@"(?m)^[ \t]*\$"+Regex.Escape(key)+@"\b[^\r\n]*");
            if(regex.Matches(lastWritten).Count>1||regex.Matches(Draft.Text).Count>1)continue;
            var before=regex.Match(lastWritten);var after=regex.Match(Draft.Text);
            if(before.Value!=after.Value)scalarEdits[key]=after.Success?after.Value:null;
        }
        string result=sourceText;
        foreach(var edit in scalarEdits) {
            var regex=new Regex(@"(?m)^[ \t]*\$"+Regex.Escape(edit.Key)+@"\b[^\r\n]*(?:\r?\n|$)");
            if(regex.IsMatch(result))result=regex.Replace(result,_=>edit.Value==null?"":edit.Value+Draft.Newline);
            else if(edit.Value!=null)result+=(result.EndsWith('\n')?"":Draft.Newline)+edit.Value+Draft.Newline;
        }
        foreach(string prefix in new[]{"CATEGORY_","SUBCATEGORY_"}) {
            // Replay explicit classification edits, but leave untouched duplicate
            // legacy rows alone until the save boundary canonicalizes them.
            string pattern=@"(?mi)^[ \t]*\$"+prefix.TrimEnd('_')+@"(?:_[A-Z0-9_]+)?\b[^\r\n]*";
            if(!Regex.Matches(sourceText,pattern).Select(m=>m.Value).SequenceEqual(Regex.Matches(Draft.Text,pattern).Select(m=>m.Value))&&Draft.Flag(prefix) is {Length:>0} flag)
                result=DefinitionDraft.WithFlag(result,prefix,flag);
        }
        // Phase rows are derived, never user edits. Reverting the layout must
        // restore the clean draft. Preview and Save still reprice it.
        return result;
    }
    // Generic definition controls must not accidentally edit the only remaining
    // occurrence of a lane-owned surface/model/placement token.
    internal static string WithoutLaneContent(string text)=>RepeatedBlock.Replace(LaneBlock.Replace(LayoutBlock.Replace(text,""),""),"");
    private static string ReplaceManaged(string text,string layout,string lights,string phases)
    {
        var matches=LayoutBlock.Matches(text);var lanes=matches.Count>0?matches:LaneBlock.Matches(text);
        if(lanes.Count==0)throw new IOException("Cannot locate the lane blocks.");
        int insert=lanes[0].Index;
        var enclosing=lanes.Cast<Match>().ToList();
        var removals=enclosing.Concat(LightBlock.Matches(text).Where(m=>!enclosing.Any(parent=>m.Index>=parent.Index&&m.Index+m.Length<=parent.Index+parent.Length))).OrderByDescending(m=>m.Index);
        foreach(var match in removals){text=text.Remove(match.Index,match.Length);if(match.Index<insert)insert-=match.Length;}
        string nl=text.Contains("\r\n")?"\r\n":"\n";
        return text.Insert(insert,layout+nl+lights+nl+phases+nl);
    }
}
