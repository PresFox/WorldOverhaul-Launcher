using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace WorldOverhaul.Injector;

internal static class CatalogueEditorWindowTests
{
    // Called with Avalonia running so these are the actual screen coordinates of each client.
    internal static void Run()
    {
        var host = new Window { Width = 1120, Height = 720, Position = new(45, 70), WindowStartupLocation = WindowStartupLocation.Manual };
        var picker = new Window { Width = 420, Height = 280, Position = new(160, 140), WindowStartupLocation = WindowStartupLocation.Manual };
        var editor = new CatalogueEditorWindow();
        try
        {
            host.Show(); Pump();
            _ = picker.ShowDialog(host); Pump();
            _ = editor.ShowDialog(picker); Pump();
            CheckFit(editor, host);
            Check(editor.Owner == picker && editor.SystemDecorations == SystemDecorations.None,
                "The full-size editor must keep its picker as modal owner without a second title bar.");
            host.Position = new(85, 100); host.Width = 680; host.Height = 490; Pump();
            CheckFit(editor, host);
            var lastSize = editor.ClientSize;
            editor.Close(); Pump();
            Check(picker.IsVisible, "Closing a catalogue editor must return to the same picker.");
            host.Width = 960; Pump();
            Check(editor.Width == lastSize.Width, "The closed catalogue editor remained subscribed to the owner.");
        }
        finally { if (editor.IsVisible) editor.Close(); picker.Close(); host.Close(); }

        var independent = new CatalogueEditorWindow();
        try
        {
            independent.Show(); Pump();
            double pixel = 1 / independent.RenderScaling;
            Check(independent.SystemDecorations == SystemDecorations.Full && independent.CanResize &&
                Math.Abs(independent.ClientSize.Width - 1000) <= pixel && Math.Abs(independent.ClientSize.Height - 740) <= pixel,
                "An independent editor must retain its normal resizable window.");
        }
        finally { independent.Close(); }
    }

    static void CheckFit(Window editor, Window host)
    {
        PixelPoint Origin(Window w) => w.PointToScreen(new Point(0, 0));
        PixelPoint Far(Window w) => w.PointToScreen(new Point(w.ClientSize.Width, w.ClientSize.Height));
        Check(Origin(editor) == Origin(host) && Far(editor) == Far(host),
            $"Catalogue client {Origin(editor)} to {Far(editor)} differs from launcher client {Origin(host)} to {Far(host)}.");
    }
    static void Check(bool success, string message) { if (!success) throw new InvalidDataException(message); }
    static void Pump() => Dispatcher.UIThread.RunJobs();
}
