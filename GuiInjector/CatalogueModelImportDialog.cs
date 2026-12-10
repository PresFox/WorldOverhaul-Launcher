using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using WorldOverhaul.BuildingEditor.Formats.Convert;

namespace WorldOverhaul.Injector;

internal sealed class CatalogueModelImportDialog : Window
{
    readonly CatalogueModelImportSession session;
    readonly CancellationTokenSource lifetime = new();
    readonly CatalogueNotificationArea notice = new();
    readonly TextBlock modelName = Cell("ImportModelName", "No model selected");
    readonly TextBlock modelSize = Cell("ImportModelSize", "—");
    readonly TextBlock triangles = Cell("ImportModelTriangles", "—");
    readonly TextBlock materialName = Cell("ImportMaterialName", "No material selected");
    readonly ComboBox submaterial = new() { Name = "ImportSubmaterial", MinWidth = 160, MaxWidth = 320,
        HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 28, Padding = new(7, 2) };
    readonly Dictionary<SurfaceTextureKind, (TextBlock File, Button Pick)> textureRows = new();
    readonly Button pickModel, pickMaterial, useModel;
    const string PublishHint = "Save the catalogue entry to publish these files.";
    readonly TextBlock footerHint = new() { Text = PublishHint, FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    string? sourceModel, sourceMaterial;
    bool busy, closed;

    internal Func<FilePickerOpenOptions, Task<string?>>? PickFile { get; set; }

    internal CatalogueModelImportDialog(string gameRoot)
    {
        session = new CatalogueModelImportSession(gameRoot);
        Name = "CatalogueModelImport";
        Title = "Change model";
        Width = 740; Height = 620; MinWidth = 510; MinHeight = 455;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Brush.Parse("#F0E9D8"); Foreground = Brush.Parse("#302D26"); FontSize = 14;

        var form = new Grid { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 10 };
        pickModel = Action("ImportModelFile", "Import model", SelectModel);
        var modelInfo = new CatalogueAppearanceTable(null, "1.2*,1.2*,*", "Filename", "Size (W × H × L)", "Triangles");
        modelInfo.AddRow(modelName, modelSize, triangles);
        var formatHelp = new TextBlock {
            Name = "ImportFormatHelp", Margin = new(12, 0, 12, 8), TextWrapping = TextWrapping.Wrap,
            Text = "OBJ and GLB models convert to NMF automatically. GLB also generates its game material (MTL). " +
                "For OBJ or native NMF, choose an MTL or assign textures below. PNG and JPEG textures convert to DDS."
        };
        form.Children.Add(CatalogueAppearanceTable.ScrollableSection("Model",
            new StackPanel { Children = { formatHelp, modelInfo } }, pickModel));

        pickMaterial = Action("ImportMaterialFile", "Select material", SelectMaterial);
        materialName.Margin = new(12, 4, 12, 10);
        var materialSection = CatalogueAppearanceTable.ScrollableSection("Material", materialName, pickMaterial);
        Grid.SetRow(materialSection, 1); form.Children.Add(materialSection);

        var picker = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8, Margin = new(12, 0, 12, 7),
            HorizontalAlignment = HorizontalAlignment.Left };
        picker.Children.Add(Cell("ImportSubmaterialLabel", "Submaterial"));
        Grid.SetColumn(submaterial, 1); picker.Children.Add(submaterial);
        AutomationProperties.SetName(submaterial, "Submaterial");
        var textureTable = new CatalogueAppearanceTable(null, "Auto,*,Auto", "Map", "Texture file", "Action");
        AddTextureRow(textureTable, SurfaceTextureKind.Diffuse, "Diffuse");
        AddTextureRow(textureTable, SurfaceTextureKind.Specular, "Specular");
        AddTextureRow(textureTable, SurfaceTextureKind.Normal, "Bump");
        var textureSection = CatalogueAppearanceTable.ScrollableSection("Textures",
            new StackPanel { Children = { picker, textureTable } });
        Grid.SetRow(textureSection, 2); form.Children.Add(textureSection);

        var cancel = new Button { Name = "CancelModelImport", Content = "Cancel", IsCancel = true };
        cancel.Click += (_, _) => Close();
        useModel = new Button { Name = "SaveModelImport", Content = "Use model", IsDefault = true };
        useModel.Click += (_, _) => _ = Run(Apply);
        var actions = DefinitionEditorHeader.Actions(cancel, useModel);
        var footer = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10 };
        footer.Children.Add(footerHint);
        Grid.SetColumn(actions, 1); footer.Children.Add(actions);
        var messages = new ScrollViewer { MaxHeight = 100, Content = notice, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var layout = new Grid { RowDefinitions = new("Auto,*,Auto"), Margin = new(14), RowSpacing = 8 };
        layout.Children.Add(messages);
        Grid.SetRow(form, 1); layout.Children.Add(form);
        Grid.SetRow(footer, 2); layout.Children.Add(footer);
        Content = layout;
        submaterial.SelectionChanged += (_, _) => { RefreshTextures(); RefreshAvailability(); };
        RefreshAvailability();
        Closed += (_, _) => {
            closed = true;
            lifetime.Cancel();
            if (!busy) DisposeSession();
        };
    }

    internal static Task<ModelImportFiles?> PickAsync(Window owner, string gameRoot) =>
        new CatalogueModelImportDialog(gameRoot).ShowDialog<ModelImportFiles?>(owner);

    static TextBlock Cell(string name, string text) => new() { Name = name, Text = text,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

    Button Action(string id, string label, Func<Task> command) =>
        CatalogueAppearanceTable.ActionButton(id, label, () => _ = Run(command));

    void AddTextureRow(CatalogueAppearanceTable table, SurfaceTextureKind kind, string label)
    {
        var filename = Cell("Import" + label + "Map", "—");
        var button = Action("Import" + label + "File", "Select texture", () => SelectTexture(kind, label));
        button.MinHeight = 30;
        textureRows.Add(kind, (filename, button));
        table.AddRow(CatalogueAppearanceTable.AssetLabel(label), filename, button);
    }

    async Task<string?> Pick(string title, FilePickerFileType filter, string? near = null)
    {
        var options = new FilePickerOpenOptions { Title = title, AllowMultiple = false, FileTypeFilter = [filter] };
        if (PickFile != null) return await PickFile(options);
        if (near != null && Path.GetDirectoryName(near) is {} folder && Directory.Exists(folder))
            options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(folder);
        var picked = await StorageProvider.OpenFilePickerAsync(options);
        return picked.Count == 0 ? null : picked[0].TryGetLocalPath() ?? throw new IOException("Choose a local file.");
    }

    async Task SelectModel()
    {
        string? path = await Pick("Import model", new("Models (NMF, OBJ, GLB)") { Patterns = ["*.nmf", "*.obj", "*.glb"] }, sourceModel);
        if (closed || path == null) return;
        footerHint.Text = "Preparing the model and its materials…";
        var info = await Task.Run(() => {
            session.SetModel(path, token: lifetime.Token);
            return CatalogueModelInfo.Read(session.ModelPath);
        }, lifetime.Token);
        if (closed) return;
        sourceModel = path;
        sourceMaterial = null;
        modelName.Text = Path.GetFileName(path);
        ToolTip.SetTip(modelName, modelName.Text);
        modelSize.Text = info.Dimensions;
        triangles.Text = info.Triangles;
        RefreshMaterial();
    }

    async Task SelectMaterial()
    {
        bool obj = string.Equals(Path.GetExtension(sourceModel), ".obj", StringComparison.OrdinalIgnoreCase);
        string? path = await Pick("Select material", new(obj ? "Wavefront material" : "Game material") { Patterns = ["*.mtl"] },
            sourceMaterial ?? sourceModel);
        if (closed || path == null) return;
        footerHint.Text = "Reading materials and textures…";
        await Task.Run(() => session.SetMaterial(path, lifetime.Token), lifetime.Token);
        if (closed) return;
        sourceMaterial = path;
        RefreshMaterial();
    }

    async Task SelectTexture(SurfaceTextureKind slot, string label)
    {
        if (submaterial.SelectedItem is not string block) return;
        string? path = await Pick("Select " + label.ToLowerInvariant() + " texture",
            new("Textures (DDS, PNG, JPEG)") { Patterns = ["*.dds", "*.png", "*.jpg", "*.jpeg"] }, sourceMaterial ?? sourceModel);
        if (closed || path == null) return;
        footerHint.Text = "Preparing the texture…";
        string result = await Task.Run(() => session.SetTexture(block, slot, path, lifetime.Token), lifetime.Token);
        if (closed) return;
        RefreshTextures();
        notice.Success(result);
    }

    void RefreshMaterial()
    {
        string? previous = submaterial.SelectedItem as string;
        var names = session.Submaterials.ToArray();
        submaterial.ItemsSource = names;
        submaterial.SelectedItem = names.Contains(previous, StringComparer.Ordinal) ? previous : names.FirstOrDefault();
        materialName.Text = Path.GetFileName(sourceMaterial ?? session.MaterialPath);
        ToolTip.SetTip(materialName, materialName.Text);
        RefreshTextures();
        if (session.Warnings.Count > 0) notice.Warning(string.Join(Environment.NewLine, session.Warnings));
        else notice.Clear();
    }

    void RefreshTextures()
    {
        string? block = submaterial.SelectedItem as string;
        if (block != null && !session.Submaterials.Contains(block, StringComparer.Ordinal)) block = null;
        foreach (var (slot, row) in textureRows) {
            string? filename = block == null ? null : session.TextureName(block, slot);
            row.File.Text = filename ?? "—";
            ToolTip.SetTip(row.File, filename);
            row.Pick.Content = filename == null ? "Select texture" : "Replace texture";
            AutomationProperties.SetName(row.Pick, row.Pick.Content + " · " + (slot == SurfaceTextureKind.Normal ? "Bump" : slot.ToString()));
        }
    }

    void RefreshAvailability()
    {
        bool hasModel = sourceModel != null;
        bool embedded = string.Equals(Path.GetExtension(sourceModel), ".glb", StringComparison.OrdinalIgnoreCase);
        pickMaterial.Content = embedded ? "From GLB" : "Select material";
        string? materialReason = !hasModel ? "Import a model before choosing its material."
            : embedded ? "The game material is generated from this GLB. You can change its textures below." : null;
        string? submaterialReason = !hasModel ? "Import a model to see its submaterials."
            : session.Submaterials.Count == 0 ? "This model has no submaterials to select." : null;
        string? textureReason = !hasModel ? "Import a model before assigning textures."
            : submaterial.SelectedIndex < 0 ? "Select a submaterial to assign its textures." : null;
        UpdateAction(pickModel, null);
        UpdateAction(pickMaterial, materialReason);
        UpdateAction(submaterial, submaterialReason);
        foreach (var row in textureRows.Values) UpdateAction(row.Pick, textureReason);
        UpdateAction(useModel, session.FirstIssue);
        notice.SetValidationWarning(hasModel ? session.FirstIssue : null);
    }

    void UpdateAction(Control control, string? reason)
    {
        if (busy) reason = "Wait for the current import step to finish.";
        control.IsEnabled = reason == null;
        ToolTip.SetShowOnDisabled(control, true);
        ToolTip.SetTip(control, reason);
        AutomationProperties.SetHelpText(control, reason ?? "");
    }

    async Task Apply()
    {
        footerHint.Text = "Preparing files for the catalogue editor…";
        var files = await Task.Run(() => session.Complete(lifetime.Token), lifetime.Token);
        if (closed) files.Dispose();
        else Close(files);
    }

    async Task Run(Func<Task> action)
    {
        if (busy || closed) return;
        busy = true;
        RefreshAvailability();
        try { await action(); }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception ex) { if (!closed) notice.Error(ex.Message); }
        finally {
            busy = false;
            if (closed) DisposeSession();
            else {
                footerHint.Text = PublishHint;
                RefreshAvailability();
            }
        }
    }

    void DisposeSession()
    {
        session.Dispose();
        lifetime.Dispose();
    }
}
