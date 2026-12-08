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
   var draft=library.Edit(entries.First(x=>x.Category==category && (category=="overhead" || x.Data["variants"]!=null)));
   int confirmations=0;
   using var editor=new ElectricityContentEditor(library,draft,runtime,()=>throw new Exception("An unconfirmed edit was saved"),()=>{},()=>{confirmations++;return Task.FromResult(false);});
   var window=new Window{Content=editor,Width=1100,Height=760};window.Show();Dispatcher.UIThread.RunJobs();
   T Find<T>(string name) where T:Control=>editor.GetVisualDescendants().OfType<T>().Single(x=>x.Name==name);
   void Click(string name){Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();}
   if(!editor.Viewer.HasModel)throw new Exception("Model failed: "+editor.Viewer.Error);
   if(editor.IsDirty)throw new Exception("Opening editor changed draft");
   if(!draft.RequiresSharedSaveConfirmation)throw new Exception("Existing edit lost shared-save confirmation");
   var viewer=editor.Viewer;
   if(!Find<Button>("CatalogueNext").IsEffectivelyVisible || Find<Button>("SaveElectricityContent").IsEffectivelyVisible)
    throw new Exception("Appearance should offer Next and keep Save on the Details step");
   Click("CatalogueNext");
   if(!Find<TextBox>("ElectricityContentName").IsEffectivelyVisible || Find<ComboBox>("ElectricityModelRole").IsEffectivelyVisible)
    throw new Exception("Details should expose metadata, while model part belongs to Appearance");
   Click("CatalogueBack");
   if(editor.IsDirty || confirmations!=0)throw new Exception("Navigating the steps modified or submitted the draft");
   if(category=="underground"){
    Find<NumericUpDown>("Electricity_diameter_m").Value=.625m;
    if(draft.Data["diameter_m"]!.GetValue<double>()!=.625)throw new Exception("Diameter edit missing");
   }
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
    Find<ComboBox>("ElectricityVariant").SelectedIndex=1;Dispatcher.UIThread.RunJobs();
    if(!editor.Viewer.HasModel)throw new Exception("Portal model failed");
   }
   var diffuse=Find<Slider>("CatalogueDiffuseStrength");
   diffuse.Value=diffuse.Value==.4 ? .35 : .4;
   string modelRole=(string)Find<ComboBox>("ElectricityModelRole").SelectedItem!;
   string? appearance=category=="underground"?draft.Data["variants"]![0]!["id"]!.GetValue<string>():null;
   if(CatalogueMaterialTuning.Records(draft.Owner(appearance),modelRole)==null)throw new Exception("Adjustments did not reach the selected model and appearance");
   Click("CatalogueNext");
   if(!editor.GetVisualDescendants().OfType<CatalogueRecipeEditor>().Any(recipe=>recipe.IsEffectivelyVisible))
    throw new Exception("Missing construction recipe on Details");
   Find<TextBox>("ElectricityContentdescription").Text="Edited description";Dispatcher.UIThread.RunJobs();
   Click("SaveElectricityContent");
   if(confirmations!=1 || !editor.IsDirty || !editor.IsEnabled)throw new Exception("Declining a shared save should keep the editable draft");
   Click("CatalogueBack");
   if(!ReferenceEquals(viewer,editor.Viewer) || !viewer.IsEffectivelyVisible || !viewer.HasModel)
    throw new Exception("Moving between steps replaced or cleared the viewer");
   if(category=="underground" && (Find<ComboBox>("ElectricityModelRole").SelectedIndex!=1 ||
    Find<ComboBox>("ElectricityVariant").SelectedIndex!=1 || Find<NumericUpDown>("Electricity_diameter_m").Value!=.625m))
    throw new Exception("Returning to Appearance lost cable diameter, portal role or appearance");
   if(draft.Data["description"]!.GetValue<string>()!="Edited description")throw new Exception("Description edit missing");
   Dispatcher.UIThread.RunJobs();
   using(var frame=new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96))){frame.Render(window);frame.Save(Path.Combine(captures,category+".png"));}
   window.Close();
  }
  var copy=library.CopyDraft(entries.First(e=>e.IsNative));
  if(copy.RequiresSharedSaveConfirmation)throw new Exception("New copy would show shared confirmation");
  Console.WriteLine("Headless captures: "+captures);
  Console.WriteLine("Electricity editor headless checks passed (both steps, save confirmation, model materials, attachments, XYZ mapping, cable diameter, portal and variant selection).");return 0;
 }
}
