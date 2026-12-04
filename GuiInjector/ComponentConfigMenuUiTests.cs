using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Reflection;
using System.Text;

namespace WorldOverhaul.Injector;

internal static class ComponentConfigMenuUiTests
{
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
            string injector = Write("config/launcher/settings.ini", "release_branch=experimental\nis_dev=1\nui_mode=content_editor\nlanguage=en\n");
            Write("navigation.ini", "$PAGE home|root|Home|\n$PAGE workshop|root|Workshop|\n$PAGE settings|root|Settings|\n" +
                "$PAGE screenshots|root|Screenshots|\n$PAGE diagnostics|root|Diagnostics|\n$PAGE bugreport|root|Bug report|\n$PAGE extra|root|Extra|\n");
            string registry = Write("wo_packages.ini", "[component.easy_start]\nbinary=bin-exp/wo_easystart.dll\nenabled=0\n[component.bad]\nbinary=bin-exp/bad.dll\nenabled=1\n[component.diagnostics]\nbinary=bin-exp/wo_diagnostics.dll\nenabled=1\n[component.dronecam]\nbinary=bin-exp/wo_dronecam.dll\nenabled=1\n[component.infrastructure]\nbinary=bin-exp/wo_infrastructure.dll\nenabled=1\n[component.core]\nbinary=bin-exp/wo_core.dll\nenabled=1\n");
            foreach (string binary in new[]{"wo_easystart", "bad", "wo_diagnostics", "wo_dronecam", "wo_infrastructure", "wo_core", "alpha", "zulu"})
                Write("bin-exp/" + binary + ".dll", "inert fixture, never executed");
            Write("config/diagnostics/settings.ini", "agent=off\nperformance_display=off\nperformance_log=off\n");
            const string descriptor = "$HEADER \"Different descriptor title\"\n$FILE \"settings.ini\"\n$SECTION \"Starting conditions\"\nYour name\nname=[TEXTBOX]\nStarting year\nyear=[NUMBER:1900:2100]\n";
            string menu = Write("bin-exp/easy_start.menu", descriptor);
            Write("bin-exp/core.menu", descriptor);
            Write("bin-exp/infrastructure.menu", descriptor);
            Write("bin-exp/bad.menu", "$BROKEN \"no\"\n");
            const string original = "; preserve me\r\nname=Alice\r\nyear=1930\r\nunrelated=keep\r\n";
            string settings = Write("config/easy_start/settings.ini", original, new UTF8Encoding(true));
            byte[] registryBytes = File.ReadAllBytes(registry), originalBytes = File.ReadAllBytes(settings);
            SelfTests.SuppressRemoteFeeds = true;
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
            void Open(string id = "easy_start") { window.Navigate("mod_config_" + id); Dispatcher.UIThread.RunJobs(); }
            void Confirm(string choice) {
                var dialog = window.OwnedWindows.Single(x => x.Title == "Unsaved changes");
                dialog.GetVisualDescendants().OfType<Button>().Single(x => x.Content?.ToString() == choice).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            void Capture(string name) { using var image = new RenderTargetBitmap(new PixelSize(1200, 900), new Vector(96, 96)); image.Render(window); image.Save(Path.Combine(output, name + ".png")); }
            string[] ComponentRoutes(Window host) => host.GetVisualDescendants().OfType<Border>().Single(x => x.Name == "NavigationGroup_core")
                .GetVisualDescendants().OfType<Button>().Select(button => button.Name ?? "").ToArray();
            string[] expectedRoutes = ["Navigation_core", "Navigation_infrastructure", "Navigation_mod_config_dronecam", "Navigation_mod_config_diagnostics", "Navigation_mod_config_easy_start", "Navigation_mod_config_alpha", "Navigation_mod_config_bad", "Navigation_mod_config_zulu"];
            Check(ComponentRoutes(window).SequenceEqual(expectedRoutes), "Physical components are missing, duplicated or in the wrong fixed/alphabetical order.");
            var support = Find<Border>("NavigationGroup_settings").GetVisualDescendants().OfType<Button>();
            Check(support.Select(button => button.Content as string).SequenceEqual(["Settings", "Get help", "Report a bug"]), "Wrong Settings & support buttons or order.");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(button => button.Name is "Navigation_screenshots" or "Navigation_diagnostics") &&
                Find<Button>("Navigation_extra") != null, "Hidden shortcuts reappeared under Other, or the custom route disappeared.");
            Click("Navigation_get_help");
            var helpTitle = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("heading") && t.Text == "Get help");
            Check(Route() == "get_help" && helpTitle.Parent is StackPanel { Children.Count: 1 }, "Get help should contain just its heading.");
            Click("Navigation_bugreport");
            Check(Route() == "bugreport" && Find<TextBox>("BugDescription") != null &&
                window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Classes.Contains("heading") && t.Text == "Report a bug"), "Report a bug did not open the existing form.");
            Check(window.GetVisualDescendants().OfType<Button>().Where(x => x.Name?.StartsWith("Navigation_") == true).GroupBy(x => x.Name).All(group => group.Count() == 1), "Sidebar has duplicate routes.");
            Check(Find<Button>("Navigation_mod_config_easy_start").Content?.ToString() == "Easy Start", "Known component label did not override its descriptor title.");
            Check(Find<Button>("Navigation_core") != null && Find<Button>("Navigation_infrastructure") != null, "Built-in pages lost.");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(x => x.Name is "Navigation_mod_config_core" or "Navigation_mod_config_infrastructure"), "Built-in component routes were duplicated by discovered DLLs.");
            Open("alpha"); Check(Find<TextBlock>("ComponentConfigUnavailable") != null && !window.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Name == "ComponentConfigMenuError"), "Component without a descriptor should show information, not an error.");
            Back(); Check(Route() == "home", "Informational component Back did not return to Home.");
            Open("diagnostics"); Check(window.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == "Diagnostics") && !window.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Name is "ComponentConfigMenuError" or "ComponentConfigUnavailable"), "Diagnostics did not use its built-in settings fallback.");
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
            Write("bin-exp/easy_start.menu", descriptor);
            Click("Navigation_settings");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(b => b.Content is "Component diagnostics" or "Refresh component pages"),
                "Component controls appeared on launcher Settings.");
            Check(!TextContains("Development mode preserves"), "Development-mode text appeared on launcher Settings.");
            Click("Navigation_mod_config_diagnostics");
            Check(Route() == "mod_config_diagnostics" && Find<Button>("SettingsBack") != null, "Diagnostics no longer opens from Components.");
            Back();
            File.Delete(Path.Combine(runtime,"bin-exp/zulu.dll"));
            Check(File.ReadAllBytes(registry).SequenceEqual(registryBytes), "UI edited component registration.");
            Open(); Find<TextBox>("ModConfig_name").Text = "Carla"; Dispatcher.UIThread.RunJobs(); window.Close(); Dispatcher.UIThread.RunJobs();
            byte[] savedOnClose = [..new UTF8Encoding(true).GetPreamble(), ..Encoding.UTF8.GetBytes(original.Replace("Alice", "Carla"))];
            Check(!window.IsVisible && File.ReadAllBytes(settings).SequenceEqual(savedOnClose), "Close did not flush valid settings.");
            File.WriteAllText(injector, File.ReadAllText(injector).Replace("release_branch=experimental", "release_branch=stable"));
            var stable = new MainWindow(game, launcherOnly: true); stable.Show(); Dispatcher.UIThread.RunJobs();
            Check(ComponentRoutes(stable).SequenceEqual(expectedRoutes[..^1]), "Stable did not retain the physical DLL inventory and its ordering.");
            stable.Navigate("mod_config_easy_start"); Dispatcher.UIThread.RunJobs();
            Check(stable.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Name == "ComponentConfigUnavailable") && !stable.GetVisualDescendants().OfType<Control>().Any(x => x.Name is "ModConfig_name" or "ComponentConfigMenuError"), "Stable exposed descriptor editing or treated the informational page as an error.");
            Check(File.ReadAllBytes(settings).SequenceEqual(savedOnClose), "Stable branch navigation changed component settings.");
            stable.Close();
            string result = $"PASS: {checks} component menu UI assertions, physical inventory/order, launcher Settings, fallback pages, Back/close autosave, discard, conflicts and Stable descriptor isolation.";
            File.WriteAllText(Path.Combine(output, "results.txt"), result); Console.WriteLine(result); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
