using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private void ContentLibraryHeader(string title,string description)
    {
        DisposeSurfacePreviews();
        leaveDefinitionEditor=()=>{leaveDefinitionEditor=null;DisposeSurfacePreviews();};
        definitionDirty=null;page.Children.Clear();
        var heading=new StackPanel{Spacing=6};
        heading.Children.Add(new TextBlock{Text=title,Classes={"heading"},Margin=new(0)});
        heading.Children.Add(Text(description));page.Children.Add(heading);

    }

    private Control ContentCard(string id,string name,string preview,bool custom,Action edit,Action remove,Avalonia.Media.Imaging.Bitmap? displayPreview=null,string? imageLabel=null,string? source=null)
    {
        var body=new Grid{RowDefinitions=new("130,38,30,Auto"),RowSpacing=6};
        var bitmap=displayPreview??SurfacePreview(preview);
        body.Children.Add(new Border{Background=Brush.Parse("#E4DCC9"),Child=bitmap==null
            ?new TextBlock{Text="No preview",HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}
            :new Image{Source=bitmap,Stretch=Stretch.Uniform}});
        if(imageLabel!=null) { var badge=new Border{Background=Brush.Parse("#26332F"),CornerRadius=new(3),Padding=new(7,4),Margin=new(5),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,Child=new TextBlock{Text=imageLabel,Foreground=Brushes.White,FontWeight=FontWeight.SemiBold,FontSize=12}};body.Children.Add(badge); }
        var title=new TextBlock{Text=name,FontSize=15,FontWeight=FontWeight.SemiBold,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,MaxLines=2};
        ToolTip.SetTip(title,name);Grid.SetRow(title,1);body.Children.Add(title);
        var origin=new TextBlock{Text="Source: "+(string.IsNullOrWhiteSpace(source)?"Not specified":source),FontSize=12,Foreground=Brush.Parse("#514633"),TextTrimming=TextTrimming.CharacterEllipsis};
        ToolTip.SetTip(origin,origin.Text);Grid.SetRow(origin,2);body.Children.Add(origin);
        var buttons=new Grid{ColumnDefinitions=new(custom?"*,*":"*"),ColumnSpacing=6,VerticalAlignment=VerticalAlignment.Bottom};
        var editButton=EditorActionButton("Edit",edit);editButton.Name="EditContent_"+id;editButton.Padding=new(8,6);buttons.Children.Add(editButton);
        if(custom){var removeButton=EditorActionButton("Remove",remove);removeButton.Classes.Add("dangerAction");removeButton.Name="RemoveContent_"+id;removeButton.Padding=new(8,6);Grid.SetColumn(removeButton,1);buttons.Children.Add(removeButton);}
        Grid.SetRow(buttons,3);body.Children.Add(buttons);
        return new Border{Padding=new(10),Margin=new(0,0,10,10),Background=Brush.Parse("#F8F3E8"),BorderBrush=Brush.Parse("#CEC4AD"),BorderThickness=new(1),CornerRadius=new(3),Child=body};
    }

    private static Avalonia.Controls.Primitives.UniformGrid ContentCardGrid(string name)
    {
        var grid=new Avalonia.Controls.Primitives.UniformGrid{Name=name,Columns=4,HorizontalAlignment=HorizontalAlignment.Stretch,Margin=new(0,6,0,0)};
        grid.SizeChanged+=(_,e)=>{int columns=Math.Max(1,(int)(e.NewSize.Width/190));if(grid.Columns!=columns)grid.Columns=columns;};
        return grid;
    }
    internal static int PropGroup(string? type)=>type switch {"barrier"=>0,"tram"=>1,"trolley"=>2,_=>3};
    private void RoadContentOverview(RoadContentKind kind)
    {
        bool lights=kind==RoadContentKind.Lights;
        string noun=kind switch {RoadContentKind.Lights=>"light",RoadContentKind.Props=>"prop",RoadContentKind.TreeHoles=>"tree hole",RoadContentKind.TramPoles=>"tram pole",RoadContentKind.TrolleyPoles=>"trolley pole",_=>"barrier"};
        string heading=kind switch {RoadContentKind.Lights=>"Lights",RoadContentKind.Props=>"Street furniture",RoadContentKind.TreeHoles=>"Tree holes",RoadContentKind.TramPoles=>"Tram poles",RoadContentKind.TrolleyPoles=>"Trolley poles",_=>"Barriers"};
        ContentLibraryHeader(heading,"Browse, add and edit "+heading.ToLowerInvariant()+". Edit a shared design or create an independent copy.");
        var assetEditor = infrastructureAssetEditors.FirstOrDefault(editor => editor.Route == currentPage);
        if (assetEditor is { Parent: StreetFurnitureGroup or TransitPolesGroup })
            page.Children.Insert(0, AssetEditorsBackButton(assetEditor.Parent));
        var error=new TextBlock{IsVisible=false,Foreground=Brush.Parse("#9C352A"),TextWrapping=TextWrapping.Wrap};
        try {
            var library=new RoadContentLibrary(RuntimeRoot);
            async Task Edit(RoadContentEntry entry){try{var draft=await CatalogueItemDialogs.EditDraftAsync(this,library,entry,noun);if(draft!=null&&await new RoadContentEditorDialog(library,draft,RuntimeRoot).ShowDialog<bool>(this))RoadContentOverview(kind);}catch(Exception ex){error.Text=ex.Message;}}
            async Task Add(){try{
                var draft=await CatalogueItemDialogs.CreateDraftAsync(this,library,kind,noun,kind==RoadContentKind.Props?"other":"barrier");
                if(draft==null)return;
                if(await new RoadContentEditorDialog(library,draft,RuntimeRoot).ShowDialog<bool>(this))RoadContentOverview(kind);
            }catch(Exception ex){error.Text=ex.Message;}}
            async Task Remove(RoadContentEntry entry){if(!await ConfirmCoreAction(this,"Remove content","Remove \""+entry.Name+"\" from the library?","Remove"))return;try{library.Remove(entry);RoadContentOverview(kind);}catch(Exception ex){error.Text=ex.Message;}}
            var add=EditorActionButton("+ Add "+noun,()=>_=Add());add.Name="Add"+(kind switch {RoadContentKind.TreeHoles=>"TreeHole",RoadContentKind.Props=>"Furniture",RoadContentKind.TramPoles=>"TramPole",RoadContentKind.TrolleyPoles=>"TrolleyPole",RoadContentKind.Lights=>"Light",_=>"Barrier"});add.Classes.Add("saveAction");add.FontSize=20;add.MinHeight=58;add.MinWidth=300;add.Padding=new(30,16);add.HorizontalAlignment=HorizontalAlignment.Left;page.Children.Add(add);
            error.PropertyChanged+=(_,e)=>{if(e.Property==TextBlock.TextProperty)error.IsVisible=!string.IsNullOrEmpty(error.Text);};page.Children.Add(error);
            var entries=library.Load(kind);page.Children.Add(Text(entries.Count+" entries · "+entries.Count(e=>e.IsCustom)+" custom"));
            var grid=ContentCardGrid("RoadContentCards");
            foreach(var entry in entries.OrderBy(e=>lights?0:PropGroup(e.Data["type"]?.GetValue<string>())).ThenBy(e=>e.Name,StringComparer.CurrentCultureIgnoreCase)) {
                Avalonia.Media.Imaging.Bitmap? preview=null;string? height=null;
                {
                    try { preview=RoadLightDialog.LoadPreview(entry.PreviewPath);surfacePreviewBitmaps.Add(preview); }catch(Exception ex){log.Write("Light preview unavailable: "+ex.Message);}
                    try {
                        var appearance=entry.Data["era"] is System.Text.Json.Nodes.JsonObject eras?eras["default"]!:entry.Data;
                        double metres=appearance["dimensions"]!["height_m"]!.GetValue<double>();
                        height=double.IsFinite(metres)&&metres>0?FormattableString.Invariant($"Height {metres:0.##} m"):"Height unavailable";
                        if(!lights){
                            double length=appearance["dimensions"]!["length_m"]!.GetValue<double>();
                            height=FormattableString.Invariant($"{length:0.##} m long · {metres:0.##} m high");
                        }
                    }catch(Exception ex){height="Height unavailable";log.Write("Light height unavailable: "+ex.Message);}
                }
                var card=ContentCard(entry.Id,entry.Name,entry.PreviewPath,entry.IsCustom,()=>_=Edit(entry),()=>_=Remove(entry),preview,height,entry.Data["source"]?.GetValue<string>());card.Tag=entry.Data["type"]?.GetValue<string>();grid.Children.Add(card);
            }
            page.Children.Add(grid);
        }catch(Exception ex){page.Children.Add(Text("Cannot open the library: "+ex.Message));}
    }

    private void MarkingContentOverview()
    {
        ContentLibraryHeader("Markings","Create and edit line profiles, colours, widths and dash spacing. Saved profiles are available in the road editor.");
        var error=new TextBlock{IsVisible=false,Foreground=Brush.Parse("#9C352A"),TextWrapping=TextWrapping.Wrap};
        try {
            var library=new RoadMarkingLibrary(RuntimeRoot);
            async Task Edit(RoadMarkingEntry? entry){
                try{
                    RoadMarkingDraft draft;
                    if(entry==null){
                        var templates=library.Load();
                        var chooser=new NewContentDialog("marking",templates.Select(item=>new ContentTemplate(item.Id,item.Name,item.Preview,
                            DefinitionDirectory:Path.GetDirectoryName(item.Preview)??"")).ToArray()){Icon=Icon,ShowInTaskbar=false};
                        if(await chooser.ShowDialog<NewContentChoice?>(this) is not {} choice)return;
                        if(choice.TemplateId is {} id)draft=library.CopyDraft(templates.Single(item=>item.Id==id));
                        else {draft=library.NewDraft();draft.TexturePath="";}
                    }else draft=entry.IsCustom?library.Edit(entry):library.CopyDraft(entry);
                    if(await new RoadMarkingEditorDialog(library,draft).ShowDialog<bool>(this))MarkingContentOverview();
                }catch(Exception ex){error.Text=ex.Message;}
            }
            async Task Remove(RoadMarkingEntry entry){if(!await ConfirmCoreAction(this,"Remove marking","Remove \""+entry.Name+"\"? Markings used by definitions cannot be removed.","Remove"))return;try{library.Remove(entry);MarkingContentOverview();}catch(Exception ex){error.Text=ex.Message;}}
            var add=EditorActionButton("+ Add marking",()=>_=Edit(null));add.Name="AddMarking";add.Classes.Add("saveAction");add.FontSize=20;add.MinHeight=58;add.MinWidth=300;add.Padding=new(30,16);add.HorizontalAlignment=HorizontalAlignment.Left;page.Children.Add(add);page.Children.Add(error);
            var entries=library.Load();page.Children.Add(Text(entries.Count+" line profiles"));
            var grid=ContentCardGrid("MarkingContentCards");
            foreach(var entry in entries.OrderBy(e=>e.Name)) {
                var bitmap=new Avalonia.Media.Imaging.Bitmap(new MemoryStream(library.DisplayPreview(library.Edit(entry))));
                surfacePreviewBitmaps.Add(bitmap);
                grid.Children.Add(ContentCard(entry.Id,entry.Name,entry.Preview,entry.IsCustom,()=>_=Edit(entry),()=>_=Remove(entry),bitmap));
            }
            page.Children.Add(grid);
        }catch(Exception ex){page.Children.Add(Text("Cannot open the markings library: "+ex.Message));}
    }
}
