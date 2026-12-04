using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Text;

namespace WorldOverhaul.Injector;
internal static class CurrentComponentSettingsTests
{
    internal static void Run()
    {
        void Check(bool ok,string why){if(!ok)throw new Exception("Current settings: "+why);}
        void Reject(Action action){try{action();}catch(InvalidDataException){return;}throw new Exception("Duplicate accepted");}
        const string text="# preserved\r\n[managed_geometry]\r\nroads=1\r\n[road_file]\r\n claim = 1 ; expert\r\ntwin=0\r\n";
        Check(CurrentSettingsText.Read(text,"claim","road_file")=="1","section read");
        string changed=CurrentSettingsText.Set(text,"claim","0","road_file");
        Check(changed==text.Replace("claim = 1","claim = 0"),"section edit preservation");
        Check(CurrentSettingsText.Set(text,"absent",null,"bridges")==text,"missing unset no-op");
        string added=CurrentSettingsText.Set(text,"smooth_curves","0","bridges");
        Check(added.StartsWith(text)&&CurrentSettingsText.Read(added,"smooth_curves","bridges")=="0","new section");
        Check(CurrentSettingsText.Set(text,"claim",null,"road_file")==text.Replace(" claim = 1 ; expert","; expert"),"unset comment preservation");
        Reject(()=>CurrentSettingsText.Read("[a]\nx=1\n[a]\nx=2\n","x","a"));
        Reject(()=>CurrentSettingsText.Read("x=1\nX=0\n","x"));
        Check(CurrentSettingsText.Read("MiXeD = on # note\n","mixed")=="on","flat insensitive");
        Check(CoreEraRanges.Parse("old=BEFORE_1920\nmid=1920_1959\nlate=FROM_1960\n").Error==null,"custom eras");
        Check(CoreEraRanges.Parse("old=BEFORE_1920\nmid=1921_1959\nlate=FROM_1960\n").Error!=null,"era gap");
        Check(CurrentSettingsText.Set("old=BEFORE_1920\nretired=keep\n","old","BEFORE_1900")=="old=BEFORE_1900\nretired=keep\n","unrelated retired key");
    }
    internal static void RunPages(MainWindow window,string root,string output)
    {
        string config=Path.Combine(root,"WorldOverhaul/config");
        var samples=new[]{
            ("core","core/settings.ini","old=BEFORE_1920\r\nmid=1920_1959\r\nlate=FROM_1960\r\nenhancedVisuals=1\r\nretired=keep\r\n","enhancedVisuals","0","enhancedVisuals=1","enhancedVisuals=0"),
            ("mod_config_diagnostics","diagnostics/settings.ini","# keep\r\nagent=on\r\nperformance_display=on\r\nperformance_log=on\r\n","agent","off","agent=on","agent=off"),
            ("infra_rendering","infrastructure/rendering.ini","[managed_geometry]\r\nroads=1\r\n[road_file]\r\nclaim=1\r\n","claim","0","claim=1","claim=0"),
            ("infra_route_debug","infrastructure/route_debug.ini","# keep\r\n$ROUTE_DEBUG OFF\r\n$ROUTE_DEBUG_RADIUS 250\r\n","ROUTE_DEBUG_RADIUS","300","RADIUS 250","RADIUS 300")};
        foreach(var (route,file,text,key,next,oldLine,newLine) in samples) {
            window.Navigate("home");Dispatcher.UIThread.RunJobs();
            string path=Path.Combine(config,file);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllText(path,text,new System.Text.UTF8Encoding(true));
            byte[] before=File.ReadAllBytes(path);
            window.Navigate(route);Dispatcher.UIThread.RunJobs();
            if(!before.SequenceEqual(File.ReadAllBytes(path)))throw new Exception("Page open wrote "+file);
            using(var shot=new RenderTargetBitmap(new PixelSize(1200,900),new Vector(96,96))){shot.Render(window);shot.Save(Path.Combine(output,route+".png"));}
            var controls=window.GetVisualDescendants().OfType<Control>().ToArray();
            var back=controls.OfType<Button>().Single(x=>x.Name=="SettingsBack");
            if(controls.OfType<Button>().Any(x=>x.Content?.ToString() is "Save changes" or "Cancel"))
                throw new Exception("Settings exposes manual save or cancel: "+file);
            var control=controls.Single(x=>x.Name=="CurrentSetting_"+key);
            if(control is CheckBox toggle)toggle.IsChecked=next is "1" or "on" or "ON";else ((TextBox)control).Text=next;
            Dispatcher.UIThread.RunJobs();
            back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
            string expected=text.Replace(oldLine,newLine);
            var utf8=new UTF8Encoding(true);
            if(!File.ReadAllBytes(path).SequenceEqual(utf8.GetPreamble().Concat(utf8.GetBytes(expected))))
                throw new Exception("Settings Back did not save or changed unintended bytes: "+file);
            if(window.OwnedWindows.Any()||window.GetVisualDescendants().OfType<Control>().Any(x=>x.Name=="CurrentSetting_"+key))
                throw new Exception("A valid settings edit blocked Back: "+file);
        }
    }

}
