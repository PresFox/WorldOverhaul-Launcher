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
            string injector = Write("config/launcher/settings.ini", "release_branch=beta\nis_dev=1\ndll_allowed=1\nui_mode=content_editor\nlanguage=en\n");
            Write("navigation.ini", "$PAGE home|root|Home|\n$PAGE workshop|root|Workshop|\n$PAGE settings|root|Settings|\n" +
                "$PAGE screenshots|root|Screenshots|\n$PAGE diagnostics|root|Diagnostics|\n$PAGE bugreport|root|Bug report|\n$PAGE extra|root|Extra|\n");
            string registry = Write("wo_packages.ini", "[component.weather]\nbinary=bin/wo_weather.dll\nenabled=0\n[component.bad]\nbinary=bin/wo_bad.dll\nenabled=1\n[component.diagnostics]\nbinary=bin/wo_diagnostics.dll\nenabled=1\n[component.dronecam]\nbinary=bin/wo_dronecam.dll\nenabled=1\n[component.infrastructure]\nbinary=bin/wo_infrastructure.dll\nenabled=1\n[component.core]\nbinary=bin/wo_core.dll\nenabled=1\n[component.future]\nbinary=bin/wo_future.dll\nenabled=1\n[component.easy_start]\nbinary=bin/wo_easy_start.dll\nenabled=1\n");
            Directory.CreateDirectory(Path.Combine(runtime, "bin"));
            foreach (string id in new[]{"weather", "bad", "diagnostics", "dronecam", "infrastructure", "core", "alpha", "zulu", "easy_start"})
                File.WriteAllBytes(Path.Combine(runtime, "bin", "wo_" + id + ".dll"), DllModsTests.DescriptorImageFixture(id));
            Write("config/diagnostics/settings.ini", "agent=off\nperformance_display=off\nperformance_log=off\n");
            const string descriptor = "$HEADER \"Weather\"\n$FILE \"settings.ini\"\n$SECTION \"Starting conditions\"\nYour name\nname=[TEXTBOX]\nStarting year\nyear=[NUMBER:1900:2100]\n";
            string menu = Write("bin/weather.menu", descriptor);
            Write("bin/core.menu", descriptor);
            Write("bin/infrastructure.menu", descriptor);
            Write("bin/bad.menu", "$BROKEN \"no\"\n");
            const string original = "; preserve me\r\nname=Alice\r\nyear=1930\r\nunrelated=keep\r\n";
            string settings = Write("config/weather/settings.ini", original, new UTF8Encoding(true));
            byte[] registryBytes = File.ReadAllBytes(registry), originalBytes = File.ReadAllBytes(settings);
            SelfTests.SuppressRemoteFeeds = true;
            SeedCatalogue(runtime, ["weather"], ["weather", "alpha", "bad", "future"]);
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            var window = new MainWindow(game, launcherOnly: true); window.Show(); Dispatcher.UIThread.RunJobs();
            int checks = 0;
            void Check(bool condition, string message) { checks++; if (!condition) throw new Exception(message); }
            T Find<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(x => x.Name == name);
            bool TextContains(string text) => window.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text?.Contains(text, StringComparison.OrdinalIgnoreCase) == true);
            void Click(string name) { Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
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
            string[] standardRoutes = ["Navigation_core", "Navigation_infrastructure", "Navigation_mod_config_dronecam", "Navigation_mod_config_diagnostics"];
            Check(ComponentRoutes(window).SequenceEqual(standardRoutes.Concat(["Navigation_mod_config_alpha", "Navigation_mod_config_bad", "Navigation_mod_config_future", "Navigation_mod_config_weather", "Navigation_dll_mods"])),
                "The Beta component group must end with Third-party DLLs after the selected catalogue components.");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(button => button.Name is "Navigation_mod_config_easy_start" or "Navigation_mod_config_zulu"),
                "A local component outside the catalogue leaked into another sidebar group.");
            void CheckRow(string route, string name, string state) {
                var button = Find<Button>("Navigation_" + route);
                var labels = (button.Content as StackPanel)?.Children.OfType<TextBlock>().ToArray();
                Check(labels is { Length: 2 } && labels[0].Text == name && labels[1].Name == "NavigationStatus_" + route
                    && labels[1].Text == state, $"Expected sidebar row {name} with state {state}.");
            }
            CheckRow("mod_config_dronecam", "Dronecam", "Enabled");
            CheckRow("mod_config_weather", "Weather", "Disabled");
            CheckRow("mod_config_alpha", "Alpha", "Disabled");
            CheckRow("mod_config_future", "Future", "Disabled");
            CheckRow("dll_mods", "Third-party DLLs", "1 enabled");
            Click("Navigation_mod_config_dronecam");
            var dronecamSwitch = Find<ToggleSwitch>("ComponentEnabled_dronecam");
            dronecamSwitch.IsChecked = false; Dispatcher.UIThread.RunJobs();
            CheckRow("mod_config_dronecam", "Dronecam", "Disabled");
            dronecamSwitch.IsChecked = true; Dispatcher.UIThread.RunJobs();
            CheckRow("mod_config_dronecam", "Dronecam", "Enabled");
            Click("Navigation_mod_config_future");
            Check(Find<TextBlock>("ComponentConfigUnavailable") != null && !window.GetVisualDescendants().OfType<ToggleSwitch>().Any(),
                "A missing DLL should open a read-only component page.");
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
            Back(); Check(Route() == "home", "Informational component Back did not return to Home.");
            Open("diagnostics");
            Check(new[]{ "ModConfig_performance_display","ModConfig_performance_log","ModConfig_agent" }.All(name =>
                window.GetVisualDescendants().OfType<CheckBox>().Any(box => box.Name == name && box.IsChecked == false)),
                "Registered Diagnostics did not show all three settings from the embedded descriptor.");
            Back(); Check(Route() == "home", "Built-in Diagnostics Back did not return to Home.");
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
            Check(Route() == "home" && File.ReadAllBytes(settings).SequenceEqual(saved), "Back did not flush valid edits with preserved BOM and settings.");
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
            Click("Navigation_mod_config_diagnostics");
            Check(Route() == "mod_config_diagnostics" && Find<Button>("SettingsBack") != null, "Diagnostics no longer opens from Components.");
            Back();
            Check(File.ReadAllBytes(registry).SequenceEqual(registryBytes), "UI edited component registration.");
            Open(); Find<TextBox>("ModConfig_name").Text = "Carla"; Dispatcher.UIThread.RunJobs(); window.Close(); Dispatcher.UIThread.RunJobs();
            byte[] savedOnClose = [..new UTF8Encoding(true).GetPreamble(), ..Encoding.UTF8.GetBytes(original.Replace("Alice", "Carla"))];
            Check(!window.IsVisible && File.ReadAllBytes(settings).SequenceEqual(savedOnClose), "Close did not flush valid settings.");
            File.WriteAllText(injector, File.ReadAllText(injector).Replace("release_branch=beta", "release_branch=stable").Replace("is_dev=1", "is_dev=0"));
            var stable = new MainWindow(game, launcherOnly: true); stable.Show(); Dispatcher.UIThread.RunJobs();
            Check(ComponentRoutes(stable).SequenceEqual(standardRoutes.Concat(["Navigation_mod_config_weather", "Navigation_dll_mods"])),
                "Switching the selected channel to Stable did not remove the Beta-only sidebar entries.");
            Check(stable.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Name == "NavigationStatus_dll_mods").Text == "3 enabled",
                "Stable should count the registered Easy Start, Bad and missing Future DLLs as enabled.");
            stable.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "Navigation_mod_config_weather")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Check(stable.GetVisualDescendants().OfType<TextBox>().Single(x => x.Name == "ModConfig_name").Text == "Carla",
                "Stable did not reopen the saved component settings after switching from Beta.");
            Check(File.ReadAllBytes(settings).SequenceEqual(savedOnClose), "Stable branch navigation changed component settings.");
            stable.Close();
            string result = $"PASS: {checks} assertions covering catalogue sidebar rows and states, branch selection, launcher utilities, component settings, autosave and conflicts.";
            File.WriteAllText(Path.Combine(output, "results.txt"), result); Console.WriteLine(result); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
