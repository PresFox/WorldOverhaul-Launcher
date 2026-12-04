using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class DirectDefinitionEditorTests
{
    // The caller supplies an isolated game fixture. Review saves create .bak
    // files in that fixture; these checks must never target an installation.
    internal static int Run(string runtime, string output)
    {
        SelfTests.SuppressSteamRefresh = true;
        SelfTests.SuppressRemoteFeeds = true;
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        Directory.CreateDirectory(output);
        string root = Path.Combine(runtime, "config/infrastructure");
        var source = InfrastructureDefinitions.Read(root, "roads").First();
        byte[] sourceBytes = File.ReadAllBytes(source.Path);
        string injector = InjectorConfiguration.SettingsPath(runtime);
        byte[]? injectorBefore = Bytes(injector);
        string[] untouchedFiles = [Path.Combine(runtime, "navigation.ini"), Path.Combine(runtime, "configuration.ini"), Path.Combine(runtime, "logs/gui_injector.log")];
        var untouched = untouchedFiles.ToDictionary(path => path, Bytes);
        var request = DefinitionEditorLaunch.Parse(["--edit-definition", source.Path]) ?? throw new IOException("The direct editor request was not recognized.");
        var windows = new List<MainWindow>();
        var passed = new List<string>();
        // Standalone editing now reads audience settings, but must still ignore
        // auto-start and debugger launch rather than preparing/starting the game.
        byte[] editorSettings = System.Text.Encoding.UTF8.GetBytes("injector_guid=5930557c-322f-481d-b1d6-f9c612299c80\nlanguage=en\nui_mode=asset_creator\nauto_start=1\nlaunch_debug=1\n");
        Directory.CreateDirectory(Path.GetDirectoryName(injector)!);
        File.WriteAllBytes(injector, editorSettings);
        try
        {
            (MainWindow Editor, Func<bool> Closed) Open()
            {
                bool closed = false;
                var editor = new MainWindow(request) { ReviewDefinitionExports = true, Width = 1280, Height = 900 };
                windows.Add(editor);
                editor.Closed += (_, _) => closed = true;
                editor.Show(); Pump();
                Wait(() => editor.GetVisualDescendants().OfType<TabControl>().Any(c => c.Name == "RoadEditorTabs"), "Definition tabs did not open");
                Check(editor.Name == "StandaloneDefinitionEditor" && editor.IsVisible && !closed, "Standalone editor did not remain open");
                Check(!editor.OwnedWindows.Any(), "Standalone launch created an extra launcher/editor window");
                Check(!editor.GetVisualDescendants().OfType<Control>().Any(c => c.Name is "SidebarLogo" or "PreparationFooter" or "PageScroll"), "Standalone editor contains the launcher shell");
                Check(editor.GetVisualDescendants().OfType<RoadLayoutEditor>().Count() == 1, "Road layout is missing");
                Check(editor.GetVisualDescendants().OfType<Control>().Count(c => c.Name == "RoadNativePreview") == 1, "Native road preview container is missing");
                Check(!editor.GetVisualDescendants().OfType<Button>().Any(button => button.Content?.ToString() == "Cancel"), "Road editor still includes a Cancel button");
                RoadEditorWindowTests.CheckDefaultTabs(editor);
                Check(Named<TextBox>(editor, "DefinitionName").Text == source.Name, "The requested definition did not open");
                Check(File.ReadAllBytes(injector).AsSpan().SequenceEqual(editorSettings), "Direct launch rewrote injector preferences");
                Check(File.ReadAllBytes(source.Path).AsSpan().SequenceEqual(sourceBytes), "Opening changed the definition");
                string directLog = File.ReadAllText(Path.Combine(runtime, "logs/definition_editor.log"));
                foreach (string operation in new[] { "configuration.load", "navigation.load", "operation.SyncWorkshopRules", "operation.PlayPreparedGame" })
                    Check(!directLog.Contains(operation, StringComparison.Ordinal), "Direct launch entered launcher bootstrap: " + operation);
                foreach (var pair in untouched) SameFile(pair.Key, pair.Value);
                return (editor, () => closed);
            }

            var clean = Open();
            using (var image = new RenderTargetBitmap(new PixelSize(1280, 900), new Vector(96, 96)))
            {
                image.Render(clean.Editor); image.Save(Path.Combine(output, "direct-definition-editor.png"));
            }
            clean.Editor.Close(); Pump();
            Wait(clean.Closed, "Clean title-bar Close did not exit");
            passed.Add("Requested road opens as the only window with its native preview container and no Cancel; no launcher shell/bootstrap; clean title-bar Close exits");

            var dirty = Open();
            RoadEditorWindowTests.SelectTab(dirty.Editor, 1);
            Named<TextBox>(dirty.Editor, "DefinitionName").Text = source.Name + " direct edit"; Pump();
            RoadEditorWindowTests.SelectTab(dirty.Editor, 2);
            RoadEditorWindowTests.SelectTab(dirty.Editor, 0);
            RoadEditorWindowTests.SelectTab(dirty.Editor, 1);
            Check(Named<TextBox>(dirty.Editor, "DefinitionName").Text == source.Name + " direct edit", "Tab navigation lost the standalone edit");
            dirty.Editor.Close(); Pump();
            var discard = dirty.Editor.OwnedWindows.Single(w => w.Title == "Unsaved changes");
            Check(!dirty.Closed() && dirty.Editor.IsVisible, "Dirty Close discarded changes without confirmation");
            Click(discard, "Keep editing");
            Check(dirty.Editor.IsVisible && Named<TextBox>(dirty.Editor, "DefinitionName").Text == source.Name + " direct edit", "Keep editing lost the draft");
            dirty.Editor.Close(); Pump();
            Click(dirty.Editor.OwnedWindows.Single(w => w.Title == "Unsaved changes"), "Discard changes");
            Wait(dirty.Closed, "Confirmed discard did not exit the standalone editor");
            passed.Add("Dirty title-bar Close protects the draft; Keep editing and Discard work");

            var saved = Open();
            string editedName = source.Name + " standalone review";
            RoadEditorWindowTests.SelectTab(saved.Editor, 1);
            Named<TextBox>(saved.Editor, "DefinitionName").Text = editedName; Pump();
            RoadEditorWindowTests.SelectTab(saved.Editor, 0);
            Click(saved.Editor, "Save");
            Wait(saved.Closed, "Review Save did not close the standalone editor: " + Named<TextBlock>(saved.Editor, "DefinitionEditorError").Text);
            string review = Path.Combine(Path.GetDirectoryName(source.Path)!, Path.GetFileNameWithoutExtension(source.Path) + "_injector.bak");
            Check(File.Exists(review) && InfrastructureEdit.Value(File.ReadAllText(review), "NAME_STR") == editedName, "Review Save did not retain the edit");
            Check(!saved.Editor.OwnedWindows.Any(), "Save left a launcher or child dialog open");
            passed.Add("Save through the normal editor controls writes a review and exits rather than navigating");

            var reopened = Open(); reopened.Editor.Close(); Pump(); Wait(reopened.Closed, "Reopened editor did not exit");
            Check(File.ReadAllBytes(source.Path).AsSpan().SequenceEqual(sourceBytes), "Standalone tests changed the source definition");
            Check(File.ReadAllBytes(injector).AsSpan().SequenceEqual(editorSettings), "Standalone editing rewrote injector preferences");
            foreach (var pair in untouched) SameFile(pair.Key, pair.Value);
            File.WriteAllText(Path.Combine(output, "results.json"), JsonSerializer.Serialize(new { passed, sourcePreserved = true, preferencesPreserved = true, launcherLogPreserved = true }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("PASS: standalone definition editor opens the requested road and native preview container without launcher startup or a Cancel button, preserves preferences/log/source, protects dirty Close, and exits on Close/Save.");
            return 0;
        }
        finally
        {
            foreach (var window in windows.Where(window => window.IsVisible))
            {
                foreach (var child in window.OwnedWindows.ToArray())
                {
                    var discard = child.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.Content?.ToString() == "Discard changes");
                    if (discard != null) { discard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
                }
                if (!window.IsVisible) continue;
                window.Close(); Pump();
                foreach (var child in window.OwnedWindows.ToArray())
                {
                    var discard = child.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.Content?.ToString() == "Discard changes");
                    if (discard != null) { discard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
                }
            }
            if (injectorBefore == null) File.Delete(injector); else File.WriteAllBytes(injector, injectorBefore);
        }
    }

    private static byte[]? Bytes(string path) => File.Exists(path) ? File.ReadAllBytes(path) : null;
    private static void SameFile(string path, byte[]? expected) => Check(expected == null ? !File.Exists(path) : File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(expected), "Standalone editor changed " + path);
    private static T Named<T>(Window window, string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
    private static void Click(Window window, string label)
    {
        window.GetVisualDescendants().OfType<Button>().Single(button => button.Content?.ToString() == label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Wait(Func<bool> condition, string message)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition() && DateTime.UtcNow < deadline) { Thread.Sleep(10); Pump(); }
        Check(condition(), message);
    }
    private static void Check(bool condition, string message) { if (!condition) throw new IOException("Standalone definition editor: " + message); }
}
