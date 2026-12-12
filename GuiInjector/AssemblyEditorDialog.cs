using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;
using static WorldOverhaul.Injector.CatalogueEditorFields;

namespace WorldOverhaul.Injector;

/// <summary>One editor for single models, multi-part structures and procedural material sets.</summary>
internal sealed class AssemblyEditorDialog : CatalogueEditorWindow
{
    readonly AssemblyDraft draft;
    readonly bool modelEditor;
    readonly NativeAssetPreview viewer;
    readonly CatalogueModelMaterialControls tuning;
    readonly CatalogueEditorLayout layout;
    readonly StackPanel construction = new() { Spacing = 6 };
    readonly ContentControl junctionSettings = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    readonly ContentControl markingFiles = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, IsVisible = false };
    readonly Control? junctionModelAction, junctionSettingsSection;
    readonly ComboBox junctionElement = new()
    {
        Name = "AssemblyJunctionElement", HorizontalAlignment = HorizontalAlignment.Stretch,
        MinHeight = 42, FontSize = 17, FontWeight = FontWeight.SemiBold, Background = Brushes.White,
        Foreground = Brush.Parse("#17383E"), BorderBrush = Brush.Parse("#477D86"), BorderThickness = new(2)
    };
    static readonly (string? Key, string Label)[] JunctionElements =
    [
        (null, "Traffic light"),
        ("priority_main", "Priority road sign"),
        ("priority_giveway", "Give way sign"),
        ("pedestrian_crossing", "Pedestrian crossing signals"),
        ("markings", "Road markings")
    ];
    static readonly (string? Key, string Label)[] RailCrossingElements =
    [
        ("pole", "Signal pole and warning lights"),
        ("barrier", "Barrier arm")
    ];
    (string? Key, string Label)[] Elements => IsRailCrossing ? RailCrossingElements : JunctionElements;
    bool IsRailCrossing => draft.Catalogue.Family == "rail_crossings";
    bool HasElementPicker => IsJunction || IsRailCrossing;
    bool crossingClosed;
    readonly CatalogueModelTable models;
    readonly ComboBox parts = new() { Name = "AssemblyPart", HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly Control materialPicker;
    readonly Dictionary<string,(string Dimensions,string Triangles)> modelInfo = new(StringComparer.OrdinalIgnoreCase);
    readonly TextBlock modelName = Label(""), materialName = Label("");
    readonly CatalogueNotificationArea notifications = new();
    readonly Image thumbnail = new() { Name = "AssemblyCatalogueThumbnail", Height = 52, MaxWidth = 144, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
    readonly Button save, generate, changeModel;
    readonly CatalogueTagEditor? tagEditor;
    readonly Control partField;
    readonly CatalogueAppearanceTable.Row? modelField, materialField;
    readonly CatalogueCompletion completion = new();
    CatalogueCompletion partChecks = new();
    readonly Control? eraSelector;
    readonly CheckBox? useMid;
    readonly Dictionary<JsonObject, CatalogueRecipeEditor> recipes = new();
    readonly HashSet<string> invalidLimits = new();
    BridgeOffsetFields? bridgeOffsets;
    readonly JsonNode original;
    readonly Dictionary<string, JsonNode> capturedAppearances = new();
    string era;
    string EffectiveEra => draft.EffectiveEra(era);
    bool IsRoadBridge => draft.Catalogue.Family == "road_bridges";
    bool IsRailBridge => draft.Catalogue.Family == "rail_bridges";
    bool IsBridgeType => draft.Catalogue.IsBridgeType;
    bool IsJunction => draft.Catalogue.Family == "junctions";
    internal Func<NativeAssetScene,Task<byte[]>>? CaptureBridgeThumbnail { private get; init; }
    internal Func<NativeAssetScene,Task<byte[]>>? CaptureJunctionThumbnail { private get; init; }
    bool busy, approved, prompting, closed, populatingParts;
    JsonObject? pendingCrossing;
    AssemblyPart? selected;
    Bitmap? image;
    NativeAssetScene? scene;
    string? sceneError, thumbnailError;
    const string InheritedHelp = "Edit Mid, or turn off Use Mid appearance to edit this era separately.";
    const string CaptureHelp = "Use this view for the catalogue thumbnail.";

    internal AssemblyEditorDialog(AssemblyDraft draft)
    {
        this.draft = draft;
        modelEditor = draft.Catalogue.UsesModelEditor;
        models = new(compact: HasElementPicker) { Name = "AssemblyModels" };
        original = draft.Data.DeepClone();
        bool eras = draft.Data["era"] is JsonObject;
        era = eras ? "mid" : "default";
        Name = "AssemblyEditorDialog";
        string family = draft.Catalogue.Family switch
        {
            "road_bridges" => "Road bridge type", "rail_bridges" => "Rail bridge type", "foot_bridges" => "Footbridge part",
            "fences" => "Fence", "heating" => "Heating pipe", "industrial_pipes" => "Industrial pipe",
            "conveyors" => "Conveyor", "factory_connections" => "Factory connection",
            "junctions" => "Junction set", "rail_crossings" => "Railway crossing", _ => "Plumbing part"
        };
        Title = draft.IsNew ? "New " + family.ToLowerInvariant() : family + " · " + draft.Data["name"];
        Background = Brush.Parse("#F0E9D8"); Foreground = Brush.Parse("#252B26"); FontSize = 15;
        viewer = new(draft.Catalogue.GameRoot) { Name = "AssemblyViewer" };
        var assets = new StackPanel { Spacing = modelEditor ? 6 : 10 };
        var elementPicker = HasElementPicker ? ElementPicker() : null;
        materialPicker = Field("Material role", parts);
        partField = Required("Part", new StackPanel { Children = { models, materialPicker } }, () => draft.PartsIssue(EffectiveEra));
        assets.Children.Add(partField);
        if (IsJunction) assets.Children.Add(markingFiles);
        models.SelectionChanged += key =>
        {
            if (!populatingParts && available.FirstOrDefault(item => item.Label == key) is {} part)
            {
                Select(part);
                if (HasElementPicker) FocusElement();
            }
        };
        parts.DropDownOpened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(
            () => partChecks.Refresh(), Avalonia.Threading.DispatcherPriority.Loaded);
        parts.SelectionChanged += (_, _) =>
        {
            if (!populatingParts && parts.SelectedIndex >= 0 && parts.SelectedIndex < available.Count)
                Select(available[parts.SelectedIndex]);
        };
        changeModel = CatalogueAppearanceTable.ActionButton("ChooseAssemblyModel", "Choose model", () => _ = Run(PickModel));
        generate = CatalogueAppearanceTable.GeneratePreview("GenerateAssemblyPreview", () => _ = Run(Capture));
        ToolTip.SetTip(generate, CaptureHelp);
        string? ModelIssue() => pendingCrossing == null && selected?.ModelKey != null && !draft.Exists(selected.Model) ? "Choose the model for this part." : null;
        string? MaterialIssue() => pendingCrossing == null && selected != null && !draft.Exists(selected.Material) ? "Choose the material for this part." : null;
        Control? materialFiles = null;
        Control? settings = null;
        if (modelEditor)
        {
            changeModel.HorizontalAlignment = HorizontalAlignment.Stretch;
            var action = Required("Model", new Border { Child = changeModel }, ModelIssue);
            if (HasElementPicker) junctionModelAction = action;
            else assets.Children.Add(action);
            if (!HasElementPicker) assets.Children.Add(CatalogueModelHelp.FormatGuide());
            materialName.Name = "AssemblyMaterialFile";
            materialName.Margin = new(12, 3, 12, 6);
            materialFiles = Required("Material", materialName, MaterialIssue);
            settings = ModelSettings();
            if (HasElementPicker) junctionSettingsSection = settings;
        }
        else
        {
            var changeMaterial = CatalogueAppearanceTable.ActionButton("ChooseAssemblyMaterial", "Choose material", () => _ = Run(PickMaterial));
            var assetTable = CatalogueAppearanceTable.Assets();
            assets.Children.Add(assetTable);
            modelName.VerticalAlignment = materialName.VerticalAlignment = VerticalAlignment.Center;
            modelField = assetTable.AddRow(Required("Model", CatalogueAppearanceTable.AssetLabel("Model"), ModelIssue), modelName, changeModel);
            materialField = assetTable.AddRow(Required("Material", CatalogueAppearanceTable.AssetLabel("Material"), MaterialIssue), materialName, changeMaterial);
            assetTable.AddRow(CatalogueAppearanceTable.AssetLabel("Preview"), thumbnail, generate);
        }
        tuning = new(() => selected == null ? null : draft.Selection(EffectiveEra, selected), () => RefreshScene(true),
            modelHelp: modelEditor, materialFiles: materialFiles,
            editTexture: modelEditor ? block => _ = Run(() => EditTexture(block)) : null,
            textureEditIssue: () => draft.UsesMid(era) ? InheritedHelp :
                draft.Exists(selected?.Model) ? null : "Choose a model to edit its textures.");
        save = ActionButton("Save changes", "SaveAssembly", "saveAction", () => _ = Run(Save));
        var cancel = ActionButton("Cancel", "CancelAssembly", "secondaryAction", () => Close(false));
        var details = new StackPanel { Spacing = 8 };
        if (IsBridgeType)
            details.Children.Add(new TextBlock { Text = "General", FontSize = 16, FontWeight = FontWeight.SemiBold });
        details.Children.Add(Pair(TextField("name", "Name"), SourceField("AssemblySource", CatalogueIdentity.Source(draft.Data))));
        details.Children.Add(TextField("description", "Description"));
        var classification = new List<Control>();
        if (IsRoadBridge)
        {
            details.Children.Add(Pair(Limit("max_width_m", "Maximum combined lane width (m)", optional: true),
                Limit("max_speed_kmh", "Maximum speed (km/h)", optional: true)));
        }
        else if (IsRailBridge)
        {
            var classes = draft.Data["compatible_rail_classes"] as JsonArray;
            string supported = classes is { Count: > 0 }
                ? string.Join(", ", classes.Select(item => DefinitionDraft.Label(item!.GetValue<string>())))
                : "All bridge-capable classes";
            details.Children.Add(Pair(Limit("max_speed_kmh", "Maximum speed (km/h)", optional: true),
                Field("Compatible rail classes", Label(supported))));
        }
        else if (draft.Data["tags"] is JsonArray tags && tags.All(tag => tag is JsonValue value && value.TryGetValue<string>(out _)))
        {
            tagEditor = new CatalogueTagEditor("AssemblyTags", tags.Select(t => t!.GetValue<string>()), () =>
            {
                draft.Data["tags"] = new JsonArray(tagEditor!.Tags.Select(tag => (JsonNode?)JsonValue.Create(tag)).ToArray());
            }) { Name = "AssemblyTagEditor" };
            details.Children.Add(Field("Tags", tagEditor));
        }
        foreach (var key in new[] { "category", "type", "bridge_type", "medium" })
            if (!(key == "bridge_type" && IsBridgeType) &&
                draft.Data[key] is JsonValue value && value.TryGetValue<string>(out var text))
                classification.Add(Field(DefinitionDraft.Label(key), Label(DefinitionDraft.Label(text))));
        details.Children.Add(Required("Construction", construction, () => draft.RecipeIssue(era)));
        if (HasElementPicker) details.Children.Add(Field("Catalogue preview", new StackPanel
        {
            Spacing = 6, Children = { thumbnail, Label(IsRailCrossing ? "Saving captures the complete railway crossing for the catalogue." : "Saving captures the complete junction for the catalogue.") }
        }));
        if (classification.Count > 0)
        {
            var fields = new StackPanel { Spacing = 8 };
            for (int i = 0; i < classification.Count; i += 2)
                fields.Children.Add(i + 1 < classification.Count ? Pair(classification[i], classification[i + 1]) : classification[i]);
            var advanced = Advanced("Catalogue classification", fields);
            advanced.Name = "AssemblyClassification";
            details.Children.Add(advanced);
        }
        eraSelector = eras ? CatalogueEditorLayout.EraSelector(era, SelectEra) : null;
        Control? appearanceChoices = eraSelector;
        if (eraSelector != null && draft.IsNew)
        {
            useMid = CatalogueEditorLayout.UseMid(enabled => { draft.SetUseMid(era, enabled); RefreshAppearance(); });
            appearanceChoices = new StackPanel { Children = { eraSelector, useMid } };
        }
        layout = new(Title, save, cancel, assets, viewer, details, adjustments: tuning,
            objectSettings: settings, eraSelector: appearanceChoices, status: notifications,
            alignSettings: modelEditor, assetSelector: elementPicker, assetAction: junctionModelAction);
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
            if (draft.HasMidChoice || invalidLimits.Count > 0 || bridgeOffsets?.Issue != null || !string.IsNullOrEmpty(tagEditor?.PendingText) ||
                !JsonNode.DeepEquals(draft.Data, original))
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
            draft.Dispose();
        };
    }

    IReadOnlyList<AssemblyPart> available = [];

    void FocusElement()
    {
        if (scene == null || junctionElement.SelectedIndex < 0) return;
        var key = Elements[junctionElement.SelectedIndex].Key;
        if (IsRailCrossing) _ = viewer.FocusRailCrossingSectionAsync(key!);
        else if (scene.Junction != null) _ = viewer.FocusJunctionElementAsync(key ?? "traffic_light");
    }

    Control ElementPicker()
    {
        if (IsRailCrossing) junctionElement.Name = "AssemblyRailCrossingElement";
        AutomationProperties.SetName(junctionElement, IsRailCrossing ? "Railway crossing element" : "Junction element");
        foreach (var element in Elements)
        {
            var option = new ComboBoxItem { Content = element.Label };
            // Selecting the current option again also works after Reset view.
            option.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
            {
                if (option.IsSelected && e.GetCurrentPoint(option).Properties.IsLeftButtonPressed) FocusElement();
            }, RoutingStrategies.Tunnel);
            junctionElement.Items.Add(option);
        }
        junctionElement.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && junctionElement.IsDropDownOpen) FocusElement();
        }, RoutingStrategies.Tunnel);
        junctionElement.SelectionChanged += (_, _) =>
        {
            if (!populatingParts && junctionElement.SelectedIndex >= 0)
            {
                RefreshPartPicker(EffectiveEra, appearanceChanged: false);
                FocusElement();
            }
        };
        var heading = Label(IsRailCrossing ? "Choose a crossing element" : "Choose a junction element");
        heading.FontSize = 17;
        heading.FontWeight = FontWeight.SemiBold;
        heading.Foreground = Brushes.White;
        var titleRow = new Border { Background = Brush.Parse("#326670"), Padding = new(12, 4), Child = heading };
        return new Border
        {
            Name = IsRailCrossing ? "AssemblyRailCrossingElementPicker" : "AssemblyJunctionElementPicker",
            Background = Brush.Parse("#E1F0F1"), BorderBrush = Brush.Parse("#67929A"),
            BorderThickness = new(1), CornerRadius = new(4), ClipToBounds = true,
            Child = new StackPanel
            {
                Children = { titleRow, new StackPanel { Margin = new(12, 4, 12, 5), Spacing = 3,
                    Children = { Label("Select an element to edit its appearance."), junctionElement } } }
            }
        };
    }

    Control JunctionSettings()
    {
        junctionSettings.Margin = new(10, 0, 10, 6);
        var section = CatalogueAppearanceTable.ScrollableSection("Element settings", junctionSettings);
        section.Name = "AssemblyJunctionSettings";
        return section;
    }

    static Grid FileAction(Control value, Button action)
    {
        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Margin = new(12, 3, 12, 6) };
        value.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(value);
        Grid.SetColumn(action, 1);
        row.Children.Add(action);
        return row;
    }

    Control ModelSettings()
    {
        if (IsRailCrossing)
        {
            var controls = new StackPanel { Spacing = 6, Margin = new(10, 0, 10, 6) };
            controls.Children.Add(RailCrossingControls.PreviewState(crossingClosed, closed =>
            {
                crossingClosed = closed;
                RefreshScene(true);
            }));
            controls.Children.Add(junctionSettings);
            return CatalogueAppearanceTable.ScrollableSection("Crossing settings", controls);
        }
        if (IsJunction) return JunctionSettings();
        if (!IsBridgeType)
            return CatalogueAppearanceTable.ScrollableSection("Catalogue preview", FileAction(thumbnail, generate));

        var body = new StackPanel { Spacing = 8, Margin = new(12, 0, 12, 8) };
        var alignment = new ComboBox
        {
            Name = "AssemblyBridgeAlignment", ItemsSource = new[] { "Straight", "Curved" },
            SelectedIndex = draft.BridgeCurvedAlignment ? 1 : 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        alignment.SelectionChanged += (_, _) =>
        {
            if (alignment.SelectedIndex < 0) return;
            draft.SetBridgeAlignment(alignment.SelectedIndex == 1);
            RefreshScene(true);
        };
        if (IsRoadBridge)
            body.Children.Add(Pair(Limit("usableDeck", "Usable deck width (%)", optional: false, percent: true),
                Field("Alignment", alignment)));
        else body.Children.Add(Field("Alignment", alignment));
        bridgeOffsets = new(draft, changed => { if (changed) RefreshScene(true); else UpdateSave(); });
        body.Children.Add(bridgeOffsets);
        body.Children.Add(CatalogueAppearanceTable.AssetLabel("Catalogue preview"));
        body.Children.Add(thumbnail);
        body.Children.Add(Label("Saving takes a new picture of the complete bridge."));
        return CatalogueAppearanceTable.ScrollableSection("Bridge settings", body);
    }

    void SelectEra(string key)
    {
        era = key;
        RefreshAppearance();
    }

    void RefreshAppearance()
    {
        string effective = EffectiveEra;
        bool inherits = draft.UsesMid(era);
        if (useMid != null)
        {
            useMid.IsVisible = era is "old" or "late";
            useMid.IsChecked = inherits;
        }
        if (modelField != null && materialField != null)
            modelField.IsEnabled = materialField.IsEnabled = !inherits;
        junctionSettings.IsEnabled = construction.IsEnabled = tuning.IsEnabled = !inherits;
        RefreshPartPicker(effective);
        bridgeOffsets?.Refresh();
        RefreshThumbnail();
        var appearance = draft.Appearance(effective);
        construction.Children.Clear();
        if (IsRailBridge && appearance["construction_phases"] == null) {
            construction.Children.Add(Label("Set construction phases and costs in the individual rail bridge definition."));
            return;
        }
        if (!recipes.TryGetValue(appearance, out var recipe))
        {
            recipe = new(appearance, effective == "default" ? "Construction" : "Construction · " + DefinitionDraft.Label(effective),
                draft.Catalogue.GameRoot, effective, phase=>draft.NewPhaseBasis(effective,phase));
            recipe.Changed += UpdateSave;
            recipes.Add(appearance, recipe);
        }
        recipe.RefreshTotals();
        construction.Children.Add(recipe);
        if (draft.Data["cost_unit"] is JsonValue unit) construction.Children.Add(Label(unit.GetValue<string>()));
    }

    void RefreshPartPicker(string effective, bool appearanceChanged = true)
    {
        populatingParts = true;
        available = draft.Parts(effective);
        pendingCrossing = null;
        if (IsJunction)
        {
            var appearance = draft.Appearance(effective);
            if (junctionElement.SelectedIndex < 0) junctionElement.SelectedIndex = 0;
            var element = JunctionElements[junctionElement.SelectedIndex];
            var owner = element.Key == null ? appearance : appearance[element.Key];
            if (element.Key == "pedestrian_crossing" && owner == null)
                pendingCrossing = JunctionSignalsEditor.BlankCrossing();
            available = pendingCrossing != null ? AssemblySpecialParts.CrossingModels(pendingCrossing)
                : available.Where(part => ReferenceEquals(part.ModelOwner, owner)).ToArray();
        }
        else if (IsRailCrossing)
        {
            if (junctionElement.SelectedIndex < 0) junctionElement.SelectedIndex = 0;
            string modelKey = Elements[junctionElement.SelectedIndex].Key + "_model";
            available = available.Where(part => part.ModelKey == modelKey).ToArray();
        }
        partChecks = new();
        bool hasModels = available.Any(item => item.ModelKey != null);
        models.ClearModels();
        models.IsVisible = hasModels;
        materialPicker.IsVisible = !hasModels && available.Count > 1;
        partField.IsVisible = hasModels || materialPicker.IsVisible;
        if (hasModels)
        {
            parts.ItemsSource = null;
            for (int i = 0; i < available.Count; i++) AddModelRow(available[i], i + 1, effective);
        }
        else
        {
            parts.ItemsSource = draft.IsNew ? available.Select(item => new ComboBoxItem {
                Content = partChecks.Field(item.Label, Label(item.Label), () => draft.PartIssue(effective, item))
            }).ToArray() : available.Select(item => (object)item.Label).ToArray();
        }
        int index = available.ToList().FindIndex(item => item.Label == selected?.Label);
        if (index < 0 && draft.Catalogue.Family == "factory_connections")
            index = available.ToList().FindIndex(item => item.Role(draft.Appearance(effective)) == "materials.surface/material");
        if (index < 0 && IsJunction)
            index = available.ToList().FindIndex(item => item.ModelKey is "light_model" or "model");
        if (index < 0 && draft.Catalogue.Family == "factory_connections")
            index = available.ToList().FindIndex(item => item.Label.Equals("Surface", StringComparison.OrdinalIgnoreCase));
        var current = available.Count == 0 ? null : available[Math.Max(index, 0)];
        if (hasModels && current != null) models.Select(current.Label);
        else parts.SelectedIndex = current == null ? -1 : Math.Max(index, 0);
        populatingParts = false;
        Select(current, appearanceChanged);
    }

    void AddModelRow(AssemblyPart item, int number, string effective)
    {
        var role = CatalogueAppearanceTable.AssetLabel(item.Label);
        var file = Label(FileLabel(item.ModelKey == null ? item.Material : item.Model));
        if (HasElementPicker) file.FontSize = 13;
        var cell = new StackPanel { Children = { role, file } };
        Control name = draft.IsNew && pendingCrossing == null ? partChecks.Field(item.Label, cell, () => draft.PartIssue(effective, item)) : cell;
        var info = (Dimensions: "—", Triangles: "—");
        if (draft.Exists(item.Model))
        {
            string path = draft.Resolve(item.Model!);
            if (!modelInfo.TryGetValue(path, out info))
                modelInfo[path] = info = CatalogueModelInfo.Read(path);
        }
        string row = "AssemblyPart" + number;
        var placement = IsJunction ? JunctionPosition(item, row) : null;
        models.AddModel(item.Label, name, Label(info.Dimensions), Label(info.Triangles), placement, rowName: row);
    }

    Control JunctionPosition(AssemblyPart item, string row)
    {
        bool sign = item.ModelKey == "model";
        string help = sign ? "Position of the sign face relative to its signpost." :
            "Authored position of the model relative to its placement on the road. Y sets the height.";
        var fields = new CataloguePositionFields(row, sign ? "Sign offset (m)" : "Model origin (m)", help);
        var placement = draft.JunctionPlacement(item);
        string? reason = draft.UsesMid(era) ? InheritedHelp : placement.DisabledReason;
        for (int i = 0; i < fields.Axes.Length; i++)
        {
            int axis = i;
            var input = fields.Axes[i];
            input.IsEnabled = reason == null;
            if (draft.Exists(item.Model) && LightModelPlacement.Representable(placement.Position))
                input.Value = (decimal)placement.Position[axis];
            if (reason != null) CatalogueModelHelp.DisabledReason(input, reason);
            input.ValueChanged += (_, _) =>
            {
                if (!input.IsEnabled || input.Value is not {} value) return;
                var target = placement.Position;
                target[axis] = (float)value;
                if (target == placement.Position) return;
                try
                {
                    placement.SetPosition(target);
                    RefreshScene(true);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    input.Value = (decimal)placement.Position[axis];
                    notifications.Error(ex.Message);
                }
            };
        }
        return fields;
    }

    void Select(AssemblyPart? item, bool appearanceChanged = false)
    {
        tuning.FlushPending();
        selected = item;
        if (modelField != null) modelField.IsVisible = item?.ModelKey != null;
        modelName.Text = FileLabel(item?.Model);
        ShowMaterialFilename(item);
        if (modelEditor)
        {
            bool editable = item != null && !draft.UsesMid(era);
            changeModel.IsEnabled = editable;
            string action = draft.Exists(item?.Model) ? "Change" : "Add";
            changeModel.Content = HasElementPicker && item != null
                ? action + " " + item.Label.ToLowerInvariant() + " model" : action + " model";
            string? help = item == null ? "Select a model part first." : editable ? null : InheritedHelp;
            CatalogueModelHelp.DisabledReason(changeModel, help);
        }
        tuning.RefreshSelection();
        if (IsJunction)
        {
            string element = JunctionElements[junctionElement.SelectedIndex].Key ?? "traffic_light";
            bool markings = element == "markings";
            markingFiles.IsVisible = markings;
            markingFiles.Content = markings ? new JunctionMarkingsEditor(this, draft, era, () => RefreshScene(true)) : null;
            markingFiles.IsEnabled = !draft.UsesMid(era);
            junctionModelAction!.IsVisible = tuning.IsVisible = junctionSettingsSection!.IsVisible = !markings;
            if (pendingCrossing != null || selected?.ModelKey != "light_model")
                viewer.ClearJunctionSignalPhase();
            junctionSettings.Content = markings ? null : pendingCrossing != null ? Label("Add a pole or signal model to start this crossing.") : new JunctionSignalsEditor(this, draft.Appearance(EffectiveEra), selected,
                draft.ImportTexture, () => RefreshScene(true), draft.IsNew ? draft.Exists : null,
                (family, phase) => viewer.SetJunctionSignalPhase(element, family, phase), draft.Resolve);
        }
        if (IsRailCrossing)
            junctionSettings.Content = selected == null ? null : new RailCrossingControls(this, draft.Appearance(EffectiveEra),
                selected, draft.ImportTexture, () => RefreshScene(true), draft.Exists);
        bool completeSpan = scene?.Models.Count > 1 && (draft.HasSupportedSpans || draft.Catalogue.Family == "foot_bridges");
        if (appearanceChanged || scene == null || (!IsBridgeType && !HasElementPicker && !completeSpan))
            RefreshScene(preserveView: scene != null && (HasElementPicker ||
                (!appearanceChanged && draft.Catalogue.Family == "factory_connections")));
    }

    void ShowMaterialFilename(AssemblyPart? item)
    {
        bool shared = modelEditor && item != null && available.Count(other =>
            ReferenceEquals(other.MaterialOwner, item.MaterialOwner) && other.MaterialKey == item.MaterialKey) > 1;
        materialName.Text = (shared ? "Shared material · " : "") + FileLabel(item?.Material);
    }

    void RefreshScene(bool preserveView)
    {
        if (closed) return;
        scene = null;
        sceneError = null;
        try
        {
            if (IsBridgeType) scene = draft.BridgeScene(EffectiveEra);
            else if (IsRailCrossing) scene = draft.RailCrossingScene(EffectiveEra, crossingClosed, crossingClosed);
            else if (IsJunction)
            {
                scene = draft.JunctionScene(era);
                if (scene == null) sceneError = draft.PartsIssue(EffectiveEra) ?? "Complete the junction elements to see the preview.";
            }
            else if (selected != null) scene = draft.Scene(EffectiveEra, selected);
            if (scene != null) viewer.ShowScene(scene, preserveView);
        }
        catch (Exception e) { scene = null; sceneError = "Preview unavailable. " + e.Message; }
        notifications.SetPreviewError(sceneError ?? thumbnailError);
        viewer.IsVisible = scene != null;
        generate.IsEnabled = scene != null && !draft.UsesMid(era);
        if (modelEditor)
        {
            string? issue = draft.UsesMid(era) ? InheritedHelp : sceneError ??
                (scene != null ? null : selected == null ? "Select a model part first." :
                    draft.PartIssue(EffectiveEra, selected) ?? "Choose a model and material before generating a preview.");
            CatalogueModelHelp.DisabledReason(generate, issue);
            if (issue == null) ToolTip.SetTip(generate, CaptureHelp);
        }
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
        thumbnailError = null;
        image?.Dispose(); image = null;
        try
        {
            if (PreviewPath(EffectiveEra) is {} path && File.Exists(path))
            {
                using var input = File.OpenRead(path);
                thumbnail.Source = image = Bitmap.DecodeToWidth(input, 144);
            }
        }
        catch (Exception e) { thumbnailError = "Catalogue preview unavailable. " + e.Message; }
        if (IsBridgeType || HasElementPicker) thumbnail.IsVisible = image != null;
        notifications.SetPreviewError(sceneError ?? thumbnailError);
    }

    async Task PickModel()
    {
        if (selected == null) return;
        using var files = await CatalogueModelImportDialog.PickAsync(this, draft.Catalogue.GameRoot);
        if (closed || files == null) return;
        string material = files.MaterialPath ?? throw new IOException("Choose a material for the model.");
        draft.ImportReplacement(era, selected, files.ModelPath, material, pendingCrossing);
        RefreshAppearance();
        notifications.Success("Model imported for " + selected.Label + ".");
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
        RefreshAppearance();
        notifications.Success("Imported " + Path.GetFileName(path) + ".");
    }

    async Task EditTexture(string submaterial)
    {
        if (selected is not { Model: { } model } part || draft.UsesMid(era)) return;
        using var files = await CatalogueModelImportDialog.EditTextureAsync(this, draft.Catalogue.GameRoot,
            draft.Resolve(model), draft.Resolve(part.Material), submaterial);
        if (closed || files?.MaterialPath is not {} material) return;
        draft.ImportMaterial(era, part, material, preserveTuning: true);
        ShowMaterialFilename(part);
        tuning.RefreshSelection();
        RefreshScene(true);
        notifications.Success("Updated textures for " + part.Label + ".");
    }

    async Task Capture()
    {
        // A slider can still have a debounced preview update pending when the player presses Capture.
        tuning.FlushPending();
        if (scene == null) throw new IOException("Choose a model and material before generating a preview.");
        await CaptureFrame(era, scene);
        RefreshThumbnail();
        notifications.Success("Catalogue preview captured.");
    }

    async Task CaptureFrame(string appearance, NativeAssetScene source)
    {
        byte[] png = source.RoadSurface == null ? await viewer.CaptureModelPreviewAsync()
            : await viewer.CaptureRoadSurfacePreviewAsync();
        if (closed) return;
        draft.SetPreview(appearance, png);
        capturedAppearances[appearance] = draft.Appearance(appearance).DeepClone();
    }

    bool NeedsPreview(string key)
    {
        if (!File.Exists(PreviewPath(key))) return true;
        if (!(draft.HasSupportedSpans || draft.Catalogue.Family is "foot_bridges" or "factory_connections")) return false;
        var appearance = draft.Appearance(key);
        if (capturedAppearances.TryGetValue(key, out var captured))
            return !JsonNode.DeepEquals(appearance, captured);
        var before = original["era"] is JsonObject eras ? eras[key] : original;
        return draft.IsNew || !JsonNode.DeepEquals(appearance, before);
    }

    async Task CompletePreviews()
    {
        tuning.FlushPending();
        if (IsBridgeType)
        {
            var bridge = draft.BridgeScene(EffectiveEra);
            viewer.ShowScene(bridge, preserveView:true);
            byte[] png = CaptureBridgeThumbnail is {} capture ? await capture(bridge) : await viewer.CaptureModelPreviewAsync();
            if (!closed) { draft.SetPreview(EffectiveEra, png); RefreshThumbnail(); }
            return;
        }
        string[] appearances = draft.Data.ContainsKey("era") ? ["mid", "old", "late"] : ["default"];
        if (HasElementPicker)
        {
            await CaptureElementPreviews(appearances);
            return;
        }
        bool switched = false;
        try
        {
            foreach (string key in appearances)
            {
                if (draft.UsesMid(key) || draft.UneditedLegacyFallback(key) || !NeedsPreview(key)) continue;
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

    async Task CaptureElementPreviews(IEnumerable<string> appearances)
    {
        var frames = new List<(string Era, byte[] Png)>();
        bool requested = false;
        try
        {
            foreach (string key in appearances)
            {
                if (draft.UsesMid(key) || draft.UneditedLegacyFallback(key)) continue;
                var appearance = draft.Appearance(key);
                var before = original["era"] is JsonObject eras ? eras[key] : original;
                var preview = (string?)appearance["preview"];
                if (key != EffectiveEra && JsonNode.DeepEquals(appearance, before) && draft.Exists(preview)) continue;
                var overview = (IsRailCrossing ? draft.RailCrossingScene(key, false, false) : draft.JunctionScene(key)) ??
                    throw new IOException("Complete the " + DefinitionDraft.Label(key) + " elements before saving the catalogue preview.");
                viewer.ShowScene(overview, preserveView: false);
                requested = true;
                byte[] png = CaptureJunctionThumbnail is {} capture ? await capture(overview) : await viewer.CaptureModelPreviewAsync();
                if (closed) return;
                frames.Add((key, png));
            }
            foreach (var (key, png) in frames) draft.SetPreview(key, png);
        }
        finally
        {
            if (!closed && requested)
            {
                RefreshScene(false);
                RefreshThumbnail();
            }
        }
    }

    async Task Save()
    {
        tagEditor?.CommitPending();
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
        catch (Exception e) { if (!closed) notifications.Error(e.Message); }
        finally { busy = false; if (!closed) layout.IsEnabled = true; }
    }

    Control TextField(string key, string caption)
    {
        var input = new TextBox { Name = "Assembly" + caption, Text = draft.Data[key]?.GetValue<string>() ?? "",
            AcceptsReturn = key == "description", TextWrapping = TextWrapping.Wrap };
        input.TextChanged += (_, _) =>
        {
            if (draft.Data.ContainsKey(key) || !string.IsNullOrEmpty(input.Text)) draft.Data[key] = input.Text ?? "";
            UpdateSave();
        };
        var field = Field(caption, input);
        return key == "name" ? Required(caption, field, draft.NameIssue) : field;
    }

    Control Limit(string key, string caption, bool optional, bool percent = false)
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
            if (IsRoadBridge && !invalidLimits.Contains(key) && key is "max_width_m" or "usableDeck")
                RefreshScene(true);
            else UpdateSave();
        };
        return Field(caption, input);
    }

    Control Required(string label, Control field, Func<string?> issue) =>
        draft.IsNew ? completion.Field(label, field, issue) : field;

    void UpdateSave()
    {
        string? issue = invalidLimits.Count > 0 ? (IsRailBridge ? "Enter a positive maximum speed or leave it empty." : "Enter a positive limit. Usable deck width must be at most 100%.") :
            bridgeOffsets?.Issue ?? draft.NameIssue();
        if (draft.IsNew)
        {
            completion.Refresh();
            partChecks.Refresh();
            foreach (string key in draft.Data.ContainsKey("era") ? new[] { "old", "mid", "late" } : new[] { "default" })
            {
                string? eraIssue = draft.EraIssue(key);
                CatalogueEditorLayout.SetAppearanceIssue(eraSelector, key, eraIssue);
                if (eraIssue != null) issue ??= modelEditor && key != "default"
                    ? DefinitionDraft.Label(key) + " · " + eraIssue : eraIssue;
            }
        }
        save.IsEnabled = issue == null;
        if (modelEditor) CatalogueModelHelp.DisabledReason(save, issue);
        notifications.SetValidationWarning(issue ?? (scene == null && sceneError == null
            ? "Choose the files for this part to see it in the viewer." : null));
    }
    static string FileLabel(string? file) => string.IsNullOrWhiteSpace(file) ? "Choose a file" : Path.GetFileName(file);
    static TextBlock Label(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
    static Button ActionButton(string caption, string name, string role, Action action)
    {
        var button = new Button { Content = caption, Name = name, Padding = new(12, 8),
            Classes = { "editorAction", role }, VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => action();
        return button;
    }
}
