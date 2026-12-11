using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
namespace WorldOverhaul.Injector;
internal sealed record DefinitionField(string Key,string Label,bool AllowZero=false,bool Signed=false);
internal static class InfrastructureEdit
{
    private static Regex Line(string key) => new(@"^(?<prefix>[ \t]*\$"+Regex.Escape(key)+@"[ \t]+)(?<value>""[^""\r\n]*""|[^\s#]+)(?<tail>[ \t]*(?:(?:#|//)[^\r\n]*)?)(?=\r*$)",RegexOptions.Multiline|RegexOptions.IgnoreCase);
    internal static string? Value(string text,string key)
    {
        int count=Regex.Matches(text,@"^[ \t]*\$"+Regex.Escape(key)+@"\b",RegexOptions.Multiline|RegexOptions.IgnoreCase).Count;
        var matches=Line(key).Matches(text);
        if(count==0)return null;
        if(count!=1||matches.Count!=1)throw new IOException("$"+key+" must occur once with one value.");
        return matches[0].Groups["value"].Value.Trim('"');
    }
    internal static string Set(string text,string key,string value)
    {
        if(Value(text,key)!=null)return Line(key).Replace(text,m=>m.Groups["prefix"].Value+value+m.Groups["tail"].Value);
        string nl=text.Contains("\r\n")?"\r\n":"\n";
        return text+(text.Length>0&&!text.EndsWith('\n')?nl:"")+"$"+key+" "+value+nl;
    }
    internal static DefinitionField[] Fields(string family) => family switch {
        "roads" or "road_bridges" or "footpaths" or "foot_bridges" => [new("MAX_DRIVING_SPEED","Driving speed (km/h)"),new("MAX_WALKING_SPEED","Walking speed (%)"),new("MAX_SLOPE_COMPONENT","Maximum slope component",true)],
        "rails" or "rail_bridges" => [new("MAX_SPEED","Maximum speed (km/h)"),new("SLEEPER_DISTANCE","Sleeper spacing (m)")],
        "electricity" => [new("CAPACITY_MW","Capacity (MW)"),new("PILLAR_DISTANCE","Pillar spacing (m)"),new("PILLAR_SPACING","Pillar spacing (m)")],
        "heating" => [new("CAPACITY","Capacity")],
        "pipes" => [new("EFFECTIVE_RADIUS","Effective radius (m)"),new("NOMINAL_FLOW_SCALE","Nominal flow scale"),new("HEAD_LIMIT","Head limit",true),new("TRANSFER_FACTOR","Transfer factor"),new("VISUAL_DIAMETER","Visual diameter (m)"),new("PLACEMENT_WIDTH","Placement width (m)"),new("UNDERGROUND_OFFSET","Underground offset (m)",true,true)],
        _ => throw new IOException("Unknown family.")
    };
    internal static decimal Modifier(string text)
    {
        string? raw=Value(text,"COST_BUILD_MODIFY")??Value(text,"BUILD_COST_MODIFY");
        if(raw==null)return 1m;
        if(!decimal.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out decimal result)||result<0.1m||result>2m||result*10!=decimal.Truncate(result*10))
            throw new IOException("$COST_BUILD_MODIFY must be 0.1–2.0 in steps of 0.1.");
        return result;
    }
    internal static string WithModifier(string text,decimal modifier)
    {
        if(modifier<.1m||modifier>2m||modifier*10!=decimal.Truncate(modifier*10))throw new IOException("Cost modifier must be 10–200%, in steps of 10%.");
        // Migrate the earlier launcher spelling on save, keeping the existing comment.
        if(Value(text,"COST_BUILD_MODIFY")==null)text=Regex.Replace(text,@"(?im)^([ \t]*)\$BUILD_COST_MODIFY\b",m=>m.Groups[1].Value+"$COST_BUILD_MODIFY");
        else text=Regex.Replace(text,@"(?im)^[ \t]*\$BUILD_COST_MODIFY\b[^\r\n]*(?:\r?\n|$)",m=>{
            int hash=m.Value.IndexOf('#'),slash=m.Value.IndexOf("//",StringComparison.Ordinal),comment=hash<0?slash:slash<0?hash:Math.Min(hash,slash);
            return comment<0?"":m.Value[comment..];
        });
        return Set(text,"COST_BUILD_MODIFY",modifier.ToString("0.0",CultureInfo.InvariantCulture));
    }
    internal static string Costs(string original,decimal modifier)
    {
        var output=new List<string>();string phase="Construction";bool heading=false;
        foreach(string raw in original.Split('\n')) {
            string line=raw.Trim();if(line.StartsWith('#'))continue;
            if(line.StartsWith("$PHASE ",StringComparison.OrdinalIgnoreCase)) {phase=line[7..].Split('#')[0].Trim().Replace("SOVIET_CONSTRUCTION_","").Replace('_',' ');heading=false;}
            if(!line.StartsWith("$COST_RESOURCE ",StringComparison.OrdinalIgnoreCase))continue;
            var parts=line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length<3||!decimal.TryParse(parts[2],NumberStyles.Float,CultureInfo.InvariantCulture,out var amount)) {output.Add("Unrecognized cost entry: "+line);continue;}
            if(!heading){output.Add(phase);heading=true;}
            try {output.Add($"  {parts[1]}: {(amount*modifier).ToString("0.#########",CultureInfo.InvariantCulture)}  (base {amount.ToString("0.#########",CultureInfo.InvariantCulture)})");}
            catch(OverflowException){output.Add("  "+parts[1]+": amount too large to preview");}
        }
        return output.Count>0?string.Join('\n',output):"No construction resource costs are defined in this INI.";
    }
    internal static string Compose(InfrastructureDefinition source,string family,string name,IReadOnlyDictionary<string,string> values,decimal modifier,string? icon=null)
    {
        if(string.IsNullOrWhiteSpace(name)||name.Any(c=>char.IsControl(c)||c=='"'))throw new IOException("Enter a name without quotes or line breaks.");
        string text=Set(source.Original,"NAME_STR","\""+name.Trim()+"\"");
        var allowed=Fields(family).ToDictionary(f=>f.Key);
        foreach(var item in values) {
            if(!allowed.TryGetValue(item.Key,out var field)||Value(source.Original,item.Key)==null)throw new IOException("Unsupported property: "+item.Key);
            if(!double.TryParse(item.Value,NumberStyles.Float,CultureInfo.InvariantCulture,out double number)||!double.IsFinite(number)||Math.Abs(number)>float.MaxValue||(!field.Signed && (field.AllowZero?number<0:number<=0)))
                throw new IOException("Invalid value for "+field.Label+".");
            if(item.Value!=Value(source.Original,item.Key)) text=Set(text,item.Key,number.ToString("G",CultureInfo.InvariantCulture));
        }
        string cost=modifier.ToString("0.0",CultureInfo.InvariantCulture);
        if(modifier*10!=decimal.Truncate(modifier*10)||modifier<.1m||modifier>2m)throw new IOException("Cost modifier must be 10–200%, in steps of 10%.");
        text=WithModifier(text,modifier);
        if(icon!=null)text=Set(text,"ICON",icon);
        return text;
    }
    internal static void SaveReview(string root,InfrastructureDefinition source,string family,string name,IReadOnlyDictionary<string,string> values,decimal modifier,byte[]? icon)
    {
        var draft=new DefinitionDraft(root,family,source) {Text=Compose(source,family,name,values,modifier),BareIcon=icon};
        draft.SaveReview();
    }
}
