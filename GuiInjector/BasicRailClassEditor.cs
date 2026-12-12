using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    internal async Task<bool> OpenBasicRailClassEditor(RailClassLibrary library, RailClassEntry entry, Window? picker = null)
    {
        using var draft = library.EditBasic(entry);
        Window host = this;
        bool savedProfile = false;
        if (picker == null)
        {
            await ShowCatalogueWorkspace(Create, editor => editor.Dirty, _ => savingDefinition, RailClassOverview);
            return savedProfile;
        }

        // A definition can already own the main window and its unsaved-change
        // guard. Keep that workspace intact until the picker returns.
        if (UiAudience.CurrentMode < LauncherMode.ContentEditor || RailClassLibrary.IsReadOnly(entry)) return false;
        host = new CatalogueEditorWindow
        {
            Name = "RailClassPickerEditor", Title = "Edit rail class — " + entry.Id, Icon = picker.Icon,
            Background = Brush.Parse("#F0E9D8"), Foreground = Brush.Parse("#302D26"), FontSize = 14
        };
        bool discard = false, asking = false;
        using var page = Create(host.Close, host.Close);
        host.Content = page;
        NativeViewerViewport.SetCloseEditorOnInitializationFailure(page, () => { discard = true; host.Close(); });
        host.Closing += (_, e) =>
        {
            if (savedProfile || discard) return;
            if (savingDefinition || asking) { e.Cancel = true; return; }
            if (!page.Dirty) return;
            e.Cancel = true;
            _ = ConfirmDiscard();
        };
        await host.ShowDialog(picker);
        return savedProfile;

        async Task ConfirmDiscard()
        {
            asking = true;
            try
            {
                if (await ConfirmCoreAction(host, "Unsaved changes", "Discard your rail class changes?", "Discard changes"))
                {
                    discard = true;
                    host.Close();
                }
            }
            finally { asking = false; }
        }

        BasicRailClassEditor Create(Action saved, Action cancel)
        {
            var preview = new RailClassAssetPreview(draft, gameRoot, ReviewDefinitionExports, message => log.Write(message), basic: true);
            var save = EditorAsyncButton("Save", async () =>
            {
                if (savingDefinition || busy || host.Content is not BasicRailClassEditor editor || !editor.CheckValues()) return;
                if (picker != null && UiAudience.CurrentMode < LauncherMode.ContentEditor) return;
                if (!await ConfirmCoreAction(host, "Save rail class",
                    "Every track and bridge using this class will use the new settings on the next game launch. Save changes?",
                    "Save", "saveAction")) return;
                savingDefinition = true;
                editor.IsEnabled = false;
                try
                {
                    await library.SaveBasicAsync(draft);
                    savedProfile = true;
                    saved();
                    if (picker == null) SetStatus("Rail class saved. Changes apply on the next game launch.");
                }
                catch (Exception error)
                {
                    editor.Report(error.Message);
                    log.WriteException("Rail class save failed", error);
                }
                finally
                {
                    savingDefinition = false;
                    editor.IsEnabled = true;
                }
            });
            save.Name = "SaveRailClass";
            var cancelButton = EditorActionButton("Cancel", cancel);
            cancelButton.Name = "CancelRailClass";
            // Both conventional profiles use "Standard" in the game's grouped builder menu.
            string className = draft.Id is "CONVENTIONAL_CONCRETE" or "CONVENTIONAL_WOOD" ? CoreFriendly(draft.Id) : draft.Name;
            return new BasicRailClassEditor(draft, preview, save, cancelButton, RuntimeRoot, library, className);
        }
    }
}

internal sealed class BasicRailClassEditor : Grid, IDisposable
{
    readonly RailClassDraft draft;
    readonly RailClassAssetPreview preview;
    readonly Button save;
    readonly CatalogueNotificationArea messages = new() { Name = "RailClassEditorError" };
    readonly List<NumericUpDown> required = [];
    RailClassAdvancedSettings? advancedFields;
    internal bool Dirty { get; private set; }

    internal BasicRailClassEditor(RailClassDraft draft, RailClassAssetPreview preview, Button save, Button cancel,
        string runtimeRoot, RailClassLibrary library, string className)
    {
        this.draft = draft;
        this.preview = preview;
        this.save = save;
        Name = "RailClassEditor";
        Margin = new(DefinitionEditorHeader.PageInset);
        RowDefinitions = new("Auto,Auto,Auto,*,*");
        RowSpacing = DefinitionEditorHeader.ContentSpacing;
        SetIsSharedSizeScope(this, true);
        var tabs = DefinitionEditorHeader.TabStrip("RailClassSettingsTabs",
            DefinitionEditorHeader.Tab("Basic", "RailClassBasicTab", shareButtonWidth: true),
            DefinitionEditorHeader.Tab("Advanced", "RailClassAdvancedTab", shareButtonWidth: true));
        Children.Add(new DefinitionEditorHeader.Bar(tabs, null,
            DefinitionEditorHeader.Actions(cancel, save, alignWithTabs: true), allowWrap: true));
        SetRow(messages, 1);
        Children.Add(messages);

        var fields = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 10 };
        var track = Section(fields, 0, "Track");
        AddRow(track, "Name", new TextBlock { Name = "RailClassName", Text = className, FontSize = 14,
            FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        Setting(track, "MAX_TRACK_SPEED", "MaxTrackSpeed", "Maximum speed (km/h)", 5, optional: true);
        Number(track, "MinimumRadius", "Min. curve radius (m)", draft.MinimumRadius, 1, value => draft.MinimumRadius = value);
        Setting(track, "INITIAL_CURVE_RADIUS", "InitialCurveRadius", "Initial curve radius (m)", 1, optional: true);
        Setting(track, "MAXIMUM_SELECTABLE_RADIUS", "MaximumSelectableRadius", "Max. selectable radius (m)", 10, optional: true);
        Number(track, "MaximumGrade", "Max. grade (%)", draft.MaximumGrade, .5m, value => draft.MaximumGrade = value);

        var equipment = Section(fields, 1, "Equipment");
        bool guideway = draft.Settings.GetValueOrDefault("FORM_SUPPORT") == "BRIDGE";
        if (!guideway) Setting(equipment, "SLEEPER_DISTANCE", "SleeperDistance", "Sleeper spacing (m)", .01m);
        Setting(equipment, "CATANARY_DISTANCE", "CatenaryDistance", "Mast spacing (m)", 1);
        if (equipment.Children.Count == 0)
            equipment.Children.Add(new TextBlock { Text = "Integrated power", VerticalAlignment = VerticalAlignment.Center });

        var bridge = Section(fields, 2, "Bridges");
        Number(bridge, "BridgeMinimumRadius", "Min. curve radius (m)", draft.BridgeMinimumRadius, 1,
            value => draft.BridgeMinimumRadius = value);
        Number(bridge, "BridgeMaximumGrade", "Max. grade (%)", draft.BridgeMaximumGrade, .5m,
            value => draft.BridgeMaximumGrade = value);
        Setting(bridge, "MIN_BRIDGE_HEIGHT", "MinBridgeHeight", "Minimum height (m)", .5m, optional: true);
        Flag(bridge, "BRIDGE_CAN_CROSS_BUILDINGS", "Allow crossing over buildings", editable: true);
        Flag(bridge, "ALLOW_SPLIT_AND_MERGE", "Allow splitting and merging", editable: false);

        var scroll = new ScrollViewer { Name = "RailClassSettings", Content = fields,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        SetRow(scroll, 2);
        Children.Add(scroll);
        SizeChanged += (_, _) => scroll.MaxHeight = Math.Max(160, Bounds.Height * .39);
        var mast = Setting(null, "CATENARY_OFFSET", "CatenaryOffset", "Mast offset (m)", .1m);
        var signal = Setting(null, "SIGNAL_POST_LATERAL", "SignalPostLateral", "Signal offset (m)", .1m, optional: true)!;
        var assets = new RailClassPreviewTables(runtimeRoot, library, draft, mast, signal, Changed);
        preview.AssetsLoaded += assets.ShowAssets;
        SetRow(assets, 3);
        Children.Add(assets);
        var advanced = new ScrollViewer { Name = "RailClassAdvancedSettings", IsVisible = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        SetRow(advanced, 2);
        SetRowSpan(advanced, 2);
        Children.Add(advanced);
        tabs.SelectionChanged += (_, _) =>
        {
            bool showAdvanced = tabs.SelectedIndex == 1;
            if (showAdvanced == advanced.IsVisible) return;
            if (showAdvanced && advancedFields == null)
                advanced.Content = advancedFields = new RailClassAdvancedSettings(draft, library, className, Changed);
            // Reserve the Basic settings row so the shared viewport never
            // moves or refits the user's camera when switching tabs.
            RowDefinitions[2].Height = showAdvanced ? new GridLength(scroll.Bounds.Height) : GridLength.Auto;
            scroll.IsVisible = assets.IsVisible = !showAdvanced;
            advanced.IsVisible = showAdvanced;
        };
        SetRow(preview, 4);
        Children.Add(preview);
        if (RailClassLibrary.IsReadOnly(draft))
        {
            fields.IsEnabled = assets.IsEnabled = false;
            messages.SetValidationWarning("The Metro rail class is read-only.");
        }
        save.IsEnabled = false;
    }

    static StackPanel Section(Grid fields, int column, string title)
    {
        var items = new StackPanel { Spacing = 5, Margin = new(10, 7, 10, 9) };
        var header = new Border { Background = Brush.Parse("#E5DDC8"), Padding = new(10, 6),
            Child = new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap } };
        var section = new Border { Background = Brush.Parse("#FCF9F0"), BorderBrush = Brush.Parse("#BBB29C"),
            BorderThickness = new(1), CornerRadius = new(4), ClipToBounds = true,
            Child = new StackPanel { Children = { header, items } } };
        SetColumn(section, column);
        fields.Children.Add(section);
        return items;
    }

    static void AddRow(StackPanel section, string label, Control field)
    {
        var row = new Grid { ColumnDefinitions = new(field is TextBlock ? "Auto,*" : "*,132"), ColumnSpacing = 8, MinHeight = 32 };
        row.Children.Add(new TextBlock { Text = label, FontSize = 14, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center });
        AutomationProperties.SetName(field, label);
        SetColumn(field, 1);
        field.HorizontalAlignment = HorizontalAlignment.Stretch;
        row.Children.Add(field);
        section.Children.Add(row);
    }

    NumericUpDown Number(StackPanel? section, string id, string label, double? value, decimal step,
        Action<double> write, Action? clear = null)
    {
        var field = new NumericUpDown { Name = "RailClass_" + id, FormatString = "0.####", Increment = step,
            Value = value.HasValue ? (decimal)value.Value : null, MinHeight = 32 };
        if (clear == null) required.Add(field);
        field.ValueChanged += (_, _) =>
        {
            if (field.Value is {} number) write((double)number);
            else clear?.Invoke();
            Changed();
        };
        if (section != null) AddRow(section, label, field);
        else AutomationProperties.SetName(field, label);
        return field;
    }

    NumericUpDown? Setting(StackPanel? section, string token, string id, string label, decimal step, bool optional = false)
    {
        bool present = draft.Settings.TryGetValue(token, out var raw);
        if (!present && !optional) return null;
        double? value = present ? double.Parse(raw!, CultureInfo.InvariantCulture) : null;
        return Number(section, id, label, value, step,
            number => draft.Settings[token] = number.ToString("R", CultureInfo.InvariantCulture),
            present ? null : () => draft.Settings.Remove(token));
    }

    void Flag(StackPanel section, string token, string label, bool editable)
    {
        var input = new CheckBox { Name = "RailClass_" + token, Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
            IsChecked = draft.Settings.GetValueOrDefault(token) == "1", IsEnabled = editable, MinHeight = 32 };
        section.Children.Add(input);
        if (!editable) return;
        input.IsCheckedChanged += (_, _) =>
        {
            draft.Settings[token] = input.IsChecked == true ? "1" : "0";
            Changed();
        };
    }

    void Changed()
    {
        Dirty = true;
        if (CheckValues()) preview.Refresh();
    }

    internal bool CheckValues()
    {
        if (RailClassLibrary.IsReadOnly(draft)) return false;
        try
        {
            if (required.Any(input => input.Value == null)) throw new InvalidDataException("Fill in the missing track or bridge value.");
            advancedFields?.ValidateInputs();
            Dirty = RailClassLibrary.BasicProfileText(draft) != draft.Block;
            messages.SetValidationWarning(null);
            messages.Clear();
            save.IsEnabled = Dirty;
            return true;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or FormatException or ArgumentException)
        {
            save.IsEnabled = false;
            messages.Clear();
            messages.SetValidationWarning(error.Message);
            return false;
        }
    }

    internal void Report(string message) => messages.Error(message);
    public void Dispose() => preview.Dispose();
}
