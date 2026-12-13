using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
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
            var draft=new DefinitionDraft(root,"roads",source);
            var completion=window.EditInfrastructure(root,"roads",source,draft);Dispatcher.UIThread.RunJobs();
            var editorHost=RoadEditorWindowTests.EditorHost(window);
            Check(!completion.IsCompleted,"editor did not open");
            string before=draft.Text;
            string openingRecipe=draft.PreviewText();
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
            CheckBasePrices(editorHost, openingRecipe);
            var modifier=editorHost.GetVisualDescendants().OfType<Slider>().Single(c=>c.Name=="CostModifier");
            modifier.Value=modifier.Value==150?180:150;Dispatcher.UIThread.RunJobs();
            Check(draft.Dirty&&InfrastructureEdit.Modifier(draft.PreviewText())==(decimal)modifier.Value/100,
                "cost modifier did not update the draft");
            CheckBasePrices(editorHost, openingRecipe);
            projection=WaitForProjection(projection);
            editorHost.GetVisualDescendants().OfType<Button>().Single(c=>c.Name=="ResetConstructionCosts")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
            Check(modifier.Value==100&&InfrastructureEdit.Modifier(draft.PreviewText())==1,
                "reset did not return the cost modifier to 100 percent");
            CheckBasePrices(editorHost, openingRecipe);
            projection=WaitForProjection(projection);
            Check(output.GetVisualDescendants().OfType<Control>().Any(c=>c.Name=="ComponentConstructionCostsInfo")
                &&projection.GetVisualDescendants().OfType<Grid>().Any(g=>g.Name=="ConstructionTotals"),"component costs or totals are missing");
            Check(File.ReadAllText(source.Path)==source.Original,"editing wrote definition before Save");
            modifier.Value=150;Dispatcher.UIThread.RunJobs();
            editorHost.Close();Dispatcher.UIThread.RunJobs();
            RoadEditorWindowTests.OwnedWindows(window).Single(w=>w.Title=="Unsaved changes").GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Discard changes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
            Check(completion.IsCompletedSuccessfully&&!completion.Result,"discard did not finish editor");
            Console.WriteLine("PASS: construction viewing eras remain clean, catalogue base amounts are read-only and modifier reset is isolated, native era/total panels render.");return 0;
        } finally {window.Close();Dispatcher.UIThread.RunJobs();}
    }
    internal static void CheckBasePrices(Control host,string recipe)
    {
        var expected=new Dictionary<string,decimal>();
        int phase=-1,resource=0;
        foreach(var row in InfrastructureDefinitions.Directives(recipe))
        {
            if(row.Key=="$PHASE"){phase++;resource=0;}
            if(row.Key!="$COST_RESOURCE"||phase<0)continue;
            var parts=row.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            expected.Add($"BaseCost{phase}_{resource++}",decimal.Parse(parts[1],NumberStyles.Float,CultureInfo.InvariantCulture));
        }
        var fields=host.GetVisualDescendants().OfType<NumericUpDown>()
            .Where(c=>c.Name?.StartsWith("BaseCost",StringComparison.Ordinal)==true).ToArray();
        if(expected.Count==0||fields.Length!=expected.Count||
            !fields.All(c=>c.Name is {} name&&expected.TryGetValue(name,out var amount)&&c.Value==amount&&
                c.IsReadOnly&&!c.ShowButtonSpinner&&!c.AllowSpin)||
            fields.Select(c=>c.Name).Distinct().Count()!=expected.Count)
            throw new IOException("Base-price controls do not match the read-only catalogue recipe.");
        if(host.GetVisualDescendants().OfType<Button>().Any(c=>c.Name is {} name&&
            new[]{"AddConstructionPhase","ChangeConstructionPhase","DeleteConstructionPhase","AddPhaseResource","RemovePhaseResource"}
                .Any(prefix=>name.StartsWith(prefix,StringComparison.Ordinal))))
            throw new IOException("Definition construction prices expose phase or resource editing actions.");
    }
}