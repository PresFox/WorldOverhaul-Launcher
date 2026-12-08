using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using System.Text.Json.Nodes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class RoadContentUiTests
{
    internal static int Run(string[] args)
    {
        try {
            string source=Path.GetFullPath(Program.Argument(args,"--runtime-root")??throw new IOException("--runtime-root required"));
            string output=Path.GetFullPath(Program.Argument(args,"--output")??throw new IOException("--output required"));
            if(Path.Exists(output)||output.StartsWith(source,StringComparison.OrdinalIgnoreCase))throw new IOException("Use a fresh separate output folder.");
            string game=Path.Combine(output,"fixture"),runtime=Path.Combine(game,"WorldOverhaul");
            foreach(string group in new[]{"lights","barriers"})
                Copy(Path.Combine(source,"vfx/infrastructure/content",group),Path.Combine(runtime,"vfx/infrastructure/content",group));
            SelfTests.SuppressRemoteFeeds=SelfTests.SuppressSteamRefresh=true;
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
            var owner=new Window{Width=1200,Height=900};owner.Show();Pump();
            try {
                var library=new RoadContentLibrary(runtime);
                var lights=library.Load(RoadContentKind.Lights);
                var entry=lights.FirstOrDefault(e=>e.Data["internal_name"]?.GetValue<string>()=="moscow_single")
                    ??lights.First(e=>e.Data["era"]?["mid"]?["lamps"] is JsonArray lamps&&lamps.Count>0);
                Check(entry.Id==CatalogueIdentity.Reference(entry.Data),"numeric combined identity");
                var draft=library.Edit(entry);var editor=new RoadContentEditorDialog(library,draft,runtime);_=editor.ShowDialog<bool>(owner);Pump();
                Check(draft.SelectedEra=="mid"&&Find<Grid>(editor,"CatalogueAppearance").IsVisible&&!Find<Button>(editor,"SaveRoadContent").IsVisible,"opens on Mid appearance");
                foreach(string era in new[]{"Old","Mid","Late"})Check(Find<Button>(editor,"CatalogueEra"+era).IsEffectivelyVisible,era+" era available");
                Check(!editor.GetVisualDescendants().OfType<Button>().Any(b=>b.Name=="CatalogueEraDefault"),"no separate default era");
                Check(Find<Image>(editor,"SelectedContentPreview").Source!=null,"authored nested preview visible");
                Render(editor,output,"light-editor-appearance");
                var originalMid=draft.ActiveData.DeepClone();
                Click(Find<Button>(editor,"CatalogueEraOld"));Check(draft.SelectedEra=="old","selected era changes draft view");
                string oldModel=Find<TextBox>(editor,"ContentModel").Tag as string??"";
                Check(oldModel==draft.Eras["old"].ModelPath&&File.Exists(oldModel),"old-era model resolved");
                Find<NumericUpDown>(editor,"Lamp1Colour0").Value=23;
                Find<NumericUpDown>(editor,"Lamp1Colour1").Value=67;
                Find<NumericUpDown>(editor,"Lamp1Colour2").Value=101;
                Find<NumericUpDown>(editor,"Lamp1Strength").Value=2.5m;
                var viewer=editor.GetVisualDescendants().OfType<RoadAssetModelViewer>().Single();viewer.SelectLamp(0);
                Find<NumericUpDown>(editor,"SelectedLampRadius").Value=6.25m;
                Find<NumericUpDown>(editor,"SelectedLampHeight").Value=8m;
                Check(JsonNode.DeepEquals(originalMid,draft.Eras["mid"].Data),"old-era controls do not alter Mid");
                Click(Find<Button>(editor,"CatalogueNext"));
                Check(Find<TextBox>(editor,"ContentName").IsEffectivelyVisible&&Find<Button>(editor,"SaveRoadContent").IsVisible,"details and Save visible on step two");
                var oldRecipe=editor.GetVisualDescendants().OfType<CatalogueRecipeEditor>().Single();
                Click(Find<Button>(editor,"CatalogueEraMid"));
                Check(oldRecipe!=editor.GetVisualDescendants().OfType<CatalogueRecipeEditor>().Single(),"details switches to the selected era recipe");
                Render(editor,output,"light-editor-details");
                Click(Find<Button>(editor,"CatalogueEraOld"));Click(Find<Button>(editor,"CatalogueBack"));
                Check(ReferenceEquals(viewer,editor.GetVisualDescendants().OfType<RoadAssetModelViewer>().Single()),"page changes preserve the viewer");
                Check(Find<NumericUpDown>(editor,"Lamp1Colour0").Value==23&&Find<NumericUpDown>(editor,"Lamp1Strength").Value==2.5m,"switching eras retains unsaved values");
                Render(editor,output,"old-era-lamp-controls");Click(Find<Button>(editor,"CatalogueNext"));
                Click(Find<Button>(editor,"SaveRoadContent"));Pump();Click(Find<Button>(editor.OwnedWindows.Single(),"CancelContentSave"));Pump();Check(editor.IsVisible,"cancel save keeps editor open");
                Click(Find<Button>(editor,"SaveRoadContent"));Pump();Click(Find<Button>(editor.OwnedWindows.Single(),"ConfirmContentSave"));Wait(()=>!editor.IsVisible||Find<Button>(editor,"SaveRoadContent").IsEffectivelyEnabled);
                if(editor.IsVisible)throw new IOException(Find<TextBlock>(editor,"RoadContentError").Text);
                var saved=library.Load(RoadContentKind.Lights).Single(e=>e.Id==entry.Id);
                Check(JsonNode.DeepEquals(saved.Data["era"]!["mid"],saved.Data["era"]!["default"]),"Mid is also the default on disk");
                var lamp=saved.Data["era"]!["old"]!["lamps"]![0]!;
                Check(lamp["color"]![0]!.GetValue<int>()==23&&lamp["color"]![1]!.GetValue<int>()==67&&lamp["color"]![2]!.GetValue<int>()==101,"RGB persisted");
                Check(lamp["strength"]!.GetValue<double>()==2.5&&lamp["radius"]!.GetValue<double>()==6.25&&lamp["offset_y"]!.GetValue<double>()==8,"strength and position persisted");
                var reopened=new RoadContentEditorDialog(library,library.Edit(saved),runtime);_=reopened.ShowDialog<bool>(owner);Pump();Click(Find<Button>(reopened,"CatalogueEraOld"));
                Check(Find<NumericUpDown>(reopened,"Lamp1Strength").Value==2.5m,"reopen displays saved old era");Click(Find<Button>(reopened,"CancelRoadContent"));Check(!reopened.IsVisible,"viewing era is not a dirty edit");
                var barrier=library.Load(RoadContentKind.Barriers).First();var barrierEditor=new RoadContentEditorDialog(library,library.Edit(barrier),runtime);_=barrierEditor.ShowDialog<bool>(owner);Pump();
                Check(!barrierEditor.GetVisualDescendants().OfType<Control>().Any(c=>c.Name is "CatalogueEraSelector" or "ContentPropType"),"flat barrier shows its own controls");
                Find<ComboBox>(barrierEditor,"BarrierPreviewSections").SelectedItem=3;Pump();
                var repeated=Find<RoadAssetModelViewer>(barrierEditor,"ContentViewer").PreviewModels();
                double spacing=barrier.Data["dimensions"]!["length_m"]!.GetValue<double>();
                Check(repeated.Count==3&&Math.Abs(repeated[2].Position.Z-repeated[1].Position.Z-spacing)<.001,"barrier preview follows catalogue repeat length");
                Render(barrierEditor,output,"barrier-editor");Click(Find<Button>(barrierEditor,"CatalogueNext"));
                Find<TextBox>(barrierEditor,"ContentName").Text="Unsaved name";Click(Find<Button>(barrierEditor,"CancelRoadContent"));
                var discard=barrierEditor.OwnedWindows.Single();Click(discard.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Discard changes"));Check(!barrierEditor.IsVisible,"discard closes");
                Check(library.Load(RoadContentKind.Barriers).Single(e=>e.Id==barrier.Id).Name==barrier.Name,"cancel does not save");
                Console.WriteLine("PASS current road content UI: numeric identities, nested assets, era selection, RGB/strength/position save and reopen, flat barriers, cancellation. Screenshots: "+output);return 0;
            }finally{owner.Close();Pump();}
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    static void Check(bool value,string why){if(!value)throw new IOException("Road content UI: "+why);}
    static void Copy(string from,string to){foreach(string f in Directory.EnumerateFiles(from,"*",SearchOption.AllDirectories)){string p=Path.Combine(to,Path.GetRelativePath(from,f));Directory.CreateDirectory(Path.GetDirectoryName(p)!);File.Copy(f,p);}}
    static T Find<T>(Window w,string name)where T:Control=>w.GetVisualDescendants().OfType<T>().Single(c=>c.Name==name);
    static void Pump()=>Dispatcher.UIThread.RunJobs();
    static void Click(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();}
    static void Wait(Func<bool> done){for(int i=0;i<500;i++){Pump();if(done())return;Thread.Sleep(20);}throw new IOException("UI save did not complete.");}
    static void Render(Window w,string folder,string name){Pump();using var image=new RenderTargetBitmap(new PixelSize((int)w.Bounds.Width,(int)w.Bounds.Height),new Vector(96,96));image.Render(w);image.Save(Path.Combine(folder,name+".png"));}
}
