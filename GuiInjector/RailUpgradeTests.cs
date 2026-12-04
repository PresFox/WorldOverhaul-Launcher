using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
namespace WorldOverhaul.Injector;
internal static class RailUpgradeTests
{
    private static void Check(bool ok,string message){if(!ok)throw new Exception("Rail upgrades: "+message);}
    internal static int Run(string[] args)
    {
        try {
            string output=Path.GetFullPath(Program.Argument(args,"--output")??throw new ArgumentException("--output required"));Directory.CreateDirectory(output);
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions {UseHeadlessDrawing=false}).SetupWithoutStarting();
            InfrastructureDefinition Rail(string id,string title,string railClass="CONVENTIONAL",string extra="")=>InfrastructureDefinitions.Parse(Path.Combine(output,id,id+".ini"),"$INTERNAL_NAME "+id+"\r\n$NAME_STR \""+title+"\"\r\n$RAIL_CLASS "+railClass+"\r\n"+extra,"rails")!;
            var source=Rail("rail_wood","Wooden railway",extra:"# upgrades\r\n$CONVERT_TO rail_concrete # keep this comment\r\n$CONVERT_TO rail_eletric\r\n$MAX_SPEED 70\r\n");
            var rails=new[]{source,Rail("rail_concrete","Concrete railway"),Rail("rail_eletric","Electric railway"),Rail("rail_fast","Fast railway"),Rail("rail_narrow","Narrow gauge","NARROW_GAUGE"),Rail("rail_disabled","Disabled railway",extra:"$DISABLED\r\n"),Rail("rail_tunnel","Rail tunnel",extra:"$FORM TUNNEL\r\n")};
            Directory.CreateDirectory(Path.GetDirectoryName(source.Path)!);File.WriteAllText(source.Path,source.Original);
            var draft=new DefinitionDraft(output,"rails",source);using var editor=new RailUpgradeEditor(draft,rails);
            var window=new Window {Width=820,Height=600,Content=new ScrollViewer {Content=editor,Margin=new(20)}};window.Show();Dispatcher.UIThread.RunJobs();
            Check(!draft.Dirty,"opening marks dirty");
            CheckBox Find(string id)=>editor.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.Name=="Upgrade_"+id);
            Check(Find("rail_concrete").IsChecked==true&&Find("rail_eletric").IsChecked==true,"existing repeated targets not selected");
            Check(!editor.GetVisualDescendants().OfType<CheckBox>().Any(c=>c.Name is "Upgrade_rail_wood" or "Upgrade_rail_narrow"),"self or other class offered");
            Check(!Find("rail_disabled").IsEnabled&&!Find("rail_tunnel").IsEnabled,"runtime-invalid targets enabled");
            Find("rail_fast").IsChecked=true;Find("rail_concrete").IsChecked=false;
            Check(RailUpgradeEditor.Selected(draft.Text).SetEquals(new[]{"rail_eletric","rail_fast"}),"toggle serialization incorrect");
            Check(draft.Dirty&&draft.Text.Contains("$MAX_SPEED 70\r\n")&&File.ReadAllText(source.Path)==source.Original,"draft wrote live file or changed other values");
            Check(RailUpgradeEditor.SetTarget(draft.Text,"rail_fast",true)==draft.Text,"duplicate target added");
            Check(RailUpgradeEditor.SetTarget(source.Original,"rail_concrete",true)==source.Original,"checked target rewrote comments");
            draft.Set("RAIL_CLASS","NARROW_GAUGE");editor.Refresh();Dispatcher.UIThread.RunJobs();
            Check(Find("rail_narrow").IsEnabled&&Find("rail_eletric").IsChecked==true,"class refresh lost saved choice or new options");
            Find("rail_eletric").IsChecked=false;Check(!Find("rail_eletric").IsEnabled,"mismatched target can be reselected");
            draft.Text=source.Original+"$CONVERT_TO missing_rail\r\n";editor.Refresh();Dispatcher.UIThread.RunJobs();Check(Find("missing_rail").IsChecked==true,"unknown existing target silently lost");
            Find("missing_rail").IsChecked=false;Check(!RailUpgradeEditor.Selected(draft.Text).Contains("missing_rail"),"cannot remove unknown target");
            // Capture the installed catalogue read-only for a representative visual.
            string? runtime=Program.Argument(args,"--runtime-root");
            if(runtime!=null){var root=Path.Combine(runtime,"config/infrastructure");var live=InfrastructureDefinitions.Read(root,"rails");var wood=live.First(r=>RailUpgradeEditor.Value(r.Original,"INTERNAL_NAME")=="rail_wood");var preview=new RailUpgradeEditor(new DefinitionDraft(root,"rails",wood),live);window.Content=new ScrollViewer {Content=preview,Margin=new(20)};Dispatcher.UIThread.RunJobs();using var bitmap=new RenderTargetBitmap(new PixelSize(820,600),new Vector(96,96));bitmap.Render(window);bitmap.Save(Path.Combine(output,"rail-upgrades.png"));preview.Dispose();}
            window.Close();Console.WriteLine("PASS: same-class filtering, prechecked repeated targets, self exclusion, disabled/tunnel eligibility, draft-only edits, no duplicate tokens, unrelated values/comments, class refresh and unresolved target preservation.");return 0;
        } catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
