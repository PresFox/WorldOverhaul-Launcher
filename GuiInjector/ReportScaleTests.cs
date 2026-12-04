using System.IO.Compression;
using System.Text;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
namespace WorldOverhaul.Injector;
internal static class ReportScaleTests
{
    private static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }
    internal static void Run(string root)
    {
        string game = Path.Combine(root,"archive-scale"), logs = Path.Combine(game,"WorldOverhaul/logs");
        Directory.CreateDirectory(logs);
        string source = Path.Combine(logs,"world_overhaul_loader.txt");
        using (var writer = new StreamWriter(source)) {
            writer.WriteLine("2#core#old error retained"); writer.WriteLine("continued error details");
            for (int i=0;i<600;i++) foreach (string c in new[]{"core","gui","infrastructure","buildings","workshopmanager","infrastructure_runtime"}) writer.WriteLine($"1#{c}#message {i}");
        }
        byte[] before = File.ReadAllBytes(source);
        var report = BugLogArchive.Build(game,out _)!;
        using (var zip = new ZipArchive(new MemoryStream(report.Bytes))) {
            Check(zip.Entries.Count(e=>e.FullName.StartsWith("components/")) == 6,"Incorrect component split");
            foreach (var entry in zip.Entries.Where(e=>e.FullName.StartsWith("components/"))) {
                using var reader = new StreamReader(entry.Open()); string text = reader.ReadToEnd();
                Check(text.Split('\n',StringSplitOptions.RemoveEmptyEntries).Length == 500 && text.Contains("message 100") && text.Contains("message 599") && !text.Contains("message 99\n"),"Component ring lost latest 500");
            }
            using var errors = new StreamReader(zip.GetEntry("errors.txt")!.Open());
            Check(errors.ReadToEnd().Replace("\r\n","\n").Contains("old error retained\ncontinued error details"),"Error continuation lost");
        }
        Check(File.ReadAllBytes(source).SequenceEqual(before),"Original log was changed");
        // Incompressible historical debug data, followed by a short recent tail.
        using (var writer = new StreamWriter(source)) {
            for (int i=0;i<3000;i++) writer.WriteLine("1#core#" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(80)));
            for (int i=0;i<500;i++) writer.WriteLine("1#core#recent repeated context");
        }
        var compact = BugLogArchive.Build(game,out string summary,5000)!;
        Check(compact.Bytes.Length <= 5000 && summary.Contains("omitted"),"ZIP fallback did not omit full log");
        using (var zip = new ZipArchive(new MemoryStream(compact.Bytes))) Check(zip.GetEntry("world_overhaul_loader.txt") == null && zip.GetEntry("errors.txt") != null,"Wrong fallback files");
        File.WriteAllBytes(Path.Combine(logs,"gui_injector.log"),RandomNumberGenerator.GetBytes(10000));
        try { BugLogArchive.Build(game,out _,5000); throw new Exception("Oversized compact ZIP accepted"); } catch (IOException) { }
        // Performance is complete, independent of the component tails and of
        // whether the optional full Loader log fits in the archive.
        string performanceGame = Path.Combine(root,"performance-archive");
        string performanceSource = Path.Combine(performanceGame,"WorldOverhaul/logs/world_overhaul_loader.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(performanceSource)!);
        var expectedPerformance = new StringBuilder();
        using (var writer = new StreamWriter(performanceSource)) {
            for (int i=0;i<650;i++) {
                string message = $"8#core#performance {i}";
                writer.WriteLine(message); expectedPerformance.AppendLine(message);
                writer.WriteLine("timing breakdown"); expectedPerformance.AppendLine("timing breakdown");
            }
            writer.WriteLine("8#infrastructure#final performance message"); expectedPerformance.AppendLine("8#infrastructure#final performance message");
            foreach (int category in new[]{0,1,2,3,4,5,6,7,9,10}) {
                writer.WriteLine($"{category}#core#not performance {category}");
                writer.WriteLine("not performance continuation");
            }
            for(int i=0;i<3000;i++) writer.WriteLine("1#core#" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(80)));
            for(int i=0;i<500;i++) writer.WriteLine("1#core#recent debug context");
        }
        byte[] performanceBefore = File.ReadAllBytes(performanceSource);
        foreach(int budget in new[]{BugLogArchive.MaxZipBytes,20000}) {
            var performanceArchive = BugLogArchive.Build(performanceGame,out string performanceSummary,budget)!;
            using var zip = new ZipArchive(new MemoryStream(performanceArchive.Bytes));
            using var performanceReader = new StreamReader(zip.GetEntry("performance.txt")!.Open());
            Check(performanceReader.ReadToEnd().Replace("\r\n","\n") == expectedPerformance.ToString().Replace("\r\n","\n"),"Performance history was trimmed, mixed with other types, or lost multiline details.");
            Check(performanceSummary.Contains("complete errors, parsing errors and performance"),"Report did not disclose complete categorized history.");
            Check((zip.GetEntry("world_overhaul_loader.txt") != null) == (budget == BugLogArchive.MaxZipBytes),"Performance fixture did not exercise full-log size fallback.");
            using var errorReader = new StreamReader(zip.GetEntry("errors.txt")!.Open());
            string errorText = errorReader.ReadToEnd();
            Check(errorText.Replace("\r\n","\n") == "2#core#not performance 2\nnot performance continuation\n","General errors must contain only category 2 and its continuations.");
            using var parsingReader = new StreamReader(zip.GetEntry("parsing_errors.txt")!.Open());
            Check(parsingReader.ReadToEnd().Replace("\r\n","\n") == "6#core#not performance 6\nnot performance continuation\n7#core#not performance 7\nnot performance continuation\n","Parsing errors must contain exactly categories 6/7 and their continuations, including after full-log omission.");
        }
        Check(File.ReadAllBytes(performanceSource).SequenceEqual(performanceBefore),"Performance export changed the original log.");
        using(var writer = new StreamWriter(performanceSource)) {
            for(int i=0;i<300;i++) writer.WriteLine("8#core#" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(1024)));
            for(int i=0;i<500;i++) writer.WriteLine("1#core#small recent tail");
        }
        try { BugLogArchive.Build(performanceGame,out _,20000); throw new Exception("Oversized performance history was silently dropped or trimmed."); }
        catch(IOException) { }
        Console.WriteLine("PASS: complete category-8 performance history and continuations survive full-log omission; other categories remain separate and oversized performance archives fail without trimming.");
        var throttle = new ProgressLogThrottle();
        Check(throttle.ShouldLog("Verifying component files · 1/2000"),"First progress missing");
        for(int i=2;i<2000;i++) Check(!throttle.ShouldLog($"Verifying component files · {i}/2000"),"Verification log flood");
        Check(throttle.ShouldLog("Downloading Workshop 42 · 0/10 MiB") && !throttle.ShouldLog("Downloading Workshop 42 · 1/10 MiB"),"Download log flood");
        Check(throttle.ShouldLog("ERROR failed file 42") && throttle.ShouldLog("Preparation complete"),"Important log lost");
        var diagnostic = new SteamDownloadDiagnostics(42);
        Check(diagnostic.Update(TimeSpan.Zero,17,false,true,0,100,60) != null,"Missing initial download snapshot");
        Check(diagnostic.Update(TimeSpan.FromSeconds(1),17,false,true,1,100,59) == null,"Byte change flooded diagnostics");
        Check(diagnostic.Update(TimeSpan.FromSeconds(30),17,false,true,30,100,30) != null,"Missing periodic download snapshot");
        // Crash-dump sizing: the dump is its own compressed attachment, so a
        // compressible dump fits while an oversized one fails the report explicitly.
        string dumpGame = Path.Combine(root,"dump-scale"), dumpLogs = Path.Combine(dumpGame,"WorldOverhaul/logs");
        Directory.CreateDirectory(dumpLogs);
        var dumpStart = new DateTimeOffset(2026,9,11,12,0,0,TimeSpan.Zero); var dumpEnd = dumpStart.AddSeconds(30);
        string dumpReport = "WorldOverhaulLoader unhandled exception report - format 2\r\nUTC timestamp: 2026-09-11T12:00:10.000Z\r\nProcess ID: 5; Thread ID: 1\r\nMinidump: written; error=0x00000000\r\n";
        File.WriteAllText(Path.Combine(dumpLogs,"crash.txt"),dumpReport,new UTF8Encoding(false));
        string dumpFile = Path.Combine(dumpLogs,"crash.dmp");
        var dumpExit = GameSessionMonitor.Classify(5,unchecked((int)0xC0000005),dumpStart,dumpEnd,null,dumpReport) with { GameRoot = dumpGame };
        File.WriteAllBytes(dumpFile,new byte[8 * 1024 * 1024]);
        File.SetLastWriteTimeUtc(dumpFile,dumpStart.AddSeconds(12).UtcDateTime);
        var dumpAttachment = CrashReportAttachment.Build(dumpGame,CrashReportAttachment.Capture(dumpGame,dumpExit)!,out string dumpNote);
        using (var zip = new ZipArchive(new MemoryStream(dumpAttachment.Bytes))) Check(zip.GetEntry("crash.dmp") != null && dumpNote.Contains("compressed from"),"Compressible crash dump was not attached compactly.");
        Check(dumpAttachment.Bytes.Length < 8 * 1024 * 1024 && dumpAttachment.Bytes.Length <= CrashReportAttachment.MaxDumpBytes,"Compressed crash dump exceeded its own budget.");
        File.WriteAllBytes(dumpFile,RandomNumberGenerator.GetBytes(20 * 1024 * 1024));
        File.SetLastWriteTimeUtc(dumpFile,dumpStart.AddSeconds(12).UtcDateTime);
        try { CrashReportAttachment.Build(dumpGame,CrashReportAttachment.Capture(dumpGame,dumpExit)!,out _); throw new Exception("Oversized crash dump accepted"); }
        catch (InvalidDataException ex) { Check(ex.Message.Contains("crash-dump attachment limit") && ex.Message.Contains("Uncheck Include launcher and game logs"),"Oversized crash dump was not reported explicitly."); }
        using (var sparse = File.Create(dumpFile)) sparse.SetLength(CrashReportAttachment.MaxDumpRawBytes + 1);
        File.SetLastWriteTimeUtc(dumpFile,dumpStart.AddSeconds(12).UtcDateTime);
        try { CrashReportAttachment.Build(dumpGame,CrashReportAttachment.Capture(dumpGame,dumpExit)!,out _); throw new Exception("Huge crash dump was read instead of rejected"); }
        catch (InvalidDataException) { }
        Console.WriteLine("PASS: component tails, complete multiline errors, ZIP size fallback, original preservation, progress throttling and crash-dump sizing.");
    }
    internal static void RunUi(string output)
    {
        string game = Path.Combine(output,"large-workshop"), runtime = Path.Combine(game,"WorldOverhaul");
        Directory.CreateDirectory(runtime);
        Configuration.SaveAtomic(Path.Combine(runtime,"config/launcher/settings.ini"),"ui_mode=player\nsteam_auto_refresh=0\nrequired_workshop_id=1000 CONTENT\nincompatible_workshop_id=1001\n");
        var items = new List<WorkshopItem>();
        for (ulong id=1;id<=1001;id++) {
            string folder = Path.Combine(game,"items",id.ToString()); Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,"workshopconfig.ini"),$"$ITEM_ID {id}\n$ITEM_TYPE WORKSHOP_ITEMTYPE_BUILDING\n$ITEM_NAME \"Mod {id:D4}\"\n");
            items.Add(new(id,5,folder,0,0,0,0));
        }
        WorkshopCatalogue.Cache(runtime,new(SteamInventory.AppId,"fixture",items));
        var window = new MainWindow(game); window.Show(); window.Navigate("workshop"); Dispatcher.UIThread.RunJobs();
        var deadline=DateTime.UtcNow.AddSeconds(20);
        while (!window.GetVisualDescendants().OfType<Button>().Any(b=>b.Content?.ToString()=="Next") && DateTime.UtcNow<deadline) { Thread.Sleep(10); Dispatcher.UIThread.RunJobs(); }
        try {
            Button Button(string text) => window.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()==text);
            void Click(string text) { Button(text).RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
            Check(window.GetVisualDescendants().OfType<ToggleSwitch>().Where(t => t.Name != "WorkshopSelectionToggle").Count()==50,"Workshop created more than one page");
            Click("Next");
            Check(window.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("51–100 of 1001")==true),"Wrong second page range");
            window.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => t.Name == "WorkshopSelectionToggle").IsChecked = true; Dispatcher.UIThread.RunJobs();
            var policy = Configuration.ReadWorkshop(File.ReadAllText(Path.Combine(runtime,"config/workshopmanager/workshop_manager.ini")));
            Check(policy.Ids.Count == 999 && !policy.Ids.Contains(1000) && !policy.Ids.Contains(1001),"Enable all missed off-page mods or enabled required/incompatible items");
            var search = window.GetVisualDescendants().OfType<TextBox>().Single(); search.Text = "Mod 1001"; Dispatcher.UIThread.RunJobs();
            Check(window.GetVisualDescendants().OfType<ToggleSwitch>().Where(t => t.Name != "WorkshopSelectionToggle").Single().IsEnabled == false,"Incompatible toggle enabled");
            Check(window.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("Page 1 / 1")==true),"Search did not reset page");
            search.Text = "Mod 000"; Dispatcher.UIThread.RunJobs();
            window.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => t.Name == "WorkshopSelectionToggle").IsChecked = false; Dispatcher.UIThread.RunJobs();
            policy = Configuration.ReadWorkshop(File.ReadAllText(Path.Combine(runtime,"config/workshopmanager/workshop_manager.ini")));
            Check(policy.Ids.Count == 990 && !policy.Ids.Contains(1) && policy.Ids.Contains(10),"Master toggle ignored search scope when disabling");
            search.Text = ""; Dispatcher.UIThread.RunJobs();
            var scroll = window.GetVisualDescendants().OfType<ScrollViewer>().Single(x=>x.Name=="PageScroll");
            scroll.Offset = new Avalonia.Vector(0,double.MaxValue); Dispatcher.UIThread.RunJobs();
            var next = Button("Next");
            var content = window.GetVisualDescendants().OfType<Grid>().Single(x => x.Name == "CreamContentArea");
            var footer = window.GetVisualDescendants().OfType<Border>().Single(x => x.Name == "PreparationFooter");
            var nextPosition = next.TranslatePoint(default, scroll)!.Value;
            Check(!footer.IsEffectivelyVisible && Math.Abs(scroll.Bounds.Height - content.Bounds.Height) < .5,
                "Workshop listing reserved space for the launch bar");
            Check(next.IsEffectivelyVisible && nextPosition.Y >= 0 && nextPosition.Y + next.Bounds.Height <= scroll.Bounds.Height + .5,
                "Workshop pagination did not scroll fully into view");
            using var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize(1200,900),new Avalonia.Vector(96,96));
            bitmap.Render(window);bitmap.Save(Path.Combine(output,"workshop-bottom.png"));
            Console.WriteLine("PASS: 1001-mod library, 50-card limit, paging, global enable-all exclusions, search reset and pagination in the full-height Workshop listing.");
        } finally { window.Close(); }
    }

}
