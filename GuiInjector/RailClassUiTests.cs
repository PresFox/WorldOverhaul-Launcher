using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class RailClassUiTests
{
    private static void Check(bool value,string message){if(!value)throw new Exception(message);}
    private static void Pump(Task task){var timer=System.Diagnostics.Stopwatch.StartNew();while(!task.IsCompleted&&timer.Elapsed.TotalSeconds<30){Dispatcher.UIThread.RunJobs();Thread.Sleep(5);}Check(task.IsCompleted,"Timed out waiting for rail-class UI.");task.GetAwaiter().GetResult();Dispatcher.UIThread.RunJobs();}
    internal static int Run(string[] args)
    {
        try {
            string output=Path.GetFullPath(Program.Argument(args,"--output")??throw new ArgumentException("--output required"));
            string runtime=Path.GetFullPath(Program.Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required"));
            Directory.CreateDirectory(output);
            string game=Path.Combine(output,"fixture-"+Guid.NewGuid().ToString("N")),root=Path.Combine(game,"WorldOverhaul");
            foreach(string file in new[]{"config/core/vehicle_skills.ini","config/core/construction_phases.ini","config/core/construction_routines.ini","config/core/native_vehicle_skills.ini","config/core/native_construction_phases.ini","config/infrastructure/rails/profiles/rail_classes.ini","config/launcher/settings.ini","configuration.ini",ExperimentalPackages.FileName}){
                if(!File.Exists(Path.Combine(runtime,file)))continue;
                string target=Path.Combine(root,file);Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(Path.Combine(runtime,file),target);
            }
            foreach(string group in new[]{"rails","poles"}) {
                string sourceFolder=Path.Combine(runtime,"vfx/infrastructure/content",group);
                foreach(string sourceFile in Directory.EnumerateFiles(sourceFolder,"*",SearchOption.AllDirectories)) {
                    string target=Path.Combine(root,"vfx/infrastructure/content",group,Path.GetRelativePath(sourceFolder,sourceFile));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(sourceFile,target);
                }
            }
            var library=new RailClassLibrary(root);var entries=library.Load();Check(entries.Count>0,"No fixture rail classes.");
            string path=Path.Combine(root,"config/infrastructure/rails/profiles/rail_classes.ini"),original=File.ReadAllText(path);
            SelfTests.SuppressRemoteFeeds=true;SelfTests.SuppressSteamRefresh=true;
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
            var window=new MainWindow(game);window.Show();Dispatcher.UIThread.RunJobs();
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            object? Call(string method,params object[] values)=>typeof(MainWindow).GetMethod(method,flags)!.Invoke(window,values);
            void Capture(string name){Dispatcher.UIThread.RunJobs();using var image=new RenderTargetBitmap(new PixelSize(1200,900),new Vector(96,96));image.Render(window);image.Save(Path.Combine(output,name));}
            IEnumerable<T> Controls<T>() where T:Control=>window.GetVisualDescendants().OfType<T>();
            window.Navigate("create_content");Dispatcher.UIThread.RunJobs();
            Controls<Button>().Single(b=>b.Name=="CreateContent_Railclass").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
            Check(Controls<Button>().Count(b=>b.Name?.StartsWith("EditRailClass_")==true)==entries.Count,"Rail class tile did not show the catalogue.");
            foreach(var entry in entries)Check(Controls<Control>().Any(c=>Equals(ToolTip.GetTip(c),entry.Id)),"Shared labels must retain visible profile identity: "+entry.Id);
            Capture("rail-classes.png");
            Pump((Task)Call("OpenRailClassEditor",library,library.Edit(entries[0]))!);
            Check(Controls<TextBox>().Single(c=>c.Name=="RailClassName").Text==entries[0].Name,"Authored NAME not shown in editor");
            Check(Controls<NumericUpDown>().Count(n=>n.Name?.StartsWith("RailClass_")==true)==6+RailClassLibrary.NumericSettings.Length,"Dimension/limit controls missing.");
            Check(Controls<NumericUpDown>().Any(c=>c.Name=="RailClass_MIN_BRIDGE_HEIGHT")&&Controls<ComboBox>().Any(c=>c.Name=="RailClass_SLEEPER_MODEL"),"New geometry and catalogue controls missing.");
            Check(Controls<TextBox>().Any(c=>c.Name=="RailClass_COMPATIBLE_CONNECTION")&&Controls<ComboBox>().Any(c=>c.Name=="RailClass_CATANARY_SET"),"Connection and catenary controls missing.");
            foreach(string key in new[]{"BALLAST_MATERIAL","RAIL_MATERIAL","SLEEPER_MODEL","SLEEPER_MATERIAL","WIRE_MATERIAL","CATANARY_SET"}) {
                var combo=Controls<ComboBox>().Single(c=>c.Name=="RailClass_"+key);
                Check(library.Choices(key).Count>0&&combo.Items.Cast<string>().Any(value=>value.Length>0),"Empty current asset choices: "+key);
                if(entries[0].Settings.TryGetValue(key,out string? expected))Check(combo.SelectedItem as string==expected,"Lost current catalogue selection: "+key);
            }
            Check(Controls<ComboBox>().Single(c=>c.Name=="RailClass_PlacementMode").ItemCount==2,"Placement modes incorrect.");Capture("rail-class-editor.png");
            Controls<NumericUpDown>().Single(n=>n.Name=="RailClass_Gauge").Value=0.9m;
            Controls<TextBox>().Single(n=>n.Name=="RailClassName").Text="Edited class";
            Check(File.ReadAllText(path)==original,"Editing wrote to the live fixture before Save.");
            Controls<Button>().Single(b=>b.Content as string=="Cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
            var confirm=window.OwnedWindows.Single(w=>w.Title=="Unsaved changes");
            confirm.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Discard changes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
            Check(File.ReadAllText(path)==original&&Controls<Button>().Any(b=>b.Name=="AddRailClass"),"Cancel did not preserve the catalogue and return to overview.");
            Controls<Button>().Single(b=>b.Name=="AddRailClass").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
            var newDialog=window.OwnedWindows.Single(w=>w.Name=="NewContentDialog");
            var choices = newDialog.GetVisualDescendants().OfType<Button>().ToArray();
            var blank = choices.Single(b => b.Name=="NewContentBlank");
            var copy = choices.Single(b => b.Name=="NewContentContinue");
            var cards = choices.Where(b => b.Name?.StartsWith("NewContentTemplate_")==true).ToArray();
            Check(blank.IsEnabled && !copy.IsEnabled,"The chooser must allow a blank class before selecting a template.");
            Check(cards.Select(card => card.Tag as string).ToHashSet().SetEquals(entries.Select(e => e.Id)),
                "The copy cards must offer each rail class in the catalogue.");
            cards.Single(card => Equals(card.Tag,entries[0].Id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(copy.IsEnabled,"Selecting a rail class must enable Copy definition.");
            newDialog.Close();Dispatcher.UIThread.RunJobs();
            window.Close();Console.WriteLine("PASS: rail-class navigation, catalogue cards, geometry numeric fields and catalogue selectors, placement modes, draft-only edits, cancel/discard preservation, blank/copy choice and overview/editor renders. No live files or Steam/game calls.");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
