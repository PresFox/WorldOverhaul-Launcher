using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using System.Text.Json.Nodes;
using static WorldOverhaul.Injector.CatalogueTabTests;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal static partial class RoadContentUiTests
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
                SeedLightModelOrigin(entry);
                var testMaterials=CreateLightMaterialFixture(entry);
                CheckModelRowSelection();
                var captures=new LightCaptures();
                var draft=library.Edit(entry);var editor=new RoadContentEditorDialog(library,draft,runtime){CaptureLightAppearance=captures.Capture};_=editor.ShowDialog<bool>(owner);Pump();
                var lightPreview=editor.GetVisualDescendants().OfType<NativeAssetPreview>().Single();
                Check(lightPreview.InitialLighting==NativeViewerLighting.Night,"light editor starts the native viewer at night");
                Check(draft.SelectedEra=="mid"&&Find<Grid>(editor,"CatalogueAppearance").IsVisible&&Find<Button>(editor,"CatalogueNext").IsEffectivelyVisible&&!Find<Button>(editor,"SaveRoadContent").IsEffectivelyVisible,"opens on Mid appearance with Next");
                foreach(string era in new[]{"Old","Mid","Late"})Check(Find<Button>(editor,"CatalogueEra"+era).IsEffectivelyVisible,era+" era available");
                Check(!editor.GetVisualDescendants().OfType<Button>().Any(b=>b.Name=="CatalogueEraDefault"),"no separate default era");
                CheckLightModelPane(editor,draft);
                CheckLightSubmaterials(editor,draft);
                Render(editor,output,"light-editor-appearance");
                var originalMid=draft.ActiveData.DeepClone();
                Click(Find<Button>(editor,"CatalogueEraOld"));Check(draft.SelectedEra=="old","selected era changes draft view");
                Check(ReferenceEquals(lightPreview,editor.GetVisualDescendants().OfType<NativeAssetPreview>().Single()),"changing the light era preserves the user's preview session");
                Check(!editor.GetVisualDescendants().OfType<CheckBox>().Any(c=>c.Name=="CatalogueUseMid"&&c.IsEffectivelyVisible),"existing Old appearance keeps its normal edit controls");
                CheckLightModelPane(editor,draft);
                EditOldLightSubmaterial(editor,draft);
                var oldModel=WorldOverhaul.BuildingEditor.Formats.NmfReader.Read(draft.ModelPath);
                var lightPlacementBefore=oldModel.Origin;
                var roadOffsetBefore=draft.ActiveData["verticalOffset"]?.DeepClone();
                CheckDisplayedModelPosition(editor,lightPlacementBefore);
                decimal lampHeightBefore=Find<NumericUpDown>(editor,"Lamp1Y").Value!.Value;
                SetLightPlacement(editor,lightPlacementBefore+new System.Numerics.Vector3(1.25f,2.5f,-.75f));
                Check(Math.Abs(Find<NumericUpDown>(editor,"Lamp1Y").Value!.Value-lampHeightBefore-2.5m)<.001m,
                    "the lamp follows the model's vertical movement");
                Find<NumericUpDown>(editor,"Lamp1Colour0").Value=23;
                Find<NumericUpDown>(editor,"Lamp1Colour1").Value=67;
                Find<NumericUpDown>(editor,"Lamp1Colour2").Value=101;
                Find<NumericUpDown>(editor,"Lamp1Strength").Value=2.5m;
                var viewer=editor.GetVisualDescendants().OfType<RoadAssetModelViewer>().Single();viewer.SelectLamp(0);
                CheckCompactLamp(editor,viewer,draft,output);
                Find<NumericUpDown>(editor,"Lamp1Radius").Value=6.25m;
                Find<NumericUpDown>(editor,"Lamp1Y").Value=8m;
                Check(JsonNode.DeepEquals(originalMid,draft.Eras["mid"].Data),"old-era controls do not alter Mid");
                Click(Find<Button>(editor,"CatalogueNext"));
                Check(Find<Grid>(editor,"CatalogueDetails").IsVisible&&!Find<Button>(editor,"CatalogueNext").IsEffectivelyVisible&&captures.Calls.Count==0,"Next opens Details without capturing");
                Check(Find<TextBlock>(editor,"ContentSource").Text==CatalogueIdentity.Source(entry.Data),"shared light should show the catalogue's source");
                Check(Find<TextBox>(editor,"ContentName").IsEffectivelyVisible&&Find<Button>(editor,"SaveRoadContent").IsEffectivelyVisible,"Details tab shows the name field and Save");
                var oldRecipe=editor.GetVisualDescendants().OfType<CatalogueRecipeEditor>().Single();
                Click(Find<Button>(editor,"CatalogueEraMid"));
                Check(oldRecipe!=editor.GetVisualDescendants().OfType<CatalogueRecipeEditor>().Single(),"details switches to the selected era recipe");
                Render(editor,output,"light-editor-details");
                Click(Find<Button>(editor,"CatalogueEraOld"));CatalogueTabTests.Appearance(editor);
                CheckOldLightSubmaterial(editor);
                Check(ReferenceEquals(viewer,editor.GetVisualDescendants().OfType<RoadAssetModelViewer>().Single()),"page changes preserve the viewer");
                Check(Find<NumericUpDown>(editor,"Lamp1Colour0").Value==23&&Find<NumericUpDown>(editor,"Lamp1Strength").Value==2.5m,"switching eras retains unsaved values");
                Render(editor,output,"old-era-lamp-controls");CatalogueTabTests.Details(editor);
                Click(Find<Button>(editor,"SaveRoadContent"));Pump();Click(Find<Button>(editor.OwnedWindows.Single(),"CancelContentSave"));Pump();Check(editor.IsVisible&&captures.Calls.Count==0,"cancel save keeps editor open without capturing");
                CheckCaptureFailure(editor,draft,captures,entry);
                Click(Find<Button>(editor,"SaveRoadContent"));Pump();Click(Find<Button>(editor.OwnedWindows.Single(),"ConfirmContentSave"));Wait(()=>!editor.IsVisible||Find<Button>(editor,"SaveRoadContent").IsEffectivelyEnabled);
                if(editor.IsVisible)throw new IOException(Find<TextBlock>(editor,"CatalogueNotificationMessage").Text);
                var saved=library.Load(RoadContentKind.Lights).Single(e=>e.Id==entry.Id);
                CheckCapturedEras(saved,captures,["old","mid","late"]);
                CheckSavedLightMaterials(library.Edit(saved),testMaterials);
                Check(JsonNode.DeepEquals(saved.Data["era"]!["mid"],saved.Data["era"]!["default"]),"Mid is also the default on disk");
                var lamp=saved.Data["era"]!["old"]!["lamps"]![0]!;
                Check(JsonNode.DeepEquals(roadOffsetBefore,saved.Data["era"]!["old"]!["verticalOffset"]),
                    "moving the model leaves the catalogue road placement height unchanged");
                Check(lamp["color"]![0]!.GetValue<int>()==23&&lamp["color"]![1]!.GetValue<int>()==67&&lamp["color"]![2]!.GetValue<int>()==101,"RGB persisted");
                Check(lamp["strength"]!.GetValue<double>()==2.5&&lamp["radius"]!.GetValue<double>()==6.25&&lamp["offset_y"]!.GetValue<double>()==8,"strength and position persisted");
                var reopened=new RoadContentEditorDialog(library,library.Edit(saved),runtime);_=reopened.ShowDialog<bool>(owner);Pump();Click(Find<Button>(reopened,"CatalogueEraOld"));
                CheckReopenedLightPlacement(reopened,library.Edit(saved),oldModel,lightPlacementBefore);
                CheckOldLightSubmaterial(reopened);
                Check(Find<NumericUpDown>(reopened,"Lamp1Strength").Value==2.5m,"reopen displays saved old era");Click(Find<Button>(reopened,"CancelRoadContent"));Check(!reopened.IsVisible,"viewing era is not a dirty edit");
                var barrier=library.Load(RoadContentKind.Barriers).First(candidate =>
                    candidate.Data["construction_phases"]?[0]?["cost"] is JsonObject { Count: >= 2 });
                var barrierDraft=library.Edit(barrier);
                var barrierEditor=new RoadContentEditorDialog(library,barrierDraft,runtime);_=barrierEditor.ShowDialog<bool>(owner);Pump();
                Check(barrierEditor.GetVisualDescendants().OfType<NativeAssetPreview>().Single().InitialLighting==NativeViewerLighting.Day,"barrier preview retains daylight");
                Check(Find<Button>(barrierEditor,"CatalogueNext").IsEffectivelyVisible&&!Find<Button>(barrierEditor,"SaveRoadContent").IsEffectivelyVisible,"barriers open on Appearance with Next");
                Check(Find<CatalogueModelTable>(barrierEditor,"ContentModelsTable").SelectedKey=="model"&&
                    Find<TextBlock>(barrierEditor,"ContentModelSize").Text!="—"&&Find<TextBlock>(barrierEditor,"ContentModelTriangles").Text!="—",
                    "the selected barrier shows its dimensions and triangles");
                Check(Find<TextBlock>(barrierEditor,"ImportFormatHelp").IsEffectivelyVisible&&
                    Find<TextBlock>(barrierEditor,"ContentMaterial").GetVisualAncestors().OfType<CatalogueModelMaterialControls>().Any()&&
                    !barrierEditor.GetVisualDescendants().OfType<Button>().Any(b=>b.Name=="ChooseContentmaterial")&&
                    Find<Button>(barrierEditor,"GenerateContentPreview").GetVisualAncestors().Contains(Find<Border>(barrierEditor,"ContentSettingsPanel")),
                    "barrier shows the model material and keeps separate preview actions");
                Check(!barrierEditor.GetVisualDescendants().OfType<Control>().Any(c=>c.Name is "CatalogueEraSelector" or "ContentPropType"),"flat barrier shows its own controls");
                Find<ComboBox>(barrierEditor,"BarrierPreviewSections").SelectedItem=3;Pump();
                var repeated=Find<RoadAssetModelViewer>(barrierEditor,"ContentViewer").PreviewModels();
                double spacing=barrier.Data["dimensions"]!["length_m"]!.GetValue<double>();
                Check(repeated.Count==3&&Math.Abs(repeated[2].Position.Z-repeated[1].Position.Z-spacing)<.001,"barrier preview follows catalogue repeat length");
                Render(barrierEditor,output,"barrier-editor");Click(Find<Button>(barrierEditor,"CatalogueNext"));
                Check(Find<Button>(barrierEditor,"SaveRoadContent").IsEffectivelyVisible,"barrier Details provides Save");
                barrierEditor.UpdateLayout();
                var resourceRows=barrierEditor.GetVisualDescendants().OfType<StackPanel>()
                    .Where(panel=>panel.Name=="CataloguePhaseResources"&&panel.IsEffectivelyVisible).ToArray();
                var phases=barrierDraft.ActiveData["construction_phases"]!.AsArray();
                Check(resourceRows.Length==phases.Count,"barrier Details shows one compact resource row per phase");
                for(int phase=0;phase<phases.Count;phase++)
                {
                    var cells=resourceRows[phase].Children;
                    Check(cells.Count==phases[phase]!["cost"]!.AsObject().Count,
                        "barrier Details shows each authored resource amount");
                    for(int resource=1;resource<cells.Count;resource++)
                        Check(cells[resource].Bounds.Top==cells[0].Bounds.Top &&
                            cells[resource].Bounds.Left>cells[resource-1].Bounds.Right,
                            "barrier Details renders phase resources side by side");
                }
                Render(barrierEditor,output,"barrier-editor-details-compact");
                Find<TextBox>(barrierEditor,"ContentName").Text="Unsaved name";Click(Find<Button>(barrierEditor,"CancelRoadContent"));
                var discard=barrierEditor.OwnedWindows.Single();Click(discard.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Discard changes"));Check(!barrierEditor.IsVisible,"discard closes");
                Check(library.Load(RoadContentKind.Barriers).Single(e=>e.Id==barrier.Id).Name==barrier.Name,"cancel does not save");
                CheckNewItemCompletion(owner,library,saved,runtime);
                Console.WriteLine("PASS current road content UI: numeric identities, nested assets, era selection, RGB/strength/position save and reopen, flat barriers, cancellation. Screenshots: "+output);return 0;
            }finally{owner.Close();Pump();}
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    static void CheckCompactLamp(Window editor,RoadAssetModelViewer viewer,RoadContentDraft draft,string output)
    {
        var host=(Window)editor.Owner!;
        double width=host.Width,height=host.Height;
        void CheckHeader(bool wrapped) => CatalogueTabTests.CheckRoadHeaderGeometry(editor,
            "CatalogueNext", "CancelRoadContent", "CatalogueEraSelector", wrapped);
        CheckHeader(false);
        host.Width=550;Pump();editor.UpdateLayout();
        CheckHeader(true);
        host.Width=780;host.Height=580;Pump();editor.UpdateLayout();
        Check(editor.Bounds.Width==780&&editor.Bounds.Height==580,"catalogue editor follows the compact host");
        var native=viewer.GetVisualDescendants().OfType<NativeAssetPreview>().Single();
        Check(native.Bounds.Width>0&&native.Bounds.Height>0&&native.Bounds.Height<=viewer.Bounds.Height,
            "native light preview fits the minimum dialog height");
        var points=Find<Border>(editor,"Lamp1Card");
        points.BringIntoView();Pump();editor.UpdateLayout();
        foreach(string name in new[]{"Lamp1X","Lamp1Y","Lamp1Z","Lamp1Radius","Lamp1Colour0","Lamp1Colour1","Lamp1Colour2","Lamp1Strength"}){
            var control=Find<Control>(editor,name);var origin=control.TranslatePoint(default,points);
            Check(control.IsEffectivelyVisible&&origin is {} p&&p.X>=0&&p.X+control.Bounds.Width<=points.Bounds.Width+1,
                name+" fits the compact light settings");
        }
        var lamps=draft.ActiveData["lamps"]!.AsArray();int count=lamps.Count;
        Click(Find<Button>(editor,"AddViewerLamp"));Check(lamps.Count==count+1,"compact Add lamp appends a lamp");
        VerifyLampSelection(editor,viewer,lamps,count);
        Click(Find<Button>(editor,"RemoveLamp"+(count+1)));Check(lamps.Count==count,"removing the added lamp restores the original lamp count");
        viewer.SelectLamp(0);Pump();Render(editor,output,"light-editor-minimum");
        host.Width=width;host.Height=height;Pump();
        CheckHeader(false);
    }

    static void CheckNewItemCompletion(Window owner,RoadContentLibrary library,RoadContentEntry source,string runtime)
    {
        var captures=new LightCaptures();
        RoadContentEditorDialog Open(RoadContentDraft draft)
        {
            var window=new RoadContentEditorDialog(library,draft,runtime){CaptureLightAppearance=captures.Capture};
            _=window.ShowDialog<bool>(owner);Pump();
            return window;
        }
        bool EraMissing(Window window,string era)
        {
            var button=Find<Button>(window,"CatalogueEra"+era);
            bool missing=button.GetVisualDescendants().OfType<Control>().Any(c=>c.Classes.Contains("catalogueIssue")&&c.IsVisible);
            Check(missing==!string.IsNullOrEmpty(AutomationProperties.GetHelpText(button)),era+" warning and accessible explanation agree");
            return missing;
        }
        void SetUseMid(Window window,bool value)
        {
            var choice=Find<CheckBox>(window,"CatalogueUseMid");
            Check(choice.IsEffectivelyVisible&&choice.IsEffectivelyEnabled,"Use Mid available on the selected era");
            window.UpdateLayout();
            var point=choice.TranslatePoint(new Point(choice.Bounds.Width/2,choice.Bounds.Height/2),window)
                ??throw new IOException("Use Mid is detached");
            window.MouseMove(point,RawInputModifiers.None);
            window.MouseDown(point,MouseButton.Left,RawInputModifiers.None);
            window.MouseUp(point,MouseButton.Left,RawInputModifiers.None);Pump();
            Check(choice.IsChecked==value,"Use Mid click changed the selected era");
        }
        void Select(Window w,string era)=>Click(Find<Button>(w,"CatalogueEra"+era));
        bool CanSave(Window w)=>Find<Button>(w,"SaveRoadContent").IsEffectivelyEnabled;

        var empty=Open(library.NewDraft(RoadContentKind.Lights));
        var noMaterial=Find<ComboBox>(empty,"CatalogueSubmaterial");
        Check(noMaterial.IsEffectivelyVisible&&!noMaterial.IsEffectivelyEnabled&&noMaterial.Items.Count==0&&
            !empty.GetVisualDescendants().OfType<Slider>().Any(s=>s.Name=="CatalogueDiffuseStrength"&&s.IsEffectivelyVisible),
            "a blank light shows an empty, disabled submaterial selector");
        var emptyEdit = Find<Button>(empty, "EditCatalogueTexture");
        Check(emptyEdit.IsEffectivelyVisible && !emptyEdit.IsEffectivelyEnabled, "a blank light shows the disabled texture action");
        Check(new[]{"Old","Mid","Late"}.All(e=>EraMissing(empty,e)),"blank light marks every missing era");
        CatalogueTabTests.CheckRoadHeaderGeometry(empty,"CatalogueNext","CancelRoadContent","CatalogueEraSelector");
        Check(!empty.GetVisualDescendants().OfType<CheckBox>().Any(c=>c.Name=="CatalogueUseMid"&&c.IsEffectivelyVisible),"Mid itself cannot inherit Mid");
        var appearance=Find<Grid>(empty,"CatalogueAppearance");
        Check(appearance.GetVisualDescendants().OfType<Control>().Any(c=>c.Classes.Contains("catalogueIssue")&&c.IsVisible),"missing model package has a field warning");
        Click(Find<Button>(empty,"CatalogueNext"));
        Check(Find<Grid>(empty,"CatalogueDetails").IsVisible,"a blank light can advance to Details");
        Check(Find<TextBlock>(empty,"ContentSource").Text=="Custom","blank light should show Custom as its source");
        Check(!CanSave(empty),"empty draft cannot save");
        Check(Find<Grid>(empty,"CatalogueDetails").GetVisualDescendants().OfType<Control>().Any(c=>c.Classes.Contains("catalogueIssue")&&c.IsVisible),"missing name is marked on Details");
        Click(Find<Button>(empty,"CancelRoadContent"));Check(!empty.IsVisible,"reviewing warnings does not dirty the draft");

        var template=library.Edit(source);
        var draft=library.NewDraft(RoadContentKind.Lights);
        draft.ModelPath=template.ModelPath;draft.MaterialPath=template.MaterialPath;
        var editor=Open(draft);
        Check(!EraMissing(editor,"Mid")&&EraMissing(editor,"Old")&&EraMissing(editor,"Late"),"Mid assets complete only Mid for a new light");
        Select(editor,"Old");
        CatalogueTabTests.CheckRoadHeaderGeometry(editor,"CatalogueNext","CancelRoadContent","CatalogueEraSelector");
        SetUseMid(editor,true);
        foreach(string action in new[]{"ChooseContentmodel","AddViewerLamp","EditCatalogueTexture"}){
            var inherited=Find<Button>(editor,action);
            Check(!inherited.IsEffectivelyEnabled&&ToolTip.GetShowOnDisabled(inherited)&&
                AutomationProperties.GetHelpText(inherited)?.Contains("Use Mid appearance")==true,
                action+" explains how to change the inherited model");
        }
        Check(!Find<NumericUpDown>(editor,"Lamp1X").IsEffectivelyEnabled&&!Find<NumericUpDown>(editor,"LightModelX").IsEffectivelyEnabled,"inherited light positions and lamps are read only");
        Check(!Find<Slider>(editor,"CatalogueDiffuseStrength").IsEffectivelyEnabled,
            "inherited material strengths are read only");
        Check(!EraMissing(editor,"Old")&&EraMissing(editor,"Late"),"Old can explicitly inherit Mid independently");
        Select(editor,"Late");SetUseMid(editor,true);
        CatalogueTabTests.Details(editor);
        Check(!CanSave(editor),"complete eras still require a name");
        var save=Find<Button>(editor,"SaveRoadContent");
        Check(ToolTip.GetShowOnDisabled(save)&&ToolTip.GetTip(save)?.ToString()==RoadContentRequirements.Name("")&&
            AutomationProperties.GetHelpText(save)==RoadContentRequirements.Name(""),"Save explains which detail is missing");
        Find<TextBox>(editor,"ContentName").Text="Explicit era selection";Pump();
        Check(CanSave(editor),"new named light can save after choosing both inherited appearances");
        CatalogueTabTests.Appearance(editor);Select(editor,"Old");SetUseMid(editor,false);
        Check(string.IsNullOrEmpty(AutomationProperties.GetHelpText(Find<Button>(editor,"ChooseContentmodel"))),"independent model clears the inherited help");
        Check(EraMissing(editor,"Old")&&!EraMissing(editor,"Late"),"clearing Old restores its incomplete draft only");
        CatalogueTabTests.Details(editor);Check(!CanSave(editor),"unresolved Old blocks Save on Details");
        CatalogueTabTests.Appearance(editor);SetUseMid(editor,true);CatalogueTabTests.Details(editor);
        Click(Find<Button>(editor,"SaveRoadContent"));Wait(()=>!editor.IsVisible||CanSave(editor));
        Check(!editor.IsVisible&&editor.SavedEntry!=null,"save explicit Mid selections from the editor");
        CheckCapturedEras(editor.SavedEntry!,captures,["mid"]);

        var copy=Open(library.CopyDraft(source));CatalogueTabTests.Details(copy);
        Check(Find<TextBlock>(copy,"ContentSource").Text=="Custom","copied light should show Custom as its source");
        Check(CanSave(copy),"an intact catalogue copy is immediately ready");
        Find<TextBox>(copy,"ContentName").Text="  ";Pump();Check(!CanSave(copy),"removing a copy name disables Save");
        Find<TextBox>(copy,"ContentName").Text="Copy ready";Pump();Check(CanSave(copy),"a replacement name enables Save");
        captures.Calls.Clear();Click(Find<Button>(copy,"SaveRoadContent"));Wait(()=>!copy.IsVisible||CanSave(copy));
        Check(!copy.IsVisible&&copy.SavedEntry is {} copied&&copied.Id!=source.Id,"saving a complete copy creates a separate entry");
        CheckCapturedEras(copy.SavedEntry!,captures,["old","mid","late"]);
    }

    static void Check(bool value,string why){if(!value)throw new IOException("Road content UI: "+why);}
    static void Copy(string from,string to){foreach(string f in Directory.EnumerateFiles(from,"*",SearchOption.AllDirectories)){string p=Path.Combine(to,Path.GetRelativePath(from,f));Directory.CreateDirectory(Path.GetDirectoryName(p)!);File.Copy(f,p);}}
    static T Find<T>(Window w,string name)where T:Control=>w.GetVisualDescendants().OfType<T>().Single(c=>c.Name==name);
    static void Pump()=>Dispatcher.UIThread.RunJobs();
    static void Click(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();}
    static void Wait(Func<bool> done){for(int i=0;i<500;i++){Pump();if(done())return;Thread.Sleep(20);}throw new IOException("UI save did not complete.");}
}
