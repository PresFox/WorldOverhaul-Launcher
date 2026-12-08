using WorldOverhaul.BuildingEditor.Ui;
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
    readonly TextBlock error=new(){Name="TreeContentError",Foreground=Brush.Parse("#9C352A"),TextWrapping=TextWrapping.Wrap};
    readonly Image preview=new(){Height=110,Stretch=Stretch.Uniform};
    readonly Dictionary<string,TextBlock> assetLabels=new();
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
        generatePreview=ActionButton("Generate preview","GenerateTreePreview",()=>_ = GeneratePreviewAsync(),"saveAction");
        generatePreview.HorizontalAlignment=HorizontalAlignment.Right;
        if (nativePreview.Viewport is {} viewport)
            viewport.Ready += client => { if (viewport.SelectedSeason != selectedSeason) seasonReady=ApplySeasonAsync(client, selectedSeason); };
        var details=new StackPanel{Spacing=8};
        if(draft.IsNew&&draft.Template?.IsNative==true)details.Children.Add(Label("Saving creates an independent local tree."));
        var name=new TextBox{Name="TreeContentName",Text=draft.Name};
        name.TextChanged+=(_,_)=>{draft.Name=name.Text??"";RefreshCompletion();};
        var nameField=Field("Name",name);
        var identity=completion?.Field("Name",nameField,()=>string.IsNullOrWhiteSpace(draft.Name)?"Enter a tree name.":null)??nameField;
        details.Children.Add(Pair(identity,SourceField("TreeContentSource",CatalogueIdentity.Source(draft.Data, nativeFallback:draft.Existing?.IsNative==true))));
        details.Children.Add(AssetRow("preview_top","Top preview"));
        var assets=new StackPanel{Spacing=8};
        assets.Children.Add(AssetRow("model","Model"));
        var seasonRows = TreeSeasons.ToDictionary(item => item.Key, item => AssetRow(item.Key, "Material"));
        foreach (var row in seasonRows.Values) assets.Children.Add(row);
        var seasonal=new CheckBox{Name="TreeSeasonal",Content="Seasonal materials",IsChecked=draft.Seasonal};
        assets.Children.Add(seasonal);
        assets.Children.Add(AssetRow("preview","Front preview"));
        var previewRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        previewRow.Children.Add(preview);
        Grid.SetColumn(generatePreview, 1); previewRow.Children.Add(generatePreview);
        assets.Children.Add(previewRow);
        void SelectSeason(string role)
        {
            ++previewRevision;
            selectedRole = role;
            foreach (var (key, row) in seasonRows) row.IsVisible = key == role;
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
        var values = new StackPanel { Spacing = 8 };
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
        var renderingSettings = new StackPanel { Spacing = 8, Children = { values, clipping } };
        save.Click+=async(_,_)=>{
            if(busy||capturing||disposed||!save.IsEnabled)return;
            try{
                busy=true;RefreshCompletion();
                if(!draft.IsNew&&!await confirmShared())return;
                if(disposed)return;var result=library.Save(draft);saved(result);
            }catch(Exception e){error.Text=e.Message;}finally{busy=false;if(!disposed)RefreshCompletion();}
        };
        var cancel=ActionButton("Cancel","CancelTreeContent",cancelled);
        var viewer=new Grid{Children={nativePreview,missingPreview}};
        Content=new CatalogueEditorLayout(draft.IsNew?"Create tree":"Edit tree",save,cancel,assets,viewer,
            details,objectSettings:renderingSettings,eraSelector:seasonControl,status:error);
        RefreshPreview();RefreshAssetIssues();RefreshNativePreview();baseline=Signature();
    }
    async Task<bool> ApplySeasonAsync(NativeViewerClient client, NativeViewerSeason season)
    {
        try { await client.SetSeasonAsync(season); return true; }
        catch(Exception ex) { if (!disposed && selectedSeason == season) error.Text = ex.Message; return false; }
    }
    async Task GeneratePreviewAsync()
    {
        if(disposed||busy||capturing||missingPreview.IsVisible)return;
        int revision=previewRevision;
        capturing=true;generatePreview.IsEnabled=save.IsEnabled=false;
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
            assetLabels["preview"].Text="Generated preview";
            error.Text="";
        }catch(Exception ex){if(!disposed&&revision==previewRevision)error.Text=ex.Message;}
        finally{capturing=false;if(!disposed){RefreshCompletion();RefreshPreviewVisibility();}}
    }
    Control AssetRow(string key,string label)
    {
        var filename=new TextBlock{Name="TreeAsset_"+key,Text=draft.Assets.TryGetValue(key,out var path)?Path.GetFileName(path):"Not selected",VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};assetLabels[key]=filename;
        var row=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=8};row.Children.Add(filename);
        var choose=ActionButton("Choose…","ChooseTree_"+key,()=>_ = Choose(key));Grid.SetColumn(choose,1);row.Children.Add(choose);
        string fieldLabel = key.StartsWith("material", StringComparison.Ordinal)
            ? TreeSeasons.Single(season => season.Key == key).Label + " material" : label;
        AutomationProperties.SetName(choose, "Choose " + fieldLabel);
        var field=Field(label,row);
        if(completion==null||key.StartsWith("preview",StringComparison.Ordinal))return field;
        return completion.Field(fieldLabel,field,()=>assetIssues.GetValueOrDefault(key));
    }
    async Task Choose(string key)
    {
        var top=TopLevel.GetTopLevel(this);if(top==null||busy||disposed)return;
        try{
            if(key=="model"){
                if(top is not Window owner)return;
                var imported=await ModelImportDialog.PickAsync(owner,allowAnimations:false);if(imported==null)return;
                if(disposed){imported.Dispose();return;}modelImports.Add(imported);
                if(imported.MaterialPath is string material){library.ImportAsset(draft,"material",material);assetLabels["material"].Text=Path.GetFileName(material);}
                library.ImportAsset(draft,"model",imported.ModelPath);assetLabels[key].Text=Path.GetFileName(imported.ModelPath);error.Text="";RefreshAssetIssues();RefreshNativePreview();return;
            }
            string[] patterns=key.StartsWith("preview",StringComparison.Ordinal)?["*.png","*.dds"]:["*.mtl"];
            var result=await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{Title="Choose tree "+key.Replace('_',' '),AllowMultiple=false,FileTypeFilter=[new FilePickerFileType("Tree asset"){Patterns=patterns}]});
            if(disposed||result.Count==0)return;
            library.ImportAsset(draft,key,result[0].TryGetLocalPath()??throw new IOException("Choose a local file."));
            assetLabels[key].Text=Path.GetFileName(draft.Assets[key]);if(key=="preview"){++previewRevision;RefreshPreview();}error.Text="";
            if(!key.StartsWith("preview",StringComparison.Ordinal)){RefreshAssetIssues();RefreshNativePreview();}
        }catch(Exception e){RefreshAssetIssues();error.Text=e.Message;}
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
        completion?.Refresh();
        save.IsEnabled=!busy&&!capturing&&(completion==null||(!completion.HasIssues&&renderingIssue==null));
    }
    void RefreshPreview()
    {
        bitmap?.Dispose();bitmap=null;preview.Source=null;
        if(!draft.Assets.TryGetValue("preview",out string? path)||!File.Exists(path))return;
        try{bitmap=RoadLightDialog.LoadPreview(path);preview.Source=bitmap;}catch(Exception e)when(e is IOException or ArgumentException){error.Text="Preview cannot be displayed: "+e.Message;}
    }
    void RefreshNativePreview()
    {
        ++previewRevision;
        RefreshPreviewVisibility();
        if(disposed)return;
        try {
            TreeContentLibrary.ValidateRenderingValues(draft.Data);
            if(renderingIssue!=null&&error.Text==renderingIssue)error.Text="";
            renderingIssue=null;
            if(!draft.Assets.ContainsKey("model")||!draft.Assets.ContainsKey("material"))return;
            // The engine requires three materials for a seasonal tree. Allow editing the
            // first authored season while the other slots are still empty in a new draft.
            var assets=new Dictionary<string,string>(draft.Assets);
            if(draft.Seasonal){
                assets.TryAdd("material_fall",assets["material"]);
                assets.TryAdd("material_winter",assets["material"]);
            }
            nativePreview.ShowTree(draft.Data,assets);error.Text="";
        }
        catch(Exception e)when(e is IOException or ArgumentException){renderingIssue=e.Message;error.Text=e.Message;}
        finally{RefreshCompletion();}
    }
    void RefreshPreviewVisibility()
    {
        string? missing = !draft.Assets.ContainsKey("model") ? "Choose a tree model to preview it."
            : !draft.Assets.ContainsKey("material") ? "Choose the Grow material to preview this tree."
            : !draft.Assets.ContainsKey(selectedRole) ? "Choose this season’s material to preview it." : null;
        missingPreview.Text=missing;missingPreview.IsVisible=missing!=null;
        nativePreview.IsVisible=missing==null;
        generatePreview.IsEnabled=!capturing&&missing==null;
    }
    public void Dispose(){disposed=true;nativePreview.Dispose();foreach(var import in modelImports)import.Dispose();modelImports.Clear();bitmap?.Dispose();bitmap=null;}
}
