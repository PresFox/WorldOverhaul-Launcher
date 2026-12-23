using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Reflection;
using System.Text;

namespace WorldOverhaul.Injector;

internal static class OptionalComponentSettingsTests
{
    private const string Registry = "# Preserve registry comments and layout\r\n[loader]\r\ndebugMode=1\r\n\r\n"
        + "[component.core]\r\nbinary=bin/wo_core.dll\r\nloadOrder=0\r\nenabled=1\r\n\r\n"
        + "[component.dronecam]\r\nbinary=bin/wo_dronecam.dll\r\ndelay=3\r\nloadOrder=60\r\n  enabled = 1\r\n\r\n"
        + "[component.diagnostics]\r\nbinary=bin/wo_diagnostics.dll\r\nloadOrder=30\r\nenabled=0\r\n";
    private const string DiagnosticsSettings = "# Preserve diagnostics comments\r\nagent=off\r\nperformance_display = off # keep inline note\r\nperformance_log=on\r\nunrelated=keep\r\n";

    internal static int Run(string[] args)
    {
        MainWindow? window = null;
        bool feedsSuppressed = SelfTests.SuppressRemoteFeeds;
        try
        {
            string output = Path.GetFullPath(Program.Argument(args, "--output") ?? throw new ArgumentException("--output required"));
            string fixture = Path.Combine(output, "optional-components-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(fixture);
            string menuPath = DescriptorPath(args);
            byte[] descriptor = File.ReadAllBytes(menuPath);
            int checks = 0;
            void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
            void Reject(Action action, string message)
            {
                checks++;
                try { action(); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { return; }
                throw new Exception("Accepted: " + message);
            }
            string Write(string root, string relative, string contents, bool bom = false)
            {
                string path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, contents, new UTF8Encoding(bom));
                return path;
            }
            string Runtime(string name)
            {
                string root = Path.Combine(fixture, name, "WorldOverhaul");
                Write(root, "wo_packages.ini", Registry, bom: true);
                foreach (string component in new[] { "core", "dronecam", "diagnostics" })
                    Write(root, "bin/wo_" + component + ".dll", "inert fixture, never loaded or executed");
                return root;
            }
            static byte[] WithBom(string text) => [..new UTF8Encoding(true).GetPreamble(), ..Encoding.UTF8.GetBytes(text)];

            if (Program.Argument(args, "--menu-path") == null) {
                string distribution = Directory.GetParent(Path.GetDirectoryName(menuPath)!)!.FullName;
                string cardsRoot = Path.Combine(fixture, "workshop-cards", "WorldOverhaul");
                foreach (string id in new[] { "dronecam", "diagnostics", "worldlight" }) {
                    string relative = $"config/{id}/worldOverhaul.ini";
                    Write(cardsRoot, relative, File.ReadAllText(Path.Combine(distribution, relative)));
                    var card = ComponentCardInfo.Read(cardsRoot, id, $"bin/wo_{id}.dll")
                        ?? throw new Exception("Missing distribution card for " + id);
                    Check(card.Description.Length > 0 && card.Icon.StartsWith($"vfx/{id}/", StringComparison.Ordinal)
                        && (id == "worldlight" ? card.Page == null : card.Page is { IsAbsoluteUri: true }),
                        "Invalid distributed card for " + id);
                    Check(card.MenuFile == $"config/{id}/{id}.menu",
                        "Wrong distributed menu for " + id);
                }
            }

            string runtime = Runtime("switch-model");
            string registryPath = Path.Combine(runtime, "wo_packages.ini");
            byte[] original = File.ReadAllBytes(registryPath);
            byte[] disabled = WithBom(Registry.Replace("  enabled = 1", "  enabled = 0"));
            string[] catalogue = ["core", "infrastructure", "dronecam", "diagnostics"];
            var session = ComponentSwitches.OpenOptional(runtime, "Dronecam", catalogue);
            Check(session.Enabled && File.ReadAllBytes(registryPath).SequenceEqual(original), "Opening the switch changed the registry or read the wrong enabled state.");
            session.Save(false);
            Check(!session.Enabled && File.ReadAllBytes(registryPath).SequenceEqual(disabled), "Disabling lost BOM, comments, layout or unrelated flags.");
            Check(!ComponentSwitches.OpenOptional(runtime, "dronecam", catalogue).Enabled, "Disabled state did not reopen.");
            session.Save(false);
            Check(File.ReadAllBytes(registryPath).SequenceEqual(disabled), "Repeated disabled save changed the registry.");
            session.Save(true);
            Check(session.Enabled && File.ReadAllBytes(registryPath).SequenceEqual(original), "Re-enabling did not restore the original registry bytes.");
            Check(!Directory.Exists(Path.Combine(runtime, "config", "dronecam")), "Component switch created Dronecam configuration.");

            File.AppendAllText(registryPath, "# external edit\r\n", new UTF8Encoding(false));
            byte[] external = File.ReadAllBytes(registryPath);
            Reject(() => session.Save(false), "stale registry snapshot");
            Check(session.Enabled && File.ReadAllBytes(registryPath).SequenceEqual(external), "Conflict changed enabled state or overwrote external content.");
            Reject(() => ComponentSwitches.OpenOptional(runtime, "Core", catalogue), "switching required Core");
            Reject(() => ComponentSwitches.OpenOptional(runtime, "Infrastructure", catalogue), "switching Infrastructure");
            Reject(() => ComponentSwitches.OpenOptional(runtime, "diagnostics", ["core"]), "switching a registration outside the catalogue");
            string missing = Runtime("missing-binary");
            var beforeRemoval = ComponentSwitches.OpenOptional(missing, "dronecam", catalogue);
            File.Delete(Path.Combine(missing, "bin", "wo_dronecam.dll"));
            Reject(() => ComponentSwitches.OpenOptional(missing, "dronecam", catalogue), "opening with missing DLL");
            Reject(() => beforeRemoval.Save(false), "saving after DLL removal");
            Check(File.ReadAllBytes(Path.Combine(missing, "wo_packages.ini")).SequenceEqual(original), "Missing-DLL rejection changed the registry.");

            runtime = Runtime("ui");
            registryPath = Path.Combine(runtime, "wo_packages.ini");
            Write(runtime, "config/launcher/settings.ini", "release_branch=stable\nui_mode=content_editor\nlanguage=en\ndll_allowed=0\n");
            string diagnosticsPath = Write(runtime, "config/diagnostics/settings.ini", DiagnosticsSettings, bom: true);
            File.WriteAllBytes(Path.Combine(runtime, "bin", "diagnostics.menu"), descriptor);
            byte[] diagnosticsBefore = File.ReadAllBytes(diagnosticsPath);
            var diagnostics = ComponentConfigMenus.Open(runtime, "diagnostics");
            Check(diagnostics.Document.Descriptor.Fields.Select(field => field.Key).Order(StringComparer.Ordinal)
                .SequenceEqual(new[] { "agent", "performance_display", "performance_log" }), "Authored Diagnostics menu has unexpected setting keys.");
            Check(diagnostics.Document.Descriptor.Items.Where(item => item.Kind == "SECTION").Select(item => item.Text)
                .SequenceEqual(new[] { "Performance", "Local agent access" }), "Authored Diagnostics fields are not grouped as intended.");
            Check(diagnostics.Document.Value("agent") == "off" && diagnostics.Document.Value("performance_display") == "off"
                && diagnostics.Document.Value("performance_log") == "on", "Diagnostics menu did not read its component settings.");
            Check(File.ReadAllBytes(diagnosticsPath).SequenceEqual(diagnosticsBefore), "Opening Diagnostics wrote settings.");

            SelfTests.SuppressRemoteFeeds = true;
            ComponentConfigMenuUiTests.SeedCatalogue(runtime);
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            window = new MainWindow(Directory.GetParent(runtime)!.FullName, launcherOnly: true);
            window.Show(); Dispatcher.UIThread.RunJobs();
            var host = window;
            const BindingFlags privateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
            var page = (StackPanel)typeof(MainWindow).GetField("page", privateInstance)!.GetValue(host)!;
            var busy = typeof(MainWindow).GetField("busy", privateInstance)!;
            T Find<T>(string name) where T : Control => page.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);
            void Click(string name) {
                host.GetVisualDescendants().OfType<Button>().Single(button => button.Name == name)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            }
            void Open(string id) {
                Click("Navigation_other_components");
                Click("OpenOtherComponent_" + id);
            }
            string? OtherSidebarStatus() => host.GetVisualDescendants().OfType<TextBlock>()
                .Single(text => text.Name == "NavigationStatus_other_components").Text;
            void Toggle(bool enabled) {
                var toggle = Find<ToggleSwitch>("ComponentEnabled_dronecam");
                Check(toggle.IsChecked == !enabled, "The DroneCam toggle showed the wrong state.");
                toggle.IsChecked = enabled;
                Dispatcher.UIThread.RunJobs();
            }
            void Back() { page.GetVisualDescendants().OfType<Button>().Single(x => x.Content is "Back").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
            Click("Navigation_other_components");
            Check(OtherSidebarStatus() == "1 of 2 enabled", "Other did not count the enabled Dronecam registration.");
            Check(Find<ToggleSwitch>("ComponentEnabled_dronecam").IsEnabled && Find<ToggleSwitch>("ComponentEnabled_diagnostics").IsEnabled,
                "The optional components require third-party DLL support.");
            Check(!Find<Border>("OtherComponentCard_dronecam").GetVisualDescendants().OfType<CheckBox>().Any(),
                "DroneCam guidance controls were duplicated on the card.");
            Click("OpenOtherComponent_dronecam");
            Check(Find<CheckBox>("ModConfig_tutorials") is { IsChecked: true, IsThreeState: false }
                && Find<CheckBox>("ModConfig_hints") is { IsChecked: true, IsThreeState: false },
                "The embedded DroneCam menu must default both switches to enabled.");
            Back();
            Check(File.ReadAllBytes(registryPath).SequenceEqual(original), "Opening Dronecam UI changed the registry.");
            Toggle(false);
            Check(OtherSidebarStatus() == "0 of 2 enabled", "Disabling Dronecam did not refresh the Other count.");
            Check(File.ReadAllBytes(registryPath).SequenceEqual(disabled), "UI disable was not saved immediately.");
            Find<ToggleSwitch>("ComponentEnabled_diagnostics").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Check(OtherSidebarStatus() == "1 of 2 enabled" && Find<ToggleSwitch>("ComponentEnabled_diagnostics").IsChecked == true,
                "Changing Dronecam made the Diagnostics card stale.");
            Find<ToggleSwitch>("ComponentEnabled_diagnostics").IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Toggle(true);
            Check(OtherSidebarStatus() == "1 of 2 enabled", "Re-enabling Dronecam did not refresh the Other count.");
            Check(File.ReadAllBytes(registryPath).SequenceEqual(original), "UI re-enable changed unrelated registry content.");
            busy.SetValue(host, true);
            try { Toggle(false); }
            finally { busy.SetValue(host, false); }
            Check(Find<ToggleSwitch>("ComponentEnabled_dronecam").IsChecked == true
                && Find<TextBlock>("ComponentSwitchStatus_dronecam").Text?.Contains("preparation to finish") == true
                && File.ReadAllBytes(registryPath).SequenceEqual(original), "Busy toggle did not roll back without writing.");
            File.AppendAllText(registryPath, "# external UI edit\r\n", new UTF8Encoding(false));
            external = File.ReadAllBytes(registryPath);
            Toggle(false);
            Check(Find<ToggleSwitch>("ComponentEnabled_dronecam").IsChecked == true
                && Find<TextBlock>("ComponentSwitchStatus_dronecam").Text?.Contains("registrations changed") == true
                && File.ReadAllBytes(registryPath).SequenceEqual(external), "UI conflict did not roll back and preserve external edits.");
            Check(!Directory.Exists(Path.Combine(runtime, "config", "dronecam")), "Dronecam UI created settings.ini or a config directory.");

            // Install the Workshop card and menu over an older installation with no settings file.
            const string droneMenu = "config/dronecam/dronecam.menu";
            Write(runtime, "config/dronecam/worldOverhaul.ini",
                $"name=DroneCam\nmenuFile={droneMenu}\ndllFile=bin/wo_dronecam.dll\n");
            string packageMenu = Write(runtime, droneMenu, "");
            using (var publishedMenu = typeof(ComponentConfigMenus).Assembly.GetManifestResourceStream("WorldOverhaul.DroneCam.menu")!)
            using (var copy = File.Create(packageMenu)) publishedMenu.CopyTo(copy);
            typeof(MainWindow).GetMethod("BuildNavigation", privateInstance)!.Invoke(host, null);
            Click("Navigation_other_components");
            Toggle(false);
            byte[] disabledRegistry = File.ReadAllBytes(registryPath);
            string droneSettings = Path.Combine(runtime, "config", "dronecam", "settings.ini");
            Click("OpenOtherComponent_dronecam");
            Check(Find<CheckBox>("ModConfig_tutorials").IsChecked == true && !File.Exists(droneSettings),
                "Opening the Workshop menu created or misread absent settings.");
            Find<CheckBox>("ModConfig_tutorials").IsChecked = false;
            Click("Navigation_home");
            byte[] tutorialsOnly = File.ReadAllBytes(droneSettings);
            Check(File.ReadAllText(droneSettings) == "tutorials=0\n",
                "Changing droneCam tutorials must write only the numeric tutorial row.");
            Open("dronecam");
            Check(Find<CheckBox>("ModConfig_tutorials").IsChecked == false && Find<CheckBox>("ModConfig_hints").IsChecked == true,
                "Dronecam tutorial preference did not reopen independently of hints.");
            Find<CheckBox>("ModConfig_hints").IsChecked = false;
            Click("Navigation_home");
            Check(File.ReadAllBytes(droneSettings).SequenceEqual(tutorialsOnly.Concat(Encoding.UTF8.GetBytes("hints=0\n"))) &&
                File.ReadAllBytes(registryPath).SequenceEqual(disabledRegistry), "Editing hints changed component activation or failed to save.");
            Open("dronecam");
            Check(Find<CheckBox>("ModConfig_tutorials").IsChecked == false && Find<CheckBox>("ModConfig_hints").IsChecked == false,
                "Dronecam did not retain both saved preferences.");
            Back();
            Toggle(true);
            Click("Navigation_home");

            // A Workshop-supplied menu can edit the same file. Each page reopens the latest saved bytes.
            File.AppendAllText(packageMenu, "\nRoute name\nroute=[TEXTBOX]\n");
            typeof(MainWindow).GetMethod("BuildNavigation", privateInstance)!.Invoke(host, null);
            Open("dronecam");
            Check(host.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "Navigation_other_components")
                .Classes.Contains("selected"), "Additional Dronecam settings lost the Other sidebar selection.");
            Find<TextBox>("ModConfig_route").Text = "Evening flight";
            Dispatcher.UIThread.RunJobs();
            Back();
            Click("OpenOtherComponent_dronecam");
            Find<CheckBox>("ModConfig_hints").IsChecked = true;
            Click("Navigation_home");
            Check(CurrentSettingsText.Read(File.ReadAllText(droneSettings), "route") == "Evening flight" &&
                CurrentSettingsText.Read(File.ReadAllText(droneSettings), "hints") == "1" &&
                File.ReadAllBytes(registryPath).SequenceEqual(external), "Dronecam overwrote menu settings or changed registration.");

            const string mixedDroneSettings = "# Keep this comment\r\n  TUTORIALS = 0 \r\ntutorials=1\r\nhints=off\r\n";
            Write(runtime, "config/dronecam/settings.ini", mixedDroneSettings, bom:true);
            Open("dronecam");
            Check(Find<CheckBox>("ModConfig_tutorials").IsChecked == false && Find<CheckBox>("ModConfig_hints").IsChecked == true,
                "Dronecam must use the first tutorial row and default unsupported hint values to enabled.");
            Check(File.ReadAllBytes(droneSettings).SequenceEqual(WithBom(mixedDroneSettings)), "Opening droneCam rewrote the settings.");
            Click("ModConfig_tutorials_Unset");
            Find<CheckBox>("ModConfig_hints").IsChecked = false;
            Click("Navigation_home");
            Check(File.ReadAllBytes(droneSettings).SequenceEqual(WithBom(mixedDroneSettings.Replace(" = 0 ", " = 1 ").Replace("hints=off", "hints=0"))),
                "Dronecam must edit the active rows numerically while preserving comments, BOM, duplicate rows and layout.");

            Open("diagnostics");
            Check(Find<CheckBox>("ModConfig_performance_display").IsChecked == false
                && Find<CheckBox>("ModConfig_performance_log").IsChecked == true
                && Find<CheckBox>("ModConfig_agent").IsChecked == false, "Diagnostics UI did not use the authored descriptor and stored values.");
            Check(!page.GetVisualDescendants().OfType<ModConfigPageView>().Single().HasUnsavedChanges
                && !page.GetVisualDescendants().OfType<Button>().Any(x => x.Content is "Save" or "Cancel"), "Diagnostics was dirty on opening or exposed Save/Cancel.");
            Find<CheckBox>("ModConfig_performance_display").IsChecked = true; Dispatcher.UIThread.RunJobs();
            Back();
            byte[] diagnosticsAfter = WithBom(DiagnosticsSettings.Replace("performance_display = off", "performance_display = on"));
            Check(File.ReadAllBytes(diagnosticsPath).SequenceEqual(diagnosticsAfter), "Diagnostics autosave lost BOM/comments or changed unrelated settings.");
            Check(File.ReadAllBytes(registryPath).SequenceEqual(external), "Diagnostics autosave altered component enabled flags.");
            Open("diagnostics");
            Check(Find<CheckBox>("ModConfig_performance_display").IsChecked == true && !page.GetVisualDescendants().OfType<ModConfigPageView>().Single().HasUnsavedChanges, "Diagnostics change did not reopen cleanly.");
            Check(File.ReadAllBytes(menuPath).SequenceEqual(descriptor), "Tests changed the authored descriptor.");
            host.Close(); Dispatcher.UIThread.RunJobs(); window = null;
            string result = $"PASS: {checks} optional-component assertions. Dronecam activation, independent guidance preferences, and Workshop menu save/reopen. Diagnostics menu save/reopen. Isolated fixtures only.\nMenu: {menuPath}\nFixtures: {fixture}\n";
            File.WriteAllText(Path.Combine(fixture, "results.txt"), result);
            Console.WriteLine(result);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally
        {
            window?.Close();
            SelfTests.SuppressRemoteFeeds = feedsSuppressed;
        }
    }

    private static string DescriptorPath(string[] args)
    {
        if (Program.Argument(args, "--menu-path") is { } explicitPath) return Path.GetFullPath(explicitPath);
        string root = Program.Argument(args, "--source-root") ?? Directory.GetCurrentDirectory();
        foreach (string relative in new[] { "GuiInjector/distribution/bin-exp/diagnostics.menu", "distribution/bin-exp/diagnostics.menu",
                     "WorldOverhaul/src_launcher/GuiInjector/distribution/bin-exp/diagnostics.menu" })
        {
            string candidate = Path.GetFullPath(Path.Combine(root, relative));
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException("Cannot find the authored Diagnostics descriptor. Pass --menu-path or --source-root pointing to src_launcher.");
    }
}
