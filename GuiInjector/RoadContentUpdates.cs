using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

namespace WorldOverhaul.Injector;

internal sealed partial class RoadContentLibrary
{
    private static readonly Regex PlacementBlock=new(@"(?ms)^[ \t]*\$(LIGHTS|MESH|LANE(?:_SPECIAL_[A-Z_]+)?)[ \t]*\r?\n.*?^[ \t]*\$(?:LIGHTS_ADD|MESH_ADD|LANE_ADD)[^\r\n]*(?:\r?\n|$)");
    private static readonly Regex LampBlock=new(@"(?ms)^[ \t]*\$LAMP[ \t]*\r?\n.*?^[ \t]*\$LAMP_ADD[^\r\n]*(?:\r?\n|$)");
    private static string BlockValue(string block,string token)=>Regex.Match(block,@"(?m)^[ \t]*\$"+token+@"[ \t]+([^\r\n]+)").Groups[1].Value.Trim();
    private static bool ExportName(string libraryName,string installed)=>
        installed.Equals(Path.GetFileName(libraryName),StringComparison.OrdinalIgnoreCase)||Regex.IsMatch(installed,"^"+Regex.Escape(Path.GetFileNameWithoutExtension(libraryName))+"_[0-9a-f]{12}"+Regex.Escape(Path.GetExtension(libraryName))+"$",RegexOptions.IgnoreCase);

    private List<SurfaceLibrary.SurfaceFolderUpdate> PrepareDefinitionUpdates(RoadContentDraft draft,Prepared prepared,string staging)
    {
        var changes=new List<SurfaceLibrary.SurfaceFolderUpdate>();
        if(draft.Existing==null)return changes;
        if(draft.Eras.Count>0){
            // Catalogue references consume all eras directly. Legacy copied placements use default assets.
            draft=draft.Eras["default"];
            if(draft.Existing==null)return changes;
            var era=(JsonObject)prepared.Data["era"]!["default"]!.DeepClone();
            prepared=new Prepared(era,prepared.Assets);
        }
        string infrastructure=Configuration.Within(runtime,"config/infrastructure");
        string oldModel=Text(draft.Existing.Data,"model"),oldMaterial=AppearanceMaterial(draft.Existing.Data);
        string modelName=Text(prepared.Data,"model"),materialName=AppearanceMaterial(prepared.Data);
        byte[] modelBytes=prepared.Assets[modelName],materialBytes=prepared.Assets[materialName];
        string config=Path.Combine(staging,"config");
        // The validator needs the same class/profile context as an ordinary definition save.
        foreach(string relative in new[]{"_profiles","rails/profiles"}){
            string profile=Configuration.Within(infrastructure,relative);if(!Directory.Exists(profile))continue;
            foreach(string file in Files(profile).Where(f=>Path.GetExtension(f).Equals(".ini",StringComparison.OrdinalIgnoreCase))){
                string target=Configuration.Within(config,Path.GetRelativePath(infrastructure,file));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target);
            }
        }
        foreach(string family in InfrastructureDefinitions.Families.Select(f=>f.Id)){
            string familyRoot=Configuration.Within(infrastructure,family);if(!Directory.Exists(familyRoot))continue;
            foreach(string ini in Files(familyRoot).Where(f=>Path.GetExtension(f).Equals(".ini",StringComparison.OrdinalIgnoreCase))){
                byte[] iniBytes=ReadBytes(ini,1024*1024);string text=Encoding.UTF8.GetString(iniBytes);
                if(!InfrastructureDefinitions.Directives(text).Any(d=>d.Key=="$INTERNAL_NAME"))continue;
                string folder=Path.GetDirectoryName(ini)!;
                bool Matches(Match block){
                    string kind=block.Groups[1].Value;
                    if(draft.Kind==RoadContentKind.Lights?kind!="LIGHTS":kind=="LIGHTS")return false;
                    string prefix=kind.StartsWith("LANE",StringComparison.Ordinal)?"POLE_":"";
                    string model=BlockValue(block.Value,prefix+"MODEL"),material=BlockValue(block.Value,prefix+"MATERIAL");
                    if(!ExportName(oldModel,model)||!ExportName(oldMaterial,material))return false;
                    string path=RoadText.Asset(folder,model);
                    if(!draft.OriginalFiles.TryGetValue(oldModel.Replace('/',Path.DirectorySeparatorChar),out var original)||!ReadBytes(path,64*1024*1024).AsSpan().SequenceEqual(original))
                        throw new IOException("A copied model was independently changed. Resolve it before updating: "+path);
                    return true;
                }
                var matches=PlacementBlock.Matches(text).Cast<Match>().Where(Matches).ToArray();if(matches.Length==0)continue;
                if(changes.Any(c=>c.Live.Equals(folder,StringComparison.OrdinalIgnoreCase)))throw new IOException("Definitions must have separate folders: "+folder);
                var before=Snapshot(folder);
                if(!before[Path.GetFileName(ini)].AsSpan().SequenceEqual(iniBytes))
                    throw new IOException("The definition changed while preparing the update: "+ini);
                if(before.Count(p=>Path.GetExtension(p.Key).Equals(".ini",StringComparison.OrdinalIgnoreCase)&&InfrastructureDefinitions.Directives(Encoding.UTF8.GetString(p.Value)).Any(d=>d.Key=="$INTERNAL_NAME"))!=1)
                    throw new IOException("Definitions must have separate folders: "+folder);
                string staged=Configuration.Within(config,Path.GetRelativePath(infrastructure,folder));Directory.CreateDirectory(staged);
                foreach(var item in before){string path=Configuration.Within(staged,item.Key);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,item.Value);}
                var matchedStarts=matches.Select(m=>m.Index).ToHashSet();
                string outside=PlacementBlock.Replace(text,m=>matchedStarts.Contains(m.Index)?"":m.Value);
                void WriteAsset(string name,byte[] bytes,bool replacing){
                    string path=RoadText.Asset(staged,name);
                    if(!replacing&&File.Exists(path)&&!File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))throw new IOException("Conflicting copied asset: "+path);
                    File.WriteAllBytes(path,bytes);
                }
                string CopyPlacementAsset(string oldPath,string libraryName,byte[] bytes){
                    // A material or mesh can be shared by several placements within one definition.
                    // Give changed content an export-compatible alias if another placement still needs the original.
                    bool shared=InfrastructureDefinitions.Directives(outside).Any(d=>d.Value.Equals(oldPath,StringComparison.OrdinalIgnoreCase));
                    if(!shared&&ExportName(libraryName,oldPath)){
                        WriteAsset(oldPath,bytes,true);return oldPath;
                    }
                    string target=Path.GetFileNameWithoutExtension(libraryName)+"_"+Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant()+Path.GetExtension(libraryName);
                    WriteAsset(target,bytes,false);return target;
                }
                // A previous export or another placement may already use this texture name.
                // Keep that copy intact and reference a content-addressed alias when needed.
                string localMaterial=CatalogueMaterialTuning.TextureLine.Replace(Encoding.UTF8.GetString(materialBytes),line=>{
                    if(!line.Groups["kind"].Value.Contains("MTL",StringComparison.OrdinalIgnoreCase))return line.Value;
                    string reference=line.Groups["file"].Value.Trim().Trim('"');
                    string name=Path.Combine(Path.GetDirectoryName(materialName)??"",reference).Replace('\\','/');
                    byte[] bytes=prepared.Assets[name];
                    string target=Path.GetFileName(name),path=RoadText.Asset(staged,target);
                    if(File.Exists(path)&&!File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
                        target=Path.GetFileNameWithoutExtension(name)+"_"+Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant()+Path.GetExtension(name);
                    WriteAsset(target,bytes,false);
                    return line.Groups["indent"].Value+"$"+line.Groups["kind"].Value+" "+line.Groups["slot"].Value+" "+target+line.Groups["tail"].Value;
                });
                byte[] localMaterialBytes=Encoding.UTF8.GetBytes(localMaterial);
                string nl=text.Contains("\r\n")?"\r\n":"\n";
                string updated=PlacementBlock.Replace(text,block=>{
                    if(!matchedStarts.Contains(block.Index))return block.Value;
                    string kind=block.Groups[1].Value,prefix=kind.StartsWith("LANE",StringComparison.Ordinal)?"POLE_":"";
                    string model=CopyPlacementAsset(BlockValue(block.Value,prefix+"MODEL"),modelName,modelBytes);
                    string material=CopyPlacementAsset(BlockValue(block.Value,prefix+"MATERIAL"),materialName,localMaterialBytes);
                    string result=Regex.Replace(block.Value,@"(?m)^([ \t]*\$"+prefix+@"MODEL[ \t]+)[^\r\n]+",m=>m.Groups[1].Value+model);
                    result=Regex.Replace(result,@"(?m)^([ \t]*\$"+prefix+@"MATERIAL[ \t]+)[^\r\n]+",m=>m.Groups[1].Value+material);
                    if(kind=="LIGHTS"){
                        result=LampBlock.Replace(result,"");var lamps=new StringBuilder();
                        foreach(var lamp in prepared.Data["lamps"]!.AsArray()){
                            string Number(string key)=>RoadText.Number(lamp![key]!.Deserialize<double>());
                            lamps.Append("$LAMP"+nl+"$OFFSET_X "+Number("offset_x")+nl+"$OFFSET_Y "+Number("offset_y")+nl+"$OFFSET_Z "+Number("offset_z")+nl+"$RADIUS "+(family=="footpaths"?"3":Number("radius"))+nl+"$LAMP_ADD"+nl);
                        }
                        result=Regex.Replace(result,@"(?m)^([ \t]*\$LIGHTS_ADD)",m=>lamps.ToString()+m.Value);
                    }else if(kind=="MESH"&&draft.Kind==RoadContentKind.Barriers){
                        string distance="$DISTANCE "+RoadText.Number(prepared.Data["dimensions"]!["length_m"]!.Deserialize<double>());
                        result=Regex.IsMatch(result,@"(?m)^[ \t]*\$DISTANCE\b")?Regex.Replace(result,@"(?m)^[ \t]*\$DISTANCE[^\r\n]*",distance):result.Replace("$MESH_ADD",distance+nl+"$MESH_ADD");
                    }
                    return result;
                });
                string stagedIni=Path.Combine(staged,Path.GetFileName(ini)),candidate=stagedIni+".candidate.bak";
                File.Delete(stagedIni);File.WriteAllText(candidate,updated,new UTF8Encoding(false));
                DefinitionSave.Validate(config,candidate,Path.Combine(runtime,"vfx/infrastructure"),media,staging);
                File.Move(candidate,stagedIni);changes.Add(new(folder,staged,before));
            }
        }
        return changes;
    }
}
