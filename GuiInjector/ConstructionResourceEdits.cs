using System.Globalization;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class ConstructionResourceEdits
{
    private const string Marker="# launcher-added construction resource";
    // End at the last known member, never at EOF or the next phase header:
    // root settings may follow the final phase. Keep intervening extensions.
    internal static readonly Regex Phases=new(@"(?ms)^[ \t]*\$PHASE\b[^\r\n]*(?:\r?\n|$)(?:(?:(?!^[ \t]*\$PHASE\b).)*^[ \t]*\$(?:COST_RESOURCE|SHOW|AMOUNT_BASIS|ACTIVE_FROM_YEAR|ACTIVE_BEFORE_YEAR)\b[^\r\n]*(?:\r?\n|$))?");
    private static readonly Regex Resources=new(@"(?m)^[ \t]*\$COST_RESOURCE\b[^\r\n]*(?:\r?\n|$)");
    // Registry comments occupy their own line. Keep our marker immediately
    // before its resource so it cannot be mistaken for another argument.
    private static readonly Regex MarkerLine=new(@"(?m)^[ \t]*"+Regex.Escape(Marker)+@"[ \t]*(?:\r?\n|$)");
    private static Match MarkerBefore(string text,int resourceIndex)=>Regex.Match(text[..resourceIndex],@"(?m)^[ \t]*"+Regex.Escape(Marker)+@"[ \t]*\r?\n\z");
    private static bool InlineMarker(string line)=>RoadLight.PlacementComment(line)==Marker;
    internal static bool HasWorkers(string text)=>Phases.Matches(text).Cast<Match>().Any(phase=>
        InfrastructureDefinitions.Directives(phase.Value).Where(d=>d.Key=="$COST_RESOURCE").Any(d=> {
            string[] parts=d.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            return parts.Length==2&&parts[0].Equals("workers",StringComparison.OrdinalIgnoreCase)&&
                decimal.TryParse(parts[1],NumberStyles.Float,CultureInfo.InvariantCulture,out decimal amount)&&amount>0;
        }));
    internal static HashSet<string> Used(string text,int phase)=>InfrastructureDefinitions.Directives(Block(text,phase).Value)
        .Where(d=>d.Key=="$COST_RESOURCE").Select(d=>d.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()??"")
        .Select(id=>id=="prefabs"?"prefabpanels":id).Where(id=>id.Length>0).ToHashSet(StringComparer.OrdinalIgnoreCase);
    private static Match Block(string text,int phase)
    {
        var matches=Phases.Matches(text);
        if(phase<0||phase>=matches.Count)throw new IOException("This construction phase is no longer available.");
        return matches[phase];
    }
    internal static (int Index,Match Row) Resource(string text,int phaseIndex,int resourceIndex)
    {
        var block=Block(text,phaseIndex);var rows=Resources.Matches(block.Value);
        if(resourceIndex<0||resourceIndex>=rows.Count)throw new IOException("Construction resource changed; reopen the editor.");
        return (block.Index+rows[resourceIndex].Index,rows[resourceIndex]);
    }
    private static string RetainedComment(string line)
    {
        string comment=RoadLight.PlacementComment(line);
        if(comment.Length==0||comment==Marker)return "";
        return Regex.Match(line,@"^[ \t]*").Value+comment+(line.EndsWith("\r\n")?"\r\n":line.EndsWith('\n')?"\n":"");
    }
    internal static string Remove(string text,int phaseIndex,int resourceIndex)
    {
        var row=Resource(text,phaseIndex,resourceIndex);
        var marker=MarkerBefore(text,row.Index);
        int start=marker.Success?marker.Index:row.Index;
        return text.Remove(start,row.Index+row.Row.Length-start).Insert(start,RetainedComment(row.Row.Value));
    }
    private static string PhaseToken(string token)
    {
        if(!Regex.IsMatch(token,@"\A[A-Za-z_][A-Za-z0-9_]*\z"))throw new IOException("Choose a valid construction phase.");
        return token;
    }
    internal static string AddPhase(string text,string token)
    {
        string nl=text.Contains("\r\n")?"\r\n":"\n";
        var blocks=Phases.Matches(text);
        int index=blocks.Count>0?blocks[^1].Index+blocks[^1].Length:text.Length;
        return text.Insert(index,(index>0&&text[index-1]!='\n'?nl:"")+"$PHASE "+PhaseToken(token)+nl);
    }
    internal static string ChangePhase(string text,int phaseIndex,string token)
    {
        var block=Block(text,phaseIndex);
        var header=Regex.Match(block.Value,@"\A[ \t]*\$PHASE[ \t]+(?<token>[^\s#]+)");
        if(!header.Success)throw new IOException("Invalid construction phase header.");
        var value=header.Groups["token"];
        return text.Remove(block.Index+value.Index,value.Length).Insert(block.Index+value.Index,PhaseToken(token));
    }
    // Remove only construction-owned directives. Unknown extension/root lines
    // and authored comments remain byte-for-byte outside the removed values.
    internal static string WithoutPhase(string block)=>Regex.Replace(MarkerLine.Replace(block,""),@"(?m)^[ \t]*\$(?:PHASE|COST_RESOURCE|SHOW|AMOUNT_BASIS|ACTIVE_FROM_YEAR|ACTIVE_BEFORE_YEAR)\b[^\r\n]*(?:\r?\n|$)",m=>RetainedComment(m.Value));
    internal static string RemovePhase(string text,int phaseIndex)
    {
        var block=Block(text,phaseIndex);
        return text.Remove(block.Index,block.Length).Insert(block.Index,WithoutPhase(block.Value));
    }
    // Restore only recipe directives. Scalar settings, unknown extensions and
    // authored comments remain in the current draft, including between phases.
    internal static string RestoreRecipe(string text,string original)
        =>InfrastructureEdit.WithModifier(ReplacePhases(text,original),InfrastructureEdit.Modifier(original));

    internal static string ReplacePhases(string text,string original)
    {
        var members=new Regex(@"(?m)^[ \t]*\$(?:PHASE|COST_RESOURCE|SHOW|AMOUNT_BASIS|ACTIVE_FROM_YEAR|ACTIVE_BEFORE_YEAR)\b[^\r\n]*(?:\r?\n|$)");
        string nl=text.Contains("\r\n")?"\r\n":"\n";
        var saved=Phases.Matches(original).Cast<Match>().Select(block=>string.Concat(members.Matches(block.Value).Select(line=>line.Value.TrimEnd('\r','\n')+nl))).ToArray();
        var blocks=Phases.Matches(text);
        if(blocks.Count==0)return saved.Length==0?text:text+(text.Length>0&&!text.EndsWith('\n')?nl:"")+string.Concat(saved);
        // Keep any extra phases alongside the existing recipe, before placement settings.
        int index=0;
        return Phases.Replace(text,block=>{
            string replacement=index==blocks.Count-1?string.Concat(saved.Skip(index)):index<saved.Length?saved[index]:"";
            index++;
            return replacement+WithoutPhase(block.Value);
        });
    }
    internal static string Add(string text,int phase,string resource,decimal amount)
    {
        if(!ConstructionResources.CanAdd(resource)||amount<=0)throw new IOException("Choose a construction resource and a positive amount.");
        if(Used(text,phase).Contains(resource))throw new IOException("This phase already contains that resource.");
        var block=Block(text,phase);string nl=text.Contains("\r\n")?"\r\n":"\n";
        string line=(block.Value.EndsWith('\n')?"":nl)+Marker+nl+"$COST_RESOURCE "+resource+" "+amount.ToString(CultureInfo.InvariantCulture)+nl;
        return text.Insert(block.Index+block.Length,line);
    }
    private static string Key(string block)=>string.Join("|",InfrastructureDefinitions.Directives(block).Where(d=>d.Key is "$PHASE" or "$AMOUNT_BASIS" or "$SHOW" or "$ACTIVE_FROM_YEAR" or "$ACTIVE_BEFORE_YEAR").Select(d=>d.Key+"="+d.Value).Order(StringComparer.Ordinal));
    // Preserve explicit user additions when a road recipe is regenerated from its surfaces.
    internal static string Preserve(string before,string after)
    {
        var oldBlocks=Phases.Matches(before).Cast<Match>().ToArray();
        for(int phaseIndex=0;phaseIndex<oldBlocks.Length;phaseIndex++){
            var old=oldBlocks[phaseIndex];if(!old.Value.Contains(Marker))continue;
            string key=Key(old.Value);
            var targets=Phases.Matches(after).Cast<Match>().Where(m=>Key(m.Value)==key).ToArray();
            int occurrence=oldBlocks.Take(phaseIndex).Count(m=>Key(m.Value)==key);
            if(targets.Length!=oldBlocks.Count(m=>Key(m.Value)==key))throw new IOException("A construction phase with added resources changed. Keep that phase in the layout to preserve its added resources.");
            var target=targets[occurrence];string block=target.Value,nl=after.Contains("\r\n")?"\r\n":"\n";
            var resourceOccurrences=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            foreach(Match row in Resources.Matches(old.Value)){
                string line=row.Value.TrimEnd('\r','\n');
                string resource=InfrastructureDefinitions.Directives(line).Single(d=>d.Key=="$COST_RESOURCE").Value.Split(' ',StringSplitOptions.RemoveEmptyEntries)[0];
                int resourceOccurrence=resourceOccurrences.GetValueOrDefault(resource);resourceOccurrences[resource]=resourceOccurrence+1;
                if(!MarkerBefore(old.Value,row.Index).Success&&!InlineMarker(line))continue;
                if(InlineMarker(line))line=line[..line.IndexOf(Marker,StringComparison.Ordinal)].TrimEnd();
                string markedLine=Marker+nl+line;
                var same=new Regex(@"(?m)^[ \t]*\$COST_RESOURCE[ \t]+"+Regex.Escape(resource)+@"[ \t]+[^\r\n]*");
                var rows=same.Matches(block);
                if(resourceOccurrence<rows.Count){var selected=rows[resourceOccurrence];var marker=MarkerBefore(block,selected.Index);int start=marker.Success?marker.Index:selected.Index;block=block.Remove(start,selected.Index+selected.Length-start).Insert(start,markedLine);}
                else block+=(block.EndsWith('\n')?"":nl)+markedLine+nl;
            }
            after=after.Remove(target.Index,target.Length).Insert(target.Index,block);
        }
        return after;
    }
}
