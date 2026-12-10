using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
    string priceEra;
    readonly string priceSelectorName;
    readonly ContentControl priceHeader=new();
    readonly Func<string,string>? newPhaseBasis;
    readonly bool compactResources;
    readonly JsonNode? original;
    readonly bool originallyPresent;
    readonly StackPanel totals = new();
    readonly TextBlock error = new(){TextWrapping=TextWrapping.Wrap};
    readonly List<Bitmap> images = new();
    internal event Action? Changed;
    internal string PriceEra
    {
        get=>priceEra;
        set{
            if(priceEra==value)return;
            priceEra=value;
            RefreshPriceHeader();
            RefreshTotals();
        }
    }

    void RefreshPriceHeader()
    {
        priceHeader.Content=ConstructionCostPresentation.PriceHeader(priceSelectorName,priceEra,selected=>{
            if(priceEra==selected)return;
            priceEra=selected;RefreshTotals();
        });
    }

    internal CatalogueRecipeEditor(JsonObject appearance,string title="Construction",string gameRoot="",string initialPriceEra="mid",
        Func<string,string>? newPhaseBasis=null,string priceSelectorName="CatalogueCostEra",bool compactResources=false)
    {
        this.appearance=appearance;heading=title;this.gameRoot=gameRoot;this.newPhaseBasis=newPhaseBasis;
        priceEra=initialPriceEra is "old" or "late" ? initialPriceEra : "mid";
        this.priceSelectorName=priceSelectorName;
        this.compactResources=compactResources;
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
    Panel ResourcePanel()
    {
        if(!compactResources)return new StackPanel{Spacing=4};
        // Use the surface editor's equal columns, leaving space for the label, quantity and delete action.
        var resources=new UniformGrid{Name="CataloguePhaseResources",Columns=2,ColumnSpacing=6,RowSpacing=4};
        resources.SizeChanged+=(_,e)=>resources.Columns=e.NewSize.Width>=660?2:1;
        return resources;
    }
    void Refresh()
    {
        Children.Clear();
        var header=new Grid{ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=8};
        var title=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6,VerticalAlignment=VerticalAlignment.Center};
        title.Children.Add(new TextBlock{Text=heading=="Construction"?"Construction phases":heading,FontSize=16,FontWeight=FontWeight.SemiBold});
        title.Children.Add(ConstructionCostPresentation.Info("CatalogueConstructionInfo","The unit below each phase determines how its costs scale. At least one phase in a construction recipe needs workdays. Reset restores this appearance’s opening recipe."));
        header.Children.Add(title);
        var add=AsyncAction("+ Add phase","AddCataloguePhase","create",async()=>{
            string? selected=await ConstructionPickers.Phase(Owner(),gameRoot);if(selected==null)return;
            if(appearance["construction_phases"] is not JsonArray)appearance["construction_phases"]=new JsonArray();
            var phase=new JsonObject{["phase"]=selected,["cost"]=new JsonObject()};
            if(newPhaseBasis!=null) phase["amount_basis"]=newPhaseBasis(selected);
            appearance["construction_phases"]!.AsArray().Add(phase);Refresh();
        });
        var reset=Action("Reset changes","ResetCatalogueConstruction","neutral",()=>{
            if(originallyPresent)appearance["construction_phases"]=original?.DeepClone();else appearance.Remove("construction_phases");Refresh();
        });
        Grid.SetColumn(add,1);header.Children.Add(add);
        Grid.SetColumn(reset,2);header.Children.Add(reset);
        Children.Add(header);
        if(appearance["construction_phases"] is JsonArray phases)
        foreach(var phase in phases.OfType<JsonObject>().ToArray()){
            var section=new StackPanel{Spacing=5};
            var row=new Grid{ColumnDefinitions=new("*,Auto,Auto,Auto"),ColumnSpacing=8};
            row.Children.Add(new TextBlock{Text=DefinitionDraft.Label((phase["phase"]?.GetValue<string>()??"").Replace("SOVIET_CONSTRUCTION_","")),
                FontSize=15,FontWeight=FontWeight.SemiBold,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center});
            var change=AsyncAction("Change phase","ChangeCataloguePhase","primary",async()=>{
                string? selected=await ConstructionPickers.Phase(Owner(),gameRoot,phase["phase"]?.GetValue<string>());
                if(selected==null)return;phase["phase"]=selected;Refresh();
            });
            var delete=Action("Delete phase","DeleteCataloguePhase","danger",()=>{phases.Remove(phase);Refresh();});
            Grid.SetColumn(change,2);row.Children.Add(change);
            Grid.SetColumn(delete,3);row.Children.Add(delete);
            section.Children.Add(row);
            section.Children.Add(new TextBlock{Text=ConstructionCostPresentation.BasisName(Basis(phase)),FontSize=12});
            var resources=ResourcePanel();
            if(phase["cost"] is JsonObject costs)
            foreach(var resource in costs.ToArray()){
                string label=resource.Key.Equals("workers",StringComparison.OrdinalIgnoreCase)?"Workdays":DefinitionDraft.Label(resource.Key);
                var item=new Grid{ColumnDefinitions=new("*,180,Auto"),ColumnSpacing=8};
                item.Children.Add(new TextBlock{Text=label,FontSize=14,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center});
                var amount=new NumericUpDown{Name="ContentCost_"+resource.Key,Value=(decimal)(resource.Value?.Deserialize<double>()??0),Minimum=0,Maximum=1000000,Increment=.001m,FormatString="0.###",MinHeight=30};
                Avalonia.Automation.AutomationProperties.SetName(amount,label);
                amount.ValueChanged+=(_,_)=>{if(amount.Value is decimal value){costs[resource.Key]=(double)value;RefreshTotals();Changed?.Invoke();}};
                Grid.SetColumn(amount,1);item.Children.Add(amount);
                var remove=Action("Delete "+resource.Key,"DeleteCatalogueResource","resource",()=>{costs.Remove(resource.Key);Refresh();});
                Grid.SetColumn(remove,2);item.Children.Add(remove);
                resources.Children.Add(new Border{Classes={"panel"},Padding=new(4),Child=item});
            }
            var addResource=AsyncAction("+ Add resource","AddCatalogueResource","addResource",async()=>{
                var selected=await ConstructionPickers.Resource(Owner(),gameRoot,(phase["cost"] as JsonObject)?.Select(p=>p.Key)??Enumerable.Empty<string>());
                if(selected is not { } resource)return;
                if(phase["cost"] is not JsonObject)phase["cost"]=new JsonObject();
                phase["cost"]!.AsObject()[resource.Id]=(double)resource.Amount;Refresh();
            });
            Grid.SetColumn(addResource,1);row.Children.Add(addResource);
            section.Children.Add(resources);Children.Add(new Border{Classes={"panel"},Padding=new(6),Child=section});
        }
        if(!string.IsNullOrEmpty(gameRoot)){
            RefreshPriceHeader();
            Children.Add(priceHeader);
        }
        Children.Add(totals);Children.Add(error);RefreshTotals();Changed?.Invoke();
    }
    static string Basis(JsonObject phase)=>(phase["amount_basis"]??phase["basis"])?.GetValue<string>()??"SEGMENT_LENGTH";
    internal void RefreshTotals()
    {
        totals.Children.Clear();Dispose();
        if(string.IsNullOrEmpty(gameRoot))return;
        try{
            var phases=(appearance["construction_phases"] as JsonArray)?.OfType<JsonObject>()??Enumerable.Empty<JsonObject>();
            totals.Children.Add(ConstructionCostPresentation.Totals(phases.Select(p=>new ConstructionCostPhase(
                p["phase"]?.GetValue<string>()??"",Basis(p),
                (p["cost"] as JsonObject)?.ToDictionary(r=>r.Key,r=>(decimal)(r.Value?.Deserialize<double>()??0))??new Dictionary<string,decimal>())),gameRoot,priceEra,images));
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
