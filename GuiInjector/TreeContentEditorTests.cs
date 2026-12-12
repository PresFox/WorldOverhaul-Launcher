using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal static class TreeContentEditorTests
{
    // Use TreeContentLibraryTests' isolated fixture; no installed assets are edited.
    internal static void Run(string output,string? runtime=null)
    {
        string fixture=Path.Combine(output,"fixture");
        TreeContentLibraryTests.Run(fixture);
        if(runtime!=null)TreeContentLibraryTests.RunCurrent(runtime,Path.Combine(output,"current"));
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
        SelfTests.SuppressSteamRefresh=true;SelfTests.SuppressRemoteFeeds=true;
        InjectorConfiguration.LoadOrCreate(Path.Combine(fixture,"WorldOverhaul")).SaveUiMode(LauncherMode.ContentCreator);
        var launcher=new MainWindow(fixture,launcherOnly:true);
        var library=new TreeContentLibrary(Path.Combine(fixture,"WorldOverhaul"));
        CheckNewTreeCompletion(library);
        var original=library.Load().First(e=>!e.IsNative);
        var draft=library.Edit(original);string before=draft.Data.ToJsonString();
        int confirms=0;TreeContentEntry? saved=null;
        using var editor=new TreeContentEditor(library,draft,e=>saved=e,()=>{},()=>{confirms++;return Task.FromResult(true);},headless:true,owner:launcher);
        var window=new Window{Width=1100,Height=980,Content=editor};window.Show();Pump();
        try{
            Check(!editor.IsDirty&&draft.Data.ToJsonString()==before,"open does not mutate draft");
            Check(Find<Border>(editor,"TreeModelRowOutline").Classes.Contains("selected") &&
                Find<TextBlock>(editor,"TreeAsset_model").Text==Path.GetFileName(original.ModelPath) &&
                Find<TextBlock>(editor,"TreeModelSize").Text?.EndsWith(" m")==true &&
                int.Parse(Find<TextBlock>(editor,"TreeModelTriangles").Text!)>0,"selected tree row contains its real model facts");
            var materialPane=Find<Border>(editor,"TreeMaterialSettings");var treePane=Find<Border>(editor,"TreeSettings");
            Check(materialPane.TranslatePoint(default,editor)?.Y==treePane.TranslatePoint(default,editor)?.Y &&
                materialPane.Bounds.Height==treePane.Bounds.Height,"lower panels align");
            var previewOptions=Find<Expander>(editor,"TreeCataloguePreviews");
            previewOptions.IsExpanded=true;Pump();
            Check(Find<Button>(editor,"ChooseTree_model").Classes.Contains("catalogueEditAction") &&
                !editor.GetVisualDescendants().OfType<Button>().Any(b=>b.Name?.StartsWith("ChooseTree_material")==true) &&
                Find<Button>(editor,"ChooseTree_preview").IsEffectivelyVisible &&
                Find<Button>(editor,"ChooseTree_preview_top").IsEffectivelyVisible,
                "Appearance offers model replacement and both preview pickers");
            previewOptions.IsExpanded=false;Pump();
            var controls=editor.GetVisualDescendants().OfType<NumericUpDown>().ToDictionary(c=>c.Name!);
            foreach(string key in new[]{"mature_height_m","scale0","scale1","color0","color1","color_variation0","color_variation1","color_variation2","billboard_distance","billboard_variations","wind_factor"})
                Check(controls.ContainsKey("TreeValue_"+key),"visible rendering control "+key);
            var advanced=editor.GetVisualDescendants().OfType<Expander>().Single(c=>c.Name=="TreeRenderingAdvanced");
            Check(!advanced.IsExpanded,"rendering options must start closed in a fresh session");
            advanced.IsExpanded=true;Pump();
            controls=editor.GetVisualDescendants().OfType<NumericUpDown>().ToDictionary(c=>c.Name!);
            foreach(string key in new[]{"clip_offset_high","clip_offset_billboard","clip_offset_shot_diff","clip_offset_shot_bump","optimization_clip_x","optimization_clip_y"})Check(controls.ContainsKey("TreeValue_"+key),"clip control "+key);
            controls["TreeValue_color_variation0"].Value=.65m;controls["TreeValue_clip_offset_high"].Value=-.2m;controls["TreeValue_billboard_variations"].Value=2.5m;Pump();
            Check(editor.IsDirty&&TreeContentLibrary.Number(draft.Data["billboard_variations"],"variations")==2.5,"fractional input is not truncated");
            CatalogueNotificationTests.CheckMessage(editor, "Warning", "integer");
            controls["TreeValue_billboard_variations"].Value=3;Pump();
            using(var capture=new RenderTargetBitmap(new PixelSize(1100,980),new Vector(96,96))){capture.Render(window);capture.Save(Path.Combine(output,"tree-editor.png"));}
            advanced.BringIntoView();Pump();
            using(var capture=new RenderTargetBitmap(new PixelSize(1100,980),new Vector(96,96))){capture.Render(window);capture.Save(Path.Combine(output,"tree-rendering-controls.png"));}
            var preview=Find<NativeAssetPreview>(editor,"TreeNativePreview");
            Check(preview.IsEffectivelyVisible && Find<Button>(editor,"CatalogueNext").IsEffectivelyVisible &&
                !Find<Button>(editor,"SaveTreeContent").IsEffectivelyVisible,"Appearance shows the viewer and Next");
            Click(Find<Button>(editor,"CatalogueNext"));
            Check(!preview.IsEffectivelyVisible && Find<TextBox>(editor,"TreeContentName").IsEffectivelyVisible,
                "Details shows the name");
            CatalogueTabTests.Appearance(editor);
            Check(ReferenceEquals(preview,Find<NativeAssetPreview>(editor,"TreeNativePreview")) &&
                controls["TreeValue_color_variation0"].Value==.65m,"returning keeps the viewer and draft edits");
            Click(Find<Button>(editor,"CatalogueNext"));
            CatalogueTabTests.CheckHeader(editor,1,"SaveTreeContent","CancelTreeContent");
            Click(Find<Button>(editor,"SaveTreeContent"));
            Check(saved!=null&&confirms==1,"existing tree shared-save confirmation");
            var reopened=library.Edit(library.Resolve(saved!.Reference)!);
            Check(TreeContentLibrary.Number(reopened.Data["color_variation"]![0],"red")==.65&&TreeContentLibrary.Number(reopened.Data["clip_offset_high"],"clip")==-.2,"UI changes save and reopen");
            Check(JsonNode.DeepEquals(reopened.Data["unknown"],original.Data["unknown"]),"unrelated metadata retained");
            Check(File.ReadAllBytes(saved.TopPreviewPath).SequenceEqual(File.ReadAllBytes(original.TopPreviewPath)),"authored top preview preserved");
        }finally{window.Close();Pump();}
        var native=library.Load().First(e=>e.IsNative);var nativeDraft=library.Edit(native);int nativeConfirms=0;TreeContentEntry? copied=null;
        string catalogue=Path.Combine(fixture,"WorldOverhaul/vfx/core/trees/trees.json");byte[] sourceCatalogue=File.ReadAllBytes(catalogue);
        using var nativeEditor=new TreeContentEditor(library,nativeDraft,e=>copied=e,()=>{},()=>{nativeConfirms++;return Task.FromResult(false);},headless:true,owner:launcher);
        var nativeWindow=new Window{Width=1100,Height=980,Content=nativeEditor};nativeWindow.Show();Pump();
        try{
            Check(nativeEditor.GetVisualDescendants().OfType<Expander>().Single(c=>c.Name=="TreeRenderingAdvanced").IsExpanded,
                "reopening the tree editor must remember its rendering options in the same session");
            Check(nativeDraft.IsNew&&!nativeEditor.IsDirty&&sourceCatalogue.SequenceEqual(File.ReadAllBytes(catalogue)),"opening native edit creates only an in-memory copy");
            CatalogueTabTests.Details(nativeEditor);
            Check(Find<TextBlock>(nativeEditor,"TreeContentSource").Text=="Custom","a copied native tree should display Custom as its source");
            CatalogueTabTests.Appearance(nativeEditor);
            var seasonal=Find<CheckBox>(nativeEditor,"TreeSeasonal");
            Check(seasonal.IsChecked==true,"native test tree has authored seasonal materials");
            Click(Find<ToggleButton>(nativeEditor,"CatalogueSeasonFall"));
            Check(Find<TextBlock>(nativeEditor,"TreeAsset_material_fall").IsEffectivelyVisible &&
                !Find<TextBlock>(nativeEditor,"TreeAsset_material").IsEffectivelyVisible &&
                Equals(Find<ComboBox>(nativeEditor,"TreeSubmaterial").SelectedItem,"leaves") &&
                nativeEditor.GetVisualDescendants().OfType<TextBlock>().Any(item=>item.Text=="leaves_fall.dds"&&item.IsEffectivelyVisible) &&
                !nativeEditor.IsDirty,"Fall shows the authored material without editing the tree");
            Click(Find<ToggleButton>(nativeEditor,"CatalogueSeasonWinter"));
            Check(Find<TextBlock>(nativeEditor,"TreeAsset_material_winter").IsEffectivelyVisible,"Winter material selected");
            seasonal.IsChecked=false;Pump();
            Check(Find<ToggleButton>(nativeEditor,"CatalogueSeasonGrow").IsChecked==true &&
                !nativeEditor.GetVisualDescendants().OfType<ToggleButton>().Any(button=>button.Name=="CatalogueSeasonWinter") &&
                Find<TextBlock>(nativeEditor,"TreeAsset_material").IsEffectivelyVisible,"single-material tree exposes only Grow");
            seasonal.IsChecked=true;Pump();
            Check(!nativeEditor.IsDirty && nativeDraft.Assets.ContainsKey("material_winter"),"reenabling seasons retains authored data");
            CheckFallTextureEdit(nativeEditor, nativeWindow, nativeDraft, Path.Combine(fixture,"imports","leaves.dds"));
            CatalogueTabTests.Details(nativeEditor);
            Click(Find<Button>(nativeEditor,"SaveTreeContent"));
            Check(copied!=null&&!copied.IsNative&&copied.Id!=native.Id&&nativeConfirms==0,"native copy saves a fresh identity without shared warning");
            Check(library.Resolve(native.Reference)!.IsNative,"native source entry retained after UI save");
        }finally{nativeWindow.Close();Pump();}
        var sharedDraft=library.EditShared(native);
        var source=(JsonObject)sharedDraft.Data.DeepClone();
        byte[] beforeCapture=File.ReadAllBytes(catalogue);
        byte[] png=File.ReadAllBytes(native.PreviewPath);
        var cache=Path.Combine(library.RuntimeRoot,"cache/core/trees");Directory.CreateDirectory(cache);
        string billboard=Path.Combine(cache,native.InternalName+"_diffuse_winter.dds");
        byte[] billboardData=[12,23,34];File.WriteAllBytes(billboard,billboardData);
        TreeContentEntry? captured=null;
        using var sharedEditor=new TreeContentEditor(library,sharedDraft,e=>captured=e,()=>{},()=>Task.FromResult(true),
            headless:true,owner:launcher,capturePreview:()=>Task.FromResult(png));
        var sharedWindow=new Window{Width=850,Height=760,Content=sharedEditor};sharedWindow.Show();Pump();
        try{
            Find<Expander>(sharedEditor,"TreeCataloguePreviews").IsExpanded=true;Pump();
            Click(Find<Button>(sharedEditor,"GenerateTreePreview"));
            Check(sharedEditor.IsDirty&&sharedDraft.GeneratedPreview?.SequenceEqual(png)==true&&
                File.ReadAllBytes(catalogue).SequenceEqual(beforeCapture),"generating previews modifies only the draft");
            CatalogueTabTests.Details(sharedEditor);Click(Find<Button>(sharedEditor,"SaveTreeContent"));
            Check(captured!=null&&captured.IsNative&&captured.PreviewPath!=native.PreviewPath&&
                File.ReadAllBytes(captured.PreviewPath).SequenceEqual(png),"native shared tree saves only its new catalogue photo");
            var updated=(JsonObject)captured!.Data.DeepClone();
            source.Remove("preview");updated.Remove("preview");
            Check(JsonNode.DeepEquals(source,updated)&&captured.TopPreviewPath==native.TopPreviewPath&&
                File.ReadAllBytes(native.PreviewPath).SequenceEqual(png)&&File.ReadAllBytes(billboard).SequenceEqual(billboardData),
                "front capture preserves all authored fields, the previous image, top image path and billboard cache");
        }finally{sharedWindow.Close();Pump();}
        try{CatalogueEditorWorkspaceTests.Run(launcher,library);}
        finally{launcher.Close();Pump();}
        File.WriteAllText(Path.Combine(output,"passed.txt"),"Tree rendering validation, UI fields, draft preview binding, shared save and reopen passed.");
    }

    static void CheckFallTextureEdit(TreeContentEditor editor, Window owner, TreeContentDraft draft, string bump)
    {
        var before = new Dictionary<string,string>(draft.Assets);
        Click(Find<ToggleButton>(editor, "CatalogueSeasonFall"));
        var action = Find<Button>(editor, "EditCatalogueTexture");
        Check(action.IsEffectivelyEnabled && action.GetVisualAncestors().Contains(Find<Border>(editor, "TreeMaterialSettings")),
            "the selected season has an Edit texture action in Material settings");
        Click(action);
        var dialog = owner.OwnedWindows.OfType<CatalogueModelImportDialog>().Single();
        var pickBump = Find<Button>(dialog, "ImportBumpFile");
        CatalogueTitleBarTests.WaitFor(() => pickBump.IsEnabled, "the current tree material");
        Check(Equals(Find<ComboBox>(dialog, "ImportSubmaterial").SelectedItem, "leaves") &&
            Find<TextBlock>(dialog, "ImportDiffuseMap").Text == "leaves_fall.dds" &&
            !dialog.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "ImportSpecularFile" && b.IsEffectivelyVisible),
            "Fall must open its own diffuse and bump bindings");
        dialog.PickFile = _ => Task.FromResult<string?>(bump);
        Click(pickBump);
        CatalogueTitleBarTests.WaitFor(() => Find<TextBlock>(dialog, "ImportBumpMap").Text == Path.GetFileName(bump), "the new tree bump map");
        Click(Find<Button>(dialog, "SaveModelImport"));
        CatalogueTitleBarTests.WaitFor(() => draft.Assets["material_fall"] != before["material_fall"], "the edited Fall material");
        string material = draft.Assets["material_fall"];
        var blocks = CatalogueMaterialBlocks.Read(TreeContentLibrary.ActiveMaterial(draft, material));
        var textures = CatalogueMaterialTuning.TextureLine.Matches(blocks["leaves"]).ToDictionary(
            m => m.Groups["slot"].Value, m => m.Groups["file"].Value);
        Check(textures.Count == 2 && textures["0"] == "leaves_fall.dds" &&
            File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(material)!, textures["1"])).SequenceEqual(File.ReadAllBytes(bump)) &&
            before.Where(pair => pair.Key != "material_fall").All(pair => draft.Assets[pair.Key] == pair.Value),
            "the tree draft must retain the new slot 1 DDS and isolate the edit to Fall");
    }

    static void CheckNewTreeCompletion(TreeContentLibrary library)
    {
        static CatalogueIssueIcon Badge(Control editor,string label)=>editor.GetVisualDescendants().OfType<CatalogueIssueIcon>()
            .Single(icon=>AutomationProperties.GetName(icon)==label);
        string trees=Path.Combine(library.RuntimeRoot,"vfx/core/trees");
        string registry=Path.Combine(trees,"trees.json");
        var files=Directory.GetFiles(trees,"*",SearchOption.AllDirectories);
        byte[] catalogue=File.ReadAllBytes(registry);
        var blank=library.NewDraft();
        bool saved=false,cancelled=false;
        using(var editor=new TreeContentEditor(library,blank,_=>saved=true,()=>cancelled=true,()=>Task.FromResult(true),headless:true)){
            var window=new Window{Width=850,Height=760,Content=editor};window.Show();Pump();
            try{
                Find<Expander>(editor,"TreeCataloguePreviews").IsExpanded=true;Pump();
                var save=Find<Button>(editor,"SaveTreeContent");
                var capture=Find<Button>(editor,"GenerateTreePreview");
                var editTexture=Find<Button>(editor,"EditCatalogueTexture");
                Check(!editTexture.IsEnabled && ToolTip.GetShowOnDisabled(editTexture) &&
                    AutomationProperties.GetHelpText(editTexture)?.Contains("model")==true,
                    "texture editing explains that a blank tree needs a model");
                Check(ToolTip.GetShowOnDisabled(capture) && AutomationProperties.GetHelpText(capture)?.Contains("model")==true &&
                    Equals(ToolTip.GetTip(capture),AutomationProperties.GetHelpText(capture)),
                    "the disabled capture button explains the missing model on hover and to assistive technology");
                Check(!save.IsEnabled&&Find<Button>(editor,"ChooseTree_model").IsEnabled,"blank tree keeps its shared model chooser and disables save");
                Check(Badge(editor,"Model").IsEffectivelyVisible&&Badge(editor,"Grow material").IsEffectivelyVisible&&
                    Badge(editor,"Grow season").IsEffectivelyVisible,"required file fields and the Grow selector are marked");
                CatalogueTabTests.Details(editor);
                Check(Find<TextBox>(editor,"TreeContentName").IsEffectivelyVisible,"incomplete new tree can navigate to Details");
                Find<TextBox>(editor,"TreeContentName").Text="Only a name";Pump();
                Check(!Badge(editor,"Name").IsVisible,"typing a valid name clears its badge");
                Click(save);Click(Find<Button>(editor,"CancelTreeContent"));
                Check(!saved&&cancelled&&!save.IsEnabled,"invalid programmatic save is refused and Cancel is available");
            }finally{window.Close();Pump();}
        }
        var grow=library.NewDraft();
        var template=library.Load().First(t=>t.IsNative&&t.Data["seasons"]?["seasons"]?.GetValue<bool>()==true);
        library.ImportAsset(grow,"model",template.ModelPath);
        string twoMaterials=Path.Combine(Directory.GetParent(library.RuntimeRoot)!.FullName,"imports","tree_inspector.mtl");
        File.WriteAllText(twoMaterials,"$SUBMATERIAL leaves\n$TEXTURE_MTL 0 leaves.dds\n$SUBMATERIAL bark\n"+
            "$TEXTURE_MTL 0 leaves.dds\n$TEXTURE_MTL 1 leaves.dds\n$END\n$SUBMATERIAL ignored\n");
        library.ImportAsset(grow,"material",twoMaterials);
        using(var editor=new TreeContentEditor(library,grow,_=>saved=true,()=>{},()=>Task.FromResult(true),headless:true)){
            var window=new Window{Width=850,Height=760,Content=editor};window.Show();Pump();
            try{
                var picker=Find<ComboBox>(editor,"TreeSubmaterial");
                Check(picker.Items.Count==2,"tree material list stops at the game's first END");
                picker.SelectedItem="bark";Pump();
                Check(editor.GetVisualDescendants().OfType<TextBlock>().Any(label=>label.Text=="Bump"&&label.IsEffectivelyVisible),
                    "the selected tree submaterial shows its slot 1 bump map");
                Click(Find<Button>(editor,"EditCatalogueTexture"));
                var textureDialog=window.OwnedWindows.OfType<CatalogueModelImportDialog>().Single();
                CatalogueTitleBarTests.WaitFor(()=>Equals(Find<ComboBox>(textureDialog,"ImportSubmaterial").SelectedItem,"bark"),
                    "the selected bark submaterial");
                Check(Find<ComboBox>(textureDialog,"ImportSubmaterial").Items.Count==2,"tree texture editing stops at the first END");
                Click(Find<Button>(textureDialog,"CancelModelImport"));
                Check(grow.Assets["material"]==twoMaterials,"cancelling texture editing must retain the source material");
                Find<Expander>(editor,"TreeCataloguePreviews").IsExpanded=true;Pump();
                var save=Find<Button>(editor,"SaveTreeContent");CatalogueTabTests.Details(editor);
                Check(!save.IsEnabled,"nameless Grow-only tree cannot save");
                Check(ToolTip.GetShowOnDisabled(save) && AutomationProperties.GetHelpText(save)?.Contains("name")==true,
                    "Save explains which field is still required");
                Find<TextBox>(editor,"TreeContentName").Text="Evergreen";Pump();
                Check(save.IsEnabled,"a named tree with only a Grow material needs no seasonal or preview files");
                CatalogueTabTests.Appearance(editor);
                var seasonal=Find<CheckBox>(editor,"TreeSeasonal");seasonal.IsChecked=true;Pump();
                Check(!save.IsEnabled,"missing Fall and Winter prevent seasonal tree save");
                Check(Badge(editor,"Fall season").IsEffectivelyVisible&&Badge(editor,"Winter season").IsEffectivelyVisible&&
                    !Badge(editor,"Grow season").IsVisible,"missing enabled seasons are marked independently");
                Click(Find<ToggleButton>(editor,"CatalogueSeasonFall"));
                var editTexture=Find<Button>(editor,"EditCatalogueTexture");
                Check(!editTexture.IsEnabled && AutomationProperties.GetHelpText(editTexture)?.Contains("Fall")==true,
                    "texture editing identifies the missing material for the selected season");
                Check(AutomationProperties.GetHelpText(Find<Button>(editor,"GenerateTreePreview"))?.Contains("Fall")==true,
                    "capture help names the missing material for the selected season");
                Check(Badge(editor,"Fall material").IsEffectivelyVisible,"selecting a marked season exposes its missing material");
                Click(Find<Button>(editor,"ChooseTree_model"));
                var import=window.OwnedWindows.OfType<CatalogueModelImportDialog>().Single();
                import.PickFile=options=>Task.FromResult<string?>(options.Title=="Import model"?template.ModelPath:template.MaterialPath);
                Click(Find<Button>(import,"ImportModelFile"));
                CatalogueTitleBarTests.WaitFor(()=>Find<Button>(import,"ImportMaterialFile").IsEnabled,"the tree model import");
                Click(Find<Button>(import,"ImportMaterialFile"));
                CatalogueTitleBarTests.WaitFor(()=>Find<Button>(import,"SaveModelImport").IsEnabled,"the tree material import");
                Click(Find<Button>(import,"SaveModelImport"));
                CatalogueTitleBarTests.WaitFor(()=>grow.Assets.ContainsKey("material_fall"),"the Fall material in the tree draft");
                Check(grow.Assets["material"]==twoMaterials&&Find<TextBlock>(editor,"TreeAsset_material_fall").Text==Path.GetFileName(grow.Assets["material_fall"])&&
                    library.RequiredAssetIssues(grow).Keys.SequenceEqual(["material_winter"])&&!save.IsEnabled,
                    "Change model sets the selected Fall material, preserves Grow and leaves only Winter required");
                seasonal.IsChecked=false;Pump();
                Check(save.IsEnabled,"disabling seasonal materials removes their requirements");
                library.ImportAsset(grow,"material_winter",template.MaterialPath);seasonal.IsChecked=true;Pump();
                Check(save.IsEnabled,"all three valid seasons enable save");
                Check(ToolTip.GetTip(save)==null && ToolTip.GetTip(Find<Button>(editor,"GenerateTreePreview"))==null,
                    "ready actions clear their disabled explanations");
                var variations=Find<NumericUpDown>(editor,"TreeValue_billboard_variations");variations.Value=1.5m;Pump();
                Check(!save.IsEnabled&&Badge(editor,"Billboard variations").IsEffectivelyVisible,"invalid billboard count marks its own field and blocks save");
                variations.Value=1m;Pump();Check(save.IsEnabled,"repairing the count clears the last issue");
                Click(Find<Button>(editor,"CancelTreeContent"));
            }finally{window.Close();Pump();}
        }
        Check(!saved&&File.ReadAllBytes(registry).SequenceEqual(catalogue)&&
            Directory.GetFiles(trees,"*",SearchOption.AllDirectories).Order().SequenceEqual(files.Order()),
            "incomplete saves, cancellation and season toggling publish no catalogue or asset files");
    }
    static void Pump()=>Dispatcher.UIThread.RunJobs();
    static T Find<T>(Control parent,string name) where T:Control =>
        parent.GetVisualDescendants().OfType<T>().Single(control=>control.Name==name);
    static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(); }
    static void Check(bool value,string message){if(!value)throw new IOException("Tree editor test failed: "+message);}
}
