using Avalonia;
using Avalonia.Automation;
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
   var models=Find<CatalogueModelTable>("ElectricityModels");
   if(models.SelectedKey!=draft.Roles[0])throw new Exception("The first electricity model must be selected on entry.");
   foreach(string role in draft.Roles)
   {
    var row=Find<ListBoxItem>("ElectricityModel_"+role);
    string[] cells=row.GetVisualDescendants().OfType<TextBlock>().Select(t=>t.Text??"").ToArray();
    var info=CatalogueModelInfo.Read(draft.Asset(role));
    if(!cells.Contains(Path.GetFileName(draft.Asset(role)))||!cells.Contains(info.Dimensions)||!cells.Contains(info.Triangles)
        ||info.Triangles=="—")throw new Exception("Electricity model row lacks geometry for "+role);
   }
   if(editor.IsDirty)throw new Exception("Opening editor changed draft");
   if(!draft.RequiresSharedSaveConfirmation)throw new Exception("Existing edit lost shared-save confirmation");
   var viewer=editor.Viewer;
   CatalogueTabTests.CheckHeader(editor,0,"CatalogueNext","CancelElectricityContent");
   if(!Find<TextBlock>("ImportFormatHelp").IsEffectivelyVisible)throw new Exception("Missing model format guide");
   var materials=editor.GetVisualDescendants().OfType<CatalogueModelMaterialControls>().Single();
   var settings=Find<Border>("ElectricitySettings");
   var left=materials.TranslatePoint(default,editor)!.Value;
   var right=settings.TranslatePoint(default,editor)!.Value;
   var top=viewer.TranslatePoint(default,editor)!.Value;
   if(left.Y!=right.Y||left.X>=right.X||top.X!=right.X||top.Y>=right.Y)
    throw new Exception("The viewer should sit above object settings, aligned with the material panel.");
   var modelMaterial=Find<TextBlock>("ElectricityModelMaterialFile");
   if(!Find<Button>("EditCatalogueTexture").IsEffectivelyEnabled)throw new Exception("A loaded electricity model needs an Edit texture action.");
   if(!materials.GetVisualDescendants().Contains(modelMaterial)||
      modelMaterial.Text!=Path.GetFileName(draft.MaterialPath(models.SelectedKey!))||
      editor.GetVisualDescendants().OfType<Button>().Any(b=>b.Name=="ChangeElectricityMaterial"))
    throw new Exception("The selected model's MTL must be a read-only filename in Material settings.");
   var wirePicker=materials.GetVisualDescendants().OfType<Button>().SingleOrDefault(b=>b.Name=="ChangeWireMaterial");
   if(category=="overhead"?(wirePicker?.IsEffectivelyEnabled!=true||
       Find<TextBlock>("ElectricityWireMaterialFile").Text!=Path.GetFileName(draft.MaterialPath("wires"))):wirePicker!=null)
    throw new Exception("Only an independent wire material has a separate material picker.");
   var previewSize=viewer.Bounds.Size;
   Click("CatalogueNext");
   CatalogueTabTests.CheckHeader(editor,1,"SaveElectricityContent","CancelElectricityContent");
   CatalogueTabTests.CheckRoadHeaderGeometry(editor,"SaveElectricityContent","CancelElectricityContent");
   var years=Find<StackPanel>("ElectricityCostEraButtons").Children.OfType<Avalonia.Controls.Primitives.ToggleButton>().ToArray();
   if(!years.Select(button=>button.Content).SequenceEqual(new[]{"1920","1950","1980"}) || years[1].IsChecked!=true)
    throw new Exception("Electricity prices must start at 1950 and offer all three years.");
   Click("ElectricityCostEra1980");
   if(years.Count(button=>button.IsChecked==true)!=1 || years[2].IsChecked!=true || editor.IsDirty)
    throw new Exception("Viewing late-era electricity prices must only change the selected year.");
   if(Find<TextBlock>("ElectricityContentSource").Text!=draft.Entry.Source || editor.GetVisualDescendants().OfType<Control>().Any(c=>c.Name=="ElectricityContentset"))
    throw new Exception("Electricity metadata must show the recorded source and omit the Set field");
   if(!Find<TextBox>("ElectricityContentName").IsEffectivelyVisible || models.IsEffectivelyVisible)
    throw new Exception("Details should expose metadata, while model part belongs to Appearance");
   CatalogueTabTests.Appearance(editor);
   if(editor.IsDirty || confirmations!=0 || viewer.Bounds.Size!=previewSize)throw new Exception("Switching tabs changed the draft, submitted it or resized the preview");
   if(category=="underground"){
    Find<NumericUpDown>("Electricity_diameter_m").Value=.625m;
    if(draft.Data["diameter_m"]!.GetValue<double>()!=.625)throw new Exception("Diameter edit missing");
   }
   if(category=="overhead"){
    int count=draft.Attachments.Count;Click("AddViewerLamp");
    if(draft.Attachments.Count!=count+1)throw new Exception("Add attachment failed");
    if(!Equals(ToolTip.GetTip(Find<Button>("MoveWirePointUp0")),"This is the first wire attachment.")||
       !Equals(ToolTip.GetTip(Find<Button>("MoveWirePointDown"+count)),"This is the last wire attachment."))
     throw new Exception("The wire table must explain disabled reorder actions.");
    Find<NumericUpDown>("SelectedLampX").Value=12.25m;
    Find<NumericUpDown>("SelectedLampHeight").Value=15.5m;
    Find<NumericUpDown>("SelectedLampY").Value=-3.75m;
    if(draft.Attachments[^1]!=new System.Numerics.Vector3(12.25f,15.5f,-3.75f))throw new Exception("Axis mapping failed");
    Click("RemoveViewerLamp");if(draft.Attachments.Count!=count)throw new Exception("Remove failed");
   }else{
    if(editor.GetVisualDescendants().OfType<Button>().Any(b=>b.Name=="AddViewerLamp"&&b.IsEffectivelyVisible))
     throw new Exception("Underground point editor visible");
    var portal=Find<ListBoxItem>("ElectricityModel_portal");
    portal.IsSelected=true;Dispatcher.UIThread.RunJobs();
    if(models.SelectedKey!="portal"||Find<ListBoxItem>("ElectricityModel_cable").IsSelected)
     throw new Exception("Selecting a portal row must deselect the cable and switch the active model.");
    Find<ComboBox>("ElectricityVariant").SelectedIndex=1;Dispatcher.UIThread.RunJobs();
    if(!editor.Viewer.HasModel)throw new Exception("Portal model failed");
   }
   var diffuse=Find<Slider>("CatalogueDiffuseStrength");
   if(!diffuse.IsEffectivelyVisible || !Find<Button>("ChangeElectricityModel").Classes.Contains("catalogueEditAction"))
    throw new Exception("Appearance must expose material adjustments and Change model.");
   diffuse.Value=diffuse.Value==.4 ? .35 : .4;
   string modelRole=models.SelectedKey!;
   string? appearance=category=="underground"?draft.Data["variants"]![0]!["id"]!.GetValue<string>():null;
   if(modelMaterial.Text!=Path.GetFileName(draft.MaterialPath(modelRole,appearance)))
    throw new Exception("The MTL filename must follow the selected model and appearance.");
   if(CatalogueMaterialTuning.Records(draft.Owner(appearance),modelRole)==null)throw new Exception("Adjustments did not reach the selected model and appearance");
   CatalogueTabTests.Details(editor);
   if(Find<Avalonia.Controls.Primitives.ToggleButton>("ElectricityCostEra1980").IsChecked!=true)
    throw new Exception("Switching electricity variants should preserve the selected price year.");
   if(!editor.GetVisualDescendants().OfType<CatalogueRecipeEditor>().Any(recipe=>recipe.IsEffectivelyVisible))
    throw new Exception("Missing construction recipe on Details");
   Find<TextBox>("ElectricityContentdescription").Text="Edited description";Dispatcher.UIThread.RunJobs();
   Click("SaveElectricityContent");
   if(confirmations!=1 || !editor.IsDirty || !editor.IsEnabled)throw new Exception("Declining a shared save should keep the editable draft");
   CatalogueTabTests.Appearance(editor);
   if(!ReferenceEquals(viewer,editor.Viewer) || !viewer.IsEffectivelyVisible || !viewer.HasModel)
    throw new Exception("Switching tabs replaced or cleared the viewer");
   if(category=="underground" && (models.SelectedKey!="portal" ||
    Find<ComboBox>("ElectricityVariant").SelectedIndex!=1 || Find<NumericUpDown>("Electricity_diameter_m").Value!=.625m))
    throw new Exception("Returning to Appearance lost cable diameter, portal role or appearance");
   if(draft.Data["description"]!.GetValue<string>()!="Edited description")throw new Exception("Description edit missing");
   Dispatcher.UIThread.RunJobs();
   using(var frame=new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96))){frame.Render(window);frame.Save(Path.Combine(captures,category+".png"));}
   window.Close();
  }
  var copy=library.CopyDraft(entries.First(e=>e.IsNative));
  if(copy.RequiresSharedSaveConfirmation)throw new Exception("New copy would show shared confirmation");
  CheckBlankDrafts(library,captures);
  Console.WriteLine("Headless captures: "+captures);
  Console.WriteLine("Electricity editor headless checks passed (Appearance and Details tabs, save confirmation, model materials, attachments, cable diameter, portal and variant selection, required fields and blank creation).");return 0;
 }

 static void CheckBlankDrafts(ElectricityContentLibrary installed,string testRoot)
 {
  string runtime=Path.Combine(testRoot,"blank","WorldOverhaul");
  string folder=Path.Combine(runtime,"vfx/infrastructure/content/electricity");
  Directory.CreateDirectory(folder);
  string catalog=Path.Combine(folder,"electricity.json");
  File.WriteAllText(catalog,"{\"eraSupported\":0,\"electricity\":[]}");
  var library=new ElectricityContentLibrary(runtime);
  foreach(string category in new[]{"overhead","underground"}){
   var source=installed.Edit(installed.Load().First(entry=>entry.Category==category));
   var draft=library.NewDraft(category);
   if(category=="overhead")draft.Data["construction_phases"]=System.Text.Json.Nodes.JsonNode.Parse("""[{"phase":"SOVIET_CONSTRUCTION_WIRE_LAYING","cost":{"workers":1.0}}]""");
   byte[] original=File.ReadAllBytes(catalog);
   string[] directories=Directory.GetDirectories(folder);
   int saved=0;
   using var editor=new ElectricityContentEditor(library,draft,runtime,()=>saved++,()=>{},()=>throw new Exception("New assets do not overwrite a shared model"));
   var window=new Window{Content=editor,Width=1100,Height=760};window.Show();Dispatcher.UIThread.RunJobs();
   T Find<T>(string name) where T:Control=>editor.GetVisualDescendants().OfType<T>().Single(x=>x.Name==name);
   bool Marked(string field)=>editor.GetVisualDescendants().OfType<CatalogueIssueIcon>().Any(icon=>AutomationProperties.GetName(icon)==field&&icon.IsVisible);
   var save=Find<Button>("SaveElectricityContent");
   var editTexture=Find<Button>("EditCatalogueTexture");
   if(editTexture.IsEnabled || string.IsNullOrEmpty(AutomationProperties.GetHelpText(editTexture)))
    throw new Exception("A blank electricity model must explain why textures cannot be edited.");
   var capture=Find<Button>("GenerateElectricityPreview");
   if(capture.IsEnabled||!ToolTip.GetShowOnDisabled(capture)||string.IsNullOrEmpty(AutomationProperties.GetHelpText(capture)))
    throw new Exception("The unavailable preview action should explain which files it needs.");
   var detailsTab=CatalogueTabTests.Tab(editor,1);
   var appearanceTab=CatalogueTabTests.Tab(editor,0);
   if(!Marked("Details")||!Marked("Appearance")||
      AutomationProperties.GetHelpText(detailsTab)?.Contains("name",StringComparison.OrdinalIgnoreCase)!=true||
      string.IsNullOrEmpty(AutomationProperties.GetHelpText(appearanceTab))||
      !Equals(ToolTip.GetTip(appearanceTab),AutomationProperties.GetHelpText(appearanceTab))||
      !Equals(ToolTip.GetTip(detailsTab),AutomationProperties.GetHelpText(detailsTab)))
    throw new Exception("Both tabs should identify their missing fields before the first visit to Details");
   CatalogueTabTests.Details(editor);
   if(!ToolTip.GetShowOnDisabled(save)||string.IsNullOrEmpty(AutomationProperties.GetHelpText(save))||
      !Equals(AutomationProperties.GetHelpText(save),ToolTip.GetTip(save)))
    throw new Exception("Disabled Save must explain the first missing requirement.");
   if(save.IsEnabled||!Marked("Name")||!Marked("Model")||!Marked("Material")||Marked("Construction")||Marked("Wire material")!=(category=="overhead"))
    throw new Exception("Blank "+category+" completion (Save enabled="+save.IsEnabled+"): "+
      string.Join(", ",editor.GetVisualDescendants().OfType<CatalogueIssueIcon>().Select(icon=>AutomationProperties.GetName(icon)+"="+(icon.Issue??"complete"))));
   if(editor.GetVisualDescendants().OfType<Control>().Any(c=>c.Name=="CatalogueEraSelector"))
    throw new Exception("Electricity models do not have appearance eras");
   save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
   if(saved!=0||!File.ReadAllBytes(catalog).AsSpan().SequenceEqual(original)||!Directory.GetDirectories(folder).SequenceEqual(directories))
    throw new Exception("Submitting an incomplete electricity item changed the catalogue or allocated a folder");
   try { library.Save(draft);throw new Exception("Backend accepted a blank electricity draft"); }catch(IOException){}
   if(!File.ReadAllBytes(catalog).AsSpan().SequenceEqual(original)||!Directory.GetDirectories(folder).SequenceEqual(directories))
    throw new Exception("Rejected backend save wrote a catalogue row or folder");
   Find<TextBox>("ElectricityContentName").Text="Test "+category;Dispatcher.UIThread.RunJobs();
   CatalogueTabTests.Appearance(editor);
   if(Marked("Name")||save.IsEnabled)throw new Exception("Fixing the name should clear only its own requirement");
   foreach(string role in draft.Roles){
    library.ImportReplacement(draft,role,source.Asset(role),source.MaterialPath(role),null);
    editor.RefreshAssets();
    if(role=="cable" && (!Marked("Model")||save.IsEnabled))throw new Exception("Cable still needs its separate portal");
   }
   if(category=="overhead"){
    if(!Marked("Wire material")||save.IsEnabled)throw new Exception("Overhead wires need their own material");
    library.ImportMaterial(draft,"wires",source.MaterialPath("wires"));editor.RefreshAssets();
   }
   Dispatcher.UIThread.RunJobs();
   if(!save.IsEnabled||Marked("Material")||Marked("Model")||Marked("Wire material")||!capture.IsEnabled||!editTexture.IsEnabled||
      ToolTip.GetTip(save)!=null||ToolTip.GetTip(capture)!=null)
    throw new Exception("A complete electricity item with an optional, uncaptured thumbnail should be ready");
   if(Marked("Appearance")||Marked("Details")||!string.IsNullOrEmpty(AutomationProperties.GetHelpText(detailsTab))||
      !string.IsNullOrEmpty(AutomationProperties.GetHelpText(appearanceTab))||
      !string.IsNullOrEmpty(ToolTip.GetTip(appearanceTab)?.ToString())||
      !string.IsNullOrEmpty(ToolTip.GetTip(detailsTab)?.ToString()))
    throw new Exception("The completed tabs retained obsolete validation warnings");
   CatalogueTabTests.Details(editor);
   if(category=="overhead"){
    var workdays=Find<NumericUpDown>("ContentCost_workers");
    workdays.Value=0;Dispatcher.UIThread.RunJobs();
    if(!Marked("Construction")||save.IsEnabled)throw new Exception("A nonempty recipe without workdays should block Save");
    workdays.Value=1;Dispatcher.UIThread.RunJobs();
    if(Marked("Construction")||!save.IsEnabled)throw new Exception("Repairing workdays should clear the recipe warning");
   }
   Find<TextBox>("ElectricityContentName").Text=" ";Dispatcher.UIThread.RunJobs();
   if(!Marked("Name")||save.IsEnabled)throw new Exception("Clearing a required field must disable Save again");
   Find<TextBox>("ElectricityContentName").Text="Test "+category;Dispatcher.UIThread.RunJobs();
   // The native renderer is unavailable on the headless platform. Supply its PNG output
   // to verify publication for one item; the other deliberately has no generated image.
   if(category=="overhead")draft.PendingPreview=SurfaceLibraryTests.FramePng;
   CatalogueTabTests.Appearance(editor);
   CatalogueTabTests.CheckHeader(editor,0,"CatalogueNext","CancelElectricityContent");
   Find<Button>("CatalogueNext").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
   CatalogueTabTests.CheckHeader(editor,1,"SaveElectricityContent","CancelElectricityContent");
   save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
   var written=library.Load().Single(entry=>entry.Category==category);
   if(saved!=1||!Directory.Exists(written.Folder)||Path.Exists(draft.Entry.Folder))throw new Exception("Completed item saved to an unexpected folder");
   if(category=="overhead"? !File.ReadAllBytes(written.PreviewPath).AsSpan().SequenceEqual(draft.PendingPreview):written.PreviewPath!="")
    throw new Exception("Optional generated thumbnail did not round-trip");
   window.Close();
  }
 }
}
