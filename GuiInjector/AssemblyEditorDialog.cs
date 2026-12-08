using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using WorldOverhaul.BuildingEditor.Ui;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

/// <summary>One editor for single models, multi-part structures and procedural material sets.</summary>
internal sealed class AssemblyEditorDialog : Window
{
    readonly AssemblyDraft draft;
    readonly NativeAssetPreview viewer;
    readonly CatalogueModelMaterialControls tuning;
    readonly CatalogueEditorLayout layout;
    readonly StackPanel construction = new() { Spacing = 6 };
    readonly ContentControl junctionSettings = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox parts = new() { Name = "AssemblyPart", HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly TextBlock modelName = Label(""), materialName = Label(""), status = Label("");
    readonly Image thumbnail = new() { Height = 88, MaxWidth = 144, Stretch = Stretch.Uniform };
    readonly Button save, generate;
    readonly Control modelField, materialField, partField;
    readonly CatalogueCompletion completion = new();
    CatalogueCompletion partChecks = new();
    readonly Control? eraSelector;
    readonly CheckBox? useMid;
    readonly Dictionary<JsonObject, CatalogueRecipeEditor> recipes = new();
    readonly List<ModelImportFiles> imports = new();
    readonly HashSet<string> invalidLimits = new();
    readonly JsonNode original;
    string era;
    string EffectiveEra => draft.EffectiveEra(era);
    bool busy, approved, prompting, closed, populatingParts;
    AssemblyPart? selected;
    Bitmap? image;
    NativeAssetScene? scene;

    internal AssemblyEditorDialog(AssemblyDraft draft)
    {
        this.draft = draft;
        original = draft.Data.DeepClone();
        bool eras = draft.Data["era"] is JsonObject;
        era = eras ? "mid" : "default";
        Name = "AssemblyEditorDialog";
        string family = draft.Catalogue.Family switch
        {
            "road_bridges" => "Road bridge type", "foot_bridges" => "Footbridge part",
            "fences" => "Fence", "heating" => "Heating pipe", "industrial_pipes" => "Industrial pipe",
            "conveyors" => "Conveyor", "factory_connections" => "Factory connection",
            "junctions" => "Junction set", _ => "Plumbing part"
        };
        Title = draft.IsNew ? "New " + family.ToLowerInvariant() : family + " · " + draft.Data["name"];
        Width = 1000; Height = 740; MinWidth = 780; MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brush.Parse("#F0E9D8"); Foreground = Brush.Parse("#252B26"); FontSize = 15;
        viewer = new(draft.Catalogue.GameRoot) { Name = "AssemblyViewer" };
        tuning = new(() => selected == null ? null : draft.Selection(EffectiveEra, selected), () => RefreshScene(true));
        var assets = new StackPanel { Spacing = 10 };
        partField = Required("Part", Field("Part", parts), () => draft.PartsIssue(EffectiveEra));
        assets.Children.Add(partField);
        parts.DropDownOpened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(
            () => partChecks.Refresh(), Avalonia.Threading.DispatcherPriority.Loaded);
        parts.SelectionChanged += (_, _) =>
        {
            if (!populatingParts && parts.SelectedIndex >= 0 && parts.SelectedIndex < available.Count)
                Select(available[parts.SelectedIndex]);
        };
        modelField = AssetField("Model", modelName, "Change model", "ChooseAssemblyModel", () => Run(PickModel));
        modelField = Required("Model", modelField, () => selected?.ModelKey != null && !draft.Exists(selected.Model) ? "Choose the model for this part." : null);
        assets.Children.Add(modelField);
        materialField = Required("Material", AssetField("Material", materialName, "Change material", "ChooseAssemblyMaterial", () => Run(PickMaterial)),
            () => selected != null && !draft.Exists(selected.Material) ? "Choose the material for this part." : null);
        assets.Children.Add(materialField);
        generate = ActionButton("Use viewer image", "GenerateAssemblyPreview", "secondaryAction", () => _ = Run(Capture));
        ToolTip.SetTip(generate, "Use the displayed part for this appearance’s catalogue thumbnail.");
        var previewRow = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 10 };
        previewRow.Children.Add(thumbnail);
        Grid.SetColumn(generate, 1); previewRow.Children.Add(generate);
        assets.Children.Add(Field("Catalogue preview", previewRow));
        save = ActionButton("Save changes", "SaveAssembly", "saveAction", () => _ = Run(Save));
        var cancel = ActionButton("Cancel", "CancelAssembly", "secondaryAction", () => Close(false));
        var details = new StackPanel { Spacing = 12 };
        var identity = new StackPanel { Spacing = 8 };
        TextField(identity, "name", "Name");
        TextField(identity, "description", "Description");
        TextField(identity, "set", "Set");
        if (draft.Data["tags"] is JsonArray tags && tags.All(tag => tag is JsonValue value && value.TryGetValue<string>(out _)))
        {
            string previous = string.Join(", ", tags.Select(t => t!.GetValue<string>()));
            var input = new TextBox { Name = "AssemblyTags", Text = previous };
            input.TextChanged += (_, _) =>
            {
                if (previous == input.Text) return;
                previous = input.Text ?? "";
                draft.Data["tags"] = new JsonArray(previous
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(s => (JsonNode?)JsonValue.Create(s)).ToArray());
            };
            identity.Children.Add(Field("Tags (comma-separated)", input));
        }
        foreach (var key in new[] { "category", "type", "bridge_type", "medium" })
            if (draft.Data[key] is JsonValue value && value.TryGetValue<string>(out var text))
                identity.Children.Add(Field(DefinitionDraft.Label(key), Label(DefinitionDraft.Label(text))));
        details.Children.Add(MainWindow.ComponentSettingsRow(identity));
        if (draft.Catalogue.Family == "road_bridges")
        {
            var limits = new StackPanel { Spacing = 8 };
            AddLimit(limits, "max_width_m", "Maximum combined lane width (m)", optional: true);
            AddLimit(limits, "max_speed_kmh", "Maximum speed (km/h)", optional: true);
            AddLimit(limits, "usableDeck", "Usable deck width (%)", optional: false, percent: true);
            details.Children.Add(MainWindow.ComponentSettingsRow(limits));
        }
        details.Children.Add(Required("Construction", MainWindow.ComponentSettingsRow(construction), () => draft.RecipeIssue(era)));
        status.Name = "AssemblyStatus";
        eraSelector = eras ? CatalogueEditorLayout.EraSelector(era, SelectEra) : null;
        Control? appearanceChoices = eraSelector;
        if (eraSelector != null && draft.IsNew)
        {
            useMid = CatalogueEditorLayout.UseMid(enabled => { draft.SetUseMid(era, enabled); RefreshAppearance(); });
            appearanceChoices = new StackPanel { Children = { eraSelector, useMid } };
        }
        layout = new(Title, save, cancel, assets, viewer, details, adjustments: tuning,
            objectSettings: draft.Catalogue.Family == "junctions" ? junctionSettings : null,
            eraSelector: appearanceChoices, status: status);
        Content = layout;
        NativeViewerViewport.SetCloseEditorOnInitializationFailure(this, () =>
        {
            approved = true;
            Close(false);
        });
        RefreshAppearance();
        UpdateSave();
        Closing += (_, e) =>
        {
            if (approved) return;
            if (busy) { e.Cancel = true; return; }
            if (draft.HasMidChoice || invalidLimits.Count > 0 || !JsonNode.DeepEquals(draft.Data, original))
            {
                e.Cancel = true;
                if (!prompting) _ = ConfirmDiscard();
            }
        };
        Closed += (_, _) =>
        {
            closed = true;
            viewer.Dispose(); tuning.Dispose(); image?.Dispose();
            foreach (var item in recipes.Values) item.Dispose();
            foreach (var item in imports) item.Dispose();
            draft.Dispose();
        };
    }

    IReadOnlyList<AssemblyPart> available = [];

    void SelectEra(string key)
    {
        era = key;
        RefreshAppearance();
    }

    void RefreshAppearance()
    {
        string? part = selected?.Label;
        string effective = EffectiveEra;
        bool inherits = draft.UsesMid(era);
        if (useMid != null)
        {
            useMid.IsVisible = era is "old" or "late";
            useMid.IsChecked = inherits;
        }
        modelField.IsEnabled = materialField.IsEnabled = tuning.IsEnabled = junctionSettings.IsEnabled = construction.IsEnabled = !inherits;
        available = draft.Parts(effective);
        populatingParts = true;
        partChecks = new();
        parts.ItemsSource = draft.IsNew ? available.Select(item => new ComboBoxItem {
            Content = partChecks.Field(item.Label, Label(item.Label), () => draft.PartIssue(effective, item))
        }).ToArray() : available.Select(item => (object)item.Label).ToArray();
        partField.IsVisible = available.Count > 1;
        int index = available.ToList().FindIndex(item => item.Label == part);
        if (index < 0 && draft.Catalogue.Family == "factory_connections")
            index = available.ToList().FindIndex(item => item.Label.Equals("Surface", StringComparison.OrdinalIgnoreCase));
        parts.SelectedIndex = available.Count == 0 ? -1 : Math.Max(index, 0);
        populatingParts = false;
        Select(parts.SelectedIndex < 0 ? null : available[parts.SelectedIndex]);
        RefreshThumbnail();
        var appearance = draft.Appearance(effective);
        construction.Children.Clear();
        if (!recipes.TryGetValue(appearance, out var recipe))
        {
            recipe = new(appearance, effective == "default" ? "Construction" : "Construction · " + DefinitionDraft.Label(effective),
                draft.Catalogue.GameRoot, () => effective, phase=>draft.NewPhaseBasis(effective,phase));
            recipe.Changed += UpdateSave;
            recipes.Add(appearance, recipe);
        }
        recipe.RefreshTotals();
        construction.Children.Add(recipe);
        if (draft.Data["cost_unit"] is JsonValue unit) construction.Children.Add(Label(unit.GetValue<string>()));
    }

    void Select(AssemblyPart? item)
    {
        selected = item;
        modelField.IsVisible = item?.ModelKey != null;
        modelName.Text = FileLabel(item?.Model);
        materialName.Text = FileLabel(item?.Material);
        tuning.RefreshSelection();
        if (draft.Catalogue.Family == "junctions")
            junctionSettings.Content = new JunctionSignalsEditor(this, draft.Appearance(EffectiveEra), selected,
                draft.ImportTexture, RefreshAppearance, () => RefreshScene(true), draft.IsNew ? draft.Exists : null);
        RefreshScene(false);
    }

    void RefreshScene(bool preserveView)
    {
        if (closed) return;
        scene = null;
        try
        {
            if (selected != null) scene = draft.Scene(EffectiveEra, selected);
            status.Text = scene == null ? "Choose the files for this part to see it in the viewer." : "";
            if (scene != null) viewer.ShowScene(scene, preserveView);
        }
        catch (Exception e) { status.Text = "Preview unavailable. " + e.Message; }
        viewer.IsVisible = scene != null;
        generate.IsEnabled = scene != null && !draft.UsesMid(era);
        UpdateSave();
    }

    string? PreviewPath(string key)
    {
        string? relative = (draft.Appearance(key)["preview"] ?? draft.Data["source_icon"])?.GetValue<string>();
        return string.IsNullOrWhiteSpace(relative) ? null : draft.Resolve(relative);
    }

    void RefreshThumbnail()
    {
        thumbnail.Source = null;
        image?.Dispose(); image = null;
        try
        {
            if (PreviewPath(EffectiveEra) is {} path && File.Exists(path))
            {
                using var input = File.OpenRead(path);
                thumbnail.Source = image = Bitmap.DecodeToWidth(input, 144);
            }
        }
        catch (Exception e) { status.Text = "Catalogue preview unavailable. " + e.Message; }
    }

    async Task PickModel()
    {
        if (selected == null) return;
        var files = await ModelImportDialog.PickAsync(this, allowAnimations: false);
        if (files == null) return;
        imports.Add(files);
        draft.ImportModel(era, selected, files.ModelPath);
        if (files.MaterialPath is {} material) draft.ImportMaterial(era, selected, material);
        Select(selected);
    }

    async Task PickMaterial()
    {
        if (selected == null) return;
        var chosen = await StorageProvider.OpenFilePickerAsync(new()
        {
            Title = "Choose a game material", FileTypeFilter = [new FilePickerFileType("Game material") { Patterns = ["*.mtl"] }]
        });
        if (chosen.FirstOrDefault()?.TryGetLocalPath() is not {} path) return;
        draft.ImportMaterial(era, selected, path);
        Select(selected);
    }

    async Task Capture()
    {
        // A slider can still have a debounced preview update pending when the player presses Capture.
        tuning.FlushPending();
        if (scene == null) throw new IOException("Choose a model and material before generating a preview.");
        await CaptureFrame(era, scene);
        RefreshThumbnail();
        status.Text = "Catalogue preview captured.";
    }

    async Task CaptureFrame(string appearance, NativeAssetScene source)
    {
        byte[] png = source.RoadSurface == null ? await viewer.CaptureModelPreviewAsync()
            : await viewer.CaptureRoadSurfacePreviewAsync();
        if (!closed) draft.SetPreview(appearance, png);
    }

    async Task CompletePreviews()
    {
        tuning.FlushPending();
        string[] appearances = draft.Data.ContainsKey("era") ? ["mid", "old", "late"] : ["default"];
        bool switched = false;
        try
        {
            foreach (string key in appearances)
            {
                if (draft.UsesMid(key) || draft.UneditedLegacyFallback(key) || File.Exists(PreviewPath(key))) continue;
                var roles = draft.Parts(key);
                var part = roles.OrderByDescending(item => item.Label == selected?.Label)
                    .FirstOrDefault(item => item.Material.Length > 0 && (item.ModelKey == null || !string.IsNullOrEmpty(item.Model)));
                if (part == null)
                {
                    throw new IOException("Choose the assets before generating the catalogue preview.");
                }
                bool current = key == era && part.Label == selected?.Label && !switched;
                var source = (current ? scene : draft.Scene(key, part)) ?? throw new IOException("This part cannot be previewed.");
                if (!current) { viewer.ShowScene(source, preserveView: false); switched = true; }
                await CaptureFrame(key, source);
            }
        }
        finally
        {
            if (!closed && switched) RefreshScene(false);
            if (!closed) RefreshThumbnail();
        }
    }

    async Task Save()
    {
        if (!draft.IsNew && !await MainWindow.ConfirmCoreAction(this, Title ?? "Save catalogue item",
            "Save this catalogue item for every definition that uses it?", "Save changes", "saveAction")) return;
        await CompletePreviews();
        if (closed) return;
        await Task.Run(draft.Save);
        approved = true;
        Close(true);
    }

    async Task ConfirmDiscard()
    {
        prompting = true;
        try
        {
            if (await MainWindow.ConfirmCoreAction(this, "Unsaved changes", "Discard your changes to this catalogue item?", "Discard changes"))
            {
                approved = true; Close(false);
            }
        }
        finally { prompting = false; }
    }

    async Task Run(Func<Task> action)
    {
        if (busy) return;
        busy = true; layout.IsEnabled = false;
        try { await action(); }
        catch (Exception e) { if (!closed) status.Text = e.Message; }
        finally { busy = false; if (!closed) layout.IsEnabled = true; }
    }

    void TextField(StackPanel parent, string key, string caption)
    {
        var input = new TextBox { Name = "Assembly" + caption, Text = draft.Data[key]?.GetValue<string>() ?? "",
            AcceptsReturn = key == "description", TextWrapping = TextWrapping.Wrap };
        input.TextChanged += (_, _) =>
        {
            if (draft.Data.ContainsKey(key) || !string.IsNullOrEmpty(input.Text)) draft.Data[key] = input.Text ?? "";
            UpdateSave();
        };
        var field = Field(caption, input);
        parent.Children.Add(key == "name" ? Required(caption, field, draft.NameIssue) : field);
    }

    void AddLimit(StackPanel parent, string key, string caption, bool optional, bool percent = false)
    {
        double? value = draft.Data[key]?.GetValue<double>() ?? (percent ? 1d : null);
        double factor = percent ? 100 : 1;
        string previous = (value * factor)?.ToString("G", CultureInfo.CurrentCulture) ?? "";
        var input = new TextBox { Name = "AssemblyLimit_" + key, Watermark = optional ? "Unlimited" : "", Text = previous };
        input.TextChanged += (_, _) =>
        {
            if (previous == input.Text) return;
            previous = input.Text ?? "";
            string text = (input.Text ?? "").Trim();
            if (text.Length == 0 && optional)
            {
                draft.Data[key] = null;
                invalidLimits.Remove(key);
            }
            else if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var number) &&
                double.IsFinite(number) && number > 0 && (!percent || number <= 100))
            {
                draft.Data[key] = number / factor;
                invalidLimits.Remove(key);
            }
            else invalidLimits.Add(key);
            status.Text = invalidLimits.Count == 0 ? "" : "Enter a positive limit. Usable deck width must be at most 100%.";
            UpdateSave();
        };
        parent.Children.Add(Field(caption, input));
    }

    Control Required(string label, Control field, Func<string?> issue) =>
        draft.IsNew ? completion.Field(label, field, issue) : field;

    void UpdateSave()
    {
        bool ready = invalidLimits.Count == 0 && draft.NameIssue() == null;
        if (draft.IsNew)
        {
            completion.Refresh();
            partChecks.Refresh();
            foreach (string key in draft.Data.ContainsKey("era") ? new[] { "old", "mid", "late" } : new[] { "default" })
            {
                string? issue = draft.EraIssue(key);
                CatalogueEditorLayout.SetAppearanceIssue(eraSelector, key, issue);
                if (issue != null) ready = false;
            }
        }
        save.IsEnabled = ready;
    }
    static string FileLabel(string? file) => string.IsNullOrWhiteSpace(file) ? "Choose a file" : Path.GetFileName(file);
    static TextBlock Label(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
    static Control Field(string title, Control control)
    {
        AutomationProperties.SetName(control, title);
        return new StackPanel { Spacing = 4, Children = { new TextBlock { Text = title, FontWeight = FontWeight.SemiBold }, control } };
    }

    static Control AssetField(string title, TextBlock value, string action, string id, Func<Task> choose)
    {
        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        value.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(value);
        var button = ActionButton(action, id, "secondaryAction", () => _ = choose());
        Grid.SetColumn(button, 1); row.Children.Add(button);
        return Field(title, row);
    }

    static Button ActionButton(string caption, string name, string role, Action action)
    {
        var button = new Button { Content = caption, Name = name, Padding = new(12, 8),
            Classes = { "editorAction", role }, VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => action();
        return button;
    }
}
