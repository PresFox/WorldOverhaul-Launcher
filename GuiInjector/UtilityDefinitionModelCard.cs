using System.Globalization;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

// Catalogue sets are selected together; plumbing's independent role references stay independent.
internal sealed class UtilityDefinitionModelCard : Border, IDisposable
{
    readonly Window owner;
    readonly string runtimeRoot;
    readonly DefinitionDraft draft;
    readonly Action<string, string> selectModel;
    readonly List<Bitmap> images = new();
    string era = "default";
    bool choosing;
    bool disposed;

    internal UtilityDefinitionModelCard(Window owner, string runtimeRoot, DefinitionDraft draft, Action<string, string> selectModel)
    {
        this.owner = owner; this.runtimeRoot = runtimeRoot; this.draft = draft; this.selectModel = selectModel;
        Name = "UtilityDefinitionModelCard";
    }

    internal void Refresh(string era)
    {
        if (disposed) return;
        this.era = era;
        Child = null; Release(images);
        Panel rows = draft.Family == "pipes" ? new WrapPanel() : new StackPanel { Spacing = 6 };
        foreach (string key in Keys())
        {
            var info = Read(key, draft.Get(key) ?? "");
            try
            {
                if (info.Id.Length > 0 && !DefinitionCatalogueReferences.Read(runtimeRoot, draft.Family, key, draft.Get("NETWORK_KIND"), draft.Text).Any(o => o.Id == info.Id))
                    info = info with { Error = "Incompatible model — choose a replacement" };
            }
            catch (Exception ex) when (Unavailable(ex)) { info = info with { Error = "Catalogue unavailable: " + ex.Message }; }
            if (draft.Family == "pipes")
            {
                var tile = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 6 };
                tile.Children.Add(Artwork(info, images, 36, 36));
                var details = new StackPanel { Spacing = 1 };
                Grid.SetColumn(details, 1); tile.Children.Add(details);
                var heading = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 4 };
                heading.Children.Add(Text(DefinitionDraft.Label(key), 12, true));
                var action = CatalogueAppearanceTable.ActionButton("ChangeUtilityModel_" + key, "Change model");
                action.FontSize = 12; action.MinHeight = 28; action.Padding = new(7, 3);
                action.Click += async (_, _) => await Choose(key);
                Grid.SetColumn(action, 1); heading.Children.Add(action); details.Children.Add(heading);
                var name = Text(info.Name, 12);
                name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
                ToolTip.SetTip(name, info.Name); details.Children.Add(name);
                foreach (var size in info.Sizes)
                {
                    var measures = Text(size.FileName + " · " + Dimensions(size), 11);
                    ToolTip.SetTip(measures, size.RelativePath); details.Children.Add(measures);
                }
                if (info.Error != null) details.Children.Add(Text(info.Error, 11));
                rows.Children.Add(new Border { Name = "UtilityModelRole_" + key, Width = 332, Padding = new(6, 3), Margin = new(0, 0, 6, 4),
                    BorderThickness = new(1), CornerRadius = new(4), Background = Brush.Parse("#FFFEF9"), BorderBrush = Brush.Parse("#B6B39F"), Child = tile });
                continue;
            }
            var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
            var parts = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var identity = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new(0, 2, 10, 2) };
            identity.Children.Add(Artwork(info, images, 44, 44));
            var title = new StackPanel { MaxWidth = 188, VerticalAlignment = VerticalAlignment.Center };
            title.Children.Add(Text(info.Name, 13, true));
            if (info.Label.Length > 0) title.Children.Add(Text(info.Label, 11));
            if (info.Error != null) title.Children.Add(Text(info.Error, 11));
            identity.Children.Add(title); parts.Children.Add(identity);
            foreach (var size in info.Sizes)
            {
                var details = new StackPanel { Spacing = 1 };
                details.Children.Add(Text(DefinitionDraft.Label(size.Role) + " · " + size.FileName, 12, true));
                details.Children.Add(Text(Dimensions(size), 11));
                var block = new Border { Background = Brush.Parse("#FFFEF9"), BorderBrush = Brush.Parse("#B6B39F"),
                    BorderThickness = new(1), CornerRadius = new(4), Padding = new(8, 3), Margin = new(0, 2, 6, 2), Child = details };
                ToolTip.SetTip(block, size.RelativePath); parts.Children.Add(block);
            }
            row.Children.Add(parts);
            var change = CatalogueAppearanceTable.ActionButton("ChangeUtilityModel_" + key, "Change model");
            change.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(change, "Choose the complete matching model set.");
            change.Click += async (_, _) => await Choose(key);
            Grid.SetColumn(change, 1); row.Children.Add(change); rows.Children.Add(row);
        }
        Child = rows;
    }

    IEnumerable<string> Keys()
    {
        if (draft.Family != "pipes") return draft.Family switch
        {
            "industrial_pipes" => ["INDUSTRIAL_PIPE_MODEL"], "heating" => ["HEATING_MODEL"],
            "conveyors" => ["CONVEYOR_MODEL"], "fences" => ["FENCE_MODEL"], _ => []
        };
        bool water = string.Equals(draft.Get("NETWORK_KIND"), "WATER", StringComparison.OrdinalIgnoreCase);
        return new[] { "PRIMARY_MODEL", "SECONDARY_MODEL", "PILLAR_MODEL", "CHANNEL_MODEL", "PORTAL_MODEL", "ALTERNATE_MODEL" }
            .Where(key => !water || key is not ("PILLAR_MODEL" or "CHANNEL_MODEL") || !string.IsNullOrWhiteSpace(draft.Get(key)));
    }

    sealed record ModelSize(string Role, string RelativePath, double? Height, double? Width, double? Length)
    { internal string FileName => Path.GetFileName(RelativePath); }
    sealed record ModelInfo(string Id, string Name, string Label, string? Preview, IReadOnlyList<ModelSize> Sizes, string? Error = null)
    { internal string Source { get; init; } = ""; }

    ModelInfo Read(string key, string id, IReadOnlyList<CatalogueFile>? files = null)
    {
        var info = new ModelInfo(id, id.Length == 0 ? "Choose a model" : id, "", null, []);
        if (id.Length == 0) return info;
        try
        {
            string catalogue = DefinitionCatalogueReferences.Catalogue(draft.Family, key)!;
            var found = DefinitionPreviewAssets.Find(runtimeRoot, catalogue, id, files);
            if (found == null) return info with { Error = "Model unavailable" };
            var root = found.Entry; var entry = root;
            var eras = Property(root, "era");
            if (eras.ValueKind == JsonValueKind.Object)
                entry = Property(eras, era).ValueKind == JsonValueKind.Object ? Property(eras, era) : Property(eras, "default");
            var source = String(root, "source") ?? "";
            info = info with { Name = String(root, "name") ?? id, Source = source,
                Label = "Model " + Property(root, "id").ToString() + (source.Length == 0 ? "" : " · " + source) };
            string? preview = String(entry, "preview") ?? String(root, "preview");
            if (!string.IsNullOrWhiteSpace(preview)) info = info with { Preview = Configuration.Within(found.Owner, preview) };
            var sizes = new List<ModelSize>();
            void Add(string role, string relative, JsonElement dimensions)
            {
                double? height = Number(dimensions, "height_m"), width = Number(dimensions, "width_m"), length = Number(dimensions, "length_m");
                if (height == null || width == null || length == null)
                {
                    try
                    {
                        var size = NmfDimensions.Read(Configuration.Within(found.Owner, relative));
                        height ??= size.Height; width ??= size.Width; length ??= size.Length;
                    }
                    catch (Exception ex) when (Unavailable(ex)) { }
                }
                sizes.Add(new(role, relative, height, width, length));
            }
            if (String(entry, "model") is { Length: > 0 } single)
                Add(key.Replace("_MODEL", ""), single, Property(entry, "dimensions"));
            var models = Property(entry, "models");
            if (models.ValueKind == JsonValueKind.Object)
                foreach (var model in models.EnumerateObject())
                    if (model.Value.ValueKind == JsonValueKind.String && model.Value.GetString() is { Length: > 0 } path)
                        Add(model.Name, path, Property(Property(entry, "model_dimensions"), model.Name));
            return info with { Sizes = sizes, Error = sizes.Count == 0 ? "No model available for this era" : null };
        }
        catch (Exception ex) when (Unavailable(ex)) { return info with { Error = "Model details unavailable: " + ex.Message }; }
    }

    async Task Choose(string key)
    {
        if (choosing || disposed) return;
        choosing = true;
        var pickerImages = new List<Bitmap>();
        try
        {
            string? selected = draft.Get(key);
            bool editing = false, originalEdited = false;
            var dialog = new Window { Name = "UtilityModelPicker", Title = "Choose " + DefinitionDraft.Label(key).ToLowerInvariant(),
                Width = 900, Height = 560, MinWidth = 480, MinHeight = 300, ShowInTaskbar = false, Icon = owner.Icon,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush.Parse("#F5EFE1") };
            var cards = MainWindow.CatalogueGrid();
            var toolbar = new StackPanel { Spacing = 6 };
            var chips = new WrapPanel();
            var search = MainWindow.AddCatalogueSearch(toolbar, chips, "", "Search by name, model ID or source");
            var filters = new WrapPanel(); toolbar.Children.Add(filters);
            var state = new DefinitionCatalogueState();
            var message = Text("", 13);
            var cancel = CatalogueAppearanceTable.ActionButton("CancelUtilityModel", "Cancel", role: "secondaryAction"); cancel.IsCancel = true;
            var apply = CatalogueAppearanceTable.ActionButton("SelectUtilityModel", "Select model", role: "saveAction"); apply.IsDefault = true;
            var edit = CatalogueAppearanceTable.ActionButton("EditUtilityModel", "Edit model");
            edit.IsVisible = UiAudience.CurrentMode >= LauncherMode.ContentEditor; UiAudience.SetMinimumMode(edit, LauncherMode.ContentEditor);
            var footer = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto"), ColumnSpacing = 8 };
            footer.Children.Add(edit); Grid.SetColumn(cancel, 2); footer.Children.Add(cancel); Grid.SetColumn(apply, 3); footer.Children.Add(apply);
            var body = new Grid { Margin = new(16), RowDefinitions = new("Auto,*,Auto,Auto"), RowSpacing = 8 };
            body.Children.Add(toolbar);
            var scroll = new ScrollViewer { Content = cards, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Grid.SetRow(scroll, 1); body.Children.Add(scroll); Grid.SetRow(message, 2); body.Children.Add(message);
            Grid.SetRow(footer, 3); body.Children.Add(footer); dialog.Content = body;
            var tiles = new List<(ModelInfo Info, Border Frame, TextBlock Mark)>();
            void UpdateSelection()
            {
                foreach (var tile in tiles)
                {
                    bool active = tile.Info.Id == selected;
                    tile.Frame.BorderBrush = Brush.Parse(active ? "#78501F" : "#B6B39F");
                    tile.Frame.Background = Brush.Parse(active ? "#EBDBB6" : "#FFFEF9");
                    tile.Mark.IsVisible = active;
                }
                apply.IsEnabled = !editing && tiles.Any(t => t.Info.Id == selected && t.Frame.Parent == cards);
                edit.IsEnabled = apply.IsEnabled && edit.IsVisible;
                cancel.IsEnabled = search.IsEnabled = cards.IsEnabled = !editing;
            }
            void Filter()
            {
                cards.Children.Clear(); string query = search.Text?.Trim() ?? "";
                if (UiAudience.CurrentMode == LauncherMode.ContentCreator)
                {
                    var create = MainWindow.CatalogueCreateCard(() => _ = OpenEditor(true));
                    create.Name = "CreateUtilityModel";
                    create.IsEnabled = tiles.Count > 0;
                    UiAudience.SetMinimumMode(create, LauncherMode.ContentCreator);
                    cards.Children.Add(create);
                }
                foreach (var tile in tiles)
                    if ((tile.Info.Name + " " + tile.Info.Id + " " + tile.Info.Label).Contains(query, StringComparison.CurrentCultureIgnoreCase) &&
                        (!state.Filters.TryGetValue("Source", out var sources) || sources.Contains(tile.Info.Source))) cards.Children.Add(tile.Frame);
                UpdateSelection();
            }
            void RefreshFilters()
            {
                var sources = tiles.Select(t => t.Info.Source).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
                MainWindow.CatalogueFilters(filters, chips, state, new[] { KeyValuePair.Create("Source", sources) }, RefreshFilters);
                Filter();
            }
            void Reload()
            {
              cards.Children.Clear(); tiles.Clear(); Release(pickerImages); message.Text = "";
              try
              {
                var options = DefinitionCatalogueReferences.Read(runtimeRoot, draft.Family, key, draft.Get("NETWORK_KIND"), draft.Text);
                var files = CatalogueFiles.Read(runtimeRoot, DefinitionCatalogueReferences.Catalogue(draft.Family, key)!);
                foreach (var option in options)
                {
                    var info = Read(key, option.Id, files);
                    var contents = new StackPanel { Spacing = 4 };
                    contents.Children.Add(Artwork(info, pickerImages, double.NaN, 100));
                    contents.Children.Add(Text(info.Name, 14, true)); contents.Children.Add(Text(info.Label, 12));
                    foreach (var size in info.Sizes)
                    {
                        contents.Children.Add(Text(DefinitionDraft.Label(size.Role) + " · " + size.FileName, 12, true));
                        contents.Children.Add(Text(Dimensions(size), 11));
                    }
                    if (info.Error != null) contents.Children.Add(Text(info.Error, 11));
                    var mark = new TextBlock { Text = "✓", Background = Brush.Parse("#78501F"), Foreground = Brushes.White,
                        Padding = new(5, 1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
                    var button = new Button { Content = new Grid { Children = { contents, mark } }, Padding = new(7), BorderThickness = new(0),
                        Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top };
                    AutomationProperties.SetName(button, info.Name + " " + info.Label);
                    var frame = new Border { CornerRadius = new(5), BorderThickness = new(2), Child = button };
                    button.Click += (_, _) => { selected = info.Id; UpdateSelection(); };
                    tiles.Add((info, frame, mark));
                }
                if (options.Count == 0) message.Text = "No compatible models are available.";
              }
              catch (Exception ex) when (Unavailable(ex)) { message.Text = "Catalogue unavailable: " + ex.Message; }
              RefreshFilters();
            }
            async Task OpenEditor(bool creating)
            {
                if (editing || (creating ? tiles.Count == 0 || UiAudience.CurrentMode != LauncherMode.ContentCreator : !edit.IsEnabled)) return;
                editing = true; UpdateSelection();
                try
                {
                    string catalogue = DefinitionCatalogueReferences.Catalogue(draft.Family, key)!;
                    var compatible = DefinitionCatalogueReferences.Read(runtimeRoot, draft.Family, key, draft.Get("NETWORK_KIND"), draft.Text).Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
                    if (await UtilityPickerEditing.OpenAsync(dialog, runtimeRoot, catalogue, creating ? null : selected, compatible) is not { } saved) return;
                    originalEdited |= saved == draft.Get(key);
                    selected = saved; search.Text = ""; state.Filters.Clear(); Reload();
                }
                catch (Exception ex) when (Unavailable(ex)) { message.Text = ex.Message; }
                finally { editing = false; UpdateSelection(); }
            }
            edit.Click += async (_, _) => await OpenEditor(false);
            search.TextChanged += (_, _) => Filter();
            apply.Click += (_, _) => { if (apply.IsEnabled) dialog.Close(selected); };
            cancel.Click += (_, _) => dialog.Close();
            dialog.Closing += (_, e) => { if (editing) e.Cancel = true; };
            Reload();
            var choice = await dialog.ShowDialog<string?>(owner);
            if (!disposed)
            {
                if (choice is { Length: > 0 }) selectModel(key, choice);
                else if (originalEdited && draft.Get(key) is { Length: > 0 } original) selectModel(key, original);
            }
        }
        finally { Release(pickerImages); choosing = false; }
    }

    static Border Artwork(ModelInfo info, List<Bitmap> owned, double width, double height)
    {
        var frame = new Border { Width = width, Height = height, Padding = new(3), CornerRadius = new(3), Background = Brush.Parse("#F0EEE5"), Child = Text("No preview", 11) };
        if (info.Preview is { } path)
            try { var bitmap = MainWindow.CatalogueReadThumbnail(path); owned.Add(bitmap); frame.Child = new Image { Source = bitmap, Stretch = Stretch.Uniform }; }
            catch (Exception ex) when (Unavailable(ex)) { }
        return frame;
    }
    static TextBlock Text(string text, double size, bool bold = false) => new() { Text = text, FontSize = size, Foreground = Brush.Parse("#293529"),
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    static JsonElement Property(JsonElement entry, string key) => entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(key, out var value) ? value : default;
    static string? String(JsonElement entry, string key) => Property(entry, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
    static double? Number(JsonElement entry, string key) => Property(entry, key) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out var number) && double.IsFinite(number) && number >= 0 ? number : null;
    static string Metres(double? value) => value.HasValue ? value.Value.ToString("0.###", CultureInfo.CurrentCulture) + " m" : "—";
    static string Dimensions(ModelSize size) => $"H {Metres(size.Height)} · W {Metres(size.Width)} · L {Metres(size.Length)}";
    static bool Unavailable(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException or JsonException or OverflowException;
    static void Release(List<Bitmap> owned) { foreach (var bitmap in owned) bitmap.Dispose(); owned.Clear(); }
    public void Dispose() { disposed = true; Child = null; Release(images); }
}
