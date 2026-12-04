using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Text.RegularExpressions;
namespace WorldOverhaul.Injector;

internal sealed class RailUpgradeEditor : StackPanel, IDisposable
{
    private readonly DefinitionDraft draft;
    private readonly IReadOnlyList<InfrastructureDefinition> rails;
    private readonly List<Bitmap> images = [];
    private readonly IReadOnlyList<RailClassEntry> profiles;
    private readonly string currentFamily;
    internal RailUpgradeEditor(DefinitionDraft draft, IReadOnlyList<InfrastructureDefinition> rails,IReadOnlyList<RailClassEntry>? profiles=null,string currentFamily="rails")
    { this.draft=draft;this.rails=rails;this.profiles=profiles??[];this.currentFamily=currentFamily;Name="RailUpgrades";Spacing=10;Refresh(); }
    internal static string Value(string text,string key)=>InfrastructureDefinitions.Directives(text).FirstOrDefault(d=>d.Key=="$"+key).Value??"";
    internal static HashSet<string> Selected(string text)=>InfrastructureDefinitions.Directives(text).Where(d=>d.Key=="$CONVERT_TO").Select(d=>d.Value).ToHashSet(StringComparer.Ordinal);
    internal static string SetTarget(string text,string target,bool selected)
    {
        if(string.IsNullOrWhiteSpace(target)||target.Any(char.IsWhiteSpace)||target.IndexOfAny(['#','"','\r','\n'])>=0||target.Contains("//"))throw new IOException("Invalid upgrade target.");
        if(Selected(text).Contains(target)==selected)return text;
        if(selected){string nl=text.Contains("\r\n")?"\r\n":"\n";return text+(text.EndsWith('\n')?"":nl)+"$CONVERT_TO "+target+nl;}
        return Regex.Replace(text,@"^[ \t]*\$CONVERT_TO\b[^\r\n]*(?:\r?\n|$)",m=>Value(m.Value,"CONVERT_TO")==target?"":m.Value,RegexOptions.Multiline|RegexOptions.IgnoreCase);
    }
    internal static string? Unavailable(InfrastructureDefinition rail,string currentClass,string currentId,IReadOnlyList<RailClassEntry>? profiles=null,string? currentText=null,string currentFamily="rails",IReadOnlyList<InfrastructureDefinition>? definitions=null)
    {
        if(Value(rail.Original,"INTERNAL_NAME")==currentId)return "This is the current railway.";
        if(rail.Error!=null)return "Definition could not be read.";
        string targetClass=Value(rail.Original,"RAIL_CLASS");
        if(!SharesVehicleGroup(currentClass,targetClass,profiles??[]))return "No shared vehicle group.";
        if(rail.Disabled)return "This railway is disabled.";
        if(Form(rail)!=0)return "Choose a surface railway as the upgrade target.";
        int sourceForm=currentFamily=="rail_bridges"?1:Value(currentText??"","FORM")=="TUNNEL"?2:0;
        string group=Value(currentText??"","CONVERSION_GROUP");
        if(sourceForm!=0&&group.Length>0) {
            int Count(string cls)=>(definitions??[]).Count(r=>Value(r.Original,"INTERNAL_NAME")!=currentId&&r.Error==null&&!r.Disabled&&Form(r)==sourceForm&&
                Value(r.Original,"POWER_MODE")==Value(rail.Original,"POWER_MODE")&&Value(r.Original,"RAIL_CLASS")==cls&&Value(r.Original,"CONVERSION_GROUP")==group);
            int matches=Count(targetClass);if(matches==0&&targetClass!=currentClass)matches=Count(currentClass);
            if(matches!=1)return "No unique bridge or tunnel counterpart in this conversion group.";
        }
        return null;
    }
    internal static bool SharesVehicleGroup(string first,string second,IReadOnlyList<RailClassEntry> profiles)
    {
        string[]? Groups(string id)=>profiles.FirstOrDefault(p=>p.Id.Equals(id,StringComparison.OrdinalIgnoreCase))?.VehicleGroup.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        var a=Groups(first);var b=Groups(second);
        if(a==null||a.Length==0||b==null||b.Length==0)return (a==null||a.Length==0)&&(b==null||b.Length==0)&&first.Equals(second,StringComparison.OrdinalIgnoreCase);
        return a.Intersect(b,StringComparer.OrdinalIgnoreCase).Any();
    }
    private static int Form(InfrastructureDefinition rail)=>Value(rail.Original,"FORM")=="TUNNEL"?2:
        Value(rail.Original,"FORM")=="BRIDGE"||InfrastructureDefinitions.Directives(rail.Original).Any(d=>d.Key.StartsWith("$CATEGORY_RAIL_BRIDGE",StringComparison.Ordinal))||rail.Path.Replace('\\','/').Split('/').Contains("rail_bridges")?1:0;
    internal void Refresh()
    {
        Children.Clear();Dispose();
        Children.Add(new TextBlock {Text="Can be upgraded to",FontSize=20,FontWeight=FontWeight.SemiBold});
        Children.Add(new TextBlock {Text="Choose compatible surface railway upgrade targets. Changes are saved with the railway.",FontSize=15,Foreground=Brush.Parse("#40392F"),TextWrapping=TextWrapping.Wrap});
        string railClass=draft.Get("RAIL_CLASS")??"",own=draft.Get("INTERNAL_NAME")??"";
        var selected=Selected(draft.Text);var cards=new WrapPanel();Children.Add(cards);
        var candidates=rails.Where(r=>(SharesVehicleGroup(Value(r.Original,"RAIL_CLASS"),railClass,profiles)&&Form(r)!=1&&Value(r.Original,"INTERNAL_NAME")!=own)||selected.Contains(Value(r.Original,"INTERNAL_NAME"))).ToList();
        foreach(string missing in selected.Where(id=>!candidates.Any(r=>Value(r.Original,"INTERNAL_NAME")==id)))
            candidates.Add(new("",missing,"","",false,"$INTERNAL_NAME "+missing,"Target is missing from the rail catalogue."));
        foreach(var rail in candidates){
            string id=Value(rail.Original,"INTERNAL_NAME");if(id.Length==0)continue;
            string? reason=Unavailable(rail,railClass,own,profiles,draft.Text,currentFamily,rails);bool active=selected.Contains(id);
            var content=new StackPanel {Width=124,Spacing=6};
            var preview=new Image {Width=56,Height=56,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center};
            try {if(rail.Icon.Length>0&&File.Exists(rail.Icon)&&new FileInfo(rail.Icon).Length<=DefinitionIcon.MaxBytes){var bitmap=new Bitmap(rail.Icon);images.Add(bitmap);preview.Source=bitmap;}}catch(IOException){}catch(ArgumentException){}
            if(preview.Source!=null)content.Children.Add(preview);else content.Children.Add(new TextBlock {Text="No icon",Height=56,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
            content.Children.Add(new TextBlock {Text=rail.Name,FontSize=15,FontWeight=FontWeight.SemiBold,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center});
            if(reason!=null)content.Children.Add(new TextBlock {Text=reason,FontSize=13,TextWrapping=TextWrapping.Wrap,Foreground=Brush.Parse("#71392A")});
            var check=new CheckBox {Name="Upgrade_"+id,Content=content,IsChecked=active,IsEnabled=reason==null||active,VerticalContentAlignment=VerticalAlignment.Top};
            Avalonia.Automation.AutomationProperties.SetName(check,"Upgrade to "+rail.Name);
            ToolTip.SetTip(check,reason??id);
            check.IsCheckedChanged+=(_,_)=>{draft.Text=SetTarget(draft.Text,id,check.IsChecked==true);if(reason!=null&&!check.IsChecked.GetValueOrDefault())check.IsEnabled=false;};
            cards.Children.Add(new Border {Child=check,Padding=new(10),Margin=new(0,0,10,10),Background=Brush.Parse("#FFF9EC"),BorderBrush=Brush.Parse("#B9AC90"),BorderThickness=new(1),CornerRadius=new(4)});
        }
        if(candidates.Count==0)Children.Add(new TextBlock {Text="No compatible surface railways.",FontSize=15});
    }
    public void Dispose(){foreach(var image in images)image.Dispose();images.Clear();}
}
