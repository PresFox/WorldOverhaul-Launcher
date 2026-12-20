using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class InjectorConfigurationTests
{
    private static void Check(bool valid, string message) { if (!valid) throw new Exception(message); }
    private static void Reject(Action action, string name)
    {
        try { action(); } catch (InvalidDataException) { return; }
        throw new Exception("Accepted invalid injector configuration: " + name);
    }
    internal static void Run(string root)
    {
        Check(!InjectorConfiguration.Parse("").AutoStart && !InjectorConfiguration.Parse("#auto_start=1\n").AutoStart,"Auto-start must be opt-in.");
        Check(InjectorConfiguration.Parse("AUTO_START=true\nlaunch_debug=1\n").AutoStart && InjectorConfiguration.Parse("auto_start=1\nis_dev=1\n").IsDev,"Auto-start must be case insensitive and independent of other settings.");
        Check(!InjectorConfiguration.Parse("auto_start=false\nlaunch_debug=0\nis_dev=0\n").AutoStart,"Explicit false must disable auto-start.");
        Reject(()=>InjectorConfiguration.Parse("auto_start=yes\n"),"invalid auto-start boolean");
        Reject(()=>InjectorConfiguration.Parse("auto_start=1\nAUTO_START=0\n"),"duplicate auto-start setting");
        Check(InjectorConfiguration.Parse("launch_debug=1\n").LaunchDebug && !InjectorConfiguration.Parse("launch_debug=1\n").IsDev,"Debug launch must not enable development update restrictions.");
        Check(!InjectorConfiguration.Parse("is_dev=1\n").LaunchDebug && !InjectorConfiguration.Parse("#launch_debug=1\n").LaunchDebug,"Only the debug launch flag enables debugger startup.");
        Check(InjectorConfiguration.Parse("LAUNCH_DEBUG=true\nis_dev=1\n").LaunchDebug,"Debug launch setting must be case insensitive and independent.");
        Reject(()=>InjectorConfiguration.Parse("launch_debug=yes\n"),"invalid debug boolean");
        Reject(()=>InjectorConfiguration.Parse("launch_debug=1\nLAUNCH_DEBUG=0\n"),"duplicate debug setting");
        foreach (string oldSyntax in new[] { "$START\n", "$FIRST_CHANCE 1\n", "$UI_MODE player\n", "$STEAM_TIMEOUT_SECONDS=30\n" })
            Reject(() => InjectorConfiguration.Parse(oldSyntax),"token syntax in active settings");
        var spaced = InjectorConfiguration.Parse("; a comment\n  STEAM_TIMEOUT_SECONDS = 19 \n news_url = https://example.test/news?era=1950 \n");
        Check(spaced.SteamTimeoutSeconds == 19 && spaced.NewsUrl == "https://example.test/news?era=1950","Whitespace or additional equals in values were not preserved.");
        string configRoot = Path.Combine(root,"injector-config");
        var config = InjectorConfiguration.LoadOrCreate(configRoot);
        Check(config.Settings.InjectorGuid != Guid.Empty,"First launch did not generate a GUID.");
        string firstLaunchText = File.ReadAllText(config.FilePath);
        var firstLaunchTime = File.GetLastWriteTimeUtc(config.FilePath);
        Check(InjectorConfiguration.LoadOrCreate(configRoot).Settings.InjectorGuid == config.Settings.InjectorGuid
            && File.ReadAllText(config.FilePath) == firstLaunchText && File.GetLastWriteTimeUtc(config.FilePath) == firstLaunchTime,
            "Subsequent launch regenerated the GUID or rewrote settings.");
        Check(InjectorConfiguration.LoadOrCreate(Path.Combine(root,"other-injector")).Settings.InjectorGuid != config.Settings.InjectorGuid,"Separate installations share an identity.");
        string parallelRoot = Path.Combine(root,"parallel-injector");
        var identities = new System.Collections.Concurrent.ConcurrentBag<Guid>();
        Parallel.For(0,4,_ => identities.Add(InjectorConfiguration.LoadOrCreate(parallelRoot).Settings.InjectorGuid));
        Check(identities.Distinct().Count() == 1,"Concurrent first launches generated different persisted identities.");
        Check(File.Exists(config.FilePath) && config.Settings == new InjectorSettings
        {
            InjectorGuid = config.Settings.InjectorGuid,
            BackendUrl = "https://presfox.github.io/WorldOverhaul-Launcher/",
            VersionUrl = "https://presfox.github.io/WorldOverhaul-Launcher/version.json",
            NewsUrl = "https://presfox.github.io/WorldOverhaul-Launcher/news.json"
        },"Missing config defaults incorrect.");
        Check(config.FilePath == InjectorConfiguration.SettingsPath(configRoot) && File.Exists(Path.Combine(configRoot,"config","launcher","settings.ini")) && !File.Exists(Path.Combine(configRoot,"injector.ini")),"Launcher defaults must be created only under config/launcher.");
        Check(config.Settings.Language == "en" && firstLaunchText.Contains("language=en"),"Language must default to English without selecting a UI mode.");
        Check(config.Settings.UiMode == null && !firstLaunchText.Split('\n').Any(line => line.TrimStart().StartsWith('$')),"New settings must use key=value and leave mode unselected.");
        string rootMigration = Path.Combine(root,"root-injector-migration");
        string rootLegacy = Configuration.Within(rootMigration,"injector.ini");
        const string legacyText = "# Keep Cyrillic: Привет\r\n$INJECTOR_GUID 5930557c-322f-481d-b1d6-f9c612299c80\r\n$UI_MODE asset_creator\r\n$DISCORD_USERNAME \"Игрок\"\r\n$IS_DEV\r\n$START\r\n$launchDebug\r\n$DLL_ALLOWED\r\n$STEAM_TIMEOUT_SECONDS 19\r\n$REQUIRED_WORKSHOP_ID 42 COMPONENT 1.2.3\r\n$REQUIRED_WORKSHOP_ID 43 CONTENT\r\n$DEBUGGER_STARTUP \".echo ready\"\r\n";
        Configuration.SaveAtomic(rootLegacy,"\uFEFF" + legacyText);
        byte[] legacyBytes = File.ReadAllBytes(rootLegacy);
        var rootMigrated = InjectorConfiguration.LoadOrCreate(rootMigration);
        string migratedText = File.ReadAllText(rootMigrated.FilePath);
        Check(rootMigrated.FilePath == InjectorConfiguration.SettingsPath(rootMigration) && File.ReadAllBytes(rootLegacy).SequenceEqual(legacyBytes),"Migration must retain the old file unchanged and activate the new path.");
        Check(rootMigrated.Settings.InjectorGuid == Guid.Parse("5930557c-322f-481d-b1d6-f9c612299c80") && rootMigrated.Settings.UiMode == LauncherMode.ContentCreator && rootMigrated.Settings.DiscordUsername == "Игрок" && rootMigrated.Settings.IsDev && rootMigrated.Settings.AutoStart && rootMigrated.Settings.LaunchDebug && rootMigrated.Settings.DllAllowed,"Migration changed identity, mode, Unicode text or presence settings.");
        Check(rootMigrated.Settings.SteamTimeoutSeconds == 19 && rootMigrated.Settings.ComponentVersions[42] == "1.2.3" && rootMigrated.Settings.RequiredWorkshopIds.SetEquals(new ulong[]{42,43}) && rootMigrated.Settings.DebuggerStartup.Single() == ".echo ready","Migration lost repeated metadata or compound values.");
        Check(migratedText.StartsWith("# Keep Cyrillic: Привет\r\n") && File.ReadAllBytes(rootMigrated.FilePath).Take(3).SequenceEqual(new byte[]{239,187,191}) && !migratedText.Split('\n').Any(line => line.TrimStart().StartsWith('$')),"Migration lost comments/BOM/line endings or retained token rows.");
        File.WriteAllText(rootLegacy,"$STEAM_TIMEOUT_SECONDS 21\n");
        Check(InjectorConfiguration.LoadOrCreate(rootMigration).Settings.SteamTimeoutSeconds == 19 && File.ReadAllText(rootLegacy) == "$STEAM_TIMEOUT_SECONDS 21\n","Existing new settings must win over the retained old file.");
        File.WriteAllText(rootMigrated.FilePath,"$UI_MODE player\n");
        Reject(()=>InjectorConfiguration.LoadOrCreate(rootMigration),"token syntax at new settings path");
        Check(File.ReadAllText(rootMigrated.FilePath)=="$UI_MODE player\n","Invalid new settings were silently replaced from the legacy file.");
        string oldLayoutRoot = Path.Combine(root,"old-injector-layout");
        string oldSettings = Configuration.Within(oldLayoutRoot,"config/gui_injector/injector.ini");
        string oldMenu = Configuration.Within(oldLayoutRoot,"config/gui_injector/navigation.ini");
        Configuration.SaveAtomic(oldSettings,"# Keep exact text\r\n$STEAM_TIMEOUT_SECONDS 19\r\n$REQUIRED_WORKSHOP_ID 42\r\n");
        Configuration.SaveAtomic(oldMenu,Configuration.DefaultMenuText);
        var before = File.ReadAllBytes(oldSettings);
        var relocated = InjectorConfiguration.LoadOrCreate(oldLayoutRoot);
        var relocatedMenu = InjectorConfiguration.FileInRuntimeRoot(oldLayoutRoot,"navigation.ini");
        Check(File.ReadAllBytes(oldSettings).SequenceEqual(before) && File.ReadAllText(relocated.FilePath).StartsWith("# Keep exact text\r\nsteam_timeout_seconds=19\r\nrequired_workshop_id=42\r\n") && relocated.Settings.InjectorGuid != Guid.Empty && relocated.Settings.RequiredWorkshopIds.Contains(42),"Migration must preserve settings and the original legacy file while adding identity at the new location.");
        Check(File.ReadAllText(relocatedMenu) == Configuration.DefaultMenuText && !File.Exists(oldMenu),"Navigation migration lost data.");
        Configuration.SaveAtomic(oldSettings,"$FIRST_CHANCE 1\n");
        Check(InjectorConfiguration.LoadOrCreate(oldLayoutRoot).Settings.SteamTimeoutSeconds == 19 && File.Exists(oldSettings),"Existing new configuration must win without deleting a conflicting legacy file.");
        Check(!File.ReadAllBytes(config.FilePath).Take(3).SequenceEqual(new byte[]{239,187,191}),"Generated INI contains BOM.");
        foreach (string invalid in new[] { "first_chance=yes", "steam_timeout_seconds=4", "steam_timeout_seconds=121", "steam_timeout_seconds=+30", "steam_auto_refresh=1\nsteam_auto_refresh=0", "unknown=1", "news_url", "news_url=http://example.com/news.json", "news_url=https://user:password@example.com/news.json", "news_url=\"https://example.com/a b\"", "news_url=\"https://example.com/unclosed", "news_url=https://example.com/#fragment", "\0", new string('x',65537) })
            Reject(() => InjectorConfiguration.Parse(invalid),invalid[..Math.Min(invalid.Length,60)]);
        const string baseLine = "backend_url=https://example.com/project\n";
        foreach (string invalid in new[] { "news_url=news.json", "backend_url=relative/", "backend_url=http://example.com/", "backend_url=https://example.com/project?query", baseLine + "news_url=//other.example/news.json", baseLine + "news_url=/news.json", baseLine + "news_url=../news.json", baseLine + "news_url=%2e%2e/news.json", baseLine + "news_url=sub\\news.json", baseLine + "news_url=news.json#fragment", baseLine + baseLine })
            Reject(() => InjectorConfiguration.Parse(invalid),invalid);
        string relativeText = "# Keep relative paths\r\nfirst_chance=0\r\nnews_url=news.json\r\nversion_url=feeds/current.json\r\nupdates_url=feeds/updates.json\r\ncompatibility_url=\"\"\r\n" + baseLine;
        string relativeRoot = Path.Combine(root,"relative-backend");
        Configuration.SaveAtomic(Path.Combine(relativeRoot,"config/launcher/settings.ini"),relativeText);
        var relativeConfig = InjectorConfiguration.LoadOrCreate(relativeRoot);
        relativeText = File.ReadAllText(relativeConfig.FilePath);
        Check(relativeConfig.Settings.NewsUrl == "https://example.com/project/news.json" && relativeConfig.Settings.VersionUrl == "https://example.com/project/feeds/current.json",
            "Relative resolution or base order/trailing slash failed.");
        relativeConfig.SaveFirstChance(true);
        Check(File.ReadAllText(relativeConfig.FilePath) == relativeText.Replace("first_chance=0","first_chance=1"),"Saving preferences expanded relative paths or changed comments.");
        Check(InjectorConfiguration.Parse(relativeText.Replace("https://example.com/project","https://other.example/backend/")).NewsUrl == "https://other.example/backend/news.json","Changing only backend did not relocate feeds.");
        Check(InjectorConfiguration.Parse(baseLine + "news_url=https://other.example/news.json").NewsUrl == "https://other.example/news.json","Legacy absolute feed override failed.");
        string custom = "# Preserve this comment\r\nfirst_chance=0\r\nsteam_auto_refresh=0\r\nsteam_timeout_seconds=17\r\nnews_url=\"https://example.github.io/world-overhaul/news.json\"\r\n";
        File.WriteAllText(config.FilePath,custom);
        config = InjectorConfiguration.LoadOrCreate(configRoot);
        Check(File.ReadAllText(config.FilePath).StartsWith(custom) && config.Settings.InjectorGuid != Guid.Empty,"Legacy config backfill changed existing settings.");
        custom = File.ReadAllText(config.FilePath);
        Check(!config.Settings.SteamAutoRefresh && config.Settings.SteamTimeoutSeconds == 17 && config.Settings.NewsUrl.EndsWith("news.json"),"Custom INI not loaded.");
        config.SaveFirstChance(true);
        Check(File.ReadAllText(config.FilePath) == custom.Replace("first_chance=0","first_chance=1"),"Preference save changed comments/URLs/line endings.");
        Check(InjectorConfiguration.LoadOrCreate(configRoot).Settings.FirstChance,"Saved preference lost on reload.");
        File.AppendAllText(config.FilePath,"# External edit\n");
        bool conflict = false; try { config.SaveFirstChance(false); } catch (IOException) { conflict = true; }
        Check(conflict && File.ReadAllText(config.FilePath).EndsWith("# External edit\n") && config.Settings.FirstChance,"Conflicting save lost data or changed active settings.");
        File.WriteAllText(config.FilePath,"first_chance=INVALID");
        Reject(() => InjectorConfiguration.LoadOrCreate(configRoot),"bad existing file");
        Check(File.ReadAllText(config.FilePath) == "first_chance=INVALID","Invalid file was overwritten.");
        string migrationRoot = Path.Combine(root,"legacy-config"), legacy = Configuration.Within(migrationRoot,"config/gui_injector/preferences.ini");
        Configuration.SaveAtomic(legacy,"# Legacy preference\n$FIRST_CHANCE 1\n");
        var migrated = InjectorConfiguration.LoadOrCreate(migrationRoot);
        Check(migrated.Settings.FirstChance && File.ReadAllText(legacy) == "# Legacy preference\n$FIRST_CHANCE 1\n","Legacy preference not preserved/imported.");
        migrated.SaveFirstChance(false);
        Check(!InjectorConfiguration.LoadOrCreate(migrationRoot).Settings.FirstChance,"Legacy file overrode the new authoritative INI.");
        Check(InjectorConfiguration.Parse("\uFEFFFIRST_CHANCE=1\n").FirstChance,"BOM/case-insensitive key input failed.");
        var lists = InjectorConfiguration.Parse("required_workshop_id=42\nrequired_workshop_id=43\nrequired_workshop_id=42\nincompatible_workshop_id=99\nincompatible_workshop_id=18446744073709551615\n");
        Check(lists.RequiredWorkshopIds.SetEquals(new ulong[]{42,43}) && lists.IncompatibleWorkshopIds.SetEquals(new ulong[]{99,ulong.MaxValue}),"Workshop lists were not loaded separately or duplicates were not collapsed.");
        Check(InjectorConfiguration.Parse(InjectorConfiguration.DefaultText).RequiredWorkshopIds.Count == 0 && InjectorConfiguration.Parse(InjectorConfiguration.DefaultText).IncompatibleWorkshopIds.Count == 0,"Commented Workshop examples activated IDs.");
        foreach (string token in new[]{"required_workshop_id","incompatible_workshop_id"})
            foreach (string value in new[]{"0","-1","+1","1.5","18446744073709551616","abc","42 43","\"42\""})
                Reject(() => InjectorConfiguration.Parse(token + "=" + value),"Invalid Workshop list ID");
        Reject(() => InjectorConfiguration.Parse("required_workshop_id=42\nincompatible_workshop_id=42"),"Contradictory Workshop lists");
        Reject(() => InjectorConfiguration.Parse("required_workshop_id=42 UNKNOWN"),"Unknown required type");
        Reject(() => InjectorConfiguration.Parse("required_workshop_id=42 COMPONENT\nrequired_workshop_id=42 CONTENT"),"Conflicting required types");
        Check(InjectorConfiguration.Parse("required_workshop_id=42 component\nrequired_workshop_id=43").RequiredWorkshopMods[42] == RequiredWorkshopType.Component
              && InjectorConfiguration.Parse("required_workshop_id=43").RequiredWorkshopMods[43] == RequiredWorkshopType.Content,"INI type casing or legacy CONTENT interpretation failed.");
        Reject(() => InjectorConfiguration.Parse("incompatible_workshop_id=42\nrequired_workshop_id=42"),"Contradictory Workshop lists in reverse order");
        string withLists = "first_chance=0\nrequired_workshop_id=42\nincompatible_workshop_id=99\n";
        File.WriteAllText(config.FilePath,withLists);
        config = InjectorConfiguration.LoadOrCreate(configRoot); withLists = File.ReadAllText(config.FilePath); config.SaveFirstChance(true);
        Check(File.ReadAllText(config.FilePath) == withLists.Replace("first_chance=0","first_chance=1"),"Saving a preference altered the Workshop lists.");
        Check(InjectorConfiguration.LoadOrCreate(configRoot).Settings.IncompatibleWorkshopIds.Contains(99),"Workshop lists lost on reload.");
        Check(InjectorConfiguration.LoadOrCreate(configRoot).Settings.InjectorGuid == config.Settings.InjectorGuid,"Saving preferences changed the installation identity.");
        foreach (string invalidGuid in new[] { "not-a-guid", Guid.Empty.ToString("D"), Guid.NewGuid().ToString("N") })
            Reject(() => InjectorConfiguration.Parse("injector_guid=" + invalidGuid),"invalid GUID");
        Reject(() => InjectorConfiguration.Parse("injector_guid=" + Guid.NewGuid().ToString("D") + "\ninjector_guid=" + Guid.NewGuid().ToString("D")),"duplicate GUID");
        File.WriteAllText(config.FilePath,"injector_guid=invalid\n");
        Reject(() => InjectorConfiguration.LoadOrCreate(configRoot),"invalid stored identity");
        Check(File.ReadAllText(config.FilePath) == "injector_guid=invalid\n","Invalid stored identity silently regenerated.");
        CheckLanguagePersistence(root);
        CheckBackendAndBranchMigration(root);
        CheckBlankSettings(root);
        Console.WriteLine("PASS: first-launch GUID, stable reload/save, older INI backfill, separate installations, concurrent initialization and invalid/duplicate identity rejection.");
        Console.WriteLine("PASS: required/incompatible Workshop lists, empty defaults, repeat entries, strict IDs, contradictory-list rejection and persistence.");
        Console.WriteLine("PASS: launcher key=value settings, new config/launcher location, one-time token migration, language persistence, exact edit preservation and external-change protection.");
    }

    private static void CheckBlankSettings(string root)
    {
        const string blank = "language=en\r\ninjector_guid=\r\nui_mode=\r\ndiscord_username=\r\ncomponent_restore=\r\n"
            + "debugger_startup=\r\nlaunch_debug=\r\nauto_start=\r\ndll_allowed=\r\nfirst_chance=\r\n"
            + "required_workshop_id=\r\nincompatible_workshop_id=\r\nbranch_dll=\r\ninjector_workshop_id=\r\n"
            + "retired_workshop_id=\r\nretired_injector_workshop_id=\r\n";
        Check(InjectorConfiguration.Parse(blank) == new InjectorSettings(),"Empty settings must leave first-use choices and opt-ins unset.");
        foreach (string invalid in new[] { "injector_guid=", "ui_mode=player", "auto_start=1", "injector_workshop_id=42",
            "is_dev=", "steam_auto_refresh=", "unknown=", "branch_dll=invalid", "debugger_startup=\"\"", "component_restore=group" })
            Reject(() => InjectorConfiguration.Parse(blank + invalid),invalid);

        string runtime = Path.Combine(root,"blank-launcher-settings");
        string path = InjectorConfiguration.SettingsPath(runtime);
        Configuration.SaveAtomic(path,blank);
        var config = InjectorConfiguration.LoadOrCreate(runtime);
        Guid identity = config.Settings.InjectorGuid;
        Check(identity != Guid.Empty && config.Settings.UiMode == null && File.ReadAllText(path) == blank.Replace("injector_guid=","injector_guid=" + identity),
            "First load must fill only the empty GUID slot.");
        config.SaveUiMode(LauncherMode.Player);
        config.SaveDiscordUsername("player");
        config.SaveComponentRestore("roads",["first"]);
        config.SaveComponentRestore("rail",["second"]);
        config.SaveDllAllowed(true);
        config.SaveFirstChance(true);
        config.SelectBranch("beta");
        File.AppendAllText(path,"required_workshop_id=42 CONTENT\r\nrequired_workshop_id=43 CONTENT\r\nincompatible_workshop_id=45\r\n"
            + "retired_workshop_id=46\r\nretired_injector_workshop_id=47\r\ndebugger_startup=\".echo ready\"\r\ndebugger_startup=\".echo ready\"\r\n");
        config = InjectorConfiguration.LoadOrCreate(runtime);
        var saved = config.Settings;
        Check(saved.InjectorGuid == identity && saved.UiMode == LauncherMode.Player && saved.DiscordUsername == "player"
            && saved.DllAllowed && saved.FirstChance && saved.ComponentRestore.Count == 2 && saved.DebuggerStartup.Length == 2
            && saved.RequiredWorkshopIds.SetEquals(new ulong[] { 42,43 }) && saved.IncompatibleWorkshopIds.Contains(45),
            "Saving preferences or reading repeated entries beside blank rows lost settings.");
        config.ClearRetired();
        config.SaveWorkshopRules(new(saved.RequiredWorkshopMods.Clear(),saved.IncompatibleWorkshopIds.Clear()));
        string[] lines = File.ReadAllLines(path);
        foreach (string key in new[] { "branch_dll", "injector_workshop_id", "retired_workshop_id", "retired_injector_workshop_id",
            "required_workshop_id", "incompatible_workshop_id" })
            Check(lines.Where(line => line.StartsWith(key + "=")).Single() == key + "=","Missing or populated placeholder for " + key);
        Check(lines.Count(line => line.StartsWith("component_restore=")) == 2,"Component restore left an unused placeholder.");
    }

    private static void CheckBackendAndBranchMigration(string root)
    {
        const string oldBase = "https://presfox.github.io/world-overhaul-backend/";
        const string oldBackup = "https://raw.githubusercontent.com/PresFox/world-overhaul-backend/main/site/";
        const string currentBase = "https://presfox.github.io/WorldOverhaul-Launcher/";
        const string existingIdentity = "language=en\r\ninjector_guid=5930557c-322f-481d-b1d6-f9c612299c80\r\n";
        string runtime = Path.Combine(root,"retired-backend");
        string path = InjectorConfiguration.SettingsPath(runtime);
        string original = existingIdentity + "# previous feed " + oldBase + "\r\n"
            + "  BACKEND_URL = \"" + oldBase + "\" \r\nbackup_backend_url=\"" + oldBackup + "\"\r\n"
            + "version_url=" + oldBase + "version.json\r\ncompatibility_url=workshop.json\r\n"
            + "news_url=" + oldBase + "custom-news.json\r\nupdates_url=https://custom.example/updates.json\r\n"
            + "injector_download_url=https://github.com/PresFox/world-overhaul-backend/releases/download/old/installer.msi\r\n"
            + " Release_Branch = Experimental\r\nrequired_workshop_id=42 COMPONENT 1.0.0\r\n"
            + "branch_dll=42 bin-exp/wo_core.dll 1.0.0 " + new string('A',64) + "\r\n"
            + "injector_workshop_id=43\r\nretired_workshop_id=44\r\nretired_injector_workshop_id=45\r\n";
        Configuration.SaveAtomic(path,"\uFEFF" + original);
        var migrated = InjectorConfiguration.LoadOrCreate(runtime);
        string expected = original.Replace("\"" + oldBase + "\"","\"" + currentBase + "\"")
            .Replace(oldBackup,"").Replace(oldBase + "version.json",currentBase + "version.json")
            .Replace("= Experimental","= beta");
        Check(File.ReadAllText(path) == expected && File.ReadAllBytes(path).Take(3).SequenceEqual(new byte[]{239,187,191}),
            "Migration must change only stock values and the retired selection, retaining the BOM, formatting and cached IDs.");
        Check(migrated.Settings.ReleaseBranch == "beta" && migrated.Settings.VersionUrl == currentBase + "version.json"
            && migrated.Settings.BackupBackendUrl == "",
            "Migrated settings do not use Beta and the public feed.");
        var stamp = File.GetLastWriteTimeUtc(path);
        InjectorConfiguration.LoadOrCreate(runtime);
        Check(File.GetLastWriteTimeUtc(path) == stamp,"An already migrated settings file was rewritten.");
        foreach (string prefix in new[]{ "",oldBase })
        {
            Configuration.SaveAtomic(path,existingIdentity + "backend_url=" + oldBase + "\nversion_url=" + prefix
                + "version-v4.json\ncompatibility_url=" + prefix + "compatibility.json\n");
            var pins = InjectorConfiguration.LoadOrCreate(runtime).Settings;
            Check(pins.VersionUrl == currentBase + "version.json" && File.ReadAllText(path).Contains("compatibility_url=" + prefix + "compatibility.json\n"),
                "The version pin migration must preserve the inert compatibility setting.");
        }

        string legacyRoot = Path.Combine(root,"retired-legacy-branch");
        string legacyPath = Configuration.Within(legacyRoot,"injector.ini");
        const string legacy = "$RELEASE_BRANCH experimental\n$BACKEND_URL https://mirror.example/feed/\n$BACKUP_BACKEND_URL https://backup.example/\n"
            + "$VERSION_URL version-v4.json\n$COMPATIBILITY_URL compatibility.json\n";
        Configuration.SaveAtomic(legacyPath,legacy);
        var converted = InjectorConfiguration.LoadOrCreate(legacyRoot).Settings;
        Check(converted.ReleaseBranch == "beta" && converted.BackendUrl == "https://mirror.example/feed/"
            && converted.BackupBackendUrl == "https://backup.example/" && converted.VersionUrl == "https://mirror.example/feed/version-v4.json"
            && File.ReadAllText(legacyPath) == legacy,
            "Legacy import must migrate the branch and retain custom backend settings.");
        foreach (string invalid in new[]{ "nightly", "experimental-extra", "\"experimental\"", "beta\nRELEASE_BRANCH=experimental" })
        {
            string text = existingIdentity + "release_branch=" + invalid + "\n";
            Configuration.SaveAtomic(path,text);
            Reject(() => InjectorConfiguration.LoadOrCreate(runtime),"invalid or duplicate migrated branch");
            Check(File.ReadAllText(path) == text,"Failed migration modified the original settings.");
        }
    }

    private static void CheckLanguagePersistence(string root)
    {
        foreach (string language in new[]{"en","ru","sr-Cyrl","zh-Hans","pt-BR"})
            Check(InjectorConfiguration.Parse("language=" + language).Language == language,"Valid language tag was changed or rejected.");
        foreach (string language in new[]{"","r","ru_RU","../ru","язык"})
            Reject(() => InjectorConfiguration.Parse("language=" + language),"Invalid language tag");
        Reject(() => InjectorConfiguration.Parse("language=en\nLANGUAGE=ru"),"Duplicate language");
        string runtime=Path.Combine(root,"language-settings");
        string path=InjectorConfiguration.SettingsPath(runtime);
        const string original="# Язык и настройки\r\ninjector_guid=5930557c-322f-481d-b1d6-f9c612299c80\r\nui_mode=content_editor\r\nrelease_branch=beta\r\n";
        Configuration.SaveAtomic(path,"\uFEFF"+original);
        var config=InjectorConfiguration.LoadOrCreate(runtime);
        Check(File.ReadAllText(path)==original+"language=en\r\n","Missing language backfill changed other settings.");
        config.SaveLanguage("sr-Cyrl");
        Check(File.ReadAllText(path)==original+"language=sr-Cyrl\r\n" && File.ReadAllBytes(path).Take(3).SequenceEqual(new byte[]{239,187,191}),"Language save lost UTF-8/BOM/comments/CRLF.");
        var reloaded=InjectorConfiguration.LoadOrCreate(runtime);
        Check(reloaded.Settings.Language=="sr-Cyrl" && reloaded.Settings.UiMode==LauncherMode.ContentEditor && reloaded.Settings.ReleaseBranch=="beta","Language save changed the mode/branch or did not round-trip.");
        var timestamp=File.GetLastWriteTimeUtc(path);config.SaveLanguage("sr-Cyrl");
        Check(File.GetLastWriteTimeUtc(path)==timestamp,"Saving unchanged language rewrote settings.");
        File.AppendAllText(path,"# external edit\r\n");
        bool conflict=false;try{config.SaveLanguage("ru");}catch(IOException){conflict=true;}
        Check(conflict && File.ReadAllText(path).EndsWith("# external edit\r\n") && config.Settings.Language=="sr-Cyrl","Language save overwrote external changes or changed active settings after failure.");
        Reject(()=>reloaded.SaveLanguage("ru\nui_mode=player"),"Language newline injection");
    }

    internal static void RunUi()
    {
        string root = Path.Combine(AppContext.BaseDirectory,"test-work","config-ui-" + Guid.NewGuid().ToString("N"));
        var config = InjectorConfiguration.LoadOrCreate(Path.Combine(root,"WorldOverhaul"));
        File.WriteAllText(config.FilePath,"first_chance=1\nsteam_auto_refresh=0\nsteam_timeout_seconds=17\n");
        var window = new MainWindow(root); window.Show();
        bool oldSuppression = SelfTests.SuppressSteamRefresh;
        try
        {
            SelfTests.SuppressSteamRefresh = false; // The actual INI must prevent automatic Steam startup.
            window.Navigate("workshop"); Dispatcher.UIThread.RunJobs();
            Check(!SessionLog.Current!.Text.Contains("Reading Steam subscriptions"),"Automatic Steam refresh ignored its INI flag.");
            window.Navigate("settings"); Dispatcher.UIThread.RunJobs();
            Check(!window.GetVisualDescendants().OfType<CheckBox>().Any(x => x.Content?.ToString()?.Contains("first-chance") == true),"First-chance setting remains visible.");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(x => x.Content?.ToString() == "Save tester preferences"),"Obsolete preference button remains.");
            Check(!window.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text?.Contains("Discord uploads are not configured") == true),"Outdated Discord text remains.");
            File.WriteAllText(config.FilePath,"first_chance=0\nsteam_auto_refresh=0\n");
            window.Navigate("settings"); Dispatcher.UIThread.RunJobs();
            void Reload() { window.Navigate("diagnostics"); Dispatcher.UIThread.RunJobs(); window.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Reload launcher configuration").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
            Reload(); Dispatcher.UIThread.RunJobs();
            window.Navigate("settings"); Dispatcher.UIThread.RunJobs();
            try { throw new InvalidOperationException("Always-on capture after legacy disabled setting"); } catch (InvalidOperationException) { }
            Check(SessionLog.Current!.Text.Contains("System.InvalidOperationException: Always-on capture after legacy disabled setting"),"Legacy setting disabled automatic capture.");
            File.WriteAllText(config.FilePath,"first_chance=broken");
            window.Navigate("settings"); Dispatcher.UIThread.RunJobs(); Reload(); Dispatcher.UIThread.RunJobs();
            window.Navigate("settings"); Dispatcher.UIThread.RunJobs();
            Check(File.ReadAllText(config.FilePath) == "first_chance=broken","Failed reload overwrote bad file.");
            window.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Bug report").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Check(window.GetVisualDescendants().OfType<TextBox>().Any(x => x.Name == "BugDescription"),"Sidebar bug report button disconnected.");
            Console.WriteLine("PASS: UI consumes startup INI, respects auto-refresh off, reloads valid edits and retains active settings after invalid reload. No Steam/game calls.");
        }
        finally { SelfTests.SuppressSteamRefresh = oldSuppression; window.Close(); }
    }
}
