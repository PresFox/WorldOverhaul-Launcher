using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using System.Text.Json;
using System.Runtime.InteropServices;

namespace WorldOverhaul.Injector;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Contains("--launcher-mode-test"))return LauncherModeTests.Run(args);
        if(args.Contains("--rail-definition-editor-test")) {
            try { return RailDefinitionEditorTests.Run(Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required"),
                Argument(args,"--output")??throw new ArgumentException("--output required"),Argument(args,"--catalogue"),args.Contains("--bridge-pricing-only")); }
            catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
        if(args.Contains("--utility-definition-editor-test")) {
            try { return UtilityDefinitionEditorTests.Run(Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required"),
                Argument(args,"--output")??throw new ArgumentException("--output required")); }
            catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
        if (args.Contains("--assembly-catalogue-test"))
        {
            try
            {
                AssemblyCatalogueTests.Run(Argument(args, "--runtime-root") ?? throw new ArgumentException("--runtime-root required"),
                    Argument(args, "--output") ?? throw new ArgumentException("--output required"), Argument(args, "--validator"));
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        if(args.Contains("--launcher-settings-test")) {
            try {
                string output=Path.GetFullPath(Argument(args,"--output")??throw new ArgumentException("--output required"));
                Directory.CreateDirectory(output);
                SelfTests.SuppressSteamRefresh=true;SelfTests.SuppressRemoteFeeds=true;
                InjectorConfigurationTests.Run(output);
                DevelopmentDebuggerTests.Run();
                InjectorVersionTests.Run(output).GetAwaiter().GetResult();
                WorkshopRulesTests.Run(output).GetAwaiter().GetResult();
                InjectorPackageTests.Run(output).GetAwaiter().GetResult();
                WorkshopTests.Run(output);
                ComponentPreparationTests.Run(output);
                PackageRegistryScanTests.Run(output);
                DllModsTests.Run(output);
                BugReportTests.Run(output).GetAwaiter().GetResult();
                Console.WriteLine("PASS: launcher settings, migration, dependent writers and package contracts. No Steam/game calls.");
                return 0;
            }catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
        string[] refreshTests=["--definition-pricing-test","--definition-refresh-test","--definition-preview-assets-test","--tree-content-editor-test","--surface-marking-refresh-test","--surface-marking-refresh-ui-test","--road-content-refresh-test","--native-asset-preview-test"];
        if(refreshTests.Any(args.Contains)) {
            try {
                string output=Argument(args,"--output")??throw new ArgumentException("--output required");
                string runtime=Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required");
                if(args.Contains("--definition-pricing-test"))DefinitionPricingTests.Run(runtime,output);
                if(args.Contains("--definition-refresh-test")) {DefinitionSelectionTests.Run(output,runtime);DefinitionFieldContractTests.Run(output);RoadBoundaryMarkingTests.Run(runtime);ConstructionDeltaPreservationTests.Run();}
                if(args.Contains("--tree-content-editor-test"))TreeContentEditorTests.Run(output,runtime);
                if(args.Contains("--surface-marking-refresh-test"))SurfaceMarkingRefreshTests.Run(output,runtime);
                if(args.Contains("--surface-marking-refresh-ui-test"))SurfaceMarkingRefreshTests.RunUi(output,runtime);
                if(args.Contains("--road-content-refresh-test"))RoadContentRefreshTests.Run(output,runtime);
                if(args.Contains("--native-asset-preview-test"))NativeAssetPreviewTests.Run(output);
                if(args.Contains("--definition-preview-assets-test"))return DefinitionAssetPreviewTests.Run(output,runtime);
                return 0;
            } catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
        if(args.Contains("--generate-road-top-previews"))return RoadPreviewBatch.Run(args);
        if(args.Contains("--road-top-preview-test")) {
            try { return RoadTopPreviewTests.Run(Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required"),Argument(args,"--output")??throw new ArgumentException("--output required")); }
            catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
        if (args.Contains("--installation-path-test")) {
            try { InstallationPathsTests.Run(); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        if (args.Contains("--installation-startup-test")) {
            try { InstallationPathsTests.RunUi(); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        if(args.Contains("--lane-prop-selector-test")) {
            try { LanePropSelectorTests.Run(Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required"),Argument(args,"--output")??throw new ArgumentException("--output required"));return 0; }
            catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
        if (args.Contains("--lane-placement-preview-test")) {
            try {
                LaneTopPreviewTests.Run(Argument(args,"--runtime-root") ?? throw new ArgumentException("--runtime-root required"),
                    Argument(args,"--asset-audit") ?? throw new ArgumentException("--asset-audit required"),
                    Argument(args,"--output") ?? throw new ArgumentException("--output required"));
                return 0;
            } catch(Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        if(args.Contains("--lane-tree-selector-test")) {
            try {
                string runtime=Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required");
                string output=Argument(args,"--output")??throw new ArgumentException("--output required");
                Directory.CreateDirectory(output);
                TreeContentLibraryTests.Run(Path.Combine(output,"tree-library"));
                TreeContentLibraryTests.RunCurrent(runtime,Path.Combine(output,"current-trees"));
                TreeHoleContentTests.Run(runtime,Path.Combine(output,"tree-holes"));
                LaneTreePlacementTests.Run(runtime);
                LaneTreeDialogTests.Run(runtime,Path.Combine(output,"ui"));
                RoadPreviewOverrideTests.Run();
                File.WriteAllText(Path.Combine(output,"passed.txt"),"Tree catalogue, lane placement, dialog and asynchronous preview checks passed.");
                return 0;
            }catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
        if(args.Contains("--lane-light-selector-test")) {
            try {
                string runtime=Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required");
                string output=Argument(args,"--output")??throw new ArgumentException("--output required");
                Directory.CreateDirectory(output);
                LaneLightPlacementTests.Run(runtime);
                LaneLightCopyTests.Run(Path.Combine(output,"copies"),runtime);
                LaneLightDialogTests.Run(runtime,Path.Combine(output,"ui"));
                RoadPreviewOverrideTests.Run();
                File.WriteAllText(Path.Combine(output,"passed.txt"),"Lane light placement, copy, dialog and asynchronous preview checks passed.");
                return 0;
            }catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
        if (args.Contains("--road-native-preview-test")) {
            try { return RoadNativePreviewTests.Run(Argument(args,"--definition") ?? throw new ArgumentException("--definition required"), Argument(args,"--output") ?? throw new ArgumentException("--output required")); }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
        if (args.Contains("--definition-editor-launch-test")) {
            try { DefinitionEditorLaunchTests.Run(); return 0; }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
        if (args.Contains("--direct-definition-editor-test")) {
            try { return DirectDefinitionEditorTests.Run(Argument(args,"--runtime-root") ?? throw new ArgumentException("--runtime-root required"), Argument(args,"--output") ?? throw new ArgumentException("--output required")); }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
        if (args.Contains("--footpath-editor-test")) {
            try { return FootpathEditorTests.Run(Argument(args,"--runtime-root") ?? throw new ArgumentException("--runtime-root required"), Argument(args,"--output") ?? throw new ArgumentException("--output required"), Argument(args,"--decorated-definition")); }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
        if (args.Contains("--footpath-photo-smoke")) {
            try { return FootpathEditorTests.CaptureNativePhotos(Argument(args, "--viewer") ?? throw new ArgumentException("--viewer required"), Argument(args, "--runtime-root") ?? throw new ArgumentException("--runtime-root required"), Argument(args, "--output") ?? throw new ArgumentException("--output required"), Argument(args, "--game-root"), Argument(args, "--definition"), Argument(args, "--draft")); }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
        if (args.Contains("--road-editor-window-test")) {
            try { return RoadEditorWindowTests.Run(Argument(args,"--runtime-root") ?? throw new ArgumentException("--runtime-root required"), Argument(args,"--output") ?? throw new ArgumentException("--output required")); }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
        if (args.Contains("--current-editor-open-test")) {
            try { return CurrentEditorOpenTests.Run(Argument(args,"--runtime-root") ?? throw new ArgumentException("--runtime-root required"), Argument(args,"--output") ?? throw new ArgumentException("--output required")); }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
        if (args.Contains("--current-content-roundtrip-test")) {
            try { CurrentContentRoundTripTests.Run(Argument(args,"--output") ?? throw new ArgumentException("--output required"), Argument(args,"--runtime-root") ?? throw new ArgumentException("--runtime-root required")); return 0; }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
        if(args.Length==2 && args[0]=="--development-debugger-fixture") { File.WriteAllText(args[1]+".started", "started");var until=DateTime.UtcNow.AddMinutes(3);while(!File.Exists(args[1])&&DateTime.UtcNow<until)Thread.Sleep(50);return 0; }
        if(args.Contains("--construction-ui-test")) { try { return RoadConstructionUiTests.Run(Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required")); } catch(Exception e) {Console.Error.WriteLine(e);return 1;} }
        if(args.Contains("--current-content-test")) { try {
            string runtime=Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required");
            string output=Argument(args,"--output")??throw new ArgumentException("--output required");
            SurfaceMarkingCurrentTests.Run(Path.Combine(output,"surfaces-markings"),runtime);
            CurrentRoadContentTests.Run(runtime);
            return 0;
        } catch(Exception e) { Console.Error.WriteLine(e); return 1; } }
        if(args.Contains("--development-debugger-test")) {try{return DevelopmentDebuggerTests.Smoke(Argument(args,"--game-root")??throw new ArgumentException("--game-root required"),args.Contains("--gui")).GetAwaiter().GetResult();}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}}
        if(args.Contains("--editor-token-test")){try{AdvancedInfrastructureSettingsTests.Run();CoreSettingsTests.Run();EditorClassificationTests.Run();RailClassLibraryTests.Run(Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required"));return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
        if(args.Contains("--current-definition-save-test")){try{CurrentDefinitionSaveTests.Run(Argument(args,"--output")??throw new ArgumentException("--output required"),Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required"));return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
        if(args.Contains("--editor-roundtrip-test")){try{var runtime=Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required");RoadRoundTripAuditTests.Run(runtime);RoadContentEraTests.Run(Argument(args,"--output")??throw new ArgumentException("--output required"),runtime);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
        if(args.Contains("--electricity-content-ui-test")){try{return ElectricityContentUiTests.Run(Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required"));}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
        if(args.Contains("--electricity-content-test")){try{return ElectricityContentLibraryTests.Run(Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required"));}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
        if(args.Contains("--mod-config-page-test"))return ModConfigPageTests.Run(args);
        if(args.Contains("--component-config-menu-test"))return ComponentConfigMenusTests.Run(args);
        if(args.Contains("--installed-components-test"))return InstalledComponentsTests.Run(args);
        if(args.Contains("--core-general-settings-test"))return CoreGeneralSettingsTests.Run(args);
        if(args.Contains("--optional-component-settings-test"))return OptionalComponentSettingsTests.Run(args);
        if(args.Contains("--component-config-menu-ui-test"))return ComponentConfigMenuUiTests.Run(args);
        if(args.Contains("--screenshot-gallery-test"))return ScreenshotGalleryTests.Run(args);
        if(args.Contains("--content-copy-test")) {
            try { ContentCopyTests.Run(Argument(args,"--output")??throw new ArgumentException("--output required"),Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required"));return 0; }
            catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
        if(args.Contains("--bug-report-username-test")) return BugReportUsernameTests.Run(args);
        if(args.Contains("--ingame-bug-report-test")) { try { InGameBugReportTests.Run().GetAwaiter().GetResult(); string output = Argument(args,"--output") ?? throw new ArgumentException("--output required"); BugReportTests.Run(Path.Combine(output,"reports")).GetAwaiter().GetResult(); BugReportSnapshotTests.Run(Path.Combine(output,"snapshots")); if(Argument(args,"--native-client") is string nativeClient) InGameBugReportTests.RunNative(nativeClient,output).GetAwaiter().GetResult(); return 0; } catch(Exception e) { Console.Error.WriteLine(e); return 1; } }
        if(args.Contains("--road-model-viewer-live-test"))return RoadAssetModelViewerTests.RunLive(args);
        if(args.Contains("--road-content-ui-test"))return RoadContentUiTests.Run(args);
        if(args.Contains("--catalogue-model-import-test"))return CatalogueModelImportTests.Run(args);
        if(args.Contains("--road-content-test")){
            try{string output=Argument(args,"--output")??throw new ArgumentException("--output required");string runtime=Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required");
                RoadContentLibraryTests.Run(Path.Combine(output,"assets"),runtime);
                RoadMarkingLibraryTests.Run(Path.Combine(output,"markings"),runtime);
                RoadAssetModelViewerTests.Run(runtime);return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
        if (args.Contains("--surface-material-preview-test")) {
            try { SurfaceMaterialPreviewTests.Run(Argument(args,"--output")??throw new ArgumentException("--output required"),Argument(args,"--runtime-root")??"");return 0; }
            catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
        if (args.Contains("--surface-library-ui-test")) return SurfaceEditorUiTests.Run(args);
        if (args.Contains("--surface-library-test")) {
            try {
                SurfaceLibraryTests.Run(Argument(args,"--output")??throw new ArgumentException("--output required"),Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required"));
                return 0;
            }catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
        if (args.Contains("--branch-test")) return BranchTests.Run(args);
        if (args.Contains("--rail-upgrade-test")) return RailUpgradeTests.Run(args);
        if (args.Contains("--core-settings-test")) return CoreSettingsTests.RunUi(args);
        if (args.Contains("--advanced-settings-test")) return AdvancedInfrastructureSettingsTests.RunUi(args);
        if (args.Contains("--rail-class-ui-test")) return RailClassUiTests.Run(args);
        if (args.Contains("--catalogue-definition-read-test")) {
            try {
                string runtime = Argument(args,"--runtime-root") ?? throw new ArgumentException("--runtime-root required");
                DefinitionCatalogueReferenceTests.Run(runtime);
                RoadCatalogueReferenceTests.Run(runtime);
                return 0;
            } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
        if (args.Contains("--definition-catalogue-ui-test")) return InfrastructureDefinitionTests.RunFocusedUi(args);
        if (args.Contains("--self-test")) return SelfTests.Run(Argument(args, "--game-root"));
        if (args.Contains("--handoff-integration-test")) return HandoffIntegration.Run(args);
        if (args.Contains("--dll-mod-evidence")) return DllModsTests.RunEvidence(args);
        if (args.Contains("--test-definition-exports")) return DefinitionExportTests.Run(args);
        if (args.Contains("--test-definition-live-saves") || args.Contains("--test-road-live-saves")) return DefinitionSaveTests.Run(args);
        if (args.Contains("--road-layout-ui-test")) return RoadLayoutTests.RunFocusedUi(args);
        if (args.Contains("--validate-road-layouts")) return RoadLayoutTests.ValidateInstalled(Argument(args,"--runtime-root") ?? throw new ArgumentException("--runtime-root required"));
        if (args.Contains("--sync-version") || args.Contains("--sync-workshop"))
        {
            try
            {
                var root = InstallationPaths.ResolveDirectory(Argument(args,"--game-root") ?? throw new ArgumentException("--game-root is required"));
                var config = InjectorConfiguration.LoadOrCreate(Path.Combine(root,"WorldOverhaul"));
                var version = InjectorVersionFeed.Download(config.Settings,CancellationToken.None).GetAwaiter().GetResult();
                bool updated = config.SaveVersion(version);
                if (args.Contains("--sync-version"))
                {
                    Console.WriteLine($"Workshop release feed read. Backup feed setting {(updated ? "updated" : "unchanged")}.");
                    return 0;
                }
                config.SaveBranchRules(version);
                Console.WriteLine($"Workshop rules synchronized for {config.Settings.ReleaseBranch}. {config.Settings.RequiredWorkshopIds.Count} required items, {version.WorkshopRules.Incompatible.Count} incompatible items.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
        if (args.Contains("--steam-dlcs") || args.Contains("--steam-prepare-launcher") || args.Contains("--steam-inventory") || args.Contains("--steam-ensure-required") || args.Contains("--steam-prepare") || args.Contains("--steam-retire-branch"))
        {
            SessionLog? helperLog = null;
            try
            {
                var root = InstallationPaths.ResolveDirectory(Argument(args, "--game-root") ?? throw new ArgumentException("--game-root is required"));
                // Stream to the parent. A helper must never truncate or contend for its log file.
                helperLog = new SessionLog(Path.Combine(root,"WorldOverhaul"),line => Console.WriteLine("DIAGNOSTIC " + JsonSerializer.Serialize(line)));
                var result = helperLog.Run("steam.query",() =>
                {
                    if (args.Contains("--steam-dlcs")) return SteamInventory.QueryDlcs(root);
                    if (args.Contains("--steam-prepare-launcher"))
                    {
                        ulong id = BranchReleases.Id(Argument(args,"--launcher-workshop-id") ?? throw new ArgumentException("--launcher-workshop-id is required"));
                        return SteamInventory.EnsureRequired(root,prepare:true,launcherWorkshopId:id,refreshLauncher:args.Contains("--refresh-launcher"));
                    }
                    if (args.Contains("--steam-retire-branch")) return SteamInventory.EnsureRequired(root,retire:true);
                    if (args.Contains("--steam-prepare")) return SteamInventory.EnsureRequired(root,prepare:true,
                        currentComponents:Argument(args,"--current-components")?.Split(',').Select(BranchReleases.Id).ToHashSet());
                    if (args.Contains("--steam-ensure-required")) return SteamInventory.EnsureRequired(root);
                    return SteamInventory.Query(root);
                });
                Console.WriteLine(JsonSerializer.Serialize(result));
                return 0;
            }
            catch (Exception ex)
            {
                helperLog?.WriteException("ERROR Steam helper failed",ex);
                Console.Error.WriteLine(SessionLog.Sanitize(ex.ToString()));
                Console.WriteLine("ERROR " + JsonSerializer.Serialize(SteamFailure.FromException(ex)));
                return 1;
            }
            finally { helperLog?.Dispose(); }
        }
        if (args.Contains("--ui-smoke-test")) return SelfTests.RunUi(args);
        try
        {
            return BuildApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            ReportStartupFailure(ex);
            return 1;
        }
    }

    internal static void ReportStartupFailure(Exception ex)
    {
        SessionLog.Current?.WriteException("Fatal application exception", ex);
        Console.Error.WriteLine(ex.Message);
        if (OperatingSystem.IsWindows()) MessageBoxW(0, ex.Message + "\n\n" + (SessionLog.Current?.FilePath ?? "No session log was created. Start with --game-root and the installation path."), "World Overhaul — startup failed", 0x10);
    }

    internal static string? Argument(string[] args, string key)
    {
        int index = Array.IndexOf(args, key);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
    public static AppBuilder BuildApp() => AppBuilder.Configure<InjectorApp>().UsePlatformDetect().LogToTrace();
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int MessageBoxW(nint window, string text, string caption, uint type);
}

public sealed class InjectorApp : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        Styles.Add(new FluentTheme());
        Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            string[] args=desktop.Args??[];
            if(CatalogueEditorLaunch.Parse(args) is {} assetLaunch) {
                desktop.MainWindow = new MainWindow(assetLaunch);
            }else if(args.Contains("--new-bridge")) {
                string gameRoot=DefinitionEditorLaunch.NewGameRoot(args,"--new-bridge");
                string runtime=Configuration.Within(gameRoot,"WorldOverhaul");
                string root=Configuration.Within(runtime,"config/infrastructure");
                var catalogue=new RoadCatalogue(runtime);
                var picker=new NewBridgeDialog(catalogue){ShowInTaskbar=true,WindowStartupLocation=WindowStartupLocation.CenterScreen};
                var configuration=InjectorConfiguration.LoadOrCreate(runtime);
                UiAudience.SetCurrentMode(configuration.Settings.UiMode??LauncherMode.Player);
                picker.Opened+=async (_,_)=>{if(!await LauncherModePage.EnsureSelectionAsync(picker,configuration))picker.Close();};
                picker.OpenStandaloneEditor=selection=> {
                    var draft=BridgeCreation.New(root,catalogue,selection.Type,selection.Name);
                    var editor=new MainWindow(new DefinitionEditorLaunch(gameRoot,root,"road_bridges",draft.Source,draft));
                    desktop.MainWindow=editor;
                    try {editor.Show();}catch {desktop.MainWindow=picker;editor.Close();throw;}
                    picker.Close();
                };
                desktop.MainWindow=picker;
            }else {
                var editorLaunch=DefinitionEditorLaunch.Parse(args);
                desktop.MainWindow = editorLaunch!=null?new MainWindow(editorLaunch):new MainWindow(Program.Argument(args,"--game-root"),args.Contains("--launcher-only"));
            }
            Dispatcher.UIThread.UnhandledException += (_, e) =>
                SessionLog.Current?.WriteException("Unhandled UI exception", e.Exception);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
