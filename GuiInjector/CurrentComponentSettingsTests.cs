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
        void Reject(Action action,string reason="duplicate setting"){
            try{action();}catch(InvalidDataException){return;}
            throw new Exception("Current settings accepted "+reason);
        }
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
        foreach(var (suffix,minimum,maximum) in new[]{
            ("RADIUS","1e-20","5000"),("MAX_MARKERS","1","20000"),("LOOKAHEAD","1e-20","1000"),
            ("TRAIL","0","500"),("MARKER_SIZE","1e-20","10"),("STANDSTILL_STEP","1","60"),
            ("TURN_RADIUS","1e-20","1000"),("MAX_TURN_MARKERS","1","20000"),("KEY","0x01","0xFE")
        }){
            foreach(string value in new[]{minimum,maximum}){
                string source="$ROUTE_DEBUG_"+suffix+" "+value+"\r\n";
                var accepted=new RouteOverlaySettings(source);
                accepted.Validate();
                Check(accepted.Text==source,"reading a native boundary rewrote "+suffix);
            }
        }
        foreach(var (suffix,value) in new[]{
            ("RADIUS","5001"),("RADIUS","0"),("RADIUS","1e-100"),("LOOKAHEAD","1001"),
            ("MAX_MARKERS","20001"),("MAX_MARKERS","1.5"),("MAX_TURN_MARKERS","0"),("TRAIL","-1"),
            ("MARKER_SIZE","10.1"),("STANDSTILL_STEP","0.5"),("TURN_RADIUS","1001"),("KEY","0x00"),("KEY","0xFF")
        }){
            string key="ROUTE_DEBUG_"+suffix;
            var invalid=new RouteOverlaySettings("$"+key+" "+value+"\r\n");
            Reject(invalid.Validate,key+" "+value);
            var empty=new RouteOverlaySettings("");
            Reject(()=>empty.Set(key,value),key+" edit "+value);
            Check(empty.Text=="","rejected route edit changed the draft");
        }
        const string brokenRoute="\uFEFF# Keep this note\r\n  $route_debug_radius\t5001  \r\n$ROUTE_DEBUG_KEY 0xFF\n$ROUTE_DEBUG_LOOKAHEAD 80\r\n$ROUTE_DEBUG_FUTURE keep";
        var repair=new RouteOverlaySettings(brokenRoute);
        Check(repair.InvalidKeys.SequenceEqual(new[]{"ROUTE_DEBUG_RADIUS","ROUTE_DEBUG_KEY"}),"route repair identifies just the invalid values");
        repair.RepairInvalidValues();
        repair.Validate();
        Check(repair.Text==brokenRoute.Replace("5001","250",StringComparison.Ordinal)
            .Replace("0xFF","F9",StringComparison.Ordinal),"route repair changed unrelated text");
        Reject(()=>new RouteOverlaySettings("$ROUTE_DEBUG_RADIUS 250 # inline\n"),"route inline comment");
        Reject(()=>new RouteOverlaySettings("$ROUTE_DEBUG OFF\n$route_debug ALL\n"),"duplicate route token");
    }
    internal static void RunPages(MainWindow window,string root,string output)
    {
        string config=Path.Combine(root,"WorldOverhaul/config");
        var samples=new[]{
            ("core","core/settings.ini","old=BEFORE_1920\r\nmid=1920_1959\r\nlate=FROM_1960\r\nenhancedVisuals=1\r\nretired=keep\r\n","enhancedVisuals","0","enhancedVisuals=1","enhancedVisuals=0"),
            ("mod_config_diagnostics","diagnostics/settings.ini","# keep\r\nagent=on\r\nperformance_display=on\r\nperformance_log=on\r\n","agent","off","agent=on","agent=off"),
            ("infra_rendering","infrastructure/rendering.ini","[managed_geometry]\r\nroads=1\r\n[road_file]\r\nclaim=1\r\n","claim","0","claim=1","claim=0")};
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
        RunRouteDebugPage(window,config,output);
    }

    private static void RunRouteDebugPage(MainWindow window,string config,string output)
    {
        const string page="infra_route_debug";
        const string original="# keep legacy lights\r\n$ROUTE_DEBUG SELECTED\r\n$ROUTE_DEBUG_FUTURE keep\r\n$ROUTE_DEBUG_MARKER_SIZE 0.8\r\n";
        string path=Path.Combine(config,"infrastructure/route_debug.ini");
        var encoding=new UTF8Encoding(true);
        window.Navigate("home");Dispatcher.UIThread.RunJobs();
        File.WriteAllText(path,original,encoding);
        byte[] before=File.ReadAllBytes(path);
        void Check(bool ok,string why){if(!ok)throw new Exception("Route diagnostics: "+why);}
        T Field<T>(string key) where T:Control=>window.GetVisualDescendants().OfType<T>()
            .Single(control=>control.Name=="CurrentSetting_ROUTE_DEBUG"+key);
        void Navigate(string target){window.Navigate(target);Dispatcher.UIThread.RunJobs();}
        void Back(){
            window.GetVisualDescendants().OfType<Button>().Single(button=>button.Name=="SettingsBack")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }

        Navigate(page);
        Check(!window.GetVisualDescendants().OfType<TextBox>()
            .Any(control=>control.Name?.StartsWith("CurrentSetting_ROUTE_DEBUG",StringComparison.Ordinal)==true),
            "route settings must use sliders, dropdowns and checkboxes");
        Check(!window.GetVisualDescendants().OfType<Button>()
            .Any(button=>button.Content?.ToString() is "Save changes" or "Cancel"),
            "route settings must use the shared autosave navigation");
        var mode=Field<ComboBox>("");
        var key=Field<ComboBox>("_KEY");
        Check(mode.Items.Cast<string>().SequenceEqual(new[]{"OFF","SELECTED","ALL"})&&
            (string?)mode.SelectedItem=="SELECTED","mode choices and saved startup mode");
        Check((string?)key.SelectedItem=="F9"&&key.Items.Contains("F8"),"default and selectable cycle key");
        Check(Field<CheckBox>("_LIGHTS").IsChecked==true&&Field<CheckBox>("_TURN_LINES").IsChecked==false&&
            Field<CheckBox>("_STANDSTILL").IsChecked==true,"native toggle defaults, including inherited lights");
        foreach(var (suffix,min,max,defaultValue) in new (string,double,double,double)[]{
            ("_RADIUS",0,5000,250),("_MAX_MARKERS",1,20000,1500),("_LOOKAHEAD",0,1000,120),
            ("_TRAIL",0,500,60),("_MARKER_SIZE",0,10,.8),("_STANDSTILL_STEP",1,60,5),
            ("_TURN_RADIUS",0,1000,90),("_MAX_TURN_MARKERS",1,20000,5000)
        }){
            var slider=Field<Slider>(suffix);
            bool minimumValid=min==0&&suffix!="_TRAIL"?slider.Minimum>0:slider.Minimum==min;
            Check(minimumValid&&slider.Maximum==max&&Math.Abs(slider.Value-defaultValue)<1e-7,
                suffix+" must display its default within the native range");
        }
        using(var shot=new RenderTargetBitmap(new PixelSize(1200,900),new Vector(96,96))){
            shot.Render(window);shot.Save(Path.Combine(output,page+".png"));
        }
        Back();
        Check(before.SequenceEqual(File.ReadAllBytes(path)),"open and Back must preserve sparse legacy bytes");

        Navigate(page);
        Field<ComboBox>("").SelectedItem="OFF";
        Check(Field<CheckBox>("_LIGHTS").IsChecked==false,"inherited lights must follow the edited mode");
        Field<ComboBox>("_KEY").SelectedItem="F8";
        Field<Slider>("_RADIUS").Value=300;
        Field<Slider>("_TRAIL").Value=0;
        Field<CheckBox>("_TURN_LINES").IsChecked=true;
        Back();
        string saved=File.ReadAllText(path);
        Check(saved.StartsWith("# keep legacy lights\r\n$ROUTE_DEBUG OFF\r\n$ROUTE_DEBUG_FUTURE keep\r\n",StringComparison.Ordinal)&&
            SettingsTokens.Read(saved,"ROUTE_DEBUG_LIGHTS")==null&&File.ReadAllBytes(path).Take(3).SequenceEqual(encoding.GetPreamble()),
            "saving mode and settings must preserve comments, unknown tokens, inherited lights and BOM");
        Navigate(page);
        Check((string?)Field<ComboBox>("").SelectedItem=="OFF"&&(string?)Field<ComboBox>("_KEY").SelectedItem=="F8"&&
            Field<Slider>("_RADIUS").Value==300&&Field<Slider>("_TRAIL").Value==0&&
            Field<CheckBox>("_TURN_LINES").IsChecked==true&&Field<CheckBox>("_LIGHTS").IsChecked==false,
            "edited controls must round trip and absent lights must follow the saved mode");
        Field<CheckBox>("_LIGHTS").IsChecked=true;
        Back();
        Navigate(page);
        Check(Field<CheckBox>("_LIGHTS").IsChecked==true&&SettingsTokens.Read(File.ReadAllText(path),"ROUTE_DEBUG_LIGHTS")=="ON",
            "an explicit lights override must round trip independently of startup mode");
        Back();

        File.Delete(path); // This path belongs to the temporary headless fixture.
        Navigate(page);
        Check(!File.Exists(path),"opening a new installation must not create the overlay file");
        Field<Slider>("_MAX_MARKERS").Value=20000;
        Back();
        Check(SettingsTokens.Read(File.ReadAllText(path),"ROUTE_DEBUG_MAX_MARKERS")=="20000",
            "first edit must create a valid overlay file");

        const string broken="# keep\r\n$ROUTE_DEBUG_RADIUS 5001\r\n$OTHER keep\r\n";
        File.WriteAllText(path,broken,encoding);
        Navigate(page);
        Check(File.ReadAllText(path)==broken,"opening an invalid file must leave it untouched");
        var repair=window.GetVisualDescendants().OfType<Button>().Single(button=>button.Content?.ToString()=="Restore defaults for these values");
        repair.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Check(Field<Slider>("_RADIUS").Value==250&&File.ReadAllText(path)==broken.Replace("5001","250"),
            "repair must restore only invalid values and reopen the controls");
        Back();
    }

}
