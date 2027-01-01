using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Primitives;
using System.Diagnostics;
using System.Globalization;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow : Window
{
    private string gameRoot;
    private string RuntimeRoot => Path.Combine(gameRoot, "WorldOverhaul");
    private string ConfigRoot => Path.Combine(RuntimeRoot, "config");
    private SessionLog log;
    private readonly StackPanel nav = new() { Spacing = 3 };
    private readonly StackPanel page = new() { Spacing = 12, MaxWidth = 944, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock status = new() { Name = "PreparationStatus", Text = "Ready to validate installation", TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 3, MaxHeight = 64, MaxWidth = 420 };
    private readonly TextBlock pageFeedback = new()
    {
        Name = "PageActionFeedback", IsVisible = false, TextWrapping = TextWrapping.Wrap,
        Margin = new(16, 6), Foreground = Brush.Parse("#304E39")
    };
    private readonly TextBlock selection = new() { Classes = { "muted" }, MaxWidth = 440, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock statusbar = new() { Text = "DEVELOPMENT BUILD · INSTALLED FILES", Foreground = Brush.Parse("#BFC0B3"), FontSize = 10, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button resync = new() { Name="Resync", Content="Resync", Classes={ "launcherAction", "launcherOperation" }, Margin=new(10,0), VerticalAlignment=VerticalAlignment.Center };
    private ComboBox? releaseBranchChoice;
    private readonly Button play = new() { Content = "▶  PLAY", Classes = { "launcherAction", "play" }, MinWidth = 168 };
    private readonly Dictionary<string, Button> navButtons = [];
    private List<MenuEntry> menu = [];
    private readonly Dictionary<string,bool> menuOpenStates = new(StringComparer.Ordinal);
    private string currentPage = "home";
    private ScrollViewer pageScroll = null!;
    private SteamResult? inventory;
    private bool busy;
    private InjectorConfiguration injectorConfig = null!;
    private TextBox? logText;
    private Bitmap? sidebarLogo;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? operationCancellation;
    private readonly bool editorOnly;
    private bool editorOnlyCloseApproved;

    public MainWindow(string? root = null,bool launcherOnly=false) : this(root,null,launcherOnly) { }
    internal MainWindow(DefinitionEditorLaunch launch) : this(launch.GameRoot,launch,false) { }
    internal MainWindow(CatalogueEditorLaunch launch) : this(launch.GameRoot,null,false,launch) { }
    private MainWindow(string? root,DefinitionEditorLaunch? editorLaunch,bool launcherOnly,CatalogueEditorLaunch? assetLaunch=null)
    {
        editorOnly=editorLaunch!=null || assetLaunch!=null;
        gameRoot = InstallationPaths.ResolveDirectory(root ?? Configuration.DiscoverGameRoot());
        if(!editorOnly)InGameScreenshots.EnsureDirectory(gameRoot);
        log = new SessionLog(RuntimeRoot,fileName:assetLaunch!=null?"catalogue_editor.log":editorOnly?"definition_editor.log":"gui_injector.log"); ConnectLog();
#if DEBUG
        Title = "World Overhaul — Development Injector";
#else
        Title = "WorldOverhaul";
        statusbar.Text = "PRE-ALPHA · READY TO PREPARE";
#endif
        using (var iconStream = AssetLoader.Open(new Uri("avares://WorldOverhaul.Injector/world-overhaul-icon.ico")))
            Icon = new WindowIcon(iconStream);
        Width = 1200; Height = 900; CanResize = false; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if(editorOnly) {
            // Direct editor launches do not prepare/update the installation,
            // initialize Steam, or honor launcher auto-start flags.
            Name=assetLaunch!=null?"StandaloneCatalogueEditor":"StandaloneDefinitionEditor";CanResize=true;MinWidth=850;MinHeight=620;
            if(editorLaunch!=null)
                Title=(editorLaunch.Draft?.IsNew==true?(editorLaunch.Family=="road_bridges"?"Create road bridge — ":"Create road — "):"Edit definition — ")+editorLaunch.Source.Name;
            else Title="Edit asset — "+assetLaunch!.Asset;
            Background=Brush.Parse("#F0E9D8");
            injectorConfig=InjectorConfiguration.LoadOrCreate(RuntimeRoot);
            UiAudience.SetCurrentMode(injectorConfig.Settings.UiMode??LauncherMode.Player);
            Opened+=async (_,_)=>{
                if(!await LauncherModePage.EnsureSelectionAsync(this,injectorConfig)){editorOnlyCloseApproved=true;Close();return;}
                if(editorLaunch!=null)
                    await EditInfrastructure(editorLaunch.Root,editorLaunch.Family,editorLaunch.Source,editorLaunch.Draft);
                else {
                    try {
                        await CatalogueEditorTarget.Open(this,RuntimeRoot,assetLaunch!.Catalogue,assetLaunch.Asset);
                    } catch(Exception error) {
                        Program.ReportStartupFailure(error);
                        if(Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
                            desktop.Shutdown(1);
                    }
                }
                // Let the modal finish closing and release its owner before the
                // direct session shuts down the remaining top-level window.
                Dispatcher.UIThread.Post(()=>{if(IsVisible){editorOnlyCloseApproved=true;Close();}});
            };
            Closing+=(_,e)=>{
                if(editorOnlyCloseApproved)return;
                if(CloseActiveCatalogueWorkspace(e))return;
                if(savingDefinition){e.Cancel=true;return;}
                if(definitionDirty?.Invoke()==true){e.Cancel=true;_=ConfirmDefinitionLeave(Close);}
            };
            Closed+=(_,_)=>{leaveDefinitionEditor?.Invoke();lifetime.Cancel();log.Dispose();lifetime.Dispose();};
            return;
        }
        log.Run("configuration.load",LoadInjectorConfiguration); log.Run("navigation.load",LoadMenu);
        try { inventory = WorkshopCatalogue.ReadCache(RuntimeRoot); } catch (Exception ex) { log.WriteException("HANDLED Workshop cache unavailable; continuing without cached inventory",ex); }
        var shell = new Grid { Name = "LauncherShell", ColumnDefinitions = new("Auto,*") };shell.ColumnDefinitions[0].MinWidth=200;
        var sidebar = new Grid { RowDefinitions = new("Auto,*"), Margin = new(14,12,14,10) };
        using (var logoStream = AssetLoader.Open(new Uri("avares://WorldOverhaul.Injector/assets/worldoverhaullogo.png")))
            sidebarLogo = new Bitmap(logoStream);
        var logo = new Image { Name = "SidebarLogo", Source = sidebarLogo, Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 172, Height = 112, Margin = new(0,0,0,10) };
        Avalonia.Automation.AutomationProperties.SetName(logo,"World Overhaul");
        sidebar.Children.Add(logo);
        var navScroll = new ScrollViewer { Content = nav, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }; Grid.SetRow(navScroll,1); sidebar.Children.Add(navScroll);
        shell.Children.Add(new Border { Background = Brush.Parse("#272B28"), Child = sidebar });
        var main = new Grid { Name = "CreamContentArea", RowDefinitions = new("*,100") }; Grid.SetColumn(main,1); shell.Children.Add(main);
        main.Children.Add(pageScroll = new ScrollViewer { Name = "PageScroll", ClipToBounds = true,
            Content = new Border { Padding = new(28,24,28,40), Child = new StackPanel { Children = { pageFeedback, page } } },
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        var launch = new Grid { ColumnDefinitions = new("*,Auto,Auto"), Margin = new(28,7) };
        var launchInfo = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        launchInfo.Children.Add(status); launchInfo.Children.Add(selection); launch.Children.Add(launchInfo);
        Grid.SetColumn(resync,1); launch.Children.Add(resync); Grid.SetColumn(play,2); launch.Children.Add(play);
        resync.Click += async (_,_) => await SyncWorkshopRules();
        play.Click += async (_,_) => await PlayPreparedGame();
        var launchBorder = new Border { Name = "PreparationFooter", ClipToBounds = true, Background = Brush.Parse("#F8F3E8"), BorderBrush = Brush.Parse("#CEC4AD"), BorderThickness = new(0,1,0,0), Child = launch }; Grid.SetRow(launchBorder,1); main.Children.Add(launchBorder);
        UiAudience.SetMinimumMode(launchBorder, LauncherMode.Player);
        editorContentArea=main;editorPlayFooter=launchBorder;
        Content = shell; BuildNavigation(); Navigate("home"); UpdateSelection(); UpdatePlay();
        UiAudience.ModeChanged += KeepAccessiblePage;
        Opened += async (_,_) => {
            if(!await LauncherModePage.EnsureSelectionAsync(this,injectorConfig)){Close();return;}
            // Explicit editor/inspection launch: do not rewrite feed metadata,
            // prepare Workshop packages or honor automatic game launch. Resync
            // remains available when the user chooses to prepare the installation.
            if(launcherOnly){SetStatus("Launcher-only mode. Editors are available; use Resync to prepare the game.");return;}
            if (!SelfTests.SuppressRemoteFeeds) await PromptForBugReportUsernameAsync();
            if (!SelfTests.SuppressRemoteFeeds) await RunOperation(PrepareInstallation);
            // Startup only: failed preparation, declined updates and later Resync
            // never trigger an unexpected automatic launch.
            if (!SelfTests.SuppressRemoteFeeds && injectorConfig.Settings.AutoStart && installationReady
                && !monitoringGame && !launcherUpdateApplied && !lifetime.IsCancellationRequested)
                await PlayPreparedGame();
        };
        Closing += async (_,e) => {
            if(CloseActiveCatalogueWorkspace(e))return;
            if (!shell.IsEnabled) { e.Cancel = true; SetStatus("Wait for preparation to finish before closing."); return; }
            if (buildingEditor is { } editor && !editor.IsClosed && !buildingEditorCloseConfirmed) {
                e.Cancel = true;
                // A clean editor closes synchronously, so the second Close() is posted rather than
                // re-entered from inside this Closing handler.
                if (await editor.TryCloseAsync()) { buildingEditorCloseConfirmed = true; Dispatcher.UIThread.Post(Close); }
                return;
            }
            if(savingDefinition){e.Cancel=true;SetStatus("Wait for the definition save to finish before closing.");return;} if(definitionDirty?.Invoke()==true){e.Cancel=true;_=ConfirmDefinitionLeave(Close);return;} if (busy) { e.Cancel = true; SetStatus("Wait for the current operation to finish before closing."); return; }
            if (launcherUpdateApplied) return; // The updater verified the payload and owns the restart.
        };
        Closed += (_,_) => { UiAudience.ModeChanged -= KeepAccessiblePage; StopInGameReports(); leaveDefinitionEditor?.Invoke(); if (buildingEditor is { IsClosed: false } openEditor) openEditor.Close(); lifetime.Cancel(); DisposeWorkshopPreviews(); DisposeInfrastructureIcons(); sidebarLogo?.Dispose(); log.Dispose(); lifetime.Dispose(); };
    }

    private Task PlayPreparedGame() => RunOperation(() => StartPreparedGame(() => {
        // Launch flags may be edited while the launcher is open. Keep prepared
        // branch/package settings intact, but use the current debugger opt-in.
        var launchSettings = InjectorConfiguration.Parse(File.ReadAllText(injectorConfig.FilePath));
        return GameLaunch.Start(gameRoot, SetStatus,ObserveGame,lifetime.Token,StartInGameReports,launchSettings.LaunchDebug,launchSettings.DebuggerStartup);
    }));

    private async Task StartPreparedGame(Func<Task<int>> start)
    {
        if (!installationReady) throw new IOException("Check and repair the installation before playing.");
        BranchReleases.VerifyInstalled(RuntimeRoot,injectorConfig.Settings);
        int pid = await start();
        statusbar.Text = $"GAME PID {pid} · LOADER MAPPED";
    }

    private void ConnectLog() => log.Changed += () => Dispatcher.UIThread.Post(() => { if (logText != null) logText.Text = log.Text; });
    private static TextBlock Text(string value, bool muted = false) { var t = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, MaxWidth = 904, HorizontalAlignment = HorizontalAlignment.Stretch }; if (muted) t.Classes.Add("muted"); return t; }
    private static Border Panel(Control child) => new() { Classes = { "panel" }, Child = child };
    private static Button ActionButton(string label, Action action) { var b = new Button { Content = label }; b.Click += (_,_) => action(); return b; }
    private static Button AsyncButton(string label, Func<Task> action) { var b = new Button { Content = label }; b.Click += async (_,_) => await action(); return b; }
    private static Button StyleLauncherAction(Button button, string? role = null)
    {
        button.Classes.Add("launcherAction");
        if (role != null) button.Classes.Add(role);
        return button;
    }
    private readonly ProgressLogThrottle progressLog = new();
    private void SetStatus(string message) { if (progressLog.ShouldLog(message)) log.Write(message); Dispatcher.UIThread.Post(() => DisplayStatus(message)); }
    private void DisplayStatus(string message)
    {
        status.Text = message;
        if (editorPlayFooter is { IsVisible: false })
        {
            pageFeedback.Text = message;
            pageFeedback.IsVisible = !string.IsNullOrWhiteSpace(message);
        }
    }
    private void UpdateSelection() { selection.Text = Path.GetFileName(gameRoot) + " · Selected game installation"; selection.SetValue(ToolTip.TipProperty, gameRoot); }
    internal async Task WithPreparationInputLocked(Func<Task> prepare)
    {
        // The shell owns sidebar, page and footer input. Each modal has its
        // own root and can still accept the decision preparation is awaiting.
        var shell = (Control)Content!;
        bool wasEnabled = shell.IsEnabled;
        shell.IsEnabled = false;
        try
        {
            FocusManager?.ClearFocus();
            await prepare();
        }
        finally { shell.IsEnabled = wasEnabled; }
    }

    private async Task RunOperation(Func<Task> operation, [System.Runtime.CompilerServices.CallerMemberName] string action = "")
    {
        if (busy) { log.Write($"HANDLED Operation ignored while busy: action={action}; page={currentPage}"); return; }
        if (Volatile.Read(ref dllModOperation) != 0)
        {
            log.Write($"HANDLED Operation ignored while a DLL change is pending: action={action}; page={currentPage}");
            SetStatus("Finish the DLL change before starting preparation or launch.");
            return;
        }
        busy = true; UpdatePlay();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        operationCancellation = cancellation;
        bool closeAfterError = false;
        try { await log.RunAsync("operation." + action,operation); }
        catch (SteamOperationException ex) when (ex.RequiresSteamLogin)
        {
            InvalidatePreparation(); log.WriteException("ERROR Steam connection failed; showing login dialog and closing after acknowledgement",ex);
            closeAfterError = true;
            await ShowSteamConnectionError();
        }
        catch (Exception ex) { InvalidatePreparation(); log.WriteException($"ERROR Operation failed: action={action}; page={currentPage}; Play disabled; retry available", ex); DisplayStatus(ex.Message); statusbar.Text = "OPERATION FAILED · SEE DIAGNOSTICS · RETRY PREPARATION"; }
        finally
        {
            operationCancellation = null; busy = false; UpdatePlay();
            if ((currentPage is ThirdPartyDlls.PageId or OtherComponentsRoute) && !closeAfterError && !pendingUpdateRestart)
            {
                string? feedback = pageFeedback.IsVisible ? pageFeedback.Text : null;
                BuildNavigation();
                if (feedback != null) DisplayStatus(feedback);
            }
            if (pendingUpdateRestart) { pendingUpdateRestart = false; Dispatcher.UIThread.Post(Close); }
        }
        if (closeAfterError) Close();
    }
    private Task ShowSteamConnectionError()
    {
        var dialog = new Window { Name = "SteamConnectionError", Title = "World Overhaul — Steam unavailable",
            Width = 430, Height = 160, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var content = new StackPanel { Margin = new(24), Spacing = 20 };
        content.Children.Add(new TextBlock { Text = SteamFailure.StartSteam, TextWrapping = TextWrapping.Wrap });
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        bool acknowledged = false;
        ok.Click += (_,_) => { acknowledged = true; dialog.Close(); };
        dialog.Closing += (_,e) => { if (!acknowledged) e.Cancel = true; };
        content.Children.Add(ok); dialog.Content = content;
        return dialog.ShowDialog(this);
    }
    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception ex) { log.WriteException($"HANDLED Action failed: page={currentPage}; action={action.Method.Name}; preparationBusy={busy}; installationReady={installationReady}; affected control/page left unavailable", ex); DisplayStatus(ex.Message); }
    }
    private void LoadMenu()
    {
        var path = InjectorConfiguration.FileInRuntimeRoot(RuntimeRoot,"navigation.ini");
        if (!File.Exists(path)) Configuration.SaveAtomic(path, Configuration.DefaultMenuText);
        try { menu = Configuration.ReadMenu(File.ReadAllText(path)); }
        catch (Exception ex) { log.WriteException($"HANDLED Invalid navigation: path={path}; using built-in catalogue without overwriting file", ex); menu = Configuration.DefaultMenu.ToList(); }
        // Older navigation files predate Get help and use the previous report label.
        foreach (var support in Configuration.SupportPages) {
            int index = menu.FindIndex(x => x.Id == support.Id);
            if (index < 0) menu.Add(support);
            else if (support.Id is "get_help" or "bugreport") menu[index] = menu[index] with { Label = support.Label };
        }
        foreach (var groupPage in new[] { new MenuEntry(OtherComponentsRoute, "root", "Other components"),
            new MenuEntry(ThirdPartyDlls.PageId, "root", ThirdPartyDlls.PageLabel) }) {
            int index = menu.FindIndex(x => x.Id == groupPage.Id);
            if (index < 0) menu.Add(groupPage);
            else menu[index] = groupPage;
        }
    }
    private void BuildNavigation()
    {
        var previouslySelected = componentConfigRoutes.FirstOrDefault(c => c.Route == currentPage);
        EnsureInfrastructureMenu(); EnsureCoreMenu();
        RefreshComponentConfigMenus();
        foreach(var route in new[]{new MenuEntry("core_general","core","General settings"),
            new MenuEntry("infra_rendering","infrastructure","Rendering"),
            new MenuEntry("infra_route_debug","infrastructure","Road debug overlay")})
            if(!menu.Any(entry=>entry.Id==route.Id))menu.Add(route);
        nav.Children.Clear(); navButtons.Clear();
        foreach (var item in new[] { new MenuEntry("screenshots", "root", "Screenshots"), new MenuEntry("create_content", "root", "Create content"), new MenuEntry("share_content", "root", "Share content"), new MenuEntry("building_editor", "root", "Building editor") })
            if (!menu.Any(x => x.Id == item.Id)) menu.Add(item);
        void AddButton(StackPanel target, string id, string? label = null, LauncherMode? audience = null, string? subtitle = null, bool active = false)
        {
            var entry = menu.FirstOrDefault(x => x.Id == id);
            if (entry == null) return;
            var button = new Button { Name = "Navigation_" + id, Content = label ?? entry.Label, Classes = { "nav" }, Padding = new(9,4), MinHeight = 32, FontSize = 14 };
            bool comingSoon = id is "building_editor" or "share_content";
            if (comingSoon) subtitle = "Coming soon";
            if (subtitle != null) SetNavigationSubtitle(button, id, label ?? entry.Label, subtitle, active);
            if(comingSoon) {
                button.IsEnabled=false;button.Classes.Add("unavailable");
                button.Background=Brush.Parse("#41494D");button.BorderBrush=Brush.Parse("#899497");
                ToolTip.SetTip(button,id=="share_content"?"Content sharing is not available yet.":"The building editor is not available yet.");
            }
            if (audience is { } level) UiAudience.SetMinimumMode(button, level);
            button.Click += (_,_) => Navigate(id);
            target.Children.Add(button); navButtons.Add(id, button);
        }
        StackPanel AddGroup(string heading, string firstId, LauncherMode? audience)
        {
            var items = new StackPanel { Spacing = 4 };
            items.Children.Add(new TextBlock { Text = heading.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeight.Bold,
                Foreground = Brush.Parse("#D8BB80"), Margin = new(2,0,0,2) });
            var border = new Border { Name = "NavigationGroup_" + firstId, Child = items, Padding = new(8), Margin = new(0,7,0,0),
                Background = Brush.Parse("#202521"), BorderBrush = Brush.Parse("#535A4C"), BorderThickness = new(1), CornerRadius = new(4) };
            if (audience is { } level) UiAudience.SetMinimumMode(border, level);
            nav.Children.Add(border);
            return items;
        }
        void PlayerGroup(string heading, params (string Id, string Label)[] entries)
        {
            if (entries.Length == 0) return;
            var items = AddGroup(heading, entries[0].Id, LauncherMode.Player);
            foreach (var entry in entries) AddButton(items, entry.Id, entry.Label);
        }
        AddButton(nav, "home", audience: LauncherMode.Player);
        var group = AddGroup("Components", "components", LauncherMode.Player);
        foreach (var component in componentConfigRoutes.Where(c => !c.IsOther).OrderBy(c => InstalledComponents.Priority(c.Id)))
            AddButton(group, component.Route, component.Label, subtitle:component.Status, active:component.Enabled);
        var catalogueIds = SidebarComponentIds;
        int otherEnabled = OtherComponents.Count(c => c.Enabled);
        AddButton(group, OtherComponentsRoute, "Other", subtitle:catalogueIds.Count > 0
            ? $"{otherEnabled} of {OtherComponents.Count()} enabled" : "Catalogue unavailable", active:otherEnabled > 0);
        int? enabled = catalogueIds.Count > 0 ? ThirdPartyDlls.CountEnabled(RuntimeRoot, catalogueIds) : null;
        AddButton(group, ThirdPartyDlls.PageId);
        SetDllNavigationCount(catalogueIds.Count > 0, enabled);
        var content = AddGroup("Content", "workshop", null);
        AddButton(content, "workshop", "Workshop mods", LauncherMode.Player);
        AddButton(content, "edit_definitions", audience: LauncherMode.ContentEditor);
        var creatorLinks = new StackPanel { Spacing = 4 };
        AddButton(creatorLinks, "create_content", "Create content");
        AddButton(creatorLinks, "share_content", "Share content");
        var creatorGroup = new Border { Name = "NavigationCreatorContent", Child = creatorLinks, Padding = new(2), CornerRadius = new(4) };
        UiAudience.SetMinimumMode(creatorGroup, LauncherMode.ContentCreator);
        content.Children.Add(creatorGroup);
        AddButton(content, "building_editor", "Building editor");
        PlayerGroup("Settings & support", Configuration.SupportPages.Select(entry => (entry.Id, entry.Label)).ToArray());
        // Keep custom top-level routes reachable without mixing them into the requested groups.
        var others = menu.Where(x => x.Parent == "root" && x.Id != "screenshots" && !x.Id.StartsWith(ComponentConfigPrefix,StringComparison.Ordinal)
            && InstalledComponents.KnownKind(x.Id) == null
            && !navButtons.ContainsKey(x.Id)).Select(x => (x.Id, x.Label)).ToArray();
        PlayerGroup("Other", others);
        MarkSelection(); RefreshInfrastructureCounts();
        if ((currentPage is ThirdPartyDlls.PageId or OtherComponentsRoute) && !busy) Navigate(currentPage);
        else if (previouslySelected != null) {
            var selected = componentConfigRoutes.FirstOrDefault(c => c.Route == currentPage);
            if (selected == null) Navigate(previouslySelected.IsOther ? OtherComponentsRoute : "home");
            else if (selected.Registered != previouslySelected.Registered) Navigate(currentPage);
        } else if (currentPage.StartsWith(ComponentConfigPrefix,StringComparison.Ordinal) && !menu.Any(entry => entry.Id == currentPage)) {
            Navigate("home");
        }
    }

    private static void SetNavigationSubtitle(Button button, string id, string title, string subtitle, bool active)
    {
        button.Content = new StackPanel { Spacing = 0, Children = {
            new TextBlock { Text=title, Foreground=Brushes.White },
            new TextBlock { Name="NavigationStatus_" + id, Text=subtitle, FontSize=11, FontWeight=FontWeight.SemiBold,
                Foreground=Brush.Parse(active ? "#B7DAAC" : "#FFE1A0") }
        } };
        Avalonia.Automation.AutomationProperties.SetName(button,title + ", " + subtitle);
    }

    private void SetDllNavigationCount(bool catalogueAvailable, int? enabled)
    {
        string subtitle = enabled.HasValue ? $"{enabled.Value} enabled" :
            catalogueAvailable ? "Registry unavailable" : "Catalogue unavailable";
        SetNavigationSubtitle(navButtons[ThirdPartyDlls.PageId], ThirdPartyDlls.PageId, ThirdPartyDlls.PageLabel, subtitle, enabled > 0);
    }

    private void MarkSelection()
    {
        string selected = assetFromCreateContent ? "create_content" : currentPage;
        if (menu.Any(entry => entry.Id == selected && entry.Parent == "edit_definitions"))
            selected = "edit_definitions";
        foreach (var pair in navButtons)
            pair.Value.Classes.Set("selected", pair.Key == selected ||
                (pair.Key == "infrastructure" && selected.StartsWith("infra_", StringComparison.Ordinal)) ||
                (pair.Key == "core" && selected.StartsWith("core_", StringComparison.Ordinal)) ||
                (selected.StartsWith(ComponentConfigPrefix, StringComparison.Ordinal) && menu.Any(x => x.Id == selected && x.Parent == pair.Key)));
    }
    private void SetPageContentLayout(bool fullWidth)
    {
        page.MaxWidth=fullWidth?double.PositiveInfinity:944;
        if(pageScroll.Content is Border pageInset)pageInset.Padding=fullWidth?new Thickness(0):new Thickness(28,24,28,40);
    }
    internal void Navigate(string id)
    {
        if(id=="core_general")id="core";
        string destination = AccessibleRoute(id);
        if (destination != id && destination == currentPage) return;
        id = destination;
        if(definitionDirty?.Invoke()==true){_=ConfirmDefinitionLeave(()=>Navigate(id));return;}
        log.Write($"Navigation: page={id}; preparationBusy={busy}; installationReady={installationReady}");
        var leaveEditor=leaveDefinitionEditor;leaveDefinitionEditor=null;leaveEditor?.Invoke();
        assetFromCreateContent = id.StartsWith("infra_asset_", StringComparison.Ordinal) &&
            (currentPage == "create_content" || assetFromCreateContent);
        currentPage = id; EditorFooter(false); pageFeedback.IsVisible = false;
        logText = null; MarkSelection(); RefreshInfrastructureCounts(); page.Children.Clear(); DisposeWorkshopPreviews(); DisposeInfrastructureIcons();
        var entry = menu.Single(x => x.Id == id);
        var missingComponent = componentConfigRoutes.FirstOrDefault(c => c.Route == id && !c.Registered);
        var editorGroup = InfrastructureDefinitions.EditorGroups.FirstOrDefault(group => "infra_edit_"+group.Id==id);
        bool directFamily = InfrastructureDefinitions.Families.Any(family => "infra_"+family.Id==id);
        // These pages provide their own headings and insets.
        bool fullWidthPage = missingComponent == null && (id is "core" or "infrastructure" or "infra_traffic" or "infra_route_debug" or "infra_definitions" || editorGroup!=null || directFamily);
        SetPageContentLayout(fullWidthPage);
        if (entry.Parent != "root" && !id.StartsWith("infra_") && !id.StartsWith("core_")) page.Children.Add(Text(menu.First(x => x.Id == entry.Parent).Label, true));
        if (missingComponent == null && id != "home" && id != "screenshots" && !fullWidthPage && !id.StartsWith(ComponentConfigPrefix, StringComparison.Ordinal)) page.Children.Add(new TextBlock { Text = entry.Label, Classes = { "heading" } });
        Guard(() =>
        {
            if (missingComponent != null) { MissingComponentPage(missingComponent); return; }
            switch (id)
            {
                case "home": Home(); break;
                case "workshop": Workshop(); break;
                case "building_editor": page.Children.Add(Text("Coming soon — the building editor is not available yet.")); break;
                case "edit_definitions": EditDefinitionsOverview(); break;
                case "create_content": CreateContentOverview(); break;
                case OtherComponentsRoute: OtherComponentsPage(); break;
                case "dll_mods": DllMods(); break;
                case "core": CoreOverview(); break;
                case "core_phases": CoreDefinitions(true); break;
                case "core_skills": CoreDefinitions(false); break;
                case "infra_rendering": RenderingSettings(); break;
                case "infra_route_debug": RouteDebugSettings(); break;
                case "infrastructure": InfrastructureOverview();break;
                case "infra_definitions":
                    InfrastructureCataloguePage(id,entry.Label,InfrastructureDefinitions.Families.Select(family=>family.Id).ToArray(),()=>Navigate("infrastructure"));
                    break;
                case "infra_traffic": TrafficSettings(); break;
                case "infra_rail_classes": RailClassOverview(); break;
                case "infra_tools": ToolSettings(); break;
                case "settings": Settings(); break;
                case "get_help": break;
                case "screenshots":
                    var gallery=new ScreenshotGallery(this,gameRoot);
                    leaveDefinitionEditor=gallery.Dispose;
                    page.Children.Add(gallery);
                    break;
                case "bugreport": BugReport(); break;
                case "diagnostics": Diagnostics(); break;
                default:
                    if (id.StartsWith(ComponentConfigPrefix, StringComparison.Ordinal)) { ComponentConfigPage(entry); break; }
                    var assetEditor=infrastructureAssetEditors.FirstOrDefault(editor=>editor.Route==id);
                    if(assetEditor!=null){if(assetEditor.Open is {} openAsset)openAsset();else page.Children.Add(Text("Coming soon — the asset editor for "+assetEditor.Label+" is not available yet."));break;}
                    if (editorGroup != null) {
                        InfrastructureCataloguePage(id, editorGroup.Label, editorGroup.Families,
                            () => ReturnToOverviewCard(entry.Parent, "OpenContentEditors_" + editorGroup.Id));
                        break;
                    }
                    if(directFamily){InfrastructurePage(id[6..]);break;}
                    foreach (var child in menu.Where(x => x.Parent == id)) {
                        var link = Panel(ActionButton(child.Label + "  →", () => Navigate(child.Id)));
                        UiAudience.SetMinimumMode(link, RouteMinimumMode(child));
                        page.Children.Add(link);
                    }
                    if (entry.ConfigFolder.Length > 0) ConfigurationFiles(entry.ConfigFolder, entry.Parent == "root" ? "home" : entry.Parent);

                    break;
            }
        });
        pageScroll.Offset=default;
        Dispatcher.UIThread.Post(()=>pageScroll.Offset=default,DispatcherPriority.Loaded);
    }
    private void Home()
    {
        var hero = new Grid { Height = 150, ClipToBounds = true };
        // Retain the original image framing and show its lower 150 pixels.
        try { hero.Children.Add(new Image { Source = new Bitmap(AssetLoader.Open(new Uri("avares://WorldOverhaul.Injector/Resources/hero.jpg"))), Height = 245, VerticalAlignment = VerticalAlignment.Bottom, Stretch = Stretch.UniformToFill }); }
        catch (Exception ex) { log.Write("Home artwork unavailable: " + ex.Message); }
        hero.Children.Add(new Border { Background = new LinearGradientBrush { StartPoint = new(0,0,RelativeUnit.Relative), EndPoint = new(1,0,RelativeUnit.Relative), GradientStops = [new GradientStop(Color.Parse("#E620241E"),0),new GradientStop(Color.Parse("#3320241E"),1)] } });
        var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new(25,12,25,25), MaxWidth = 360, HorizontalAlignment = HorizontalAlignment.Left, Spacing = 12 };
        copy.Children.Add(new TextBlock { Text = "YOUR REPUBLIC. EXPANDED.", FontSize = 11, Foreground = Brush.Parse("#F0DAB3") });
        copy.Children.Add(new TextBlock { Text = "A bigger republic.\nBuilt your way.", FontFamily = new("Georgia"), FontSize = 32, Foreground = Brush.Parse("#FFF2D4") });
        hero.Children.Add(copy); page.Children.Add(hero);
        HomeNews();
    }
    private void ConfigurationFiles(string relative, string returnPage, bool recursive = true, bool injectorFiles = false)
    {
        string folder = injectorFiles ? RuntimeRoot : Configuration.Within(ConfigRoot, relative);
        page.Children.Add(SettingsBackButton(returnPage));
        page.Children.Add(Text(injectorFiles ? "Launcher configuration · changes save automatically" : "Installed configuration · changes save automatically and apply after a game restart",true));
        page.Children.Add(Text(folder,true));
        if (!Directory.Exists(folder)) { page.Children.Add(Text("This configuration folder has not been created by the component yet.")); return; }
        // Enumerate definitions without following junctions or loading meshes/textures.
        var files = injectorFiles
            ? new[] { InjectorConfiguration.SettingsRelativePath, "navigation.ini" }.Select(f => Configuration.Within(RuntimeRoot,f)).Where(File.Exists).ToArray()
            : Directory.EnumerateFiles(folder,"*.ini",new EnumerationOptions { RecurseSubdirectories = recursive, AttributesToSkip = FileAttributes.ReparsePoint, MatchCasing = MatchCasing.CaseInsensitive }).OrderBy(x => x).ToArray();
        var choice = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = files.Select(f => Path.GetRelativePath(folder,f)).ToArray(), PlaceholderText = "Choose a configuration file" };
        var editor = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new("Consolas"), FontSize = 12, Height = 230, IsReadOnly = true };
        var error = new TextBlock { Foreground = Brushes.DarkRed, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        string? selected = null, original = null;
        bool loadingFile = false;
        byte[] baseline = [], preamble = [];
        System.Text.Encoding encoding = new System.Text.UTF8Encoding(false, true);
        var autosave = new SettingsAutosave(() =>
        {
            string contents = editor.Text ?? "";
            if (selected == null || contents == original) return true;
            try
            {
                if (busy || Volatile.Read(ref dllModOperation) != 0) throw new IOException("Wait for preparation or the DLL change to finish before changing configuration.");
                using var lease = RequiredPreparation.Acquire(RuntimeRoot);
                if (Configuration.Within(folder, Path.GetRelativePath(folder, selected)) != selected)
                    throw new IOException("The settings path changed. Reopen this page.");
                if (encoding.GetByteCount(contents) + preamble.Length > 1024 * 1024)
                    throw new IOException("File exceeds the editor's 1 MiB limit.");
                bool ownConfiguration = string.Equals(selected, injectorConfig.FilePath, StringComparison.OrdinalIgnoreCase);
                if (ownConfiguration) InjectorConfiguration.Parse(contents);
                if (injectorFiles && !ownConfiguration) Configuration.ReadMenu(contents);
                if (!File.ReadAllBytes(selected).AsSpan().SequenceEqual(baseline))
                    throw new IOException("This file changed outside the injector. Reopen this page before changing it.");
                byte[] updated = [.. preamble, .. encoding.GetBytes(contents)];
                Configuration.SaveAtomicBytes(selected, updated);
                baseline = updated;
                original = contents;
                error.IsVisible = false;
                if (ownConfiguration) LoadInjectorConfiguration();
                if (injectorFiles) { LoadMenu(); BuildNavigation(); }
                InvalidatePreparation();
                SetStatus("Configuration saved.");
                return true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                error.Text = ex.Message; error.IsVisible = true;
                log.WriteException("Configuration autosave failed", ex);
                return false;
            }
        });
        TrackSettingsAutosave(autosave);
        EditorFooter(true);
        editor.TextChanged += (_, _) => { if (!loadingFile) autosave.Schedule(); };
        int loadedIndex = -1;
        choice.SelectionChanged += (_, _) =>
        {
            if (loadingFile || choice.SelectedIndex < 0) return;
            loadingFile = true;
            try
            {
                if (!autosave.Flush()) { choice.SelectedIndex = loadedIndex; return; }
                string path = Configuration.Within(folder, Path.GetRelativePath(folder, files[choice.SelectedIndex]));
                if (new FileInfo(path).Length > 1024 * 1024) throw new IOException("File exceeds the editor's 1 MiB limit.");
                byte[] bytes = File.ReadAllBytes(path);
                using var reader = new StreamReader(new MemoryStream(bytes), new System.Text.UTF8Encoding(false, true));
                string contents = reader.ReadToEnd();
                encoding = reader.CurrentEncoding;
                preamble = encoding.GetPreamble();
                if (!bytes.AsSpan().StartsWith(preamble)) preamble = [];
                selected = path; original = contents; baseline = bytes; loadedIndex = choice.SelectedIndex;
                editor.Text = contents; editor.IsReadOnly = false; error.IsVisible = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                choice.SelectedIndex = loadedIndex;
                error.Text = ex.Message; error.IsVisible = true;
            }
            finally { loadingFile = false; }
        };
        page.Children.Add(choice); page.Children.Add(editor); page.Children.Add(error);
        page.Children.Add(Text("Advanced text editor. The owning component validates its configuration on the next game launch.",true));
    }
    private void WorkshopWipSetting()
    {
        string configPath = Configuration.Within(ConfigRoot,"workshopmanager/workshop_manager.ini");
        string? original = File.Exists(configPath) ? File.ReadAllText(configPath) : null;
        var policy = Configuration.ReadWorkshop(original ?? "");
        var enabled = policy.Ids; var requiredPolicy = policy.RequiredContentIds;
        bool filterEnabled = policy.Enabled, loadWip = policy.LoadWorkshopWip;
        var wip = new CheckBox { Content = "Load local Workshop WIP items", IsChecked = loadWip };
        Avalonia.Automation.AutomationProperties.SetName(wip,"Load local Workshop WIP items");
        wip.IsCheckedChanged += (_,_) =>
        {
            bool next = wip.IsChecked == true; if (next == loadWip) return;
            try
            {
                if (busy) throw new IOException("Wait for preparation to finish before changing WIP loading.");
                Configuration.Within(ConfigRoot,"workshopmanager/workshop_manager.ini");
                if (original == null && File.Exists(configPath)) throw new IOException("Workshop configuration was created externally. Refresh before saving.");
                string text = WorkshopCatalogue.SerializeWhitelist(filterEnabled,enabled,next,requiredPolicy);
                Configuration.SaveAtomic(configPath,text,original); original = text; loadWip = next;
                SetStatus("Local Workshop WIP loading " + (next ? "allowed" : "blocked") + ". Saved for the next game launch.");
            }
            catch (Exception ex) { wip.IsChecked = loadWip; log.WriteException("WIP policy save failed",ex); DisplayStatus(ex.Message); }
        };
        page.Children.Add(wip);
    }
    private void Settings()
    {
        page.Children.Add(SettingsBackButton("home"));
        LauncherModeSetting();
        BranchSetting();
        Guard(DllSupportSetting);
        Guard(WorkshopWipSetting);
        Guard(EditorBuildingsSetting);
        page.Children.Add(InstalledDllVersions.View(RuntimeRoot));
        page.Children.Add(StyleLauncherAction(AsyncButton("Check and repair installation",SyncWorkshopRules), "launcherOperation"));
        page.Children.Add(Text("Checks required downloads and repairs installed files. Preserves your customizable definitions.",true));
        page.Children.Add(StyleLauncherAction(AsyncButton("Reset definitions to defaults",ConfirmResetDefinitions), "launcherDanger"));
        page.Children.Add(Text("Replaces edited definitions with the supplied defaults. The game must be closed.",true));
        page.Children.Add(Text("Selected game installation",true));
        page.Children.Add(Text(gameRoot,true));
        const string installationMenu = "SettingsChangeInstallation";
        var change = new StackPanel { Spacing = 12, IsVisible = SettingsSectionOpen(installationMenu, false) };
        page.Children.Add(StyleLauncherAction(ActionButton("Change installation…",() =>
        {
            change.IsVisible = !change.IsVisible;
            SaveSettingsSection(installationMenu, change.IsVisible);
        })));
        page.Children.Add(change);
        var input = new TextBox { Text = gameRoot }; change.Children.Add(input);
        change.Children.Add(StyleLauncherAction(ActionButton("Use this installation", () => Guard(() =>
        {
            if (busy) throw new IOException("Wait for the current operation before changing installation.");
            if (Volatile.Read(ref dllModOperation) != 0) throw new IOException("Finish the DLL change before changing installation.");
            if (monitoringGame) throw new IOException("Close the monitored game and dismiss any crash prompt before changing installation.");
            string next = InstallationPaths.ResolveDirectory(input.Text ?? ""); GameLaunch.VerifyPe64(Configuration.Within(next,"SOVIET64.exe"));
            var nextConfiguration = InjectorConfiguration.LoadOrCreate(Path.Combine(next,"WorldOverhaul"));
            var nextLog = new SessionLog(Path.Combine(next,"WorldOverhaul")); log.Dispose(); log = nextLog; gameRoot = next; inventory = null; workshopRefreshed = false;
            bugUsername = null; bugDescription = ""; bugScreenshots.Clear(); bugCategories.Clear(); bugIncludeLogs = true; bugResult = "";
            injectorConfig = nextConfiguration;
            InGameScreenshots.EnsureDirectory(gameRoot);
            InvalidatePreparation();
            ConnectLog(); ApplyInjectorSettings(); LoadMenu(); BuildNavigation(); UpdateSelection(); SetStatus("Selected installation changed: " + gameRoot); Navigate("settings");
        })), "launcherSave"));
    }
    private async Task ConfirmResetDefinitions()
    {
        if (busy || monitoringGame) { SetStatus("Finish preparation and close the game before resetting definitions."); return; }
        var dialog = new Window { Name = "ResetDefinitionsDialog", Title = "Reset definitions to defaults?", Width = 460, Height = 200,
            CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var content = new StackPanel { Margin = new Thickness(24), Spacing = 18 };
        content.Children.Add(Text("This replaces locally edited definitions with the Workshop package defaults. Your edits will be lost."));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Right };
        bool confirmed = false;
        buttons.Children.Add(StyleLauncherAction(ActionButton("Cancel",dialog.Close)));
        buttons.Children.Add(StyleLauncherAction(ActionButton("Reset definitions",() => { confirmed = true; dialog.Close(); }), "confirmDangerAction"));
        content.Children.Add(buttons); dialog.Content = content;
        await dialog.ShowDialog(this);
        if (confirmed) await RunOperation(() => PrepareInstallation(overwriteCopyOnly: true));
    }
    private void LoadInjectorConfiguration()
    {
        var next = InjectorConfiguration.LoadOrCreate(RuntimeRoot);
        injectorConfig = next; InvalidatePreparation(); ApplyInjectorSettings();
    }
    private void ApplyInjectorSettings()
    {
        UiAudience.SetCurrentMode(injectorConfig.Settings.UiMode??LauncherMode.Player);
        log.Write("Injector configuration loaded: " + injectorConfig.FilePath);
    }
    private void Diagnostics()
    {
        page.Children.Add(Text("Selected installation: " + gameRoot,true));
        page.Children.Add(Text("Launcher configuration: " + injectorConfig.FilePath,true));
        page.Children.Add(Text("Environment: " + System.Runtime.InteropServices.RuntimeInformation.OSDescription,true));
        page.Children.Add(StyleLauncherAction(ActionButton("Reload launcher configuration", () => Guard(() => {
            if (busy || monitoringGame) throw new IOException("Finish preparation and close the game before reloading configuration.");
            if (Volatile.Read(ref dllModOperation) != 0) throw new IOException("Finish the DLL change before reloading configuration.");
            LoadInjectorConfiguration(); LoadMenu(); BuildNavigation();
            if (!menu.Any(x => x.Id == currentPage)) currentPage = "home";
            Navigate("diagnostics"); SetStatus("Launcher configuration reloaded. Check and repair the installation before playing.");
        })), "launcherOperation"));
        page.Children.Add(Text(log.FilePath,true));
        logText = new TextBox { Text = log.Text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = new("Consolas"), FontSize = 12, Height = 310 };
        page.Children.Add(logText);
        page.Children.Add(StyleLauncherAction(ActionButton("Open log folder", () => Guard(() => OpenExisting(Path.GetDirectoryName(log.FilePath)!)))));
        page.Children.Add(Text("Loader mapping is reported separately from runtime readiness. Consult the Loader's own logs for component initialization; this injector has no readiness handshake yet.",true));
    }
    private static void OpenExisting(string path)
    {
        if (!Directory.Exists(path)) throw new IOException("Folder does not exist: " + path);
        Process.Start(new ProcessStartInfo(Path.GetFullPath(path)) { UseShellExecute = true });
    }
}
