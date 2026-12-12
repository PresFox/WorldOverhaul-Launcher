using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;

namespace WorldOverhaul.Injector;

internal static partial class RoadLayoutTests
{
    private static void RunDividerChanges(string output)
    {
        string game=Path.Combine(output,"divider-editor"),runtime=Fixture(game);
        string folder=Path.Combine(runtime,"vfx/infrastructure/content/props/test");Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder,"test.nmf"),Mesh(.6f));File.WriteAllText(Path.Combine(folder,"test.mtl"),"$END\n");File.WriteAllBytes(Path.Combine(folder,"preview.png"),Png(SKColors.Red));
        AddFixtureProp(runtime,folder,new {id="test",name="Test barrier",type="barrier",source="Test",model="test.nmf",material="test.mtl",preview="preview.png",preview_top="preview.png",dimensions=new{width_m=.6,length_m=5,height_m=1}});
        var cat=new RoadCatalogue(runtime);
        var original=Draft(runtime,"roads",Lane(4.6,true,false,"A_TO_B")+Lane(1,false,false)+Lane(4.6,true,false,"B_TO_A")+Lane(4.6,true,false,"B_TO_A"));
        File.AppendAllText(original.Source.Path,"$MAX_WALKING_SPEED 87.5\n");
        var source=InfrastructureDefinitions.Parse(original.Source.Path,File.ReadAllText(original.Source.Path),"roads")!;
        var draft=new DefinitionDraft(original.Root,"roads",source);var layout=new RoadLayoutDraft(draft,cat);draft.Layout=layout;
        var divider=layout.Lanes[1];divider.Barrier="test";divider.Junctions=true;layout.PedestrianCrossings=true;layout.Apply();
        string block=Regex.Matches(draft.Text,@"(?ms)^\$MESH\n.*?^\$MESH_ADD\n").Cast<Match>().Single(m=>m.Value.Contains("$MODEL test.nmf")).Value;
        Check(block.Contains("$OFFSET -2.3\n")&&block.Contains("$DISTANCE 5\n")&&block.Contains("$ROTATION 0\n"),"off-centre barrier placement/spacing");
        Check(layout.Crossing(divider)=="ALL"&&draft.Text.Contains("$MODEL barrier.nmf"),"barrier changed crossings or removed unrelated mesh");
        string before=draft.Text;layout.Apply();Check(before==draft.Text,"barrier duplicated on repeated apply");
        using var renderer=new RoadLayoutRenderer();byte[] withBarrier=renderer.Preview(layout),icon=renderer.Icon(layout);
        divider.Barrier="";layout.Apply();Check(!draft.Text.Contains("$MODEL test.nmf")&&!withBarrier.SequenceEqual(renderer.Preview(layout))&&!icon.SequenceEqual(renderer.Icon(layout)),"barrier removal/preview/icon");
        divider.Barrier="test";layout.Lanes.Remove(divider);layout.Lanes.Add(divider);layout.Apply();Check(draft.Text.Contains("$OFFSET 6.9\n"),"barrier offset not updated after lane reorder");
        divider.Width=.2;layout.Apply();Reject(layout.ValidateSave,"barrier wider than divider");divider.Width=.6;layout.Apply();layout.ValidateSave();
        // Live saves keep catalogue asset names; review exports deliberately use
        // isolated names so they cannot replace assets used by the original INI.
        var reopened=new DefinitionDraft(original.Root,"roads",InfrastructureDefinitions.Parse(draft.Source.Path,draft.Text,"roads")!);var imported=new RoadLayoutDraft(reopened,cat);
        Check(imported.Lanes[^1].Barrier=="test"&&!imported.Changed,"barrier association lost on reopening");
        imported.Lanes[^1].Barrier="";imported.Apply();Check(!reopened.Text.Contains("$MODEL test.nmf")&&reopened.Text.Contains("$MODEL barrier.nmf"),"reopened barrier removal lost unrelated meshes");
        draft.SetFlag("CATEGORY_","CATEGORY_ROAD_ONEWAY_SMALL");layout.Apply();
        draft.SetFlag("CATEGORY_","CATEGORY_ROAD_TWOWAY_LARGE");layout.Lanes[0].Surface=cat.Surfaces[^1].Id;layout.Apply();
        Check(Regex.Matches(draft.Text,@"(?m)^\$CATEGORY_").Count==1&&draft.Text.Contains("$CATEGORY_ROAD_TWOWAY_LARGE"),"category replay retained stale flags");
        Check(DefinitionDraft.WithFlag("$CATEGORY_A\n$CATEGORY_B\n","CATEGORY_","CATEGORY_C")=="$CATEGORY_C\n","duplicate classification cleanup");
        layout.Lanes[0].Special=layout.Lanes[1].Special="tram";layout.SetLight("LEFT",true);layout.SetLight("RIGHT",true);
        var steel=layout.Recipe().Where(p=>p.Token=="SOVIET_CONSTRUCTION_STEEL_LAYING").ToArray();
        Check(steel.Length==1&&steel[0].Cost["workers"]==8,"two tram lanes did not consolidate steel or shared footing costs");
        InjectorConfiguration.LoadOrCreate(runtime).SaveUiMode(LauncherMode.ContentCreator);
        var window=new MainWindow(game){ReviewDefinitionExports=true};window.Show();
        try {
            var uiDraft=new DefinitionDraft(original.Root,"roads",source);
            _=window.EditInfrastructure(original.Root,"roads",source,uiDraft);Dispatcher.UIThread.RunJobs();
            T Find<T>(string name) where T:Control=>RoadEditorWindowTests.EditorHost(window).GetVisualDescendants().OfType<T>().Single(c=>c.Name==name);
            Check(!Find<TextBox>("MAX_WALKING_SPEED").IsEffectivelyVisible,"walking speed visible without pedestrians");
            Find<CheckBox>("LanePedestrians0").IsChecked=true;Dispatcher.UIThread.RunJobs();Check(Find<TextBox>("MAX_WALKING_SPEED").IsEffectivelyVisible,"walking speed not restored");
            Find<TextBox>("MAX_WALKING_SPEED").Text="93";Dispatcher.UIThread.RunJobs();Find<CheckBox>("LanePedestrians0").IsChecked=false;Dispatcher.UIThread.RunJobs();
            Check(!Find<TextBox>("MAX_WALKING_SPEED").IsEffectivelyVisible&&uiDraft.Get("MAX_WALKING_SPEED")=="93","hidden walking speed lost edited value");
            Find<ComboBox>("LaneBarrier1").SelectedIndex=1;Dispatcher.UIThread.RunJobs();Check(uiDraft.Text.Contains("$MODEL test.nmf"),"barrier selector not connected");
            string uiSave=uiDraft.SaveReview();Check(File.ReadAllText(uiSave).Contains("$MAX_WALKING_SPEED 93"),"hidden walking speed omitted from export");
            RoadEditorWindowTests.EditorHost(window).Close();Dispatcher.UIThread.RunJobs();
            RoadEditorWindowTests.OwnedWindows(window).Single(w=>w.Title=="Unsaved changes").GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Discard changes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
            window.Navigate("infra_roads");Dispatcher.UIThread.RunJobs();
            RoadEditorWindowTests.EditorHost(window).GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Create new").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
            var modal=window.OwnedWindows.Single();modal.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex=0;
            modal.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Create copy").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var deadline=DateTime.UtcNow.AddSeconds(15);
            while(DateTime.UtcNow<deadline&&!RoadEditorWindowTests.EditorHost(window).GetVisualDescendants().OfType<TextBox>().Any(t=>t.Name=="DefinitionName")){Thread.Sleep(10);Dispatcher.UIThread.RunJobs();}
            Check(Find<TextBox>("DefinitionName").Text?.Contains("Copy")==true,"new road copy did not open the editor");
        } finally {window.Close();}
        Console.WriteLine("PASS: divider barrier offset/spacing/reorder/removal/reopen, preview/icons, independent crossings, category replacement, merged tram steel, hidden walking-speed export and road copy opens editor.");
    }
}
