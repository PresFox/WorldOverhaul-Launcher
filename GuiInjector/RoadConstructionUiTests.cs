using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
            var source=InfrastructureDefinitions.Read(root,"roads").First(d=>InfrastructureDefinitions.Directives(d.Original).Any(t=>t.Key=="$COST_RESOURCE"));
            var draft=new DefinitionDraft(root,"roads",source);string before=draft.Text;
            var completion=window.EditInfrastructure(root,"roads",source,draft);Dispatcher.UIThread.RunJobs();
            var editorHost=RoadEditorWindowTests.EditorHost(window);
            Check(!completion.IsCompleted,"editor did not open");
            var era=editorHost.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.Name=="ConstructionViewingEra");
            Check(era.SelectedIndex==0,"initial era is not Default");
            for(int i=1;i<4;i++){era.SelectedIndex=i;Dispatcher.UIThread.RunJobs();Check(draft.Text==before&&!draft.Dirty,"viewing era modified definition");}
            era.SelectedIndex=0;Dispatcher.UIThread.RunJobs();
            var fields=editorHost.GetVisualDescendants().OfType<NumericUpDown>().Where(c=>c.Name?.StartsWith("BaseCost")==true).ToArray();
            Check(fields.Length>0,"base amounts are not editable");
            var field=fields[0];decimal value=field.Value!.Value+0.125m;field.Value=value;
            field.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));Dispatcher.UIThread.RunJobs();
            Check(draft.Text==ConstructionBaseEdit.Set(before,0,0,value),"base edit changed unrelated definition content");
            var deadline=DateTime.UtcNow.AddSeconds(30);
            var output=editorHost.GetVisualDescendants().OfType<StackPanel>().Single(c=>c.Name=="EraConstructionCosts");
            while(output.Children.Count==0&&DateTime.UtcNow<deadline){Thread.Sleep(10);Dispatcher.UIThread.RunJobs();}
            var labels=output.Children.OfType<TextBlock>().Select(t=>t.Text).ToArray();
            Check(labels.Contains("Era additions")&&labels.Contains("Total"),"native projections failed: "+string.Join("; ",labels));
            Check(File.ReadAllText(source.Path)==source.Original,"editing wrote definition before Save");
            editorHost.Close();Dispatcher.UIThread.RunJobs();
            RoadEditorWindowTests.OwnedWindows(window).Single(w=>w.Title=="Unsaved changes").GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Discard changes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
            Check(completion.IsCompletedSuccessfully&&!completion.Result,"discard did not finish editor");
            Console.WriteLine("PASS: construction viewing eras remain clean, base edits are isolated, native era/total panels render.");return 0;
        } finally {window.Close();Dispatcher.UIThread.RunJobs();}
    }
}
