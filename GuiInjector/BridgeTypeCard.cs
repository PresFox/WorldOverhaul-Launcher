using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Globalization;

namespace WorldOverhaul.Injector;

// Shared bridge catalogue presentation for blank and road-matching creation.
internal sealed class BridgeTypeCard : Button
{
    internal bool Selected {get;private set;}
    private string unavailable="";
    private Action? refresh;

    internal BridgeTypeCard(RoadBridgePreset type,List<Bitmap> images,string name,string action="Open editor →")
    {
        Name=name;MinWidth=302;Margin=new(5);Padding=new(0);
        HorizontalContentAlignment=HorizontalAlignment.Stretch;Cursor=new Cursor(StandardCursorType.Hand);
        string width=Limit(type.MaxWidthMetres,"m"),speed=Limit(type.MaxSpeedKmh,"km/h");
        string shape=type.BridgeType.Equals("curved",StringComparison.OrdinalIgnoreCase)?"Curved":"Straight only";
        string material=string.IsNullOrWhiteSpace(type.MaterialName)?"Material not specified":CultureInfo.CurrentCulture.TextInfo.ToTitleCase(type.MaterialName);
        AutomationProperties.SetName(this,$"{type.Name}, {material}, {shape}, maximum combined lane width {width}, maximum speed {speed}, trams and trolleys {(type.CanCarryTramsAndTrolleys?"allowed":"not allowed")}");
        Template=new FuncControlTemplate<Button>((control,_)=> {
            var body=new Grid{RowDefinitions=new("66,Auto,Auto,Auto"),RowSpacing=10};
            var top=new Grid{ColumnDefinitions=new("*,60"),ColumnSpacing=8};body.Children.Add(top);
            top.Children.Add(new StackPanel{Spacing=5,Children={
                new TextBlock{Text=type.Name,FontSize=17,FontWeight=FontWeight.SemiBold,TextWrapping=TextWrapping.Wrap},
                new TextBlock{Text=material,FontSize=12,Foreground=Brush.Parse("#66614F")}
            }});
            var iconFrame=new Border{Width=60,Height=60,Background=Brush.Parse("#E8E1CE"),CornerRadius=new(5),Padding=new(3)};
            try {
                string path=File.Exists(type.CataloguePreview)?type.CataloguePreview:type.Icon;
                if(File.Exists(path)){var image=new Bitmap(path);images.Add(image);iconFrame.Child=new Image{Source=image,Stretch=Stretch.Uniform};}
                else iconFrame.Child=new TextBlock{Text="No image",FontSize=10,TextWrapping=TextWrapping.Wrap,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            }catch(Exception ex)when(ex is IOException or ArgumentException or InvalidOperationException){ToolTip.SetTip(iconFrame,"Bridge image unavailable.");}
            Grid.SetColumn(iconFrame,1);top.Children.Add(iconFrame);
            var shapeBadge=new Border{Background=Brush.Parse("#E3EBDC"),CornerRadius=new(4),Padding=new(8,4),HorizontalAlignment=HorizontalAlignment.Left,
                Child=new TextBlock{Text=shape,FontSize=12,FontWeight=FontWeight.SemiBold,Foreground=Brush.Parse("#37523C")}};
            Grid.SetRow(shapeBadge,1);body.Children.Add(shapeBadge);
            var facts=new Grid{ColumnDefinitions=new("*,Auto"),RowDefinitions=new("Auto,Auto,Auto"),RowSpacing=8};Grid.SetRow(facts,2);body.Children.Add(facts);
            void Fact(int row,string label,string value,string? color=null) {
                var caption=new TextBlock{Text=label,FontSize=12,Foreground=Brush.Parse("#68624F")};Grid.SetRow(caption,row);facts.Children.Add(caption);
                var answer=new TextBlock{Text=value,FontSize=13,FontWeight=FontWeight.SemiBold,Foreground=Brush.Parse(color??"#29352F")};Grid.SetRow(answer,row);Grid.SetColumn(answer,1);facts.Children.Add(answer);
            }
            Fact(0,"Max lane width",width);Fact(1,"Maximum speed",speed);
            Fact(2,"Trams & trolleys",type.CanCarryTramsAndTrolleys?"✓ Yes":"× No",type.CanCarryTramsAndTrolleys?"#28794C":"#AD3838");
            var selection=new TextBlock{FontSize=12,FontWeight=FontWeight.SemiBold,MinHeight=18,MaxWidth=280,
                HorizontalAlignment=HorizontalAlignment.Left,TextWrapping=TextWrapping.Wrap};Grid.SetRow(selection,3);body.Children.Add(selection);
            var border=new Border{Child=body,Padding=new(14),BorderThickness=new(2),CornerRadius=new(7)};
            refresh=()=> {
                bool disabled=!IsEnabled;
                border.Background=Brush.Parse(disabled?"#EDE8DC":Selected?"#D4EAF9":control.IsPressed?"#CCE6FA":control.IsPointerOver?"#E4F2FD":"#FFFCF3");
                border.BorderBrush=Brush.Parse(disabled?"#C8BFA6":Selected?"#0078D4":control.IsKeyboardFocusWithin?"#DBA633":control.IsPointerOver?"#0078D4":"#C8BFA6");
                selection.Text=unavailable.Length>0?unavailable:Selected?"✓ Selected":action;
                selection.Foreground=Brush.Parse(disabled?"#8B4134":"#0067B5");
                iconFrame.Opacity=disabled?0.55:1;
                AutomationProperties.SetHelpText(this,selection.Text);
            };
            control.PropertyChanged+=(_,e)=>{if(e.Property==IsPointerOverProperty||e.Property==IsKeyboardFocusWithinProperty||e.Property==Button.IsPressedProperty||e.Property==IsEnabledProperty)refresh?.Invoke();};
            refresh();return border;
        });
    }

    internal void SetSelected(bool value){Selected=value;refresh?.Invoke();}
    internal void SetUnavailable(string reason)
    {
        unavailable=reason;Selected=false;IsEnabled=false;Cursor=new Cursor(StandardCursorType.Arrow);
        ToolTip.SetTip(this,reason);ToolTip.SetShowOnDisabled(this,true);refresh?.Invoke();
    }
    private static string Limit(double? value,string unit)=>value is {} number?number.ToString("0.##",CultureInfo.CurrentCulture)+" "+unit:"None";
    internal static Button CreateNewTile()
    {
        var tile=new Button{Name="CreateNewBridgeType",MinWidth=302,MinHeight=240,Margin=new(5),Padding=new(0),IsEnabled=false,
            BorderBrush=Brush.Parse("#78A678"),BorderThickness=new(2)};
        tile.Template=new FuncControlTemplate<Button>((control,_)=> {
            var border=new Border {
                Background=Brush.Parse("#E0EFDF"),CornerRadius=new(7),Padding=new(18),
                Child=new StackPanel{Spacing=10,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Children={
                    new TextBlock{Text="+",FontSize=54,Foreground=Brush.Parse("#417A47"),HorizontalAlignment=HorizontalAlignment.Center},
                    new TextBlock{Text="Create new bridge type",FontSize=17,FontWeight=FontWeight.SemiBold,Foreground=Brush.Parse("#417A47"),TextWrapping=TextWrapping.Wrap},
                    new TextBlock{Text="Bridge-type editor coming later",FontSize=12,Foreground=Brush.Parse("#667C64"),TextWrapping=TextWrapping.Wrap}
                }}
            };
            border.Bind(Border.BorderBrushProperty,control.GetObservable(BorderBrushProperty));
            border.Bind(Border.BorderThicknessProperty,control.GetObservable(BorderThicknessProperty));
            return border;
        });
        ToolTip.SetTip(tile,"The bridge-type editor is not available yet.");ToolTip.SetShowOnDisabled(tile,true);
        AutomationProperties.SetName(tile,"Create new bridge type — not available yet");
        UiAudience.SetMinimumMode(tile,LauncherMode.ContentCreator);
        return tile;
    }
}
