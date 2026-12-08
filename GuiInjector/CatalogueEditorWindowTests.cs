using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class CatalogueEditorWindowTests
{
    // Called with Avalonia running so these are the actual screen coordinates of each client.
    internal static void Run()
    {
        var host = new Window { Title = "Launcher", Width = 1120, Height = 720, Position = new(45, 70), WindowStartupLocation = WindowStartupLocation.Manual };
        var picker = new Window { Width = 420, Height = 280, Position = new(160, 140), WindowStartupLocation = WindowStartupLocation.Manual };
        var editor = new CatalogueEditorWindow { Title = "Edit catalogue item" };
        try
        {
            host.Show(); Pump();
            _ = picker.ShowDialog(host); Pump();
            var completion = editor.ShowDialog<bool>(picker); Pump();
            CheckFit(editor, host);
            Check(editor.Owner == picker && editor.SystemDecorations == SystemDecorations.Full && editor.Title == "Edit catalogue item",
                "The active editor must own its native title-bar close button and keep the picker as its modal owner.");
            host.Position = new(85, 100); host.Width = 680; host.Height = 490; Pump();
            CheckFit(editor, host);
            var lastSize = editor.ClientSize;
            CatalogueTitleBarTests.PressClose(editor);
            Check(completion.IsCompletedSuccessfully && !completion.Result && picker.IsVisible && host.IsVisible && host.Title == "Launcher",
                "The editor title-bar close must cancel the modal and leave the picker and launcher open.");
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
        CheckSeasonSelectorLayout();
    }

    static void CheckSeasonSelectorLayout()
    {
        var choices = CatalogueEditorLayout.AppearanceSelector("Season",
            [("grow", "Grow"), ("fall", "Fall"), ("winter", "Winter")], "grow", _ => { });
        var layout = new CatalogueEditorLayout("Tree fixture", new Button { Name = "SaveFixture" },
            new Button { Name = "CancelFixture" }, new Border(), new Border(), new Border(), eraSelector: choices);
        var window = new Window { Width = 1450, Height = 680, Content = layout };
        void CheckHeader(bool wrapped)
        {
            Pump();
            window.UpdateLayout();
            CatalogueTabTests.CheckRoadHeaderGeometry(window, "SaveFixture", "CancelFixture", "CatalogueSeasonSelector", wrapped);
        }
        try
        {
            window.Show();
            CheckHeader(false);
            var button = choices.GetVisualDescendants().OfType<ToggleButton>().Single(b => Equals(b.Tag, "winter"));
            double originalWidth = button.Bounds.Width;
            button.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Winter").Text = "Winter dormancy";
            CatalogueEditorLayout.SetAppearanceIssue(choices, "winter", "Choose the winter material.");
            CheckHeader(false);
            Check(button.Bounds.Width > originalWidth && button.GetVisualDescendants().OfType<CatalogueIssueIcon>().Single().IsEffectivelyVisible,
                "A longer season caption and its validation icon must expand all header buttons.");
            // Leave room for both tabs and actions on row one, but not all seven faces.
            window.Width = Math.Ceiling(5 * button.Bounds.Width + 48);
            CheckHeader(true);
            window.Width = 1450;
            CheckHeader(false);
            CatalogueEditorLayout.SetAppearanceIssue(choices, "winter", null);
            CheckHeader(false);
        }
        finally { window.Close(); }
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
