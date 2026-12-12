using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Text.RegularExpressions;
namespace WorldOverhaul.Injector;
internal static class InfrastructureCopyTests
{
    private static void Check(bool value,string message) {if(!value)throw new Exception(message);}
    private static string Fixture(string game)
    {
        string root=Path.Combine(game,"WorldOverhaul/config/infrastructure"),folder=Path.Combine(root,"electricity/high_voltage/native/test_wire");
        Directory.CreateDirectory(Path.Combine(folder,"assets"));
        File.WriteAllText(Path.Combine(folder,"definition.ini"),"# preserved\r\n$INTERNAL_NAME test_wire\r\n$NAME_STR \"Test wire\" # note\r\n$DISABLED\r\n$CAPACITY_MW 42\r\n$MAINTYPE 4\r\n$SUBTYPE 12\r\n",new System.Text.UTF8Encoding(true));
        File.WriteAllBytes(Path.Combine(folder,"assets/model.bin"),[0,1,2,3,255]);return root;
    }
    internal static void Run(string temp)
    {
        string root=Fixture(Path.Combine(temp,"copy-test"));var source=InfrastructureDefinitions.Read(root,"electricity").Single();byte[] original=File.ReadAllBytes(source.Path);
        string created=InfrastructureCopy.Create(root,"electricity",source);
        Check(created.Contains(Path.Combine("high_voltage","custom")),"Copy placed in native tree");
        string text=File.ReadAllText(created);
        Check(Regex.IsMatch(text,@"\$INTERNAL_NAME test_wire_\d{3}\r"),"Copy suffix missing");
        Check(text.Contains("$NAME_STR \"Test wire - Copy\" # note\r\n"),"Copied display name/comment incorrect");
        Check(!text.Contains("$MAINTYPE")&&!text.Contains("$SUBTYPE"),"Copy claimed native identity");
        Check(text.Contains("$DISABLED")&&text.Contains("$CAPACITY_MW 42"),"Copy changed unrelated settings");
        Check(File.ReadAllBytes(created)[0]==239,"Copied BOM lost");
        Check(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(created)!,"assets/model.bin")).SequenceEqual(new byte[]{0,1,2,3,255}),"Asset copy differs");
        Check(File.ReadAllBytes(source.Path).SequenceEqual(original),"Source mutated");
        Check(InfrastructureCopy.Create(root,"electricity",source)!=created,"Copy overwrote earlier copy");
        var custom=InfrastructureDefinitions.Read(root,"electricity").Single(d=>d.Path==created);
        Check(InfrastructureCopy.Create(root,"electricity",custom)!=created,"Copying custom source failed");
        try {InfrastructureCopy.Create(root,"electricity",source,new CancellationToken(true));throw new Exception("Cancellation ignored");}catch(OperationCanceledException){}
        File.AppendAllText(source.Path,"# external edit\n");
        try {InfrastructureCopy.Create(root,"electricity",source);throw new Exception("Stale source accepted");}catch(IOException){}
        string roads=Path.Combine(root,"roads/native/legacy_template");Directory.CreateDirectory(roads);
        string roadPath=Path.Combine(roads,"definition.ini");
        File.WriteAllText(roadPath,"$INTERNAL_NAME unrelated_template_999\r\n$NAME_STR \"Éast–West Avenue (2 lanes)\"\r\n$MAINTYPE 1\r\n$SUBTYPE 2\r\n");
        var road=InfrastructureDefinitions.Read(root,"roads").Single();
        string roadCopy=InfrastructureCopy.Create(root,"roads",road),roadText=File.ReadAllText(roadCopy);
        Check(Regex.IsMatch(roadText,@"\$INTERNAL_NAME east_west_avenue_2_lanes_\d{3}\r"),"Road copy did not derive identity from display name");
        Check(roadText.Contains("Éast–West Avenue (2 lanes) - Copy"),"Road display name changed unexpectedly");
        Check(!roadText.Contains("unrelated_template"),"Road inherited template identity");
        Check(InfrastructureCopy.Create(root,"roads",road)!=roadCopy,"Road copy collision");
        Check(File.ReadAllText(roadPath)==road.Original,"Road source modified");
        Console.WriteLine("PASS: infrastructure folder cloning, nested utility custom routing, unique suffixes, native-ID removal, assets/BOM/comments, custom copies, cancellation and stale source.");
    }
    internal static void RunUi(string output)
    {
        string game=Path.Combine(output,"copy-fixture-"+Guid.NewGuid().ToString("N")),root=Fixture(game);
        var config=InjectorConfiguration.LoadOrCreate(Path.Combine(game,"WorldOverhaul"));
        File.WriteAllText(config.FilePath,File.ReadAllText(config.FilePath).Replace("$AUTO_REFRESH_WORKSHOP 1","$AUTO_REFRESH_WORKSHOP 0"));
        InjectorConfiguration.LoadOrCreate(Path.Combine(game,"WorldOverhaul")).SaveUiMode(LauncherMode.ContentCreator);
        var window=new MainWindow(game);window.Show();window.Navigate("infra_electricity");Dispatcher.UIThread.RunJobs();
        void Click(Control owner,string label) => owner.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()==label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        try {
            Click(window,"Create new");Dispatcher.UIThread.RunJobs();var dialog=window.OwnedWindows.Single();
            Check(!dialog.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Create copy").IsEnabled,"No-source create enabled");
            Click(dialog,"Cancel");Dispatcher.UIThread.RunJobs();Check(InfrastructureDefinitions.Read(root,"electricity").Count==1,"Cancel created a definition");
            Click(window,"Create new");Dispatcher.UIThread.RunJobs();dialog=window.OwnedWindows.Single();
            dialog.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex=0;Dispatcher.UIThread.RunJobs();
            using(var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(650,280),new Vector(96,96))) {bitmap.Render(dialog);bitmap.Save(Path.Combine(output,"create-definition.png"));}
            Click(dialog,"Create copy");
            var deadline=DateTime.UtcNow.AddSeconds(15);
            while(DateTime.UtcNow<deadline && !window.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Test wire - Copy")) {Thread.Sleep(10);Dispatcher.UIThread.RunJobs();}
            Check(window.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Test wire - Copy"),"New definition not shown after create");
            Check(InfrastructureDefinitions.Read(root,"electricity").Count==2,"UI copy missing");
            Console.WriteLine("PASS: Create new modal, required selection, cancellation, connected folder copy and refreshed family list.");
        }finally {window.Close();}
    }
}
