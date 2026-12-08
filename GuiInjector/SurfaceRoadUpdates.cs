using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed partial class SurfaceLibrary
{
    internal sealed record SurfaceFolderUpdate(string Live,string Staged,Dictionary<string,byte[]>? Before);

    private IReadOnlyList<string> FindSurfaceRoads(string material,string? reference=null)
    {
        AssetName(material);
        var found=new List<string>();
        string infrastructure=Path.Combine(configRoot,"infrastructure");
        foreach(string family in new[]{"roads","footpaths","road_bridges","foot_bridges"}) {
            string root=Configuration.Within(infrastructure,family);
            if(!Directory.Exists(root))continue;
            foreach(string file in EnumerateTree(root).Where(p=>Path.GetExtension(p).Equals(".ini",StringComparison.OrdinalIgnoreCase))) {
                Configuration.Within(infrastructure,Path.GetRelativePath(infrastructure,file));
                if(new FileInfo(file).Length>1024*1024)throw new IOException("Definition exceeds 1 MiB: "+file);
                var directives=InfrastructureDefinitions.Directives(File.ReadAllText(file));
                if(!directives.Any(d=>d.Key=="$INTERNAL_NAME"))continue;
                bool lane=false,uses=false,matched=false;
                foreach(var d in directives) {
                    if(d.Key=="$LANE"||d.Key.StartsWith("$LANE_SPECIAL_",StringComparison.Ordinal)){lane=true;uses=false;}
                    else if(lane&&((d.Key=="$SURFACE_TEXTURE"&&d.Value.Equals(material,StringComparison.OrdinalIgnoreCase))||(d.Key=="$SURFACE"&&reference!=null&&d.Value.Equals(reference,StringComparison.OrdinalIgnoreCase))))uses=true;
                    else if(d.Key=="$LANE_ADD"){matched|=lane&&uses;lane=false;}
                }
                if(matched)found.Add(file);
            }
        }
        return found.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private List<SurfaceFolderUpdate> PrepareRoadUpdates(SurfaceDraft draft,string surface,string staging)
    {
        var result=new List<SurfaceFolderUpdate>();
        string infrastructure=Path.Combine(configRoot,"infrastructure"),config=Path.Combine(staging,"config");
        string id=draft.Id.Trim();
        foreach(string relative in new[]{"_profiles","rails/profiles"}) {
            string profiles=Configuration.Within(infrastructure,relative);
            if(!Directory.Exists(profiles))continue;
            foreach(string file in EnumerateTree(profiles).Where(p=>Path.GetExtension(p).Equals(".ini",StringComparison.OrdinalIgnoreCase))) {
                string target=Configuration.Within(config,Path.GetRelativePath(infrastructure,file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target);
            }
        }
        foreach(string ini in FindSurfaceRoads(MaterialName(draft))) {
            string folder=Path.GetDirectoryName(ini)!;
            if(result.Any(p=>p.Live.Equals(folder,StringComparison.OrdinalIgnoreCase)))throw new IOException("Each definition must have its own folder: "+folder);
            var before=Snapshot(folder);
            if(before.Keys.Where(p=>Path.GetExtension(p).Equals(".ini",StringComparison.OrdinalIgnoreCase))
                .Count(p=>InfrastructureDefinitions.Directives(Encoding.UTF8.GetString(before[p])).Any(d=>d.Key=="$INTERNAL_NAME"))!=1)
                throw new IOException("Each definition must have its own folder: "+folder);
            string staged=Configuration.Within(config,Path.GetRelativePath(infrastructure,folder));
            Directory.CreateDirectory(staged);
            foreach(var item in before) {
                string target=Configuration.Within(staged,item.Key);Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.WriteAllBytes(target,item.Value);
            }
            foreach(string name in new[]{MaterialName(draft),DiffuseName(draft),SpecName(draft),BumpName(draft)})
                {string target=Configuration.Within(staged,name);Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(Path.Combine(surface,name),target,true); }
            string candidate=Path.Combine(staged,Path.GetFileName(ini)+".candidate.bak");
            File.WriteAllBytes(candidate,before[Path.GetFileName(ini)]);
            File.Delete(Path.Combine(staged,Path.GetFileName(ini)));
            try {
                DefinitionSave.Validate(config,candidate,Path.Combine(runtimeRoot,"vfx/infrastructure"),Path.Combine(gameRoot,"media_soviet"),staging);
            } finally {File.Delete(candidate);File.WriteAllBytes(Path.Combine(staged,Path.GetFileName(ini)),before[Path.GetFileName(ini)]);}
            result.Add(new SurfaceFolderUpdate(folder,staged,before));
        }
        return result;
    }

    private static void CheckFolderUnchanged(SurfaceFolderUpdate change)
    {
        // Also checks every ancestor for links before a directory rename.
        Configuration.Within(Path.GetDirectoryName(change.Live)!,Path.GetFileName(change.Live));
        if(change.Before==null) {
            if(Path.Exists(change.Live))throw new IOException("The destination appeared while saving: "+change.Live);
            return;
        }
        var actual=Snapshot(change.Live);
        if(actual.Count!=change.Before.Count||change.Before.Any(p=>!actual.TryGetValue(p.Key,out var bytes)||!bytes.AsSpan().SequenceEqual(p.Value)))
            throw new IOException("Files changed outside the editor while saving: "+change.Live);
    }

    internal static void CommitFolders(List<SurfaceFolderUpdate> changes,string backup,Action? publish=null,Action? rollback=null)
    {
        foreach(var change in changes)CheckFolderUnchanged(change);
        Configuration.Within(Path.GetDirectoryName(backup)!,Path.GetFileName(backup));
        Directory.CreateDirectory(backup);
        var applied=new List<(SurfaceFolderUpdate Change,string Backup,bool Published)>();
        try {
            for(int i=0;i<changes.Count;i++) {
                var change=changes[i];CheckFolderUnchanged(change);
                string saved=Configuration.Within(backup,i.ToString(CultureInfo.InvariantCulture));
                if(change.Before!=null)Directory.Move(change.Live,saved);
                applied.Add((change,saved,false));
                Directory.Move(change.Staged,change.Live);
                applied[^1]=(change,saved,true);
            }
            publish?.Invoke();
            File.WriteAllText(Path.Combine(backup,"save.json"),System.Text.Json.JsonSerializer.Serialize(new{state="committed",folders=changes.Select((p,i)=>new{path=p.Live,backup=i})}));
        } catch(Exception failure) {
            var errors=new List<Exception>();
            try{rollback?.Invoke();}catch(Exception error){errors.Add(error);}
            foreach(var item in applied.AsEnumerable().Reverse())try {
                if(item.Published)Directory.Move(item.Change.Live,item.Change.Staged);
                if(item.Change.Before!=null)Directory.Move(item.Backup,item.Change.Live);
            }catch(Exception error){errors.Add(error);}
            if(errors.Count>0)throw new IOException("Surface save failed and rollback is incomplete. Backups: "+backup,new AggregateException(errors.Prepend(failure)));
            throw new IOException("Surface save failed; all original files were restored. "+failure.Message,failure);
        }
    }

    private static string? ValidateMaterial(SurfaceDraft draft)
    {
        foreach(var (color,strength) in new[]{(draft.DiffuseColor,draft.DiffuseStrength),(draft.SpecularColor,draft.SpecularStrength),(draft.AmbientColor,draft.AmbientStrength)}) {
            if(color==null||color.Length!=4||color.Any(v=>!double.IsFinite(v)||v<0))return "Material colours require four finite, non-negative RGBA values.";
            if(!double.IsFinite(strength)||strength<0||strength>2)return "Material strengths must be between 0 and 2.";
        }
        return !double.IsFinite(draft.SpecularPower)||draft.SpecularPower<1||draft.SpecularPower>128?"Specular power must be between 1 and 128.":null;
    }

    private void ReadMaterial(SurfaceDraft draft,string folder)
    {
        var directives=InfrastructureDefinitions.Directives(Encoding.UTF8.GetString(draft.MaterialTemplate??throw new InvalidDataException("The catalogue material definition is missing.")));
        if(directives.Count(d=>d.Key=="$SUBMATERIAL")>1)throw new InvalidDataException("Surface editing requires a single submaterial.");
        double[] Color(string key,double[] fallback) {
            var values=directives.Where(d=>d.Key==key).ToArray();
            if(values.Length==0)return fallback;
            if(values.Length!=1)throw new InvalidDataException("Repeated material colour: "+key);
            string[] fields=values[0].Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(fields.Length!=4)throw new InvalidDataException("Expected RGBA values for "+key);
            return fields.Select(v=>double.Parse(v,CultureInfo.InvariantCulture)).ToArray();
        }
        static double Normalize(double[] color) {
            if(color.Any(v=>!double.IsFinite(v)||v<0))throw new InvalidDataException("Invalid material RGBA value.");
            double intensity=color.Take(3).Max();
            if(intensity>2)throw new InvalidDataException("Material colour intensity exceeds the supported maximum of 2.");
            for(int i=0;i<3;i++)color[i]=intensity>0?color[i]/intensity:1;
            return intensity;
        }
        draft.DiffuseColor=Color("$DIFFUSECOLOR",draft.DiffuseColor);
        draft.SpecularColor=Color("$SPECULARCOLOR",draft.SpecularColor.Select((v,i)=>i<3?v*draft.SpecularStrength:v).ToArray());
        draft.AmbientColor=Color("$AMBIENTCOLOR",draft.AmbientColor);
        draft.DiffuseStrength=Normalize(draft.DiffuseColor);
        draft.SpecularStrength=Normalize(draft.SpecularColor);
        draft.AmbientStrength=Normalize(draft.AmbientColor);
        var power=directives.Where(d=>d.Key=="$SPECULARPOWER").ToArray();
        if(power.Length>1)throw new InvalidDataException("Repeated specular power.");
        if(power.Length==1)draft.SpecularPower=double.Parse(power[0].Value,CultureInfo.InvariantCulture);
        foreach(var d in directives.Where(d=>d.Key is "$TEXTURE_MTL" or "$TEXTURE" or "$TEXTURE_NOMIP_MTL" or "$TEXTURE_MTL_NOMIP" or "$TEXTURE_NOMIP")) {
            var parts=d.Value.Split((char[]?)null,2,StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length!=2)throw new InvalidDataException("Invalid material texture reference.");
            string name=parts[1].Trim('"'),texture;
            if(!d.Key.Contains("MTL",StringComparison.Ordinal)) {
                if(parts[0]=="1"&&name.Equals("buildings/blankspecular.dds",StringComparison.OrdinalIgnoreCase))texture=BlankSpecularPath;
                else if(parts[0]=="2"&&name.Equals("buildings/blankbump.dds",StringComparison.OrdinalIgnoreCase))texture=BlankBumpPath;
                else throw new InvalidDataException("Unsupported native surface texture reference: "+name);
            } else {
                texture=Configuration.Within(folder,Path.GetRelativePath(folder,Path.GetFullPath(Path.Combine(folder,Path.GetDirectoryName(draft.MaterialName)??"",name))));
            }
            switch(parts[0]){case "0":draft.DiffusePath=texture;break;case "1":draft.SpecularPath=texture;break;case "2":draft.BumpPath=texture;break;}
        }
    }

    private static string MaterialText(SurfaceDraft draft)
    {
        string id=draft.Id.Trim();
        string text=draft.MaterialTemplate!=null?Encoding.UTF8.GetString(draft.MaterialTemplate):DefaultMaterialText(id);
        if(draft.Existing!=null&&draft.OriginalAppearance is {} original
            &&original.DiffusePath==draft.DiffusePath&&original.SpecularPath==draft.SpecularPath&&original.BumpPath==draft.BumpPath
            &&original.DiffuseColor.SequenceEqual(draft.DiffuseColor)&&original.SpecularColor.SequenceEqual(draft.SpecularColor)&&original.AmbientColor.SequenceEqual(draft.AmbientColor)
            &&original.DiffuseStrength==draft.DiffuseStrength&&original.SpecularStrength==draft.SpecularStrength&&original.AmbientStrength==draft.AmbientStrength&&original.SpecularPower==draft.SpecularPower)return text;
        string nl=text.Contains("\r\n")?"\r\n":"\n";
        string Number(double v)=>v.ToString("G",CultureInfo.InvariantCulture);
        string Color(double[] color,double strength)=>string.Join(" ",color.Select((v,i)=>Number(i<3?v*strength:v)));
        void Set(string token,string value,string? pattern=null) {
            var regex=new Regex(pattern??@"(?im)^[ \t]*"+Regex.Escape(token)+@"\b[^\r\n]*");
            if(regex.IsMatch(text))text=regex.Replace(text,m=>{var comment=Regex.Match(m.Value,@"[ \t]+[;#].*$").Value;string outputToken=token=="$TEXTURE_MTL"&&m.Groups["sampler"].Value.Contains("NOMIP",StringComparison.OrdinalIgnoreCase)?"$TEXTURE_NOMIP_MTL":token;return outputToken+" "+value+comment;});
            else {
                var end=new Regex(@"(?im)^[ \t]*\$END\b");
                text=end.IsMatch(text)?end.Replace(text,_=>token+" "+value+nl+"$END",1):text+nl+token+" "+value+nl;
            }
        }
        Set("$DIFFUSECOLOR",Color(draft.DiffuseColor,draft.DiffuseStrength));
        Set("$SPECULARCOLOR",Color(draft.SpecularColor,draft.SpecularStrength));
        Set("$AMBIENTCOLOR",Color(draft.AmbientColor,draft.AmbientStrength));
        Set("$SPECULARPOWER",Number(draft.SpecularPower));
        for(int i=0;i<3;i++)Set("$TEXTURE_MTL",i+" "+Path.GetRelativePath(Path.GetDirectoryName(MaterialName(draft)) is { Length: >0 } dir?dir:".",i==0?DiffuseName(draft):i==1?SpecName(draft):BumpName(draft)).Replace('\\','/'),@"(?im)^[ \t]*\$(?<sampler>TEXTURE(?:_NOMIP_MTL|_MTL_NOMIP|_NOMIP|_MTL)?)[ \t]+"+i+@"[ \t]+[^\r\n]*");
        return text;
    }
}
