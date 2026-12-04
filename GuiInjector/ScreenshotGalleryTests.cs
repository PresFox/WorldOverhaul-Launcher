using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class ScreenshotGalleryTests
{
    internal static int Run(string[] args)
    {
        try{
            string output=Path.GetFullPath(Program.Argument(args,"--output")??throw new IOException("--output required"));
            if(Path.Exists(output))throw new IOException("Use a new fixture directory.");
            string folder=InGameScreenshots.EnsureDirectory(output);
            if(folder!=Path.Combine(output,"WorldOverhaul","screenshots"))throw new IOException("Screenshot directory does not match the in-game capture directory.");
            string capture=Path.Combine(folder,"capture.jpg");
            File.WriteAllBytes(capture,[255,216,255,217]);
            if(BugReportSubmission.Screenshot(InGameScreenshots.Resolve(output,"capture.jpg"),0).Bytes.Length!=4)throw new IOException("In-game screenshot not readable by bug-report upload.");
            File.Delete(capture);
            using(var bitmap=new SkiaSharp.SKBitmap(80,50)){
                bitmap.Erase(SkiaSharp.SKColors.SteelBlue);using var data=bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png,100);
                for(int i=0;i<14;i++){string path=Path.Combine(folder,$"shot{i:00}.png");File.WriteAllBytes(path,data.ToArray());File.SetLastWriteTimeUtc(path,new DateTime(2026,10,1,0,i,0,DateTimeKind.Utc));}
            }
            File.WriteAllText(Path.Combine(folder,"not-an-image.txt"),"keep");
            SelfTests.SuppressRemoteFeeds=SelfTests.SuppressSteamRefresh=true;
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
            var window=new Window{Width=1100,Height=950};using var gallery=new ScreenshotGallery(window,output,()=>{});window.Content=new ScrollViewer{Content=gallery};window.Show();Dispatcher.UIThread.RunJobs();
            void Check(bool ok,string why){if(!ok)throw new IOException(why);}
            T Find<T>(string name)where T:Control=>gallery.GetVisualDescendants().OfType<T>().Single(c=>c.Name==name);
            void Click(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();}
            Check(ScreenshotGallery.List(output).First().Name=="shot13.png","not newest first");
            Check(Find<UniformGrid>("ScreenshotCards").Children.Count==12,"page size incorrect");
            Check(gallery.GetVisualDescendants().OfType<Button>().Count(b=>b.Classes.Contains("comingSoon")&&!b.IsEnabled)==12,"show off not disabled");
            using(var screenshot=new RenderTargetBitmap(new PixelSize(1100,950))){screenshot.Render(window);screenshot.Save(Path.Combine(output,"gallery.png"));}
            Click(Find<Button>("ScreenshotsNext"));Check(Find<UniformGrid>("ScreenshotCards").Children.Count==2,"second page incorrect");
            Click(Find<Button>("DeleteScreenshot_shot00.png"));var dialog=window.OwnedWindows.Single();Click(dialog.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Cancel"));
            Check(File.Exists(Path.Combine(folder,"shot00.png")),"cancel deleted image");
            Click(Find<Button>("DeleteScreenshot_shot00.png"));dialog=window.OwnedWindows.Single();Click(dialog.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Delete"));
            Check(!File.Exists(Path.Combine(folder,"shot00.png"))&&Find<UniformGrid>("ScreenshotCards").Children.Count==1,"delete or page refresh failed");
            Check(File.Exists(Path.Combine(folder,"not-an-image.txt")),"unrelated file touched");
            window.Close();Console.WriteLine("PASS screenshot gallery: newest first, 12 per page, disabled show off, cancel/delete and page refresh; fixture only.");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
