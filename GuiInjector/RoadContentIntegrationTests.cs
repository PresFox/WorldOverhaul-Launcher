using System.Text.Json.Nodes;
namespace WorldOverhaul.Injector;
internal static partial class DefinitionSaveTests
{
    private static void TestRoadContentLibrarySave(string root,string runtime,string sourceRuntime)
    {
        string media=Path.Combine(Path.GetDirectoryName(runtime)!,"media_soviet"),sourceMedia=Path.Combine(Path.GetDirectoryName(sourceRuntime)!,"media_soviet");
        foreach(string name in new[]{"paths/lampa.dds","buildings/blankspecular.dds","buildings/blankbump.dds"}){string to=Path.Combine(media,name);Directory.CreateDirectory(Path.GetDirectoryName(to)!);File.Copy(Path.Combine(sourceMedia,name),to,true);}
        var assets=new RoadContentLibrary(runtime);
        RoadContentEntry Clone(RoadContentKind kind,string nativeId,string id){var old=assets.Edit(assets.Load(kind).First(e=>e.Id==nativeId));var d=assets.NewDraft(kind);d.Data=(JsonObject)old.Data.DeepClone();d.Data["id"]=id;d.Data["name"]=id;d.ModelPath=old.ModelPath;d.MaterialPath=old.MaterialPath;d.PreviewPath=old.PreviewPath;return assets.Save(d);}
        var light=Clone(RoadContentKind.Lights,"side","test_library_light");
        var barrier=Clone(RoadContentKind.Barriers,"jersey_barrier","test_library_barrier");
        var markings=new RoadMarkingLibrary(runtime);var marking=markings.NewDraft();marking.Id="test_library_line";marking.Name="Library line";marking.Style="DASHED";marking.Width=.23;marking.StripeLength=1.5;marking.GapLength=2;markings.Save(marking);
        var catalogue=new RoadCatalogue(runtime);
        foreach(string family in new[]{"roads","footpaths","road_bridges"}){
            var definition=InfrastructureDefinitions.Read(root,family).First();var draft=new DefinitionDraft(root,family,definition);var layout=new RoadLayoutDraft(draft,catalogue);draft.Layout=layout;
            layout.SelectLight("LEFT",catalogue.Lights.Single(l=>l.Id==light.Id));
            if(family!="footpaths"){
                layout.OutsideMarkingId=marking.Id;layout.Outside=marking.ColourName;layout.OutsideStyle="dashed";
                layout.Lanes.Add(new RoadLane{Width=1,Surface="grass_shoulder",Direction="BOTH",Barrier=barrier.Id});
            }
            if(layout.Bridge)layout.BridgeWidth=Math.Max(layout.BridgeWidth,layout.RequiredBridgeWidth);layout.Apply();draft.Save();
            string ini=File.ReadAllText(definition.Path);string folder=Path.GetDirectoryName(definition.Path)!;
            Check(ini.Contains(light.Id+".nmf")&&File.Exists(Path.Combine(folder,light.Id+".nmf")),"custom light not exported");
            if(family!="footpaths")Check(ini.Contains("$ADD_LINES CUSTOM_TEST_LIBRARY_LINE")&&ini.Contains(barrier.Id+".nmf"),"custom marking/barrier not exported");
            var reopened=new RoadLayoutDraft(new DefinitionDraft(root,family,InfrastructureDefinitions.Read(root,family).First()),catalogue);
            Check(reopened.LightPreset(reopened.Lights.First(l=>l.Position=="LEFT"))?.Id==light.Id,"light did not reopen as custom preset");
            if(family!="footpaths")Check(reopened.OutsideMarkingId==marking.Id,"marking identity lost on reopen");
            if(family!="footpaths")foreach(var pole in catalogue.Props.Where(p=>p.Type is "tram" or "trolley")) {
                var poleDraft=new DefinitionDraft(root,family,InfrastructureDefinitions.Read(root,family).First());
                var poleLayout=new RoadLayoutDraft(poleDraft,catalogue);poleDraft.Layout=poleLayout;
                var lane=poleLayout.Lanes.First(l=>l.VehicleLane);lane.SetSpecial(pole.Type);poleLayout.SelectPole(lane,pole.Id);lane.PolePosition="RIGHT";lane.PoleRotation=180;
                poleLayout.Apply();poleDraft.Save();
                var saved=new RoadLayoutDraft(new DefinitionDraft(root,family,InfrastructureDefinitions.Read(root,family).First()),catalogue);
                Check(saved.Lanes.Any(l=>l.Pole==pole.Id&&l.PolePosition=="RIGHT"&&l.PoleRotation==180),"pole identity lost: "+pole.Id);
                Check(File.Exists(Path.Combine(folder,Path.GetFileName(pole.Model))),"pole model not copied: "+pole.Id);
                Console.WriteLine("PASS "+family+": "+pole.Id+" saved through launcher parser and reopened.");
            }
            Console.WriteLine("PASS "+family+": new library assets exported through launcher parser, copied dependencies and reopened correctly.");
        }
    }
}
