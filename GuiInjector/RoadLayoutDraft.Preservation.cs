using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed partial class RoadLayoutDraft
{
    // Keep extensions as authored rather than reconstructing them from the lossy
    // directive reader. Comments on managed values survive as standalone comments.
    private static List<string> PreservedLines(string block,IEnumerable<string> managed)
    {
        var owned=managed.ToHashSet(StringComparer.Ordinal);
        var result=new List<string>();
        foreach(string raw in block.Replace("\r\n","\n").Split('\n')) {
            string line=raw.Trim();
            if(line.Length==0)continue;
            var token=RoadText.Tokens(line).FirstOrDefault();
            if(token.Key!=null&&owned.Contains(token.Key)) {
                int hash=line.IndexOf('#'),slash=line.IndexOf("//",StringComparison.Ordinal);
                int comment=hash<0?slash:slash<0?hash:Math.Min(hash,slash);
                if(comment>=0)result.Add(line[comment..]);
            } else result.Add(line);
        }
        return result;
    }
    private static List<string> PreservedLaneLines(string block,IEnumerable<string> managed)
    {
        // Nested repeated objects have their own POSITION/OFFSET/etc. Never
        // interpret those fields as lane settings, and keep unknown objects whole.
        var result=new List<string>();int cursor=0;
        foreach(Match nested in RepeatedBlock.Matches(block)) {
            result.AddRange(PreservedLines(block[cursor..nested.Index],managed));
            if(nested.Groups["kind"].Value!="LIGHTS")result.Add(nested.Value.TrimEnd('\r','\n'));
            cursor=nested.Index+nested.Length;
        }
        result.AddRange(PreservedLines(block[cursor..],managed));return result;
    }
    private void ReadLayoutExtensions()
    {
        var block=LayoutBlock.Match(sourceText);
        if(!block.Success)return;
        int cursor=0,lane=0;
        foreach(Match match in LaneBlock.Matches(block.Value)) {
            Keep(block.Value[cursor..match.Index],lane);
            cursor=match.Index+match.Length;lane++;
        }
        Keep(block.Value[cursor..],lane);
        void Keep(string text,int anchor)
        {
            foreach(string line in PreservedLines(text,["ROAD_LAYOUT_START","ROAD_LAYOUT_END"])) {
                var token=RoadText.Tokens(line).FirstOrDefault();
                // An authored boundary is independent of all other boundaries.
                // Keep its profile/comment attached to the preceding lane, not
                // its old ordinal, so reordering lanes does not scramble paint.
                // The two outside boundaries stay at the road edges.
                var marking=token.Key=="ADD_LINES"?Catalogue.Markings.Values.FirstOrDefault(m=>m.Token=="$ADD_LINES "+token.Value):null;
                bool end=anchor==Lanes.Count;
                layoutExtensions.Add((anchor==0||end?null:Lanes[anchor-1],end,line,marking));
            }
        }
    }
    private void AppendLayoutExtensions(StringBuilder target,int lane,string newline)
    {
        foreach(var extension in ExtensionsAtBoundary(lane)) {
            if(extension.Marking!=null&&(NoMarkings||!PreserveBoundaryMarkings(extension.Lane==null))) {
                // Explicit replacement/removal still retains authored comments.
                string comment=RoadLight.PlacementComment(extension.Text);
                if(comment.Length>0)target.Append(comment+newline);
            } else target.Append(extension.Text+newline);
        }
    }
    private string OutsideMarkingState()=>string.Join('\n',Outside,OutsideStyle,OutsideMarkingId);
    private string LaneMarkingState()=>string.Join('\n',LaneLines,LaneLineStyle,LaneMarkingId);
    private bool PreserveBoundaryMarkings(bool outside)=>outside?OutsideMarkingState()==initialOutsideMarking:LaneMarkingState()==initialLaneMarking;
    private IEnumerable<(RoadLane? Lane,bool AtEnd,string Text,RoadMarking? Marking)> ExtensionsAtBoundary(int boundary)
        =>layoutExtensions.Where(e=>e.AtEnd?boundary==Lanes.Count:e.Lane==null?boundary==0:boundary>0&&ReferenceEquals(e.Lane,Lanes[boundary-1]));
    private IEnumerable<RoadMarking> GeneratedBoundaryMarkings(int boundary)
    {
        if(Footpath||NoMarkings)yield break;
        bool outside=boundary==0||boundary==Lanes.Count;
        if(PreserveBoundaryMarkings(outside))yield break;
        if(outside) {
            if(Outside!="none")yield return Marking(Outside,OutsideStyle,OutsideMarkingId);
        } else if(LaneLines!="none"&&Lanes[boundary-1].Vehicles&&Lanes[boundary].Vehicles)
            yield return Marking(LaneLines,LaneLineStyle,LaneMarkingId);
    }
    private void AppendGeneratedMarkings(StringBuilder target,int boundary,string newline)
    {
        foreach(var marking in GeneratedBoundaryMarkings(boundary))target.Append(marking.Token+newline);
    }
    internal IEnumerable<RoadMarking> MarkingsAtBoundary(int boundary)
    {
        if(Footpath||NoMarkings)yield break;
        foreach(var extension in ExtensionsAtBoundary(boundary))
            if(extension.Marking!=null&&PreserveBoundaryMarkings(extension.Lane==null))yield return extension.Marking;
        foreach(var marking in GeneratedBoundaryMarkings(boundary))yield return marking;
    }
}
