using WorldOverhaul.BuildingEditor.Ui;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using Avalonia;
using Avalonia.Automation;
using Avalonia.VisualTree;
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

internal sealed class RoadContentEditorDialog : CatalogueEditorWindow
{
    private readonly RoadContentLibrary library;
    private readonly RoadContentDraft draft;
    private readonly string runtime;
    private readonly RoadAssetModelViewer viewer=new(pointControlsInViewer:false){Name="ContentViewer"};
    private readonly Image previewImage=new(){Name="SelectedContentPreview",Height=110,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left};
    private Avalonia.Media.Imaging.Bitmap? previewBitmap,topBitmap;
    private readonly Image topImage=new(){Name="ContentTopPreview",Height=110,Stretch=Stretch.Uniform};
    private readonly TextBox name,description,set,category,model,material,preview,previewTop;
    readonly ComboBox season=new(){Name="ContentSeason",ItemsSource=new[]{"grow","harvest","winter"},SelectedIndex=0};
    bool changingAppearance;
    private readonly TextBlock error=new(){Name="RoadContentError",Foreground=Brush.Parse("#9C352A"),TextWrapping=TextWrapping.Wrap};
    private readonly CatalogueEditorLayout layout;
    private readonly CatalogueCompletion? completion;
    private readonly Control? eraSelector;
    private readonly CheckBox? useMid;
    private readonly Button save;
    private readonly StackPanel assets=new(){Spacing=8};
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
    internal bool RequiresSharedSaveConfirmation=>draft.Existing!=null;

    internal RoadContentEditorDialog(RoadContentLibrary library,RoadContentDraft draft,string runtime)
    {
        this.library=library;this.draft=draft;this.runtime=runtime;
        NativeViewerViewport.SetCloseEditorOnInitializationFailure(this,()=>{closingApproved=true;Close(false);});
        bool lights=draft.Kind==RoadContentKind.Lights;
        Name="RoadContentEditorDialog";Title=(draft.Existing==null?"Add ":"Edit ")+ContentNoun;
        Background=Brush.Parse("#F0E9D8");Foreground=Brush.Parse("#302D26");FontSize=14;
        name=Box("ContentName",S("name"));description=Box("ContentDescription",S("description"));set=Box("ContentSet",S("set"));category=Box("ContentCategory",S("category"));category.IsReadOnly=draft.Existing!=null||RoadContentLibrary.IsPole(draft.Kind);previewTop=Box("ContentPreviewTop",draft.PreviewTopPath);
        model=Box("ContentModel",draft.ModelPath);material=Box("ContentMaterial",draft.MaterialPath);preview=Box("ContentPreview",draft.PreviewPath);
        var cancel=Button("Cancel",()=>Close(false),"secondaryAction");cancel.Name="CancelRoadContent";
        if(draft.Existing==null)completion=new CatalogueCompletion();
        save=Button("Save changes",()=>_=Save(),"saveAction");save.Name="SaveRoadContent";
        var identity=new StackPanel{Spacing=8};
        var nameField=Mark("Name",Field("Name",name),()=>RoadContentRequirements.Name(name.Text));
        var setField=Field("Set",set);
        if(draft.Existing==null||draft.Data.ContainsKey("category")){
            identity.Children.Add(nameField);
            identity.Children.Add(Pair(setField,Field("Category",category)));
        }else identity.Children.Add(Pair(nameField,setField));
        identity.Children.Add(Field("Description",description));
        var details=new StackPanel{Spacing=10};
        details.Children.Add(Panel(identity));details.Children.Add(Panel(Mark("Construction",construction,()=>RoadContentRequirements.Recipe(draft.Active))));
        if(lights)details.Children.Add(Label(RequiresSharedSaveConfirmation?"Saving updates this light and all definitions using it after confirmation.":"Save creates a new light in your catalogue."));
        assets.Children.Add(TitleText("Model and material"));
        assets.Children.Add(FileField("Model (NMF, OBJ or GLB)",model,"*.nmf","model",()=>RefreshModel()));
        bool seasonal=Appearances.Any(a=>a.Data["material_variants"] is JsonObject);
        if(seasonal){assets.Children.Add(Field("Material season",season));season.SelectionChanged+=(_,_)=>{if(changingAppearance||season.SelectedItem is not string selected)return;Sync();draft.SelectSeason(selected);SetAsset(material,draft.MaterialPath);RefreshModel();};}
        assets.Children.Add(FileField("MTL material",material,"*.mtl","material",()=>RefreshModel()));
        assets.Children.Add(Label("Diffuse (slot 0) required. Missing specular/bump use blank textures. Keep DDS files beside the MTL."));
        assets.Children.Add(FileField("Preview image (PNG)",preview,"*.png","preview",RefreshPreview));
        var capture=Button("Generate preview",()=>Capture(),"saveAction");capture.Name="GenerateContentPreview";capture.HorizontalAlignment=HorizontalAlignment.Right;assets.Children.Add(capture);
        assets.Children.Add(Pair(Field("Front preview",previewImage),Field("Authored road top view",topImage)));
        assets.Children.Add(FileField("Top preview (PNG)",previewTop,"*.png","top preview",()=>{draft.PreviewTopPath=AssetPath(previewTop);RefreshPreview();}));
        assets.Children.Add(Label("Authored top previews are preserved. Import a calibrated 20 pixels/metre PNG with its transparent margins and base marker."));
        if(draft.Kind==RoadContentKind.Barriers)barrierPreview=new CatalogueBarrierPreview(viewer);
        bool hasObjectSettings=lights||barrierPreview!=null||RoadContentLibrary.IsPole(draft.Kind)||draft.Kind==RoadContentKind.TreeHoles;
        materialControls=new CatalogueModelMaterialControls(library,draft,RefreshModel);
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
        Control? settings=RoadContentLibrary.IsPole(draft.Kind)?Mark("Overhead wire height",objectSettings,()=>RoadContentRequirements.WireHeight(draft.Active)):
            hasObjectSettings?objectSettings:null;
        layout=new CatalogueEditorLayout(Title,save,cancel,assets,viewer,details,adjustments:Advanced("Material adjustments",materialControls),
            objectSettings:settings,eraSelector:appearanceControls,status:error);
        Content=layout;
        name.TextChanged+=(_,_)=>RefreshCompletion();
        viewer.LampPositionChanged+=(index,point)=>{
            if(draft.ActiveData["lamps"] is JsonArray data&&index<data.Count){data[index]!["offset_x"]=(double)point.X;data[index]!["offset_y"]=(double)point.Y;data[index]!["offset_z"]=(double)point.Z;}
        };
        viewer.LampAdded+=(point,radius)=>{
            if(draft.ActiveData["lamps"] is not JsonArray)draft.ActiveData["lamps"]=new JsonArray();
            draft.ActiveData["lamps"]!.AsArray().Add(new JsonObject{["offset_x"]=(double)point.X,["offset_y"]=(double)point.Y,["offset_z"]=(double)point.Z,["radius"]=(double)radius,["color"]=new JsonArray(255,255,255),["strength"]=1});UpdateLampAppearance();RefreshLampAppearance();
        };
        viewer.LampRemoved+=index=>{if(draft.ActiveData["lamps"] is JsonArray data&&index<data.Count)data.RemoveAt(index);UpdateLampAppearance();RefreshLampAppearance();};
        viewer.LampRadiusChanged+=(index,radius)=>{
            if(draft.ActiveData["lamps"] is JsonArray lampData&&index<lampData.Count)lampData[index]!["radius"]=(double)radius;
        };
        ShowAppearance();baseline=Signature();
        Closing+=(_,e)=>{if(busy){e.Cancel=true;return;}if(!closingApproved&&Signature()!=baseline){e.Cancel=true;if(!asking)_=ConfirmDiscard();}};
        Closed+=(_,_)=>{closed=true;foreach(var import in modelImports)import.Dispose();foreach(var editor in recipeEditors.Values)editor.Dispose();materialControls.Dispose();viewer.Dispose();previewBitmap?.Dispose();topBitmap?.Dispose();foreach(var path in generatedPreviews)if(File.Exists(path))File.Delete(path);};
    }

    private string S(string key)=>draft.Data[key]?.GetValue<string>()??"";
    private string ContentNoun=>draft.Kind switch {RoadContentKind.Lights=>"light",RoadContentKind.TreeHoles=>"tree hole",RoadContentKind.Props=>"furniture",RoadContentKind.TramPoles=>"tram pole",RoadContentKind.TrolleyPoles=>"trolley pole",_=>"barrier"};
    private IEnumerable<RoadContentDraft> Appearances=>draft.Eras.Count>0?draft.Eras.Values:new[]{draft};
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
        assets.IsEnabled=materialControls.IsEnabled=objectSettings.IsEnabled=construction.IsEnabled=!draft.UsingMid;
        viewer.AllowLampEditing=draft.Kind==RoadContentKind.Lights&&!draft.UsingMid;
        SetAsset(model,draft.ModelPath);SetAsset(material,draft.MaterialPath);
        SetAsset(preview,draft.PreviewPath);SetAsset(previewTop,draft.PreviewTopPath);
        changingAppearance=true;season.SelectedItem=draft.Active.SelectedSeason;changingAppearance=false;
        RefreshModel();RefreshPreview();RefreshObjectSettings();RefreshConstruction();
        RefreshCompletion();
    }
    private Control Mark(string label,Control content,Func<string?> issue)=>completion?.Field(label,content,issue)??content;
    private void RefreshCompletion()
    {
        if(completion==null)return;
        completion.Refresh();
        bool ready=RoadContentRequirements.Name(name.Text)==null&&(draft.Eras.Count>0||RoadContentRequirements.Appearance(draft)==null);
        foreach(var era in draft.Eras.Keys.Where(key=>key!="default")){
            string? issue=RoadContentRequirements.Era(draft,era);
            CatalogueEditorLayout.SetAppearanceIssue(eraSelector,era,issue);
            ready&=issue==null;
        }
        save.IsEnabled=!busy&&!completion.HasIssues&&ready;
    }
    private static TextBox Box(string id,string value)=>new(){Name=id,Text=value,FontSize=13,MinHeight=32,Padding=new(8,4),HorizontalAlignment=HorizontalAlignment.Stretch};
    private static TextBlock Label(string text)=>new(){Text=text,TextWrapping=TextWrapping.Wrap,FontSize=12};
    private static TextBlock TitleText(string text)=>new(){Text=text,FontSize=16,FontWeight=FontWeight.SemiBold};
    private static Border Panel(Control content)=>new(){Background=Brush.Parse("#F8F3E8"),BorderBrush=Brush.Parse("#C9BFA4"),BorderThickness=new(1),Padding=new(10),Child=content};
    private static Button Button(string text,Action action,string? style=null){var b=new Button{Content=text,Classes={"editorAction"},Padding=new(9,5),MinHeight=32,FontSize=13};if(style!=null)b.Classes.Add(style);b.Click+=(_,_)=>action();return b;}
    private static NumericUpDown Number(string id,double value,double min,double max)=>new(){Name=id,Value=(decimal)Math.Clamp(value,min,max),Minimum=(decimal)min,Maximum=(decimal)max,Increment=.1m,FormatString="0.###",HorizontalAlignment=HorizontalAlignment.Stretch};
    private Control FileField(string title,TextBox box,string pattern,string asset,Action? changed=null)
    {
        string path=box.Text??"";box.Tag=path;box.Text=Path.GetFileName(path);box.IsReadOnly=true;
        AutomationProperties.SetName(box,title);
        var grid=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=8};grid.Children.Add(box);
        var browse=Button("Browse…",()=>{},"secondaryAction");browse.Name="ChooseContent"+asset;
        AutomationProperties.SetName(browse,"Choose "+asset);browse.Click+=(_,_)=>_=Pick();
        Grid.SetColumn(browse,1);grid.Children.Add(browse);
        return Mark(title,Field(title,grid),()=>box==model?RoadContentRequirements.Model(draft.Active):
            box==material?RoadContentRequirements.Material(draft.Active):
            box==preview?RoadContentRequirements.Preview(draft.Active):RoadContentRequirements.Top(draft.Active));
        async Task Pick(){try{
            if(box==model){
                var imported=await ModelImportDialog.PickAsync(this,allowAnimations:false);if(imported==null)return;
                if(closed){imported.Dispose();return;}modelImports.Add(imported);
                if(imported.MaterialPath is string generatedMaterial){library.ValidateMaterial(generatedMaterial);CatalogueMaterialTuning.Clear(draft.ActiveData,draft.Active.MaterialRole);draft.Active.MaterialImported=true;SetAsset(material,generatedMaterial);}
                SetAsset(model,imported.ModelPath);error.Text="";changed?.Invoke();return;
            }
            var options=new FilePickerOpenOptions{Title="Select "+title,AllowMultiple=false,FileTypeFilter=[new FilePickerFileType(title){Patterns=[pattern]}]};
            string? directory=Path.GetDirectoryName(AssetPath(box));if(directory!=null&&Directory.Exists(directory))options.SuggestedStartLocation=await StorageProvider.TryGetFolderFromPathAsync(directory);
            var files=await StorageProvider.OpenFilePickerAsync(options);if(files.Count==0)return;
            string selected=files[0].TryGetLocalPath()??"";
            if(box==material){library.ValidateMaterial(selected);CatalogueMaterialTuning.Clear(draft.ActiveData,draft.Active.MaterialRole);draft.Active.MaterialImported=true;}
            if(box==preview||box==previewTop){using var check=new Avalonia.Media.Imaging.Bitmap(selected);}
            SetAsset(box,selected);error.Text="";changed?.Invoke();
        }catch(Exception ex){error.Text=ex.Message;}}
    }
    private static string AssetPath(TextBox box)=>box.Tag as string??"";
    private static void SetAsset(TextBox box,string path){box.Tag=path;box.Text=Path.GetFileName(path);}
    private void RefreshPreview()
    {
        draft.PreviewPath=AssetPath(preview);draft.PreviewTopPath=AssetPath(previewTop);
        previewImage.Source=null;previewBitmap?.Dispose();previewBitmap=null;
        try{if(File.Exists(AssetPath(preview))){previewBitmap=new Avalonia.Media.Imaging.Bitmap(AssetPath(preview));previewImage.Source=previewBitmap;}}
        catch(Exception ex){error.Text="Preview image could not be loaded: "+ex.Message;}
        previewImage.IsVisible=previewBitmap!=null;
        topImage.Source=null;topBitmap?.Dispose();topBitmap=null;
        try{if(File.Exists(draft.PreviewTopPath)){topBitmap=new Avalonia.Media.Imaging.Bitmap(draft.PreviewTopPath);topImage.Source=topBitmap;}}
        catch(Exception ex)when(ex is IOException or ArgumentException){error.Text="Top preview image could not be loaded: "+ex.Message;}
        RefreshCompletion();
    }
    private void RefreshLamps()
    {
        var lamps=draft.ActiveData["lamps"] as JsonArray;
        double Value(JsonNode? lamp,string key)=>lamp?[key]?.Deserialize<double>()??0;
        viewer.SetLampOffsets((lamps??new JsonArray()).Select(l=>new Vector3((float)Value(l,"offset_x"),(float)Value(l,"offset_y"),(float)Value(l,"offset_z"))));
        viewer.SetLampRadii((lamps??new JsonArray()).Select(l=>(float)Value(l,"radius")));UpdateLampAppearance();
    }
    private void RefreshLampAppearance()
    {
        objectSettings.Children.Clear();objectSettings.Children.Add(TitleText("Lamps"));
        objectSettings.Children.Add(viewer.PointControls);
        int index=0;
        foreach(var lamp in draft.ActiveData["lamps"]?.AsArray().OfType<JsonObject>()??Enumerable.Empty<JsonObject>()){
            int number=++index;
            objectSettings.Children.Add(Label("Lamp "+number));
            var row=new Grid{ColumnDefinitions=new("*,*,*,*"),ColumnSpacing=6};
            for(int component=0;component<3;component++){
                int channel=component;var control=Number($"Lamp{number}Colour{channel}",lamp["color"]?[channel]?.GetValue<int>()??255,0,255);control.Increment=1;control.ShowButtonSpinner=false;
                control.ValueChanged+=(_,_)=>{if(control.Value is decimal value){lamp["color"]??=new JsonArray(255,255,255);lamp["color"]![channel]=(int)value;UpdateLampAppearance();}};
                var field=Field(new[]{"Red","Green","Blue"}[channel],control);Grid.SetColumn(field,channel);row.Children.Add(field);
            }
            var strength=Number($"Lamp{number}Strength",lamp["strength"]?.Deserialize<double>()??1,1,5);strength.ShowButtonSpinner=false;
            strength.ValueChanged+=(_,_)=>{if(strength.Value is decimal value){lamp["strength"]=(double)value;UpdateLampAppearance();}};
            var strengthField=Field("Strength",strength);Grid.SetColumn(strengthField,3);row.Children.Add(strengthField);
            objectSettings.Children.Add(row);
        }
    }
    private void UpdateLampAppearance()
    {
        var lamps=draft.ActiveData["lamps"] as JsonArray??new JsonArray();
        viewer.SetLampAppearance(lamps.Select(l=>new NativeViewerColor((l?["color"]?[0]?.GetValue<int>()??255)/255f,(l?["color"]?[1]?.GetValue<int>()??255)/255f,(l?["color"]?[2]?.GetValue<int>()??255)/255f)),lamps.Select(l=>(float)(l?["strength"]?.Deserialize<double>()??1)));
    }
    private void RefreshConstruction()
    {
        construction.Children.Clear();
        if(!recipeEditors.TryGetValue(draft.ActiveData,out var editor)){
            editor=new CatalogueRecipeEditor(draft.ActiveData,draft.Eras.Count>0?"Construction · "+draft.SelectedEra:"Construction",Directory.GetParent(runtime)!.FullName,()=>draft.SelectedEra);
            if(completion!=null)editor.Changed+=RefreshCompletion;
            recipeEditors.Add(draft.ActiveData,editor);
        }
        editor.RefreshTotals();construction.Children.Add(editor);
    }
    private void RefreshObjectSettings()
    {
        objectSettings.Children.Clear();
        if(barrierPreview!=null){objectSettings.Children.Add(barrierPreview);return;}
        if(draft.Kind==RoadContentKind.Lights){RefreshLampAppearance();return;}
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
        materialControls.RefreshSelection();
        viewer.IsVisible=File.Exists(draft.ModelPath);
        viewer.VerticalOffset=(float)(draft.ActiveData["verticalOffset"]?.Deserialize<double>()??0);
        try{if(File.Exists(draft.ModelPath))viewer.LoadModel(draft.ModelPath,string.IsNullOrWhiteSpace(draft.MaterialPath)?null:draft.MaterialPath,Path.Combine(Path.GetDirectoryName(runtime)!,"media_soviet"),string.IsNullOrWhiteSpace(draft.MaterialPath)?null:library.MaterialText(draft),library.NormalMaps(draft));}
        catch(Exception ex)when(ex is IOException or ArgumentException){viewer.ClearModel();error.Text="Model preview unavailable: "+ex.Message;}
        barrierPreview?.UpdateModel(draft);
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
            if(bytes==null){error.Text=viewer.Error??"Choose a model and wait for the preview, or choose a PNG file.";return;}
            try{
                generatedPreview=Path.Combine(Path.GetTempPath(),"wo-content-preview-"+Guid.NewGuid().ToString("N")+".png");generatedPreviews.Add(generatedPreview);File.WriteAllBytes(generatedPreview,bytes);appearance.PreviewPath=generatedPreview;
                if(ReferenceEquals(appearance,draft.Active)){
                    SetAsset(preview,generatedPreview);RefreshPreview();var choose=this.GetVisualDescendants().OfType<Button>().FirstOrDefault(b=>b.Name=="ChooseContentpreview");if(choose!=null)choose.Content="Change preview";
                }
                error.Text="Preview captured.";
            }catch(Exception ex){error.Text=ex.Message;}
        });
    }
    private void Sync()
    {
        draft.Data["name"]=name.Text?.Trim()??"";
        if(draft.Data.ContainsKey("description")||!string.IsNullOrEmpty(description.Text))draft.Data["description"]=description.Text??"";
        if(draft.Data.ContainsKey("set")||!string.IsNullOrEmpty(set.Text))draft.Data["set"]=set.Text??"";
        if(draft.Existing==null){if(!string.IsNullOrWhiteSpace(category.Text))draft.Data["category"]=category.Text.Trim();else draft.Data.Remove("category");}
        
        draft.ModelPath=AssetPath(model);draft.MaterialPath=AssetPath(material);draft.PreviewPath=AssetPath(preview);draft.PreviewTopPath=AssetPath(previewTop);if(draft.ActiveData["material_variants"] is JsonObject)draft.Active.SelectSeason(draft.Active.SelectedSeason);
    }
    private string Signature(){Sync();return draft.Data.ToJsonString()+string.Join("|",Appearances.Select(e=>e.UseMid+"|"+e.ModelPath+"|"+(e.SeasonalMaterials.Count==0?e.MaterialPath:string.Join(";",e.SeasonalMaterials.OrderBy(p=>p.Key).Select(p=>p.Key+"="+p.Value.Path)))+"|"+e.PreviewPath+"|"+e.PreviewTopPath));}
    private async Task Save()
    {
        if(busy)return;Sync();RefreshCompletion();if(!save.IsEnabled)return;
        busy=true;layout.IsEnabled=false;error.Text="Validating and saving…";
        try{
            if(RequiresSharedSaveConfirmation&&!await ConfirmSave()){error.Text="";return;}
            SavedEntry=await Task.Run(()=>library.Save(draft,RequiresSharedSaveConfirmation));closingApproved=true;busy=false;Close(true);
        }catch(Exception ex){error.Text=ex.Message;}finally{busy=false;layout.IsEnabled=true;if(!closed){RefreshModel();RefreshPreview();}}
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
