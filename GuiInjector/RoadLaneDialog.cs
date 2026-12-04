using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using System.Globalization;

namespace WorldOverhaul.Injector;

internal sealed record NewRoadLane(RoadLane Lane,int Position);

// Only returns a new in-memory lane after confirmation; the owning editor
// inserts it into its draft. Cancel/window close never touches that draft.
internal sealed class RoadLaneDialog : Window
{
    internal RoadLaneDialog(RoadLayoutDraft layout,bool horizontalPreview=false)
    {
        Name="AddRoadLaneDialog";Title="Add lane";Width=560;SizeToContent=SizeToContent.Height;
        CanResize=false;ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=Brush.Parse("#F5EFE1");FontSize=13;
        int kind=0,direction=0,special=-1;decimal[] widths=[4.6m,4.6m,2m,1.5m];
        var panel=new StackPanel{Margin=new(20),Spacing=12};Content=panel;
        panel.Children.Add(new TextBlock{Text="Add lane",FontSize=22});
        var width=new NumericUpDown{Name="NewLaneWidth",Value=4.6m,Text=4.6m.ToString(CultureInfo.CurrentCulture),Minimum=1m,Maximum=1000,Increment=.1m,FormatString="0.###",MinHeight=32,IsEnabled=false,ShowButtonSpinner=false};
        var widthLabel=new TextBlock{Text="Width (m) · fixed",FontSize=12};
        var vehicleOptions=new StackPanel{Spacing=8};
        var tramsOnly=new ToggleButton{Name="NewLaneTramsOnly",Content="Trams only",IsVisible=false,FontSize=13,Padding=new(8,4),MinHeight=30,HorizontalAlignment=HorizontalAlignment.Right};
        ToolTip.SetTip(tramsOnly,layout.Bridge?"Allow only trams":"Allow only trams; road vehicles may still cross this lane");
        var junctions=new CheckBox{Name="NewLaneJunctions",Content="Junctions can cross this divider",FontSize=13,MinHeight=28,IsVisible=false};
        var typeOptions=Options(["Vehicle lane","Shared lane","Pedestrian lane","Divider"],0,i=>{
            if(kind>=2&&decimal.TryParse(width.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var previous)&&previous>=width.Minimum&&previous<=1000)widths[kind]=previous;
            kind=i;width.IsEnabled=i>=2;width.ShowButtonSpinner=i>=2;width.Minimum=i==3 ? .01m : 1m;width.Value=widths[i];width.Text=widths[i].ToString(CultureInfo.CurrentCulture);
            widthLabel.Text=i<2?"Width (m) · fixed":"Width (m)";vehicleOptions.IsVisible=i<2;junctions.IsVisible=i==3&&!layout.Bridge;
            if(i!=0)tramsOnly.IsChecked=false;
        },"NewLaneType");panel.Children.Add(Field("Lane type",typeOptions));
        tramsOnly.Click+=(_,_)=>{if(tramsOnly.IsChecked==true&&kind==1)((Button)typeOptions.Children[0]).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));};
        var surfaces=layout.Catalogue.Surfaces;
        int surfaceIndex=surfaces.FindIndex(s=>s.Id=="asphalt_lane");
        var surface=new ComboBox{Name="NewLaneSurface",ItemsSource=surfaces.Select(s=>s.Name).ToArray(),SelectedIndex=surfaceIndex<0?0:surfaceIndex,MinHeight=32,HorizontalAlignment=HorizontalAlignment.Stretch};
        var dimensions=new Grid{ColumnDefinitions=new("*,120"),ColumnSpacing=12};dimensions.Children.Add(Field("Surface",surface));
        var widthField=new StackPanel{Spacing=3,Children={widthLabel,width}};Grid.SetColumn(widthField,1);dimensions.Children.Add(widthField);panel.Children.Add(dimensions);
        var travel=new Grid{ColumnDefinitions=new("*,*"),ColumnSpacing=12};
        travel.Children.Add(Field("Direction",Options(horizontalPreview?["→ Forward","← Reverse"]:["↑ Forward","↓ Reverse"],0,i=>direction=i,"NewLaneDirection")));
        var support=Field("Support",Options(["Tram","Trolley"],-1,i=>{special=i;tramsOnly.IsVisible=i==0;if(i!=0)tramsOnly.IsChecked=false;},"NewLaneSpecial",true));Grid.SetColumn(support,1);travel.Children.Add(support);
        vehicleOptions.Children.Add(travel);vehicleOptions.Children.Add(tramsOnly);panel.Children.Add(vehicleOptions);panel.Children.Add(junctions);
        int count=layout.Lanes.Count;
        string[] positions=Enumerable.Range(0,count+1).Select(i=>i==0?(horizontalPreview?"Far left · top in preview · before lane 1":"Far left · before lane 1"):i==count?(horizontalPreview?$"Far right · bottom in preview · after lane {count}":$"Far right · after lane {count}"):$"Between lanes {i} and {i+1}").ToArray();
        var position=new ComboBox{Name="NewLanePosition",ItemsSource=positions,SelectedIndex=count,MinHeight=32,HorizontalAlignment=HorizontalAlignment.Stretch};
        panel.Children.Add(Field("Position across the road · left to right",position));
        var error=new TextBlock{Name="NewLaneError",Foreground=Brush.Parse("#9C352A"),TextWrapping=TextWrapping.Wrap,IsVisible=false};panel.Children.Add(error);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=8};
        var cancel=ActionButton("Cancel",()=>Close(null),"secondaryAction");cancel.IsCancel=true;cancel.Name="CancelNewLane";actions.Children.Add(cancel);
        var add=ActionButton("Add lane",()=>{
            if(!decimal.TryParse(width.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var value)||value<width.Minimum||value>1000){error.Text=kind==3?"Enter a width between 0.01 and 1000 metres.":"Enter a width between 1 and 1000 metres.";error.IsVisible=true;return;}
            if(surface.SelectedIndex<0||surface.SelectedIndex>=surfaces.Count||position.SelectedIndex<0||position.SelectedIndex>count){error.Text="Choose a surface and a position.";error.IsVisible=true;return;}
            if(layout.BridgeLaneWidthError(layout.TotalWidth+(kind<2?4.6:(double)value)) is string widthError){error.Text=widthError;error.IsVisible=true;return;}
            var lane=new RoadLane{Width=kind<2?4.6:(double)value,Surface=surfaces[surface.SelectedIndex].Id,Vehicles=kind<2,Pedestrians=kind is 1 or 2,Direction=kind<2?(direction==0?"A_TO_B":"B_TO_A"):kind==2?"BOTH":"NONE",Special=kind<2&&special>=0?(special==0?"tram":"trolley"):"none",Junctions=!layout.Bridge&&kind==3&&junctions.IsChecked==true};
            if(kind<2&&special==0&&tramsOnly.IsChecked==true)lane.SetTramsOnly(true);
            Close(new NewRoadLane(lane,position.SelectedIndex));
        },"saveAction");add.Name="ConfirmNewLane";add.IsDefault=true;actions.Children.Add(add);panel.Children.Add(actions);
    }
    private static StackPanel Field(string title,Control control)=>new(){Spacing=3,Children={new TextBlock{Text=title,FontSize=12},control}};
    private static Button ActionButton(string title,Action action,string role){var button=new Button{Content=title,Classes={"editorAction",role},FontSize=13,Padding=new(12,6),MinHeight=32};button.Click+=(_,_)=>action();return button;}
    private static Grid Options(string[] labels,int selected,Action<int> change,string name,bool allowNone=false)
    {
        var group=new Grid{Name=name,ColumnDefinitions=new(string.Join(",",labels.Select(_=>"*"))),ColumnSpacing=4};
        void Refresh(){for(int i=0;i<group.Children.Count;i++)((ToggleButton)group.Children[i]).IsChecked=i==selected;}
        for(int i=0;i<labels.Length;i++) {
            int option=i;var button=new ToggleButton{Name=name+"Option"+i,Content=labels[i],IsChecked=i==selected,FontSize=13,MinHeight=32,Padding=new(7,4),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Center};AutomationProperties.SetName(button,labels[i]);
            button.Click+=(_,_)=>{selected=allowNone&&selected==option?-1:option;Refresh();change(selected);};Grid.SetColumn(button,i);group.Children.Add(button);
        }
        return group;
    }
}
