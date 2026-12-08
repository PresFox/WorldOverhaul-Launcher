using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;

namespace WorldOverhaul.Injector;

/// <summary>Two pages of one catalogue draft. Switching pages keeps the native preview and
/// the catalogue's controls attached to the same window for the whole editing session.</summary>
internal sealed class CatalogueEditorLayout : Grid
{
    readonly Grid appearance, detailsPage;
    readonly TabItem appearanceTab, detailsTab;
    readonly Control? appearanceSelector;
    readonly CatalogueIssueIcon appearanceIssue = new("Appearance"), detailsIssue = new("Details");
    bool navigationUpdateQueued;
    internal string EditorTitle { get; }

    internal CatalogueEditorLayout(string title, Button save, Button cancel,
        Control assets, Control viewer, Control details, Control? adjustments = null,
        Control? objectSettings = null, Control? eraSelector = null, Control? status = null)
    {
        EditorTitle = title;
        AutomationProperties.SetName(this, title);
        Margin = new Thickness(14);
        RowDefinitions = new RowDefinitions("Auto,*,Auto");
        RowSpacing = 10;

        appearanceTab = DefinitionEditorHeader.Tab("Appearance", "CatalogueAppearanceTab", CatalogueIssueIcon.Caption("Appearance", appearanceIssue));
        detailsTab = DefinitionEditorHeader.Tab("Details", "CatalogueDetailsTab", CatalogueIssueIcon.Caption("Details", detailsIssue));
        // Override Fluent's larger tab minimum to align both tabs with Cancel and Save.
        appearanceTab.MinHeight = appearanceTab.Height;
        detailsTab.MinHeight = detailsTab.Height;
        var tabs = new TabControl { Name = "CatalogueTabs", Items = { appearanceTab, detailsTab }, SelectedIndex = 0 };
        // Fluent leaves a gap below the headers for its selected-content pane.
        // Our pages live in the row below, so only the headers belong in this row.
        tabs.TemplateApplied += (_, e) =>
        {
            if (e.NameScope.Find<ItemsPresenter>("PART_ItemsPresenter") is {} headers) headers.Margin = default;
        };
        appearanceSelector = eraSelector;
        save.Content = "Save";
        cancel.IsCancel = true;
        Children.Add(new Header(tabs, eraSelector, DefinitionEditorHeader.Actions(cancel, save)));

        appearance = new Grid { Name = "CatalogueAppearance", ColumnDefinitions = new("*,*"), ColumnSpacing = 12 };
        var materials = new StackPanel { Spacing = 10, Children = { assets } };
        if (objectSettings != null && adjustments != null) materials.Children.Add(adjustments);
        appearance.Children.Add(Scroll(materials));
        // Half of the width and half of the height keep the preview in one quadrant
        // as the launcher resizes. The controls below it scroll independently.
        var scene = new Grid { RowDefinitions = new("*,*"), RowSpacing = 8 };
        scene.Children.Add(viewer);
        if ((objectSettings ?? adjustments) is {} controls)
        {
            var settings = Scroll(controls);
            SetRow(settings, 1);
            scene.Children.Add(settings);
        }
        SetColumn(scene, 1);
        appearance.Children.Add(scene);
        SetRow(appearance, 1);
        Children.Add(appearance);

        detailsPage = new Grid { Name = "CatalogueDetails", IsVisible = false };
        var detailsScroll = Scroll(details);
        detailsScroll.Name = "ContentBodyScroll";
        detailsPage.Children.Add(detailsScroll);
        SetRow(detailsPage, 1);
        Children.Add(detailsPage);
        if (status != null)
        {
            SetRow(status, 2);
            Children.Add(status);
        }

        tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source != tabs) return;
            appearance.IsVisible = tabs.SelectedIndex == 0;
            detailsPage.IsVisible = tabs.SelectedIndex == 1;
            QueueNavigationUpdate();
        };
        AttachedToVisualTree += (_, _) => QueueNavigationUpdate();
    }

    // Both pages report the first field that prevents saving, even before visiting the tab.
    internal void QueueNavigationUpdate()
    {
        if (navigationUpdateQueued) return;
        navigationUpdateQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            SetPageIssue(appearance, appearanceTab, appearanceIssue, "Appearance", appearanceSelector);
            SetPageIssue(detailsPage, detailsTab, detailsIssue, "Details");
            navigationUpdateQueued = false;
        }, DispatcherPriority.Loaded);
    }

    static void SetPageIssue(Grid page, TabItem tab, CatalogueIssueIcon badge, string title, Control? selector = null)
    {
        // A ScrollViewer on the unopened step has content before its presenter
        // exists. Follow the controls the editor supplied, including that content.
        CatalogueIssueIcon? FindIssue(Control control)
        {
            if (!control.IsVisible) return null;
            if (control is CatalogueIssueIcon icon) return icon;
            if (control is ContentControl { Content: Control content }) return FindIssue(content);
            if (control is Decorator { Child: {} child }) return FindIssue(child);
            if (control is Panel panel)
                foreach (var item in panel.Children)
                    if (FindIssue(item) is {} issue) return issue;
            return null;
        }
        var first = page.Children.Select(FindIssue).FirstOrDefault(icon => icon != null)
            ?? (selector == null ? null : FindIssue(selector));
        string? message = first == null ? null : title + " · " + first.Issue;
        badge.ShowIssue(message);
        ToolTip.SetTip(tab, message);
        AutomationProperties.SetHelpText(tab, message ?? "");
    }

    internal static CheckBox UseMid(Action<bool> changed)
    {
        var choice = new CheckBox { Name = "CatalogueUseMid", Content = "Use Mid appearance" };
        choice.Click += (_, _) => changed(choice.IsChecked == true);
        return choice;
    }

    internal static Control EraSelector(string selectedEra, Action<string> select) =>
        AppearanceSelector("Era", [("old", "Old"), ("mid", "Mid"), ("late", "Late")],
            selectedEra == "default" ? "mid" : selectedEra, select);

    internal static Control AppearanceSelector(string kind, IReadOnlyList<(string Key, string Label)> choices,
        string selected, Action<string> select)
    {
        var group = new StackPanel
        {
            Name = "Catalogue" + kind + "Selector", Orientation = Orientation.Horizontal,
            Spacing = 3, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(group, "Appearance " + kind.ToLowerInvariant());
        var buttons = new List<(string Key, ToggleButton Button)>();
        void Refresh()
        {
            foreach (var (key, button) in buttons) button.IsChecked = key == selected;
        }
        foreach (var (key, label) in choices)
        {
            var button = new ToggleButton
            {
                Name = "Catalogue" + kind + label, Tag = key, MinWidth = 56,
                Content = CatalogueIssueIcon.Caption(label, new CatalogueIssueIcon(label + " " + kind.ToLowerInvariant())),
                Padding = new Thickness(10, 5), HorizontalContentAlignment = HorizontalAlignment.Center
            };
            AutomationProperties.SetName(button, label + " " + kind.ToLowerInvariant());
            button.Click += (_, _) =>
            {
                bool changed = selected != key;
                selected = key;
                Refresh();
                if (changed) select(key);
            };
            buttons.Add((key, button));
            group.Children.Add(button);
        }
        Refresh();
        return group;
    }

    internal static void SetAppearanceIssue(Control? selector, string key, string? message)
    {
        if (selector is ContentControl host) selector = host.Content as Control;
        if (selector is not StackPanel choices) return;
        var button = choices.Children.OfType<ToggleButton>().FirstOrDefault(b => Equals(b.Tag, key));
        if (button?.Content is not StackPanel caption) return;
        var badge = caption.Children.OfType<CatalogueIssueIcon>().Single();
        badge.ShowIssue(message);
        ToolTip.SetTip(button, badge.Issue);
        AutomationProperties.SetHelpText(button, badge.Issue ?? "");
    }

    private static ScrollViewer Scroll(Control child) => new()
    {
        Content = new Border { Padding = new(0, 0, 14, 0), Child = child },
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };

    // Reserve room for both actions. A long era/season picker has its own row
    // whenever it cannot fit between the tabs and actions at the current width.
    private sealed class Header : Panel
    {
        const double Gap = 8;
        readonly Control tabs, actions;
        readonly Control? selector;

        internal Header(Control tabs, Control? selector, Control actions)
        {
            this.tabs = tabs; this.selector = selector; this.actions = actions;
            Children.Add(tabs);
            if (selector != null) Children.Add(selector);
            Children.Add(actions);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            foreach (var child in Children) child.Measure(Size.Infinity);
            double width = Math.Min(availableSize.Width, Children.Sum(c => c.DesiredSize.Width) + Gap * (Children.Count - 1));
            return new Size(width, Layout(width, arrange: false));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            Layout(finalSize.Width, arrange: true);
            return finalSize;
        }

        double Layout(double width, bool arrange)
        {
            Size t = tabs.DesiredSize, a = actions.DesiredSize, s = selector?.DesiredSize ?? default;
            bool wrapActions = t.Width + Gap + a.Width > width;
            bool wrapSelector = selector != null && t.Width + Gap + s.Width + Gap + a.Width > width;
            double row = Math.Max(t.Height, wrapActions ? 0 : a.Height);
            if (!wrapSelector) row = Math.Max(row, s.Height);
            void Place(Control control, double x, double y)
            {
                if (arrange) control.Arrange(new Rect(new Point(Math.Max(0, x), y), control.DesiredSize));
            }
            Place(tabs, 0, (row - t.Height) / 2);
            if (!wrapActions) Place(actions, width - a.Width, (row - a.Height) / 2);
            if (selector != null)
            {
                if (wrapSelector) { Place(selector, 0, row + Gap); row += Gap + s.Height; }
                else Place(selector, (width + t.Width - a.Width - s.Width) / 2, (row - s.Height) / 2);
            }
            if (wrapActions) { Place(actions, width - a.Width, row + Gap); row += Gap + a.Height; }
            return row;
        }
    }
}
