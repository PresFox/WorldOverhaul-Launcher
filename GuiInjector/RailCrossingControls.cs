using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static WorldOverhaul.Injector.CatalogueEditorFields;

namespace WorldOverhaul.Injector;

internal sealed class RailCrossingControls : StackPanel
{
    readonly Window owner;
    readonly JsonObject view;
    readonly Func<string, string> importEmissive;
    readonly Action changed;
    readonly Func<string, bool> assetExists;
    readonly CatalogueCompletion checks = new();
    readonly StackPanel lampRows = new() { Spacing = 6 };
    readonly TextBlock importStatus = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    internal Func<FilePickerOpenOptions, Task<string?>>? PickEmissiveFile { get; init; }

    internal RailCrossingControls(Window owner, JsonObject view, AssemblyPart? selected,
        Func<string, string> importEmissive, Action changed, Func<string, bool> assetExists)
    {
        this.owner = owner;
        this.view = view;
        this.importEmissive = importEmissive;
        this.changed = changed;
        this.assetExists = assetExists;
        Spacing = 8;
        if (selected?.ModelKey == "barrier_model")
            EditBarrier();
        else if (selected?.ModelKey == "pole_model")
            EditPole();
        checks.Refresh();
    }

    internal static Control PreviewState(bool closed, Action<bool> changed)
    {
        var state = new ComboBox
        {
            Name = "RailCrossingPreviewState", ItemsSource = new[] { "Open", "Closed" },
            SelectedIndex = closed ? 1 : 0
        };
        state.SelectionChanged += (_, _) =>
        {
            if (state.SelectedIndex >= 0) changed(state.SelectedIndex == 1);
        };
        return Field("Crossing preview state", state);
    }

    void EditBarrier()
    {
        var barrier = view["barrier"] as JsonObject ?? new JsonObject();
        void Set(string key, JsonNode value)
        {
            if (barrier.Parent == null) view["barrier"] = barrier;
            barrier[key] = value;
            Changed();
        }
        Children.Add(VectorField(barrier, "pivot", "Hinge pivot (m)", Set));
        Children.Add(VectorField(barrier, "axis", "Rotation axis", Set));
        Children.Add(Pair(
            NumberField(barrier, "open_angle", "Open angle (rad)", Set),
            NumberField(barrier, "closed_angle", "Closed angle (rad)", Set)));
    }

    void EditPole()
    {
        var mirrorOwner = MirrorOwner(view);
        var mirror = new CheckBox
        {
            Name = "RailCrossingMirror", Content = "Mirror crossing models on X",
            IsChecked = mirrorOwner["mirror_x"]?.GetValueKind() == JsonValueKind.True
        };
        mirror.IsCheckedChanged += (_, _) =>
        {
            if (view["mesh_load"] is not JsonObject) view.Remove("mesh_load");
            mirrorOwner["mirror_x"] = mirror.IsChecked == true;
            Changed();
        };
        Children.Add(checks.Field("Mirror crossing models on X", mirror, () => Issue(() => ValidateMirror(view))));
        Children.Add(NumberField(view, "glow", "Signal glow",
            (key, value) => { view[key] = value; Changed(); }));
        Children.Add(checks.Field("Warning lights", lampRows, () => Issue(() => ValidateLights(view, assetExists))));
        var add = CatalogueAppearanceTable.ActionButton("AddRailCrossingLamp", "Add warning light", () =>
        {
            if (view["lights"] is not JsonArray lights) view["lights"] = lights = new JsonArray();
            int suffix = 1;
            var names = lights.OfType<JsonObject>().Select(lamp => Text(lamp["light"])).ToHashSet(StringComparer.OrdinalIgnoreCase);
            while (names.Contains("warning_" + suffix)) suffix++;
            var lamp = new JsonObject
            {
                ["light"] = "warning_" + suffix, ["offset"] = new JsonArray(0, 0, 0),
                ["yaw"] = 0, ["flash_phase"] = (suffix - 1) % 2, ["emissive"] = ""
            };
            lights.Add(lamp);
            RebuildLamps(lamp);
            Changed();
        }, "saveAction");
        add.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(add);
        Children.Add(importStatus);
        RebuildLamps();
    }

    void RebuildLamps(JsonObject? expanded = null)
    {
        lampRows.Children.Clear();
        if (view["lights"] is not JsonArray { Count: > 0 } lights)
        {
            lampRows.Children.Add(new TextBlock { Text = "No warning lights", FontSize = 12 });
            return;
        }
        for (int i = 0; i < lights.Count; i++)
        {
            int index = i;
            var remove = CatalogueAppearanceTable.ActionButton("RemoveRailCrossingLamp" + index, "Remove light", () =>
            {
                lights.RemoveAt(index);
                RebuildLamps();
                Changed();
            }, "dangerAction");
            remove.HorizontalAlignment = HorizontalAlignment.Left;
            if (lights[index] is not JsonObject lamp)
            {
                lampRows.Children.Add(Field($"Invalid warning light {index + 1}", remove));
                continue;
            }
            var body = new StackPanel { Spacing = 5 };
            string label = LampLabel(lamp, index);
            var editor = Advanced(label, body);
            editor.IsExpanded = expanded == null ? index == 0 : ReferenceEquals(expanded, lamp);
            var name = new TextBox { Name = "RailCrossingLampName" + index, Text = Text(lamp["light"]) };
            name.TextChanged += (_, _) =>
            {
                string text = name.Text ?? "";
                if (text == Text(lamp["light"])) return;
                lamp["light"] = text;
                editor.Header = LampLabel(lamp, index);
                Changed();
            };
            void Set(string key, JsonNode value) { lamp[key] = value; Changed(); }
            body.Children.Add(Field("Light name", name));
            body.Children.Add(VectorField(lamp, "offset", "Light offset (m)", Set, index));
            body.Children.Add(Pair(
                NumberField(lamp, "yaw", "Yaw (rad)", Set, index),
                NumberField(lamp, "flash_phase", "Flash phase", Set, index)));
            if (lamp.ContainsKey("world_offset_m"))
                body.Children.Add(VectorField(lamp, "world_offset_m", "World offset (m)", Set, index));
            body.Children.Add(TextureField(lamp, index));
            body.Children.Add(remove);
            lampRows.Children.Add(editor);
        }
    }

    Control TextureField(JsonObject lamp, int index)
    {
        var filename = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        void Refresh()
        {
            string file = Text(lamp["emissive"]);
            filename.Text = file.Length == 0 ? "No texture selected" : Path.GetFileName(file);
            ToolTip.SetTip(filename, file);
        }
        Refresh();
        var choose = CatalogueAppearanceTable.ActionButton("ChooseRailCrossingEmissive" + index, "Choose texture");
        choose.Click += async (_, _) =>
        {
            choose.IsEnabled = false;
            DirectoryInfo? staging = null;
            bool CanApply() => owner.IsVisible && IsEffectivelyVisible && IsEffectivelyEnabled && TopLevel.GetTopLevel(choose) == owner;
            try
            {
                var options = new FilePickerOpenOptions
                {
                    Title = "Choose a warning-light emissive texture",
                    FileTypeFilter = [new FilePickerFileType("Textures (DDS, PNG, JPEG)") { Patterns = ["*.dds", "*.png", "*.jpg", "*.jpeg"] }]
                };
                string? path = PickEmissiveFile is { } pick ? await pick(options) :
                    (await owner.StorageProvider.OpenFilePickerAsync(options)).FirstOrDefault()?.TryGetLocalPath();
                if (path == null || !CanApply()) return;
                staging = Directory.CreateTempSubdirectory("wo-rail-crossing-emissive-");
                string directory = staging.FullName;
                var result = await Task.Run(() => ModelTextureImport.Prepare(path, SurfaceTextureKind.Diffuse, directory));
                if (!CanApply()) return;
                lamp["emissive"] = importEmissive(result.Path);
                Refresh();
                ShowImportStatus(result.Message, error: false);
                Changed();
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
                ArgumentException or InvalidOperationException or NotSupportedException)
            {
                if (CanApply()) ShowImportStatus("The texture could not be imported. " + ex.Message, error: true);
            }
            finally
            {
                if (staging != null) Release(staging);
                choose.IsEnabled = true;
            }
        };
        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { filename, choose } };
        Grid.SetColumn(choose, 1);
        return Field("Emissive texture", row);
    }

    void ShowImportStatus(string message, bool error)
    {
        importStatus.Text = message;
        importStatus.Foreground = Brush.Parse(error ? "#9C352A" : "#2F6846");
        importStatus.IsVisible = true;
    }

    static void Release(DirectoryInfo staging)
    {
        string path = Path.GetFullPath(staging.FullName);
        if (!string.Equals(Path.GetDirectoryName(path), Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())),
            StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(path).StartsWith("wo-rail-crossing-emissive-", StringComparison.Ordinal))
            return;
        try { Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    Control VectorField(JsonObject row, string key, string label, Action<string, JsonNode> set, int? lamp = null)
    {
        var grid = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 6 };
        for (int i = 0; i < 3; i++)
        {
            int component = i;
            string axis = "XYZ"[i].ToString();
            var original = row[key] as JsonArray;
            var input = NumberInput(key + axis, original != null && original.Count > i ? original[i] : null, value =>
            {
                var vector = row[key] is JsonArray { Count: 3 } current ? (JsonArray)current.DeepClone() :
                    key == "axis" ? new JsonArray(0, 0, 1) : new JsonArray(0, 0, 0);
                vector[component] = value;
                set(key, vector);
            }, lamp);
            var entry = Field(axis, input);
            AutomationProperties.SetName(input, label + " " + axis);
            Grid.SetColumn(entry, i);
            grid.Children.Add(entry);
        }
        var field = Field(label, grid);
        return lamp.HasValue ? field : checks.Field(label, field, () => Issue(() => ValidateVector(row[key], label, key == "axis")));
    }

    Control NumberField(JsonObject row, string key, string label, Action<string, JsonNode> set, int? lamp = null)
    {
        var input = NumberInput(key, row[key], value => set(key, value), lamp);
        var field = Field(label, input);
        return lamp.HasValue ? field : checks.Field(label, field, () => Issue(() =>
        {
            double value = JunctionSignalsEditor.Number(row[key], label);
            if (key == "glow" && value < 0) throw new InvalidDataException("Signal glow must be zero or greater.");
        }));
    }

    static TextBox NumberInput(string key, JsonNode? value, Action<JsonNode> edit, int? lamp)
    {
        string text = value?.GetValueKind() == JsonValueKind.Number &&
            double.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            ? number.ToString("G", CultureInfo.CurrentCulture) : Text(value);
        var input = new TextBox { Name = "RailCrossing_" + key + lamp, Text = text };
        input.TextChanged += (_, _) =>
        {
            string next = input.Text ?? "";
            if (text == next) return;
            text = next;
            edit(double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double parsed) && double.IsFinite(parsed)
                ? JsonValue.Create(parsed)! : JsonValue.Create(text)!);
        };
        return input;
    }

    void Changed()
    {
        checks.Refresh();
        changed();
    }

    internal static string? PartIssue(JsonObject view, AssemblyPart part, Func<string, bool> assetExists) => Issue(() =>
    {
        if (part.ModelKey == "pole_model") ValidatePole(view, assetExists);
        else if (part.ModelKey == "barrier_model") ValidateBarrier(view);
    });

    internal static void Validate(JsonObject view, Func<string, bool> assetExists)
    {
        ValidatePole(view, assetExists);
        ValidateBarrier(view);
    }

    static void ValidatePole(JsonObject view, Func<string, bool> assetExists)
    {
        ValidateMirror(view);
        if (JunctionSignalsEditor.Number(view["glow"], "Signal glow") < 0)
            throw new InvalidDataException("Signal glow must be zero or greater.");
        ValidateLights(view, assetExists);
    }

    static JsonObject MirrorOwner(JsonObject view) =>
        view["mesh_load"] is JsonObject options && options.ContainsKey("mirror_x") ? options : view;

    static void ValidateMirror(JsonObject view)
    {
        if (view.ContainsKey("mesh_load") && view["mesh_load"] is not JsonObject)
            throw new InvalidDataException("Crossing model load options must be an object.");
        var source = MirrorOwner(view);
        if (source.ContainsKey("mirror_x") && source["mirror_x"]?.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidDataException("Mirror crossing models on X must be a boolean.");
    }

    static void ValidateBarrier(JsonObject view)
    {
        if (view["barrier"] is not JsonObject barrier) throw new InvalidDataException("Set the barrier motion.");
        ValidateVector(barrier["pivot"], "Hinge pivot");
        ValidateVector(barrier["axis"], "Rotation axis", nonzero: true);
        JunctionSignalsEditor.Number(barrier["open_angle"], "Open angle");
        JunctionSignalsEditor.Number(barrier["closed_angle"], "Closed angle");
    }

    static void ValidateLights(JsonObject view, Func<string, bool> assetExists)
    {
        if (!view.ContainsKey("lights")) return;
        if (view["lights"] is not JsonArray lights) throw new InvalidDataException("Warning lights must be a list.");
        for (int i = 0; i < lights.Count; i++)
        {
            string label = $"Warning light {i + 1}";
            if (lights[i] is not JsonObject lamp || string.IsNullOrWhiteSpace(Text(lamp["light"])))
                throw new InvalidDataException(label + " requires a name.");
            ValidateVector(lamp["offset"], label + " offset");
            if (lamp.ContainsKey("world_offset_m")) ValidateVector(lamp["world_offset_m"], label + " world offset");
            JunctionSignalsEditor.Number(lamp["yaw"], label + " yaw");
            double phase = JunctionSignalsEditor.Number(lamp["flash_phase"], label + " flash phase");
            if (phase < 0 || phase > uint.MaxValue || phase != Math.Truncate(phase))
                throw new InvalidDataException(label + " flash phase must be an unsigned 32-bit integer.");
            string path = Text(lamp["emissive"]);
            if (!Path.GetExtension(path).Equals(".dds", StringComparison.OrdinalIgnoreCase) || Path.IsPathRooted(path) ||
                path.Replace('\\', '/').Split('/').Any(segment => segment is "" or "." or "..") || !assetExists(path))
                throw new InvalidDataException(label + " needs a local emissive DDS texture.");
        }
    }

    static void ValidateVector(JsonNode? node, string label, bool nonzero = false)
    {
        if (node is not JsonArray { Count: 3 } vector) throw new InvalidDataException(label + " requires X, Y and Z.");
        bool allZero = true;
        foreach (var component in vector)
            allZero &= (float)JunctionSignalsEditor.Number(component, label) == 0;
        if (nonzero && allZero) throw new InvalidDataException(label + " must be nonzero.");
    }

    static string? Issue(Action validate)
    {
        try { validate(); return null; }
        catch (InvalidDataException ex) { return ex.Message; }
    }

    static string LampLabel(JsonObject lamp, int index)
    {
        string name = Text(lamp["light"]);
        return name.Length == 0 ? $"Warning light {index + 1}" : DefinitionDraft.Label(name);
    }

    static string Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out string? text) ? text : "";
}
