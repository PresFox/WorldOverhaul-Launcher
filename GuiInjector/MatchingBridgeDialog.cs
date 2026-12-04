using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

internal sealed class MatchingBridgeDialog : Window
{
    private bool opening;
    internal MatchingBridgeDialog(RoadLayoutDraft road)
    {
        Title="Create matching bridge";Name="MatchingBridgeDialog";Width=1040;Height=700;MinWidth=720;MinHeight=480;
        ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;Background=Brush.Parse("#F0E9D8");Foreground=Brush.Parse("#29352F");
        var images=new List<Bitmap>();Closed+=(_,_)=>{foreach(var image in images)image.Dispose();};
        Closing+=(_,e)=>{if(opening)e.Cancel=true;};
        var panel=new Grid{Margin=new(20),RowDefinitions=new("Auto,*,Auto,Auto"),RowSpacing=12};Content=panel;
        var intro=new StackPanel{Spacing=7};intro.Children.Add(new TextBlock{Text="Create a matching bridge?",FontSize=24,FontWeight=FontWeight.SemiBold});
        intro.Children.Add(new TextBlock{Text="Choose a bridge to open its editor with your road's lanes. Trees are removed and crossings blocked. Review the bridge and enter its name and speeds before saving.",TextWrapping=TextWrapping.Wrap});
        string electric=road.Lanes.Any(l=>l.Special is "tram" or "trolley")?" · Trams / trolleys":"";
        intro.Children.Add(new TextBlock{Text=$"{road.Draft.Source.Name} · {road.TotalWidth:0.##} m combined lane width · {road.Draft.Get("MAX_DRIVING_SPEED")} km/h{electric}",TextWrapping=TextWrapping.Wrap,FontWeight=FontWeight.SemiBold});panel.Children.Add(intro);
        var list=new WrapPanel{Name="MatchingBridgeTypes",Orientation=Orientation.Horizontal};
        var scroll=new ScrollViewer{Content=list,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto};Grid.SetRow(scroll,1);panel.Children.Add(scroll);
        var error=new TextBlock{Name="MatchingBridgeError",TextWrapping=TextWrapping.Wrap,Foreground=Brush.Parse("#9C352A")};Grid.SetRow(error,2);panel.Children.Add(error);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=9};
        var footer=new Border{BorderBrush=Brush.Parse("#C9BDA5"),BorderThickness=new(0,1,0,0),Padding=new(0,12,0,0),Child=buttons};Grid.SetRow(footer,3);panel.Children.Add(footer);
        var skip=new Button{Name="SkipMatchingBridges",Content="Not now",Padding=new(14,8),MinWidth=100,MinHeight=38,IsCancel=true,Classes={"editorAction","secondaryAction"}};skip.Click+=(_,_)=>Close();buttons.Children.Add(skip);
        foreach(var type in road.Catalogue.Bridges) {
            var card=new BridgeTypeCard(type,images,"MatchingBridgeCard_"+type.Id);
            var issues=MatchingBridge.CompatibilityIssues(road,type);
            if(issues.Count>0)card.SetUnavailable(string.Join("\n",issues));
            card.Click+=async(_,_)=> {
                if(opening||!card.IsEnabled)return;
                opening=true;scroll.IsEnabled=false;skip.IsEnabled=false;error.Text="";
                try {
                    var draft=await Task.Run(()=>MatchingBridge.EditableDraft(road,type));
                    opening=false;Close(draft);
                }catch(Exception ex){error.Text=ex.Message;}
                finally {opening=false;scroll.IsEnabled=true;skip.IsEnabled=true;}
            };
            list.Children.Add(card);
        }
        if(road.Catalogue.Bridges.Count==0)list.Children.Add(new TextBlock{Text="No bridge types are available in the catalogue.",Margin=new(5),TextWrapping=TextWrapping.Wrap});
        list.Children.Add(BridgeTypeCard.CreateNewTile());
    }
}
