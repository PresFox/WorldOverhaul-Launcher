using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Globalization;
namespace WorldOverhaul.Injector;

internal static class RoadConstructionUiTests
{
    internal static int Run(string runtime)
    {
        // Caller supplies an isolated fixture; this test never presses Save.
        SelfTests.SuppressSteamRefresh=true;SelfTests.SuppressRemoteFeeds=true;
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
        string game=Directory.GetParent(runtime)!.FullName,root=Path.Combine(runtime,"config/infrastructure");
        var window=new MainWindow(game){ReviewDefinitionExports=true};window.Show();Dispatcher.UIThread.RunJobs();
        static void Check(bool ok,string message){if(!ok)throw new IOException("Construction UI: "+message);}
        try {
            // Select a road that can open with its original speed even on shared lanes.
            var source=InfrastructureDefinitions.Read(root,"roads").FirstOrDefault(d=>
                InfrastructureDefinitions.Directives(d.Original).Any(t=>t.Key=="$COST_RESOURCE")&&
                decimal.TryParse(InfrastructureEdit.Value(d.Original,"MAX_DRIVING_SPEED"),NumberStyles.Float,CultureInfo.InvariantCulture,out var speed)&&speed is >0 and <=80)
                ??throw new IOException("Construction UI requires a road with a base recipe and a speed of 80 km/h or less.");
            var draft=new DefinitionDraft(root,"roads",source);string before=draft.Text;
            var completion=window.EditInfrastructure(root,"roads",source,draft);Dispatcher.UIThread.RunJobs();
            var editorHost=RoadEditorWindowTests.EditorHost(window);
            Check(!completion.IsCompleted,"editor did not open");
            RoadEditorWindowTests.SelectTab(editorHost,2);
            var output=editorHost.GetVisualDescendants().OfType<StackPanel>().Single(c=>c.Name=="EraConstructionCosts");
            StackPanel WaitForProjection(StackPanel? previous=null)
            {
                var deadline=DateTime.UtcNow.AddSeconds(35);
                do {
                    Dispatcher.UIThread.RunJobs();
                    var error=output.Children.OfType<TextBlock>().FirstOrDefault(t=>t.Text?.StartsWith("Cost calculation unavailable")==true);
                    Check(error==null,error?.Text??"");
                    var totals=output.Children.OfType<StackPanel>().SingleOrDefault(p=>p.Name=="RoadConstructionTotals");
                    if(totals!=null&&totals!=previous)return totals;
                    Thread.Sleep(10);
                } while(DateTime.UtcNow<deadline);
                throw new IOException("Construction UI: timed out waiting for an updated cost projection for "+source.Path);
            }
            ToggleButton[] EraButtons()=>output.GetVisualDescendants().OfType<ToggleButton>()
                .Where(b=>b.Name is "ConstructionEra1920" or "ConstructionEra1950" or "ConstructionEra1980").ToArray();
            var projection=WaitForProjection();
            void CheckEra(string year) {
                var buttons=EraButtons();
                Check(buttons.Length==3&&buttons.Count(b=>b.IsChecked==true)==1&&buttons.Any(b=>b.Name=="ConstructionEra"+year&&b.IsChecked==true),
                    "expected only "+year+" to be selected");
                Check(draft.Text==before&&!draft.Dirty,"viewing "+year+" modified the definition");
            }
            CheckEra("1950");
            foreach(string year in new[]{"1920","1980","1950"}) {
                EraButtons().Single(b=>b.Name=="ConstructionEra"+year).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                projection=WaitForProjection(projection);
                CheckEra(year);
            }
            var fields=editorHost.GetVisualDescendants().OfType<NumericUpDown>().Where(c=>c.Name?.StartsWith("BaseCost")==true).ToArray();
            Check(fields.Length>0,"base amounts are not editable");
            var field=fields[0];decimal value=field.Value!.Value+0.125m;field.Value=value;
            field.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));Dispatcher.UIThread.RunJobs();
            Check(draft.Text==ConstructionBaseEdit.Set(before,0,0,value),"base edit changed unrelated definition content");
            projection=WaitForProjection(projection);
            Check(output.GetVisualDescendants().OfType<Control>().Any(c=>c.Name=="ComponentConstructionCostsInfo")
                &&projection.GetVisualDescendants().OfType<Grid>().Any(g=>g.Name=="ConstructionTotals"),"component costs or totals are missing");
            Check(File.ReadAllText(source.Path)==source.Original,"editing wrote definition before Save");
            editorHost.Close();Dispatcher.UIThread.RunJobs();
            RoadEditorWindowTests.OwnedWindows(window).Single(w=>w.Title=="Unsaved changes").GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Discard changes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
            Check(completion.IsCompletedSuccessfully&&!completion.Result,"discard did not finish editor");
            Console.WriteLine("PASS: construction viewing eras remain clean, base edits are isolated, native era/total panels render.");return 0;
        } finally {window.Close();Dispatcher.UIThread.RunJobs();}
    }
}
