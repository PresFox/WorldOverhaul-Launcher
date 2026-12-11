using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class BridgeStructure
{
    internal static readonly string[] SideTokens=["ALLOW_MERGE","PRIMARY_MODEL_SIDE","PRIMARY_MATERIAL_SIDE","SECONDARY_MODEL_SIDE","SECONDARY_MATERIAL_SIDE","SIDE_OFFSETS"];
    internal static readonly string[] ModelTokens=["PRIMARY_MODEL","SECONDARY_MODEL","PILLAR_MODEL","PRIMARY_MODEL_SIDE","SECONDARY_MODEL_SIDE"];
    // Installed INIs can carry CR-CR-LF. Remove the entire directive, rather than
    // leaving a stale first value when a replacement is appended afterward.
    internal static string Remove(string text,string key)=>Regex.Replace(text,@"(?m)^[ \t]*\$"+Regex.Escape(key)+@"\b[^\r\n]*(?:\r*\n|\r+|$)","");
    internal static string ScaleOffsets(string value,double factor)
    {
        string[] parts=value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        if(parts.Length!=2||!double.IsFinite(factor)||factor<=0)throw new IOException("Bridge side offsets require two X coordinates and a positive width scale.");
        double[] offsets=parts.Select(p=>RoadText.Numeric(p)*factor).ToArray();
        if(offsets.Any(x=>!double.IsFinite(x)||Math.Abs(x)>float.MaxValue)||offsets[0]>0||offsets[1]<0)
            throw new IOException("Bridge side offsets require a left X coordinate at or below zero and a right X coordinate at or above zero.");
        return string.Join(' ',offsets.Select(RoadText.Number));
    }
    internal static string WithOffsets(string text,string offsets)
    {
        ScaleOffsets(offsets,1);
        var regex=new Regex(@"(?m)^[ \t]*\$SIDE_OFFSETS\b[^\r\n]*");
        if(regex.Matches(text).Count>1)throw new IOException("Repeated bridge side offsets.");
        if(RoadText.Get(text,"SIDE_OFFSETS")==offsets)return text;
        string line="$SIDE_OFFSETS "+offsets;
        if(!regex.IsMatch(text)){string nl=text.Contains("\r\n")?"\r\n":"\n";return text+(text.EndsWith('\n')?"":nl)+line+nl;}
        return regex.Replace(text,m=>{
            int comment=m.Value.IndexOf('#'),slash=m.Value.IndexOf("//",StringComparison.Ordinal);
            if(slash>=0&&(comment<0||slash<comment))comment=slash;
            return line+(comment<0?"":" "+m.Value[comment..]);
        });
    }
    internal static void ValidateSides(Dictionary<string,string> geometry,Dictionary<string,string> models,Dictionary<string,string> materials)
    {
        bool merge=geometry.ContainsKey("ALLOW_MERGE"),side=models.Keys.Concat(materials.Keys).Any(k=>k.EndsWith("_SIDE"))||geometry.ContainsKey("SIDE_OFFSETS");
        if(!merge&&!side)return;
        if(!merge||!geometry.TryGetValue("SIDE_OFFSETS",out var offsets)||!models.ContainsKey("PRIMARY_MODEL_SIDE")||!models.ContainsKey("SECONDARY_MODEL_SIDE")||!materials.ContainsKey("PRIMARY_MATERIAL_SIDE")||!materials.ContainsKey("SECONDARY_MATERIAL_SIDE"))throw new IOException("Bridge library merge support requires both side models, materials and side offsets.");
        ScaleOffsets(offsets,1);
    }
}
