using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Layout;

namespace WorldOverhaul.Injector;

internal sealed partial class RailClassSectionControls
{
    private void AddAppearance(StackPanel root, string key, RailClassAssetTarget target, Action redraw)
    {
        bool modelPart = key is "SLEEPER_MODEL" or "CATANARY_SET" or "SIGNAL_MODEL" or "TRAM_POLES";
        if (modelPart)
        {
            var models = new CatalogueAppearanceTable("Model", "*,Auto", "File", "Action");
            models.AddRow(FileLabel(target.ModelPath), CatalogueAppearanceTable.ActionButton("RailClassChangeModel",
                target.ModelPath == null ? "Add model" : "Change model", () => _ = Run(redraw, async () =>
                {
                    using var files = await CatalogueModelImportDialog.PickAsync(owner, gameRoot);
                    if (files == null || disposed) return false;
                    draft.Assets.ApplyModel(CurrentTarget(target), files);
                    return true;
                })));
            root.Children.Add(models);
        }
        if (target.MaterialPath is not { Length: > 0 } materialPath || !File.Exists(materialPath)) return;
        if (key == "SLEEPER_MODEL" && draft.Settings.ContainsKey("SLEEPER_MATERIAL"))
            root.Children.Add(Hint("The railway uses the material selected under Sleeper material."));

        var materials = CatalogueMaterialBlocks.Read(RoadContentLibrary.ReadAuthoredMaterial(materialPath));
        if (materials.Count == 0)
        {
            root.Children.Add(Hint("The material has no named submaterials."));
            return;
        }
        string selectionKey = key + ":" + target.Label;
        string? selected = selectedSubmaterials.GetValueOrDefault(selectionKey);
        if (selected == null || !materials.ContainsKey(selected)) selected = materials.Keys.First();
        var appearance = new StackPanel { Spacing = 6, Margin = new(8) };
        appearance.Children.Add(Field("Material file", FileLabel(materialPath)));
        var picker = Picker("RailClassSubmaterial", "Submaterial", materials.Keys.ToArray(), selected);
        var textures = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        appearance.Children.Add(Field("Submaterial", picker));
        appearance.Children.Add(textures);
        string? modelPath = target.ModelPath;
        Button? edit = null;
        if (modelPath != null && File.Exists(modelPath))
        {
            edit = CatalogueAppearanceTable.ActionButton("EditCatalogueTexture", "Edit texture", () => _ = Run(redraw, async () =>
            {
                using var files = await CatalogueModelImportDialog.EditTextureAsync(owner, gameRoot, modelPath, materialPath,
                    picker.SelectedItem as string);
                if (files == null || disposed) return false;
                draft.Assets.ApplyTexture(CurrentTarget(target), files);
                return true;
            }));
        }
        picker.SelectionChanged += (_, _) => RenderTextures();
        RenderTextures();
        root.Children.Add(CatalogueAppearanceTable.ScrollableSection("Material settings", appearance, edit));

        void RenderTextures()
        {
            if (picker.SelectedItem is not string submaterial) return;
            selectedSubmaterials[selectionKey] = submaterial;
            var maps = new Dictionary<int, string>();
            foreach (System.Text.RegularExpressions.Match match in CatalogueMaterialTuning.TextureLine.Matches(materials[submaterial]))
            {
                if (int.TryParse(match.Groups["slot"].Value, CultureInfo.InvariantCulture, out int slot))
                    maps.TryAdd(slot, match.Groups["file"].Value.Trim().Trim('"'));
            }
            var table = edit == null ? new CatalogueAppearanceTable(null, "Auto,*,Auto", "Map", "File", "Action")
                : new CatalogueAppearanceTable(null, "Auto,*", "Map", "File");
            foreach (var (slot, kind, label) in new[]
            {
                (0, SurfaceTextureKind.Diffuse, "Diffuse"), (1, SurfaceTextureKind.Specular, "Specular"),
                (2, SurfaceTextureKind.Normal, "Bump")
            })
            {
                string? current = maps.GetValueOrDefault(slot);
                if (edit != null)
                {
                    table.AddRow(Hint(label), FileLabel(current));
                    continue;
                }
                var button = CatalogueAppearanceTable.ActionButton("RailClassTexture_" + kind,
                    current == null ? "Add texture" : "Edit texture", () => _ = Run(redraw, async () =>
                    {
                        string? path = await PickTexture("Choose a " + label.ToLowerInvariant() + " texture");
                        if (path == null) return false;
                        draft.Assets.ReplaceTexture(CurrentTarget(target), submaterial, kind, path);
                        return true;
                    }));
                table.AddRow(Hint(label), FileLabel(current), button);
            }
            foreach (var (slot, file) in maps.Where(pair => pair.Key > 2).OrderBy(pair => pair.Key))
            {
                var label = Hint($"Slot {slot}");
                if (edit == null) table.AddRow(label, FileLabel(file), new TextBlock());
                else table.AddRow(label, FileLabel(file));
            }
            textures.Content = table;
        }
    }

    private void AddSpecialFields(StackPanel root, string key, RailClassAssetTarget target, Action redraw)
    {
        var parameters = new StackPanel { Spacing = 6, Margin = new(8) };
        var reads = new List<Action<JsonObject>>();
        var savedValues = new Dictionary<NumericUpDown, decimal?>();
        var metadata = target.Metadata;
        if (key == "SIGNAL_MODEL")
        {
            if (metadata["glow"] is JsonValue glow)
                AddScalarField("RailClassSignalGlow", "Glow scale", "glow", glow, 0);
            if (metadata["lights"] is JsonArray lights)
            {
                var adjusted = (JsonArray)lights.DeepClone();
                var lampOperations = new List<Action>();
                for (int i = 0; i < adjusted.Count; i++)
                {
                    if (adjusted[i] is not JsonObject lamp) continue;
                    string name = lamp["id"]?.GetValue<string>() ?? (i + 1).ToString(CultureInfo.InvariantCulture);
                    if (lamp["offset"] is {} position)
                        AddVectorField($"RailClassSignalPosition{i}", name + " lamp offset (m)", position,
                            values => lamp["offset"] = WriteVector(values, position), lampOperations);
                    if (lamp["world_offset_m"] is {} world)
                        AddVectorField($"RailClassSignalWorldOffset{i}", name + " world offset (m)", world,
                            values => lamp["world_offset_m"] = WriteVector(values, world), lampOperations);
                    if (lamp["yaw_radians"] is JsonValue angle)
                    {
                        var yaw = Track($"RailClassSignalYaw{i}", ParseNumber(angle.ToString()));
                        parameters.Children.Add(Field(name + " yaw (radians)", yaw));
                        lampOperations.Add(() =>
                        {
                            if (yaw.Value != savedValues[yaw]) lamp["yaw_radians"] = Required(yaw);
                        });
                    }
                }
                reads.Add(output =>
                {
                    lampOperations.ForEach(operation => operation());
                    output["lights"] = adjusted.DeepClone();
                });
            }
            if (target.SignalTexturePaths.Count > 0)
            {
                var table = new CatalogueAppearanceTable("Emissive textures", "Auto,*,Auto", "Aspect", "File", "Action");
                foreach (var (colour, file) in target.SignalTexturePaths)
                {
                    var replace = CatalogueAppearanceTable.ActionButton("RailClassSignalTexture_" + colour, "Edit texture",
                        () => _ = Run(redraw, async () =>
                        {
                            string? path = await PickTexture("Choose an emissive DDS texture", ddsOnly: true);
                            if (path == null) return false;
                            draft.Assets.ReplaceSignalTexture(CurrentTarget(target), colour, path);
                            return true;
                        }));
                    table.AddRow(Hint(colour), FileLabel(file), replace);
                }
                root.Children.Add(table);
            }
        }
        if (key == "CATANARY_SET" && metadata["wires"] is JsonArray wires)
        {
            var adjusted = (JsonArray)wires.DeepClone();
            var wireOperations = new List<Action>();
            for (int i = 0; i < adjusted.Count; i++)
            {
                if (adjusted[i] is not JsonObject wire || wire["offset"] is not JsonArray offset) continue;
                string name = wire["wire"]?.GetValue<string>() ?? (i + 1).ToString(CultureInfo.InvariantCulture);
                AddVectorField($"RailClassWireOffset{i}", name + " wire attachment (m)",
                    offset, values => wire["offset"] = WriteVector(values, offset),
                    wireOperations);
            }
            reads.Add(output =>
            {
                wireOperations.ForEach(operation => operation());
                output["wires"] = adjusted.DeepClone();
            });
        }
        if (key == "TRAM_POLES" && metadata["wire_height"] is JsonValue height)
            AddScalarField("RailClassTramWireHeight", "Wire height (m)", "wire_height", height, 0);
        if (parameters.Children.Count == 0) return;
        pendingParameters = new PendingParameters(() => savedValues.Any(pair => pair.Key.Value != pair.Value), () =>
        {
            var updates = new JsonObject();
            reads.ForEach(read => read(updates));
            draft.Assets.UpdateMetadata(CurrentTarget(target), updates);
            foreach (var field in savedValues.Keys.ToArray()) savedValues[field] = field.Value;
        });
        var apply = CatalogueAppearanceTable.ActionButton("ApplyRailClassParameters", "Apply changes", () =>
        {
            if (HasPendingChanges && FlushPending()) redraw();
        });
        root.Children.Add(CatalogueAppearanceTable.ScrollableSection(key switch
        {
            "SIGNAL_MODEL" => "Signal lamps",
            "CATANARY_SET" => "Wire attachments",
            _ => "Wire height"
        }, parameters, apply));

        void AddScalarField(string name, string label, string property, JsonValue value, decimal minimum)
        {
            var number = Track(name, ParseNumber(value.ToString()));
            number.Minimum = minimum;
            parameters.Children.Add(Field(label, number));
            reads.Add(output =>
            {
                if (number.Value != savedValues[number]) output[property] = Required(number);
            });
        }

        void AddVectorField(string name, string label, JsonNode source, Action<decimal[]> set, List<Action> operations)
        {
            var values = ReadVector(source);
            if (values.Length != 3 || values.Any(value => value == null)) return;
            var row = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 6 };
            string[] axes = ["X", "Y", "Z"];
            var inputs = values.Select((value, i) => Track(name + axes[i], value)).ToArray();
            for (int i = 0; i < inputs.Length; i++)
            {
                var field = Field(axes[i], inputs[i]);
                Grid.SetColumn(field, i);
                row.Children.Add(field);
            }
            parameters.Children.Add(Field(label, row));
            operations.Add(() =>
            {
                if (inputs.Any(input => input.Value != savedValues[input])) set(inputs.Select(Required).ToArray());
            });
        }

        NumericUpDown Track(string name, decimal? value)
        {
            var input = Number(name, value);
            savedValues.Add(input, value);
            return input;
        }
    }

    private static decimal Required(NumericUpDown field) => field.Value ?? throw new InvalidDataException("Enter a value for every parameter.");

    private static decimal?[] ReadVector(JsonNode value) => value switch
    {
        JsonArray array => array.Select(coordinate => ParseNumber(coordinate?.ToString())).ToArray(),
        JsonValue text when text.TryGetValue<string>(out string? vector) => (vector ?? "")
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(ParseNumber).ToArray(),
        _ => []
    };

    private static JsonNode WriteVector(IEnumerable<decimal> values, JsonNode authored) => authored is JsonArray
        ? new JsonArray(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray())
        : JsonValue.Create(string.Join(" ", values.Select(value => value.ToString("0.############################", CultureInfo.InvariantCulture))))!;
}
