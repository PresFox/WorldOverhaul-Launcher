using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private void CreateContentOverview()
    {
        page.Children.Add(new TextBlock{Text="Choose the type of content you want to create.",FontSize=16,Foreground=Brush.Parse("#40392F"),Margin=new(0,0,0,10)});
        var grid=new Grid{Name="CreateContentTiles",ColumnDefinitions=new("*,*"),RowDefinitions=new("Auto,Auto,Auto,Auto,Auto"),ColumnSpacing=18,RowSpacing=18};
        Add("Surfaces","Road, footpath and divider surfaces","#315F48","M 6,8 H 58 V 56 H 6 Z M 6,24 H 58 M 6,40 H 58 M 22,8 V 24 M 42,24 V 40 M 22,40 V 56",0,0);
        Add("Lights","Streetlights and lamp models","#285B78","M 16,57 H 40 M 27,57 V 15 Q 27,7 37,7 H 46 M 39,7 V 13 H 54 V 7 Z M 42,19 L 38,27 M 47,20 V 30 M 52,19 L 57,27",0,1);
        Add("Rail class","Track dimensions and compatibility","#604F79","M 20,4 V 60 M 44,4 V 60 M 12,12 H 52 M 12,25 H 52 M 12,39 H 52 M 12,53 H 52",1,0,available:RailClassMenuAvailable);
        Add("Barriers","Barrier models, materials and previews","#76513F","M 5,22 H 59 V 38 H 5 Z M 13,38 V 57 M 51,38 V 57 M 10,22 L 24,38 M 30,22 L 44,38 M 50,22 L 59,31",1,1);
        Add("Pylons & wires","Overhead pylons, cables and wire attachments","#456258","M 32,5 L 12,58 M 32,5 L 52,58 M 17,43 H 47 M 22,28 H 42 M 10,18 H 54 M 10,18 V 25 M 54,18 V 25",2,0);
        Add("Street furniture","Benches, bins and seasonal props","#765C3F","M 8,18 H 56 V 32 H 8 Z M 8,39 H 56 M 14,39 V 56 M 50,39 V 56",2,1);
        Add("Trees","Species, seasons and tree appearance","#426B43","M 32,4 L 9,32 H 20 L 6,46 H 27 V 60 H 37 V 46 H 58 L 44,32 H 55 Z",3,0);
        Add("Tree holes","Tree surrounds and ground placement","#75654B","M 6,34 L 32,20 L 58,34 L 32,48 Z M 22,34 A 10,5 0 1 0 42,34 A 10,5 0 1 0 22,34",3,1);
        Add("Markings","Line profiles, colours and blueprints","#56636A","M 10,4 V 60 M 54,4 V 60 M 32,4 V 16 M 32,26 V 38 M 32,48 V 60",4,0);
        page.Children.Add(grid);
        void Add(string title,string description,string colour,string drawing,int row,int column,bool available=true)
        {
            var icon=new Avalonia.Controls.Shapes.Path{Data=Geometry.Parse(drawing),Stroke=Brush.Parse("#FFF0D6"),StrokeThickness=3,
                Width=46,Height=46,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            var categoryMark=new Border{Width=76,Height=76,CornerRadius=new(5),Background=Brush.Parse(colour),HorizontalAlignment=HorizontalAlignment.Center,Child=icon};
            var body=new StackPanel{Spacing=10,HorizontalAlignment=HorizontalAlignment.Stretch,Children={categoryMark}};
            var button=new Button{Name="CreateContent_"+title.Replace(" ",""),Content=body,Classes={"editorAction","secondaryAction"},Padding=new(20),MinHeight=220,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            Grid.SetRow(button,row);Grid.SetColumn(button,column);grid.Children.Add(button);
            if (!available)
            {
                var caption = MarkEditorComingSoon(button,title);
                caption.HorizontalAlignment = HorizontalAlignment.Center;
                foreach (var line in caption.Children.OfType<TextBlock>()) line.TextAlignment = TextAlignment.Center;
                body.Children.Add(caption);
                Avalonia.Automation.AutomationProperties.SetHelpText(button,description);
                return;
            }
            bool canAdd = title != "Pylons & wires" && (title != "Rail class" || UiAudience.CurrentMode == LauncherMode.ContentCreator);
            string actions = canAdd ? "Browse, add and edit" : "Browse and edit";
            body.Children.Add(new TextBlock{Text=title,FontSize=24,FontWeight=FontWeight.Bold,TextAlignment=TextAlignment.Center});
            body.Children.Add(new TextBlock{Text=description,FontSize=14,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center});
            body.Children.Add(new TextBlock{Text=actions,FontSize=12,Foreground=Brush.Parse("#625744"),TextAlignment=TextAlignment.Center});
            Avalonia.Automation.AutomationProperties.SetName(button,title+" — "+actions);
            button.Click+=(_,_)=>{
                if(title=="Surfaces"){SurfaceLibraryOverview();return;}
                if(title=="Pylons & wires"){ElectricityContentOverview();return;}
                if(title=="Lights"){RoadContentOverview(RoadContentKind.Lights);return;}
                if(title=="Barriers"){RoadContentOverview(RoadContentKind.Barriers);return;}
                if(title=="Rail class"){RailClassOverview();return;}
                if(title=="Street furniture"){RoadContentOverview(RoadContentKind.Props);return;}
                if(title=="Tree holes"){RoadContentOverview(RoadContentKind.TreeHoles);return;}
                if(title=="Trees"){TreeContentOverview();return;}
                if(title=="Markings"){MarkingContentOverview();return;}
                page.Children.Clear();
                page.Children.Add(new TextBlock{Text=title,Classes={"heading"}});
                var back=EditorActionButton("Back to Create content",()=>Navigate("create_content"));back.Classes.Add("secondaryAction");
                page.Children.Add(Panel(new StackPanel{Spacing=12,Children={new TextBlock{Text="Editor coming soon",FontSize=22,FontWeight=FontWeight.SemiBold},new TextBlock{Text="The "+title.ToLowerInvariant()+" editor is not available yet.",FontSize=16},back}}));
            };
        }
    }
}
