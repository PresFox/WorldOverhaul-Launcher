using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Text;

namespace WorldOverhaul.Injector;
internal static class ModConfigPageTests
{
    internal const string Sample = """
        $HEADER "Example mod"
        $FILE "settings.ini"
        $SECTION "Starting conditions"
        Select your start date
        startDate=[BUTTON:1920:1930:1940]
        Enable this function?
        functionEnabled=[TOGGLE:0:1]
        Select a preset
        preset=[DROPDOWN:small:medium:large]
        $SECTION "Economy"
        Set inflation ratio
        inflationRatio=[SLIDER:0:10:0.1]
        Population
        population=[NUMBER:0:100]
        What is your name?
        name=[TEXTBOX]
        Select an unset value
        missing=[CHOICE:a:b]
        """;
    private static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }
    private static void Reject(Action action,string message) { try { action(); } catch (Exception e) when (e is IOException or InvalidDataException) { return; } throw new Exception("Accepted: " + message); }
    internal static int Run(string[] args)
    {
        try {
            string parent = Path.GetFullPath(Program.Argument(args,"--output") ?? Path.Combine(AppContext.BaseDirectory,"mod-config-tests"));
            string root = Path.Combine(parent,Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            string path = Path.Combine(root,"settings.ini");
            File.WriteAllText(Path.Combine(root,"page.ini"),Sample);
            const string original = "# preserve\r\nstartDate=1930\r\nfunctionEnabled=0\r\npreset=medium\r\ninflationRatio=2.5\r\npopulation=10\r\nname=Tester\r\nunknown=keep\r\n";
            var descriptor = ModConfigDescriptor.Parse(Sample,"page.ini");
            Check(descriptor.Fields.Count()==7 && descriptor.Items.Count(x=>x.Kind=="SECTION")==2,"descriptor structure");
            foreach (string bad in new[]{Sample+"\nname=[TEXTBOX]",Sample.Replace("0:10:0.1","10:0:1"),Sample.Replace("0:10:0.1","0:10:0"),Sample.Replace("[TEXTBOX]","[SCRIPT]"),Sample.Replace("settings.ini","../outside.ini"),Sample.Replace("settings.ini","C:/outside.ini"),Sample+"\nDangling label"})
                Reject(()=>ModConfigDescriptor.Parse(bad,"broken.ini"),"invalid descriptor");
            try { ModConfigDescriptor.Parse("$BOGUS x","line.ini"); } catch(InvalidDataException e) { Check(e.Message.StartsWith("line.ini:1:"),"line diagnostic"); }
            foreach (Encoding encoding in new Encoding[]{new UTF8Encoding(false,true),new UTF8Encoding(true,true),new UnicodeEncoding(false,true,true),new UnicodeEncoding(true,true,true)}) {
                File.WriteAllText(path,original,encoding); var before=File.ReadAllBytes(path);
                var doc=new ModConfigDocument(root,descriptor);doc.Save();Check(before.SequenceEqual(File.ReadAllBytes(path)),"no-op save bytes");
                doc.Set("name","Alice");Check(File.ReadAllBytes(path).SequenceEqual(before),"edit wrote before save");doc.Save();
                Check(File.ReadAllBytes(path).SequenceEqual(encoding.GetPreamble().Concat(encoding.GetBytes(original.Replace("name=Tester","name=Alice")))),"encoding or unrelated values changed");
            }
            File.WriteAllText(path,"name = Tester  ; note\nunknown=keep\n");
            var comments=new ModConfigDocument(root,descriptor);comments.Set("name","Alice");comments.Save();
            Check(File.ReadAllText(path)=="name = Alice  ; note\nunknown=keep\n","inline comment or LF preservation");
            comments.Set("missing","a");comments.Save();Check(File.ReadAllText(path).EndsWith("missing=a\n"),"append missing key");
            comments.Unset("name");comments.Save();
            Check(File.ReadAllText(path)=="; note\nunknown=keep\nmissing=a\n","unset preserves inline comment and unrelated keys");
            Check(new ModConfigDocument(root,descriptor).Value("name")==null,"unset reopen");
            comments.Set("name","Bob");File.AppendAllText(path,"# external\n");Reject(comments.Save,"external edit");
            File.WriteAllText(path,"name= ; keep comment\n");
            var emptyComment=new ModConfigDocument(root,descriptor);emptyComment.Set("name","Alice");emptyComment.Save();
            Check(File.ReadAllText(path)=="name=Alice ; keep comment\n","empty value inline comment");
            File.WriteAllText(path,"name=Alice ; keep final comment");
            var finalComment=new ModConfigDocument(root,descriptor);finalComment.Unset("name");finalComment.Save();
            Check(File.ReadAllText(path)=="; keep final comment","unset added final newline");
            Reject(()=>new ModConfigDocument(root,descriptor with {File="../escape.ini"}),"host path escape");
            Reject(()=>new ModConfigDocument(root,descriptor with {File=Path.GetFullPath(path)}),"host absolute path");
            File.WriteAllText(path,"name=a\nNAME=b\n");Reject(()=>new ModConfigDocument(root,descriptor),"duplicate key");
            File.WriteAllText(path,"[section]\nname=a\n");Reject(()=>new ModConfigDocument(root,descriptor),"INI sections");
            File.WriteAllText(path,"inflationRatio=999\nstartDate=unknown\n");var invalid=new ModConfigDocument(root,descriptor);
            Check(invalid.Value("inflationRatio")=="999" && invalid.Value("missing")==null,"invalid/missing lost");invalid.Save();
            Reject(()=>invalid.Set("inflationRatio","11"),"range");Reject(()=>invalid.Set("name","x\ny=z"),"newline injection");
            File.Delete(path);var absent=new ModConfigDocument(root,descriptor);absent.Save();Check(!File.Exists(path),"created missing file on open");absent.Set("name","Created");absent.Save();
            Check(new ModConfigDocument(root,descriptor).Value("name")=="Created","new file");
            File.WriteAllText(path,original,new UTF8Encoding(true));
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
            var model=new ModConfigDocument(root,descriptor);var page=new ModConfigPageView(model);
            var window=new Window { Width=800,Height=900,Content=page };window.Show();Dispatcher.UIThread.RunJobs();
            T Find<T>(string name) where T:Control => page.GetVisualDescendants().OfType<T>().Single(x=>x.Name==name);
            Check(!page.HasUnsavedChanges && File.ReadAllText(path)==original,"UI initialization edited settings");
            Check(!page.GetVisualDescendants().OfType<Button>().Any(x=>x.Content is "Save" or "Cancel"),"Settings show Save or Cancel");
            Find<Button>("ModConfig_startDate_2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Find<CheckBox>("ModConfig_functionEnabled").IsChecked=true;
            Find<ComboBox>("ModConfig_preset").SelectedItem="large";
            Find<Slider>("ModConfig_inflationRatio_Slider").Value=3.5;
            Find<NumericUpDown>("ModConfig_population").Value=42;
            Find<TextBox>("ModConfig_name").Text="Alice";
            Find<Button>("ModConfig_missing_0").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            // RunJobs drains queued work, but the headless dispatcher needs its loop for timers.
            using (var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(650)))
                Dispatcher.UIThread.MainLoop(timeout.Token);
            Check(!page.HasUnsavedChanges,"The settings did not autosave after the debounce");
            var reopened=new ModConfigDocument(root,descriptor);
            foreach (var (key,value) in new[]{("startDate","1940"),("functionEnabled","1"),("preset","large"),("inflationRatio","3.5"),("population","42"),("name","Alice"),("missing","a")}) Check(reopened.Value(key)==value,"UI roundtrip: "+key);
            Check(File.ReadAllText(path).Contains("unknown=keep\r\n")&&!model.IsDirty,"UI preserved unrelated text");
            Find<Button>("ModConfig_name_Unset").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(model.Value("name")==null&&page.Autosave.Flush(),"UI unset autosave failed");
            Check(new ModConfigDocument(root,descriptor).Value("name")==null,"UI unset saved");
            byte[] beforeInvalid = File.ReadAllBytes(path);
            Find<TextBox>("ModConfig_name").Text="Alice ; invalid";
            Find<NumericUpDown>("ModConfig_population").Value=43;
            Dispatcher.UIThread.RunJobs();
            Check(page.HasUnsavedChanges && !page.Autosave.Flush() && beforeInvalid.SequenceEqual(File.ReadAllBytes(path)),"Invalid input wrote pending settings");
            Find<TextBox>("ModConfig_name").Text="Alice";
            Dispatcher.UIThread.RunJobs();
            Check(page.Autosave.Flush() && new ModConfigDocument(root,descriptor).Value("population")=="43","Correcting invalid input did not save pending settings");
            var population = Find<NumericUpDown>("ModConfig_population");
            byte[] beforeInvalidNumber = File.ReadAllBytes(path);
            population.Text = "44";
            population.Text = "444";
            Check(!page.Autosave.Flush() && beforeInvalidNumber.SequenceEqual(File.ReadAllBytes(path)),"Invalid typed number saved its last valid prefix");
            population.Text = "45";
            Check(page.Autosave.Flush() && new ModConfigDocument(root,descriptor).Value("population")=="45","Valid typed number did not save");
            page.Autosave.Dispose();
            window.Close();
            File.WriteAllText(path,"inflationRatio=999\nstartDate=unknown\n");
            var invalidModel=new ModConfigDocument(root,descriptor);var invalidPage=new ModConfigPageView(invalidModel);
            var invalidWindow=new Window {Content=invalidPage};invalidWindow.Show();Dispatcher.UIThread.RunJobs();
            Check(!invalidModel.IsDirty && invalidPage.GetVisualDescendants().OfType<TextBlock>().Any(x=>x.Text?.Contains("999")==true),"invalid values not shown");
            Check(invalidPage.Autosave.Flush() && File.ReadAllText(path)=="inflationRatio=999\nstartDate=unknown\n","Opening invalid settings wrote defaults");
            invalidPage.Autosave.Dispose();
            invalidWindow.Close();
            string assets=Path.Combine(root,"assets");Directory.CreateDirectory(assets);
            string picked=Path.Combine(assets,"sample.dat");File.WriteAllText(picked,"fixture");
            var picks=ModConfigDescriptor.Parse("$FILE \"pickers.ini\"\nFile\nfile=[FILE:config:assets]\nFolder\nfolder=[FOLDER:mod]","pickers.page");
            var roots=new Dictionary<string,string>{{"mod",root}};
            var pickDoc=new ModConfigDocument(root,picks,roots);
            var fileField=picks.Fields.First();var folderField=picks.Fields.Last();
            Check(pickDoc.RelativeSelection(fileField,picked)=="sample.dat","relative file selection");
            Check(pickDoc.RelativeSelection(folderField,assets)=="assets","relative folder selection");
            Check(pickDoc.RelativeSelection(folderField,root)==".","root folder selection");
            Reject(()=>pickDoc.RelativeSelection(fileField,path),"selection outside root");
            Reject(()=>pickDoc.Set("file","../settings.ini"),"relative traversal");
            Reject(()=>pickDoc.Set("file",picked),"absolute setting");
            Reject(()=>pickDoc.Set("file","missing.dat"),"missing file");
            Reject(()=>new ModConfigDocument(root,picks),"unknown named root");
            var sibling=ModConfigDescriptor.Parse("$FILE \"a.ini\"\nx=[FILE:config:../assets]\ny=[FOLDER:config:../assets]","siblings.page");
            string nested=Path.Combine(root,"config");Directory.CreateDirectory(nested);
            var siblingDoc=new ModConfigDocument(nested,sibling);
            Check(siblingDoc.PickerRoot(sibling.Fields.First())==assets,"parent root resolution");
            siblingDoc.Set("x",siblingDoc.RelativeSelection(sibling.Fields.First(),picked));
            siblingDoc.Set("y",siblingDoc.RelativeSelection(sibling.Fields.Last(),assets));siblingDoc.Save();
            var siblingReload=new ModConfigDocument(nested,sibling);
            Check(siblingReload.Value("x")=="sample.dat"&&siblingReload.Value("y")==".","parent root save/reopen");
            Reject(()=>siblingDoc.RelativeSelection(sibling.Fields.First(),path),"selection outside resolved parent root");
            Reject(()=>ModConfigDescriptor.Parse("$FILE \"a.ini\"\nx=[FILE:config:/absolute]","bad"),"absolute picker root");
            var pickPage=new ModConfigPageView(pickDoc);var pickWindow=new Window{Content=pickPage};pickWindow.Show();Dispatcher.UIThread.RunJobs();
            Check(pickPage.GetVisualDescendants().OfType<Button>().Count(x=>x.Name?.EndsWith("_Browse")==true)==2,"picker buttons");
            foreach(var box in pickPage.GetVisualDescendants().OfType<TextBox>())box.Text=box.Name=="ModConfig_file"?"sample.dat":"assets";
            Dispatcher.UIThread.RunJobs();Check(pickPage.Autosave.Flush(),"Picker values did not autosave");
            var pickReload=new ModConfigDocument(root,picks,roots);
            Check(pickReload.Value("file")=="sample.dat"&&pickReload.Value("folder")=="assets","picker save/reopen");pickPage.Autosave.Dispose();pickWindow.Close();
            string result="PASS: descriptor validation, all control events, autosave/reopen, missing/invalid values, encoding/comments, path rejection and write conflicts.";
            File.WriteAllText(Path.Combine(root,"results.txt"),result);Console.WriteLine(result+"\n"+root);return 0;
        } catch(Exception e) { Console.Error.WriteLine(e);return 1; }
    }
}
