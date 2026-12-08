using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WorldOverhaul.BuildingEditor.Tests;

namespace WorldOverhaul.Injector;

internal static class SelfTests
{
    internal static bool SuppressSteamRefresh;
    internal static bool SuppressRemoteFeeds;
    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Reject(Action action, string name)
    {
        try { action(); } catch (InvalidDataException) { return; }
        throw new Exception("Accepted invalid input: " + name);
    }
    public static int Run(string? fixtureGameRoot = null)
    {
        var root = Path.Combine(AppContext.BaseDirectory,"test-work",Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            InstallationPathsTests.Run();
            RailClassLibraryTests.Run();
            StableBetaFeedTests.Run();
            ExperimentalPackagesTests.Run();
            StableBetaBranchTests.Run();
            ExperimentalInstallTests.Run();
            var menu = Configuration.ReadMenu(Configuration.DefaultMenuText);
            string[] rootPages = ["home", "infrastructure", "workshop", "settings", "get_help", "bugreport", "diagnostics"];
            var expectedHierarchy = rootPages.Select(id => (id, "root"))
                .Concat(InfrastructureDefinitions.Families.Select(f => ("infra_" + f.Id, "infrastructure")));
            Require(expectedHierarchy.ToHashSet().SetEquals(menu.Select(page => (page.Id, page.Parent))), "Default hierarchy");
            Reject(() => Configuration.ReadMenu(Configuration.DefaultMenuText + "$PAGE home|root|Duplicate|\n"),"duplicate ID");
            Reject(() => Configuration.ReadMenu(Configuration.DefaultMenuText + "$PAGE a|b|A|\n$PAGE b|a|B|\n"),"cycle");
            Reject(() => Configuration.ReadMenu(Configuration.DefaultMenuText + "$PAGE extra|missing|Broken|\n"),"missing parent");
            Reject(() => Configuration.Within(root,"../escape.ini"),"parent traversal");
            Reject(() => Configuration.Within(root,Path.Combine(root,"absolute.ini")),"absolute path");
            var filter = Configuration.ReadWorkshop("# test\n$ENABLED 0\n$MODE WHITELIST\n$WORKSHOP_ID 123\n");
            Require(!filter.Enabled && filter.Mode == "WHITELIST" && filter.Ids.SequenceEqual(new ulong[]{123}),"Workshop parsing");
            Reject(() => Configuration.ReadWorkshop("$MODE WHITELIST\n$MODE BLACKLIST"),"duplicate singleton");
            Reject(() => Configuration.ReadWorkshop("$WORKSHOP_ID abc"),"invalid item ID");
            Reject(() => Configuration.ReadWorkshop("$MODE BOTH"),"unknown mode");
            var path = Configuration.Within(root,"settings.ini"); Configuration.SaveAtomic(path,"original");
            Configuration.SaveAtomic(path,"updated","original"); Require(File.ReadAllText(path) == "updated","atomic save");
            bool conflict = false; try { Configuration.SaveAtomic(path,"lost update","original"); } catch (IOException) { conflict = true; }
            Require(conflict && File.ReadAllText(path) == "updated","external edit preserved");
            Require(!Directory.EnumerateFiles(root,"*.tmp").Any(),"temporary write cleanup");
            SleeperMaterialTests.Run(root);
            NativeAssetPreviewTests.Run(root);
            NativeAssetMaterialBindingTests.Run();
            DevelopmentDebuggerTests.Run();
            AdvancedInfrastructureSettingsTests.Run();
            WorkshopTests.Run(root);
            ComponentSwitchTests.Run(root);
            DllModsTests.Run(root);
            PackageRegistryScanTests.Run(root);
            InjectorConfigurationTests.Run(root);
            InjectorVersionTests.Run(root).GetAwaiter().GetResult();
            InjectorPackageTests.Run(root).GetAwaiter().GetResult();
            BugReportTests.Run(root).GetAwaiter().GetResult();
            ReportScaleTests.Run(root);
            InfrastructureDefinitionTests.Run(root);
            InfrastructureCopyTests.Run(root);
            InfrastructureEditTests.Run(root);
            RoadLayoutTests.Run(root);
            DefinitionIconTests.Run(root);
            GameSessionTests.Run(root).GetAwaiter().GetResult();
            NewsTests.Run().GetAwaiter().GetResult();
            WorkshopRulesTests.Run(root).GetAwaiter().GetResult();
            RequiredSubscriptionTests.Run();
            LauncherWorkflowTests.Run();
            SteamFailureTests.Run();
            ComponentPreparationTests.Run(root);
            LauncherLogTests.Run(root).GetAwaiter().GetResult();
            // Always exercise the asset-independent editor checks. Asset checks
            // report their individual missing fixtures; never skip the whole suite
            // merely because this launcher was built outside a game installation.
            if (fixtureGameRoot != null && !Directory.Exists(fixtureGameRoot))
                throw new DirectoryNotFoundException("Self-test fixture root does not exist: " + fixtureGameRoot);
            Require(BuildingEditorTests.Run(fixtureGameRoot) == 0, "Building Editor self-test");
            Console.WriteLine("PASS: navigation structure, malformed configuration, path boundaries, atomic writes and conflict preservation (13 checks). No Steam/game calls.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    public static int RunUi(string[] args)
    {
        string root = Program.Argument(args,"--game-root") ?? throw new ArgumentException("--game-root required for UI smoke test");
        string output = Program.Argument(args,"--output") ?? Path.Combine(AppContext.BaseDirectory,"ui-smoke.png");
        try
        {
            // Rendering only. No game process, injection or Steam initialization.
            SuppressSteamRefresh = true;
            SuppressRemoteFeeds = true;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            var window = new MainWindow(root); window.Show(); Dispatcher.UIThread.RunJobs();
            foreach (var id in new[] { "home", "workshop", "settings", "bugreport", "diagnostics" })
            {
                window.Navigate(id); Dispatcher.UIThread.RunJobs();
                Require(window.Width == 1200 && window.Height == 900 && !window.CanResize,"Fixed window on " + id);
                var cream = window.GetVisualDescendants().OfType<Grid>().Single(x => x.Name == "CreamContentArea");
                Require(cream.Bounds.Width == 1000 && cream.Bounds.Height == 900 && cream.Bounds.X == 200 && cream.Bounds.Y == 0,"Cream area geometry on " + id);
                Require(!SessionLog.Current!.Text.Contains("Action failed"), "Page construction failed: " + id);
                foreach (var text in window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
                {
                    var position = text.TranslatePoint(default,window);
                    Require(position == null || position.Value.X + text.Bounds.Width <= window.Bounds.Width + 1, "Text exceeds window width on " + id + ": " + text.Text);
                }
                if (id is "workshop" or "settings" or "bugreport")
                {
                    using var pageBitmap = new RenderTargetBitmap(new PixelSize(1200,900),new Vector(96,96)); pageBitmap.Render(window);
                    pageBitmap.Save(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output))!, id + ".png"));
                }
            }
            window.Navigate("home"); Dispatcher.UIThread.RunJobs();
            foreach (var button in window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible))
            {
                var position = button.TranslatePoint(default,window);
                Require(position == null || position.Value.X + button.Bounds.Width <= window.Bounds.Width + 1, "Button exceeds window width: " + button.Content);
            }
            using var bitmap = new RenderTargetBitmap(new PixelSize(1200,900),new Vector(96,96)); bitmap.Render(window);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!); bitmap.Save(output);
            SteamFailureTests.RunUi(window);
            LauncherWorkflowTests.RunUi();
            GameSessionTests.RunUi(Path.GetDirectoryName(Path.GetFullPath(output))!);
            InstalledDllVersionTests.RunUi(Path.GetDirectoryName(Path.GetFullPath(output))!);
            NewsTests.RunUi(Path.GetDirectoryName(Path.GetFullPath(output))!);
            ReportScaleTests.RunUi(Path.GetDirectoryName(Path.GetFullPath(output))!);
            InfrastructureDefinitionTests.RunUi(Path.GetDirectoryName(Path.GetFullPath(output))!);
            InfrastructureCopyTests.RunUi(Path.GetDirectoryName(Path.GetFullPath(output))!);
            InfrastructureEditTests.RunUi(Path.GetDirectoryName(Path.GetFullPath(output))!);
            RoadLayoutTests.RunUi(Path.GetDirectoryName(Path.GetFullPath(output))!);
            BuildingEditorPageTests.RunUi(Path.GetDirectoryName(Path.GetFullPath(output))!);
            if(Program.Argument(args,"--road-catalogue-root") is string catalogueRoot)RoadLayoutTests.RenderInstalled(catalogueRoot,Path.GetDirectoryName(Path.GetFullPath(output))!);
            string settingsRoot=Path.Combine(AppContext.BaseDirectory,"test-work","infrastructure-settings-ui-"+Guid.NewGuid().ToString("N"));
            string coreSettingsPath=Path.Combine(settingsRoot,"WorldOverhaul/config/infrastructure/settings.ini");Directory.CreateDirectory(Path.GetDirectoryName(coreSettingsPath)!);
            const string coreFixture="# keep comment\r\n$FUTURE_OPTION ON\r\n$PERFORMANCE_MONITOR_LOG OFF\r\n";
            File.WriteAllText(coreSettingsPath,coreFixture,new System.Text.UTF8Encoding(true));
            var settingsWindow=new MainWindow(settingsRoot);settingsWindow.Show();Dispatcher.UIThread.RunJobs();
            settingsWindow.Navigate("infrastructure");Dispatcher.UIThread.RunJobs();
            var infraToggles=settingsWindow.GetVisualDescendants().OfType<ToggleSwitch>().ToArray();
            Require(infraToggles.Length==8,"Infrastructure settings toggle count");
            var monitor=infraToggles.Single(c=>c.Name=="PerformanceMonitorLog");
            monitor.IsChecked=true;Dispatcher.UIThread.RunJobs();
            Require(File.ReadAllText(coreSettingsPath)==coreFixture.Replace("LOG OFF","LOG ON")&&File.ReadAllBytes(coreSettingsPath)[0]==239,"Infrastructure content/BOM changed");
            foreach(string key in InfrastructureSettingsConfiguration.Keys){
                string updated=InfrastructureSettingsConfiguration.Rewrite(coreFixture,key,1);
                Require(InfrastructureSettingsConfiguration.Read(updated,key)==1,"Infrastructure setting roundtrip: "+key);
                Require(InfrastructureSettingsConfiguration.Read(InfrastructureSettingsConfiguration.Rewrite(updated,key,0),key)==0,"Infrastructure setting off: "+key);
            }
            File.AppendAllText(coreSettingsPath,"# external edit\r\n");
            monitor.IsChecked=false;Dispatcher.UIThread.RunJobs();
            Require(monitor.IsChecked==true&&File.ReadAllText(coreSettingsPath).Contains("# external edit"),"Conflicting write was not rejected");
            settingsWindow.Close();

            WorkshopTests.RunUi(); InjectorConfigurationTests.RunUi(); DllModsTests.RunUi(Path.GetDirectoryName(Path.GetFullPath(output))!); BugReportTests.RunUi(); Console.WriteLine("PASS: six native UI pages at fixed 1200x900 with 1000x900 cream area. Rendered " + output); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
