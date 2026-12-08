using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

/// <summary>Two pages of one catalogue draft. Switching pages keeps the native preview and
/// the catalogue's controls attached to the same window for the whole editing session.</summary>
internal sealed class CatalogueEditorLayout : Grid
{
    readonly Grid appearance, detailsPage;
    readonly Button back, next;
    readonly CatalogueIssueIcon appearanceIssue = new("Appearance"), detailsIssue = new("Details");
    bool navigationUpdateQueued;

    internal CatalogueEditorLayout(string title, Button save, Button cancel,
        Control assets, Control viewer, Control details, Control? adjustments = null,
        Control? objectSettings = null, Control? eraSelector = null, Control? status = null)
    {
        Margin = new Thickness(14);
        RowDefinitions = new RowDefinitions("Auto,*,Auto");
        RowSpacing = 10;

        var header = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 14 };
        var step = new TextBlock { Text = "1 of 2 · Appearance", FontSize = 14 };
        header.Children.Add(new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = title, FontSize = 23, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                step
            }
        });
        if (eraSelector != null)
        {
            SetColumn(eraSelector, 1);
            header.Children.Add(eraSelector);
        }

        back = NavigationButton("CatalogueBack", "Back", "secondaryAction");
        next = NavigationButton("CatalogueNext", "Next", "saveAction");
        back.Content = CatalogueIssueIcon.Caption("Back", appearanceIssue);
        next.Content = CatalogueIssueIcon.Caption("Next", detailsIssue);
        AutomationProperties.SetName(back, "Back");
        AutomationProperties.SetName(next, "Next");
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 8,
            Children = { back, next, save, cancel }
        };
        SetColumn(actions, 2);
        header.Children.Add(actions);
        Children.Add(header);

        appearance = new Grid { Name = "CatalogueAppearance", ColumnDefinitions = new("*,1.2*"), ColumnSpacing = 12 };
        var materials = new StackPanel { Spacing = 10, Children = { assets } };
        if (adjustments != null) materials.Children.Add(adjustments);
        appearance.Children.Add(Scroll(materials));
        var scene = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 8 };
        scene.Children.Add(viewer);
        if (objectSettings != null)
        {
            var settings = Scroll(objectSettings);
            // A long list of lamps must remain reachable without pushing the viewer out of
            // the window. Short settings use just their own height.
            scene.SizeChanged += (_, e) => settings.MaxHeight = e.NewSize.Height * .42;
            SetRow(settings, 1);
            scene.Children.Add(settings);
        }
        SetColumn(scene, 1);
        appearance.Children.Add(scene);
        SetRow(appearance, 1);
        Children.Add(appearance);

        detailsPage = new Grid { Name = "CatalogueDetails" };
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

        void ShowDetails(bool selected)
        {
            step.Text = selected ? "2 of 2 · Details" : "1 of 2 · Appearance";
            appearance.IsVisible = next.IsVisible = !selected;
            detailsPage.IsVisible = back.IsVisible = save.IsVisible = selected;
            next.IsDefault = !selected;
            save.IsDefault = selected;
            QueueNavigationUpdate();
        }
        next.Click += (_, _) =>
        {
            ShowDetails(true);
            // The first time Details opens its scroll presenter has not arranged its fields yet.
            Dispatcher.UIThread.Post(() =>
            {
                if (!detailsPage.IsEffectivelyVisible) return;
                var firstField = details.GetSelfAndVisualDescendants().OfType<Control>()
                    .FirstOrDefault(field => field.Focusable && field.IsEffectivelyVisible && field.IsEffectivelyEnabled);
                if (firstField?.Focus(NavigationMethod.Tab) != true) back.Focus(NavigationMethod.Tab);
            }, DispatcherPriority.Loaded);
        };
        back.Click += (_, _) =>
        {
            ShowDetails(false);
            next.Focus(NavigationMethod.Tab);
        };
        ShowDetails(false);
        AttachedToVisualTree += (_, _) => QueueNavigationUpdate();
    }

    // Both pages stay attached. Indicate the first incomplete setting on the
    // other page so a disabled Save also has a visible route to its cause.
    internal void QueueNavigationUpdate()
    {
        if (navigationUpdateQueued) return;
        navigationUpdateQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            SetPageIssue(appearance, back, appearanceIssue, "Appearance");
            SetPageIssue(detailsPage, next, detailsIssue, "Details");
            navigationUpdateQueued = false;
        }, DispatcherPriority.Loaded);
    }

    static void SetPageIssue(Grid page, Button navigation, CatalogueIssueIcon badge, string title)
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
        var first = page.Children.Select(FindIssue).FirstOrDefault(icon => icon != null);
        string? message = first == null ? null : title + " · " + first.Issue;
        badge.ShowIssue(message);
        ToolTip.SetTip(navigation, message);
        AutomationProperties.SetHelpText(navigation, message ?? "");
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

    // The launcher page is a vertically unbounded StackPanel inside PageScroll. Give
    // an inline editor the same bounded viewport it receives in a standalone dialog.
    internal static void FitLauncherPage(Control editor, ScrollViewer pageScroll)
    {
        void SizeToPage()
        {
            double padding = pageScroll.Content is Border border
                ? border.Padding.Top + border.Padding.Bottom : 0;
            if (pageScroll.Bounds.Height > padding) editor.Height = pageScroll.Bounds.Height - padding;
        }
        void Resized(object? sender, SizeChangedEventArgs args) => SizeToPage();
        editor.AttachedToVisualTree += (_, _) => { SizeToPage(); pageScroll.SizeChanged += Resized; };
        editor.DetachedFromVisualTree += (_, _) => pageScroll.SizeChanged -= Resized;
    }

    private static ScrollViewer Scroll(Control child) => new()
    {
        Content = child, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };

    private static Button NavigationButton(string name, string label, string style) => new()
    {
        Name = name, Content = label, Classes = { "editorAction", style },
        MinWidth = 74, Padding = new Thickness(12, 8), HorizontalContentAlignment = HorizontalAlignment.Center
    };
}
