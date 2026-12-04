using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed partial class RoadLayoutDraft
{
    private static readonly Regex MeshBlock=new(@"(?ms)^[ \t]*\$MESH[ \t]*\r?\n.*?^[ \t]*\$MESH_ADD[^\r\n]*(?:\r?\n|$)");
    private readonly HashSet<string> managedBarrierBlocks=[];
    private readonly Dictionary<RoadLane,string> legacyBarrierOwners=[];
    private bool CanPlaceBarrier(RoadLane lane)=>lane.Divider||(IsGroundFootpath&&lane.Pedestrians&&!lane.VehicleLane);
    private bool CanReadBarrier(RoadLane lane)=>CanPlaceBarrier(lane)||(!lane.VehicleLane&&!lane.Pedestrians);
    internal RoadBarrier? BarrierFor(RoadLane lane)=>CanReadBarrier(lane)?Catalogue.Barriers.FirstOrDefault(b=>b.Id==lane.Barrier):null;
    private string BarrierWidthMessage(double width,string name)=>$"Widen the {(IsGroundFootpath?"footpath":"divider")} to at least {RoadText.Number(width)} m to fit {name}.";
    internal double LaneCenter(RoadLane lane)=>-TotalWidth/2+Lanes.TakeWhile(l=>!ReferenceEquals(l,lane)).Sum(l=>l.Width)+lane.Width/2;
    private void ReadBarriers()
    {
        foreach(Match block in MeshBlock.Matches(sourceText)) {
            string? Get(string key)=>RoadText.Get(block.Value,key);
            var barrier=Catalogue.Barriers.FirstOrDefault(b=>b.Id==Get("BARRIER_MODEL")||Path.GetFileName(b.Model)==Get("MODEL")&&Path.GetFileName(b.Material)==Get("MATERIAL"));
            var sourceLanes=LaneBlock.Matches(sourceText).Cast<Match>().ToList();
            int owner=sourceLanes.FindIndex(l=>block.Index>=l.Index&&block.Index+block.Length<=l.Index+l.Length);
            if(owner>=0&&barrier!=null) {
                // Lane-owned placements retain their exact blocks and all custom
                // fields. The selector edits only this owner's one placement.
                var owned=Lanes[owner];
                if(CanPlaceBarrier(owned)&&owned.Barrier.Length==0){owned.Barrier=barrier.Id;owned.BarrierSpacingId=barrier.Id;owned.BarrierSpacing=Get("DISTANCE");}
                continue;
            }
            if(barrier==null||Get("POSITION")!="CENTER"||Get("ROTATION") is not (null or "0"))continue;
            if(!double.TryParse(Get("OFFSET")??"0",System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double offset))continue;
            var lane=owner>=0?Math.Abs(offset)<0.001?Lanes[owner]:null:Lanes.FirstOrDefault(l=>CanReadBarrier(l)&&l.Barrier.Length==0&&Math.Abs(LaneCenter(l)-offset)<0.001);
            if(lane!=null&&(!CanReadBarrier(lane)||lane.Barrier.Length>0))continue;
            if(lane==null)continue;
            // Leave custom mesh extensions under their existing owner.
            if(RoadText.Tokens(block.Value).Any(t=>t.Key is not ("MESH" or "BARRIER_MODEL" or "MODEL" or "MATERIAL" or "POSITION" or "OFFSET" or "DISTANCE" or "ROTATION" or "MESH_ADD")))continue;
            lane.Barrier=barrier.Id;lane.BarrierSpacingId=barrier.Id;lane.BarrierSpacing=Get("DISTANCE");managedBarrierBlocks.Add(block.Value);
            legacyBarrierOwners[lane]=block.Value;
            lane.Extra.RemoveAll(line=>line.TrimEnd('\r','\n')==block.Value.TrimEnd('\r','\n'));
        }
    }
    private string RemoveManagedBarriers(string text)=>MeshBlock.Replace(text,m=>managedBarrierBlocks.Contains(m.Value)?"":m.Value);
    private void AppendBarrier(StringBuilder blocks,RoadLane lane,string newline)
    {
        if(BarrierFor(lane) is not {} barrier)return;
        if(lane.Extra.Any(e=>MeshBlock.Matches(e+newline).Cast<Match>().Any(m=>IsLaneProp(m.Value,LanePropKind.Barrier))))return;
        string? spacing=lane.BarrierSpacingId==barrier.Id?lane.BarrierSpacing:RoadText.Number(barrier.Length);
        blocks.Append("$MESH"+newline+"$BARRIER_MODEL "+barrier.Id+newline
            +"$POSITION CENTER"+newline+"$OFFSET 0"+newline
            +(spacing==null?"":"$DISTANCE "+spacing+newline)+"$ROTATION 0"+newline+"$MESH_ADD"+newline);
    }
}
