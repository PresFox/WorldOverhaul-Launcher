using System.Text.Json.Nodes;
namespace WorldOverhaul.Injector;
internal static partial class RoadContentLibraryTests
{
    internal static void Run(string output,string runtime)
    {
        if(Directory.Exists(output))throw new IOException("Use a fresh test output folder.");
        Directory.CreateDirectory(output);string target=Path.Combine(output,"WorldOverhaul");
        string source=Path.Combine(runtime,"vfx/infrastructure/content"),catalogue=Path.Combine(target,"vfx/infrastructure/content");
        Directory.CreateDirectory(catalogue);
        Copy(Path.Combine(source,"lights"),Path.Combine(catalogue,"lights"));
        string propFolder="props";
        Copy(Path.Combine(source,propFolder),Path.Combine(catalogue,propFolder));
        // Native material refs resolve from this isolated fixture's native media root.
        string media=Path.Combine(Path.GetDirectoryName(runtime)!,"media_soviet");
        foreach(string name in new[]{"paths/lampa.dds","paths/lampa_old.dds","paths/lampa_old_s.dds","buildings/blankspecular.dds","buildings/blankbump.dds"}){
            string file=Path.Combine(output,"media_soviet",name);Directory.CreateDirectory(Path.GetDirectoryName(file)!);File.Copy(Path.Combine(media,name),file);
        }
        var library=new RoadContentLibrary(target);
        void Check(bool ok,string why){if(!ok)throw new Exception("Road content library: "+why);}
        foreach(var kind in new[]{RoadContentKind.Lights,RoadContentKind.Barriers}) {
            var entries=library.Load(kind);Check(entries.Count>0,"load "+kind);
            var native=kind==RoadContentKind.Lights?entries.Single(e=>e.Id=="side"):entries.First(e=>!e.IsCustom);
            // The generated file must never override the authoritative JSON material.
            string nativeMtl=Path.Combine(native.Folder,native.Data["material"]!.GetValue<string>());
            File.WriteAllText(nativeMtl,"$END\n");
            var draft=library.Edit(native);
            Check(library.MaterialText(draft).Contains("$SUBMATERIAL"),"JSON material authority");
            Check(library.Validate(draft)==null,"native validation: "+library.Validate(draft));
            draft.Data["name"]=native.Name+" test";draft.Data["source"]="Test source";draft.Data["unknown_test_metadata"]=42;
            var saved=library.Save(draft);
            Check(CatalogueMaterial.Read(saved.Data)==File.ReadAllText(Path.Combine(saved.Folder,saved.Data["material"]!.GetValue<string>())),"generated material equals authoritative JSON");
            if(kind==RoadContentKind.Lights)Check(File.ReadAllText(Path.Combine(saved.Folder,saved.Data["material"]!.GetValue<string>())).Contains("$TEXTURE_NOMIP_MTL 0"),"NOMIP semantics preserved");
            Check(!saved.IsCustom&&JsonNode.DeepEquals(saved.Data["source"],native.Data["source"]),"a draft cannot change a native item's provenance");
            Check(saved.Data["unknown_test_metadata"]!.GetValue<int>()==42,"metadata preservation");
            bool rejected=false;try{library.Remove(saved);}catch(IOException){rejected=true;}Check(rejected,"native removal protected");
            var copy=library.NewDraft(kind);copy.Data=(JsonObject)saved.Data.DeepClone();copy.Data["id"]="test_custom_"+kind.ToString().ToLowerInvariant();copy.Data["name"]="Test custom";
            copy.ModelPath=Path.Combine(saved.Folder,saved.Data["model"]!.GetValue<string>());copy.MaterialPath=Path.Combine(saved.Folder,saved.Data["material"]!.GetValue<string>());copy.PreviewPath=saved.PreviewPath;
            var custom=library.Save(copy);Check(custom.IsCustom,"custom flag");
            if(kind==RoadContentKind.Barriers)Check(File.ReadAllBytes(Path.Combine(custom.Folder,custom.Data["preview_top"]!.GetValue<string>())).SequenceEqual(File.ReadAllBytes(Path.Combine(saved.Folder,saved.Data["preview_top"]!.GetValue<string>()))),"top preview copied");
            Check(custom.Data["dimensions"] is JsonObject&&!custom.Data.ContainsKey("width_m")&&!custom.Data.ContainsKey("length_m"),"nested dimensions written");
            if(kind==RoadContentKind.Lights)Check(new[]{"positions","offset","spacing","derived_from"}.All(k=>!custom.Data.ContainsKey(k)),"road-specific catalogue fields omitted");
            Check(System.Text.RegularExpressions.Regex.IsMatch(custom.Id,@"^test_custom_\d{3}$"),"name-derived identifier with three digits");
            var stableEdit=library.Edit(custom);stableEdit.Data["name"]="Renamed";var renamed=library.Save(stableEdit);Check(renamed.Id==custom.Id,"existing identifier changed after rename");custom=renamed;
            string optional=Path.Combine(output,"optional-"+kind+".mtl");
            string originalMaterial=File.ReadAllText(copy.MaterialPath);
            string diffuseOnly=System.Text.RegularExpressions.Regex.Replace(originalMaterial,@"(?m)^\s*\$TEXTURE[^\r\n]*\s+[12]\s+[^\r\n]+","");
            // Keep relative references meaningful in the isolated material fixture.
            foreach(string texture in saved.Data["textures"]!.AsArray().Select(n=>n!.GetValue<string>()))File.Copy(Path.Combine(saved.Folder,texture),Path.Combine(output,texture),true);
            File.WriteAllText(optional,diffuseOnly);library.ValidateMaterial(optional);
            var withBlanks=library.CopyDraft(custom);withBlanks.MaterialPath=optional;var filled=library.Save(withBlanks);
            string filledMaterial=File.ReadAllText(Path.Combine(filled.Folder,filled.Data["material"]!.GetValue<string>()));
            Check(filledMaterial.Contains("$TEXTURE_MTL 1 ")&&filledMaterial.Contains("$TEXTURE_MTL 2 "),"optional texture slots not filled");
            Check(File.ReadAllText(optional)==diffuseOnly,"source material modified");
            string missing=Path.Combine(output,"missing-diffuse-"+kind+".mtl");File.WriteAllText(missing,"$SUBMATERIAL test\n$TEXTURE_MTL 1 optional.dds\n$END\n");
            bool missingRejected=false;try{library.ValidateMaterial(missing);}catch(IOException){missingRejected=true;}Check(missingRejected,"missing diffuse accepted");
            if(kind==RoadContentKind.Barriers)Check(!File.Exists(Path.Combine(custom.Folder,"prop.json"))&&File.Exists(Path.Combine(catalogue,"props","props.json"))&&Path.GetFullPath(Path.GetDirectoryName(custom.Folder)!).Equals(Path.GetFullPath(Path.Combine(catalogue,"props")),StringComparison.OrdinalIgnoreCase),"new props saved only to central catalogue");
            var changed=library.Edit(custom);File.AppendAllText(Path.Combine(custom.Folder,"external.txt"),"outside edit");rejected=false;try{library.Save(changed);}catch(IOException){rejected=true;}Check(rejected,"external conflict");
            var invalid=library.Edit(custom);invalid.Data["id"]="../escape";Check(library.Validate(invalid)!=null,"traversal blocked");
            invalid=library.Edit(custom);invalid.ModelPath=invalid.PreviewPath;Check(library.Validate(invalid)!=null,"wrong model type");
            invalid=library.Edit(custom);string emptyMaterial=Path.Combine(output,"empty.mtl");File.WriteAllText(emptyMaterial,"$END\n");invalid.MaterialPath=emptyMaterial;Check(library.Validate(invalid)!=null,"missing material slots rejected");
            if(kind==RoadContentKind.Lights){invalid=library.Edit(custom);invalid.Data["lamps"]=new JsonArray();Check(library.Validate(invalid)!=null,"lamp required");}
            var oversized=library.Edit(custom);string badMaterial=Path.Combine(output,"invalid.mtl"),badTexture=Path.Combine(output,"oversized.dds");byte[] header=new byte[128];System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12),uint.MaxValue);System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16),uint.MaxValue);File.WriteAllBytes(badTexture,header);File.WriteAllText(badMaterial,System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(oversized.MaterialPath),@"(?m)^\$TEXTURE[^\r\n]+","$TEXTURE_MTL 0 oversized.dds"));oversized.MaterialPath=badMaterial;Check(library.Validate(oversized)!=null,"oversized DDS rejected before decode");
            library.Remove(custom);Check(!library.Load(kind).Any(e=>e.Id==custom.Id),"custom removed");
        }
        foreach(string type in new[]{"tram","trolley"}) {
            var entry=library.Load(RoadContentKind.Barriers).FirstOrDefault(e=>e.Data["type"]?.GetValue<string>()==type);
            if(entry==null)continue;
            var draft=library.Edit(entry);Check(library.Validate(draft)==null,"pole validation "+entry.Id+": "+library.Validate(draft));
            draft.Data["source"]="Pole test";var saved=library.Save(draft);
            Check(saved.Data["type"]!.GetValue<string>()==type&&saved.Data["dimensions"] is JsonObject,"pole type and dimensions roundtrip");
            Check(saved.Data["era"]?.GetValue<string>()==entry.Data["era"]?.GetValue<string>(),"pole metadata preservation");
            draft=library.Edit(saved);draft.Data["type"]="unsupported";Check(library.Validate(draft)!=null,"unsupported prop type rejected");
            draft=library.Edit(saved);draft.Data["source"]="";
            Check(library.Validate(draft)==null&&JsonNode.DeepEquals(library.Save(draft).Data["source"],entry.Data["source"]),"an empty draft source cannot erase the original supplier");
        }
        var other=library.CopyDraft(library.Load(RoadContentKind.Barriers).First());
        other.Data["type"]="other";other.Data["name"]="Other prop fixture";
        var otherSaved=library.Save(other);
        Check(library.Edit(otherSaved).Data["type"]!.GetValue<string>()=="other","other category save and reload");
        library.Remove(otherSaved);
        Check(library.NewDraft(RoadContentKind.Barriers,"other").Data["type"]!.GetValue<string>()=="other","new other prop");
        var typed=library.NewDraft(RoadContentKind.Barriers,"tram");
        Check(typed.Data["lane_token"]?.GetValue<string>()=="$LANE_SPECIAL_TRAM"&&typed.Data["construction_phases"] is JsonArray,"tram inline defaults");
        library.SetPropType(typed,"trolley");
        Check(typed.Data["lane_token"]?.GetValue<string>()=="$LANE_SPECIAL_TROLLEY","prop type changes lane defaults");
        library.SetPropType(typed,"other");
        Check(!typed.Data.ContainsKey("lane_token"),"other prop retains no pole lane token");
        // Central catalogue conflicts must protect both categories, including props.
        foreach(var kind in new[]{RoadContentKind.Lights,RoadContentKind.Barriers}){
            var edit=library.Edit(library.Load(kind).First());
            string category=kind==RoadContentKind.Lights?"lights":"props",file=Path.Combine(catalogue,category,category+".json");
            byte[] before=File.ReadAllBytes(file);File.AppendAllText(file," ");
            bool conflict=false;try{library.Save(edit);}catch(IOException){conflict=true;}
            Check(conflict,"central catalogue external conflict "+category);File.WriteAllBytes(file,before);
        }
        var defaults=library.NewDraft(RoadContentKind.Barriers);Check(defaults.Data["type"]!.GetValue<string>()=="barrier"&&defaults.Data["source"]!.GetValue<string>()=="Custom","new prop defaults");
        if(propFolder=="props") {
            string legacy=Path.Combine(catalogue,"barriers","duplicate");Directory.CreateDirectory(legacy);File.WriteAllText(Path.Combine(legacy,"barrier.json"),"invalid ignored legacy data");
            Check(library.Load(RoadContentKind.Barriers).Count>0,"merged catalogue takes precedence over legacy");
        }
        DefinitionUpdates(library,target,runtime);
        Console.WriteLine("PASS road content library: native/custom lights and typed props; source metadata; import validation; conflict protection; preserved metadata; protected removal.");
    }
    static void Copy(string source,string destination){Directory.CreateDirectory(destination);foreach(string file in Directory.EnumerateFiles(source))File.Copy(file,Path.Combine(destination,Path.GetFileName(file)));foreach(string dir in Directory.EnumerateDirectories(source))Copy(dir,Path.Combine(destination,Path.GetFileName(dir)));}
}

