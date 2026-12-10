using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal sealed class RailClassEditorLayout : Grid, IDisposable
{
    static readonly (string Key, string Label)[] Sections =
    [
        ("ballast", "Ballast"),
        ("rail", "Rails"),
        ("sleeper_model", "Sleeper model"),
        ("sleeper_material", "Sleeper material"),
        ("wire", "Overhead wires"),
        ("catenary", "Railway catenary poles"),
        ("signals", "Railway signals"),
        ("tram", "Tram poles")
    ];

    readonly RailClassAssetPreview preview;
    readonly RailClassSectionControls sections;
    readonly ComboBox selector = new()
    {
        Name = "RailClassSection", HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 42,
        FontSize = 17, FontWeight = FontWeight.SemiBold, Background = Brushes.White,
        Foreground = Brush.Parse("#17383E"), BorderBrush = Brush.Parse("#477D86"), BorderThickness = new(2)
    };
    readonly ScrollViewer fields = new()
    {
        Name = "RailClassSectionFields", HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };
    readonly ScrollViewer settings = new()
    {
        Name = "RailClassSectionSettings", HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };
    int displayedSection;

    internal bool HasPendingChanges => sections.HasPendingChanges;

    internal RailClassEditorLayout(RailClassDraft draft, Button save, Button cancel, Control details, Control requirements,
        RailClassAssetPreview preview, RailClassSectionControls sections, CatalogueNotificationArea notifications)
    {
        this.preview = preview;
        this.sections = sections;
        Name = "RailClassEditor";
        Margin = new Thickness(DefinitionEditorHeader.PageInset);
        RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*");
        RowSpacing = DefinitionEditorHeader.ContentSpacing;
        SetIsSharedSizeScope(this, true);

        string title = draft.Existing == null ? "New rail class" : "Rail class · " + draft.Name;
        var heading = new TextBlock { Text = title, FontSize = 21, FontWeight = FontWeight.SemiBold };
        Children.Add(heading);
        var appearanceTab = DefinitionEditorHeader.Tab("Appearance", "RailClassAppearanceTab", shareButtonWidth: true);
        var detailsTab = DefinitionEditorHeader.Tab("Details", "RailClassDetailsTab", shareButtonWidth: true);
        var tabs = DefinitionEditorHeader.TabStrip("RailClassTabs", appearanceTab, detailsTab);
        var actions = DefinitionEditorHeader.Actions(cancel, save, alignWithTabs: true);
        var bar = new DefinitionEditorHeader.Bar(tabs, null, actions, allowWrap: true);
        SetRow(bar, 1);
        Children.Add(bar);
        SetRow(notifications, 2);
        Children.Add(notifications);

        var body = new Grid { ColumnDefinitions = new("*,*"), RowDefinitions = new("*,*"), ColumnSpacing = 12, RowSpacing = 8 };
        SetRow(body, 3);
        Children.Add(body);
        var appearance = new Grid { Name = "RailClassAppearance", RowDefinitions = new("Auto,*"), RowSpacing = 8 };
        appearance.Children.Add(SectionPicker());
        SetRow(fields, 1);
        appearance.Children.Add(fields);
        SetRowSpan(appearance, 2);
        body.Children.Add(appearance);
        var detailsScroll = new ScrollViewer { Name = "RailClassDetails", Content = details, IsVisible = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        SetRowSpan(detailsScroll, 2);
        body.Children.Add(detailsScroll);

        SetColumn(preview, 1);
        body.Children.Add(preview);
        SetColumn(settings, 1);
        SetRow(settings, 1);
        body.Children.Add(settings);
        var requirementsScroll = new ScrollViewer { Name = "RailClassRequirements", Content = requirements, IsVisible = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        SetColumn(requirementsScroll, 1);
        SetRow(requirementsScroll, 1);
        body.Children.Add(requirementsScroll);

        tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source != tabs) return;
            appearance.IsVisible = tabs.SelectedItem == appearanceTab;
            detailsScroll.IsVisible = tabs.SelectedItem == detailsTab;
            settings.IsVisible = appearance.IsVisible;
            requirementsScroll.IsVisible = detailsScroll.IsVisible;
        };
        // Start on the assembled view. Subsequent choices frame the selected element.
        selector.SelectedIndex = 0;
        ShowSection();
        selector.SelectionChanged += (_, _) =>
        {
            if (selector.SelectedIndex < 0 || selector.SelectedIndex == displayedSection) return;
            if (!sections.FlushPending())
            {
                selector.SelectedIndex = displayedSection;
                return;
            }
            displayedSection = selector.SelectedIndex;
            ShowSection();
            FocusSection();
        };
        preview.CanChangeEra = sections.FlushPending;
        preview.EraChanged += ShowSection;
    }

    string Section => Sections[selector.SelectedIndex].Key;

    void ShowSection()
    {
        if (selector.SelectedIndex < 0) return;
        (fields.Content, settings.Content) = sections.Show(Section, preview.ViewingEra);
        fields.Offset = new Vector();
        settings.Offset = new Vector();
    }

    void FocusSection()
    {
        if (selector.SelectedIndex >= 0) preview.Focus(Section);
    }

    Control SectionPicker()
    {
        AutomationProperties.SetName(selector, "Rail class element");
        foreach (var section in Sections)
        {
            var option = new ComboBoxItem { Content = section.Label, Tag = section.Key };
            option.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
            {
                if (option.IsSelected && e.GetCurrentPoint(option).Properties.IsLeftButtonPressed) FocusSection();
            }, RoutingStrategies.Tunnel);
            selector.Items.Add(option);
        }
        selector.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && selector.IsDropDownOpen) FocusSection();
        }, RoutingStrategies.Tunnel);
        var label = new Border
        {
            Background = Brush.Parse("#326670"), Padding = new(12, 4),
            Child = new TextBlock { Text = "Choose a rail class element", FontSize = 17,
                FontWeight = FontWeight.SemiBold, Foreground = Brushes.White }
        };
        return new Border
        {
            Name = "RailClassSectionPicker", Background = Brush.Parse("#E1F0F1"), BorderBrush = Brush.Parse("#67929A"),
            BorderThickness = new(1), CornerRadius = new(4), ClipToBounds = true,
            Child = new StackPanel
            {
                Children = { label, new Border { Padding = new(12, 6), Child = selector } }
            }
        };
    }

    public void Dispose()
    {
        preview.CanChangeEra = null;
        preview.EraChanged -= ShowSection;
        preview.Dispose();
        sections.Dispose();
    }
}
