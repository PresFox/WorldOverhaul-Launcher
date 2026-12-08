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

    static T Find<T>(Control editor, string name) where T : Control =>
        editor.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
}
