using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

internal sealed record RoadPoleChoice(string Id,string Position,double StartSpacingMeters=0,double SpacingMeters=20);

internal sealed class RoadPoleDialog : Window
{
    internal RoadPoleDialog(RoadLayoutDraft layout,RoadLane lane,string type)
    {
        Name="RoadPolePicker";Title=type=="tram"?"Tram poles":"Trolley poles";
        Width=650;Height=540;MinWidth=500;MinHeight=400;ShowInTaskbar=false;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=Brush.Parse("#F5EFE1");Foreground=Brush.Parse("#252B26");
        string position=lane.PolePosition=="RIGHT"?"RIGHT":"LEFT";
        string? selected=layout.Catalogue.Props.Any(p=>p.Id==lane.Pole&&p.Type==type)?lane.Pole:null;
        bool editing=false;
        Closing+=(_,args)=>{if(editing)args.Cancel=true;};
        var bitmaps=new List<Bitmap>();var previews=new List<Image>();var cards=new List<(Button Button,string Id)>();
        Closed+=(_,_)=>{foreach(var bitmap in bitmaps)bitmap.Dispose();};
        var root=new DockPanel{Margin=new(16)};Content=root;
        var header=new StackPanel{Spacing=10,Margin=new(0,0,0,12)};DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        header.Children.Add(new TextBlock{Text=Title,FontSize=23,FontWeight=FontWeight.Bold});
        header.Children.Add(new TextBlock{Text="Place poles on the left or right edge of this lane, then choose a model.",TextWrapping=TextWrapping.Wrap,FontSize=15});
        var sides=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10};header.Children.Add(sides);
        var left=new ToggleButton{Name="PoleLeft",Content="Left",MinWidth=120,MinHeight=38};
        var right=new ToggleButton{Name="PoleRight",Content="Right",MinWidth=120,MinHeight=38};sides.Children.Add(left);sides.Children.Add(right);
        var spacing=new NumericUpDown{Name="PoleSpacing",Minimum=.01m,Maximum=10000,ClipValueToMinMax=false,Increment=1,Width=110,FormatString="0.##",ShowButtonSpinner=false,Value=(decimal)lane.PoleSpacingMeters};
        spacing.Text=spacing.Value.Value.ToString(CultureInfo.CurrentCulture);
        var startSpacing=new NumericUpDown{Name="PoleStartSpacing",Minimum=0,Maximum=10000,ClipValueToMinMax=false,Increment=1,Width=130,FormatString="0.##",ShowButtonSpinner=false,Value=(decimal)lane.PoleStartSpacingMeters};
        startSpacing.Text=startSpacing.Value.Value.ToString(CultureInfo.CurrentCulture);
        header.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Children={new StackPanel{Spacing=5,Children={new TextBlock{Text="Spacing (m)"},spacing}},new StackPanel{Spacing=5,Children={new TextBlock{Text="Start distance (m)"},startSpacing}}}});
        ToolTip.SetTip(startSpacing,"Absolute distance from the segment start to the first pole; 0 starts at the beginning.");
        bool ValidStart()=>decimal.TryParse(startSpacing.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var value)&&value>=0&&value<=startSpacing.Maximum&&decimal.TryParse(spacing.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var distance)&&distance>=spacing.Minimum&&distance<=spacing.Maximum;
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=10,Margin=new(0,12,0,0)};DockPanel.SetDock(actions,Dock.Bottom);root.Children.Add(actions);
        var edit=new Button{Name="EditRoadPoleContent",Content="Edit this pole",Classes={"editorAction"}};UiAudience.SetMinimumMode(edit,LauncherMode.ContentCreator);actions.Children.Add(edit);
        var cancel=new Button{Name="CancelPolePicker",Content="Cancel",IsCancel=true,Classes={"editorAction","secondaryAction"}};cancel.Click+=(_,_)=>Close(null);actions.Children.Add(cancel);
        var apply=new Button{Name="ApplyPolePicker",Content="Apply",Classes={"editorAction","saveAction"}};apply.Click+=(_,_)=>{if(selected!=null&&ValidStart())Close(new RoadPoleChoice(selected,position,(double)decimal.Parse(startSpacing.Text!,NumberStyles.Number,CultureInfo.CurrentCulture),(double)decimal.Parse(spacing.Text!,NumberStyles.Number,CultureInfo.CurrentCulture)));};actions.Children.Add(apply);
        var error=new TextBlock{Name="RoadPolePickerError",Foreground=Brush.Parse("#963C30"),TextWrapping=TextWrapping.Wrap,IsVisible=false,Margin=new(0,8,0,0)};DockPanel.SetDock(error,Dock.Bottom);root.Children.Add(error);
        var grid=new WrapPanel{Orientation=Orientation.Horizontal};root.Children.Add(new ScrollViewer{Content=grid,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        void Refresh(){left.IsChecked=position=="LEFT";right.IsChecked=position=="RIGHT";edit.IsEnabled=!editing&&selected!=null;apply.IsEnabled=!editing&&selected!=null&&ValidStart();foreach(var image in previews)image.RenderTransform=position=="RIGHT"?new ScaleTransform(-1,1):null;foreach(var card in cards){bool active=card.Id==selected;card.Button.Background=Brush.Parse(active?"#EBDBB6":"#FFFBF2");card.Button.BorderBrush=Brush.Parse(active?"#78501F":"#B5A889");card.Button.BorderThickness=new(active?3:1);}}
        spacing.PropertyChanged+=(_,args)=>{if(args.Property==NumericUpDown.TextProperty)Refresh();};
        startSpacing.PropertyChanged+=(_,args)=>{if(args.Property==NumericUpDown.TextProperty)Refresh();};
        left.Click+=(_,_)=>{position="LEFT";Refresh();};right.Click+=(_,_)=>{position="RIGHT";Refresh();};
        void DrawCards(){
        grid.Children.Clear();cards.Clear();previews.Clear();foreach(var bitmap in bitmaps)bitmap.Dispose();bitmaps.Clear();
        foreach(var prop in layout.Catalogue.Props.Where(p=>p.Type==type)){
            var bitmap=RoadLightDialog.LoadPreview(prop.Preview);bitmaps.Add(bitmap);
            var image=new Image{Name="PolePreview_"+prop.Id,Source=bitmap,Height=125,Stretch=Stretch.Uniform,RenderTransformOrigin=RelativePoint.Center};previews.Add(image);
            var content=new StackPanel{Spacing=6,Children={image,new TextBlock{Text=prop.Name,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,FontSize=15,FontWeight=FontWeight.SemiBold},new TextBlock{Text="Source: "+prop.Source,TextWrapping=TextWrapping.Wrap,FontSize=12}}};
            var card=new Button{Name="PolePreset_"+prop.Id,Content=content,MinWidth=185,MinHeight=205,Padding=new(10),Margin=new(0,0,10,10),HorizontalContentAlignment=HorizontalAlignment.Stretch};
            card.Click+=(_,_)=>{selected=prop.Id;Refresh();};cards.Add((card,prop.Id));grid.Children.Add(card);
        }
        if(cards.Count==0)grid.Children.Add(new TextBlock{Text="No models are available for this pole type.",TextWrapping=TextWrapping.Wrap,Width=450});
        var create=new Button{Name="CreateRoadPoleContent",Content="＋ Create new",MinWidth=185,MinHeight=205,Padding=new(10),Margin=new(0,0,10,10),FontWeight=FontWeight.SemiBold,Background=Brush.Parse("#E5EFE5"),Foreground=Brush.Parse("#2F6846"),BorderBrush=Brush.Parse("#79A389"),BorderThickness=new(1)};
        UiAudience.SetMinimumMode(create,LauncherMode.ContentCreator);
        create.Click+=async (_,_)=>await EditAsync(true);grid.Children.Add(create);
        Refresh();
        }
        async Task EditAsync(bool create)
        {
            if(editing||!create&&selected==null)return;
            editing=true;grid.IsEnabled=false;actions.IsEnabled=false;error.IsVisible=false;Refresh();
            try {
                var library=new RoadContentLibrary(layout.Catalogue.Runtime);
                var kind=type=="tram"?RoadContentKind.TramPoles:RoadContentKind.TrolleyPoles;
                var draft=create
                    ?await CatalogueItemDialogs.CreateDraftAsync(this,library,kind,"pole")
                    :await CatalogueItemDialogs.EditDraftAsync(this,library,library.Load(kind).FirstOrDefault(entry=>entry.Id==selected)??throw new IOException("The selected pole is no longer available."),"pole");
                if(draft==null)return;
                var editor=new RoadContentEditorDialog(library,draft,layout.Catalogue.Runtime){Icon=Icon};
                if(await editor.ShowDialog<bool>(this)&&editor.SavedEntry is {} saved){
                    layout.Catalogue.ViewEra(layout.Catalogue.ViewingEra);
                    selected=layout.Catalogue.Props.FirstOrDefault(p=>p.Id==saved.Id&&p.Type==type)?.Id??throw new IOException("The saved pole could not be reloaded.");
                    DrawCards();
                }
            }catch(Exception ex)when(ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException){error.Text=ex.Message;error.IsVisible=true;}
            finally{editing=false;grid.IsEnabled=true;actions.IsEnabled=true;Refresh();}
        }
        edit.Click+=async (_,_)=>await EditAsync(false);
        DrawCards();
        Refresh();
    }
}
