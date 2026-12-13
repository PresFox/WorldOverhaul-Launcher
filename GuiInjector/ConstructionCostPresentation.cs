using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using System.Globalization;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal sealed record ConstructionCostPhase(string Token,string Basis,IReadOnlyDictionary<string,decimal> Resources);

// Shared presentation only: quantities remain full precision and this never changes recipes.
internal static class ConstructionCostPresentation
{
    internal const string ComponentsExplanation="Lamps, props, barriers and trees have their own construction costs. These are added to the base costs and can change with the selected era.";

    internal static Grid PhaseHeader(Control heading, Button add, Button change, Button delete)
    {
        var row = new Grid { ColumnDefinitions = new("*,Auto,Auto,Auto"), ColumnSpacing = 8 };
        row.Children.Add(heading);
        Grid.SetColumn(add, 1);
        row.Children.Add(add);
        Grid.SetColumn(change, 2);
        row.Children.Add(change);
        Grid.SetColumn(delete, 3);
        row.Children.Add(delete);
        foreach (var button in new[] { change, delete })
        {
            button.MinWidth = 0;
            button.Height = 30;
            button.FontSize = 12;
        }
        return row;
    }

    internal static StackPanel PhaseResources(string? name = null) =>
        new() { Name = name, Orientation = Orientation.Horizontal, Spacing = 6 };

    internal static ScrollViewer ScrollPhaseResources(Control resources) => new()
    {
        Content = resources,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
    };

    internal static Border PhaseResource(Control label, NumericUpDown amount, Button remove)
    {
        amount.Width = 108;
        amount.MinWidth = 0;
        amount.Height = amount.MinHeight = 26;
        amount.FontSize = 12;
        amount.Padding = new(4, 1);
        amount.VerticalAlignment = VerticalAlignment.Center;
        amount.FormatString = "0.############################";
        // The spinner template reserves 34 DIPs for each arrow.
        amount.Loaded += (_, _) =>
        {
            foreach (var arrow in amount.GetVisualDescendants().OfType<RepeatButton>())
                arrow.Width = arrow.MinWidth = 22;
        };
        var item = new Grid { ColumnDefinitions = new("Auto,Auto,Auto"), ColumnSpacing = 4 };
        item.Children.Add(label);
        Grid.SetColumn(amount, 1);
        item.Children.Add(amount);
        Grid.SetColumn(remove, 2);
        item.Children.Add(remove);
        return new Border { Classes = { "panel" }, Padding = new(4, 1), Margin = new(0), Child = item };
    }

    internal static Grid PriceHeader(string selectorName,string selectedEra,Action<string> selectEra)
    {
        var header=new Grid{ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=8};
        header.Children.Add(new TextBlock{Text="Total",FontWeight=FontWeight.Bold,VerticalAlignment=VerticalAlignment.Center});
        var label=new TextBlock{Text="Price era",VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumn(label,1);header.Children.Add(label);
        var buttons=PriceEraButtons(selectorName,selectedEra,selectEra);
        Grid.SetColumn(buttons,2);header.Children.Add(buttons);
        return header;
    }

    internal static StackPanel PriceEraButtons(string name,string selectedEra,Action<string> selectEra)
    {
        var group=new StackPanel{Name=name+"Buttons",Orientation=Orientation.Horizontal,Spacing=3,VerticalAlignment=VerticalAlignment.Center};
        foreach(var (year,era) in new[]{("1920","old"),("1950","mid"),("1980","late")}) {
            var button=new ToggleButton{Name=name+year,Content=year,Tag=era,MinWidth=76,Height=28,MinHeight=28,FontSize=12,
                FontWeight=FontWeight.SemiBold,Padding=new(8,3),HorizontalContentAlignment=HorizontalAlignment.Center};
            ToolTip.SetTip(button,"Construction costs in "+year);
            button.Click+=(_,_)=>{SetPriceEra(group,era);selectEra(era);};
            group.Children.Add(button);
        }
        SetPriceEra(group,selectedEra);
        return group;
    }
    internal static void SetPriceEra(StackPanel group,string era)
    {
        foreach(var button in group.Children.OfType<ToggleButton>()) {
            bool selected=Equals(button.Tag,era);
            button.IsChecked=selected;
            button.Background=Brush.Parse(selected?"#E7D8AE":"#F8F3E8");
            button.Foreground=Brush.Parse("#302D26");
            button.BorderBrush=Brush.Parse(selected?"#895D2D":"#9D8E73");
        }
    }
    internal static Button Button(string caption,string name,string kind="primary")
    {
        var button=new Button {Content=caption,Name=name,Classes={"editorAction","constructionAction"}};
        if(kind=="primary")button.Classes.Add("catalogueEditAction");
        if(kind is "danger" or "resource")button.Classes.Add("dangerAction");
        if(kind=="neutral")button.Classes.Add("secondaryAction");
        if(kind is "create" or "addResource")button.Classes.Add("saveAction");
        if(kind=="resource") {
            button.Classes.Add("resourceDelete");
            button.Content=new PathIcon {Width=16,Height=16,Data=StreamGeometry.Parse("M9 3H15V5H20V7H4V5H9Z M6 9H18L17 21H7Z")};
            ToolTip.SetTip(button,caption);Avalonia.Automation.AutomationProperties.SetName(button,caption);
        }
        if(kind=="addResource") {
            button.Classes.Remove("constructionAction");button.FontSize=12;button.FontWeight=FontWeight.SemiBold;
            button.Height=30;button.MinHeight=30;button.Padding=new(8,4);button.Margin=new(0,2,0,2);
        }
        return button;
    }
    internal static Border Info(string name,string explanation)
    {
        var info=new Border {Name=name,Width=15,Height=15,CornerRadius=new(8),Background=Brush.Parse("#087DBD"),BorderBrush=Brushes.White,BorderThickness=new(1),VerticalAlignment=VerticalAlignment.Center,
            Child=new TextBlock {Text="i",FontSize=11,FontWeight=FontWeight.Bold,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
        ToolTip.SetTip(info,new TextBlock {Text=explanation,MaxWidth=400,TextWrapping=TextWrapping.Wrap});ToolTip.SetShowDelay(info,200);
        Avalonia.Automation.AutomationProperties.SetName(info,name);Avalonia.Automation.AutomationProperties.SetHelpText(info,explanation);return info;
    }
    internal static string Number(decimal amount)
    {
        int digits=Math.Abs(amount)<10?2:0;
        return Math.Round(amount,digits,MidpointRounding.AwayFromZero).ToString(digits==2?"0.##":"0",CultureInfo.CurrentCulture);
    }
    internal static string BasisName(string basis)=>basis switch {
        "SEGMENT_LENGTH"=>"Per metre", "SURFACE_AREA"=>"Per square metre", "FIXED"=>"Fixed cost",
        "BRIDGE_SUPPORT_QUANTITY"=>"Per bridge support quantity", "BRIDGE_PILLAR_QUANTITY"=>"Per bridge pillar quantity",
        "PORTAL_COUNT"=>"Per tunnel portal", "NATIVE_SEGMENT_QUANTITY"=>"Per segment quantity",
        "FENCE_MESH_QUANTITY"=>"Per fence mesh quantity", "RAW_TAG0_COUNT"=>"Per pipe piece",
        "PIPE_EXCAVATION_DEPTH_SUM"=>"Per excavation quantity", "ITEM"=>"Per item", _=>DefinitionDraft.Label(basis)};
    // Categories come from the parser's bound catalogue identity, never from phase names.
    // Keep every projected phase (including repeated uses of one entry) in the sum.
    internal static Control Components(JsonElement phases,string gameRoot,string runtimeRoot,string era,decimal modifier,ICollection<Bitmap> images,bool compact=false)
    {
        var result=new StackPanel {Spacing=3};
        if(phases.GetArrayLength()==0) {result.Children.Add(new TextBlock {Text="No additional component costs in this era.",FontSize=11});return result;}
        string Value(JsonElement item,string key)=>item.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString()??"":"";
        var entries=new Dictionary<string,(string Name,string Type)>(StringComparer.OrdinalIgnoreCase);
        foreach(string family in phases.EnumerateArray().Select(p=>Value(p,"catalogueSource").Split('/')[0]).Where(f=>f.Length>0).Distinct(StringComparer.OrdinalIgnoreCase)) {
            try {
                foreach(var file in CatalogueFiles.Read(runtimeRoot,family))foreach(var entry in file.Entries.EnumerateArray()) {
                    string id=CatalogueIdentity.Reference(entry);
                    entries[family+"/"+id]=(Value(entry,"name"),Value(entry,"type"));
                }
            }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException) { /* Identity still supplies a truthful category when optional display metadata is unavailable. */ }
        }
        string Category(JsonElement phase) {
            string source=Value(phase,"catalogueSource"),family=source.Split('/')[0].ToLowerInvariant();
            string type=entries.GetValueOrDefault(source).Type??"";
            return family switch {
                "lights"=>"Lights", "tree_holes"=>"Trees / tree holes", "trees"=>"Trees",
                "planters"=>"Planters", "barriers"=>"Barriers",
                "poles" or "tram_poles" or "trolley_poles" or "rail_catenary"=>"Poles",
                "props" when type.Equals("planter",StringComparison.OrdinalIgnoreCase)=>"Planters",
                "props" when type.Equals("barrier",StringComparison.OrdinalIgnoreCase)=>"Barriers",
                "props" or "furniture"=>"Furniture", "surfaces"=>"Surfaces",
                ""=>"Other components", _=>DefinitionDraft.Label(family)};
        }
        Dictionary<string,ConstructionResources.Resource> definitions;
        try {definitions=ConstructionResources.Load(gameRoot).ToDictionary(r=>r.Id,StringComparer.OrdinalIgnoreCase);}
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException){definitions=new(StringComparer.OrdinalIgnoreCase);}
        string ResourceName(string id)=>id.Equals("workers",StringComparison.OrdinalIgnoreCase)?"Workdays":definitions.GetValueOrDefault(id)?.Name??DefinitionDraft.Label(id);
        ConstructionStartPrices? prices=null;string? priceError=null;
        try {prices=ConstructionStartPrices.Load(gameRoot);}
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException){priceError=ex.Message;}
        const string estimate="Estimated cost based on starting prices for the selected era. Actual prices are also influenced by distance. Prices generated from average prices in 1920 (old), 1950 (mid), 1980 (late). Default uses Mid-era starting prices. The cost modifier is included; totals use full precision.";
        foreach(var basis in phases.EnumerateArray().GroupBy(p=>Value(p,"amountBasis"),StringComparer.OrdinalIgnoreCase)) {
            var groups=basis.GroupBy(Category).OrderBy(g=>g.Key,StringComparer.CurrentCultureIgnoreCase).Select(g=>(Label:g.Key,Phases:g.ToArray())).ToList();
            groups.Add(("Total extra",basis.ToArray()));
            string[] resources=basis.SelectMany(p=>p.GetProperty("resources").EnumerateArray())
                .Select(r=>ConstructionStartPrices.NormalizeResource(r.GetProperty("resource").GetString()!))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(r=>r.Equals("workers",StringComparison.OrdinalIgnoreCase)?0:1)
                .ThenBy(ResourceName,StringComparer.CurrentCultureIgnoreCase).ToArray();
            result.Children.Add(new TextBlock {Text=BasisName(string.IsNullOrWhiteSpace(basis.Key)?"SEGMENT_LENGTH":basis.Key),FontSize=compact?11:14,FontWeight=FontWeight.SemiBold});
            var table=new Grid {Name="ComponentConstructionCosts",ColumnDefinitions=CostColumns(resources.Length),
                RowDefinitions=new(string.Join(",",Enumerable.Repeat("Auto",groups.Count+1)))};
            void Cell(Control content,int row,int column)=>TableCell(table,content,row,column,compact);
            Cell(new TextBlock {Text="Component",FontWeight=FontWeight.SemiBold},0,0);
            for(int column=0;column<resources.Length;++column)
                Cell(ResourceHeader(resources[column],ResourceName(resources[column]),definitions,gameRoot,images,compact),0,column+1);
            foreach(var (currency,column) in new[]{("RUB",resources.Length+1),("USD",resources.Length+2)})
                Cell(new StackPanel {Orientation=Orientation.Horizontal,Spacing=6,Children={new TextBlock {Text=currency,FontSize=compact?11:14,FontWeight=FontWeight.SemiBold},Info("ComponentConstruction"+currency+"Info",estimate)}},0,column);
            int row=0;
            foreach(var group in groups) {
                var amounts=group.Phases.SelectMany(p=>p.GetProperty("resources").EnumerateArray()).GroupBy(r=>ConstructionStartPrices.NormalizeResource(r.GetProperty("resource").GetString()!),StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g=>g.Key,g=>g.Sum(r=>r.GetProperty("amount").GetDecimal()*modifier),StringComparer.OrdinalIgnoreCase);
                decimal rub=0,usd=0;string? error=priceError;
                foreach(var amount in amounts) {
                    if(prices!=null&&prices.TryGet(amount.Key,era,out var rate)){rub+=amount.Value*rate.Rub;usd+=amount.Value*rate.Usd;}
                    else if(amount.Value!=0)error??="No starting price for "+ResourceName(amount.Key)+" in the selected era.";
                }
                ++row;
                string sources=string.Join("\n",group.Phases.Select(p=>Value(p,"catalogueSource")).Distinct().Select(source=>entries.TryGetValue(source,out var entry)&&entry.Name.Length>0?entry.Name+" ("+source+")":source));
                var label=new TextBlock {Text=group.Label,FontWeight=FontWeight.SemiBold};ToolTip.SetTip(label,sources);Cell(label,row,0);
                for(int column=0;column<resources.Length;++column) {
                    decimal amount=amounts.GetValueOrDefault(resources[column]);
                    var value=new TextBlock {Text=Number(amount),FontWeight=row==groups.Count?FontWeight.SemiBold:FontWeight.Normal};
                    ToolTip.SetTip(value,ResourceName(resources[column])+": "+amount.ToString(CultureInfo.CurrentCulture));Cell(value,row,column+1);
                }
                foreach(var (amount,column) in new[]{(rub,resources.Length+1),(usd,resources.Length+2)}) {
                    var value=new TextBlock {Text=error==null?Number(amount):"Unavailable",FontWeight=FontWeight.SemiBold};
                    ToolTip.SetTip(value,error??estimate);Cell(value,row,column);
                }
            }
            result.Children.Add(TableScroll(table));
        }
        return result;
    }
    internal static Control ResourceHeader(string resource,string name,IReadOnlyDictionary<string,ConstructionResources.Resource> definitions,
        string gameRoot,ICollection<Bitmap> images,bool compact)
    {
        string iconPath=definitions.GetValueOrDefault(resource)?.IconPath??"";
        if(iconPath.Length==0 && gameRoot.Length>0 && Path.GetFileName(resource)==resource)
            iconPath=Path.Combine(gameRoot,"media_soviet/resources",resource+".png");
        return ResourceHeader(name,iconPath,images,compact);
    }

    internal static Control ResourceHeader(string name,string iconPath,ICollection<Bitmap> images,bool compact)
    {
        var header=new StackPanel {Orientation=Orientation.Horizontal,Spacing=6,VerticalAlignment=VerticalAlignment.Center};
        if(File.Exists(iconPath))try {
            var bitmap=new Bitmap(iconPath);images.Add(bitmap);
            header.Children.Add(new Image {Source=bitmap,Width=compact?16:22,Height=compact?16:22});
        }catch(Exception){/* Optional artwork only. */}
        header.Children.Add(new TextBlock {Text=name,FontSize=compact?11:14,FontWeight=FontWeight.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        return header;
    }
    private static void TableCell(Grid table,Control content,int row,int column,bool compact)
    {
        if(content is TextBlock text)text.FontSize=compact?11:14;
        content.HorizontalAlignment=column==0?HorizontalAlignment.Left:HorizontalAlignment.Right;
        content.VerticalAlignment=VerticalAlignment.Center;
        var cell=new Border {Child=content,Padding=compact?new(9,6):new(12,7),MinWidth=column==0?(compact?110:150):(compact?80:110),
            Background=Brush.Parse(row==0?"#DFD7C0":row%2==0?"#F0E9D8":"#F8F3E8"),BorderBrush=Brush.Parse("#CEC4AD"),
            BorderThickness=new(column==0?1:0,row==0?1:0,1,1)};
        Grid.SetRow(cell,row);Grid.SetColumn(cell,column);table.Children.Add(cell);
    }
    private static ColumnDefinitions CostColumns(int resourceCount)=>new("Auto,"+string.Join(",",Enumerable.Repeat("*",resourceCount+2)));
    private static Control TableScroll(Grid table)=>new ScrollViewer {Content=table,
        HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,
        HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
    internal static Control Totals(IEnumerable<ConstructionCostPhase> source,string gameRoot,string era,ICollection<Bitmap> images,decimal modifier=1,string defaultBasis="SEGMENT_LENGTH",bool compact=false,bool preciseQuantities=false)
    {
        var phases=source.Select(p=>p with {Basis=string.IsNullOrWhiteSpace(p.Basis)?defaultBasis:p.Basis.ToUpperInvariant()}).ToArray();
        var result=new StackPanel {Spacing=compact?4:8};
        if(phases.Length==0){result.Children.Add(new TextBlock {Text="None",Foreground=Brush.Parse("#706855")});return result;}
        Dictionary<string,ConstructionResources.Resource> definitions;
        try {definitions=ConstructionResources.Load(gameRoot).ToDictionary(r=>r.Id,StringComparer.OrdinalIgnoreCase);}
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException){definitions=new(StringComparer.OrdinalIgnoreCase);}
        string Name(string resource)=>resource.Equals("workers",StringComparison.OrdinalIgnoreCase)?"Workdays":definitions.TryGetValue(resource,out var definition)?definition.Name:DefinitionDraft.Label(resource);
        ConstructionStartPrices? prices=null;string? catalogueError=null;
        try {prices=ConstructionStartPrices.Load(gameRoot);}
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException){catalogueError=ex.Message;}
        // Fixed cost belongs to a whole length/area calculation only when it is the
        // sole other basis. In mixed structural recipes show each quantity separately.
        var bases=phases.Select(p=>p.Basis).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        bool combineFixed=bases.Count(b=>b!="FIXED")==1&&bases.Any(b=>b is "SEGMENT_LENGTH" or "SURFACE_AREA");
        string groupedBasis=combineFixed?bases.First(b=>b!="FIXED"):"";
        var groups=phases.GroupBy(p=>combineFixed?groupedBasis:p.Basis,StringComparer.OrdinalIgnoreCase).ToArray();
        foreach(var group in groups) {
            string basis=group.Key;
            var totals=new Dictionary<string,(decimal Scaled,decimal Fixed)>(StringComparer.OrdinalIgnoreCase);
            foreach(var phase in group)foreach(var item in phase.Resources) {
                string id=ConstructionStartPrices.NormalizeResource(item.Key);decimal amount=item.Value*modifier;totals.TryGetValue(id,out var old);
                totals[id]=phase.Basis=="FIXED"?(old.Scaled,old.Fixed+amount):(old.Scaled+amount,old.Fixed);
            }
            string[] resources=totals.Keys.OrderBy(r=>r.Equals("workers",StringComparison.OrdinalIgnoreCase)?0:1).ThenBy(Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
            if(resources.Length==0)continue;
            bool length=basis=="SEGMENT_LENGTH",area=basis=="SURFACE_AREA";
            decimal[] quantities=length||area?[1,100,1000]:[1];
            if(groups.Length>1||(!length&&!area))result.Children.Add(new TextBlock {Text=BasisName(basis),FontWeight=FontWeight.SemiBold});
            var table=new Grid {Name="ConstructionTotals",ColumnDefinitions=CostColumns(resources.Length),RowDefinitions=new(string.Join(",",Enumerable.Repeat("Auto",quantities.Length+1)))};
            void Cell(Control child,int row,int column)=>TableCell(table,child,row,column,compact);
            Cell(new TextBlock {Text=length?"Distance":area?"Area":"Quantity",FontWeight=FontWeight.SemiBold},0,0);
            var rates=new Dictionary<string,ConstructionStartPrices.Price>(StringComparer.OrdinalIgnoreCase);string? error=catalogueError;
            for(int column=0;column<resources.Length;column++) {
                string resource=resources[column];
                Cell(ResourceHeader(resource,Name(resource),definitions,gameRoot,images,compact),0,column+1);
                if(prices!=null&&prices.TryGet(resource,era,out var rate))rates[resource]=rate;
                else if(totals[resource]!=(0m,0m))error??="No starting price for "+Name(resource)+" in the selected era.";
            }
            foreach(var (currency,column) in new[]{("RUB",resources.Length+1),("USD",resources.Length+2)}) {
                string explanation="Estimated cost based on starting prices for the selected era. Actual prices are also influenced by distance. Prices generated from average prices in 1920 (old), 1950 (mid), 1980 (late).";
                if(era.Equals("default",StringComparison.OrdinalIgnoreCase))explanation+=" Default uses Mid-era starting prices.";
                if(error!=null)explanation+=" Prices are unavailable: "+error;
                Cell(new StackPanel {Orientation=Orientation.Horizontal,Spacing=6,Children={new TextBlock {Text=currency,FontSize=compact?11:14,FontWeight=FontWeight.SemiBold},Info("Construction"+currency+"Info",explanation)}},0,column);
            }
            for(int row=0;row<quantities.Length;row++) {
                string label=length||area?"Cost per "+(quantities[row]==1?"":quantities[row].ToString(CultureInfo.InvariantCulture)+" ")+(area?"m²":"m"):BasisName(basis);
                Cell(new TextBlock {Text=label,FontWeight=FontWeight.SemiBold},row+1,0);decimal rub=0,usd=0;
                for(int column=0;column<resources.Length;column++) {
                    string resource=resources[column];var amount=totals[resource];decimal quantity=amount.Scaled*quantities[row]+amount.Fixed;
                    string value=preciseQuantities?quantity.ToString(quantity<1?"0.#########":"0.####",CultureInfo.CurrentCulture):Number(quantity);
                    Cell(new TextBlock {Text=value,HorizontalAlignment=HorizontalAlignment.Right},row+1,column+1);
                    if(rates.TryGetValue(resource,out var rate)){rub+=quantity*rate.Rub;usd+=quantity*rate.Usd;}
                }
                foreach(var (amount,column) in new[]{(rub,resources.Length+1),(usd,resources.Length+2)}) {
                    var value=new TextBlock {Text=error==null?Number(amount):"Unavailable",HorizontalAlignment=HorizontalAlignment.Right,FontWeight=FontWeight.SemiBold};if(error!=null)ToolTip.SetTip(value,error);Cell(value,row+1,column);
                }
            }
            result.Children.Add(TableScroll(table));
        }
        return result;
    }
}
