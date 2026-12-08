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

    // Measured in the road editor client at 100% scaling. The tab strip includes
    // 2 DIPs below its 48-DIP faces; its 42-DIP actions are centred alongside it.
    internal static void CheckRoadHeaderGeometry(Control editor, string saveName, string cancelName,
        string? selectorName = null, bool selectorWrapped = false)
    {
        Rect Bounds(Control control) => new(control.TranslatePoint(default, editor)
            ?? throw new IOException("Detached catalogue header control: " + control.Name), control.Bounds.Size);
        static void Near(double actual, double expected, string dimension)
        {
            if (Math.Abs(actual - expected) > 1)
                throw new IOException($"Catalogue header {dimension}: expected {expected:0.##} DIPs, got {actual:0.##}.");
        }

        var tabs = Find<TabControl>(editor, "CatalogueTabs");
        var strip = Bounds(tabs);
        var first = Bounds(Tab(editor, 0));
        var second = Bounds(Tab(editor, 1));
        var save = Bounds(Find<Button>(editor, saveName));
        var cancel = Bounds(Find<Button>(editor, cancelName));
        var page = Bounds(Find<Grid>(editor, tabs.SelectedIndex == 0 ? "CatalogueAppearance" : "CatalogueDetails"));
        Near(first.X, 12, "first tab left inset");
        Near(first.Y, 12, "first tab top inset");
        Near(first.Height, 48, "first tab height");
        Near(second.Y, first.Y, "second tab top");
        Near(second.Height, first.Height, "second tab height");
        Near(second.X - first.Right, 6, "tab spacing");
        Near(strip.Height, 50, "tab strip height");
        Near(cancel.Y, 16, "Cancel top inset");
        Near(save.Y, cancel.Y, "Save top");
        Near(cancel.Height, 42, "Cancel height");
        Near(save.Height, 42, "Save height");
        Near(cancel.Width, 112, "Cancel width");
        Near(save.Width, 112, "Save width");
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
        Near(page.Y - lastRowBottom, 8, "spacing above the selected page");
    }

    static T Find<T>(Control editor, string name) where T : Control =>
        editor.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
}
