using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Controls.Documents;
using Avalonia.VisualTree;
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
    readonly List<Bitmap> resourceImages = new();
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
    void Refresh()
    {
        Children.Clear();
        DisposeResourceImages();
        var resourceDefinitions=new Dictionary<string,ConstructionResources.Resource>(StringComparer.OrdinalIgnoreCase);
        if(compactResources&&!string.IsNullOrEmpty(gameRoot))
            try {resourceDefinitions=ConstructionResources.Load(gameRoot).ToDictionary(resource=>resource.Id,StringComparer.OrdinalIgnoreCase);}
            catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException){}
        var header=new Grid{ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=8};
        var title=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6,VerticalAlignment=VerticalAlignment.Center};
        title.Children.Add(new TextBlock{Text=heading=="Construction"?"Construction phases":heading,FontSize=16,FontWeight=FontWeight.SemiBold});
        title.Children.Add(ConstructionCostPresentation.Info("CatalogueConstructionInfo","The unit shown for each phase determines how its costs scale. At least one phase in a construction recipe needs workdays. Reset restores this appearance’s opening recipe."));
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
            var section=new StackPanel{Spacing=compactResources?3:5};
            var row=new Grid{ColumnDefinitions=new("*,Auto,Auto,Auto"),ColumnSpacing=8};
            string phaseLabel=DefinitionDraft.Label((phase["phase"]?.GetValue<string>()??"").Replace("SOVIET_CONSTRUCTION_",""));
            string basis=ConstructionCostPresentation.BasisName(Basis(phase));
            var phaseHeading=new TextBlock{FontSize=compactResources?14:15,FontWeight=FontWeight.SemiBold,
                TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
            if(compactResources){
                phaseHeading.Inlines!.Add(new Run{Text=phaseLabel});
                phaseHeading.Inlines.Add(new Run{Text="  ·  "+basis,FontSize=12,FontWeight=FontWeight.Normal});
            }else phaseHeading.Text=phaseLabel;
            row.Children.Add(phaseHeading);
            var change=AsyncAction("Change phase","ChangeCataloguePhase","primary",async()=>{
                string? selected=await ConstructionPickers.Phase(Owner(),gameRoot,phase["phase"]?.GetValue<string>());
                if(selected==null)return;phase["phase"]=selected;Refresh();
            });
            var delete=Action("Delete phase","DeleteCataloguePhase","danger",()=>{phases.Remove(phase);Refresh();});
            Grid.SetColumn(change,2);row.Children.Add(change);
            Grid.SetColumn(delete,3);row.Children.Add(delete);
            section.Children.Add(row);
            if(!compactResources)section.Children.Add(new TextBlock{Text=basis,FontSize=12});
            var resources=new StackPanel{Orientation=compactResources?Orientation.Horizontal:Orientation.Vertical,Spacing=compactResources?6:4};
            if(compactResources)resources.Name="CataloguePhaseResources";
            if(phase["cost"] is JsonObject costs)
            foreach(var resource in costs.ToArray()){
                var definition=resourceDefinitions.GetValueOrDefault(resource.Key);
                string label=resource.Key.Equals("workers",StringComparison.OrdinalIgnoreCase)?"Workdays":definition?.Name??DefinitionDraft.Label(resource.Key);
                var item=new Grid{ColumnDefinitions=new(compactResources?"Auto,Auto,Auto":"*,180,Auto"),ColumnSpacing=compactResources?4:8};
                item.Children.Add(compactResources
                    ? ConstructionCostPresentation.ResourceHeader(resource.Key,label,resourceDefinitions,gameRoot,resourceImages,true)
                    : new TextBlock{Text=label,FontSize=14,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center});
                var amount=new NumericUpDown{Name="ContentCost_"+resource.Key,Value=(decimal)(resource.Value?.Deserialize<double>()??0),Minimum=0,Maximum=1000000,Increment=.001m,FormatString="0.###",MinHeight=30};
                if(compactResources){
                    amount.Width=108;
                    amount.Height=amount.MinHeight=26;
                    amount.FontSize=12;
                    amount.Padding=new(4,1);
                    amount.VerticalAlignment=VerticalAlignment.Center;
                    amount.FormatString="0.############################";
                    ToolTip.SetTip(amount,label);
                    // The Fluent spinner template reserves 34 DIPs for each arrow.
                    // Keep the text field wide enough for fractional quantities.
                    amount.Loaded+=(_,_)=>{
                        foreach(var arrow in amount.GetVisualDescendants().OfType<RepeatButton>())
                            arrow.Width=arrow.MinWidth=22;
                    };
                }
                Avalonia.Automation.AutomationProperties.SetName(amount,label);
                amount.ValueChanged+=(_,_)=>{if(amount.Value is decimal value){costs[resource.Key]=(double)value;RefreshTotals();Changed?.Invoke();}};
                Grid.SetColumn(amount,1);item.Children.Add(amount);
                var remove=Action("Delete "+resource.Key,"DeleteCatalogueResource","resource",()=>{costs.Remove(resource.Key);Refresh();});
                Grid.SetColumn(remove,2);item.Children.Add(remove);
                var cell=new Border{Classes={"panel"},Padding=compactResources?new(4,1):new(4),Child=item};
                if(compactResources)cell.Margin=new(0);
                resources.Children.Add(cell);
            }
            var addResource=AsyncAction("+ Add resource","AddCatalogueResource","addResource",async()=>{
                var selected=await ConstructionPickers.Resource(Owner(),gameRoot,(phase["cost"] as JsonObject)?.Select(p=>p.Key)??Enumerable.Empty<string>());
                if(selected is not { } resource)return;
                if(phase["cost"] is not JsonObject)phase["cost"]=new JsonObject();
                phase["cost"]!.AsObject()[resource.Id]=(double)resource.Amount;Refresh();
            });
            Grid.SetColumn(addResource,1);row.Children.Add(addResource);
            if(compactResources){
                foreach(var button in new[]{change,delete}){
                    button.MinWidth=0;
                    button.Height=30;
                    button.FontSize=12;
                }
                section.Children.Add(new ScrollViewer{Content=resources,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility=ScrollBarVisibility.Disabled});
            }else section.Children.Add(resources);
            var phasePanel=new Border{Classes={"panel"},Padding=new(6),Child=section};
            if(compactResources)phasePanel.Margin=new(0);
            Children.Add(phasePanel);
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
        totals.Children.Clear();
        foreach(var image in images)image.Dispose();
        images.Clear();
        if(string.IsNullOrEmpty(gameRoot))return;
        try{
            var phases=(appearance["construction_phases"] as JsonArray)?.OfType<JsonObject>()??Enumerable.Empty<JsonObject>();
            totals.Children.Add(ConstructionCostPresentation.Totals(phases.Select(p=>new ConstructionCostPhase(
                p["phase"]?.GetValue<string>()??"",Basis(p),
                (p["cost"] as JsonObject)?.ToDictionary(r=>r.Key,r=>(decimal)(r.Value?.Deserialize<double>()??0))??new Dictionary<string,decimal>())),gameRoot,priceEra,images));
        }catch(Exception ex){totals.Children.Add(new TextBlock{Text="Totals unavailable: "+ex.Message,TextWrapping=TextWrapping.Wrap});}
    }
    void DisposeResourceImages(){foreach(var image in resourceImages)image.Dispose();resourceImages.Clear();}
    public void Dispose(){foreach(var image in images)image.Dispose();images.Clear();DisposeResourceImages();}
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
