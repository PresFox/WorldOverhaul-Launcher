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

            string runtime = Runtime("switch-model");
            string registryPath = Path.Combine(runtime, "wo_packages.ini");
            byte[] original = File.ReadAllBytes(registryPath);
            byte[] disabled = WithBom(Registry.Replace("  enabled = 1", "  enabled = 0"));
            var session = ComponentSwitches.OpenOptional(runtime, "Dronecam");
            Check(session.Enabled && File.ReadAllBytes(registryPath).SequenceEqual(original), "Opening the switch changed the registry or read the wrong enabled state.");
            session.Save(false);
            Check(!session.Enabled && File.ReadAllBytes(registryPath).SequenceEqual(disabled), "Disabling lost BOM, comments, layout or unrelated flags.");
            Check(!ComponentSwitches.OpenOptional(runtime, "dronecam").Enabled, "Disabled state did not reopen.");
            session.Save(false);
            Check(File.ReadAllBytes(registryPath).SequenceEqual(disabled), "Repeated disabled save changed the registry.");
            session.Save(true);
            Check(session.Enabled && File.ReadAllBytes(registryPath).SequenceEqual(original), "Re-enabling did not restore the original registry bytes.");
            Check(!Directory.Exists(Path.Combine(runtime, "config", "dronecam")), "Component switch created Dronecam configuration.");

            File.AppendAllText(registryPath, "# external edit\r\n", new UTF8Encoding(false));
            byte[] external = File.ReadAllBytes(registryPath);
            Reject(() => session.Save(false), "stale registry snapshot");
            Check(session.Enabled && File.ReadAllBytes(registryPath).SequenceEqual(external), "Conflict changed enabled state or overwrote external content.");
            Reject(() => ComponentSwitches.OpenOptional(runtime, "core"), "switching required Core");
            string missing = Runtime("missing-binary");
            var beforeRemoval = ComponentSwitches.OpenOptional(missing, "dronecam");
            File.Delete(Path.Combine(missing, "bin", "wo_dronecam.dll"));
            Reject(() => ComponentSwitches.OpenOptional(missing, "dronecam"), "opening with missing DLL");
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
            void Open(string id) {
                host.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "Navigation_mod_config_" + id)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            }
            string? DronecamSidebarStatus() => host.GetVisualDescendants().OfType<TextBlock>()
                .Single(text => text.Name == "NavigationStatus_mod_config_dronecam").Text;
            void Toggle(bool enabled) { Find<ToggleSwitch>("ComponentEnabled_dronecam").IsChecked = enabled; Dispatcher.UIThread.RunJobs(); }
            void Back() { page.GetVisualDescendants().OfType<Button>().Single(x => x.Content is "Back").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
            Open("dronecam");
            Check(DronecamSidebarStatus() == "Enabled", "Dronecam's sidebar state did not match its saved registration.");
            Check(Find<ToggleSwitch>("ComponentEnabled_dronecam") is { IsChecked: true, IsEnabled: true }, "Dronecam switch was not enabled independently of third-party DLL support.");
            // ToggleSwitch derives from Button, and its template can introduce
            // more controls. Inspect authored controls and allow the switch and Back.
            var authoredControls = page.GetVisualDescendants().OfType<Control>().Where(control => control.TemplatedParent == null).ToArray();
            Check(authoredControls.OfType<ToggleSwitch>().Count() == 1
                && Find<TextBlock>("ComponentSwitchStatus") != null
                && !authoredControls.Any(control => control is TextBox or CheckBox or NumericUpDown or ComboBox or ModConfigPageView)
                && authoredControls.OfType<Button>().Count(control => control.Content is "Back") == 1
                && !authoredControls.OfType<Button>().Any(control => control is not ToggleSwitch && control.Content is not "Back"),
                "Dronecam page contains controls outside its switch and Back: "
                    + string.Join(", ", authoredControls.Select(control => control.GetType().Name + "(" + control.Name + ")")));
            Check(File.ReadAllBytes(registryPath).SequenceEqual(original), "Opening Dronecam UI changed the registry.");
            Toggle(false);
            Check(DronecamSidebarStatus() == "Disabled", "Disabling Dronecam did not refresh its sidebar state.");
            Check(File.ReadAllBytes(registryPath).SequenceEqual(disabled) && Find<TextBlock>("ComponentSwitchStatus").Text?.Contains("disabled") == true, "UI disable was not saved immediately.");
            Toggle(true);
            Check(DronecamSidebarStatus() == "Enabled", "Re-enabling Dronecam did not refresh its sidebar state.");
            Check(File.ReadAllBytes(registryPath).SequenceEqual(original), "UI re-enable changed unrelated registry content.");
            busy.SetValue(host, true);
            try { Toggle(false); }
            finally { busy.SetValue(host, false); }
            Check(Find<ToggleSwitch>("ComponentEnabled_dronecam").IsChecked == true
                && Find<TextBlock>("ComponentSwitchStatus").Text?.Contains("preparation to finish") == true
                && File.ReadAllBytes(registryPath).SequenceEqual(original), "Busy toggle did not roll back without writing.");
            File.AppendAllText(registryPath, "# external UI edit\r\n", new UTF8Encoding(false));
            external = File.ReadAllBytes(registryPath);
            Toggle(false);
            Check(Find<ToggleSwitch>("ComponentEnabled_dronecam").IsChecked == true
                && Find<TextBlock>("ComponentSwitchStatus").Text?.Contains("registrations changed") == true
                && File.ReadAllBytes(registryPath).SequenceEqual(external), "UI conflict did not roll back and preserve external edits.");
            Check(!Directory.Exists(Path.Combine(runtime, "config", "dronecam")), "Dronecam UI created settings.ini or a config directory.");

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
            string result = $"PASS: {checks} optional-component assertions. Dronecam switch preservation/conflicts/UI rollback and authored Diagnostics menu save/reopen. Isolated fixtures only; no DLL execution or installed configuration writes.\nMenu: {menuPath}\nFixtures: {fixture}\n";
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
