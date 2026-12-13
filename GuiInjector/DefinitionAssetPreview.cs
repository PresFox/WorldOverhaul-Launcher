using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using System.Globalization;
using System.Text;
using System.Text.Json;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal sealed class DefinitionAssetPreview : DockPanel, IDisposable
{
    readonly DefinitionDraft draft;
    readonly NativeAssetPreview preview;
    readonly RailDefinitionPreview? railPreview;
    internal Action<string>? RailEraSelected {get;set;}
    readonly ComboBox selection = new() { Name="DefinitionPreviewAsset", HorizontalAlignment=HorizontalAlignment.Stretch };
    readonly TextBlock status = new() { TextWrapping=Avalonia.Media.TextWrapping.Wrap, FontSize=12 };
    readonly Action<string> log;
    readonly string scratch=Path.Combine(Path.GetTempPath(),"wo-definition-preview-"+Guid.NewGuid().ToString("N"));
    IReadOnlyList<DefinitionPreviewAsset> choices=[];
    bool refreshing, refreshQueued, disposed;
    string currentEra="default";
    string? utilityScene;
    static bool HasAssembledScene(string family) => family is "electricity" or "rails" or "rail_bridges" || UtilityDefinitionSettings.Supports(family);
    string? shownId;
    (string Era,string? Model,string? Variant,string? Distance,string Category,string Subcategory,
        string? Burial,string? Sampling,string? PortalThreshold)? lineScene;

    internal DefinitionAssetPreview(DefinitionDraft draft,string gameRoot,bool headless,Action<string> log,string era="default")
    {
        this.draft=draft;this.log=log;Name="DefinitionAssetPreview";
        bool rail=draft.Family is "rails" or "rail_bridges";
        preview=new NativeAssetPreview(gameRoot,headless||rail);
        if(rail) {
            railPreview=new RailDefinitionPreview(draft,gameRoot,headless,log);
            railPreview.EraSelected+=value=>RailEraSelected?.Invoke(value);
        }
        if(HasAssembledScene(draft.Family)) {
            status.IsVisible=false;
            SetDock(status,Dock.Top);Children.Add(status);
        }else {
            var controls=new StackPanel {Spacing=6,Margin=new(0,0,0,6),Children={
                new TextBlock {Text="Selected asset preview",FontSize=17},selection,status}};
            SetDock(controls,Dock.Top);Children.Add(controls);
            preview.Height=280;
            selection.SelectionChanged+=(_,_)=>{if(!refreshing)Show();};
        }
        Children.Add(railPreview is {} railControl ? railControl : preview);
        Refresh(era);
        if(HasAssembledScene(draft.Family))draft.TextChanged+=QueueRefresh;
    }
    void QueueRefresh()
    {
        if(disposed||refreshQueued)return;
        refreshQueued=true;
        Dispatcher.UIThread.Post(()=> {
            refreshQueued=false;
            if(!disposed)Refresh(currentEra);
        });
    }
    internal void SetRailPreviewVisible(bool visible)
    {
        IsVisible=visible;
        railPreview?.SetViewportVisible(visible);
    }

    internal void Refresh(string era, bool reloadModel = false)
    {
        if(disposed)return;
        currentEra=era;
        string? previous=(selection.SelectedItem as DefinitionPreviewAsset)?.Id;
        try {
            if(railPreview!=null) {
                railPreview.Refresh(era,reloadModel);
                return;
            }
            if(draft.Family=="electricity") {
                var key=(era,draft.Get("ELECTRICITY_MODEL"),draft.Get("ELECTRICITY_VARIANT"),ElectricityConstruction.Spacing(draft),
                    draft.Flag("CATEGORY_"),draft.Flag("SUBCATEGORY_"),draft.Get("UNDERGROUND_OFFSET"),draft.Get("SAMPLE_DISTANCE"),draft.Get("PORTAL_TERRAIN_THRESHOLD"));
                if(lineScene==key&&!reloadModel)return;
                preview.ShowScene(ElectricityLinePreviewScene.Build(draft,era),preserveView:false);
                lineScene=key;
                status.IsVisible=false;
                return;
            }
            if(HasAssembledScene(draft.Family)) {
                string key=UtilityDefinitionPreviewScene.PreviewKey(draft,era);
                if(utilityScene==key&&!reloadModel)return;
                preview.ShowScene(UtilityDefinitionPreviewScene.Build(draft,era),preserveView:false);
                utilityScene=key;
                status.IsVisible=false;
                return;
            }
            choices=DefinitionPreviewAssets.Read(draft,era,scratch);
            refreshing=true;selection.ItemsSource=choices;
            selection.SelectedItem=choices.FirstOrDefault(x=>x.Id==previous)??choices.FirstOrDefault();
            refreshing=false;Show();
        } catch(Exception error) {
            refreshing=false;status.IsVisible=true;status.Text="Asset preview unavailable: "+error.Message;log(status.Text);
            if(HasAssembledScene(draft.Family)){lineScene=null;utilityScene=null;preview.ShowScene(new([]));}
        }
    }
    internal Task<byte[]> CaptureModelPreviewAsync()
    {
        Refresh(currentEra);
        if(railPreview!=null)return railPreview.CaptureModelPreviewAsync();
        if (utilityScene == null)
            throw new InvalidOperationException("Choose a valid model before generating an icon.");
        return preview.CaptureModelPreviewAsync();
    }

    void Show()
    {
        if(selection.SelectedItem is not DefinitionPreviewAsset asset) {
            status.Text="This definition has no selected model or material to inspect.";preview.ShowScene(new([]));return;
        }
        status.Text=asset.Scene.Models.Count==0&&(asset.Scene.Surfaces?.Count??0)==0
            ?"This selected part is an authored empty model; it has no geometry to display."
            :"Individual asset · scene assembly and placement are controlled by the definition.";
        preview.ShowScene(asset.Scene,preserveView:shownId==asset.Id);shownId=asset.Id;
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        draft.TextChanged-=QueueRefresh;
        railPreview?.Dispose();
        preview.Dispose();
        // The native host owns immutable copies before upload. Deferred reads may still
        // be staging; deleting source scratch is best-effort and never affects authored files.
        try {if(Directory.Exists(scratch))Directory.Delete(scratch,true);} catch(IOException) {} catch(UnauthorizedAccessException) {}
    }
}

internal sealed record DefinitionPreviewAsset(string Id,string Label,NativeAssetScene Scene)
{
    public override string ToString()=>Label;
}

internal static class DefinitionPreviewAssets
{
    static DefinitionPreviewAsset ModelSample(string id,string label,NativeAssetModel model)
    {
        // Some native utility sets intentionally supply an empty optional part.
        if(CatalogueModelInfo.GroundedPreviewY(model.Model) is not {} y)return new(id,label+" (empty model)",new([]));
        return new(id,label,new([model with {Position=new(0,y,0)}]));
    }
    internal static IReadOnlyList<DefinitionPreviewAsset> Read(DefinitionDraft draft,string era,string scratch)
    {
        var result=new List<DefinitionPreviewAsset>();
        string runtime=Directory.GetParent(draft.Root)!.Parent!.FullName;
        var directives=InfrastructureDefinitions.Directives(draft.Text);
        int occurrence=0;
        foreach(var directive in directives) {
            string key=directive.Key.TrimStart('$'),value=directive.Value??"";
            string? catalogue=DefinitionCatalogueReferences.Catalogue(draft.Family,key);
            if(catalogue!=null && !string.IsNullOrWhiteSpace(value)) {
                // Repeatable lane references are intentionally kept as separate choices.
                AddCatalogue(result,runtime,catalogue,value,era,key+":"+occurrence++,DefinitionDraft.Label(key),
                    catalogue=="electricity"?draft.Get("ELECTRICITY_VARIANT"):null);
                continue;
            }
            if(!key.EndsWith("_MODEL",StringComparison.Ordinal)||!value.EndsWith(".nmf",StringComparison.OrdinalIgnoreCase))continue;
            string role=key[..^6];
            string? material=draft.Get(role+"_MATERIAL")??draft.Get("MATERIAL");
            if(string.IsNullOrWhiteSpace(material))continue;
            string Staged(string name) {
                if(!name.StartsWith("import_",StringComparison.Ordinal)||!draft.LayoutAssets.ContainsKey(name))return Configuration.Within(draft.AssetFolder,name);
                string folder=Path.Combine(scratch,"imported");Directory.CreateDirectory(folder);
                foreach(var asset in draft.LayoutAssets.Where(pair=>pair.Key.StartsWith("import_",StringComparison.Ordinal))) {
                    string path=Configuration.Within(folder,asset.Key);
                    if(!File.Exists(path))File.WriteAllBytes(path,asset.Value);
                }
                return Configuration.Within(folder,name);
            }
            string mesh=Staged(value);
            if(draft.BridgeModels.TryGetValue(key,out var bytes)) {
                Directory.CreateDirectory(scratch);
                mesh=Path.Combine(scratch,Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))+".nmf");
                if(!File.Exists(mesh))File.WriteAllBytes(mesh,bytes);
            }
            string mtl=Staged(material);
            string? text=draft.LayoutAssets.TryGetValue(material,out var data)?Encoding.UTF8.GetString(data):null;
            result.Add(ModelSample(key,DefinitionDraft.Label(key),new(key,mesh,mtl,text)));
        }
        if(draft.Get("RAIL_CLASS") is {Length:>0} classId) {
            var profile=new RailClassLibrary(runtime).Load().FirstOrDefault(p=>p.Id==classId);
            if(profile!=null)AddRailClass(result,runtime,profile.Settings,era);
        }
        return result;
    }

    internal static void AddRailClass(List<DefinitionPreviewAsset> result,string runtime,
        IReadOnlyDictionary<string,string> settings,string era)
    {
        string? Get(string key)=>settings.TryGetValue(key,out var value)?value:null;
        if(Get("SLEEPER_MODEL") is {} sleeper && Find(runtime,"sleeper_models",sleeper) is {} model) {
            var appearance=Get("SLEEPER_MATERIAL") is {} material?Find(runtime,"sleeper_materials",material):null;
            string? mesh=String(model.Entry,"model"),mtl=String(appearance?.Entry??model.Entry,"material");
            if(mesh!=null&&mtl!=null)result.Add(ModelSample("class:sleeper","Rail class · sleeper",new("sleeper",
                Configuration.Within(model.Owner,mesh),Configuration.Within(appearance?.Owner??model.Owner,mtl),
                Shader:NativeViewerModelShaderProfile.Sleeper)));
        }
        foreach(var (key,cat) in new[]{("BALLAST_MATERIAL","ballast"),("RAIL_MATERIAL","rail_materials"),("WIRE_MATERIAL","rail_wires"),("CATANARY_SET","rail_catenary")})
            if(Get(key) is {Length:>0} id)AddCatalogue(result,runtime,cat,id,era,"class:"+key,"Rail class · "+DefinitionDraft.Label(key));
    }
    internal sealed record CatalogueAsset(string Owner,JsonElement EntryData)
    {
        internal JsonElement Entry=>EntryData;
    }
    internal static CatalogueAsset? Find(string runtime,string catalogue,string reference,IReadOnlyList<CatalogueFile>? files=null)
    {
        foreach(var file in files??CatalogueFiles.Read(runtime,catalogue))foreach(var entry in file.Entries.EnumerateArray())
            if(CatalogueIdentity.Reference(entry)==reference)
                return new(Configuration.Within(file.Folder,String(entry,"asset_directory")??reference),entry);
        return null;
    }
    static string? String(JsonElement entry,string key)=>entry.ValueKind==JsonValueKind.Object&&entry.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;
    internal static void AddCatalogue(List<DefinitionPreviewAsset> result,string runtime,string catalogue,string reference,string era,string id,string label,string? variant=null)
    {
        var found=Find(runtime,catalogue,reference)??throw new IOException("Missing catalogue asset: "+reference);
        var entry=found.Entry;
        if(entry.TryGetProperty("era",out var eras)&&eras.ValueKind==JsonValueKind.Object) {
            if(!eras.TryGetProperty(era,out entry)&&!eras.TryGetProperty("default",out entry))return;
        }
        string? common=String(entry,"material");
        JsonElement variantData=default;
        if(!string.IsNullOrEmpty(variant)&&entry.TryGetProperty("variants",out var variants)&&variants.ValueKind==JsonValueKind.Array)
            variantData=variants.EnumerateArray().FirstOrDefault(v=>String(v,"id")==variant);
        string? Material(string role) {
            if(variantData.ValueKind==JsonValueKind.Object&&variantData.TryGetProperty("materials",out var overrides)&&
                overrides.ValueKind==JsonValueKind.Object&&overrides.TryGetProperty(role,out var replacement))
                return replacement.ValueKind==JsonValueKind.String?replacement.GetString():String(replacement,"material")??common;
            if(entry.TryGetProperty("materials",out var materials)&&materials.ValueKind==JsonValueKind.Object&&materials.TryGetProperty(role,out var part))
                return part.ValueKind==JsonValueKind.String?part.GetString():String(part,"material")??common;
            return common;
        }
        void Model(string role,string model) {
            string? material=Material(role);if(material==null)return;
            result.Add(ModelSample(id+":"+role,label+" · "+role,new(id+":"+role,
                Configuration.Within(found.Owner,model),Configuration.Within(found.Owner,material),
                Shader:catalogue=="sleeper_models"?NativeViewerModelShaderProfile.Sleeper:NativeViewerModelShaderProfile.Infrastructure)));
        }
        bool hasModel=false;
        if(String(entry,"model") is {} single){Model("model",single);hasModel=true;}
        if(entry.TryGetProperty("models",out var models)&&models.ValueKind==JsonValueKind.Object)
            foreach(var property in models.EnumerateObject())if(property.Value.ValueKind==JsonValueKind.String){Model(property.Name,property.Value.GetString()!);hasModel=true;}
        if(!hasModel&&common!=null) {
            var shader=catalogue switch {"ballast"=>NativeViewerSurfaceShaderProfile.RailBallast,"rail_materials"=>NativeViewerSurfaceShaderProfile.RailTrack,"rail_wires"=>NativeViewerSurfaceShaderProfile.RailWire,_=>NativeViewerSurfaceShaderProfile.Road};
            result.Add(new(id,label,new([], [Plane(id,Configuration.Within(found.Owner,common),shader)])));
        }
    }
    internal static NativeAssetSurface Plane(string id,string material,NativeViewerSurfaceShaderProfile shader)
        =>new(new(id,material,[new(-2,10.02f,-2,0,0),new(-2,10.02f,2,0,1),new(2,10.02f,2,1,1),new(2,10.02f,-2,1,0)],[0,1,2,0,2,3],shader));
}
