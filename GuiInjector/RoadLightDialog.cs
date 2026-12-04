using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Globalization;

namespace WorldOverhaul.Injector;

internal sealed record RoadLightChoice(RoadLightPreset? Preset,double Offset=0);

// Cards select a model; only Apply returns a placement to the owning editor.
internal sealed class RoadLightDialog : Window
{
    internal RoadLightDialog(RoadLayoutDraft layout,string position)
    {
        Name="RoadLightPicker";Title=DefinitionDraft.Label(position)+" lights";
        Width=620;Height=500;CanResize=false;ShowInTaskbar=false;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=Brush.Parse("#F5EFE1");Foreground=Brush.Parse("#252B26");
        var images=new List<Bitmap>();Closed+=(_,_)=>{foreach(var image in images)image.Dispose();};
        bool editing=false;
        Closing+=(_,args)=>{if(editing)args.Cancel=true;};
        var body=new DockPanel{Margin=new(16),LastChildFill=true};Content=body;
        var heading=new StackPanel{Spacing=5,Margin=new(0,0,0,12)};
        heading.Children.Add(new TextBlock{Text=Title,FontSize=22,FontWeight=FontWeight.SemiBold});
        heading.Children.Add(new TextBlock{Text=layout.Footpath?"Choose a model. Footpaths can have lights on one side only.":"Choose a model for this position.",FontSize=14,TextWrapping=TextWrapping.Wrap});
        var current=layout.Lights.FirstOrDefault(l=>l.Position==position);
        var offset=new NumericUpDown{Name="LightPlacementOffset",Minimum=-1000,Maximum=1000,ClipValueToMinMax=false,Increment=.1m,FormatString="0.##",Value=(decimal)(current?.Offset??(position=="CENTER"?0:.3)),Width=155};
        offset.Text=offset.Value.Value.ToString(CultureInfo.CurrentCulture);
        bool ValidOffset()=>!DataValidationErrors.GetHasErrors(offset)&&decimal.TryParse(offset.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var value)&&value>=offset.Minimum&&value<=offset.Maximum;
        heading.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=12,Children={
            new TextBlock{Text=position=="CENTER"?"Offset from center (m)":"Offset from "+position.ToLowerInvariant()+" edge (m)",VerticalAlignment=VerticalAlignment.Center},offset}});
        DockPanel.SetDock(heading,Dock.Top);body.Children.Add(heading);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=8,Margin=new(0,12,0,0)};
        var edit=new Button{Name="EditRoadLightContent",Content="Edit this light",Padding=new(14,8),Classes={"editorAction"}};
        UiAudience.SetMinimumMode(edit,LauncherMode.ContentCreator);
        actions.Children.Add(edit);
        var remove=new Button{Name="RemovePositionLight",Content="No lights",Padding=new(14,8)};
        remove.Classes.Add("editorAction");remove.Classes.Add("dangerAction");remove.Click+=(_,_)=>Close(new RoadLightChoice(null));actions.Children.Add(remove);
        var cancel=new Button{Name="CancelLightPicker",Content="Cancel",IsCancel=true,Padding=new(14,8)};
        cancel.Classes.Add("editorAction");cancel.Classes.Add("secondaryAction");cancel.Click+=(_,_)=>Close(null);actions.Children.Add(cancel);
        var apply=new Button{Name="ApplyLightPicker",Content="Apply",IsDefault=true,Padding=new(14,8),Classes={"editorAction","saveAction"}};
        actions.Children.Add(apply);
        DockPanel.SetDock(actions,Dock.Bottom);body.Children.Add(actions);
        var error=new TextBlock{Name="RoadLightPickerError",Foreground=Brush.Parse("#963C30"),TextWrapping=TextWrapping.Wrap,IsVisible=false,Margin=new(0,8,0,0)};
        DockPanel.SetDock(error,Dock.Bottom);body.Children.Add(error);
        var cards=new WrapPanel{Orientation=Orientation.Horizontal};
        var selected=current==null?null:layout.LightPreset(current);
        var modelCards=new List<(Button Button,RoadLightPreset Preset,TextBlock Name)>();
        void Refresh() {
            edit.IsEnabled=!editing&&selected!=null;
            apply.IsEnabled=!editing&&selected!=null&&ValidOffset();
            foreach(var card in modelCards) {
                bool active=card.Preset.Id==selected?.Id;
                card.Button.Background=Brush.Parse(active?"#EBDBB6":"#FFFBF2");
                card.Button.BorderBrush=Brush.Parse(active?"#78501F":"#B5A889");
                card.Button.BorderThickness=new(active?2:1);
                card.Name.Text=(active?"✓ ":"")+card.Preset.Name;
                Avalonia.Automation.AutomationProperties.SetName(card.Button,card.Preset.Name+(active?", selected model":""));
            }
        }
        apply.Click+=(_,_)=>{if(!editing&&selected!=null&&ValidOffset())Close(new RoadLightChoice(selected,(double)decimal.Parse(offset.Text!,NumberStyles.Number,CultureInfo.CurrentCulture)));};
        offset.PropertyChanged+=(_,args)=>{if(args.Property==NumericUpDown.TextProperty||args.Property==NumericUpDown.ValueProperty||args.Property==DataValidationErrors.HasErrorsProperty)Refresh();};
        void DrawCards() {
        cards.Children.Clear();modelCards.Clear();foreach(var image in images)image.Dispose();images.Clear();
        foreach(var preset in layout.Catalogue.Lights.Where(p=>p.Positions.Contains(position))) {
            bool active=preset==selected;
            var content=new StackPanel{Spacing=5};
            if(preset.Preview.Length>0) {
                var image=LoadPreview(preset.Preview);images.Add(image);
                content.Children.Add(new Image{Source=image,Height=115,Stretch=Stretch.Uniform,RenderTransformOrigin=RelativePoint.Center,RenderTransform=position=="RIGHT"?new ScaleTransform(-1,1):null});
            } else content.Children.Add(new TextBlock{Text="Preview unavailable",Height=115,TextWrapping=TextWrapping.Wrap});
            var name=new TextBlock{Text=preset.Name,TextWrapping=TextWrapping.Wrap,FontSize=14,FontWeight=FontWeight.SemiBold,TextAlignment=TextAlignment.Center};content.Children.Add(name);
            content.Children.Add(new TextBlock{Text="Source: "+preset.Source,FontSize=12,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center});
            var card=new Button{Name="LightPreset_"+preset.Id,Content=content,MinWidth=174,MinHeight=176,Margin=new(0,0,10,10),Padding=new(9),HorizontalContentAlignment=HorizontalAlignment.Stretch,
                Background=Brush.Parse(active?"#EBDBB6":"#FFFBF2"),Foreground=Brush.Parse("#302D26"),BorderBrush=Brush.Parse(active?"#78501F":"#B5A889"),BorderThickness=new(active?2:1)};
            Avalonia.Automation.AutomationProperties.SetName(card,preset.Name+(active?", current model":""));
            card.Click+=(_,_)=>{selected=preset;Refresh();};modelCards.Add((card,preset,name));cards.Children.Add(card);
        }
        var create=new Button{Name="CreateRoadLightContent",Content="＋ Create new",MinWidth=174,MinHeight=176,Margin=new(0,0,10,10),Padding=new(9),FontWeight=FontWeight.SemiBold,Background=Brush.Parse("#E5EFE5"),Foreground=Brush.Parse("#2F6846"),BorderBrush=Brush.Parse("#79A389"),BorderThickness=new(1)};
        UiAudience.SetMinimumMode(create,LauncherMode.ContentCreator);
        create.Click+=async (_,_)=>await EditAsync(true);cards.Children.Add(create);
        Refresh();
        }
        async Task EditAsync(bool create)
        {
            if(editing||!create&&selected==null)return;
            editing=true;cards.IsEnabled=false;actions.IsEnabled=false;error.IsVisible=false;Refresh();
            try {
                var library=new RoadContentLibrary(layout.Catalogue.Runtime);
                var draft=create
                    ?await CatalogueItemDialogs.CreateDraftAsync(this,library,RoadContentKind.Lights,"light")
                    :await CatalogueItemDialogs.EditDraftAsync(this,library,library.Load(RoadContentKind.Lights).FirstOrDefault(entry=>entry.Id==selected!.Id)??throw new IOException("The selected light is no longer available."),"light");
                if(draft==null)return;
                var editor=new RoadContentEditorDialog(library,draft,layout.Catalogue.Runtime){Icon=Icon};
                if(await editor.ShowDialog<bool>(this)&&editor.SavedEntry is {} saved) {
                    layout.Catalogue.ViewEra(layout.Catalogue.ViewingEra);
                    selected=layout.Catalogue.Lights.FirstOrDefault(p=>p.Id==saved.Id&&p.Positions.Contains(position));
                    DrawCards();
                    if(selected==null)throw new IOException("The saved light is not available for this position.");
                }
            }catch(Exception ex)when(ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException){error.Text=ex.Message;error.IsVisible=true;}
            finally{editing=false;cards.IsEnabled=true;actions.IsEnabled=true;Refresh();}
        }
        edit.Click+=async (_,_)=>await EditAsync(false);
        DrawCards();
        body.Children.Add(new ScrollViewer{Content=cards,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled});
    }
    // Catalogue previews are ready-to-display assets. Preserve their framing.
    internal static Bitmap LoadPreview(string path)=>new Bitmap(path);
}
