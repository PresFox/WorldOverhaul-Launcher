using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

// Edits the draft only; each appearance retains its own original recipe for reset.
internal sealed class CatalogueRecipeEditor : StackPanel, IDisposable
{
    readonly JsonObject appearance;
    readonly string heading, gameRoot;
    readonly Func<string> era;
    readonly Func<string,string>? newPhaseBasis;
    readonly JsonNode? original;
    readonly bool originallyPresent;
    readonly StackPanel totals = new();
    readonly TextBlock error = new(){TextWrapping=TextWrapping.Wrap};
    readonly List<Bitmap> images = new();
    internal event Action? Changed;
    internal CatalogueRecipeEditor(JsonObject appearance,string title="Construction",string gameRoot="",Func<string>? era=null,
        Func<string,string>? newPhaseBasis=null)
    {
        this.appearance=appearance;heading=title;this.gameRoot=gameRoot;this.era=era??(()=>"default");this.newPhaseBasis=newPhaseBasis;
        originallyPresent=appearance.ContainsKey("construction_phases");original=appearance["construction_phases"]?.DeepClone();
        Spacing=8;Refresh();
    }
    Button Action(string caption,string name,string kind,Action action)
    {var button=ConstructionCostPresentation.Button(caption,name,kind);button.Click+=(_,_)=>action();return button;}
    Button AsyncAction(string caption,string name,string kind,Func<Task> action)
    {
        var button=ConstructionCostPresentation.Button(caption,name,kind);
        button.Click+=async(_,_)=>{button.IsEnabled=false;try{error.Text="";await action();}catch(Exception ex){error.Text=ex.Message;}finally{button.IsEnabled=true;}};
        return button;
    }
    Window Owner()=>TopLevel.GetTopLevel(this) as Window??throw new IOException("Open this editor in a window to select construction costs.");
    void Refresh()
    {
        Children.Clear();
        var header=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        header.Children.Add(new TextBlock{Text="Construction Phases",FontSize=19});
        header.Children.Add(ConstructionCostPresentation.Info("CatalogueConstructionInfo","The unit below each phase determines how its costs scale. At least one phase in a construction recipe needs workdays. Reset restores this appearance’s opening recipe."));
        Children.Add(header);
        if(heading!="Construction")Children.Add(new TextBlock{Text=heading});
        var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        actions.Children.Add(AsyncAction("Add new phase","AddCataloguePhase","primary",async()=>{
            string? selected=await ConstructionPickers.Phase(Owner(),gameRoot);if(selected==null)return;
            if(appearance["construction_phases"] is not JsonArray)appearance["construction_phases"]=new JsonArray();
            var phase=new JsonObject{["phase"]=selected,["cost"]=new JsonObject()};
            if(newPhaseBasis!=null) phase["amount_basis"]=newPhaseBasis(selected);
            appearance["construction_phases"]!.AsArray().Add(phase);Refresh();
        }));
        actions.Children.Add(Action("Reset changes","ResetCatalogueConstruction","neutral",()=>{
            if(originallyPresent)appearance["construction_phases"]=original?.DeepClone();else appearance.Remove("construction_phases");Refresh();
        }));
        Children.Add(actions);
        if(appearance["construction_phases"] is JsonArray phases)
        foreach(var phase in phases.OfType<JsonObject>().ToArray()){
            var section=new StackPanel{Spacing=5};
            var row=new WrapPanel{Orientation=Orientation.Horizontal};
            row.Children.Add(new TextBlock{Text=DefinitionDraft.Label((phase["phase"]?.GetValue<string>()??"").Replace("SOVIET_CONSTRUCTION_","")),MinWidth=220,VerticalAlignment=VerticalAlignment.Center});
            var change=AsyncAction("Change phase","ChangeCataloguePhase","primary",async()=>{
                string? selected=await ConstructionPickers.Phase(Owner(),gameRoot,phase["phase"]?.GetValue<string>());
                if(selected==null)return;phase["phase"]=selected;Refresh();
            });
            var delete=Action("Delete phase","DeleteCataloguePhase","danger",()=>{phases.Remove(phase);Refresh();});
            change.MinWidth=delete.MinWidth=140;change.Height=delete.Height=34;row.Children.Add(change);row.Children.Add(delete);section.Children.Add(row);
            section.Children.Add(new TextBlock{Text=ConstructionCostPresentation.BasisName(Basis(phase)),FontSize=12});
            var resources=new WrapPanel{Orientation=Orientation.Horizontal};
            if(phase["cost"] is JsonObject costs)
            foreach(var resource in costs.ToArray()){
                var item=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6,Margin=new(0,0,14,6)};
                item.Children.Add(new TextBlock{Text=resource.Key.Equals("workers",StringComparison.OrdinalIgnoreCase)?"Workdays":DefinitionDraft.Label(resource.Key),MinWidth=70,VerticalAlignment=VerticalAlignment.Center});
                var amount=new NumericUpDown{Name="ContentCost_"+resource.Key,Value=(decimal)(resource.Value?.Deserialize<double>()??0),Minimum=0,Maximum=1000000,Increment=.001m,FormatString="0.###",Width=110};
                amount.ValueChanged+=(_,_)=>{if(amount.Value is decimal value){costs[resource.Key]=(double)value;RefreshTotals();Changed?.Invoke();}};item.Children.Add(amount);
                var remove=Action("Delete "+resource.Key,"DeleteCatalogueResource","resource",()=>{costs.Remove(resource.Key);Refresh();});item.Children.Add(remove);resources.Children.Add(item);
            }
            resources.Children.Add(AsyncAction("Add resource","AddCatalogueResource","addResource",async()=>{
                var selected=await ConstructionPickers.Resource(Owner(),gameRoot,(phase["cost"] as JsonObject)?.Select(p=>p.Key)??Enumerable.Empty<string>());
                if(selected is not { } resource)return;
                if(phase["cost"] is not JsonObject)phase["cost"]=new JsonObject();
                phase["cost"]!.AsObject()[resource.Id]=(double)resource.Amount;Refresh();
            }));
            section.Children.Add(resources);Children.Add(section);
        }
        Children.Add(totals);Children.Add(error);RefreshTotals();Changed?.Invoke();
    }
    static string Basis(JsonObject phase)=>(phase["amount_basis"]??phase["basis"])?.GetValue<string>()??"SEGMENT_LENGTH";
    internal void RefreshTotals()
    {
        totals.Children.Clear();Dispose();
        if(string.IsNullOrEmpty(gameRoot))return;
        totals.Children.Add(new TextBlock {Text="Total",FontWeight=FontWeight.Bold,Margin=new(0,8,0,6)});
        try{
            var phases=(appearance["construction_phases"] as JsonArray)?.OfType<JsonObject>()??Enumerable.Empty<JsonObject>();
            totals.Children.Add(ConstructionCostPresentation.Totals(phases.Select(p=>new ConstructionCostPhase(
                p["phase"]?.GetValue<string>()??"",Basis(p),
                (p["cost"] as JsonObject)?.ToDictionary(r=>r.Key,r=>(decimal)(r.Value?.Deserialize<double>()??0))??new Dictionary<string,decimal>())),gameRoot,era(),images));
        }catch(Exception ex){totals.Children.Add(new TextBlock{Text="Totals unavailable: "+ex.Message,TextWrapping=TextWrapping.Wrap});}
    }
    public void Dispose(){foreach(var image in images)image.Dispose();images.Clear();}
    static bool ValidKey(string key)=>key.Length>0&&key.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '-');
    internal static void Validate(JsonObject appearance)
    {
        if(appearance["construction_phases"]==null)return;
        if(appearance["construction_phases"] is not JsonArray phases)throw new IOException("Construction phases must be an array.");
        bool workers=false;
        foreach(var item in phases){
            if(item is not JsonObject phase||!ValidKey(phase["phase"]?.GetValue<string>()??""))throw new IOException("Enter a valid construction phase ID.");
            if(phase["cost"] is not JsonObject costs)throw new IOException("Construction phase cost must be a resource map.");
            foreach(var cost in costs){
                double value=cost.Value?.Deserialize<double>()??double.NaN;
                if(!ValidKey(cost.Key)||!double.IsFinite(value)||value<0||value>1000000)throw new IOException("Construction resource amounts must be finite and between 0 and 1000000.");
                if(cost.Key.Equals("workers",StringComparison.OrdinalIgnoreCase)&&value>0)workers=true;
            }
        }
        if(phases.Count>0&&!workers)throw new IOException("Construction requires a positive workers amount in at least one phase.");
    }
}
