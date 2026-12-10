using WorldOverhaul.BuildingEditor.Formats.Convert;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using static WorldOverhaul.Injector.CatalogueEditorFields;

namespace WorldOverhaul.Injector;

internal sealed class TreeContentEditor : UserControl,IDisposable
{
    readonly TreeContentLibrary library;
    readonly TreeContentDraft draft;
    readonly List<ModelImportFiles> modelImports=new();
    readonly CatalogueNotificationArea notifications=new();
    readonly Image preview=new(){MaxHeight=80,MaxWidth=120,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left};
    readonly Dictionary<string,TextBlock> assetLabels=new();
    readonly TextBlock modelSize=Label(""), modelTriangles=Label("");
    readonly Button changeModel,editTexture;
    readonly ComboBox submaterial=new(){Name="TreeSubmaterial",MinWidth=148,MinHeight=28,FontSize=13,Padding=new(7,2)};
    readonly ContentControl textureFiles=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch};
    Dictionary<string,string> submaterials=new();
    readonly NativeAssetPreview nativePreview;
    readonly Button generatePreview,save;
    readonly CatalogueCompletion? completion;
    readonly ContentControl seasonControl=new();
    Dictionary<string,string> assetIssues=new();
    string? renderingIssue;
    readonly Func<Task<byte[]>> capturePreview;
    Task<bool> seasonReady = Task.FromResult(true);
    int previewRevision;
    bool capturing;
    readonly TextBlock missingPreview=new(){HorizontalAlignment=HorizontalAlignment.Center,
        VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new(12)};
    NativeViewerSeason selectedSeason = NativeViewerSeason.Spring;
    string selectedRole = "material";
    static readonly (string Key, string Label)[] TreeSeasons =
        [("material", "Grow"), ("material_fall", "Fall"), ("material_winter", "Winter")];
    Bitmap? bitmap;bool busy,disposed;
    readonly string baseline;
    internal bool IsDirty=>baseline!=Signature();
    internal bool IsSaving=>busy;
    string Signature()=>draft.Data.ToJsonString()+string.Join("|",draft.Assets.OrderBy(p=>p.Key).Select(p=>p.Key+"="+p.Value))+(draft.GeneratedPreview==null?"":"|generated preview");
    static TextBlock Label(string text)=>new(){Text=text,TextWrapping=TextWrapping.Wrap};
    static Button ActionButton(string text,string name,Action action,string role="secondaryAction"){var b=new Button{Content=text,Name=name,Classes={"editorAction",role},Padding=new Thickness(10,5)};b.Click+=(_,_)=>action();return b;}
    internal TreeContentEditor(TreeContentLibrary library,TreeContentDraft draft,Action<TreeContentEntry> saved,Action cancelled,Func<Task<bool>> confirmShared,
        bool headless=false,Window? owner=null,Func<Task<byte[]>>? capturePreview=null)
    {
        this.library=library;this.draft=draft;
        if(draft.IsNew)completion=new CatalogueCompletion();
        save=ActionButton(draft.IsNew?"Create tree":"Save changes","SaveTreeContent",()=>{},"saveAction");
        NativeViewerViewport.SetCloseEditorOnInitializationFailure(this,cancelled);
        nativePreview=new NativeAssetPreview(Path.GetDirectoryName(library.RuntimeRoot)!,headless:headless){Name="TreeNativePreview"};
        this.capturePreview=capturePreview??nativePreview.CaptureModelPreviewAsync;
        generatePreview=CatalogueAppearanceTable.GeneratePreview("GenerateTreePreview",()=>_ = GeneratePreviewAsync());
        if (nativePreview.Viewport is {} viewport)
            viewport.Ready += client => { if (viewport.SelectedSeason != selectedSeason) seasonReady=ApplySeasonAsync(client, selectedSeason); };
        var details=new StackPanel{Spacing=8};
        if(draft.IsNew&&draft.Template?.IsNative==true)details.Children.Add(Label("Saving creates an independent local tree."));
        var name=new TextBox{Name="TreeContentName",Text=draft.Name};
        name.TextChanged+=(_,_)=>{draft.Name=name.Text??"";RefreshCompletion();};
        var nameField=Field("Name",name);
        var identity=completion?.Field("Name",nameField,()=>string.IsNullOrWhiteSpace(draft.Name)?"Enter a tree name.":null)??nameField;
        details.Children.Add(Pair(identity,SourceField("TreeContentSource",CatalogueIdentity.Source(draft.Data, nativeFallback:draft.Existing?.IsNative==true))));
        var models=new CatalogueModelTable{Name="TreeModelsTable"};
        var modelName=assetLabels["model"]=new TextBlock{Name="TreeAsset_model",FontWeight=FontWeight.SemiBold,TextWrapping=TextWrapping.Wrap};
        changeModel=CatalogueAppearanceTable.ActionButton("ChooseTree_model","Change model",()=>_ = ChooseModel());
        changeModel.HorizontalAlignment=HorizontalAlignment.Stretch;
        modelSize.Name="TreeModelSize";modelTriangles.Name="TreeModelTriangles";
        models.AddModel("model",completion?.Field("Model",modelName,()=>assetIssues.GetValueOrDefault("model"))??(Control)modelName,
            modelSize,modelTriangles,action:changeModel,rowName:"TreeModelRow");
        ShowModel();
        var previews=CatalogueAppearanceTable.Assets();
        AddPreviewRow(previews,"preview","Front preview");
        AddPreviewRow(previews,"preview_top","Top preview");
        var previewOptions=Advanced("Catalogue previews",previews);
        previewOptions.Name="TreeCataloguePreviews";
        var assets=new StackPanel{Spacing=8,Children={models,CatalogueModelHelp.FormatGuide(),previewOptions}};
        var files=new CatalogueAppearanceTable(null,"Auto,*","Season","Material file");
        var seasonRows=TreeSeasons.ToDictionary(item=>item.Key,item=>{
            Control caption=CatalogueAppearanceTable.AssetLabel(item.Label);
            caption=completion?.Field(item.Label+" material",caption,()=>assetIssues.GetValueOrDefault(item.Key))??caption;
            return files.AddRow(caption,Filename(item.Key));
        });
        var seasonal=new CheckBox{Name="TreeSeasonal",Content="Seasonal materials",IsChecked=draft.Seasonal,Margin=new(12,2)};
        editTexture=CatalogueAppearanceTable.ActionButton("EditCatalogueTexture","Edit texture",()=>_ = EditTexture());
        AutomationProperties.SetName(submaterial,"Submaterial");
        var picker=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Margin=new(12,6),
            Children={new TextBlock{Text="Submaterial",FontSize=13,VerticalAlignment=VerticalAlignment.Center},submaterial}};
        submaterial.SelectionChanged+=(_,_)=>ShowTextureFiles();
        var materials=CatalogueAppearanceTable.ScrollableSection("Material settings",
            new StackPanel{Children={seasonal,files,picker,textureFiles}},editTexture);
        materials.Name="TreeMaterialSettings";
        void SelectSeason(string role)
        {
            ++previewRevision;
            selectedRole = role;
            foreach (var (key, row) in seasonRows) row.IsVisible = key == role;
            ShowSeasonMaterial();
            RefreshPreviewVisibility();
            selectedSeason = role switch {
                "material_fall" => NativeViewerSeason.SummerFall,
                "material_winter" => NativeViewerSeason.Winter,
                _ => NativeViewerSeason.Spring
            };
            if (nativePreview.Viewport is not {} view) return;
            view.Season = selectedSeason;
            if (view.Initialization.IsCompleted && view.Client is {} client)
                seasonReady=ApplySeasonAsync(client, selectedSeason);
        }
        void RefreshSeasons()
        {
            if (!draft.Seasonal) selectedRole = "material";
            seasonControl.Content = CatalogueEditorLayout.AppearanceSelector("Season",
                draft.Seasonal ? TreeSeasons : TreeSeasons[..1], selectedRole, SelectSeason);
            SelectSeason(selectedRole);
        }
        seasonal.IsCheckedChanged+=(_,_)=>{
            draft.Seasonal=seasonal.IsChecked==true;RefreshSeasons();RefreshAssetIssues();RefreshNativePreview();
        };
        RefreshSeasons();
        Control Number(string key,string label,double min,double max,double step=0.1,int? index=null,string? explanation=null,
            List<Func<string?>>? groupIssues=null){
            var node=index==null?draft.Data[key]:draft.Data[key]?[index.Value];double value=node==null?min:TreeContentLibrary.Number(node,key);
            var control=new NumericUpDown{Name="TreeValue_"+key+(index?.ToString()??""),Minimum=(decimal)Math.Min(min,value),Maximum=(decimal)Math.Max(max,value),Increment=(decimal)step,Value=(decimal)value,HorizontalAlignment=HorizontalAlignment.Stretch};
            if(explanation!=null)ToolTip.SetTip(control,explanation);
            control.ValueChanged+=(_,_)=>{
                if(control.Value is decimal n){
                    if(index is int i)draft.Data[key]![i]=(double)n;
                    else if(key=="billboard_variations"&&n==decimal.Truncate(n))draft.Data[key]=(int)n;
                    else draft.Data[key]=(double)n;
                }else if(draft.IsNew){
                    if(index is int i)draft.Data[key]![i]=null;else draft.Data[key]=null;
                }else return;
                RefreshNativePreview();
            };
            var field=Field(label,control);
            string? Issue(){
                if(control.Value==null)return "Enter a value for "+label+".";
                try{TreeContentLibrary.ValidateRenderingValue(draft.Data,key);return null;}
                catch(IOException ex){return ex.Message;}
            }
            groupIssues?.Add(Issue);
            return completion?.Field(label,field,Issue)??field;
        }
        var values = new StackPanel { Spacing = 8, Margin = new(12,0,12,8) };
        values.Children.Add(Pair(Number("mature_height_m", "Mature height (m)", .01, 1000,
            explanation:"Sets the mature height used for lane placement. Model scale and growth are set separately."),
            Number("wind_factor", "Wind factor", 0, 100, .05)));
        values.Children.Add(Label("Mature height guides lane placement. Initial size and growth are set when placing a tree."));
        values.Children.Add(Pair(Number("scale", "Scale minimum", .01, 100, .05, 0), Number("scale", "Scale maximum", .01, 100, .05, 1)));
        values.Children.Add(Pair(Number("color", "Brightness minimum", 0, 10, .05, 0), Number("color", "Brightness maximum", 0, 10, .05, 1)));
        var colour = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 8 };
        foreach (var (index, label) in new[] { (0, "Red variation"), (1, "Green variation"), (2, "Blue variation") })
        {
            var channel = Number("color_variation", label, 0, 10, .05, index);
            Grid.SetColumn(channel, index); colour.Children.Add(channel);
        }
        values.Children.Add(colour);
        values.Children.Add(Pair(Number("billboard_distance", "Billboard distance (m)", 0, 10000, 10),
            Number("billboard_variations", "Billboard variations", 1, 5, 1, explanation:"Number of generated billboard views, from 1 to 5.")));
        var clipIssues = new List<Func<string?>>();
        Control Clip(string key, string label) => Number(key, label, -100, 100, .01,
            explanation:"Signed native clipping parameter.", groupIssues:clipIssues);
        var clips = new StackPanel { Spacing = 8, Children = {
            Pair(Clip("clip_offset_high", "High-detail clip"), Clip("clip_offset_billboard", "Billboard clip")),
            Pair(Clip("clip_offset_shot_diff", "Diffuse capture clip"), Clip("clip_offset_shot_bump", "Bump capture clip")),
            Pair(Clip("optimization_clip_x", "Optimization clip X"), Clip("optimization_clip_y", "Optimization clip Y"))
        } };
        var renderingOptions = Advanced("Rendering and clipping", clips);
        renderingOptions.Name = "TreeRenderingAdvanced";
        for(var window=owner;window!=null;window=window.Owner as Window){
            if(window is MainWindow launcher){
                launcher.RememberExpander("TreeRenderingAdvanced",renderingOptions);
                break;
            }
        }
        var clipping = completion?.Field("Rendering and clipping", renderingOptions,
            () => renderingOptions.IsExpanded ? null : clipIssues.Select(validate => validate()).FirstOrDefault(issue => issue != null)) ?? (Control)renderingOptions;
        renderingOptions.PropertyChanged += (_, e) => { if (e.Property == Expander.IsExpandedProperty) RefreshCompletion(); };
        values.Children.Add(clipping);
        var renderingSettings=CatalogueAppearanceTable.ScrollableSection("Tree settings",values);
        renderingSettings.Name="TreeSettings";
        save.Click+=async(_,_)=>{
            if(busy||capturing||disposed||!save.IsEnabled)return;
            try{
                busy=true;RefreshCompletion();
                if(!draft.IsNew&&!await confirmShared())return;
                if(disposed)return;var result=library.Save(draft);notifications.Success("Tree saved.");saved(result);
            }catch(Exception e){notifications.Error(e.Message);}finally{busy=false;if(!disposed)RefreshCompletion();}
        };
        var cancel=ActionButton("Cancel","CancelTreeContent",cancelled);
        var viewer=new Grid{Children={nativePreview,missingPreview}};
        Content=new CatalogueEditorLayout(draft.IsNew?"Create tree":"Edit tree",save,cancel,assets,viewer,
            details,adjustments:materials,objectSettings:renderingSettings,eraSelector:seasonControl,status:notifications,
            nextOnAppearance:true,alignSettings:true);
        RefreshPreview();RefreshAssetIssues();RefreshNativePreview();baseline=Signature();
    }
    async Task<bool> ApplySeasonAsync(NativeViewerClient client, NativeViewerSeason season)
    {
        try { await client.SetSeasonAsync(season); return true; }
        catch(Exception ex) { if (!disposed && selectedSeason == season) notifications.Error(ex.Message); return false; }
    }
    async Task GeneratePreviewAsync()
    {
        if(disposed||busy||capturing||missingPreview.IsVisible)return;
        int revision=previewRevision;
        capturing=true;RefreshPreviewVisibility();RefreshCompletion();
        try{
            if(nativePreview.Viewport is {} viewport && await viewport.Initialization is {} failure)
                throw new IOException("The tree viewer could not initialize.",failure);
            if(!await seasonReady||revision!=previewRevision||disposed)return;
            byte[] png=await capturePreview();
            if(disposed||revision!=previewRevision)return;
            using var stream=new MemoryStream(png,false);
            var image=new Bitmap(stream);
            preview.Source=image;bitmap?.Dispose();bitmap=image;
            draft.GeneratedPreview=png;
            assetLabels["preview"].Text="Generated preview";ToolTip.SetTip(assetLabels["preview"],null);
            notifications.Success("Preview captured. Save to keep it.");
        }catch(Exception ex){if(!disposed&&revision==previewRevision)notifications.Error(ex.Message);}
        finally{capturing=false;if(!disposed){RefreshCompletion();RefreshPreviewVisibility();}}
    }
    void ShowModel()
    {
        ShowFilename("model");
        var path=draft.Assets.GetValueOrDefault("model");
        (modelSize.Text,modelTriangles.Text)=CatalogueModelInfo.Read(path);
        changeModel.Content=path==null?"Add model":"Change model";
    }
    void ShowSeasonMaterial()
    {
        string? previous=submaterial.SelectedItem as string;
        var material=draft.Assets.GetValueOrDefault(selectedRole);
        try {
            submaterials=material==null?new():CatalogueMaterialBlocks.Read(TreeContentLibrary.ActiveMaterial(draft,material));
        } catch(Exception ex) when (ex is IOException or ArgumentException) {
            submaterials=new();notifications.Error(ex.Message);
        }
        submaterial.ItemsSource=submaterials.Keys.ToArray();
        submaterial.SelectedItem=previous!=null&&submaterials.ContainsKey(previous)?previous:submaterials.Keys.FirstOrDefault();
        submaterial.IsEnabled=submaterials.Count>0;
        CatalogueModelHelp.DisabledReason(submaterial,submaterial.IsEnabled?null:"Use the model importer to assign a material for this season.");
        ShowTextureFiles();
    }
    void ShowTextureFiles()
    {
        RefreshTextureAction();
        if(submaterial.SelectedItem is not string name||!submaterials.TryGetValue(name,out var body)){
            textureFiles.Content=new TextBlock{Text="Assign this season’s material in the model importer to see its textures.",TextWrapping=TextWrapping.Wrap,Margin=new(12,2,12,8)};
            return;
        }
        var maps=new CatalogueAppearanceTable(null,"Auto,*","Texture","File");
        foreach(System.Text.RegularExpressions.Match texture in CatalogueMaterialTuning.TextureLine.Matches(body)){
            string slot=texture.Groups["slot"].Value;
            string label=slot switch{"0"=>"Diffuse","1"=>"Bump",_=>"Slot "+slot};
            string file=texture.Groups["file"].Value.Trim().Trim('"');
            maps.AddRow(CatalogueAppearanceTable.AssetLabel(label),Label(Path.GetFileName(file)));
        }
        textureFiles.Content=maps;
    }
    TextBlock Filename(string key)
    {
        var filename=new TextBlock{Name="TreeAsset_"+key,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};assetLabels[key]=filename;
        ShowFilename(key);
        return filename;
    }
    void AddPreviewRow(CatalogueAppearanceTable table,string key,string label)
    {
        var filename=Filename(key);
        var choose=CatalogueAppearanceTable.ActionButton("ChooseTree_"+key,"Choose image",()=>_ = ChoosePreview(key));
        AutomationProperties.SetName(choose,"Choose "+label);
        Control caption=CatalogueAppearanceTable.AssetLabel(label);
        if(key!="preview"){table.AddRow(caption,filename,choose);return;}
        var image=new StackPanel{Spacing=4,Children={filename,preview}};
        var actions=new StackPanel{Spacing=4,HorizontalAlignment=HorizontalAlignment.Left,Children={choose,generatePreview}};
        table.AddRow(caption,image,actions);
    }
    void ShowFilename(string key)
    {
        string? path=draft.Assets.GetValueOrDefault(key);
        var label=assetLabels[key];
        label.Text=path==null?"Not selected":Path.GetFileName(path);
        ToolTip.SetTip(label,path);
    }
    async Task ChooseModel()
    {
        if(TopLevel.GetTopLevel(this) is not Window owner||busy||disposed)return;
        string role=selectedRole;
        try{
            var imported=await CatalogueModelImportDialog.PickAsync(owner,Path.GetDirectoryName(library.RuntimeRoot)!);
            if(imported==null)return;
            try {
                if(disposed)return;
                library.ImportModelPair(draft,imported.ModelPath,imported.MaterialPath
                    ?? throw new InvalidDataException("The imported model needs a material."),role);
                modelImports.Add(imported);
                imported=null;
            } finally { imported?.Dispose(); }
            ShowModel();ShowFilename(role);ShowSeasonMaterial();
            RefreshAssetIssues();RefreshNativePreview();
            notifications.Success("Model ready. Save the catalogue entry to keep it.");
        }catch(Exception e){RefreshAssetIssues();notifications.Error(e.Message);}
    }
    void RefreshTextureAction()
    {
        string? reason = busy ? "A tree save is in progress." : capturing ? "Wait for the tree preview to finish."
            : !draft.Assets.ContainsKey("model") ? "Choose a tree model first."
            : !draft.Assets.ContainsKey(selectedRole) ? "Choose the " + TreeSeasons.First(s => s.Key == selectedRole).Label + " material first."
            : submaterial.SelectedItem is not string block || !submaterials.ContainsKey(block) ? "Choose a submaterial first." : null;
        editTexture.IsEnabled = reason == null;
        CatalogueModelHelp.DisabledReason(editTexture, reason);
    }

    async Task EditTexture()
    {
        if (disposed || !editTexture.IsEffectivelyEnabled || TopLevel.GetTopLevel(this) is not Window owner ||
            submaterial.SelectedItem is not string block) return;
        string role = selectedRole;
        ModelImportFiles? result = null;
        try
        {
            result = await CatalogueModelImportDialog.EditTextureAsync(owner, Path.GetDirectoryName(library.RuntimeRoot)!,
                draft.Assets["model"], draft.Assets[role], block, treeMaterial: true);
            if (disposed || result == null) return;
            library.ImportSeasonMaterial(draft, role, result.MaterialPath ?? throw new InvalidDataException("A tree material is required."));
            modelImports.Add(result);
            result = null;
            ShowFilename(role);
            ShowSeasonMaterial();
            RefreshAssetIssues();
            RefreshNativePreview();
            notifications.Success("Material updated. Save the tree to keep it.");
        }
        catch (Exception ex) { if (!disposed) notifications.Error(ex.Message); }
        finally { result?.Dispose(); }
    }
    async Task ChoosePreview(string key)
    {
        var top=TopLevel.GetTopLevel(this);if(top==null||busy||disposed)return;
        try{
            var result=await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{Title="Choose tree "+key.Replace('_',' '),AllowMultiple=false,FileTypeFilter=[new FilePickerFileType("Preview images"){Patterns=["*.png","*.dds"]}]});
            if(disposed||result.Count==0)return;
            library.ImportAsset(draft,key,result[0].TryGetLocalPath()??throw new IOException("Choose a local file."));
            ShowFilename(key);
            notifications.Success(assetLabels[key].Text+" selected.");
            if(key=="preview"){++previewRevision;RefreshPreview();}
        }catch(Exception e){RefreshAssetIssues();notifications.Error(e.Message);}
    }
    // Validate model slots and decode DDS files only when their inputs change.
    // Typing a name or changing a rendering number only refreshes the badges.
    void RefreshAssetIssues()
    {
        if(completion==null)return;
        assetIssues=library.RequiredAssetIssues(draft);
        foreach(var (key,_) in draft.Seasonal?TreeSeasons:TreeSeasons[..1])
            CatalogueEditorLayout.SetAppearanceIssue(seasonControl.Content as Control,key,assetIssues.GetValueOrDefault(key));
        RefreshCompletion();
    }
    void RefreshCompletion()
    {
        RefreshTextureAction();
        completion?.Refresh();
        string? validation=completion?.FirstIssue??renderingIssue;
        notifications.SetValidationWarning(validation);
        string? reason=busy ? "A tree save is in progress." : capturing ? "Wait for the tree preview to finish."
            : completion!=null ? validation : null;
        save.IsEnabled=reason==null;
        CatalogueModelHelp.DisabledReason(save,reason);
    }
    void RefreshPreview()
    {
        bitmap?.Dispose();bitmap=null;preview.Source=null;
        if(!draft.Assets.TryGetValue("preview",out string? path)||!File.Exists(path))return;
        try{bitmap=RoadLightDialog.LoadPreview(path);preview.Source=bitmap;}catch(Exception e)when(e is IOException or ArgumentException){notifications.Error("Could not display the preview image. "+e.Message);}
    }
    void RefreshNativePreview()
    {
        ++previewRevision;
        RefreshPreviewVisibility();
        if(disposed)return;
        try {
            TreeContentLibrary.ValidateRenderingValues(draft.Data);
            renderingIssue=null;
            if(!draft.Assets.ContainsKey("model")||!draft.Assets.ContainsKey("material"))return;
            // The engine requires three materials for a seasonal tree. Allow editing the
            // first authored season while the other slots are still empty in a new draft.
            var assets=new Dictionary<string,string>(draft.Assets);
            if(draft.Seasonal){
                assets.TryAdd("material_fall",assets["material"]);
                assets.TryAdd("material_winter",assets["material"]);
            }
            nativePreview.ShowTree(draft.Data,assets);
        }
        catch(Exception e)when(e is IOException or ArgumentException){renderingIssue=e.Message;}
        finally{RefreshCompletion();}
    }
    void RefreshPreviewVisibility()
    {
        string? missing = !draft.Assets.ContainsKey("model") ? "Choose a tree model to preview it."
            : !draft.Assets.ContainsKey("material") ? "Choose the Grow material to preview this tree."
            : !draft.Assets.ContainsKey(selectedRole) ? $"Choose the {TreeSeasons.First(s=>s.Key==selectedRole).Label} material to preview this tree." : null;
        missingPreview.Text=missing;missingPreview.IsVisible=missing!=null;
        nativePreview.IsVisible=missing==null;
        string? reason=capturing ? "A tree preview is being captured." : missing;
        generatePreview.IsEnabled=reason==null;
        CatalogueModelHelp.DisabledReason(generatePreview,reason);
    }
    public void Dispose(){disposed=true;nativePreview.Dispose();foreach(var import in modelImports)import.Dispose();modelImports.Clear();bitmap?.Dispose();bitmap=null;}
}
