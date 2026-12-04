using System.Text.Json.Nodes;
using System.Security.Cryptography;

namespace WorldOverhaul.Injector;

internal static partial class RoadContentLibraryTests
{
    // Isolated integration coverage, run only through the explicitly requested library tests.
    private static void DefinitionUpdates(RoadContentLibrary library,string runtime,string installed)
    {
        void Check(bool ok,string message){if(!ok)throw new Exception("Road content propagation: "+message);}
        string config=Path.Combine(runtime,"config/infrastructure");
        foreach(string relative in new[]{"_profiles","rails/profiles"}){
            string source=Path.Combine(installed,"config/infrastructure",relative);
            if(Directory.Exists(source))Copy(source,Path.Combine(config,relative));
        }
        var light=library.Load(RoadContentKind.Lights).Single(e=>e.Id=="side");
        var prop=library.Load(RoadContentKind.Barriers).First(e=>e.Data["type"]!.GetValue<string>()=="barrier");
        string Value(RoadContentEntry e,string key)=>e.Data[key]!.GetValue<string>();
        var definitions=new List<string>();
        foreach(string tier in new[]{"native","custom"}){
            string folder=Path.Combine(config,"roads",tier,"propagation_fixture");
            Copy(Path.Combine(installed,"config/infrastructure/roads/native/road_onelane"),folder);
            foreach(var entry in new[]{light,prop})foreach(string file in Directory.EnumerateFiles(entry.Folder))
                if(Path.GetExtension(file) is ".nmf" or ".mtl" or ".dds")File.Copy(file,Path.Combine(folder,Path.GetFileName(file)),true);
            string ini=Path.Combine(folder,"road_onelane.ini");
            string text=File.ReadAllText(ini);
            text=System.Text.RegularExpressions.Regex.Replace(text,@"(?m)^\$INTERNAL_NAME[^\r\n]*","$INTERNAL_NAME propagation_"+tier);
            if(tier=="custom")text=System.Text.RegularExpressions.Regex.Replace(text,@"(?m)^\$(?:MAINTYPE|SUBTYPE)[^\r\n]*","");
            text+="\n$LIGHTS\n$POSITION RIGHT\n$OFFSET 1.25\n$DISTANCE 27\n$MODEL "+Value(light,"model")+"\n$MATERIAL "+Value(light,"material")+"\n$LAMP\n$OFFSET_X 0\n$OFFSET_Y 8\n$OFFSET_Z 0\n$RADIUS 4\n$LAMP_ADD\n$LIGHTS_ADD\n";
            text+="$MESH\n$POSITION CENTER\n$OFFSET -2\n$ROTATION 180\n$DISTANCE 99\n$MODEL "+Value(prop,"model")+"\n$MATERIAL "+Value(prop,"material")+"\n$MESH_ADD\n";
            File.WriteAllText(ini,text);definitions.Add(ini);
        }
        var edit=library.Edit(light);edit.Data["lamps"]![0]!["radius"]=7.25;
        light=library.Save(edit,true);
        foreach(string ini in definitions){string text=File.ReadAllText(ini);Check(text.Contains("$RADIUS 7.25"),"lamp settings were not propagated");Check(text.Contains("$POSITION RIGHT")&&text.Contains("$DISTANCE 27")&&text.Contains("$OFFSET 1.25"),"light placement changed");}
        prop=library.Save(library.Edit(prop),true);
        foreach(string ini in definitions){string text=File.ReadAllText(ini);Check(!text.Contains("$DISTANCE 99"),"barrier spacing did not follow model length");Check(text.Contains("$ROTATION 180")&&text.Contains("$OFFSET -2"),"prop placement changed");}
        // A second edit must support texture filenames already present from the first export.
        edit=library.Edit(light);edit.Data["lamps"]![0]!["radius"]=8.5;light=library.Save(edit,true);
        Check(definitions.All(ini=>File.ReadAllText(ini).Contains("$RADIUS 8.5")),"repeat save missed existing copies");
        Dictionary<string,string> Hashes()=>Directory.EnumerateFiles(runtime,"*",SearchOption.AllDirectories)
            .Where(p=>p.StartsWith(config,StringComparison.OrdinalIgnoreCase)||p.StartsWith(Path.Combine(runtime,"vfx"),StringComparison.OrdinalIgnoreCase))
            .ToDictionary(p=>p,p=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))));
        string invalid=definitions[1];File.WriteAllText(invalid,System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(invalid),@"(?m)^\$ICON[^\r\n]*","$ICON missing-propagation-fixture.png"));
        var before=Hashes();edit=library.Edit(light);edit.Data["lamps"]![0]!["radius"]=9;
        bool rejected=false;try{library.Save(edit,true);}catch(IOException){rejected=true;}
        Check(rejected,"invalid affected definition was accepted");var after=Hashes();
        Check(before.Count==after.Count&&before.All(p=>after.GetValueOrDefault(p.Key)==p.Value),"failed validation partially published the update");
    }
}
