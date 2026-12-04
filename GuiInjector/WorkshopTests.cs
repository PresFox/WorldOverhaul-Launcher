using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class WorkshopTests
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Reject(Action action)
    {
        try { action(); } catch (InvalidDataException) { return; }
        throw new Exception("Invalid Workshop input accepted.");
    }
    internal static void Run(string root)
    {
        const string editorFixture = "# Keep this comment\r\nOtherSetting=untouched\r\n  LOADEDITORBUILDINGS = \"TrUe\"  \r\n";
        Check(EditorBuildingsConfiguration.Read(editorFixture),"Core editor setting Boolean parsing disagrees with native Core.");
        Check(EditorBuildingsConfiguration.Rewrite(editorFixture,false) == editorFixture.Replace("\"TrUe\"","0"),"Editor toggle modified unrelated INI bytes.");
        Check(!EditorBuildingsConfiguration.Read("OtherSetting=1\n") && EditorBuildingsConfiguration.Rewrite("OtherSetting=1\n",true).EndsWith("loadEditorBuildings=1\n"),"Missing editor setting default/append failed.");
        Reject(() => EditorBuildingsConfiguration.Read("loadEditorBuildings=2\n"));
        Reject(() => EditorBuildingsConfiguration.Read("loadEditorBuildings=0\nLOADEDITORBUILDINGS=1\n"));
        string folder = Path.Combine(root,"item"); Directory.CreateDirectory(folder);
        var item = new WorkshopItem(42,5,folder,0,0,0,0);
        string Metadata(string type, ulong id = 42) => $"$ITEM_ID {id}\n$ITEM_TYPE {type}\n$ITEM_NAME \"Kamaz glass truck\"\n$ITEM_DESC \"Multiline description\n$ITEM_NAME fake token\"\n$END\n";
        foreach (var category in WorkshopCatalogue.Categories)
        {
            File.WriteAllText(Path.Combine(folder,"workshopconfig.ini"),Metadata(category.NativeType));
            var mod = WorkshopCatalogue.ReadItem(item);
            Check(mod.Name == "Kamaz glass truck" && mod.Category == category.Id && mod.CanEnable,"Local metadata/category mapping failed.");
            Check(mod.Description == "Multiline description\n$ITEM_NAME fake token", "Workshop description was lost or treated as metadata tokens.");
            Check(mod.Matches("KAMAZ") && mod.Matches("42") && !mod.Matches("rail"),"Name/ID search failed.");
            Check(mod.PreviewPath == null && mod.IncompatibilityReason == null,"Missing preview invented incompatibility.");
        }
        File.WriteAllText(Path.Combine(folder,"workshopconfig.ini"),Metadata("UNKNOWN"));
        var unknown = WorkshopCatalogue.ReadItem(item);
        Check(!unknown.CanEnable && unknown.Category == "uncategorized" && unknown.IncompatibilityReason == null,"Unknown metadata is not an incompatibility rule.");
        File.WriteAllText(Path.Combine(folder,"workshopconfig.ini"),Metadata(WorkshopCatalogue.Categories[0].NativeType,43));
        Check(!WorkshopCatalogue.ReadItem(item).CanEnable,"Mismatched item ID accepted.");
        Check(WorkshopCatalogue.ReadItem(item with { Folder = "" }).IncompatibilityReason == null,"Unavailable item classified incompatible.");
        Reject(() => WorkshopCatalogue.Parse("$ITEM_NAME \"unfinished"));
        Reject(() => WorkshopCatalogue.Parse("$ITEM_NAME unquoted"));
        Reject(() => WorkshopCatalogue.Parse("$ITEM_ID 42\n$ITEM_ID 42"));
        Reject(() => Configuration.ReadWorkshop("$MODE BLACKLIST"));
        var empty = Configuration.ReadWorkshop("");
        Check(empty.Mode == "WHITELIST" && empty.Ids.Count == 0 && !empty.Enabled && !empty.LoadWorkshopWip && empty.RequiredContentIds.Count == 0,"New profile must default to disabled.");
        foreach (string bad in new[]{"$LOAD_WORKSHOP_WIP true","$LOAD_WORKSHOP_WIP 1\n$LOAD_WORKSHOP_WIP 0","$REQUIRED_CONTENT_ID 0","$REQUIRED_CONTENT_ID -1","$REQUIRED_CONTENT_ID 18446744073709551616"}) Reject(() => Configuration.ReadWorkshop(bad));
        var policy = Configuration.ReadWorkshop(WorkshopCatalogue.SerializeWhitelist(false,new ulong[]{42,43},true,new ulong[]{42}));
        Check(policy.LoadWorkshopWip && !policy.Enabled && policy.Ids.SequenceEqual(new ulong[]{43}) && policy.RequiredContentIds.SetEquals(new ulong[]{42}),"Policy serialization mixed required and optional IDs.");
        var selected = Configuration.ReadWorkshop(WorkshopCatalogue.SerializeWhitelist(false,new ulong[]{43,42,42}));
        Check(!selected.Enabled && selected.Ids.SequenceEqual(new ulong[]{42,43}),"Whitelist save changed filter enablement or lost IDs.");
        WorkshopCatalogue.Cache(root,new(SteamInventory.AppId,"fixture",[item]));
        Check(WorkshopCatalogue.ReadCache(root)?.Items.Single().Id == 42,"Inventory cache round trip failed.");
        Console.WriteLine("PASS: eight local metadata categories, multiline descriptions, search, invalid metadata, whitelist defaults/selections and cache. No compatibility rules inferred.");
    }

    internal static void RunUi()
    {
        // Disposable fixture: never toggle items in the user's actual whitelist.
        string root = Path.Combine(AppContext.BaseDirectory,"test-work","ui-" + Guid.NewGuid().ToString("N"));
        string runtime = Path.Combine(root,"WorldOverhaul"), itemFolder = Path.Combine(root,"item");
        Directory.CreateDirectory(itemFolder);
        File.WriteAllText(Path.Combine(itemFolder,"workshopconfig.ini"),"$ITEM_ID 42\n$ITEM_TYPE WORKSHOP_ITEMTYPE_VEHICLE\n$ITEM_NAME \"Fixture truck\"\n$END\n");
        WorkshopCatalogue.Cache(runtime,new(SteamInventory.AppId,"fixture",[new(42,5,itemFolder,0,0,0,0)]));
        string configPath = Path.Combine(runtime,"config","workshopmanager","workshop_manager.ini");
        Configuration.SaveAtomic(configPath,WorkshopCatalogue.SerializeWhitelist(false,[],false,new ulong[]{99}));
        string editorPath = Path.Combine(runtime,"config","core","settings.ini");
        const string editorOriginal = "# preserve\nTrackbuildersIgnoreSignals=0\nloadEditorBuildings=0\n";
        Configuration.SaveAtomic(editorPath,editorOriginal);
        var window = new MainWindow(root); window.Show(); window.Navigate("settings"); Dispatcher.UIThread.RunJobs();
        try
        {
            var playButton = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "▶  PLAY");
            void AssertSavedStatus() => Check(window.GetVisualDescendants().OfType<TextBlock>()
                .Single(t => t.Name == "PreparationStatus").Text?.EndsWith("Saved for the next game launch.") == true,
                "Policy save incorrectly asks for a restart.");
            Check(window.GetVisualDescendants().OfType<Button>().Count(b => b.Content?.ToString() == "Reset definitions to defaults") == 1,"Settings refresh button missing.");
            var wip = window.GetVisualDescendants().OfType<CheckBox>().Single(x => x.Content?.ToString() == "Load local Workshop WIP items");
            Check(wip.IsChecked == false,"WIP default must be off.");
            wip.IsChecked = true; Dispatcher.UIThread.RunJobs();
            Check(!playButton.IsEnabled,"WIP save enabled Play on an unprepared installation.");
            AssertSavedStatus();
            // Simulate an already prepared installation without Steam or launching a game.
            const System.Reflection.BindingFlags privateInstance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(MainWindow).GetField("installationReady",privateInstance)!.SetValue(window,true);
            typeof(MainWindow).GetMethod("UpdatePlay",privateInstance)!.Invoke(window,null);
            wip.IsChecked = false; Dispatcher.UIThread.RunJobs();
            Check(playButton.IsEnabled,"Disabling WIP invalidated a prepared installation.");
            wip.IsChecked = true; Dispatcher.UIThread.RunJobs();
            Check(playButton.IsEnabled,"Enabling WIP invalidated a prepared installation.");
            var editorToggle = window.GetVisualDescendants().OfType<CheckBox>().Single(x => x.Content?.ToString() == "Load local editor buildings");
            Check(editorToggle.IsChecked == false,"Editor buildings switch ignored Core setting.");
            editorToggle.IsChecked = true; Dispatcher.UIThread.RunJobs();
            Check(File.ReadAllText(editorPath) == editorOriginal.Replace("loadEditorBuildings=0","loadEditorBuildings=1") && playButton.IsEnabled,"Editor toggle did not preserve other settings and Play readiness.");
            AssertSavedStatus();
            editorToggle.IsChecked = false; Dispatcher.UIThread.RunJobs();
            Check(File.ReadAllText(editorPath) == editorOriginal,"Editor disable did not write 0.");
            File.AppendAllText(editorPath,"# external edit\n");
            editorToggle.IsChecked = true; Dispatcher.UIThread.RunJobs();
            Check(editorToggle.IsChecked == false && File.ReadAllText(editorPath) == editorOriginal + "# external edit\n","Editor toggle overwrote an external edit or failed to revert.");
            var wipSaved = Configuration.ReadWorkshop(File.ReadAllText(configPath));
            Check(wipSaved.LoadWorkshopWip && wipSaved.RequiredContentIds.SetEquals(new ulong[]{99}) && !wipSaved.Enabled,"WIP UI toggle changed required IDs or filter enablement.");
            window.Navigate("workshop"); Dispatcher.UIThread.RunJobs();
            Check(!window.GetVisualDescendants().OfType<CheckBox>().Any(),"WIP checkbox still appears on Workshop.");
            var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
            Check(tabs.Items.OfType<TabItem>().Single(t => (string)t.Tag! == "vehicle").Header?.ToString() == "Vehicle (1)","Vehicle tab count failed.");
            var toggle = window.GetVisualDescendants().OfType<ToggleSwitch>().Where(t => t.Name != "WorkshopSelectionToggle").Single();
            Check(toggle.IsChecked != true,"New item enabled by default.");
            toggle.IsChecked = true; Dispatcher.UIThread.RunJobs();
            Check(Configuration.ReadWorkshop(File.ReadAllText(configPath)).Ids.SequenceEqual(new ulong[]{42}),"Toggle did not save selection.");
            Check(playButton.IsEnabled,"Enabling a Workshop item invalidated a prepared installation.");
            AssertSavedStatus();
            window.Navigate("workshop"); Dispatcher.UIThread.RunJobs();
            Check(window.GetVisualDescendants().OfType<ToggleSwitch>().Where(t => t.Name != "WorkshopSelectionToggle").Single().IsChecked == true,"Selection lost on reload.");
            var search = window.GetVisualDescendants().OfType<TextBox>().Single(); search.Text = "absent"; Dispatcher.UIThread.RunJobs();
            Check(!window.GetVisualDescendants().OfType<ToggleSwitch>().Where(t => t.Name != "WorkshopSelectionToggle").Any(),"Search did not filter rows.");
            search.Text = "42"; Dispatcher.UIThread.RunJobs();
            Check(window.GetVisualDescendants().OfType<ToggleSwitch>().Where(t => t.Name != "WorkshopSelectionToggle").Single().IsChecked == true,"ID search lost selection.");
            tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
            tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => (string)t.Tag! == "incompatible"); Dispatcher.UIThread.RunJobs();
            Check(!window.GetVisualDescendants().OfType<ToggleSwitch>().Where(t => t.Name != "WorkshopSelectionToggle").Any(),"Incompatible tab populated without rules.");
            tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => (string)t.Tag! == "all"); Dispatcher.UIThread.RunJobs();
            toggle = window.GetVisualDescendants().OfType<ToggleSwitch>().Where(t => t.Name != "WorkshopSelectionToggle").Single(); toggle.IsChecked = false; Dispatcher.UIThread.RunJobs();
            Check(Configuration.ReadWorkshop(File.ReadAllText(configPath)).Ids.Count == 0,"Disable did not remove whitelist ID.");
            Check(playButton.IsEnabled,"Disabling a Workshop item invalidated a prepared installation.");
            AssertSavedStatus();
            typeof(MainWindow).GetField("installationReady",privateInstance)!.SetValue(window,false);
            typeof(MainWindow).GetMethod("UpdatePlay",privateInstance)!.Invoke(window,null);
            toggle.IsChecked = true; Dispatcher.UIThread.RunJobs();
            Check(!playButton.IsEnabled,"Workshop save enabled Play on an unprepared installation.");
            var afterOptional = Configuration.ReadWorkshop(File.ReadAllText(configPath));
            Check(afterOptional.LoadWorkshopWip && afterOptional.RequiredContentIds.SetEquals(new ulong[]{99}),"Optional toggle lost WIP/required policy.");
            Console.WriteLine("PASS: real UI tab counters, search, enable/disable persistence, Workshop/WIP saves preserve Play readiness; Core editor switch writes 0/1, preserves unrelated settings and rejects conflicts. Isolated fixture only.");
        }
        finally { window.Close(); }
        Configuration.SaveAtomic(Path.Combine(runtime,"config/launcher/settings.ini"),"required_workshop_id=42 CONTENT\nsteam_auto_refresh=0\n");
        RequiredPreparation.SyncRequiredContent(runtime,InjectorConfiguration.Parse("required_workshop_id=42 CONTENT"));
        var requiredWindow = new MainWindow(root); requiredWindow.Show(); requiredWindow.Navigate("workshop"); Dispatcher.UIThread.RunJobs();
        try
        {
            Check(!requiredWindow.GetVisualDescendants().OfType<ToggleSwitch>().Where(t => t.Name != "WorkshopSelectionToggle").Any(),"Required content still has a whitelist toggle.");
            Check(requiredWindow.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Required · Always loaded"),"Required content label missing.");
            Check(requiredWindow.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("0 / 0 enabled · 1 required") == true),"Required content counted in optional whitelist.");
            requiredWindow.Navigate("settings"); Dispatcher.UIThread.RunJobs();
            Check(requiredWindow.GetVisualDescendants().OfType<CheckBox>().Single(x => x.Content?.ToString() == "Load local Workshop WIP items").IsChecked == true,"Settings WIP setting lost after required sync/reload.");
            Console.WriteLine("PASS: WIP checkbox persistence, required content without toggle, separate counters and optional saves preserving both policies.");
        }
        finally { requiredWindow.Close(); }
        Configuration.SaveAtomic(Path.Combine(runtime,"config/launcher/settings.ini"),"required_workshop_id=42 COMPONENT 0.1.0\nsteam_auto_refresh=0\n");
        var componentWindow = new MainWindow(root); componentWindow.Show(); componentWindow.Navigate("workshop"); Dispatcher.UIThread.RunJobs();
        try {
            Check(!componentWindow.GetVisualDescendants().OfType<ToggleSwitch>().Where(t => t.Name != "WorkshopSelectionToggle").Any(),"Required component has an optional toggle.");
            Check(componentWindow.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Required component · Managed by launcher"),"Required component label missing.");
            Check(componentWindow.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("0 / 0 enabled · 1 required") == true),"Required component counted as optional.");
        } finally { componentWindow.Close(); }
    }
}
