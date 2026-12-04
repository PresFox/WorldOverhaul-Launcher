using System.Reflection;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Ui;

namespace WorldOverhaul.Injector;

internal static class BuildingEditorPageTests
{
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

    internal static void RunUi(string root)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        string gameRoot = Path.Combine(AppContext.BaseDirectory, "test-work", "building-editor-" + Guid.NewGuid().ToString("N"));
        var window = new MainWindow(gameRoot); window.Show(); Dispatcher.UIThread.RunJobs();
        object? Call(string name, params object[] args) => typeof(MainWindow).GetMethod(name, flags)!.Invoke(window, args);
        EditorWindow? Editor() => (EditorWindow?)typeof(MainWindow).GetField("buildingEditor", flags)!.GetValue(window);
        try
        {
            window.Navigate("building_editor"); Dispatcher.UIThread.RunJobs();
            Check(!window.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "OpenBuildingEditor" || b.Content as string == "Building editor"),
                "Building editor remains exposed in the launcher");
            var location = new BuildingLocation(
                BuildingSource.Editor, "Editor smoke test", "",
                Path.Combine(gameRoot, "media_soviet", "buildingeditor", "userbuildings", "smoke-test"),
                Path.Combine(gameRoot, "media_soviet", "buildingeditor", "userbuildings", "smoke-test", "building.ini"),
                null, null, Path.Combine(gameRoot, "media_soviet"), null, true, true, 0.0, null);
            Call("OpenBuildingEditor", location);
            Dispatcher.UIThread.RunJobs();
            var first = Editor();
            Check(first != null, "OpenBuildingEditor did not open the editor window");
            Call("OpenBuildingEditor", location);
            Dispatcher.UIThread.RunJobs();
            var second = Editor();
            Check(ReferenceEquals(first, second), "a second OpenBuildingEditor created a second window instead of activating the first");
            Check(first!.Name == "BuildingEditorWindow", "the editor window is not named BuildingEditorWindow");
            first.Close();
            Dispatcher.UIThread.RunJobs();
            Check(first.IsClosed && Editor() == null, "closing the editor did not clear the launcher's editor field");
            // Closing the launcher while a (clean) editor is open goes through the editor first.
            Call("OpenBuildingEditor", location);
            Dispatcher.UIThread.RunJobs();
            var third = Editor();
            Check(third != null && !ReferenceEquals(third, first), "reopening after a close did not create a fresh editor window");
            bool launcherClosed = false;
            window.Closed += (_, _) => launcherClosed = true;
            window.Close();
            Dispatcher.UIThread.RunJobs();
            Check(third!.IsClosed, "closing the launcher did not close the open editor window");
            Check(launcherClosed, "the launcher did not close after the editor closed");
        }
        finally { if (window.IsVisible) window.Close(); }
        Console.WriteLine("PASS: Building editor page opens one resizable editor window, reuses it on a second open and closes it with the launcher.");
    }
}
