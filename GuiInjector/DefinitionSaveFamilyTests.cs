using System.Globalization;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static partial class DefinitionSaveTests
{
    private static readonly (string Family,string Id)[] OtherSamples=[
        ("foot_bridges","pedestrianpilliers_concrete"),("foot_bridges","pedestrianpilliers_steel"),
        ("rails","rail_concrete"),("rail_bridges","rail_bridge"),
        ("electricity","eletric_low1"),("electricity","eletric_ulow1"),
        ("electricity","eletric_high1"),("electricity","eletric_uhigh1"),
        ("heating","heating_pipe_small"),("heating","heating_pipe_small_underground"),
        ("pipes","waterpipe_1"),("pipes","sewagepipe_1"),("fences","fence_prefab")];

    private static void TestOtherFamilies(string root,string runtime,string output,bool footBridgesOnly=false)
    {
        byte[] imported=DefinitionIcon.Prepare(File.ReadAllBytes(InfrastructureDefinitions.Read(root,footBridgesOnly?"foot_bridges":"rails").First().Icon));
        foreach(var (family,id) in OtherSamples.Where(s=>!footBridgesOnly||s.Family=="foot_bridges")) {
            var source=InfrastructureDefinitions.Read(root,family).Single(d=>RoadText.Get(d.Original,"INTERNAL_NAME")==id);
            string folder=Path.GetDirectoryName(source.Path)!;
            DefinitionDraft Open()=>new(root,family,InfrastructureDefinitions.Parse(source.Path,File.ReadAllText(source.Path),family)!);
            string scalar=family switch {"foot_bridges"=>"MAX_WALKING_SPEED","rails" or "rail_bridges"=>"MAX_SPEED","electricity"=>"CAPACITY_MW","heating"=>"CAPACITY","pipes"=>"EFFECTIVE_RADIUS",_=>"VERTICAL_OFFSET"};
            var draft=Open();string original=source.Original;
            string changed=family=="fences"?"-0.1":(double.Parse(draft.Get(scalar)!,CultureInfo.InvariantCulture)*1.1).ToString("0.####",CultureInfo.InvariantCulture);
            Check(!draft.OtherDefinitions().Any(),"Definition shares a folder: "+id);
            File.WriteAllText(Path.Combine(folder,"notes.txt"),"keep");File.WriteAllText(Path.Combine(folder,"original.bak"),"keep");
            File.WriteAllBytes(Path.Combine(folder,"unused.dds"),[1]);
            draft.Text=InfrastructureEdit.Set(draft.Text,"NAME_STR","\"Edited "+id+"\"");draft.Set(scalar,changed);draft.Set("COST_BUILD_MODIFY","1.2");draft.BareIcon=imported;
            var originalModels=new Dictionary<string,(string Name,(double Width,double Height,double Length) Size)>();
            if(family=="rail_bridges") {
                foreach(string key in new[]{"PRIMARY_MODEL","SECONDARY_MODEL","PILLAR_MODEL"}) {
                    string name=draft.Get(key)!;originalModels.Add(key,(name,NmfDimensions.Parse(File.ReadAllBytes(Path.Combine(folder,name)))));
                }
                draft.ResizeBridge(originalModels["PRIMARY_MODEL"].Size.Width*1.25);
            }
            string result=draft.Save();Check(result==source.Path,"Non-road Save did not replace live INI: "+id);
            var reopened=Open();Check(!reopened.Dirty&&reopened.Get(scalar)==changed&&reopened.Get("COST_BUILD_MODIFY")=="1.2","Saved values/clean reopen: "+id);
            string expectedCosts=ElectricityConstruction.UsesPylon(draft)?draft.PreviewText():original;
            Check(InfrastructureDefinitions.Directives(expectedCosts).Where(d=>d.Key=="$COST_RESOURCE").SequenceEqual(InfrastructureDefinitions.Directives(reopened.Text).Where(d=>d.Key=="$COST_RESOURCE")),"Saved resource coefficients differ from expected: "+id);
            Check(!File.Exists(Path.Combine(folder,"unused.dds"))&&File.ReadAllText(Path.Combine(folder,"notes.txt"))=="keep"&&File.ReadAllText(Path.Combine(folder,"original.bak"))=="keep","Cleanup/notes/backups: "+id);
            Check(File.ReadAllBytes(Path.Combine(folder,reopened.BasicIconName)).SequenceEqual(imported),"Bare icon not saved: "+id);
            Check(File.ReadAllBytes(Path.Combine(folder,reopened.Get("ICON")!)).SequenceEqual(imported),"Imported icon not saved: "+id);
            Check(reopened.Get("ICON")=="icon.png","Canonical icon name: "+id);
            foreach(var (key,(name,size)) in originalModels) {
                Check(reopened.Get(key)==name,"Bridge model renamed: "+key);
                var current=NmfDimensions.Parse(File.ReadAllBytes(Path.Combine(folder,name)));
                Check(Math.Abs(current.Width-size.Width*1.25)<0.001&&Math.Abs(current.Height-size.Height)<0.001&&Math.Abs(current.Length-size.Length)<0.001,"Bridge part not scaled with common factor: "+key);
            }
            reopened.Text=InfrastructureEdit.Set(reopened.Text,"NAME_STR","\"Second edit "+id+"\"");reopened.Save();
            Check(File.ReadAllBytes(Path.Combine(folder,reopened.BasicIconName)).SequenceEqual(imported),"Cleanup lost editing base on second Save: "+id);
            void Reject(Action<DefinitionDraft> change,string label,bool locked=false) {
                var invalid=Open();change(invalid);var snapshot=Hashes(folder);bool failed=false;
                FileStream? held=locked?new FileStream(source.Path,FileMode.Open,FileAccess.Read,FileShare.Read):null;
                try {invalid.Save();}catch(IOException e){failed=true;File.WriteAllText(Path.Combine(output,id+"-"+label+".txt"),e.ToString());}finally{held?.Dispose();}
                Check(failed,"Accepted "+label+": "+id);Check(Equal(snapshot,Hashes(folder)),"Failed save modified files: "+id+" "+label);
            }
            Reject(d=>d.Set(scalar,"invalid"),"invalid-value");
            Reject(d=>d.Set("ICON","missing-icon.png"),"missing-icon");
            Reject(d=>{d.Text=InfrastructureEdit.Set(d.Text,"NAME_STR","\"Must roll back\"");d.LayoutAssets["replacement.png"]=imported;d.Set("ICON","replacement.png");},"locked-ini-rollback",true);
            if(family is "rails" or "rail_bridges") {
                var electric=Open();electric.Electrify(true);electric.Save();
                var saved=Open();Check(saved.Get("POWER_MODE")=="OVERHEAD"&&saved.Flag("SUBCATEGORY_")=="SUBCATEGORY_ELECTRIC"&&saved.Text.Contains("$PHASE SOVIET_CONSTRUCTION_WIRE_LAYING"),"Electric state/phase not saved: "+id);
                Check(File.ReadAllBytes(Path.Combine(folder,"icon.png")).SequenceEqual(DefinitionIcon.Overlay(imported,File.ReadAllBytes(Path.Combine(runtime,"vfx/infrastructure/icon_overlays/electric.png")))) ,"Electric overlay not composed: "+id);
                saved.Electrify(false);saved.Save();Check(File.ReadAllBytes(Path.Combine(folder,"icon.png")).SequenceEqual(imported),"Bare icon not restored: "+id);
                Reject(d=>d.Set("RAIL_CLASS","NARROW_GAUGE"),"missing-class-phase");
            }
            string other=Path.Combine(folder,"second-definition.ini");
            try {
                File.WriteAllText(other,File.ReadAllText(source.Path));
                Reject(d=>d.Set(scalar,changed),"multiple-definitions-in-folder");
            }finally{File.Delete(other);}
            if(family=="fences")Reject(d=>d.Set("MINIMUM_RADIUS","20"),"invalid-radius-order");
            Console.WriteLine("PASS "+family+"/"+id+": parser/live Save, cost token, icon/base retention, cleanup, single-definition folder enforcement, invalid-save rejection and rollback.");
        }
    }
}
