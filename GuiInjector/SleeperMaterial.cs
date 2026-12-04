using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

// Retains the material text and texture bindings; only the four appearance tokens change.
internal sealed class SleeperMaterial
{
    internal readonly SurfaceDraft Appearance = new();
    internal readonly byte[] Original;
    private readonly string text;
    private readonly double[] initial;
    internal SleeperMaterial(string path, string gameRoot)
    {
        if(new FileInfo(path).Length>1024*1024)throw new IOException("Sleeper material exceeds 1 MiB.");
        Original=File.ReadAllBytes(path);text=Encoding.UTF8.GetString(Original).TrimStart('\uFEFF');
        var tokens=InfrastructureDefinitions.Directives(text).ToArray();
        if(tokens.Count(t=>t.Key=="$SUBMATERIAL")!=1)throw new IOException("Appearance controls require one sleeper submaterial.");
        double[] Read(string key,double[] fallback) {
            var values=tokens.Where(t=>t.Key=="$"+key).Select(t=>t.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Select(v=>double.Parse(v,CultureInfo.InvariantCulture)).ToArray()).ToArray();
            if(values.Length==0)return fallback;
            if(values.Any(v=>v.Length!=fallback.Length||v.Any(n=>!double.IsFinite(n)))||values.Skip(1).Any(v=>!v.SequenceEqual(values[0])))throw new IOException("Ambiguous or invalid "+key+" in sleeper material.");
            return values[0];
        }
        (double[],double) Color(string key,double value) {
            var c=Read(key,[value,value,value,1]);
            if(c.Any(v=>v<0||v>2))throw new IOException("Unsupported colour range in "+key);
            double strength=c.Take(3).Max();
            return ([strength==0?1:c[0]/strength,strength==0?1:c[1]/strength,strength==0?1:c[2]/strength,c[3]],strength);
        }
        (Appearance.DiffuseColor,Appearance.DiffuseStrength)=Color("DIFFUSECOLOR",1);
        (Appearance.SpecularColor,Appearance.SpecularStrength)=Color("SPECULARCOLOR",.4);
        (Appearance.AmbientColor,Appearance.AmbientStrength)=Color("AMBIENTCOLOR",1);
        Appearance.SpecularPower=Read("SPECULARPOWER",[18])[0];
        if(Appearance.SpecularPower<1||Appearance.SpecularPower>128)throw new IOException("Sleeper reflection sharpness must be between 1 and 128.");
        string Texture(int slot) {
            var matches=tokens.Where(t=>t.Key is "$TEXTURE" or "$TEXTURE_MTL" or "$TEXTURE_NOMIP" or "$TEXTURE_NOMIP_MTL")
                .Select(t=>(t.Key,Parts:t.Value.Split((char[]?)null,2,StringSplitOptions.RemoveEmptyEntries))).Where(t=>t.Parts.Length==2&&t.Parts[0]==slot.ToString()).ToArray();
            if(matches.Length==0)return "";
            if(matches.Length!=1)throw new IOException("Repeated sleeper texture slot.");
            var match=matches[0];
            return Configuration.Within(match.Key.EndsWith("_MTL")?Path.GetDirectoryName(path)!:Path.Combine(gameRoot,"media_soviet"),match.Parts[1]);
        }
        Appearance.DiffusePath=Texture(0);Appearance.SpecularPath=Texture(1);Appearance.BumpPath=Texture(2);
        initial=Values();
    }
    private double[] Values()=>[Appearance.DiffuseStrength,Appearance.SpecularStrength,Appearance.AmbientStrength,Appearance.SpecularPower];
    internal bool Changed=>!initial.SequenceEqual(Values());
    internal byte[] Serialize()
    {
        if(!Changed)return Original;
        string result=text,nl=text.Contains("\r\n")?"\r\n":"\n";
        void Set(string key,string value) {
            var re=new Regex(@"(?m)^([ \t]*\$"+key+@"\b)[^\r\n]*");
            string line="$"+key+" "+value;
            if(re.IsMatch(result))result=re.Replace(result,m=>{
                int hash=m.Value.IndexOf('#'),slash=m.Value.IndexOf("//",StringComparison.Ordinal);
                int comment=hash<0?slash:slash<0?hash:Math.Min(hash,slash);
                return line+(comment<0?"":" "+m.Value[comment..]);
            });
            else {var end=new Regex(@"(?m)^[ \t]*\$END\b");result=end.IsMatch(result)?end.Replace(result,_=>line+nl+"$END",1):result+nl+line+nl;}
        }
        string Color(double[] c,double strength)=>string.Join(" ",c.Select((v,i)=>(i<3?v*strength:v).ToString("0.######",CultureInfo.InvariantCulture)));
        Set("DIFFUSECOLOR",Color(Appearance.DiffuseColor,Appearance.DiffuseStrength));
        Set("SPECULARCOLOR",Color(Appearance.SpecularColor,Appearance.SpecularStrength));
        Set("AMBIENTCOLOR",Color(Appearance.AmbientColor,Appearance.AmbientStrength));
        Set("SPECULARPOWER",Appearance.SpecularPower.ToString("0.######",CultureInfo.InvariantCulture));
        byte[] bytes=Encoding.UTF8.GetBytes(result);
        return Original.AsSpan().StartsWith(new byte[]{239,187,191})?new byte[]{239,187,191}.Concat(bytes).ToArray():bytes;
    }
}
