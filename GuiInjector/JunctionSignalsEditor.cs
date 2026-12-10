using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static WorldOverhaul.Injector.CatalogueEditorFields;

namespace WorldOverhaul.Injector;

internal sealed partial class JunctionSignalsEditor : StackPanel
{
    readonly Window owner;
    readonly Func<string, string> importTexture;
    readonly Action changed;
    readonly Func<string,bool>? assetExists;
    readonly CatalogueCompletion? headChecks;
    internal Func<Task<string?>>? PickEmissiveFile { get; init; }
    readonly TextBlock error = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap, Foreground = Brush.Parse("#9C352A") };

    internal JunctionSignalsEditor(Window owner, JsonObject appearance, AssemblyPart? part, Func<string, string> importTexture,
        Action changed, Func<string,bool>? assetExists = null)
    {
        this.owner = owner;
        this.importTexture = importTexture;
        this.assetExists = assetExists;
        if (assetExists != null) headChecks = new();
        this.changed = () => { headChecks?.Refresh(); changed(); };
        Spacing = 4;
        if (part?.ModelKey == "light_model")
            EditHead(part.MaterialOwner, !ReferenceEquals(part.MaterialOwner, appearance));
        else if (part?.ModelKey == "model")
        {
            Children.Add(Coordinates(part.MaterialOwner, "rotation", "Sign rotation (degrees)"));
        }
        Children.Add(error);
        headChecks?.Refresh();
    }

    void EditHead(JsonObject head, bool crossing)
    {
        var tabs = DefinitionEditorHeader.TabStrip("JunctionPhaseTabs", Phases.Select(phase =>
        {
            string caption = DefinitionDraft.Label(phase);
            var tab = DefinitionEditorHeader.Tab(phase == "pause" ? "Pause (optional)" : caption, "JunctionPhase" + caption);
            tab.Height = 36;
            tab.Content = PhasePanel(head, phase, crossing);
            return tab;
        }).ToArray());
        Children.Add(headChecks?.Field("Lamp", tabs,
            () => Issue(() => ValidateHead(head, assetExists!, crossing))) ?? (Control)tabs);
        Children.Add(Scalar(head, "glow", "Signal glow", headChecks));
        if (crossing && head["lamp_groups"] is JsonObject groups)
            Children.Add(GroupLighting(groups));
    }

    Control PhasePanel(JsonObject head, string phase, bool crossing)
    {
        var panel = new StackPanel { Spacing = 5, Margin = new(0, 5, 0, 0) };
        var filename = new TextBlock { Name = "JunctionPhaseTexture", FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var choose = Button("Choose DDS", "ChooseJunctionEmissive", "secondaryAction");
        var asset = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { filename, choose } };
        Grid.SetColumn(choose, 1);
        var textureField = CompactField("Emissive texture", asset, alignLabel: true);
        panel.Children.Add(headChecks?.Field("Emissive texture", textureField,
            () => PhaseLamps(head, phase).Any(lamp => !HasEmissive(lamp, assetExists!))
                ? "Choose an emissive DDS for the lamps in this phase." : null) ?? textureField);

        var table = new Grid
        {
            Name = "JunctionPhaseLampTable", RowSpacing = 4, ColumnSpacing = 4,
            MinWidth = crossing ? 376 : 286,
            ColumnDefinitions = new(crossing ? "*,Auto,Auto,Auto,Auto,Auto,Auto" : "*,Auto,Auto,Auto,Auto,Auto")
        };
        var tableBorder = new Border
        {
            Background = Brush.Parse("#FCF9F1"), BorderBrush = Brush.Parse("#C3BAA5"),
            BorderThickness = new(1), CornerRadius = new(4), Padding = new(5),
            Child = new ScrollViewer
            {
                Content = table, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            }
        };
        var empty = new TextBlock
        {
            Text = phase == "pause" ? "Pause is optional. Add a lamp to use it." : "No lamps in this phase.",
            FontSize = 12, TextWrapping = TextWrapping.Wrap
        };
        var add = Button("Add lamp", "AddJunctionLamp", "saveAction");
        add.HorizontalAlignment = HorizontalAlignment.Left;
        panel.Children.Add(tableBorder);
        panel.Children.Add(empty);
        panel.Children.Add(add);

        void RefreshActions()
        {
            var lamps = PhaseLamps(head, phase);
            var textures = lamps.Select(lamp => Text(lamp["emissive"])).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            filename.Text = textures.Length switch
            {
                > 1 => "Multiple textures",
                1 when textures[0].Length > 0 => Path.GetFileName(textures[0]),
                _ => "No texture selected"
            };
            add.IsEnabled = !crossing || NextLampGroup(head, phase) != null;
            choose.IsEnabled = lamps.Length > 0 || add.IsEnabled;
            ToolTip.SetTip(choose, lamps.Length == 0 ? "Choose a DDS and add the first lamp to this phase."
                : "Apply this DDS to every lamp in this phase.");
            tableBorder.IsVisible = lamps.Length > 0;
            empty.IsVisible = lamps.Length == 0;
        }

        void RefreshTable()
        {
            table.Children.Clear();
            table.RowDefinitions.Clear();
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            string[] headings = crossing ? ["Lamp ID", "Face", "Group", "X (m)", "Y (m)", "Z (m)"] :
                ["Lamp ID", "Face", "X (m)", "Y (m)", "Z (m)"];
            for (int i = 0; i < headings.Length; i++)
            {
                var caption = new TextBlock { Text = headings[i], FontWeight = FontWeight.SemiBold, FontSize = 12 };
                Grid.SetColumn(caption, i);
                table.Children.Add(caption);
            }
            foreach (var lamp in PhaseLamps(head, phase))
            {
                int row = table.RowDefinitions.Count;
                table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var id = Input("JunctionLampId", Text(lamp["id"]), value => { lamp["id"] = value; changed(); });
                AutomationProperties.SetName(id, $"Lamp {row} ID");
                var face = Choice("JunctionFace", Text(lamp["face"]), Faces, DefinitionDraft.Label,
                    value => { SetLampFace(lamp, value); changed(); });
                AutomationProperties.SetName(face, $"Lamp {row} face");
                var cells = new List<Control> { id, face };
                if (crossing)
                {
                    var groups = phase == "pause" ? Groups.Where(group => group.StartsWith("road_", StringComparison.Ordinal)) : Groups;
                    var group = Choice("JunctionGroup", Text(lamp["group"]), groups, DefinitionDraft.Label, value =>
                    {
                        lamp["group"] = value;
                        RefreshActions();
                        changed();
                    });
                    AutomationProperties.SetName(group, $"Lamp {row} crossing group");
                    cells.Add(group);
                }
                for (int axis = 0; axis < 3; axis++)
                {
                    var offset = CoordinateInput(lamp, "offset", axis, $"Lamp {row} offset");
                    offset.Width = 44;
                    cells.Add(offset);
                }
                var remove = Button("×", "RemoveJunctionLamp", "dangerAction");
                AutomationProperties.SetName(remove, $"Remove lamp {row}");
                ToolTip.SetTip(remove, "Remove lamp");
                remove.Click += (_, _) =>
                {
                    head["lights"]!.AsArray().Remove(lamp);
                    RefreshTable();
                    add.Focus();
                    changed();
                };
                cells.Add(remove);
                for (int i = 0; i < cells.Count; i++)
                {
                    Grid.SetRow(cells[i], row);
                    Grid.SetColumn(cells[i], i);
                    table.Children.Add(cells[i]);
                }
            }
            RefreshActions();
        }

        add.Click += (_, _) =>
        {
            if (AddPhaseLamp(head, phase, crossing, null) == null) return;
            RefreshTable();
            changed();
        };
        choose.Click += async (_, _) =>
        {
            try
            {
                string? path = PickEmissiveFile is {} pick ? await pick() : await ChooseEmissiveFile();
                if (path == null || !owner.IsVisible) return;
                string texture = importTexture(path);
                if (PhaseLamps(head, phase).Length == 0)
                {
                    if (AddPhaseLamp(head, phase, crossing, texture) == null) return;
                    RefreshTable();
                }
                else
                {
                    SetPhaseTexture(head, phase, texture);
                    RefreshActions();
                }
                error.Text = "";
                error.IsVisible = false;
                changed();
            }
            catch (Exception ex) { error.Text = ex.Message; error.IsVisible = true; }
        };
        RefreshTable();
        return panel;
    }

    async Task<string?> ChooseEmissiveFile()
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose an emissive DDS texture",
            FileTypeFilter = [new FilePickerFileType("DDS textures") { Patterns = ["*.dds"] }]
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    Control GroupLighting(JsonObject groups)
    {
        var body = new StackPanel { Spacing = 4 };
        foreach (var name in Groups)
        {
            if (groups[name] is not JsonObject group) continue;
            body.Children.Add(new TextBlock { Text = DefinitionDraft.Label(name), FontSize = 12, FontWeight = FontWeight.SemiBold });
            body.Children.Add(Scalar(group, "glow", "Group glow", headChecks, "Use signal glow"));
            body.Children.Add(Scalar(group, "lens_size", "Group lens size (m)", headChecks, "Game default"));
        }
        var advanced = Advanced("Signal group lighting", body);
        advanced.FontSize = 12;
        advanced.Padding = new Thickness(6, 2);
        advanced.Name = "JunctionGroupLighting";
        advanced.PropertyChanged += (_, e) => { if (e.Property == Expander.IsExpandedProperty) headChecks?.Refresh(); };
        return headChecks?.Field("Signal group lighting", advanced,
            () => advanced.IsExpanded ? null : Issue(() =>
            {
                foreach (var name in Groups)
                    if (groups[name] is JsonObject group) ValidateGroupLighting(group, DefinitionDraft.Label(name));
            })) ?? (Control)advanced;
    }
    static Button Button(string label, string name, string style) => new()
    {
        Name = name, Content = label, Classes = { "editorAction", style }, FontSize = 12,
        MinHeight = 28, Padding = new(7, 2), VerticalContentAlignment = VerticalAlignment.Center
    };

    static Grid CompactField(string label, Control input, bool alignLabel = false)
    {
        var caption = new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var field = new Grid { ColumnDefinitions = new(alignLabel ? "128,*" : "Auto,*"), ColumnSpacing = 5, Children = { caption } };
        Grid.SetColumn(input, 1);
        field.Children.Add(input);
        if (input is TextBox or ComboBox)
            AutomationProperties.SetLabeledBy(input, caption);
        return field;
    }

    static ComboBox Choice(string name, string current, IEnumerable<string> values, Func<string, string> label, Action<string> select)
    {
        var keys = (current.Length > 0 ? values.Append(current) : values).Distinct().ToList();
        var combo = new ComboBox { Name = name, ItemsSource = keys.Select(label).ToArray(), SelectedIndex = keys.IndexOf(current),
            HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 28, FontSize = 12, Padding = new(6, 2) };
        combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0 && keys[combo.SelectedIndex] != current) { current = keys[combo.SelectedIndex]; select(current); } };
        return combo;
    }
    static TextBox Input(string name, string original, Action<string> edit)
    {
        var input = new TextBox { Name = name, Text = original, MinHeight = 28, FontSize = 12, Padding = new(5, 2) };
        input.TextChanged += (_, _) =>
        {
            string value = input.Text ?? "";
            if (value == original) return;
            original = value; edit(value);
        };
        return input;
    }
    static JsonNode NumericText(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) && double.IsFinite(value)
            ? JsonValue.Create(value)! : JsonValue.Create(text)!;
    static string NumericDisplay(JsonNode? value) =>
        value?.GetValueKind() == System.Text.Json.JsonValueKind.Number
            ? double.Parse(value.ToJsonString(), CultureInfo.InvariantCulture).ToString("G", CultureInfo.CurrentCulture) : Text(value);

    Control Scalar(JsonObject row, string key, string label, CatalogueCompletion? checks, string? optional = null)
    {
        var input = Input((optional == null ? "Junction_" : "JunctionGroup_") + key, NumericDisplay(row[key]), value =>
        {
            if (optional != null && value.Length == 0) row.Remove(key);
            else row[key] = NumericText(value);
            changed();
        });
        input.Watermark = optional; AutomationProperties.SetName(input, label);
        var field = CompactField(label, input, alignLabel: true);
        return checks?.Field(label, field, () => optional != null && !row.ContainsKey(key) ? null
            : Issue(() => CheckMagnitude(row[key], label, positive: key == "lens_size"))) ?? (Control)field;
    }
    Control Coordinates(JsonObject row, string key, string label, CatalogueCompletion? checks = null, bool optional = false)
    {
        var grid = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 6 };
        for (int i = 0; i < 3; i++)
        {
            var input = CoordinateInput(row, key, i, label);
            string axis = "XYZ"[i].ToString();
            var field = CompactField(axis, input); Grid.SetColumn(field, i); grid.Children.Add(field);
        }
        var group = CompactField(label, grid, alignLabel: true);
        return (checks ?? headChecks)?.Field(label, group, () => optional && !row.ContainsKey(key) ? null
            : Issue(() => CheckVector(row[key], label))) ?? (Control)group;
    }

    TextBox CoordinateInput(JsonObject row, string key, int index, string label)
    {
        string axis = "XYZ"[index].ToString();
        var current = row[key] as JsonArray;
        string value = current != null && current.Count > index ? NumericDisplay(current[index]) : "0";
        var input = Input("Junction_" + key + axis, value, text =>
        {
            var coords = row[key] as JsonArray;
            if (coords == null || coords.Count != 3) row[key] = coords = Vector();
            coords[index] = NumericText(text);
            changed();
        });
        AutomationProperties.SetName(input, label + " " + axis);
        return input;
    }
}
