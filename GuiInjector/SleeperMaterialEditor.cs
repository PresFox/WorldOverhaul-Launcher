using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Text;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal sealed class SleeperMaterialEditor : StackPanel, IDisposable
{
    private readonly DefinitionDraft draft;
    private readonly string gameRoot;
    private NativeAssetPreview? preview;
    private Action? refreshPreview;
    private bool disposed;
    private string? stagedName;
    internal SleeperMaterialEditor(DefinitionDraft draft,string gameRoot)
    {
        this.draft=draft;this.gameRoot=gameRoot;Spacing=4;Reload();
    }
    internal void Reload()
    {
        if(disposed)return;
        if(stagedName!=null){draft.LayoutAssets.Remove(stagedName);draft.MaterialOriginals.Remove(stagedName);stagedName=null;}
        preview?.Dispose();preview=null;refreshPreview=null;Children.Clear();
        Children.Add(new TextBlock {Text="Sleeper appearance",FontSize=16,FontWeight=FontWeight.SemiBold});
        try {
            string name=draft.Get("SLEEPER_MESH_MATERIAL")??throw new IOException("No sleeper material is assigned.");
            string materialPath=Configuration.Within(draft.AssetFolder,name);
            var material=new SleeperMaterial(materialPath,gameRoot);
            preview=new NativeAssetPreview(gameRoot) {Name="SleeperNativePreview",Height=250};Children.Add(preview);
            var status=new TextBlock {Name="SleeperPreviewStatus",FontSize=12,TextWrapping=TextWrapping.Wrap};
            void Refresh() {
                try {
                    string model=SleeperModelPath();
                    if(!File.Exists(model))throw new IOException("The selected sleeper mesh is missing.");
                    preview.IsVisible=true;
                    preview.ShowScene(new([new("sleeper",model,materialPath,
                        Encoding.UTF8.GetString(material.Serialize()).TrimStart('\uFEFF'),
                        Position:new(0,10,0),Shader:NativeViewerModelShaderProfile.Sleeper)]));
                    status.Text="Actual sleeper mesh · native game lighting · material changes remain in the draft until Save";
                }
                catch(Exception ex){preview.IsVisible=false;status.Text="Preview unavailable: "+ex.Message;}
            }
            refreshPreview=Refresh;
            void Slider(string label,double value,double min,double max,double step,bool percent,Action<double> change) {
                var row=new Grid {ColumnDefinitions=new("125,*,48"),ColumnSpacing=8};
                row.Children.Add(new TextBlock {Text=label,FontSize=12,VerticalAlignment=VerticalAlignment.Center});
                var slider=new Slider {Minimum=min,Maximum=max,Value=value,TickFrequency=step,SmallChange=step,IsSnapToTickEnabled=true,Height=32,Name="Sleeper"+label.Replace(" ","")};Grid.SetColumn(slider,1);row.Children.Add(slider);
                var number=new TextBlock {FontSize=12,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right};Grid.SetColumn(number,2);row.Children.Add(number);
                void Label()=>number.Text=percent?$"{slider.Value*100:0}%":$"{slider.Value:0}";
                Label();slider.PropertyChanged+=(_,e)=>{if(e.Property!=Avalonia.Controls.Slider.ValueProperty)return;change(slider.Value);Label();
                    if(material.Changed){draft.LayoutAssets[name]=material.Serialize();draft.MaterialOriginals[name]=material.Original;stagedName=name;}
                    else {draft.LayoutAssets.Remove(name);draft.MaterialOriginals.Remove(name);stagedName=null;}
                    Refresh();};Children.Add(row);
            }
            var a=material.Appearance;
            Slider("Diffuse",a.DiffuseStrength,0,2,.01,true,v=>a.DiffuseStrength=v);
            Slider("Reflection",a.SpecularStrength,0,2,.01,true,v=>a.SpecularStrength=v);
            Slider("Ambient",a.AmbientStrength,0,2,.01,true,v=>a.AmbientStrength=v);
            Slider("Reflection sharpness",a.SpecularPower,1,128,1,false,v=>a.SpecularPower=v);
            Children.Add(status);Refresh();
        }catch(Exception ex){Children.Add(new TextBlock {Text="Sleeper appearance unavailable: "+ex.Message,TextWrapping=TextWrapping.Wrap,FontSize=12});}
    }
    private string SleeperModelPath()
    {
        if(draft.Get("SLEEPER_MESH") is {Length:>0} mesh)return Configuration.Within(draft.AssetFolder,mesh);
        string runtime=Path.Combine(gameRoot,"WorldOverhaul");
        if(draft.Get("RAIL_CLASS") is {Length:>0} id) {
            var profile=new RailClassLibrary(runtime).Load().FirstOrDefault(entry=>entry.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
            if(profile?.Settings.GetValueOrDefault("SLEEPER_MODEL") is {Length:>0} reference &&
                DefinitionPreviewAssets.Find(runtime,"sleeper_models",reference) is {} asset &&
                asset.Entry.TryGetProperty("model",out var model) && model.ValueKind==System.Text.Json.JsonValueKind.String && model.GetString() is {Length:>0} file)
                return Configuration.Within(asset.Owner,file);
        }
        throw new IOException("No sleeper mesh is assigned to this definition or its rail class.");
    }
    internal void RefreshPreview(){if(!disposed)refreshPreview?.Invoke();}
    public void Dispose(){if(disposed)return;disposed=true;refreshPreview=null;preview?.Dispose();preview=null;}
}
