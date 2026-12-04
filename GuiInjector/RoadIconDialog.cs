using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal enum RoadIconChoice { Cancel,Keep,Generate }
internal sealed class RoadIconDialog : Window
{
    internal RoadIconDialog()
    {
        Title="Update road icon?";Name="RoadIconDialog";Width=600;Height=205;CanResize=false;ShowInTaskbar=false;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;Background=Brush.Parse("#F0E9D8");
        var panel=new StackPanel{Margin=new(20),Spacing=14};Content=panel;
        panel.Children.Add(new TextBlock{Text="Your road icon is out of date",FontSize=20,FontWeight=FontWeight.SemiBold});
        panel.Children.Add(new TextBlock{Text="The road layout has changed since the icon was last generated. Generate a new icon from the current preview before saving?",TextWrapping=TextWrapping.Wrap});
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=8};panel.Children.Add(buttons);
        void Add(string text,string name,RoadIconChoice choice,bool primary=false) {
            var button=new Button{Content=text,Name=name,Padding=new(12,8)};
            if(primary){button.Background=Brush.Parse("#9C352A");button.Foreground=Brushes.White;}
            button.Click+=(_,_)=>Close(choice);buttons.Children.Add(button);
        }
        Add("Cancel","CancelRoadIconSave",RoadIconChoice.Cancel);
        Add("Save without new icon","KeepRoadIcon",RoadIconChoice.Keep);
        Add("Generate and save","GenerateRoadIconAndSave",RoadIconChoice.Generate,true);
    }
}
