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
    private string ContributionState()=>System.Text.Json.JsonSerializer.Serialize(new {
        lanes=Lanes.Select(l=>new {l.Width,l.Surface,l.Special,l.Pole,l.Barrier}),
        lights=Lights.Select(l=>new {l.CatalogueId,l.Model,l.Material}),bridge=BridgeType?.Id,BridgeWidth
    });

    // Apply only the change in selected catalogue contributions to the user's
    // current recipe. Never reset it to a catalogue total.
    private string? boundBridgeRecipeId;
    private int?[]? boundBridgePhaseOccurrences;
    private string[]? footpathBasePhases, footpathProjectedPhases;
    private List<RoadPhase>? footpathBaseRecipe;
    private string ApplyContributionDelta(string text,IEnumerable<RoadPhase> previous,List<RoadPhase> next,string newline,bool rememberFootpathProjection=true)
    {
        if(IsGroundFootpath) {
            var current=PhaseBlock.Matches(text).Select(block=>block.Value).ToArray();
            // The initial recipe belongs to the new lane until the author
            // edits it. Replace its generated phases wholesale so a surface
            // change also retires phases belonging only to the former surface.
            if(Draft.NewDefinition&&current.SequenceEqual(previous.Select(phase=>phase.Write(newline)))) {
                string generated=ReplacePhaseBlocks(text,next.Select(phase=>phase.Write(newline)).ToArray(),newline);
                if(rememberFootpathProjection) {footpathBasePhases=null;footpathBaseRecipe=null;footpathProjectedPhases=null;}
                return generated;
            }
            // Native and hand-edited paths may omit a catalogue contribution
            // or price it below the calculated amount. Keep manual edits as
            // the baseline so changing a selection back restores their cost.
            bool editedBase=footpathProjectedPhases==null||!current.SequenceEqual(footpathProjectedPhases);
            var basePhases=editedBase?current:footpathBasePhases!;
            var baseRecipe=editedBase?previous.ToList():footpathBaseRecipe!;
            string basis=ReplacePhaseBlocks(text,basePhases,newline);
            string projected=ApplyRecipeDelta(basis,baseRecipe,next,newline,limitToAuthoredAmounts:true);
            if(rememberFootpathProjection) {
                footpathBasePhases=basePhases;
                footpathBaseRecipe=baseRecipe;
                footpathProjectedPhases=PhaseBlock.Matches(projected).Select(block=>block.Value).ToArray();
            }
            return projected;
        }
        bool changingBridge=Bridge&&(boundBridgePhaseOccurrences!=null?boundBridgeRecipeId:originalBridgeId)!=BridgeType?.Id;
        string result=ApplyRecipeDelta(text,previous,next,newline,rebound=>{
            next.Clear();next.AddRange(rebound);
            if(Bridge) {
                boundBridgeRecipeId=BridgeType?.Id;
                boundBridgePhaseOccurrences=next.Where(p=>p.Role=="bridge structure").Select(p=>p.Occurrence).ToArray();
            }
        },removeEmptyStructure:changingBridge);
        return result;
    }
    internal static string ApplyRecipeDelta(string text,IEnumerable<RoadPhase> previous,IEnumerable<RoadPhase> next,string newline,
        Action<List<RoadPhase>>? bindNext=null,bool removeEmptyStructure=false,bool limitToAuthoredAmounts=false)
    {
        var previousPhases=previous.ToList();
        var nextPhases=next.ToList();
        var delta=new Dictionary<(string Signature,int? Occurrence,string Resource),double>();
        var descriptions=new Dictionary<(string Signature,int? Occurrence),RoadPhase>();
        void Add(IEnumerable<RoadPhase> phases,double sign) {
            foreach(var phase in phases) {
                descriptions[(phase.Signature,phase.Occurrence)]=phase;
                foreach(var cost in phase.Cost) {
                    if(!double.IsFinite(cost.Value)||cost.Value<0)throw new IOException("Invalid construction contribution.");
                    var key=(phase.Signature,phase.Occurrence,cost.Key);
                    delta[key]=delta.GetValueOrDefault(key)+sign*cost.Value;
                }
            }
        }
        Add(previousPhases,-1);Add(nextPhases,1);
        // Work on detached blocks. Any ambiguity or insufficient authored amount
        // rejects the entire edit before a caller can publish a partial recipe.
        var blocks=PhaseBlock.Matches(text).Cast<Match>().ToArray();
        var values=blocks.Select(b=>b.Value).ToArray();
        var signatures=values.Select(b=>RoadPhase.FromBlock(b,[]).Signature).ToArray();
        var additions=new Dictionary<(string Signature,int? Occurrence),RoadPhase>();
        var destinations=new Dictionary<(string Signature,int? Occurrence),int>();
        foreach(var item in delta.Where(d=>Math.Abs(d.Value)>1e-8)) {
            var key=item.Key;
            if(!double.IsFinite(item.Value))throw new IOException("Construction adjustment is not finite.");
            bool Matches(int i) {
                if(key.Occurrence!=null&&key.Occurrence!=i)return false;
                if(signatures[i]==key.Signature)return true;
                // An explicitly bound structural phase retains its family-specific
                // implicit amount basis (bridges use native segment quantity).
                return key.Occurrence==i&&RoadText.Get(values[i],"AMOUNT_BASIS")==null&&
                    (RoadPhase.FromBlock(values[i],[]) with {Basis=descriptions[(key.Signature,key.Occurrence)].Basis}).Signature==key.Signature;
            }
            int[] targets=Enumerable.Range(0,blocks.Length).Where(Matches).ToArray();
            if(targets.Length>1)throw new IOException("Construction adjustment matches repeated phases. Edit the base recipe explicitly before changing this selection.");
            if(targets.Length==0) {
                if(limitToAuthoredAmounts&&item.Value<0)continue;
                if(item.Value<0)throw new IOException("The original construction contribution no longer has a matching phase; the base recipe was left unchanged.");
                var phaseKey=(key.Signature,key.Occurrence);
                if(!additions.TryGetValue(phaseKey,out var added))additions[phaseKey]=added=descriptions[phaseKey] with {Cost=[]};
                added.Cost[key.Resource]=item.Value;
                continue;
            }
            int index=targets[0];
            destinations[(key.Signature,key.Occurrence)]=index;
            var resource=new Regex(@"(?m)^(?<prefix>[ \t]*\$COST_RESOURCE[ \t]+"+Regex.Escape(key.Resource)+@"[ \t]+)(?<amount>[^ \t\r\n#]+)");
            var rows=resource.Matches(values[index]);
            if(rows.Count>1)throw new IOException("Construction adjustment matches repeated resource rows; the base recipe was left unchanged.");
            if(rows.Count==0) {
                if(limitToAuthoredAmounts&&item.Value<0)continue;
                if(item.Value<0)throw new IOException("The original construction resource is missing; the base recipe was left unchanged.");
                values[index]+=(values[index].EndsWith('\n')?"":newline)+"$COST_RESOURCE "+key.Resource+" "+RoadText.Number(item.Value)+newline;
                continue;
            }
            double amount=RoadText.Numeric(rows[0].Groups["amount"].Value)+item.Value;
            if(!double.IsFinite(amount)||(!limitToAuthoredAmounts&&amount < -1e-8))throw new IOException("This selection would make an authored construction cost negative. Adjust the base recipe first.");
            values[index]=resource.Replace(values[index],m=>m.Groups["prefix"].Value+RoadText.Number(Math.Max(0,amount)),1);
        }
        var removed=new HashSet<int>();
        if(removeEmptyStructure)foreach(var phase in previousPhases.Where(p=>p.Role=="bridge structure"&&p.Occurrence!=null)) {
            var key=(phase.Signature,phase.Occurrence);
            int index=destinations.GetValueOrDefault(key,phase.Occurrence!.Value);
            if(index<0||index>=values.Length||nextPhases.Any(p=>p.Signature==phase.Signature&&p.Occurrence==phase.Occurrence))continue;
            // Only retire this outgoing contribution's own phase, and only
            // after every remaining worker/material amount is zero. Additional
            // user costs keep their phase; comments and other text survive via
            // the same surgical removal used by the construction editor.
            if(!destinations.ContainsKey(key)&&signatures[index]!=phase.Signature)continue;
            var costs=RoadText.Tokens(values[index]).Where(t=>t.Key=="COST_RESOURCE").ToArray();
            bool empty=costs.All(t=>{
                var parts=t.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
                return parts.Length==2&&RoadText.Numeric(parts[1])==0;
            });
            if(!empty)continue;
            removed.Add(index);values[index]=ConstructionResourceEdits.WithoutPhase(values[index]);
        }
        for(int i=blocks.Length-1;i>=0;i--)if(values[i]!=blocks[i].Value)text=text.Remove(blocks[i].Index,blocks[i].Length).Insert(blocks[i].Index,values[i]);
        foreach(var addition in additions) {
            destinations[addition.Key]=blocks.Length+destinations.Count(d=>d.Value>=blocks.Length);
            text+=(text.EndsWith('\n')?"":newline)+addition.Value.Write(newline);
        }
        // Catalogue ordinals identify the opening template, not appended phase
        // positions after a type change. Keep the actual destination for the
        // next subtraction, accounting for retired empty structural phases.
        bindNext?.Invoke(nextPhases.Select(p=>{
            if(p.Occurrence==null)return p;
            int destination=destinations.GetValueOrDefault((p.Signature,p.Occurrence),p.Occurrence.Value);
            return p with {Occurrence=destination-removed.Count(index=>index<destination)};
        }).ToList());
        return text;
    }
}
