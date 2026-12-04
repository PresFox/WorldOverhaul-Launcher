using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace WorldOverhaul.Injector;

internal sealed class RoadMarkingEditorDialog:Window
{
    private readonly RoadMarkingLibrary library;
    private readonly RoadMarkingDraft draft;
    private readonly NativeAssetPreview nativePreview;
    private readonly TextBox name,colour,texture,blueprintColour,blueprintTexture;
    private readonly ComboBox style;
    private readonly NumericUpDown width,stripe,gap;
    private readonly Image preview=new(){Width=96,Height=300,Stretch=Stretch.Fill};
    private readonly TextBlock error=new(){TextWrapping=TextWrapping.Wrap,Foreground=Brushes.DarkRed};
    private readonly Button save=new(){Content="Save marking",Classes={"editorAction","saveAction"}};
    private Bitmap? bitmap;
    private bool ready,busy,closeAllowed,confirming;
    private string initial="";
    internal RoadMarkingEditorDialog(RoadMarkingLibrary library,RoadMarkingDraft draft,bool headless=false)
    {
        this.library=library;this.draft=draft;nativePreview=new(library.GameRoot,headless){Name="MarkingNativePreview",Height=300};Title=draft.Existing==null?"Add marking":"Edit marking";Width=940;Height=800;MinWidth=780;MinHeight=550;WindowStartupLocation=WindowStartupLocation.CenterOwner;Background=Brush.Parse("#EFE9D9");
        WorldOverhaul.BuildingEditor.Viewport.NativeViewer.NativeViewerViewport.SetCloseEditorOnInitializationFailure(this,()=>{closeAllowed=true;Close(false);});
        name=new(){Text=draft.Name,Name="MarkingName"};colour=new(){Text=draft.ColourName,Name="MarkingColour"};texture=new(){Text=draft.TexturePath,IsReadOnly=true,Name="MarkingTexture"};style=new(){ItemsSource=new[]{"Solid","Dashed"},SelectedIndex=draft.Style=="DASHED"?1:0,HorizontalAlignment=HorizontalAlignment.Stretch,Name="MarkingStyle"};
        blueprintColour=new(){Text=draft.BlueprintColour,Name="MarkingBlueprintColour",Watermark="rgb(0, 0, 0)"};blueprintTexture=new(){Text=draft.BlueprintTexturePath,IsReadOnly=true,Name="MarkingBlueprintTexture"};
        NumericUpDown Number(double value,double max,string key)=>new(){Value=(decimal)value,Minimum=.01m,Maximum=(decimal)max,Increment=.05m,FormatString="0.##",Name=key};
        width=Number(draft.Width,10,"MarkingWidth");stripe=Number(draft.StripeLength,1000,"MarkingStripe");gap=Number(draft.GapLength,1000,"MarkingGap");
        var fields=new StackPanel{Spacing=8};void Field(string label,Control control){var row=new Grid{ColumnDefinitions=new("145,*"),ColumnSpacing=10};row.Children.Add(new TextBlock{Text=label,FontSize=13,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Foreground=Brush.Parse("#252C2B")});Grid.SetColumn(control,1);row.Children.Add(control);fields.Children.Add(row);}
        Field("Name",name);Field("Line type",style);Field("Colour name · shown in the road editor",colour);Field("Line width (m)",width);Field("Stripe length (m)",stripe);Field("Gap length (m)",gap);
        var browse=new Button{Content="Browse DDS…",Classes={"editorAction","secondaryAction"}};browse.Click+=async(_,_)=>{var picked=await StorageProvider.OpenFilePickerAsync(new(){Title="Choose line texture",AllowMultiple=false,FileTypeFilter=[new("DDS texture"){Patterns=["*.dds"]}]});if(picked.Count>0&&picked[0].TryGetLocalPath() is {} path){texture.Text=path;Refresh();}};
        Field("Texture · DDS, up to 16 MiB",texture);fields.Children.Add(browse);
        Field("Blueprint colour (RGB)",blueprintColour);Field("Blueprint texture (optional DDS)",blueprintTexture);
        var blueprintBrowse=new Button{Content="Choose blueprint DDS",Classes={"editorAction","secondaryAction"}};blueprintBrowse.Click+=async(_,_)=>{var picked=await StorageProvider.OpenFilePickerAsync(new(){Title="Choose blueprint texture",AllowMultiple=false,FileTypeFilter=[new("DDS texture"){Patterns=["*.dds"]}]});if(picked.Count>0&&picked[0].TryGetLocalPath() is {} path){blueprintTexture.Text=path;Refresh();}};
        var blueprintClear=new Button{Content="No blueprint texture",Classes={"editorAction","secondaryAction"}};blueprintClear.Click+=(_,_)=>{blueprintTexture.Text="";Refresh();};
        fields.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={blueprintBrowse,blueprintClear}});
        var side=new StackPanel{Spacing=12};side.Children.Add(new TextBlock{Text="Preview",FontSize=18,FontWeight=FontWeight.SemiBold});side.Children.Add(nativePreview);side.Children.Add(new TextBlock{Text="Native material preview at the selected width and stripe spacing.",MaxWidth=170,TextWrapping=TextWrapping.Wrap});
        var columns=new Grid{ColumnDefinitions=new("*,360"),ColumnSpacing=20};columns.Children.Add(fields);Grid.SetColumn(side,1);columns.Children.Add(side);
        var cancel=new Button{Content="Cancel",Classes={"editorAction","secondaryAction"}};cancel.Click+=(_,_)=>Close(false);save.Name="SaveMarking";save.Click+=async(_,_)=>{if(busy)return;Sync();if(library.Validate(draft) is {} problem){error.Text=problem;return;}busy=true;save.IsEnabled=false;columns.IsEnabled=false;try{if(draft.Existing!=null&&!await ConfirmShared())return;await Task.Run(()=>library.Save(draft));busy=false;closeAllowed=true;Close(true);}catch(Exception e){error.Text=e.Message;}finally{busy=false;columns.IsEnabled=true;save.IsEnabled=library.Validate(draft)==null;}};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=10,Children={cancel,save}};
        var body=new StackPanel{Spacing=16};body.Children.Add(new TextBlock{Text=Title,FontSize=26});body.Children.Add(new TextBlock{Text="Changes affect roads using this profile on the next game launch.",TextWrapping=TextWrapping.Wrap});body.Children.Add(columns);var root=new DockPanel{Margin=new(22)};var footer=new StackPanel{Spacing=8,Margin=new(0,12,0,0),Children={error,buttons}};DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);root.Children.Add(new ScrollViewer{Content=body});Content=root;
        foreach(var text in new[]{name,colour,blueprintColour})text.TextChanged+=(_,_)=>Refresh();style.SelectionChanged+=(_,_)=>Refresh();foreach(var n in new[]{width,stripe,gap})n.ValueChanged+=(_,_)=>Refresh();Closing+=(_,e)=>{if(closeAllowed)return;if(busy){e.Cancel=true;return;}Sync();if(Signature()==initial)return;e.Cancel=true;_=ConfirmClose();};
        Closed+=(_,_)=>{bitmap?.Dispose();nativePreview.Dispose();};ready=true;Refresh();initial=Signature();
    }
    private string Signature()=>System.Text.Json.JsonSerializer.Serialize(new {draft.Id,draft.Name,draft.ColourName,draft.TexturePath,draft.BlueprintColour,draft.BlueprintTexturePath,draft.Style,draft.Width,draft.StripeLength,draft.GapLength});
    private async Task<bool> ConfirmShared()
    {
        var dialog=new Window{Name="MarkingSharedSave",Title="Save shared marking",Width=460,SizeToContent=SizeToContent.Height,CanResize=false,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var cancel=new Button{Content="Cancel",Classes={"editorAction","secondaryAction"}};var accept=new Button{Content="Save changes",Classes={"editorAction","saveAction"}};cancel.Click+=(_,_)=>dialog.Close(false);accept.Click+=(_,_)=>dialog.Close(true);
        dialog.Content=new StackPanel{Margin=new(20),Spacing=16,Children={new TextBlock{Text="Roads using this catalogue marking will use the saved changes. Continue?",TextWrapping=TextWrapping.Wrap},new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Children={cancel,accept}}}};
        return await dialog.ShowDialog<bool>(this);
    }
    private async Task ConfirmClose()
    {
        if(confirming)return;confirming=true;
        try{
            var dialog=new Window{Title="Unsaved changes",Width=460,SizeToContent=SizeToContent.Height,CanResize=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Brush.Parse("#EFE9D9")};
            var keep=new Button{Content="Keep editing",Classes={"editorAction","secondaryAction"}};var discard=new Button{Content="Discard changes",Classes={"editorAction","confirmDangerAction"}};keep.Click+=(_,_)=>dialog.Close(false);discard.Click+=(_,_)=>dialog.Close(true);
            dialog.Content=new StackPanel{Margin=new(22),Spacing=20,Children={new TextBlock{Text="Discard your unsaved marking changes?",TextWrapping=TextWrapping.Wrap},new StackPanel{Orientation=Orientation.Horizontal,Spacing=12,Children={keep,discard}}}};
            if(await dialog.ShowDialog<bool>(this)){closeAllowed=true;Close(false);}
        }finally{confirming=false;}
    }
    private void Sync(){draft.Name=name.Text?.Trim()??"";if(draft.Existing==null)draft.Id=CatalogueIdentity.NameSegment(draft.Name);draft.ColourName=colour.Text?.Trim()??"";draft.TexturePath=texture.Text??"";draft.BlueprintColour=blueprintColour.Text?.Trim()??"";draft.BlueprintTexturePath=blueprintTexture.Text??"";draft.Style=style.SelectedIndex==1?"DASHED":"SOLID";draft.Width=(double)(width.Value??0);draft.StripeLength=(double)(stripe.Value??0);draft.GapLength=(double)(gap.Value??0);}
    private void Refresh(){if(!ready)return;Sync();stripe.IsEnabled=gap.IsEnabled=draft.Style=="DASHED";error.Text=library.Validate(draft)??"";save.IsEnabled=!busy&&error.Text.Length==0;try{nativePreview.ShowScene(library.NativePreview(draft));var next=new Bitmap(new MemoryStream(library.DisplayPreview(draft)));preview.Source=next;bitmap?.Dispose();bitmap=next;}catch(Exception){preview.Source=null;bitmap?.Dispose();bitmap=null;}}
}
