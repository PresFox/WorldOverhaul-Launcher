using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static partial class DefinitionSaveTests
{
    private static void TestMatchingBridges(string root,string runtime,string output)
    {
        var catalogue=new RoadCatalogue(runtime);
        var source=InfrastructureDefinitions.Read(root,"roads").First();
        var road=MatchingBridge.Open(root,source.Path,catalogue);
        road.Lanes.Clear();
        road.Lanes.Add(new(){Width=2.3,Pedestrians=true,Direction="BOTH",Surface="sidewalk_lane"});
        road.Lanes.Add(new(){Width=4.6,Special="tram",Direction="A_TO_B",Surface="asphalt_lane"});
        road.Lanes.Add(new(){Width=4.6,Special="trolley",Vehicles=true,Pedestrians=true,Direction="B_TO_A",Surface="asphalt_lane"});
        road.PedestrianCrossings=false;road.SetLight("LEFT",true);road.SetLight("CENTER",true);road.Outside="yellow";road.LaneLines="white";
        road.Apply();road.Draft.Save();road=MatchingBridge.Open(root,source.Path,catalogue);
        var before=Hashes(Path.GetDirectoryName(source.Path)!);
        Check(!MatchingBridge.Exists(road),"unrelated bridge layout counted as matching");
        foreach(var type in catalogue.Bridges) {
            var draft=MatchingBridge.Draft(road,type,"Matching "+type.Name);
            Check(!Directory.Exists(Path.GetDirectoryName(draft.Source.Path)),"bridge draft wrote its folder before confirmation");
            if(type==catalogue.Bridges[0]) {
                string valid=draft.Text;draft.Text=System.Text.RegularExpressions.Regex.Replace(draft.Text,@"(?m)^\$WIDTH[^\r\n]*","$WIDTH invalid");
                bool rejected=false;try{DefinitionSave.Prepare(draft,road.Draft.Source).Commit();}catch(IOException){rejected=true;}
                Check(rejected&&!Directory.Exists(Path.GetDirectoryName(draft.Source.Path)),"rejected bridge was published");draft.Text=valid;
            }
            var prepared=DefinitionSave.Prepare(draft,road.Draft.Source);string path=prepared.Commit();
            var published=Hashes(Path.GetDirectoryName(path)!);bool conflict=false;
            try{prepared.Commit();}catch(IOException){conflict=true;}
            Check(conflict&&Equal(published,Hashes(Path.GetDirectoryName(path)!)),"existing bridge destination overwritten");
            var saved=new DefinitionDraft(root,"road_bridges",InfrastructureDefinitions.Parse(path,File.ReadAllText(path),"road_bridges")!);
            var bridge=new RoadLayoutDraft(saved,catalogue);
            Check(MatchingBridge.SameLayout(road,bridge),"created bridge does not match road: "+type.Name);
            double factor=road.RequiredBridgeWidth/type.Width;
            foreach(string key in new[]{"PRIMARY_MODEL","SECONDARY_MODEL","PILLAR_MODEL"}) {
                double width=NmfDimensions.Read(Path.Combine(Path.GetDirectoryName(path)!,saved.Get(key)!)).Width;
                Check(Math.Abs(width-NmfDimensions.Read(type.Models[key]).Width*factor)<0.0001,"bridge models use different width factors: "+type.Name);
            }
            Check(saved.Get("MAINTYPE")==null&&saved.Get("SUBTYPE")==null,"bridge copied native identity");
            Check(saved.Get("ICON")=="icon.png"&&File.Exists(Path.Combine(Path.GetDirectoryName(path)!,"icon.png")),"bridge icon missing");
            Check(bridge.Lights.Count==road.Lights.Count&&bridge.Outside==road.Outside&&bridge.LaneLines==road.LaneLines,"road appearance not copied to new bridge");
            Check(bridge.Lanes.Select(l=>l.Surface).SequenceEqual(road.Lanes.Select(l=>l.Surface)),"bridge surfaces changed");
            bridge.Lanes[0].Surface="different_surface";bridge.Outside="none";bridge.LaneLines="none";bridge.Lights.Clear();bridge.Lanes[0].Direction="A_TO_B";
            Check(MatchingBridge.SameLayout(road,bridge),"appearance or pedestrian direction participates in matching");
            bridge.Lanes[1].BridgePedestrianCrossing=!bridge.Lanes[1].BridgePedestrianCrossing;bridge.Lanes[0].Junctions=!bridge.Lanes[0].Junctions;bridge.Lanes[1].OtherCrossing.Add("TRAMS");
            Check(MatchingBridge.SameLayout(road,bridge),"crossing permissions participate in bridge matching");
            bridge.Lanes[0].Width+=0.1;Check(!MatchingBridge.SameLayout(road,bridge),"width change ignored");bridge.Lanes[0].Width-=0.1;
            bridge.Lanes[1].Direction="B_TO_A";Check(!MatchingBridge.SameLayout(road,bridge),"direction change ignored");bridge.Lanes[1].Direction="A_TO_B";
            bridge.Lanes[1].Vehicles=true;Check(!MatchingBridge.SameLayout(road,bridge),"trams-only / road-vehicle access ignored");bridge.Lanes[1].Vehicles=false;
            bridge.Lanes[1].Special="none";Check(!MatchingBridge.SameLayout(road,bridge),"tram support ignored");bridge.Lanes[1].Special="tram";
            bridge.Lanes.Reverse();Check(!MatchingBridge.SameLayout(road,bridge),"lane order ignored");
            Check(Equal(before,Hashes(Path.GetDirectoryName(source.Path)!)),"bridge creation changed source road");
            Console.WriteLine("PASS matching bridge: "+type.Name+", parser, all three scaled models, copied layout/lights, generated icon and private folder.");
        }
        Check(MatchingBridge.Exists(road),"saved matching bridges not found");
        Console.WriteLine("PASS bridge matching: ignores appearance, crossing permissions and pedestrian direction; distinguishes width/order/direction/travel access and tram/trolley capability; parser rejection publishes nothing.");
    }

    private static void ExerciseMatchingDialog(MainWindow owner,string output)
    {
        var dialog=RoadEditorWindowTests.OwnedWindows(owner).OfType<MatchingBridgeDialog>().Single();
        var choices=dialog.GetVisualDescendants().OfType<CheckBox>().Where(c=>c.Name?.StartsWith("BridgeType_")==true).ToArray();
        var create=dialog.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="CreateSelectedBridges");
        Check(choices.Length==9&&!create.IsEnabled,"bridge chooser defaults or catalogue incomplete");
        choices[0].IsChecked=true;choices[1].IsChecked=true;Dispatcher.UIThread.RunJobs();
        using(var capture=new RenderTargetBitmap(new PixelSize(610,600),new Vector(96,96))){capture.Render(dialog);capture.Save(Path.Combine(output,"matching-bridge-dialog.png"));}
        create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!create.IsEnabled,"bridge modal permits repeated creation while busy");
    }
}
