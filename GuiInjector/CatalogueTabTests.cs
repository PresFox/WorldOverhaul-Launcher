using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class CatalogueTabTests
{
    internal static void Appearance(Control editor) => Select(editor, 0);
    internal static void Details(Control editor) => Select(editor, 1);

    static void Select(Control editor, int index)
    {
        var tabs = Find<TabControl>(editor, "CatalogueTabs");
        tabs.SelectedIndex = index;
        Dispatcher.UIThread.RunJobs();
        if (!Tab(editor, index).IsSelected || !Find<Grid>(editor, index == 0 ? "CatalogueAppearance" : "CatalogueDetails").IsEffectivelyVisible)
            throw new IOException("Selecting the catalogue tab did not display its page.");
    }

    internal static TabItem Tab(Control editor, int index) =>
        Find<TabItem>(editor, index == 0 ? "CatalogueAppearanceTab" : "CatalogueDetailsTab");

    internal static void CheckHeader(Control editor, int selected, string saveName, string cancelName)
    {
        var tabs = Find<TabControl>(editor, "CatalogueTabs");
        if (tabs.Items.Count != 2 || tabs.SelectedIndex != selected ||
            !Find<Button>(editor, saveName).IsEffectivelyVisible || !Find<Button>(editor, cancelName).IsEffectivelyVisible)
            throw new IOException("The catalogue header must show both tabs, Save and Cancel.");
        foreach (int index in new[]{0, 1}) {
            var tab = Tab(editor, index);
            if (!tab.IsEffectivelyVisible || tab.IsSelected != (selected == index) ||
                AutomationProperties.GetName(tab) != (index == 0 ? "Appearance" : "Details"))
                throw new IOException("A catalogue tab lost its accessible label or selection state.");
        }
    }

    // The catalogue uses the road editor's client insets. All four faces align,
    // with 2 DIPs below the 48-DIP tabs inside the strip.
    internal static void CheckRoadHeaderGeometry(Control editor, string saveName, string cancelName,
        string? selectorName = null, bool selectorWrapped = false)
    {
        Rect Bounds(Control control) => new(control.TranslatePoint(default, editor)
            ?? throw new IOException("Detached catalogue header control: " + control.Name), control.Bounds.Size);
        static void Near(double actual, double expected, string dimension, double tolerance = 1)
        {
            if (Math.Abs(actual - expected) > tolerance)
                throw new IOException($"Catalogue header {dimension}: expected {expected:0.##} DIPs, got {actual:0.##}.");
        }
        Rect ActionFace(string name)
        {
            var face = Find<Border>(Find<Button>(editor, name), "ButtonFace");
            if (!face.IsEffectivelyVisible)
                throw new IOException($"Catalogue header action {name} has no visible face.");
            return Bounds(face);
        }

        var tabs = Find<TabControl>(editor, "CatalogueTabs");
        var strip = Bounds(tabs);
        var first = Bounds(Tab(editor, 0));
        var second = Bounds(Tab(editor, 1));
        var save = ActionFace(saveName);
        var cancel = ActionFace(cancelName);
        var page = Bounds(Find<Grid>(editor, tabs.SelectedIndex == 0 ? "CatalogueAppearance" : "CatalogueDetails"));
        Near(first.X, 12, "first tab left inset");
        Near(first.Y, 12, "first tab top inset");
        Near(first.Height, 48, "first tab height", 0.01);
        Near(second.Y, first.Y, "second tab top", 0.01);
        Near(second.Height, first.Height, "second tab height", 0.01);
        Near(second.X - first.Right, 6, "tab spacing");
        Near(strip.Height, 50, "tab strip height", 0.01);
        Near(cancel.Y, first.Y, "Cancel face top", 0.01);
        Near(save.Y, first.Y, "Save face top", 0.01);
        Near(cancel.Bottom, first.Bottom, "Cancel face bottom", 0.01);
        Near(save.Bottom, first.Bottom, "Save face bottom", 0.01);
        if (first.Width < 112)
            throw new IOException($"Catalogue header buttons must be at least 112 DIPs wide, got {first.Width:0.##}.");
        Near(second.Width, first.Width, "second tab width", 0.01);
        Near(cancel.Width, first.Width, "Cancel face width", 0.01);
        Near(save.Width, first.Width, "Save face width", 0.01);
        Near(save.X - cancel.Right, 8, "action spacing");
        Near(editor.Bounds.Width - save.Right, 12, "Save right inset");
        double lastRowBottom = strip.Bottom;
        if (selectorName != null)
        {
            var selector = Bounds(Find<Control>(editor, selectorName));
            if (selectorWrapped)
            {
                Near(selector.X, first.X, "wrapped selector left");
                Near(selector.Y - strip.Bottom, 12, "wrapped selector spacing");
                lastRowBottom = selector.Bottom;
            }
            else if (selector.X < strip.Right || selector.Right > cancel.X || selector.Bottom > strip.Bottom + 1)
                throw new IOException("The wide catalogue header must fit its selector between the tabs and actions.");
        }
        var notice = editor.GetVisualDescendants().OfType<Control>()
            .SingleOrDefault(control => control.Name == "CatalogueNotifications");
        if (notice?.IsEffectivelyVisible == true)
        {
            var banner = Bounds(notice);
            Near(banner.Y - lastRowBottom, 8, "spacing above the notification");
            lastRowBottom = banner.Bottom;
        }
        Near(page.Y - lastRowBottom, 8, "spacing above the selected page");
    }

    static T Find<T>(Control editor, string name) where T : Control =>
        editor.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
}
