using WorldOverhaul.BuildingEditor.Ui;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal sealed class TreeContentEditor : UserControl,IDisposable
{
    readonly TreeContentLibrary library;
    readonly TreeContentDraft draft;
    readonly List<ModelImportFiles> modelImports=new();
    readonly TextBlock error=new(){Name="TreeContentError",Foreground=Brush.Parse("#9C352A"),TextWrapping=TextWrapping.Wrap};
    readonly Image preview=new(){Height=110,Stretch=Stretch.Uniform};
    readonly Dictionary<string,TextBlock> assetLabels=new();
    readonly StackPanel seasonalAssets=new(){Spacing=5};
    readonly NativeAssetPreview nativePreview;
    Bitmap? bitmap;bool busy,disposed;
    readonly string baseline;
    internal bool IsDirty=>baseline!=Signature();
    string Signature()=>draft.Data.ToJsonString()+string.Join("|",draft.Assets.OrderBy(p=>p.Key).Select(p=>p.Key+"="+p.Value));
    static TextBlock Label(string text)=>new(){Text=text,TextWrapping=TextWrapping.Wrap};
    static Button ActionButton(string text,string name,Action action,string role="secondaryAction"){var b=new Button{Content=text,Name=name,Classes={"editorAction",role},Padding=new Thickness(10,5)};b.Click+=(_,_)=>action();return b;}
    internal TreeContentEditor(TreeContentLibrary library,TreeContentDraft draft,Action<TreeContentEntry> saved,Action cancelled,Func<Task<bool>> confirmShared,
        bool headless=false,Window? owner=null)
    {
        this.library=library;this.draft=draft;
        WorldOverhaul.BuildingEditor.Viewport.NativeViewer.NativeViewerViewport.SetCloseEditorOnInitializationFailure(this,cancelled);
        nativePreview=new NativeAssetPreview(Path.GetDirectoryName(library.RuntimeRoot)!,headless:headless,seasonControl:true){Name="TreeNativePreview",Height=330};
        var body=new StackPanel{Spacing=8};
        body.Children.Add(new TextBlock{Text=draft.IsNew?"Create tree":"Edit tree",FontSize=24,FontWeight=FontWeight.Bold});
        if(draft.IsNew&&draft.Template?.IsNative==true)body.Children.Add(Label("Saving creates an independent local tree. The native tree stays unchanged."));
        var name=new TextBox{Name="TreeContentName",Text=draft.Name};name.TextChanged+=(_,_)=>draft.Name=name.Text??"";
        body.Children.Add(Label("Name"));body.Children.Add(name);
        var assets=new StackPanel{Spacing=5};
        assets.Children.Add(AssetRow("model","Model"));assets.Children.Add(AssetRow("material","Material"));assets.Children.Add(AssetRow("preview","Preview"));assets.Children.Add(AssetRow("preview_top","Top preview"));
        var assetGrid=new Grid{ColumnDefinitions=new("*,150"),ColumnSpacing=12};assetGrid.Children.Add(assets);Grid.SetColumn(preview,1);assetGrid.Children.Add(preview);body.Children.Add(assetGrid);
        var seasonal=new CheckBox{Name="TreeSeasonal",Content="Seasonal materials",IsChecked=draft.Seasonal};
        seasonal.IsCheckedChanged+=(_,_)=>{draft.Seasonal=seasonal.IsChecked==true;seasonalAssets.IsVisible=draft.Seasonal;RefreshNativePreview();};body.Children.Add(seasonal);
        seasonalAssets.Children.Add(AssetRow("material_fall","Fall material"));seasonalAssets.Children.Add(AssetRow("material_winter","Winter material"));seasonalAssets.IsVisible=draft.Seasonal;body.Children.Add(seasonalAssets);
        body.Children.Add(Label("The preview shows a mature tree. Initial size and growth are placement settings; mature height is catalogue metadata."));
        body.Children.Add(nativePreview);
        var values=new WrapPanel{Orientation=Orientation.Horizontal,ItemSpacing=8,LineSpacing=6};
        void Number(string key,string label,double min,double max,double step=0.1,int? index=null,string? explanation=null){
            var node=index==null?draft.Data[key]:draft.Data[key]?[index.Value];double value=node==null?min:TreeContentLibrary.Number(node,key);
            var control=new NumericUpDown{Name="TreeValue_"+key+(index?.ToString()??""),Minimum=(decimal)Math.Min(min,value),Maximum=(decimal)Math.Max(max,value),Increment=(decimal)step,Value=(decimal)value,Width=135};
            if(explanation!=null)ToolTip.SetTip(control,explanation);
            control.ValueChanged+=(_,_)=>{if(control.Value is not decimal n)return;if(index is int i)draft.Data[key]![i]=(double)n;else if(key=="billboard_variations"&&n==decimal.Truncate(n))draft.Data[key]=(int)n;else draft.Data[key]=(double)n;RefreshNativePreview();};
            values.Children.Add(new StackPanel{Spacing=3,Children={Label(label),control}});
        }
        Number("mature_height_m","Mature height (m)",.01,1000,explanation:"Placement height metadata; this does not rescale the model or simulate growth.");
        Number("scale","Scale minimum",.01,100,0.05,0);Number("scale","Scale maximum",.01,100,0.05,1);
        Number("color","Brightness minimum",0,10,.05,0);Number("color","Brightness maximum",0,10,.05,1);
        Number("color_variation","Red variation",0,10,.05,0);Number("color_variation","Green variation",0,10,.05,1);Number("color_variation","Blue variation",0,10,.05,2);
        Number("billboard_distance","Billboard distance (m)",0,10000,10);
        Number("billboard_variations","Billboard variations",1,5,1,explanation:"Number of generated billboard views, from 1 to 5.");
        Number("wind_factor","Wind factor",0,100,.05);
        body.Children.Add(values);
        var advanced=new WrapPanel{Orientation=Orientation.Horizontal,ItemSpacing=8,LineSpacing=6};
        // Reuse the same bound controls while keeping engine-facing clip tuning compact.
        int firstClip=values.Children.Count;
        foreach(var (key,label) in new[]{("clip_offset_high","High-detail clip"),("clip_offset_billboard","Billboard clip"),("clip_offset_shot_diff","Diffuse capture clip"),("clip_offset_shot_bump","Bump capture clip"),("optimization_clip_x","Optimization clip X"),("optimization_clip_y","Optimization clip Y")})
            Number(key,label,-100,100,.01,explanation:"Native rendering parameter. Signed values are retained; this is not a tree height in metres.");
        while(values.Children.Count>firstClip){var control=values.Children[firstClip];values.Children.RemoveAt(firstClip);advanced.Children.Add(control);}
        var renderingOptions=new Expander{Name="TreeRenderingAdvanced",Header="Rendering and clipping",Content=advanced};
        for(var window=owner;window!=null;window=window.Owner as Window){
            if(window is MainWindow launcher){
                launcher.RememberExpander("TreeRenderingAdvanced",renderingOptions);
                break;
            }
        }
        body.Children.Add(renderingOptions);
        body.Children.Add(error);
        var save=ActionButton(draft.IsNew?"Create tree":"Save changes","SaveTreeContent",()=>{},"saveAction");
        save.Click+=async(_,_)=>{
            if(busy||disposed)return;
            try{
                if(!draft.IsNew&&!await confirmShared())return;
                if(disposed)return;busy=true;body.IsEnabled=false;var result=library.Save(draft);saved(result);
            }catch(Exception e){error.Text=e.Message;}finally{busy=false;if(!disposed)body.IsEnabled=true;}
        };
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=8,Margin=new(0,8,0,0),Children={ActionButton("Cancel","CancelTreeContent",cancelled),save}};
        var root=new Grid{RowDefinitions=new("*,Auto"),Margin=new(16)};
        root.Children.Add(new ScrollViewer{Content=body,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled});
        Grid.SetRow(actions,1);root.Children.Add(actions);
        Content=root;RefreshPreview();RefreshNativePreview();baseline=Signature();
    }
    Control AssetRow(string key,string label)
    {
        var filename=new TextBlock{Name="TreeAsset_"+key,Text=draft.Assets.TryGetValue(key,out var path)?Path.GetFileName(path):"Not selected",VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};assetLabels[key]=filename;
        var row=new Grid{ColumnDefinitions=new("110,*,Auto"),ColumnSpacing=8};row.Children.Add(Label(label));Grid.SetColumn(filename,1);row.Children.Add(filename);
        var choose=ActionButton("Choose…","ChooseTree_"+key,()=>_ = Choose(key));Grid.SetColumn(choose,2);row.Children.Add(choose);return row;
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
                library.ImportAsset(draft,"model",imported.ModelPath);assetLabels[key].Text=Path.GetFileName(imported.ModelPath);error.Text="";RefreshNativePreview();return;
            }
            string[] patterns=key.StartsWith("preview",StringComparison.Ordinal)?["*.png","*.dds"]:["*.mtl"];
            var result=await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{Title="Choose tree "+key.Replace('_',' '),AllowMultiple=false,FileTypeFilter=[new FilePickerFileType("Tree asset"){Patterns=patterns}]});
            if(disposed||result.Count==0)return;
            library.ImportAsset(draft,key,result[0].TryGetLocalPath()??throw new IOException("Choose a local file."));
            assetLabels[key].Text=Path.GetFileName(draft.Assets[key]);if(key=="preview")RefreshPreview();error.Text="";if(!key.StartsWith("preview",StringComparison.Ordinal))RefreshNativePreview();
        }catch(Exception e){error.Text=e.Message;}
    }
    void RefreshPreview()
    {
        bitmap?.Dispose();bitmap=null;preview.Source=null;
        if(!draft.Assets.TryGetValue("preview",out string? path)||!File.Exists(path))return;
        try{bitmap=RoadLightDialog.LoadPreview(path);preview.Source=bitmap;}catch(Exception e)when(e is IOException or ArgumentException){error.Text="Preview cannot be displayed: "+e.Message;}
    }
    void RefreshNativePreview()
    {
        if(disposed||!draft.Assets.ContainsKey("model")||!draft.Assets.ContainsKey("material"))return;
        try{TreeContentLibrary.ValidateRenderingValues(draft.Data);nativePreview.ShowTree(draft.Data,draft.Assets);error.Text="";}
        catch(Exception e)when(e is IOException or ArgumentException){error.Text=e.Message;}
    }
    public void Dispose(){disposed=true;nativePreview.Dispose();foreach(var import in modelImports)import.Dispose();modelImports.Clear();bitmap?.Dispose();bitmap=null;}
}
