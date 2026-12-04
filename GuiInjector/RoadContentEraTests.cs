using System.Text.Json.Nodes;
namespace WorldOverhaul.Injector;
internal static class RoadContentEraTests
{
    internal static void Run(string output,string runtime)
    {
        if(Directory.Exists(output))throw new IOException("Use a fresh era-test output folder.");
        string target=Path.Combine(output,"WorldOverhaul"),source=Path.Combine(runtime,"vfx/infrastructure/content/lights"),destination=Path.Combine(target,"vfx/infrastructure/content/lights");
        Directory.CreateDirectory(destination);
        foreach(string file in Directory.EnumerateFiles(source,"*",SearchOption.AllDirectories)){string to=Path.Combine(destination,Path.GetRelativePath(source,file));Directory.CreateDirectory(Path.GetDirectoryName(to)!);File.Copy(file,to);}
        void Check(bool value,string message){if(!value)throw new Exception("Light eras: "+message);}
        var library=new RoadContentLibrary(target);var entries=library.Load(RoadContentKind.Lights);
        Check(entries.Count>0,"current catalogue load");
        foreach(var entry in entries){var d=library.Edit(entry);Check(d.Eras.Count==4,"all eras "+entry.Id);foreach(var era in RoadContentDraft.EraNames){d.SelectedEra=era;Check(File.Exists(d.ModelPath)&&File.Exists(d.MaterialPath)&&(d.PreviewPath.Length==0||File.Exists(d.PreviewPath)),"era assets "+entry.Id+" "+era);Check(library.MaterialText(d).Contains("$SUBMATERIAL"),"era JSON material");}}
        var airport=library.Edit(entries.Single(e=>e.Id=="airport_light"));airport.SelectedEra="old";airport.ActiveData["future_era_metadata"]="airport";
        var airportSaved=library.Save(airport);Check(airportSaved.Data["era"]!["old"]!["lamps"]!.AsArray().Count==0&&airportSaved.Data["era"]!["old"]!["preview"]==null,"airport optional preview/empty lamps");
        var selected=entries.First(e=>e.Id=="side");var original=(JsonObject)selected.Data.DeepClone();
        var draft=library.Edit(selected);draft.Data["name"]="Renamed light";draft.Data["future_metadata"]=123;
        var saved=library.Save(draft);
        Check(saved.Data["era"]!.ToJsonString()==original["era"]!.ToJsonString(),"rename changed era metadata");
        Check(saved.Data["construction_phases"]!.ToJsonString()==original["construction_phases"]!.ToJsonString(),"construction changed");
        draft=library.Edit(saved);draft.SelectedEra="old";draft.ActiveData["lamps"]![0]!["offset_x"]=2.125;draft.ActiveData["future_era_metadata"]="keep";
        saved=library.Save(draft);
        Check(saved.Data["era"]!["old"]!["lamps"]![0]!["offset_x"]!.GetValue<double>()==2.125,"old point save");
        foreach(string era in new[]{"default","mid","late"})Check(saved.Data["era"]![era]!.ToJsonString()==original["era"]![era]!.ToJsonString(),"untouched era "+era);
        Check(saved.Data["era"]!["old"]!["future_era_metadata"]!.GetValue<string>()=="keep","unknown era field");
        var copy=library.CopyDraft(saved);copy.Data["name"]="Era copy";var copied=library.Save(copy);
        Check(copied.IsCustom&&copied.Id!=saved.Id,"copy identity");Check(copied.Data["model"]==null&&copied.Data["lamps"]==null,"copy flat fields");
        foreach(string role in new[]{"model","material","preview"})Check(RoadContentDraft.EraNames.Select(e=>copied.Data["era"]![e]![role]!.GetValue<string>()).Distinct().Count()==4,"distinct copied "+role);
        foreach(string era in RoadContentDraft.EraNames){var e=copied.Data["era"]![era]!;foreach(string role in new[]{"model","material","preview"})Check(File.Exists(Path.Combine(copied.Folder,e[role]!.GetValue<string>())),"copied physical "+role);}
        var blank=library.NewDraft(RoadContentKind.Lights);blank.Data["name"]="Blank era group";var template=library.Edit(saved);blank.ModelPath=template.ModelPath;blank.MaterialPath=template.MaterialPath;blank.PreviewPath=template.PreviewPath;
        var added=library.Save(blank);Check(added.Data["era"]!.AsObject().Count==4&&added.Data["model"]==null,"new group schema");
        var stale=library.Edit(saved);File.AppendAllText(Path.Combine(destination,"lights.json")," ");bool rejected=false;try{library.Save(stale);}catch(IOException){rejected=true;}Check(rejected,"external conflict");
        foreach(string type in new[]{"tram","trolley"}){rejected=false;try{library.NewDraft(RoadContentKind.Barriers,type);}catch(ArgumentException){rejected=true;}Check(rejected,"relocated prop type "+type);}
        Console.WriteLine("Light era catalogue checks passed: "+entries.Count+" groups, four eras, edit/copy/new/preservation/conflicts.");
    }
}
