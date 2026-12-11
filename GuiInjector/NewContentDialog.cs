using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace WorldOverhaul.Injector;

internal sealed record ContentTemplate(string Id,string Name,string PreviewPath,string Type = "",string DefinitionDirectory = "",string TopPreviewPath = "");
internal sealed record NewContentChoice(string? TemplateId,string PropType);

internal sealed class NewContentDialog : Window
{
    private readonly List<Bitmap> bitmaps=[];
    private readonly UniformGrid cards=new(){Name="NewContentTemplates",Columns=5,HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly Dictionary<Button,Border> frames=[];
    private ContentTemplate? selected;

    internal NewContentDialog(string noun,IReadOnlyList<ContentTemplate> templates,bool props = false,IReadOnlyList<(string Id,string Name)>? blankTypes = null,
        Func<string, Bitmap?>? loadIllustration = null)
    {
        Name="NewContentDialog";Title="Create new " + noun;Width=820;Height=550;MinWidth=470;MinHeight=340;
        CanResize=true;ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=Brush.Parse("#F0E9D8");Foreground=Brush.Parse("#252B26");
        var body=new Grid{Margin=new(18),RowDefinitions=new("Auto,*,Auto"),RowSpacing=14};Content=body;
        var header=new StackPanel{Spacing=10};body.Children.Add(header);
        header.Children.Add(new TextBlock{Text=$"Copy an existing {noun} or start with a blank template?",FontSize=22,FontWeight=FontWeight.SemiBold,TextWrapping=TextWrapping.Wrap});
        var types=blankTypes??(props?new (string Id,string Name)[]{("barrier","Barrier"),("other","Other")}:[]);
        var type=new ComboBox{Name="NewPropType",ItemsSource=types.Select(t=>t.Name).ToArray(),SelectedIndex=types.Count>0?0:-1,HorizontalAlignment=HorizontalAlignment.Stretch};
        if(types.Count>0){header.Children.Add(new TextBlock{Text=props?"Prop type":"Blank template type",FontWeight=FontWeight.SemiBold});header.Children.Add(type);}
        string PropType()=>type.SelectedIndex>=0&&type.SelectedIndex<types.Count?types[type.SelectedIndex].Id:"";
        var empty=new TextBlock{Text="No existing definitions are available to copy. Choose Start blank to create one.",TextWrapping=TextWrapping.Wrap,Margin=new(8),IsVisible=false};
        var content=new StackPanel{Children={empty,cards}};
        var scroll=new ScrollViewer{Name="NewContentScroll",Content=content,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Grid.SetRow(scroll,1);body.Children.Add(scroll);
        cards.SizeChanged+=(_,_)=>cards.Columns=Math.Max(1,(int)(cards.Bounds.Width/148));
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=10};
        var footer=new Border{BorderBrush=Brush.Parse("#C9BDA5"),BorderThickness=new(0,1,0,0),Padding=new(0,12,0,0),Child=actions};
        Grid.SetRow(footer,2);body.Children.Add(footer);
        Button Action(string text,string name,string style){
            var button=new Button{Name=name,Content=text,MinWidth=100,MinHeight=38,Padding=new(14,7),Classes={"editorAction",style}};
            actions.Children.Add(button);return button;
        }
        var cancel=Action("Cancel","NewContentCancel","secondaryAction");cancel.IsCancel=true;cancel.Click+=(_,_)=>Close();
        var blank=Action("Start blank","NewContentBlank","saveAction");
        blank.Click+=(_,_)=>Close(new NewContentChoice(null,PropType()));
        var copy=Action("Copy definition","NewContentContinue","saveAction");copy.IsDefault=true;copy.IsEnabled=false;
        ToolTip.SetTip(copy,"Select a definition from the grid to copy.");
        copy.Click+=(_,_)=>{if(selected!=null)Close(new NewContentChoice(selected.Id,PropType()));};
        void Select(ContentTemplate entry,Button chosen){
            selected=entry;copy.IsEnabled=true;ToolTip.SetTip(copy,"Copy "+entry.Name);
            foreach(var pair in frames){
                bool active=pair.Key==chosen;
                pair.Value.BorderBrush=Brush.Parse(active?"#78501F":"#C9BDA5");
                pair.Value.BorderThickness=new(active?3:2);
                pair.Value.Background=Brush.Parse(active?"#EBDBB6":"#F8F3E8");
                AutomationProperties.SetHelpText(pair.Key,active?"Selected definition":"Select this definition to copy");
            }
        }
        void Populate(){
            ClearCards();selected=null;copy.IsEnabled=false;
            var available=templates.Where(t=>!props||t.Type==PropType()).OrderBy(t=>t.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
            empty.IsVisible=available.Length==0;
            foreach(var entry in available){
                var tileBody=new Grid{RowDefinitions=new("72,32"),RowSpacing=5};
                var bitmap = loadIllustration?.Invoke(entry.Id);
                if (bitmap != null) bitmaps.Add(bitmap);
                else bitmap = Thumbnail(entry);
                tileBody.Children.Add(new Border{Background=Brush.Parse("#E6DDCA"),ClipToBounds=true,Child=bitmap!=null
                    ?new Image{Source=bitmap,Stretch=Stretch.Uniform}
                    :new TextBlock{Text="No preview",FontSize=12,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center}});
                var name=new TextBlock{Text=entry.Name,FontSize=12,FontWeight=FontWeight.SemiBold,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis};
                Grid.SetRow(name,1);tileBody.Children.Add(name);
                var tile=new Button{Name="NewContentTemplate_"+cards.Children.Count,Tag=entry.Id,Content=tileBody,Padding=new(6),Background=Brushes.Transparent,BorderThickness=new(0),HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
                AutomationProperties.SetName(tile,entry.Name);ToolTip.SetTip(tile,entry.Name);
                var frame=new Border{Margin=new(0,0,8,8),CornerRadius=new(4),BorderThickness=new(2),BorderBrush=Brush.Parse("#C9BDA5"),Background=Brush.Parse("#F8F3E8"),Child=tile};
                frames.Add(tile,frame);cards.Children.Add(frame);tile.Click+=(_,_)=>Select(entry,tile);
            }
        }
        type.SelectionChanged+=(_,_)=>Populate();
        Closed+=(_,_)=>ClearCards();
        Populate();
    }

    private Bitmap? Thumbnail(ContentTemplate item)
    {
        string? folder=string.IsNullOrWhiteSpace(item.DefinitionDirectory)?Path.GetDirectoryName(item.PreviewPath):item.DefinitionDirectory;
        string[] candidates=[item.TopPreviewPath,folder==null?"":Path.Combine(folder,"preview_top.png"),item.PreviewPath,folder==null?"":Path.Combine(folder,"icon.png")];
        foreach(string path in candidates.Where(path=>!string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase)){
            try{
                if(!File.Exists(path))continue;
                using var stream=File.OpenRead(path);
                if(stream.Length is <=0 or >32*1024*1024)continue;
                var bitmap=DecodeThumbnail(stream);
                if(bitmap==null)continue;
                bitmaps.Add(bitmap);return bitmap;
            }catch(Exception ex)when(ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException){ }
        }
        return null;
    }

    private static Bitmap? DecodeThumbnail(Stream stream)
    {
        using var codec=SKCodec.Create(stream);
        if(codec==null)return null;
        int width=codec.Info.Width,height=codec.Info.Height;
        if(width<1||height<1||(long)width*height>4096L*4096)return null;
        var sourceInfo=new SKImageInfo(width,height,SKColorType.Bgra8888,SKAlphaType.Premul);
        using var source=new SKBitmap(sourceInfo);
        if(codec.GetPixels(sourceInfo,source.GetPixels())!=SKCodecResult.Success)return null;

        // A 2048 × 5 authored barrier plan still needs a one-pixel row in its thumbnail.
        double scale=Math.Min(1,256d/Math.Max(width,height));
        int targetWidth=Math.Max(1,(int)Math.Round(width*scale));
        int targetHeight=Math.Max(1,(int)Math.Round(height*scale));
        using var thumbnail=source.Resize(sourceInfo.WithSize(targetWidth,targetHeight),SKFilterQuality.Medium);
        if(thumbnail==null)return null;
        return new Bitmap(PixelFormat.Bgra8888,AlphaFormat.Premul,thumbnail.GetPixels(),
            new PixelSize(targetWidth,targetHeight),new Vector(96,96),thumbnail.RowBytes);
    }

    private void ClearCards()
    {
        cards.Children.Clear();frames.Clear();
        foreach(var bitmap in bitmaps)bitmap.Dispose();bitmaps.Clear();
    }
}
