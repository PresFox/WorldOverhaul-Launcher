using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

internal sealed class NewBridgeDialog : Window
{
    internal sealed record Selection(RoadBridgePreset Type,string Name);
    internal Action<Selection>? OpenStandaloneEditor {get;set;}
    internal NewBridgeDialog(RoadCatalogue catalogue)
    {
        Title="Create new bridge";Name="NewBridgeDialog";Width=1040;Height=650;MinWidth=720;MinHeight=480;
        ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=Brush.Parse("#F0E9D8");Foreground=Brush.Parse("#29352F");
        var images=new List<Bitmap>();Closed+=(_,_)=>{foreach(var image in images)image.Dispose();};
        var root=new Grid{Margin=new(20),RowDefinitions=new("Auto,*"),RowSpacing=14};Content=root;
        var error=new TextBlock{Name="NewBridgeError",Foreground=Brush.Parse("#AD3838"),TextWrapping=TextWrapping.Wrap,IsVisible=false};
        root.Children.Add(new StackPanel{Spacing=5,Children={
            new TextBlock{Text="Choose a bridge",FontSize=24,FontWeight=FontWeight.SemiBold},
            new TextBlock{Text="Click a bridge to open its editor.",FontSize=13,Foreground=Brush.Parse("#68624F")},error
        }});
        var choices=new WrapPanel{Name="NewBridgeType",Orientation=Orientation.Horizontal};
        var scroll=new ScrollViewer{Content=choices,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto};Grid.SetRow(scroll,1);root.Children.Add(scroll);
        bool opening=false;
        foreach(var type in catalogue.Bridges) {
            var card=new BridgeTypeCard(type,images,"NewBridgeCard_"+type.Id);
            card.Click+=(_,_)=> {
                if(opening)return;
                opening=true;
                try {
                    error.IsVisible=false;
                    var result=new Selection(type,"");
                    if(OpenStandaloneEditor is {} launch)launch(result);else Close(result);
                }catch(Exception ex){error.Text=ex.Message;error.IsVisible=true;}
                finally {opening=false;}
            };
            choices.Children.Add(card);
        }
        if(catalogue.Bridges.Count==0)choices.Children.Add(new TextBlock{Text="No bridge types are available in the catalogue.",Margin=new(5),TextWrapping=TextWrapping.Wrap});
        choices.Children.Add(BridgeTypeCard.CreateNewTile());
        KeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}};
    }

}
