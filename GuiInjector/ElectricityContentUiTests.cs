using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
namespace WorldOverhaul.Injector;
internal static class ElectricityContentUiTests
{
 internal static int Run(string runtime){
  Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
  string captures=Path.Combine(Path.GetTempPath(),"wo-electricity-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(captures);
  var library=new ElectricityContentLibrary(runtime);var entries=library.Load();
  foreach(string category in new[]{"overhead","underground"}){
   var draft=library.Edit(entries.First(x=>x.Category==category));
   using var editor=new ElectricityContentEditor(library,draft,runtime,()=>{},()=>{},()=>Task.FromResult(false));
   var window=new Window{Content=editor,Width=1200,Height=1600};window.Show();Dispatcher.UIThread.RunJobs();
   T Find<T>(string name) where T:Control=>editor.GetVisualDescendants().OfType<T>().Single(x=>x.Name==name);
   void Click(string name){Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();}
   if(!editor.Viewer.HasModel)throw new Exception("Model failed: "+editor.Viewer.Error);
   if(editor.IsDirty)throw new Exception("Opening editor changed draft");
   if(!draft.RequiresSharedSaveConfirmation)throw new Exception("Existing edit lost shared-save confirmation");
   Find<TextBox>("ElectricityContentdescription").Text="Edited description";Dispatcher.UIThread.RunJobs();
   if(draft.Data["description"]!.GetValue<string>()!="Edited description")throw new Exception("Description edit missing");
   if(category=="underground"){
    Find<NumericUpDown>("Electricity_diameter_m").Value=.625m;
    if(draft.Data["diameter_m"]!.GetValue<double>()!=.625)throw new Exception("Diameter edit missing");
   }
   if(!editor.GetVisualDescendants().OfType<CatalogueRecipeEditor>().Any())throw new Exception("Construction editor missing");
   if(category=="overhead"){
    int count=draft.Attachments.Count;Click("AddViewerLamp");
    if(draft.Attachments.Count!=count+1)throw new Exception("Add attachment failed");
    Find<NumericUpDown>("SelectedLampX").Value=12.25m;
    Find<NumericUpDown>("SelectedLampHeight").Value=15.5m;
    Find<NumericUpDown>("SelectedLampY").Value=-3.75m;
    if(draft.Attachments[^1]!=new System.Numerics.Vector3(12.25f,15.5f,-3.75f))throw new Exception("Axis mapping failed");
    Click("RemoveViewerLamp");if(draft.Attachments.Count!=count)throw new Exception("Remove failed");
   }else{
    if(Find<Button>("AddViewerLamp").IsVisible)throw new Exception("Underground point editor visible");
    Find<ComboBox>("ElectricityModelRole").SelectedIndex=1;Dispatcher.UIThread.RunJobs();
    if(!editor.Viewer.HasModel)throw new Exception("Portal model failed");
   }
   Dispatcher.UIThread.RunJobs();
   using(var frame=new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96))){frame.Render(window);frame.Save(Path.Combine(captures,category+".png"));}
   window.Close();
  }
  var copy=library.CopyDraft(entries.First(e=>e.IsNative));
  if(copy.RequiresSharedSaveConfirmation)throw new Exception("New copy would show shared confirmation");
  Console.WriteLine("Headless captures: "+captures);
  Console.WriteLine("Electricity editor headless checks passed (model loading, attachment add/edit/remove, XYZ mapping, underground role selection).");return 0;
 }
}
