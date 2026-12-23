using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal static class ComponentConfigMenuUiTests
{
    internal static void SeedCatalogue(string runtime, string[]? stableExtra = null, string[]? betaExtra = null)
    {
        var config = InjectorConfiguration.LoadOrCreate(runtime);
        if (config.Settings.VersionUrl.Length == 0) {
            File.AppendAllText(config.FilePath, "\nversion_url=https://fixtures.example.test/version.json\n");
            config = InjectorConfiguration.LoadOrCreate(runtime);
        }
        SidebarCatalogue.FromFeed(CatalogueFeed(stableExtra, betaExtra)).Save(runtime, config.Settings.VersionUrl);
    }

    internal static InjectorVersionInfo CatalogueFeed(string[]? stableExtra, string[]? betaExtra)
    {
        var document = StableBetaFeedTests.Document();
        foreach (var (branch, extra) in new[] { ("stable", stableExtra), ("beta", betaExtra) }) {
            var components = document["branches"]![branch]!["components"]!.AsObject();
            components["diagnostics"]!["dlls"]![0]!["path"] = "bin/wo_diagnostics.dll";
            foreach (string id in extra ?? []) {
                components.Add(id, JsonSerializer.SerializeToNode(new {
                    published = false, workshopId = "", version = "",
                    dlls = new[] { new { path = $"bin/wo_{id}.dll", version = "", sha256 = "" } },
                }));
            }
        }
        return InjectorVersionFeed.Parse(JsonSerializer.SerializeToUtf8Bytes(document));
    }

    internal static int Run(string[] args)
    {
        try {
            string output = Path.GetFullPath(Program.Argument(args, "--output") ?? throw new ArgumentException("--output required"));
            Directory.CreateDirectory(output);
            string game = Path.Combine(output, "fixture-" + Guid.NewGuid().ToString("N"));
            string runtime = Path.Combine(game, "WorldOverhaul");
            string Write(string relative, string text, Encoding? encoding = null) {
                string path = Path.Combine(runtime, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false)); return path;
            }
            string injector = Write("config/launcher/settings.ini", "release_branch=beta\nis_dev=1\ndll_allowed=1\nui_mode=content_editor\nlanguage=en\nversion_url=https://fixtures.example.test/version.json\n");
            Write("navigation.ini", "$PAGE home|root|Home|\n$PAGE workshop|root|Workshop|\n$PAGE settings|root|Settings|\n" +
                "$PAGE screenshots|root|Screenshots|\n$PAGE diagnostics|root|Diagnostics|\n$PAGE bugreport|root|Bug report|\n$PAGE extra|root|Extra|\n");
            string registry = Write("wo_packages.ini", "[component.weather]\nbinary=bin/wo_weather.dll\nenabled=0\n[component.bad]\nbinary=bin/wo_bad.dll\nenabled=1\n[component.diagnostics]\nbinary=bin/wo_diagnostics.dll\nenabled=1\n[component.dronecam]\nbinary=bin/wo_dronecam.dll\nenabled=1\n[component.infrastructure]\nbinary=bin/wo_infrastructure.dll\nenabled=1\n[component.core]\nbinary=bin/wo_core.dll\nenabled=1\n[component.future]\nbinary=bin/wo_future.dll\nenabled=1\n[component.easy_start]\nbinary=bin/wo_easy_start.dll\nenabled=1\n");
            Directory.CreateDirectory(Path.Combine(runtime, "bin"));
            foreach (string id in new[]{"weather", "bad", "diagnostics", "dronecam", "infrastructure", "core", "alpha", "zulu", "easy_start"})
                File.WriteAllBytes(Path.Combine(runtime, "bin", "wo_" + id + ".dll"), DllModsTests.DescriptorImageFixture(id));
            Write("config/diagnostics/settings.ini", "agent=off\nperformance_display=off\nperformance_log=off\n");
            const string workshopPage = "https://steamcommunity.com/sharedfiles/filedetails/?id=8765";
            Write("config/diagnostics/worldOverhaul.ini", "name=\"Performance tools\"\ndescription=\"Track performance in game.\"\n"
                + "page=\"" + workshopPage + "\"\nmenuFile=config/diagnostics/custom.menu\ndllFile=bin/wo_diagnostics.dll\n");
            var diagnosticsMenu = Write("config/diagnostics/custom.menu", "");
            using (var publishedMenu = typeof(ComponentConfigMenus).Assembly.GetManifestResourceStream("WorldOverhaul.Diagnostics.menu")!)
            using (var copy = File.Create(diagnosticsMenu)) publishedMenu.CopyTo(copy);
            Write("config/easy_start/worldOverhaul.ini", "name=Unlisted card\ndllFile=bin/wo_easy_start.dll\n");
            Write("config/weather/worldOverhaul.ini", "name=Weather\ndllFile=bin/wo_weather.dll\nmenuFile=bin/weather.menu\npage=https://example.test/weather\n");
            Write("config/bad/worldOverhaul.ini", "name=Invalid card\ndllFile=bin/wo_core.dll\n");
            const string descriptor = "$HEADER \"Weather\"\n$FILE \"settings.ini\"\n$SECTION \"Starting conditions\"\nYour name\nname=[TEXTBOX]\nStarting year\nyear=[NUMBER:1900:2100]\n";
            string menu = Write("bin/weather.menu", descriptor);
            Write("bin/core.menu", descriptor);
            Write("bin/infrastructure.menu", descriptor);
            Write("bin/bad.menu", "$BROKEN \"no\"\n");
            const string original = "; preserve me\r\nname=Alice\r\nyear=1930\r\nunrelated=keep\r\n";
            string settings = Write("config/weather/settings.ini", original, new UTF8Encoding(true));
            byte[] registryBytes = File.ReadAllBytes(registry), originalBytes = File.ReadAllBytes(settings);
            SelfTests.SuppressRemoteFeeds = true;
            SelfTests.SuppressSteamRefresh = true;
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            var window = new MainWindow(game, launcherOnly: true); window.Show(); Dispatcher.UIThread.RunJobs();
            int checks = 0;
            void Check(bool condition, string message) { checks++; if (!condition) throw new Exception(message); }
            T Find<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(x => x.Name == name);
            bool TextContains(string text) => window.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text?.Contains(text, StringComparison.OrdinalIgnoreCase) == true);
            void Click(string name) { Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
            void Toggle(string id) {
                var toggle = Find<ToggleSwitch>("ComponentEnabled_" + id);
                toggle.IsChecked = toggle.IsChecked != true;
                Dispatcher.UIThread.RunJobs();
            }
            string? PageLink(string id) => ToolTip.GetTip(Find<Button>("ComponentPage_" + id)) as string;
            void Back() { window.GetVisualDescendants().OfType<Button>().Single(x => x.Content is "Back").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
            ModConfigPageView View() => window.GetVisualDescendants().OfType<ModConfigPageView>().Single();
            string? Route() => (string?)typeof(MainWindow).GetField("currentPage", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window);
            void Open(string id = "weather") { window.Navigate("mod_config_" + id); Dispatcher.UIThread.RunJobs(); }
            void Confirm(string choice) {
                var dialog = window.OwnedWindows.Single(x => x.Title == "Unsaved changes");
                dialog.GetVisualDescendants().OfType<Button>().Single(x => x.Content?.ToString() == choice).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            void Capture(string name) { using var image = new RenderTargetBitmap(new PixelSize(1200, 900), new Vector(96, 96)); image.Render(window); image.Save(Path.Combine(output, name + ".png")); }
            string[] ComponentRoutes(Window host) => host.GetVisualDescendants().OfType<Border>().Single(x => x.Name == "NavigationGroup_components")
                .GetVisualDescendants().OfType<Button>().Select(button => button.Name ?? "").ToArray();
            string[] ListedComponents(Window host) => host.GetVisualDescendants().OfType<Border>()
                .Where(card => card.Name?.StartsWith("OtherComponentCard_", StringComparison.Ordinal) == true)
                .Select(card => card.Name!["OtherComponentCard_".Length..]).ToArray();
            string[] standardRoutes = ["Navigation_core", "Navigation_infrastructure", "Navigation_other_components", "Navigation_dll_mods"];
            void Refresh(InjectorVersionInfo feed) {
                typeof(MainWindow).GetMethod("UpdateSidebarCatalogue", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [feed]);
                Dispatcher.UIThread.RunJobs();
            }
            Click("Navigation_other_components");
            Check(Find<TextBlock>("NavigationStatus_other_components").Text == "Catalogue unavailable" && ListedComponents(window).Length == 0,
                "Local registrations should not be shown in Other before the first catalogue is available.");
            Refresh(CatalogueFeed(["weather"], ["weather", "alpha", "bad", "future"]));
            Check(ComponentRoutes(window).SequenceEqual(standardRoutes), "Incorrect order for the Beta Components group.");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(button => button.Name?.StartsWith("Navigation_mod_config_") == true),
                "A component settings shortcut leaked into the sidebar.");
            void CheckRow(string route, string name, string state) {
                var button = Find<Button>("Navigation_" + route);
                var labels = (button.Content as StackPanel)?.Children.OfType<TextBlock>().ToArray();
                Check(labels is { Length: 2 } && labels[0].Text == name && labels[1].Name == "NavigationStatus_" + route
                    && labels[1].Text == state, $"Expected sidebar row {name} with state {state}.");
            }
            CheckRow("core", "Core", "Enabled");
            CheckRow("infrastructure", "Infrastructure", "Enabled");
            CheckRow("other_components", "Other", "3 of 6 enabled");
            CheckRow("dll_mods", "Third-party DLLs", "1 enabled");
            Click("Navigation_other_components");
            Check(ListedComponents(window).SequenceEqual(["dronecam", "diagnostics", "alpha", "bad", "future", "weather"]),
                "Other must list only the remaining Beta catalogue components, including missing registrations and DLLs.");
            Check(TextContains("Performance tools") && TextContains("Track performance in game.") &&
                !TextContains("Unlisted card") && !TextContains("Invalid card") &&
                Find<Button>("ComponentPage_diagnostics").Content is "View page" &&
                PageLink("diagnostics") == workshopPage && PageLink("weather") == "https://example.test/weather",
                "The card used the wrong label, description or absolute page URL.");
            foreach (string id in ListedComponents(window))
                Check(Find<TextBlock>("OtherComponentStatus_" + id).Text == (id is "dronecam" or "diagnostics" or "bad" ? "Enabled" : "Disabled"),
                    "Incorrect component state for " + id);
            foreach (string id in ListedComponents(window)) {
                var card = Find<Border>("OtherComponentCard_" + id);
                Check(Find<Image>("ComponentLogo_" + id).Source != null, "Missing component logo or fallback for " + id);
                var toggle = Find<ToggleSwitch>("ComponentEnabled_" + id);
                Check(toggle.IsEnabled == (id is not ("alpha" or "future")) &&
                    toggle.IsChecked == (id is "dronecam" or "diagnostics" or "bad"),
                    "Incorrect activation availability for " + id);
                Check(toggle.TranslatePoint(new Point(0, 0), card) is { } position &&
                    position.Y <= 24 && position.X + toggle.Bounds.Width >= card.Bounds.Width - 24,
                    "Activation switch is not at the top right of " + id);
                Check(card.GetVisualDescendants().OfType<Button>().Any(b => b.Content is "Settings") ==
                    (id is "dronecam" or "diagnostics" or "bad" or "weather"), "Settings visibility does not match the menu for " + id);
            }
            Capture("other-components");
            Toggle("dronecam");
            CheckRow("other_components", "Other", "2 of 6 enabled");
            Check(Route() == "other_components" && Find<TextBlock>("OtherComponentStatus_dronecam").Text == "Disabled",
                "The Dronecam card did not refresh after disabling it.");
            Toggle("weather");
            CheckRow("other_components", "Other", "3 of 6 enabled");
            Check(Find<ToggleSwitch>("ComponentEnabled_weather").IsChecked == true, "A custom catalogue component could not be enabled.");
            Toggle("weather");
            Toggle("dronecam");
            CheckRow("other_components", "Other", "3 of 6 enabled");
            Open("future");
            Check(Find<TextBlock>("ComponentConfigUnavailable") != null && !window.GetVisualDescendants().OfType<ToggleSwitch>().Any(),
                "A missing DLL should open a read-only component page.");
            Back(); Check(Route() == "other_components", "A missing component should return to Other.");
            Click("Navigation_workshop"); Check(Route() == "workshop", "Workshop button did not open Workshop.");
            Click("Navigation_home"); Check(Route() == "home", "Home button did not return to Home.");
            Capture("catalogue-sidebar");
            var support = Find<Border>("NavigationGroup_settings").GetVisualDescendants().OfType<Button>().Select(button => button.Name).ToHashSet();
            Check(support.IsSupersetOf(["Navigation_settings", "Navigation_get_help", "Navigation_bugreport"]) && !support.Contains("Navigation_dll_mods"),
                "Settings & support should contain its utilities and leave Third-party DLLs under Components.");
            Click("Navigation_dll_mods"); Check(Route() == "dll_mods", "Third-party DLLs did not open from Components.");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(button => button.Name is "Navigation_screenshots" or "Navigation_diagnostics") &&
                Find<Button>("Navigation_extra") != null, "Hidden shortcuts reappeared under Other, or the custom route disappeared.");
            Click("Navigation_get_help");
            var helpTitle = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("heading") && t.Text == "Get help");
            Check(Route() == "get_help" && helpTitle.Parent is StackPanel { Children.Count: 1 }, "Get help should contain just its heading.");
            Click("Navigation_bugreport");
            Check(Route() == "bugreport" && Find<TextBox>("BugDescription") != null &&
                window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Classes.Contains("heading") && t.Text == "Report a bug"), "Report a bug did not open the existing form.");
            Check(window.GetVisualDescendants().OfType<Button>().Where(x => x.Name?.StartsWith("Navigation_") == true).GroupBy(x => x.Name).All(group => group.Count() == 1), "Sidebar has duplicate routes.");
            Check(Find<Button>("Navigation_core") != null && Find<Button>("Navigation_infrastructure") != null, "Built-in pages lost.");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(x => x.Name is "Navigation_mod_config_core" or "Navigation_mod_config_infrastructure"), "Built-in component routes were duplicated by discovered DLLs.");
            Open("alpha"); Check(Find<TextBlock>("ComponentConfigUnavailable") != null && !window.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Name == "ComponentConfigMenuError"), "Component without a descriptor should show information, not an error.");
            Back(); Check(Route() == "other_components", "Informational component Back did not return to Other.");
            Open("diagnostics");
            Check(new[]{ "ModConfig_performance_display","ModConfig_performance_log","ModConfig_agent" }.All(name =>
                window.GetVisualDescendants().OfType<CheckBox>().Any(box => box.Name == name && box.IsChecked == false)),
                "Registered Diagnostics did not show all three settings from its package menu.");
            Back(); Check(Route() == "other_components", "Built-in Diagnostics Back did not return to Other.");
            UiAudience.SetCurrentMode(LauncherMode.ContentCreator);
            foreach (string owner in new[] { "core", "infrastructure" }) {
                Open(owner); _ = View(); Back();
                Check(Route() == owner, "Nested component Back did not return to " + owner + ".");
            }
            Open(); Check(TextContains("component is disabled"), "Disabled component explanation missing.");
            Check(Find<TextBox>("ModConfig_name").Text == "Alice" && !View().HasUnsavedChanges, "Wrong config root or dirty-on-open.");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(x => x.Content is "Save" or "Cancel"), "Configuration exposed Save or Cancel.");
            Check(File.ReadAllBytes(settings).SequenceEqual(originalBytes), "Opening wrote settings."); Capture("component-settings");
            Find<TextBox>("ModConfig_name").Text = "Bob"; Dispatcher.UIThread.RunJobs();
            Back();
            byte[] saved = [..new UTF8Encoding(true).GetPreamble(), ..Encoding.UTF8.GetBytes(original.Replace("Alice", "Bob"))];
            Check(Route() == "other_components" && File.ReadAllBytes(settings).SequenceEqual(saved), "Back did not flush valid edits with preserved BOM and settings.");
            Open(); Check(Find<TextBox>("ModConfig_name").Text == "Bob", "Saved value did not reopen.");
            Find<TextBox>("ModConfig_name").Text = "Discard me ; invalid"; Dispatcher.UIThread.RunJobs(); Back();
            Confirm("Keep editing"); Check(Find<TextBox>("ModConfig_name").Text == "Discard me ; invalid", "Keep editing discarded invalid input.");
            Back(); Confirm("Discard changes"); Open();
            Check(Find<TextBox>("ModConfig_name").Text == "Bob" && File.ReadAllBytes(settings).SequenceEqual(saved), "Invalid input was saved or not discarded.");
            Find<TextBox>("ModConfig_name").Text = "blocked"; Dispatcher.UIThread.RunJobs();
            var busy = typeof(MainWindow).GetField("busy", BindingFlags.Instance | BindingFlags.NonPublic)!;
            busy.SetValue(window, true);
            try { Check(!View().Autosave.Flush() && File.ReadAllBytes(settings).SequenceEqual(saved) && TextContains("preparation to finish"), "Busy autosave was not blocked."); }
            finally { busy.SetValue(window, false); }
            File.AppendAllText(menu, "# changed while open\n");
            Check(!View().Autosave.Flush() && File.ReadAllBytes(settings).SequenceEqual(saved) && TextContains("menu changed"), "Changed descriptor was not rejected.");
            window.Navigate("home"); Dispatcher.UIThread.RunJobs(); Confirm("Discard changes");
            Open("bad"); Check(Find<TextBlock>("ComponentConfigMenuError").Text!.Contains("bad.menu:1:"), "Broken menu lacks source diagnostic."); Capture("invalid-menu");
            Open(); Check(Find<TextBox>("ModConfig_name").Text == "Bob", "Broken menu prevented valid page.");
            File.Delete(menu); Open(); Check(Find<TextBlock>("ComponentConfigMenuError") != null, "Deleted menu not rejected on reopen.");
            Write("bin/weather.menu", descriptor);
            Click("Navigation_settings");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(b => b.Content is "Component diagnostics" or "Refresh component pages"),
                "Component controls appeared on launcher Settings.");
            Check(!TextContains("Development mode preserves"), "Development-mode text appeared on launcher Settings.");
            Click("Navigation_other_components");
            Click("OpenOtherComponent_diagnostics");
            Check(Route() == "mod_config_diagnostics" && Find<Button>("SettingsBack") != null, "Diagnostics no longer opens from Components.");
            Back();
            Check(File.ReadAllBytes(registry).SequenceEqual(registryBytes), "UI edited component registration.");
            Open(); Find<TextBox>("ModConfig_name").Text = "Carla"; Dispatcher.UIThread.RunJobs(); window.Close(); Dispatcher.UIThread.RunJobs();
            byte[] savedOnClose = [..new UTF8Encoding(true).GetPreamble(), ..Encoding.UTF8.GetBytes(original.Replace("Alice", "Carla"))];
            Check(!window.IsVisible && File.ReadAllBytes(settings).SequenceEqual(savedOnClose), "Close did not flush valid settings.");
            File.WriteAllText(injector, File.ReadAllText(injector).Replace("release_branch=beta", "release_branch=stable").Replace("is_dev=1", "is_dev=0"));
            window = new MainWindow(game, launcherOnly: true); window.Show(); Dispatcher.UIThread.RunJobs();
            UiAudience.SetCurrentMode(LauncherMode.Player);
            Check(ComponentRoutes(window).SequenceEqual(standardRoutes), "Stable should have the same four component buttons.");
            CheckRow("other_components", "Other", "2 of 3 enabled");
            CheckRow("dll_mods", "Third-party DLLs", "3 enabled");
            Check(Find<Button>("Navigation_other_components").IsEffectivelyVisible, "Player cannot see Other.");
            Click("Navigation_other_components");
            Check(ListedComponents(window).SequenceEqual(["dronecam", "diagnostics", "weather"]), "Beta-only components leaked into Stable.");
            Check(PageLink("diagnostics") == workshopPage, "Switching branches changed the INI's page URL.");
            Click("OpenOtherComponent_weather");
            Check(Find<TextBox>("ModConfig_name").Text == "Carla", "Stable did not reopen the saved component settings after switching from Beta.");
            Check(File.ReadAllBytes(settings).SequenceEqual(savedOnClose), "Stable branch navigation changed component settings.");
            var minimal = CatalogueFeed(null, null);
            var stableComponents = minimal.Branches!["stable"];
            stableComponents.Remove("dronecam");
            stableComponents.Remove("diagnostics");
            Refresh(minimal);
            CheckRow("other_components", "Other", "0 of 0 enabled");
            Check(Route() == "other_components" && ListedComponents(window).Length == 0 && TextContains("no other components"),
                "Removing an open component from the catalogue should return to an empty Other list.");
            Write("bin/dronecam.menu", "$HEADER \"Camera settings\"\n$FILE \"settings.ini\"\nRoute name\nroute=[TEXTBOX]\n");
            var refreshed = CatalogueFeed(null, null);
            var components = refreshed.Branches!["stable"];
            var camera = components["dronecam"];
            components.Remove("dronecam");
            components.Add("droneCam", camera);
            Refresh(refreshed);
            CheckRow("other_components", "Other", "2 of 2 enabled");
            Check(ListedComponents(window).SequenceEqual(["droneCam", "diagnostics"]), "The open Other list did not refresh.");
            Click("OpenOtherComponent_droneCam");
            Check(Route() == "mod_config_droneCam" && Find<Button>("Navigation_other_components").Classes.Contains("selected")
                && Find<TextBox>("ModConfig_route") != null, "Dronecam settings lost their menu or sidebar selection.");
            Back(); Check(Route() == "other_components", "Dronecam did not return to Other.");
            File.AppendAllText(registry, "[component.worldlight]\nbinary=bin/wo_worldlight.dll\nenabled=0\n");
            Write("bin/wo_worldlight.dll", "inert fixture");
            string lightSettings = Write("config/worldlight/settings.ini", "oldEraLimiter=50\nfarlightMaxStrength=300000\n");
            Write("config/worldlight/worldOverhaul.ini", "name=WorldLight\nicon=vfx/worldlight/custom.png\ndllFile=bin/wo_worldlight.dll\n"
                + "menuFile=config/worldlight/worldlight.menu\npage=\"\"\n");
            string lightMenu = Write("config/worldlight/worldlight.menu", "");
            using (var publishedMenu = typeof(ComponentConfigMenus).Assembly.GetManifestResourceStream("WorldOverhaul.WorldLight.menu")!)
            using (var copy = File.Create(lightMenu)) publishedMenu.CopyTo(copy);
            string logoPath = Write("vfx/worldlight/custom.png", "");
            using (var logo = Avalonia.Platform.AssetLoader.Open(new Uri("avares://WorldOverhaul.Injector/assets/worldoverhaullogo.png")))
            using (var target = File.Create(logoPath)) logo.CopyTo(target);
            Refresh(CatalogueFeed(["worldlight"], null));
            CheckRow("other_components", "Other", "2 of 3 enabled");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(link => link.Name == "ComponentPage_worldlight"),
                "A blank page advertised a link.");
            Check(Find<Image>("ComponentLogo_worldlight").Source is { } icon && !ReferenceEquals(icon, Find<Image>("SidebarLogo").Source)
                && Find<ToggleSwitch>("ComponentEnabled_worldlight").IsChecked == false, "WorldLight did not use its installed logo and activation flag.");
            Click("OpenOtherComponent_worldlight");
            Check(Find<Slider>("ModConfig_farlightMaxStrength_Slider").Maximum == 300000 &&
                Find<Slider>("ModConfig_oldEraLimiter_Slider").Value == 50, "WorldLight did not show its strength and era settings.");
            Find<Slider>("ModConfig_oldEraLimiter_Slider").Value = 30;
            Back();
            Check(File.ReadAllText(lightSettings) == "oldEraLimiter=30\nfarlightMaxStrength=300000\n" &&
                Find<ToggleSwitch>("ComponentEnabled_worldlight").IsChecked == false, "Editing WorldLight changed its activation or other settings.");
            window.Close();
            string result = $"PASS: {checks} assertions covering catalogue sidebar rows and states, branch selection, launcher utilities, component settings, autosave and conflicts.";
            File.WriteAllText(Path.Combine(output, "results.txt"), result); Console.WriteLine(result); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
