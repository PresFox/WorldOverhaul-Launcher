using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

internal sealed class ScreenshotGallery : StackPanel, IDisposable
{
    internal const int PageSize=12;
    private readonly string gameRoot;
    private readonly Window owner;
    private readonly UniformGrid cards=new(){Name="ScreenshotCards",Columns=3};
    private readonly TextBlock count=new(){Name="ScreenshotPage",FontSize=16,VerticalAlignment=VerticalAlignment.Center};
    private readonly TextBlock error=new(){Foreground=Brush.Parse("#9C352A"),TextWrapping=TextWrapping.Wrap};
    private readonly Button previous,next;
    private readonly List<Bitmap> images=[];
    private int pageIndex;
    private bool disposed;

    internal static FileInfo[] List(string root)=>new DirectoryInfo(InGameScreenshots.EnsureDirectory(root)).EnumerateFiles()
        .Where(f=>(f.Attributes&FileAttributes.ReparsePoint)==0&&new[]{".png",".jpg",".jpeg",".webp",".gif",".bmp"}.Contains(f.Extension.ToLowerInvariant()))
        .OrderByDescending(f=>f.LastWriteTimeUtc).ThenBy(f=>f.Name,StringComparer.OrdinalIgnoreCase).ToArray();

    internal ScreenshotGallery(Window owner,string gameRoot,Action? back=null)
    {
        this.owner=owner;this.gameRoot=gameRoot;Spacing=14;
        var heading=new Grid{ColumnDefinitions=new("*,Auto")};heading.Children.Add(new TextBlock{Text="Screenshots",Classes={"heading"}});
        if(back!=null){var backButton=Action("Back to Settings",back);Grid.SetColumn(backButton,1);heading.Children.Add(backButton);}Children.Add(heading);
        Children.Add(new TextBlock{Text="Your saved bug-report screenshots, newest first.",FontSize=16});
        previous=Action("← Previous",()=>{pageIndex--;Refresh();});previous.Name="ScreenshotsPrevious";
        next=Action("Next →",()=>{pageIndex++;Refresh();});next.Name="ScreenshotsNext";
        Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=14,Children={previous,count,next,Action("Refresh",Refresh,"launcherOperation")}});
        Children.Add(error);Children.Add(cards);
        cards.SizeChanged+=(_,_)=>cards.Columns=Math.Max(1,(int)(cards.Bounds.Width/270));
        Refresh();
    }
    private static Button Action(string text,Action action,string? role=null)
    {
        var button=new Button{Content=text,Classes={"launcherAction"},Padding=new(12,8),HorizontalContentAlignment=HorizontalAlignment.Left,HorizontalAlignment=HorizontalAlignment.Stretch};
        if(role!=null)button.Classes.Add(role);
        button.Click+=(_,_)=>action();return button;
    }
    private void ReleaseImages(){cards.Children.Clear();foreach(var bitmap in images)bitmap.Dispose();images.Clear();}
    private void Refresh()
    {
        if(disposed)return;
        ReleaseImages();error.Text="";
        try{
            var files=List(gameRoot);int pages=Math.Max(1,(files.Length+PageSize-1)/PageSize);pageIndex=Math.Clamp(pageIndex,0,pages-1);
            count.Text=$"Page {pageIndex+1} of {pages} · {files.Length} screenshots";previous.IsEnabled=pageIndex>0;next.IsEnabled=pageIndex+1<pages;
            foreach(var file in files.Skip(pageIndex*PageSize).Take(PageSize)){
                var content=new Grid{RowDefinitions=new("155,42,24,Auto"),RowSpacing=7};
                Control picture;
                try{
                    string path=InGameScreenshots.Resolve(gameRoot,file.Name);
                    using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                    var bitmap=Bitmap.DecodeToWidth(stream,520);images.Add(bitmap);picture=new Image{Source=bitmap,Stretch=Stretch.Uniform};
                }catch{picture=new TextBlock{Text="Preview unavailable",HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};}
                content.Children.Add(new Border{Background=Brush.Parse("#252B26"),Child=picture});
                var name=new TextBlock{Text=file.Name,FontSize=14,FontWeight=FontWeight.SemiBold,TextWrapping=TextWrapping.Wrap};Grid.SetRow(name,1);content.Children.Add(name);
                var date=new TextBlock{Text=file.LastWriteTime.ToString("dd MMM yyyy · HH:mm"),FontSize=13};Grid.SetRow(date,2);content.Children.Add(date);
                var actions=new Grid{ColumnDefinitions=new("*,*"),ColumnSpacing=8};Grid.SetRow(actions,3);content.Children.Add(actions);
                var delete=Action("Delete",()=>_=Delete(file),"launcherDanger");delete.Name="DeleteScreenshot_"+file.Name;actions.Children.Add(delete);
                var show=new Button{Content=new StackPanel{Children={new TextBlock{Text="Show off",Foreground=Brushes.White},new TextBlock{Text="Coming soon",Foreground=Brush.Parse("#FFE2A2"),FontSize=12}}},IsEnabled=false,Classes={"editorAction","comingSoon"},HorizontalAlignment=HorizontalAlignment.Stretch};Grid.SetColumn(show,1);actions.Children.Add(show);
                cards.Children.Add(new Border{Child=content,Padding=new(10),Margin=new(0,0,12,12),Background=Brush.Parse("#F8F3E8"),BorderBrush=Brush.Parse("#CEC4AD"),BorderThickness=new(1),CornerRadius=new(4)});
            }
            if(files.Length==0)cards.Children.Add(new TextBlock{Text="No screenshots yet. Pictures captured by the in-game bug-report tool will appear here.",TextWrapping=TextWrapping.Wrap,Margin=new(10)});
        }catch(Exception ex){error.Text="Could not load screenshots: "+ex.Message;}
    }
    private async Task Delete(FileInfo file)
    {
        var dialog=new Window{Title="Delete screenshot?",Width=450,Height=210,CanResize=false,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Brush.Parse("#F0E9D8")};
        dialog.Content=new StackPanel{Margin=new(20),Spacing=18,Children={new TextBlock{Text="Permanently delete “"+file.Name+"”?",TextWrapping=TextWrapping.Wrap,FontSize=16},new StackPanel{Orientation=Orientation.Horizontal,Spacing=12,Children={Action("Cancel",()=>dialog.Close(false)),Action("Delete",()=>dialog.Close(true),"confirmDangerAction")}}}};
        if(!await dialog.ShowDialog<bool>(owner)||disposed)return;
        try{File.Delete(InGameScreenshots.Resolve(gameRoot,file.Name));Refresh();}catch(Exception ex){error.Text="Could not delete screenshot: "+ex.Message;}
    }
    public void Dispose(){disposed=true;ReleaseImages();}
}
