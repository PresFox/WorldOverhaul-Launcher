using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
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
        Control? objectSettings = null, Control? eraSelector = null, CatalogueNotificationArea? status = null,
        bool nextOnAppearance = false, bool alignSettings = false, Control? assetSelector = null, Control? assetAction = null)
    {
        EditorTitle = title;
        AutomationProperties.SetName(this, title);
        Margin = new Thickness(DefinitionEditorHeader.PageInset);
        RowDefinitions = new RowDefinitions("Auto,Auto,*");

        Grid.SetIsSharedSizeScope(this, true);
        appearanceTab = DefinitionEditorHeader.Tab("Appearance", "CatalogueAppearanceTab", CatalogueIssueIcon.Caption("Appearance", appearanceIssue), shareButtonWidth: true);
        detailsTab = DefinitionEditorHeader.Tab("Details", "CatalogueDetailsTab", CatalogueIssueIcon.Caption("Details", detailsIssue), shareButtonWidth: true);
        var tabs = DefinitionEditorHeader.TabStrip("CatalogueTabs", appearanceTab, detailsTab);
        appearanceSelector = eraSelector;
        save.Content = "Save";
        cancel.IsCancel = true;
        Button? next = null;
        if (nextOnAppearance)
        {
            next = new Button { Name = "CatalogueNext", Content = "Next" };
            next.Click += (_, _) => { tabs.SelectedItem = detailsTab; detailsTab.Focus(); };
            save.IsVisible = false;
        }
        var actions = DefinitionEditorHeader.Actions(cancel, save, alignWithTabs: true, next: next);
        Children.Add(new DefinitionEditorHeader.Bar(tabs, eraSelector, actions, allowWrap: true));

        var spacing = new Thickness(0, DefinitionEditorHeader.ContentSpacing, 0, 0);
        if (status != null)
        {
            status.Margin = spacing;
            SetRow(status, 1);
            Children.Add(status);
        }

        appearance = new Grid { Name = "CatalogueAppearance", ColumnDefinitions = new("*,*"),
            RowDefinitions = new("*,*"), ColumnSpacing = 12, RowSpacing = 8, Margin = spacing };
        if (alignSettings && adjustments != null && objectSettings != null)
        {
            var assetScroll = new ScrollViewer { Content = assets,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            if (assetSelector == null) appearance.Children.Add(assetScroll);
            else
            {
                var column = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 3 };
                column.Children.Add(assetSelector);
                SetRow(assetScroll, 1);
                column.Children.Add(assetScroll);
                if (assetAction != null)
                {
                    SetRow(assetAction, 2);
                    column.Children.Add(assetAction);
                }
                appearance.Children.Add(column);
            }
            SetRow(adjustments, 1);
            appearance.Children.Add(adjustments);
            SetRow(objectSettings, 1);
            SetColumn(objectSettings, 1);
            appearance.Children.Add(objectSettings);
        }
        else
        {
            var left = new Grid { RowDefinitions = new(adjustments is CatalogueModelMaterialControls ? "Auto,*,Auto" : "Auto,Auto") };
            left.Children.Add(assets);
            if (adjustments != null)
            {
                var material = new Border { Padding = new(0, 10, 0, 0), Child = adjustments };
                SetRow(material, left.RowDefinitions.Count - 1);
                left.Children.Add(material);
            }
            var leftScroll = Scroll(left);
            leftScroll.VerticalContentAlignment = VerticalAlignment.Stretch;
            SetRowSpan(leftScroll, 2);
            appearance.Children.Add(leftScroll);
            if (objectSettings != null)
            {
                var settings = Scroll(objectSettings);
                SetRow(settings, 1);
                SetColumn(settings, 1);
                appearance.Children.Add(settings);
            }
        }
        SetColumn(viewer, 1);
        appearance.Children.Add(viewer);
        SetRow(appearance, 2);
        Children.Add(appearance);

        detailsPage = new Grid { Name = "CatalogueDetails", IsVisible = false, Margin = spacing };
        var detailsScroll = Scroll(details);
        detailsScroll.Name = "ContentBodyScroll";
        detailsPage.Children.Add(detailsScroll);
        SetRow(detailsPage, 2);
        Children.Add(detailsPage);

        tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source != tabs) return;
            appearance.IsVisible = tabs.SelectedIndex == 0;
            detailsPage.IsVisible = tabs.SelectedIndex == 1;
            if (next != null)
            {
                next.IsVisible = appearance.IsVisible;
                save.IsVisible = detailsPage.IsVisible;
            }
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
        var group = new Grid
        {
            Name = "Catalogue" + kind + "Selector", ColumnSpacing = 8,
            VerticalAlignment = VerticalAlignment.Top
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
                Name = "Catalogue" + kind + label, Tag = key,
                Content = CatalogueIssueIcon.Caption(label, new CatalogueIssueIcon(label + " " + kind.ToLowerInvariant()))
            };
            DefinitionEditorHeader.SizeHeaderButton(button);
            Grid.SetColumn(button, group.ColumnDefinitions.Count);
            group.ColumnDefinitions.Add(DefinitionEditorHeader.SharedButtonColumn());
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
        if (selector is not Grid choices) return;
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
}
