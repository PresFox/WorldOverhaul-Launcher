using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace WorldOverhaul.Injector;

internal sealed partial class JunctionSignalsEditor : StackPanel
{
    // Keep an unchecked crossing recoverable while this draft is open. Rebuilding
    // the part list recreates the controls but keeps the same detached JSON draft.
    static readonly ConditionalWeakTable<JsonObject, JsonObject> RemovedCrossings = new();
    readonly Window owner;
    readonly Func<string, string> importTexture;
    readonly Action changed;
    readonly TextBlock error = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brush.Parse("#9C352A") };

    internal JunctionSignalsEditor(Window owner, JsonObject appearance, AssemblyPart? part, Func<string, string> importTexture,
        Action structureChanged, Action changed)
    {
        this.owner = owner;
        this.importTexture = importTexture;
        this.changed = changed;
        Spacing = 6;
        var include = new CheckBox { Name = "IncludeJunctionCrossing", Content = "Include pedestrian crossing signals", IsChecked = appearance["pedestrian_crossing"] != null };
        include.Click += (_, _) =>
        {
            if (include.IsChecked == true)
            {
                appearance["pedestrian_crossing"] = RemovedCrossings.TryGetValue(appearance, out var previous) ? previous : BlankCrossing();
                RemovedCrossings.Remove(appearance);
            }
            else if (appearance["pedestrian_crossing"] is JsonObject crossing)
            {
                appearance.Remove("pedestrian_crossing");
                RemovedCrossings.Remove(appearance);
                RemovedCrossings.Add(appearance, crossing);
            }
            structureChanged();
        };
        Children.Add(include);
        if (part?.ModelKey == "light_model")
            EditHead(part.MaterialOwner, !ReferenceEquals(part.MaterialOwner, appearance));
        else if (part?.ModelKey == "model")
        {
            Children.Add(Coordinates(part.MaterialOwner, "offset", "Sign offset (m)"));
            Children.Add(Coordinates(part.MaterialOwner, "rotation", "Sign rotation (degrees)"));
        }
        Children.Add(error);
    }

    void EditHead(JsonObject head, bool crossing)
    {
        var lights = head["lights"]!.AsArray();
        var picker = new ComboBox { Name = "JunctionLamp", HorizontalAlignment = HorizontalAlignment.Stretch };
        var fields = new StackPanel { Spacing = 6 };
        var add = Button("Add lamp", "AddJunctionLamp", "saveAction");
        var remove = Button("Remove lamp", "RemoveJunctionLamp", "dangerAction");
        var actions = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 6 };
        actions.Children.Add(picker);
        Grid.SetColumn(add, 1); actions.Children.Add(add);
        Grid.SetColumn(remove, 2); actions.Children.Add(remove);
        Children.Add(Field("Signal glow", Scalar(head, "glow", "Signal glow")));
        Children.Add(Field("Lamp", actions));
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
            fields.Children.Add(Pair(Field("Phase", phase), Field("Face", face)));
            var id = Input("JunctionLampId", Text(lamp["id"]), value => { lamp["id"] = value; RefreshLabel(); changed(); });
            if (crossing)
            {
                var groupPicker = Choice("JunctionGroup", group, Groups, DefinitionDraft.Label,
                    value => { lamp["group"] = value; SelectLamp(); changed(); });
                fields.Children.Add(Pair(Field("Lamp ID", id), Field("Group", groupPicker)));
                if (head["lamp_groups"]?[group] is JsonObject groupSettings)
                    fields.Children.Add(Pair(Field("Group glow", Scalar(groupSettings, "glow", "Group glow", "Use signal glow")),
                        Field("Group lens size (m)", Scalar(groupSettings, "lens_size", "Group lens size", "Game default"))));
            }
            else fields.Children.Add(Field("Lamp ID", id));
            fields.Children.Add(Coordinates(lamp, "offset", "Lamp offset (m)"));
            fields.Children.Add(Coordinates(lamp, "rotation", "Lamp rotation (degrees)"));
            var filename = new TextBlock { Text = FileLabel(lamp), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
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
                    lamp["emissive"] = importTexture(path); filename.Text = FileLabel(lamp); error.Text = ""; changed();
                }
                catch (Exception ex) { error.Text = ex.Message; }
            };
            var asset = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6 };
            asset.Children.Add(filename); Grid.SetColumn(choose, 1); asset.Children.Add(choose);
            fields.Children.Add(Field("Emissive texture", asset));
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
    static StackPanel Field(string title, Control input) => new() { Spacing = 2, Children = { new TextBlock { Text = title }, input } };
    static Grid Pair(Control a, Control b)
    {
        var row = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8 };
        row.Children.Add(a); Grid.SetColumn(b, 1); row.Children.Add(b); return row;
    }
    static Button Button(string label, string name, string style) => new() { Name = name, Content = label, Classes = { "editorAction", style } };

    static ComboBox Choice(string name, string current, IEnumerable<string> values, Func<string, string> label, Action<string> select)
    {
        var keys = (current.Length > 0 ? values.Append(current) : values).Distinct().ToList();
        var combo = new ComboBox { Name = name, ItemsSource = keys.Select(label).ToArray(), SelectedIndex = keys.IndexOf(current), HorizontalAlignment = HorizontalAlignment.Stretch };
        combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0 && keys[combo.SelectedIndex] != current) { current = keys[combo.SelectedIndex]; select(current); } };
        return combo;
    }
    static TextBox Input(string name, string original, Action<string> edit)
    {
        var input = new TextBox { Name = name, Text = original };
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

    TextBox Scalar(JsonObject row, string key, string label, string? optional = null)
    {
        var input = Input((optional == null ? "Junction_" : "JunctionGroup_") + key, NumericDisplay(row[key]), value =>
        {
            if (optional != null && value.Length == 0) row.Remove(key);
            else row[key] = NumericText(value);
            changed();
        });
        input.Watermark = optional; AutomationProperties.SetName(input, label); return input;
    }
    Control Coordinates(JsonObject row, string key, string label)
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
            var field = Field(axis, input); Grid.SetColumn(field, i); grid.Children.Add(field);
        }
        return Field(label, grid);
    }
}
