using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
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
    CatalogueCompletion? lampChecks;
    readonly TextBlock error = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap, Foreground = Brush.Parse("#9C352A") };

    internal JunctionSignalsEditor(Window owner, JsonObject appearance, AssemblyPart? part, Func<string, string> importTexture,
        Action changed, Func<string,bool>? assetExists = null)
    {
        this.owner = owner;
        this.importTexture = importTexture;
        this.assetExists = assetExists;
        if (assetExists != null) headChecks = new();
        this.changed = () => { headChecks?.Refresh(); lampChecks?.Refresh(); changed(); };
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
        var lights = head["lights"]!.AsArray();
        var picker = new ComboBox { Name = "JunctionLamp", HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 28, FontSize = 12, Padding = new(6, 2) };
        AutomationProperties.SetName(picker, "Lamp");
        var fields = new StackPanel { Spacing = 4 };
        var add = Button("Add lamp", "AddJunctionLamp", "saveAction");
        var remove = Button("Remove lamp", "RemoveJunctionLamp", "dangerAction");
        var actions = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 6 };
        actions.Children.Add(picker);
        Grid.SetColumn(add, 1); actions.Children.Add(add);
        Grid.SetColumn(remove, 2); actions.Children.Add(remove);
        Children.Add(Scalar(head, "glow", "Signal glow", headChecks));
        var lampField = CompactField("Lamp", actions, alignLabel: true);
        Children.Add(headChecks?.Field("Lamp", lampField,
            () => Issue(() => ValidateHead(head, assetExists!, crossing))) ?? (Control)lampField);
        Children.Add(fields);

        (string Group, string Phase)? NextCrossingLamp()
        {
            foreach (string group in Groups)
                foreach (string phase in Phases.Where(p => p != "pause" || !group.StartsWith("ped_", StringComparison.Ordinal)))
                    if (!lights.OfType<JsonObject>().Any(l => Text(l["group"]) == group && Text(l["light"]).Equals(phase, StringComparison.OrdinalIgnoreCase)))
                        return (group, phase);
            return null;
        }
        bool updating = false;
        void SelectLamp()
        {
            if (updating) return;
            fields.Children.Clear();
            if (assetExists != null) lampChecks = new();
            int i = picker.SelectedIndex;
            remove.IsEnabled = i >= 0;
            add.IsEnabled = !crossing || NextCrossingLamp() != null;
            if (i < 0 || lights[i] is not JsonObject lamp) return;
            var option = (ComboBoxItem)picker.SelectedItem!;
            var group = crossing ? Text(lamp["group"]) : "";
            void RefreshLabel() => option.Content = LampName(lamp, i);
            var phase = Choice("JunctionPhase", Text(lamp["light"]), Phases.Where(p => p != "pause" || !group.StartsWith("ped_", StringComparison.Ordinal)),
                PhaseName, value => { lamp["light"] = value; RefreshLabel(); add.IsEnabled = !crossing || NextCrossingLamp() != null; changed(); });
            var face = Choice("JunctionFace", Text(lamp["face"]), Faces, DefinitionDraft.Label,
                value => { lamp["face"] = value; RefreshLabel(); changed(); });
            fields.Children.Add(Pair(CompactField("Phase", phase), CompactField("Face", face)));
            var id = Input("JunctionLampId", Text(lamp["id"]), value => { lamp["id"] = value; RefreshLabel(); changed(); });
            Control? groupLighting = null;
            if (crossing)
            {
                var groupPicker = Choice("JunctionGroup", group, Groups, DefinitionDraft.Label,
                    value => { lamp["group"] = value; SelectLamp(); changed(); });
                var idField = CompactField("Lamp ID", id);
                var requiredId = lampChecks?.Field("Lamp ID", idField, () =>
                    string.IsNullOrEmpty(Text(lamp["id"])) || lights.OfType<JsonObject>().Count(l => Text(l["id"]) == Text(lamp["id"])) != 1
                        ? "Enter a unique ID for this crossing lamp." : null) ?? (Control)idField;
                fields.Children.Add(Pair(requiredId, CompactField("Group", groupPicker)));
                if (head["lamp_groups"]?[group] is JsonObject groupSettings)
                {
                    var advanced = Advanced("Signal group lighting", new StackPanel { Spacing = 4, Children = {
                        Scalar(groupSettings, "glow", "Group glow", lampChecks, "Use signal glow"),
                        Scalar(groupSettings, "lens_size", "Group lens size (m)", lampChecks, "Game default") } });
                    advanced.FontSize = 12;
                    advanced.Padding = new Thickness(6, 2);
                    advanced.Name = "JunctionGroupLighting";
                    groupLighting = lampChecks?.Field("Signal group lighting", advanced,
                        () => advanced.IsExpanded ? null : Issue(() => ValidateGroupLighting(groupSettings, "Group"))) ?? (Control)advanced;
                    advanced.PropertyChanged += (_, e) => { if (e.Property == Expander.IsExpandedProperty) lampChecks?.Refresh(); };
                }
            }
            else fields.Children.Add(CompactField("Lamp ID", id, alignLabel: true));
            fields.Children.Add(Coordinates(lamp, "offset", "Lamp offset (m)", lampChecks));
            fields.Children.Add(Coordinates(lamp, "rotation", "Lamp rotation (degrees)", lampChecks, optional: true));
            var filename = new TextBlock { Text = FileLabel(lamp), FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis };
            var choose = Button("Choose DDS", "ChooseJunctionEmissive", "secondaryAction");
            choose.Click += async (_, _) =>
            {
                try
                {
                    var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    {
                        Title = "Choose an emissive DDS texture", FileTypeFilter = [new FilePickerFileType("DDS textures") { Patterns = ["*.dds"] }]
                    });
                    if (files.FirstOrDefault()?.TryGetLocalPath() is not {} path || !owner.IsVisible) return;
                    lamp["emissive"] = importTexture(path); filename.Text = FileLabel(lamp);
                    error.Text = ""; error.IsVisible = false; changed();
                }
                catch (Exception ex) { error.Text = ex.Message; error.IsVisible = true; }
            };
            var asset = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6 };
            asset.Children.Add(filename); Grid.SetColumn(choose, 1); asset.Children.Add(choose);
            var textureField = CompactField("Emissive texture", asset, alignLabel: true);
            fields.Children.Add(lampChecks?.Field("Emissive texture", textureField,
                () => HasEmissive(lamp, assetExists!) ? null : "Choose the DDS that glows when this lamp is lit.") ?? (Control)textureField);
            if (groupLighting != null) fields.Children.Add(groupLighting);
            lampChecks?.Refresh();
        }
        void Refresh(int index)
        {
            updating = true;
            picker.ItemsSource = lights.Select((node, i) => new ComboBoxItem { Content = LampName(node!.AsObject(), i) }).ToArray();
            picker.SelectedIndex = lights.Count == 0 ? -1 : Math.Clamp(index, 0, lights.Count - 1);
            updating = false;
            SelectLamp();
        }
        picker.SelectionChanged += (_, _) => SelectLamp();
        add.Click += (_, _) =>
        {
            var next = crossing ? NextCrossingLamp() : null;
            if (crossing && next == null) return;
            int suffix = 1;
            while (lights.OfType<JsonObject>().Any(row => Text(row["id"]) == "lamp_" + suffix)) suffix++;
            lights.Add(Lamp("lamp_" + suffix, next?.Phase ?? "wait", next?.Group.Split('_')[1] ?? "front", next?.Group));
            Refresh(lights.Count - 1); changed();
        };
        remove.Click += (_, _) =>
        {
            int i = picker.SelectedIndex;
            if (i < 0) return;
            lights.RemoveAt(i); Refresh(i); changed();
        };
        Refresh(0);
    }

    static string LampName(JsonObject lamp, int index) =>
        $"{index + 1}. {(string.IsNullOrEmpty(Text(lamp["id"])) ? "Lamp" : Text(lamp["id"]))} · {PhaseName(Text(lamp["light"]))}";
    static string PhaseName(string phase) => phase switch { "wait" => "Red (stop)", "pause" => "Amber", "go" => "Green (go)", _ => phase };
    static string FileLabel(JsonObject lamp) => string.IsNullOrEmpty(Text(lamp["emissive"])) ? "No texture selected" : Path.GetFileName(Text(lamp["emissive"]));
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
            int index = i; string axis = "XYZ"[i].ToString();
            var current = row[key] as JsonArray;
            string value = current != null && current.Count > i ? NumericDisplay(current[i]) : "0";
            var input = Input("Junction_" + key + axis, value, text =>
            {
                var coords = row[key] as JsonArray;
                if (coords == null || coords.Count != 3) row[key] = coords = Vector();
                coords[index] = NumericText(text); changed();
            });
            AutomationProperties.SetName(input, label + " " + axis);
            var field = CompactField(axis, input); Grid.SetColumn(field, i); grid.Children.Add(field);
        }
        var group = CompactField(label, grid, alignLabel: true);
        return (checks ?? headChecks)?.Field(label, group, () => optional && !row.ContainsKey(key) ? null
            : Issue(() => CheckVector(row[key], label))) ?? (Control)group;
    }
}
