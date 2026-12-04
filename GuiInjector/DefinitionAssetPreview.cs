using Avalonia.Controls;
using Avalonia.Layout;
using System.Globalization;
using System.Text;
using System.Text.Json;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

// Asset inspection only: this deliberately does not imply an assembled bridge or railway.
internal sealed class DefinitionAssetPreview : StackPanel, IDisposable
{
    readonly DefinitionDraft draft;
    readonly NativeAssetPreview preview;
    readonly ComboBox selection = new() { Name="DefinitionPreviewAsset", HorizontalAlignment=HorizontalAlignment.Stretch };
    readonly TextBlock status = new() { TextWrapping=Avalonia.Media.TextWrapping.Wrap, FontSize=12 };
    readonly Action<string> log;
    readonly string scratch=Path.Combine(Path.GetTempPath(),"wo-definition-preview-"+Guid.NewGuid().ToString("N"));
    IReadOnlyList<DefinitionPreviewAsset> choices=[];
    bool refreshing;
    string? shownId;

    internal DefinitionAssetPreview(DefinitionDraft draft,string gameRoot,bool headless,Action<string> log)
    {
        this.draft=draft;this.log=log;Spacing=6;Name="DefinitionAssetPreview";
        Children.Add(new TextBlock {Text="Selected asset preview",FontSize=17});
        Children.Add(selection);Children.Add(status);
        preview=new NativeAssetPreview(gameRoot,headless) {Height=280};Children.Add(preview);
        selection.SelectionChanged+=(_,_)=>{if(!refreshing)Show();};
        Refresh("default");
    }
    internal void Refresh(string era)
    {
        string? previous=(selection.SelectedItem as DefinitionPreviewAsset)?.Id;
        try {
            choices=DefinitionPreviewAssets.Read(draft,era,scratch);
            refreshing=true;selection.ItemsSource=choices;
            selection.SelectedItem=choices.FirstOrDefault(x=>x.Id==previous)??choices.FirstOrDefault();
            refreshing=false;Show();
        } catch(Exception error) {refreshing=false;status.Text="Asset preview unavailable: "+error.Message;log(status.Text);}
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
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Path,long Size,long Stamp),float> minimumY=new();
    // These are individual inspection samples, not world placements. Native bridge
    // pillars commonly extend below their deck origin; put the actual mesh base
    // on the preview ground so the entire selected part remains visible.
    static DefinitionPreviewAsset ModelSample(string id,string label,NativeAssetModel model)
    {
        var file=new FileInfo(model.Model);
        float y=minimumY.GetOrAdd((file.FullName,file.Length,file.LastWriteTimeUtc.Ticks),
            key=>{var bounds=NmfReader.Read(key.Path).Bounds;return bounds.IsEmpty?float.PositiveInfinity:bounds.Min.Y;});
        // Some native utility sets intentionally supply an empty optional part.
        if(float.IsPositiveInfinity(y))return new(id,label+" (empty model)",new([]));
        if(!float.IsFinite(y))throw new IOException("Model has no finite preview bounds: "+model.Model);
        return new(id,label,new([model with {Position=new(0,10-y,0)}]));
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
    internal static CatalogueAsset? Find(string runtime,string catalogue,string reference)
    {
        foreach(var file in CatalogueFiles.Read(runtime,catalogue))foreach(var entry in file.Entries.EnumerateArray())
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
