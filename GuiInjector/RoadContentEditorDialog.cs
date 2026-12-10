using WorldOverhaul.BuildingEditor.Formats.Convert;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Text.Json;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;
using static WorldOverhaul.Injector.CatalogueEditorFields;

namespace WorldOverhaul.Injector;

internal sealed partial class RoadContentEditorDialog : CatalogueEditorWindow
{
    private readonly RoadContentLibrary library;
    private readonly RoadContentDraft draft;
    private readonly string runtime;
    private readonly RoadAssetModelViewer viewer;
    private readonly Image previewImage=new(){Name="SelectedContentPreview",Height=52,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left};
    private Avalonia.Media.Imaging.Bitmap? previewBitmap,topBitmap;
    private readonly Image topImage=new(){Name="ContentTopPreview",Height=52,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left};
    private readonly TextBox name,description,category,preview,previewTop;
    private readonly TextBlock materialFile=new(){Name="ContentMaterial",TextTrimming=TextTrimming.CharacterEllipsis};
    readonly ComboBox season=new(){Name="ContentSeason",ItemsSource=new[]{"grow","harvest","winter"},SelectedIndex=0};
    bool changingAppearance;
    private readonly CatalogueNotificationArea notifications=new();
    private string? modelPreviewIssue,imagePreviewIssue;
    private readonly CatalogueEditorLayout layout;
    private readonly CatalogueCompletion? completion;
    private readonly Control? eraSelector;
    private readonly CheckBox? useMid;
    private readonly Button save;
    private readonly StackPanel assets=new(){Spacing=8};
    private readonly List<Button> appearanceActions=[];
    private readonly Button? capturePreview;
    private const string InheritedAppearanceHelp="Clear Use Mid appearance to edit this era, or select Mid to change the shared appearance.";
    private readonly CatalogueModelMaterialControls materialControls;
    private readonly CatalogueBarrierPreview? barrierPreview;
    private readonly StackPanel objectSettings=new(){Spacing=6}, construction=new(){Spacing=6};
    private readonly Dictionary<JsonObject,CatalogueRecipeEditor> recipeEditors=new();
    private string baseline="";
    private bool busy,closingApproved,asking,closed;
    private int previewVersion;
    private string? generatedPreview;
    private readonly List<string> generatedPreviews=new();
    private readonly List<ModelImportFiles> modelImports=new();
    internal RoadContentEntry? SavedEntry {get;private set;}
    internal Func<RoadContentDraft,Task<LightPreviewImages>>? CaptureLightAppearance {get;set;}
    internal bool RequiresSharedSaveConfirmation=>draft.Existing!=null;

    internal RoadContentEditorDialog(RoadContentLibrary library,RoadContentDraft draft,string runtime)
    {
        this.library=library;this.draft=draft;this.runtime=runtime;
        NativeViewerViewport.SetCloseEditorOnInitializationFailure(this,()=>{closingApproved=true;Close(false);});
        bool lights=draft.Kind==RoadContentKind.Lights;
        viewer=new(pointControlsInViewer:false, initialLighting:lights?NativeViewerLighting.Night:NativeViewerLighting.Day){Name="ContentViewer",ShowModelAxes=lights};
        Name="RoadContentEditorDialog";Title=(draft.Existing==null?"Add ":"Edit ")+ContentNoun;
        Background=Brush.Parse("#F0E9D8");Foreground=Brush.Parse("#302D26");FontSize=14;
        name=Box("ContentName",S("name"));description=Box("ContentDescription",S("description"));category=Box("ContentCategory",S("category"));category.IsReadOnly=draft.Existing!=null||RoadContentLibrary.IsPole(draft.Kind);previewTop=Box("ContentPreviewTop",draft.PreviewTopPath);
        preview=Box("ContentPreview",draft.PreviewPath);
        var cancel=Button("Cancel",()=>Close(false),"secondaryAction");cancel.Name="CancelRoadContent";
        if(draft.Existing==null)completion=new CatalogueCompletion();
        save=Button("Save changes",()=>_=Save(),"saveAction");save.Name="SaveRoadContent";
        var details=new StackPanel{Spacing=8};
        var nameField=Mark("Name",Field("Name",name),()=>RoadContentRequirements.Name(name.Text));
        var sourceField=SourceField("ContentSource",CatalogueIdentity.Source(draft.Data));
        details.Children.Add(Pair(nameField,sourceField));
        details.Children.Add(Field("Description",description));
        if(draft.Existing==null||draft.Data.ContainsKey("category"))details.Children.Add(Field("Category",category));
        details.Children.Add(Mark("Construction",construction,()=>RoadContentRequirements.Recipe(draft.Active)));
        if(lights)details.Children.Add(Label(RequiresSharedSaveConfirmation?"Saving updates this light and all definitions using it after confirmation.":"Save creates a new light in your catalogue."));
        materialControls=new CatalogueModelMaterialControls(draft,RefreshModel,CreateMaterialSource(),
            editTexture:block => _ = EditTexture(block),textureEditIssue:TextureEditIssue);
        assets.Children.Add(CreateModelPane(lights));
        assets.Children.Add(CatalogueModelHelp.FormatGuide());
        if(draft.Kind==RoadContentKind.Barriers)barrierPreview=new CatalogueBarrierPreview(viewer);
        Control? appearanceControls=null;
        if(draft.Eras.Count>0){
            eraSelector=CatalogueEditorLayout.EraSelector(draft.SelectedEra,SelectEra);
            appearanceControls=eraSelector;
            if(completion!=null){
                useMid=CatalogueEditorLayout.UseMid(selected=>{
                    Sync();
                    draft.Eras[draft.SelectedEra].UseMid=selected;
                    ShowAppearance();
                });
                appearanceControls=new StackPanel {Children={eraSelector,useMid}};
            }
        }
        Control settings;
        if(lights){
            addLamp=Button("+ Add lamp",AddLamp,"saveAction");
            addLamp.Name="AddViewerLamp";
            objectSettings.Margin=new(8);
            var lamps=CatalogueAppearanceTable.ScrollableSection("Lamps",objectSettings,addLamp);
            lamps.Name="LightLampsPanel";
            settings=lamps;
        }else{
            var previewTable=new CatalogueAppearanceTable(null,"Auto,*,Auto","Preview","File","Actions");
            capturePreview=CatalogueAppearanceTable.GeneratePreview("GenerateContentPreview",Capture);
            AddPreviewRow(previewTable,"Side",preview,"preview",previewImage,capturePreview);
            AddPreviewRow(previewTable,"Top",previewTop,"top preview",topImage);
            var body=new StackPanel{Spacing=8,Margin=new(8)};
            if(RoadContentLibrary.IsPole(draft.Kind))
                body.Children.Add(Mark("Overhead wire height",objectSettings,()=>RoadContentRequirements.WireHeight(draft.Active)));
            else if(barrierPreview!=null||draft.Kind==RoadContentKind.TreeHoles)body.Children.Add(objectSettings);
            body.Children.Add(previewTable);
            body.Children.Add(Label("For the top view, choose a PNG at 20 pixels per metre with its transparent margins and base marker."));
            settings=CatalogueAppearanceTable.ScrollableSection(draft.Kind==RoadContentKind.Props?"Previews":"Settings and previews",body);
            settings.Name="ContentSettingsPanel";
        }
        layout=new CatalogueEditorLayout(Title,save,cancel,assets,viewer,details,adjustments:materialControls,
            objectSettings:settings,eraSelector:appearanceControls,status:notifications,nextOnAppearance:true,alignSettings:true);
        Content=layout;
        name.TextChanged+=(_,_)=>RefreshCompletion();
        if(lights)viewer.PointSelected+=HighlightLampCard;
        ShowAppearance();baseline=Signature();
        Closing+=(_,e)=>{if(busy){e.Cancel=true;return;}if(!closingApproved&&Signature()!=baseline){e.Cancel=true;if(!asking)_=ConfirmDiscard();}};
        Closed+=(_,_)=>{closed=true;foreach(var import in modelImports)import.Dispose();foreach(var editor in recipeEditors.Values)editor.Dispose();materialControls.Dispose();viewer.Dispose();previewBitmap?.Dispose();topBitmap?.Dispose();foreach(var path in generatedPreviews)if(File.Exists(path))File.Delete(path);};
    }

    private string S(string key)=>draft.Data[key]?.GetValue<string>()??"";
    private string ContentNoun=>draft.Kind switch {RoadContentKind.Lights=>"light",RoadContentKind.TreeHoles=>"tree hole",RoadContentKind.Props=>"furniture",RoadContentKind.TramPoles=>"tram pole",RoadContentKind.TrolleyPoles=>"trolley pole",_=>"barrier"};
    private IEnumerable<RoadContentDraft> Appearances=>draft.Eras.Count>0?draft.Eras.Values:new[]{draft};
    private Control CreateMaterialSource()
    {
        var source=new StackPanel{Spacing=4,Margin=new(12,0,12,6)};
        if(Appearances.Any(a=>a.Data["material_variants"] is JsonObject)){
            source.Children.Add(Field("Material season",season));
            season.SelectionChanged+=(_,_)=>{
                if(changingAppearance||season.SelectedItem is not string selected)return;
                draft.SelectSeason(selected);RefreshModel();
            };
        }
        source.Children.Add(Mark("Material",Field("Material file",materialFile),()=>RoadContentRequirements.Material(draft.Active)));
        return source;
    }
    private void SelectEra(string selected)
    {
        if(selected==draft.SelectedEra)return;
        Sync();
        draft.SelectedEra=selected;
        ShowAppearance();
    }
    private void ShowAppearance()
    {
        if(useMid!=null){
            useMid.IsVisible=draft.SelectedEra is "old" or "late";
            useMid.IsChecked=draft.UsingMid;
        }
        assets.IsEnabled=objectSettings.IsEnabled=construction.IsEnabled=!draft.UsingMid;
        materialControls.IsEnabled=assets.IsEnabled;
        string? inherited=draft.UsingMid?InheritedAppearanceHelp:null;
        foreach(var action in appearanceActions){
            action.IsEnabled=!draft.UsingMid;
            CatalogueModelHelp.DisabledReason(action,inherited);
        }
        CatalogueModelHelp.DisabledReason(construction,inherited);
        viewer.AllowLampEditing=draft.Kind==RoadContentKind.Lights&&!draft.UsingMid;
        SetAsset(preview,draft.PreviewPath);SetAsset(previewTop,draft.PreviewTopPath);
        changingAppearance=true;season.SelectedItem=draft.Active.SelectedSeason;changingAppearance=false;
        RefreshModel();RefreshPreview();RefreshObjectSettings();RefreshConstruction();
        RefreshCompletion();
    }
    private Control Mark(string label,Control content,Func<string?> issue)=>completion?.Field(label,content,issue)??content;
    private void RefreshCompletion()
    {
        if(completion==null){
            save.IsEnabled=!busy;
            CatalogueModelHelp.DisabledReason(save,busy?"Wait for the catalogue entry to finish saving.":null);
            return;
        }
        completion.Refresh();
        string? missing=completion.FirstIssue??RoadContentRequirements.Name(name.Text);
        if(draft.Eras.Count==0)missing??=RoadContentRequirements.Appearance(draft);
        foreach(var era in draft.Eras.Keys.Where(key=>key!="default")){
            string? issue=RoadContentRequirements.Era(draft,era);
            CatalogueEditorLayout.SetAppearanceIssue(eraSelector,era,issue);
            if(issue!=null)missing??=char.ToUpperInvariant(era[0])+era[1..]+" era. "+issue;
        }
        notifications.SetValidationWarning(missing);
        save.IsEnabled=!busy&&missing==null;
        CatalogueModelHelp.DisabledReason(save,busy?"Wait for the catalogue entry to finish saving.":missing);
    }
    private static TextBox Box(string id,string value)=>new(){Name=id,Text=value,FontSize=13,MinHeight=32,Padding=new(8,4),HorizontalAlignment=HorizontalAlignment.Stretch};
    private static TextBlock Label(string text)=>new(){Text=text,TextWrapping=TextWrapping.Wrap,FontSize=12};
    private static TextBlock TitleText(string text)=>new(){Text=text,FontSize=16,FontWeight=FontWeight.SemiBold};
    private static Button Button(string text,Action action,string? style=null){var b=new Button{Content=text,Classes={"editorAction"},Padding=new(9,5),MinHeight=32,FontSize=13};if(style!=null)b.Classes.Add(style);b.Click+=(_,_)=>action();return b;}
    private static NumericUpDown Number(string id,double value,double min,double max)=>new(){Name=id,Value=(decimal)Math.Clamp(value,min,max),Minimum=(decimal)min,Maximum=(decimal)max,Increment=.1m,FormatString="0.###",HorizontalAlignment=HorizontalAlignment.Stretch};
    private void AddPreviewRow(CatalogueAppearanceTable table,string title,TextBox box,string asset,Image thumbnail,Button? generate=null)
    {
        string path=box.Text??"";box.Tag=path;box.Text=Path.GetFileName(path);box.IsReadOnly=true;
        box.Background=Brushes.Transparent;box.BorderThickness=default;box.Padding=default;box.Watermark="No file selected";
        AutomationProperties.SetName(box,title);
        var browse=CatalogueAppearanceTable.ActionButton("ChooseContent"+asset,"",()=>_ = Pick());
        appearanceActions.Add(browse);
        void Caption(){
            browse.Content=(string.IsNullOrEmpty(AssetPath(box))?"Add ":"Change ")+asset;
            AutomationProperties.SetName(browse,(string)browse.Content);
            ToolTip.SetTip(box,AssetPath(box));
        }
        Caption();box.TextChanged+=(_,_)=>Caption();
        var role=Mark(title,CatalogueAppearanceTable.AssetLabel(title),()=>box==preview?RoadContentRequirements.Preview(draft.Active):RoadContentRequirements.Top(draft.Active));
        Control actions=generate==null?browse:new StackPanel {Spacing=4,Children={browse,generate}};
        table.AddRow(role,new StackPanel{Children={thumbnail,box}},actions);
        async Task Pick(){try{
            var options=new FilePickerOpenOptions{Title="Select "+title+" preview",AllowMultiple=false,FileTypeFilter=[FilePickerFileTypes.ImagePng]};
            string? directory=Path.GetDirectoryName(AssetPath(box));if(directory!=null&&Directory.Exists(directory))options.SuggestedStartLocation=await StorageProvider.TryGetFolderFromPathAsync(directory);
            var files=await StorageProvider.OpenFilePickerAsync(options);if(files.Count==0)return;
            string selected=files[0].TryGetLocalPath()??"";
            using var check=new Avalonia.Media.Imaging.Bitmap(selected);
            SetAsset(box,selected);notifications.Success(Path.GetFileName(selected)+" selected.");RefreshPreview();
        }catch(Exception ex){notifications.Error(ex.Message);}}
    }
    private async Task ChooseModelAsync()
    {
        ModelImportFiles? imported=null;
        try{
            imported=await CatalogueModelImportDialog.PickAsync(this,Path.GetDirectoryName(runtime)!);
            if(imported==null||closed)return;
            string companion=imported.MaterialPath ?? throw new InvalidDataException("The imported model needs a material.");
            library.ValidateMaterial(companion);
            materialControls.FlushPending();
            var appearance=draft.Active;
            CatalogueMaterialTuning.Clear(appearance.Data,appearance.MaterialRole);
            appearance.ModelPath=imported.ModelPath;
            appearance.MaterialPath=companion;
            appearance.MaterialImported=true;
            appearance.ImportedModelMaterial=companion;
            modelImports.Add(imported);
            imported=null;
            RefreshModel();
            if(modelPreviewIssue==null)notifications.Success("Model ready. Save the catalogue entry to keep it.");
        }
        catch(Exception ex){if(!closed)notifications.Error(ex.Message);}
        finally{imported?.Dispose();}
    }

    private string? TextureEditIssue() => draft.UsingMid ? InheritedAppearanceHelp :
        !File.Exists(draft.ModelPath) ? "Choose a model to edit its textures." : null;

    private async Task EditTexture(string block)
    {
        if (closed || busy || TextureEditIssue() != null) return;
        var appearance = draft.Active;
        string role = appearance.MaterialRole, previous = appearance.MaterialPath;
        ModelImportFiles? files = null;
        try
        {
            files = await CatalogueModelImportDialog.EditTextureAsync(this, Path.GetDirectoryName(runtime)!,
                appearance.ModelPath, previous, block);
            if (closed || files == null || !ReferenceEquals(appearance, draft.Active) ||
                role != appearance.MaterialRole || previous != appearance.MaterialPath || draft.UsingMid) return;
            library.ApplyTextureEdit(draft, files.MaterialPath ?? throw new InvalidDataException("Choose a material for the model."));
            modelImports.Add(files);
            files = null;
            RefreshModel();
            if (modelPreviewIssue == null) notifications.Success("Texture updated. Save the catalogue entry to keep it.");
        }
        catch (Exception ex) { if (!closed) notifications.Error(ex.Message); }
        finally { files?.Dispose(); }
    }

    private static string AssetPath(TextBox box)=>box.Tag as string??"";
    private static void SetAsset(TextBox box,string path){box.Tag=path;box.Text=Path.GetFileName(path);ToolTip.SetTip(box,path);}
    private void RefreshPreview()
    {
        if(draft.Kind==RoadContentKind.Lights)return;
        imagePreviewIssue=null;
        draft.PreviewPath=AssetPath(preview);draft.PreviewTopPath=AssetPath(previewTop);
        previewImage.Source=null;previewBitmap?.Dispose();previewBitmap=null;
        try{if(File.Exists(AssetPath(preview))){previewBitmap=new Avalonia.Media.Imaging.Bitmap(AssetPath(preview));previewImage.Source=previewBitmap;}}
        catch(Exception ex){imagePreviewIssue="Could not load the preview image. "+ex.Message;}
        previewImage.IsVisible=previewBitmap!=null;
        topImage.Source=null;topBitmap?.Dispose();topBitmap=null;
        try{if(File.Exists(draft.PreviewTopPath)){topBitmap=new Avalonia.Media.Imaging.Bitmap(draft.PreviewTopPath);topImage.Source=topBitmap;}}
        catch(Exception ex)when(ex is IOException or ArgumentException){imagePreviewIssue??="Could not load the top preview image. "+ex.Message;}
        notifications.SetPreviewError(modelPreviewIssue??imagePreviewIssue);
        RefreshCompletion();
    }
    private void RefreshConstruction()
    {
        construction.Children.Clear();
        if(!recipeEditors.TryGetValue(draft.ActiveData,out var editor)){
            editor=new CatalogueRecipeEditor(draft.ActiveData,draft.Eras.Count>0?"Construction · "+draft.SelectedEra:"Construction",Directory.GetParent(runtime)!.FullName,draft.SelectedEra);
            if(completion!=null)editor.Changed+=RefreshCompletion;
            recipeEditors.Add(draft.ActiveData,editor);
        }
        editor.RefreshTotals();construction.Children.Add(editor);
    }
    private void RefreshObjectSettings()
    {
        if(draft.Kind==RoadContentKind.Lights){RefreshLampAppearance();return;}
        objectSettings.Children.Clear();
        if(barrierPreview!=null){objectSettings.Children.Add(barrierPreview);return;}
        if(RoadContentLibrary.IsPole(draft.Kind)){
            var appearance=draft.ActiveData;
            var height=Number("PoleWireHeight",appearance["wire_height"]?.Deserialize<double>()??RoadContentLibrary.DefaultWireHeight,0.01,1000);
            if(completion!=null&&appearance["wire_height"]==null)height.Value=null;
            height.ValueChanged+=(_,_)=>{
                if(height.Value is decimal value)appearance["wire_height"]=(double)value;
                else if(completion!=null)appearance.Remove("wire_height");
                RefreshCompletion();
            };
            objectSettings.Children.Add(Field("Overhead wire height (metres)",height));
        }
        if(draft.Kind==RoadContentKind.TreeHoles){
            var offset=Number("TreeHoleVerticalOffset",draft.ActiveData["verticalOffset"]?.Deserialize<double>()??0,-1000,1000);
            offset.ValueChanged+=(_,_)=>{if(offset.Value is decimal value){draft.ActiveData["verticalOffset"]=(double)value;RefreshModel();}};
            objectSettings.Children.Add(Field("Vertical offset (metres)",offset));
        }
    }
    private void RefreshModel(){
        previewVersion++;
        Sync();
        materialFile.Text=string.IsNullOrEmpty(draft.MaterialPath)?"No material selected":Path.GetFileName(draft.MaterialPath);
        ToolTip.SetTip(materialFile,draft.MaterialPath);
        materialControls.RefreshSelection();
        viewer.IsVisible=File.Exists(draft.ModelPath);
        if(draft.Kind==RoadContentKind.Lights)ApplyLightPosition();
        else viewer.VerticalOffset=(float)(draft.ActiveData["verticalOffset"]?.Deserialize<double>()??0);
        try{
            if(viewer.IsVisible)viewer.LoadModel(draft.ModelPath,string.IsNullOrWhiteSpace(draft.MaterialPath)?null:draft.MaterialPath,Path.Combine(Path.GetDirectoryName(runtime)!,"media_soviet"),string.IsNullOrWhiteSpace(draft.MaterialPath)?null:library.MaterialText(draft),library.NormalMaps(draft));
            modelPreviewIssue=viewer.IsVisible?viewer.Error:null;
        }
        catch(Exception ex)when(ex is IOException or ArgumentException){viewer.ClearModel();modelPreviewIssue="Could not load the model preview. "+ex.Message;}
        notifications.SetPreviewError(modelPreviewIssue??imagePreviewIssue);
        barrierPreview?.UpdateModel(draft);
        RefreshModelPane();
        if(capturePreview!=null){
            string? reason=draft.UsingMid?InheritedAppearanceHelp:
                !viewer.IsVisible||modelPreviewIssue!=null?"Choose a model that can be displayed to generate a preview.":null;
            capturePreview.IsEnabled=reason==null;
            CatalogueModelHelp.DisabledReason(capturePreview,reason);
        }
        RefreshLamps();
        RefreshCompletion();
    }
    private void Capture()
    {
        materialControls.FlushPending();
        var appearance=draft.Active;
        int version=++previewVersion;
        string capturedModel=appearance.ModelPath,capturedMaterial=appearance.MaterialPath;
        viewer.CapturePreview(bytes=>{
            if(closed||busy||version!=previewVersion||!ReferenceEquals(appearance,draft.Active)||appearance.ModelPath!=capturedModel||appearance.MaterialPath!=capturedMaterial)return;
            if(bytes==null){
                if(viewer.Error is {} problem)notifications.Error(problem);
                else notifications.Warning("Choose a model and wait for its preview, or choose a PNG file.");
                return;
            }
            try{
                generatedPreview=Path.Combine(Path.GetTempPath(),"wo-content-preview-"+Guid.NewGuid().ToString("N")+".png");generatedPreviews.Add(generatedPreview);File.WriteAllBytes(generatedPreview,bytes);appearance.PreviewPath=generatedPreview;
                notifications.Success("Preview captured. Save to keep it.");
                if(ReferenceEquals(appearance,draft.Active)){
                    SetAsset(preview,generatedPreview);RefreshPreview();
                }
            }catch(Exception ex){notifications.Error(ex.Message);}
        });
    }
    private void Sync()
    {
        draft.Data["name"]=name.Text?.Trim()??"";
        if(draft.Data.ContainsKey("description")||!string.IsNullOrEmpty(description.Text))draft.Data["description"]=description.Text??"";
        if(draft.Existing==null){if(!string.IsNullOrWhiteSpace(category.Text))draft.Data["category"]=category.Text.Trim();else draft.Data.Remove("category");}
        
        draft.PreviewPath=AssetPath(preview);draft.PreviewTopPath=AssetPath(previewTop);
        if(draft.ActiveData["material_variants"] is JsonObject)draft.Active.SelectSeason(draft.Active.SelectedSeason);
    }
    private string Signature(){Sync();return draft.Data.ToJsonString()+string.Join("|",Appearances.Select(e=>e.UseMid+"|"+e.ModelPath+"|"+e.PendingModelOrigin+"|"+(e.SeasonalMaterials.Count==0?e.MaterialPath:string.Join(";",e.SeasonalMaterials.OrderBy(p=>p.Key).Select(p=>p.Key+"="+p.Value.Path)))+"|"+e.PreviewPath+"|"+e.PreviewTopPath));}
    private async Task Save()
    {
        if(busy)return;Sync();RefreshCompletion();if(!save.IsEnabled)return;
        busy=true;layout.IsEnabled=false;RefreshCompletion();
        try{
            if(RequiresSharedSaveConfirmation&&!await ConfirmSave())return;
            var images=draft.Kind==RoadContentKind.Lights?await CaptureLightPreviews():null;
            SavedEntry=await Task.Run(()=>library.Save(draft,RequiresSharedSaveConfirmation,images));closingApproved=true;busy=false;Close(true);
        }catch(Exception ex){notifications.Error(ex.Message);}
        finally{
            busy=false;layout.IsEnabled=true;
            if(!closed){
                if(draft.Kind==RoadContentKind.Lights)RefreshCompletion();
                else {RefreshModel();RefreshPreview();}
            }
        }
    }

    private async Task<Dictionary<RoadContentDraft,LightPreviewImages>> CaptureLightPreviews()
    {
        var capture=CaptureLightAppearance;
        await using var session=capture==null?await LightPreviewCapture.StartAsync(library,runtime):null;
        capture??=appearance=>session!.CaptureAsync(appearance);
        var images=new Dictionary<RoadContentDraft,LightPreviewImages>();
        foreach(var (era,appearance) in draft.DistinctAppearances()){
            try{images.Add(appearance,await capture(appearance));}
            catch(Exception ex){throw new IOException($"Could not generate the {era} light previews. {ex.Message}",ex);}
        }
        return images;
    }
    private Task<bool> ConfirmSave()
    {
        string noun=ContentNoun;
        var dialog=new Window{Name="RoadContentSaveConfirmation",Title="Save "+noun,Width=500,SizeToContent=SizeToContent.Height,CanResize=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background};
        var cancel=Button("Cancel",()=>dialog.Close(false),"secondaryAction");cancel.Name="CancelContentSave";
        var proceed=Button("Continue",()=>dialog.Close(true),"saveAction");proceed.Name="ConfirmContentSave";
        dialog.Content=new StackPanel{Margin=new(24),Spacing=18,Children={Label($"Saving this {noun} will also update all definitions that use it, continue?"),new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,HorizontalAlignment=HorizontalAlignment.Right,Children={cancel,proceed}}}};
        return dialog.ShowDialog<bool>(this);
    }
    private async Task ConfirmDiscard()
    {
        asking=true;
        var dialog=new Window{Title="Unsaved changes",Width=460,Height=180,CanResize=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background};
        var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Children={Button("Keep editing",()=>dialog.Close(false),"secondaryAction"),Button("Discard changes",()=>dialog.Close(true),"confirmDangerAction")}};
        dialog.Content=new StackPanel{Margin=new(20),Spacing=18,Children={Label("Discard the unsaved changes to this content?"),actions}};
        bool discard=await dialog.ShowDialog<bool>(this);asking=false;if(discard){closingApproved=true;Close(false);}
    }
}
