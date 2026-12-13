using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed partial class RoadLayoutDraft
{
    internal double LightSpacing(RoadLight? light)=>light?.Spacing??(Footpath?14:20);

    // POSITION also selects the native streetlight correction. Changing that
    // anchor with a compensating OFFSET turns the arm without moving its base.
    internal RoadLight EffectiveLightPlacement(RoadLight light)
    {
        double across=LightCenter(light),best=double.PositiveInfinity;
        RoadLane? nearest=null;
        bool TowardOriginal(RoadLane lane)=>light.Position=="RIGHT"?LaneCenter(lane)<across:LaneCenter(lane)>across;
        foreach(var lane in Lanes.Where(l=>l.VehicleLane)) {
            double distance=Math.Max(0,Math.Abs(across-LaneCenter(lane))-lane.Width/2);
            if(distance<best-1e-8||Math.Abs(distance-best)<=1e-8&&nearest!=null&&!TowardOriginal(nearest)&&TowardOriginal(lane)) {
                best=distance;nearest=lane;
            }
        }
        if(nearest==null||Math.Abs(LaneCenter(nearest)-across)<=1e-8)return light;
        var effective=light.Copy();
        effective.Position=LaneCenter(nearest)>across?"LEFT":"RIGHT";
        double center=light.Lane==null?0:LaneCenter(light.Lane),width=light.Lane?.Width??TotalWidth;
        effective.Offset=effective.Position=="LEFT"?across-center+width/2:center+width/2-across;
        // Automatic facing supersedes explicit rotation. Retain its comments
        // and every unrelated placement directive, except the orientation-changing turn rate.
        for(int i=effective.Extra.Count-1;i>=0;i--)if(Regex.IsMatch(effective.Extra[i],@"^[ \t]*\$(?:ROTATION|TURNRATE)\b")) {
            string comment=RoadLight.PlacementComment(effective.Extra[i]);
            if(comment.Length==0)effective.Extra.RemoveAt(i);else effective.Extra[i]=comment;
        }
        return effective;
    }

    internal string NormalizeLightFacing(string text)
    {
        int laneIndex=0;
        return LaneBlock.Replace(text,match=>{
            if(laneIndex>=Lanes.Count)return match.Value;
            var lane=Lanes[laneIndex++];
            return LightBlock.Replace(match.Value,block=>{
                // Read the supplied block, including a temporary picker candidate;
                // never substitute the committed light's location into a preview.
                var light=new RoadLight {Lane=lane,Position=RoadText.Get(block.Value,"POSITION")??"LEFT",
                    Offset=RoadText.Numeric(RoadText.Get(block.Value,"OFFSET")??"0")};
                var effective=EffectiveLightPlacement(light);
                string result=block.Value;
                if(ReferenceEquals(effective,light))return result;
                SetLightToken(ref result,"POSITION",effective.Position,Draft.Newline);
                SetLightToken(ref result,"OFFSET",RoadText.Number(effective.Offset),Draft.Newline);
                SetLightToken(ref result,"ROTATION",null,Draft.Newline);
                SetLightToken(ref result,"TURNRATE",null,Draft.Newline);
                return result;
            });
        });
    }

    private static void SetLightToken(ref string text,string key,string? value,string newline)
    {
        var pattern=new Regex(@"(?m)^(?<indent>[ \t]*)\$"+Regex.Escape(key)+@"\b[^\r\n]*(?:\r?\n|$)");
        if(pattern.Matches(text).Count<=1&&RoadText.Get(text,key)==value)return;
        bool written=false;
        text=pattern.Replace(text,m=>{
            string comment=RoadLight.PlacementComment(m.Value);
            if(written||value==null)return comment.Length>0?m.Groups["indent"].Value+comment+newline:"";
            written=true;
            return m.Groups["indent"].Value+"$"+key+" "+value+(comment.Length>0?" "+comment:"")+newline;
        });
        if(!written&&value!=null)text=Regex.Replace(text,@"(?m)^[ \t]*\$LIGHTS_ADD\b",m=>"$"+key+" "+value+newline+m.Value);
    }

    internal RoadLight CreateLaneLight(RoadLane lane,RoadLightPreset preset,string position,double offset,double? spacing,RoadLight? previous=null)
    {
        var light=previous?.Copy()??new RoadLight();
        light.Lane=lane;light.Position=position;light.Offset=offset;light.Spacing=spacing;
        light.CatalogueId=preset.Id;light.Model=preset.Model;light.Material=preset.Material;
        light.Lamps=[..preset.Lamps];
        ValidateLaneLight(lane,light);
        return light;
    }

    private void ValidateLaneLight(RoadLane lane,RoadLight? light)
    {
        if(!Lanes.Contains(lane))throw new IOException("The selected lane is no longer in this road.");
        if(light==null)return;
        _ = light.StartSpacingMeters;
        if(light.Position is not ("LEFT" or "CENTER" or "RIGHT")||Footpath&&light.Position=="CENTER")throw new IOException("Unsupported light position.");
        if(!double.IsFinite(light.Offset))throw new IOException("Enter a valid light offset.");
        if(light.Spacing is double distance&&(!double.IsFinite(distance)||distance<=0))throw new IOException("Light spacing must be a positive number.");
        if(light.CatalogueId.Length>0) {
            var preset=Catalogue.Lights.FirstOrDefault(p=>p.Id==light.CatalogueId)
                ??throw new IOException("Unknown lighting catalogue reference: "+light.CatalogueId);
            if(!preset.Positions.Contains(light.Position))throw new IOException("This light cannot be placed at that position.");
        } else if(light.OriginalBlock==null)throw new IOException("Choose a catalogue light for this lane.");
    }

    // Build only the replacement text. No mutation of the draft, asset staging,
    // construction baseline or live lane list is needed for a temporary preview.
    internal string PreviewLaneLight(RoadLane lane,RoadLight? replacement)
    {
        ValidateLaneLight(lane,replacement);
        string definition=IsGroundFootpath?FootpathLaneText(Draft.Text):Draft.Text;
        var lanes=LaneBlock.Matches(definition);
        int index=Lanes.IndexOf(lane);
        if(lanes.Count!=Lanes.Count)throw new IOException("The road layout changed while editing this light. Reopen the selector.");
        var original=lanes[index];
        string text=original.Value;
        var existing=LightBlock.Matches(text);
        int insert=existing.Count>0?existing[0].Index:Regex.Match(text,@"(?m)^[ \t]*\$LANE_ADD\b").Index;
        foreach(Match block in existing.Cast<Match>().Reverse())text=text.Remove(block.Index,block.Length);
        if(replacement!=null)text=text.Insert(insert,WriteLaneLight(replacement,Draft.Newline));
        string result=definition.Remove(original.Index,original.Length).Insert(original.Index,text);
        var lights=Lights.Where(light=>!ReferenceEquals(light.Lane,lane)).ToList();
        int insertion=Lights.FindIndex(light=>ReferenceEquals(light.Lane,lane));
        if(replacement!=null)lights.Insert(insertion<0?lights.Count:insertion,replacement);
        return RepriceLayout(result,previewLights:lights);
    }

    // This operation applies immediately to the in-memory definition. It does
    // not save a file, touch any other lane or use position as an owner key.
    internal void ReplaceLaneLight(RoadLane lane,RoadLight? replacement)
    {
        string text=PreviewLaneLight(lane,replacement);
        var before=Lights.ToArray();
        int insertion=Lights.FindIndex(l=>ReferenceEquals(l.Lane,lane));
        if(insertion<0)insertion=Lights.Count;
        var next= replacement?.Copy();
        if(next!=null) {
            next.Lane=lane;
            next.OriginalBlock=WriteLaneLight(next,Draft.Newline);
            next.OriginalState=next.State();
        }
        Lights.RemoveAll(l=>ReferenceEquals(l.Lane,lane));
        if(next!=null)Lights.Insert(Math.Min(insertion,Lights.Count),next);
        try { CommitLaneEdit(text); } catch {
            Lights.Clear();Lights.AddRange(before);throw;
        }
    }

    private void CommitLaneEdit(string text)
    {
        text=RepriceLayout(text);
        string snapshot=Snapshot();
        Draft.Text=text;sourceText=text;lastWritten=text;scalarEdits.Clear();
        laneLightBaselineState=snapshot;ValidationError=null;
    }

    private string WriteLaneLight(RoadLight light,string newline)
    {
        light=EffectiveLightPlacement(light);
        if(light.OriginalBlock!=null&&light.State()==light.OriginalState)return light.OriginalBlock;
        string text=light.OriginalBlock??"$LIGHTS"+newline+"$LIGHTS_ADD"+newline;
        void Set(string key,string? value)=>SetLightToken(ref text,key,value,newline);
        Set("POSITION",light.Position);Set("OFFSET",RoadText.Number(light.Offset));
        Set("ROTATION",RoadText.Get(string.Join('\n',light.Extra),"ROTATION"));
        Set("TURNRATE",RoadText.Get(string.Join('\n',light.Extra),"TURNRATE"));
        Set("START_SPACING",light.StartSpacingMeters==0?null:RoadText.Number(light.StartSpacingMeters));
        Set("DISTANCE",light.Spacing is double distance?RoadText.Number(distance):null);
        if(light.CatalogueId.Length>0) {
            bool replacingLegacy=RoadText.Get(text,"LIGHT_MODEL")==null;
            Set("LIGHT_MODEL",light.CatalogueId);
            if(replacingLegacy) {
                Set("MODEL",null);Set("MATERIAL",null);
                text=Regex.Replace(text,@"(?ms)^[ \t]*\$LAMP[ \t]*\r?\n.*?^[ \t]*\$LAMP_ADD[^\r\n]*(?:\r?\n|$)","");
            }
        }
        return text;
    }
}
