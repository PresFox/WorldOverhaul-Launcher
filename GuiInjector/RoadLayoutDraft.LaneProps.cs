using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal enum LanePropKind { Barrier, Furniture }

internal sealed class LanePropPlacement
{
    internal string CatalogueId = "", Position = "CENTER";
    internal double Offset, Rotation, StartSpacingMeters;
    internal double? Spacing;
    internal string? OriginalBlock, OriginalState;
    internal string State() => JsonSerializer.Serialize(new { CatalogueId, Position, Offset, Rotation, Spacing, StartSpacingMeters });
    internal LanePropPlacement Copy() => new() { CatalogueId = CatalogueId, Position = Position, Offset = Offset,
        Rotation = Rotation, Spacing = Spacing, StartSpacingMeters = StartSpacingMeters, OriginalBlock = OriginalBlock, OriginalState = OriginalState };
}

internal sealed partial class RoadLayoutDraft
{
    internal static string PropToken(LanePropKind kind) => kind == LanePropKind.Barrier ? "BARRIER_MODEL" : "PROP_MODEL";
    internal string? PropUnavailableReason(RoadLane lane, LanePropKind kind) => kind == LanePropKind.Barrier
        ? CanPlaceBarrier(lane) ? null : "Barriers are available on divider lanes."
        : lane.VehicleLane ? "Street furniture is unavailable on vehicle lanes."
        : lane.Width < 1 ? $"Street furniture requires a lane at least 1 m wide (this lane: {lane.Width:0.##} m)." : null;
    internal RoadProp? PropFor(LanePropKind kind, string id) => Catalogue.Props.FirstOrDefault(p => p.Id == id && p.Type == (kind == LanePropKind.Barrier ? "barrier" : "other"));
    internal double PropSpacing(LanePropKind kind, LanePropPlacement? placement) => placement?.Spacing ??
        (kind == LanePropKind.Barrier && placement != null ? PropFor(kind, placement.CatalogueId)?.Length ?? 5 : 10);

    internal void ClearLaneBarrier(RoadLane lane)
    {
        lane.Barrier="";lane.BarrierSpacing=null;lane.BarrierSpacingId="";
        lane.Extra=lane.Extra.Select(e=>MeshBlock.Replace(e+Draft.Newline,m=>IsLaneProp(m.Value,LanePropKind.Barrier)?"":m.Value).TrimEnd('\r','\n')).Where(e=>!string.IsNullOrWhiteSpace(e)).ToList();
    }

    private Match PropLaneBlock(RoadLane lane)
    {
        int index = Lanes.IndexOf(lane);
        if (index < 0) throw new IOException("The selected lane is no longer in this road.");
        var lanes = LaneBlock.Matches(Draft.Text);
        if (lanes.Count != Lanes.Count) throw new IOException("The road layout changed. Reopen this selector.");
        return lanes[index];
    }
    private bool IsLaneProp(string block, LanePropKind kind) => RoadText.Get(block, PropToken(kind)) != null ||
        kind == LanePropKind.Barrier && RoadText.Get(block,"PROP_MODEL") == null && Catalogue.Barriers.Any(b =>
            Path.GetFileName(b.Model) == RoadText.Get(block,"MODEL") && Path.GetFileName(b.Material) == RoadText.Get(block,"MATERIAL"));

    internal LanePropPlacement? ReadLaneProp(RoadLane lane, LanePropKind kind)
    {
        var blocks = MeshBlock.Matches(PropLaneBlock(lane).Value).Cast<Match>().Where(m => IsLaneProp(m.Value, kind)).ToArray();
        if (blocks.Length > 1) throw new IOException("This lane contains more than one " + (kind == LanePropKind.Barrier ? "barrier" : "furniture") + " placement. They are preserved; this selector edits one placement per lane.");
        string? text = blocks.FirstOrDefault()?.Value;
        if (text == null && kind == LanePropKind.Barrier) legacyBarrierOwners.TryGetValue(lane, out text);
        if (text == null) return null;
        string id = RoadText.Get(text,PropToken(kind)) ?? Catalogue.Barriers.First(b => Path.GetFileName(b.Model) == RoadText.Get(text,"MODEL") && Path.GetFileName(b.Material) == RoadText.Get(text,"MATERIAL")).Id;
        var placement = new LanePropPlacement { CatalogueId=id, Position=RoadText.Get(text,"POSITION")??"CENTER",
            Offset=RoadText.Numeric(RoadText.Get(text,"OFFSET")??"0"), Rotation=RoadText.Numeric(RoadText.Get(text,"ROTATION")??"0"),
            StartSpacingMeters=RoadLight.ValidateStartSpacing(RoadText.Numeric(RoadText.Get(text,"START_SPACING")??"0")),
            Spacing=RoadText.Get(text,"DISTANCE") is string spacing?RoadText.Numeric(spacing):null, OriginalBlock=text };
        if (blocks.Length == 0) placement.Offset -= LaneCenter(lane); // legacy road-relative CENTER -> lane-relative
        placement.OriginalState=placement.State();return placement;
    }
    internal LanePropPlacement CreateLaneProp(RoadLane lane, LanePropKind kind, string id, LanePropPlacement? previous = null)
    {
        var placement=previous?.Copy()??new LanePropPlacement();placement.CatalogueId=id;
        if(IsGroundFootpath&&kind==LanePropKind.Barrier&&previous?.OriginalBlock==null&&PropFor(kind,id) is {} barrier) {
            var former=previous==null?null:PropFor(kind,previous.CatalogueId);
            if(previous==null||previous.Position=="LEFT"&&previous.Offset==former?.Width/2) {
                placement.Position="LEFT";
                placement.Offset=barrier.Width/2;
            }
            if(previous?.Spacing==former?.Length)placement.Spacing=barrier.Length;
        }
        if(placement.Spacing==null)placement.Spacing=PropSpacing(kind,placement);
        ValidateLaneProp(lane,kind,placement);return placement;
    }
    private void ValidateLaneProp(RoadLane lane, LanePropKind kind, LanePropPlacement? placement)
    {
        if(!Lanes.Contains(lane))throw new IOException("The selected lane is no longer in this road.");
        if(placement==null)return;
        RoadLight.ValidateStartSpacing(placement.StartSpacingMeters);
        if(PropUnavailableReason(lane,kind) is string reason)throw new IOException(reason);
        var prop=PropFor(kind,placement.CatalogueId)??throw new IOException("This catalogue entry is unavailable. Reopen the selector.");
        if(kind==LanePropKind.Barrier&&lane.Width+1e-5<prop.Width)throw new IOException(BarrierWidthMessage(prop.Width,prop.Name));
        if(placement.Position is not ("LEFT" or "CENTER" or "RIGHT"))throw new IOException("Unsupported placement position.");
        if(!double.IsFinite(placement.Offset)||!double.IsFinite(placement.Rotation))throw new IOException("Enter a valid placement and rotation.");
        double distance=PropSpacing(kind,placement);
        if(!double.IsFinite(distance)||distance<=0)throw new IOException("Enter a positive spacing.");
    }
    internal string PreviewLaneProp(RoadLane lane, LanePropKind kind, LanePropPlacement? replacement)=>
        LanePropText(lane,kind,replacement,committing:false,out _);

    private string LanePropText(RoadLane lane, LanePropKind kind, LanePropPlacement? replacement,bool committing,out List<RoadPhase>? footpathRecipe)
    {
        footpathRecipe=lastRecipe;
        if(replacement!=null)RoadLight.ValidateStartSpacing(replacement.StartSpacingMeters);
        var previous=ReadLaneProp(lane,kind);
        if(replacement!=null&&(!double.IsFinite(replacement.Offset)||!double.IsFinite(replacement.Rotation)||replacement.Spacing is double value&&!double.IsFinite(value)))throw new IOException("Enter valid placement values.");
        if(previous?.State()==replacement?.State())return Draft.Text;
        ValidateLaneProp(lane,kind,replacement);
        var original=PropLaneBlock(lane);string text=original.Value;bool inserted=false;
        text=MeshBlock.Replace(text,m=> {
            if(!IsLaneProp(m.Value,kind))return m.Value;
            inserted=true;return replacement==null?"":WriteLaneProp(replacement,kind,Draft.Newline);
        });
        if(!inserted&&replacement!=null) {
            var local=replacement.Copy();
            if(kind==LanePropKind.Barrier&&legacyBarrierOwners.ContainsKey(lane))local.OriginalState=null;
            text=text.Insert(Regex.Match(text,@"(?m)^[ \t]*\$LANE_ADD\b").Index,WriteLaneProp(local,kind,Draft.Newline));
        }
        string result=Draft.Text.Remove(original.Index,original.Length).Insert(original.Index,text);
        if(kind==LanePropKind.Barrier&&legacyBarrierOwners.TryGetValue(lane,out var legacy)) {
            var outside=MeshBlock.Matches(result).Cast<Match>().FirstOrDefault(m=>m.Value==legacy&&!LaneBlock.Matches(result).Cast<Match>().Any(l=>m.Index>=l.Index&&m.Index+m.Length<=l.Index+l.Length));
            if(outside!=null)result=result.Remove(outside.Index,outside.Length);
        }
        if(IsGroundFootpath&&kind==LanePropKind.Barrier) {
            result=FootpathLaneText(result);
            if(previous?.CatalogueId==replacement?.CatalogueId||lastRecipe==null)return result;
            footpathRecipe=Recipe(lane,replacement==null?null:PropFor(kind,replacement.CatalogueId));
            return ApplyContributionDelta(result,lastRecipe,footpathRecipe,Draft.Newline,rememberFootpathProjection:committing);
        }
        return DefinitionCatalogueReferences.AdjustBase(result,Catalogue.Runtime,Draft.Family,PropToken(kind),previous?.CatalogueId,replacement?.CatalogueId??"",Draft.Newline);
    }
    internal void ReplaceLaneProp(RoadLane lane, LanePropKind kind, LanePropPlacement? replacement)
    {
        string text=LanePropText(lane,kind,replacement,committing:true,out var footpathRecipe);
        if(text==Draft.Text)return;
        var extras=new List<string>();
        foreach(string extra in lane.Extra) {
            string kept=MeshBlock.Replace(extra+Draft.Newline,m=>IsLaneProp(m.Value,kind)?"":m.Value).TrimEnd('\r','\n');
            if(!string.IsNullOrWhiteSpace(kept))extras.Add(kept);
        }
        if(replacement!=null) {
            var local=replacement.Copy();if(legacyBarrierOwners.ContainsKey(lane))local.OriginalState=null;
            extras.Add(WriteLaneProp(local,kind,Draft.Newline).TrimEnd('\r','\n'));
        }
        lane.Extra=extras;
        if(kind==LanePropKind.Barrier) {
            lane.Barrier=replacement?.CatalogueId??"";lane.BarrierSpacingId=lane.Barrier;
            lane.BarrierSpacing=replacement?.Spacing is double spacing?RoadText.Number(spacing):null;
            if(legacyBarrierOwners.Remove(lane,out var legacy))managedBarrierBlocks.Remove(legacy);
        }
        Draft.Text=text;sourceText=text;lastWritten=text;scalarEdits.Clear();
        lastRecipe=IsGroundFootpath&&kind==LanePropKind.Barrier?footpathRecipe:Recipe();
        lastContributionState=ContributionState();laneLightBaselineState=Snapshot();ValidationError=null;
    }
    private static string WriteLaneProp(LanePropPlacement placement,LanePropKind kind,string newline)
    {
        if(placement.OriginalBlock!=null&&placement.State()==placement.OriginalState)return placement.OriginalBlock;
        string text=placement.OriginalBlock??"$MESH"+newline+"$MESH_ADD"+newline;
        void Set(string key,string? value) {
            var pattern=new Regex(@"(?m)^(?<indent>[ \t]*)\$"+Regex.Escape(key)+@"\b[^\r\n]*(?:\r?\n|$)");
            if(pattern.Matches(text).Count<=1&&RoadText.Get(text,key)==value)return;
            bool written=false;
            text=pattern.Replace(text,m=> {
                string comment=RoadLight.PlacementComment(m.Value);
                if(written||value==null)return comment.Length>0?m.Groups["indent"].Value+comment+newline:"";
                written=true;return m.Groups["indent"].Value+"$"+key+" "+value+(comment.Length>0?" "+comment:"")+newline;
            });
            if(!written&&value!=null)text=Regex.Replace(text,@"(?m)^[ \t]*\$MESH_ADD\b",m=>"$"+key+" "+value+newline+m.Value);
        }
        Set(PropToken(kind),placement.CatalogueId);Set("POSITION",placement.Position);Set("OFFSET",RoadText.Number(placement.Offset));
        Set("START_SPACING",placement.StartSpacingMeters==0?null:RoadText.Number(placement.StartSpacingMeters));
        Set("DISTANCE",placement.Spacing is double distance?RoadText.Number(distance):null);Set("ROTATION",RoadText.Number(placement.Rotation));
        Set("MODEL",null);Set("MATERIAL",null);return text;
    }
}
