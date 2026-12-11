using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

internal sealed partial class ElectricityDefinitionModelCard
{
    async Task Choose()
    {
        if (choosing) return;
        choosing = true;
        var pickerImages = new List<Bitmap>();
        try
        {
            string? original = draft.Get("ELECTRICITY_MODEL");
            string? selected = original;
            bool originalEdited = false, editing = false;
            var dialog = new Window
            {
                Name = "ElectricityModelPicker", Title = "Choose electricity model", Width = 900, Height = 560,
                MinWidth = 480, MinHeight = 300, ShowInTaskbar = false, Icon = owner.Icon,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush.Parse("#F5EFE1")
            };
            var cards = MainWindow.CatalogueGrid();
            var tiles = new Dictionary<string, (Border Frame, TextBlock Mark)>(StringComparer.OrdinalIgnoreCase);
            var state = new DefinitionCatalogueState();
            state.SelectSort("Height");
            var toolbar = new StackPanel { Spacing = 6 };
            var chips = new WrapPanel();
            var search = MainWindow.AddCatalogueSearch(toolbar, chips, "", "Search by name, model ID or source");
            var filterButtons = new WrapPanel();
            var sort = MainWindow.AddCatalogueToolbar(toolbar, filterButtons, "Sort electricity models");
            ModelInfo[] models = [];
            var modelFilters = new ModelFilters(models);
            var facets = modelFilters.Options();
            string? catalogueError = null;
            var message = Text("", 13);
            var edit = PickerAction("Edit model", "EditElectricityModel");
            edit.IsVisible = UiAudience.CurrentMode >= LauncherMode.ContentEditor;
            UiAudience.SetMinimumMode(edit, LauncherMode.ContentEditor);
            var cancel = PickerAction("Cancel", "CancelElectricityModel", "secondaryAction");
            cancel.IsCancel = true;
            var apply = PickerAction("Select model", "SelectElectricityModel", "saveAction");
            apply.IsDefault = true;
            var footer = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto"), ColumnSpacing = 8 };
            footer.Children.Add(edit);
            Grid.SetColumn(cancel, 2); footer.Children.Add(cancel);
            Grid.SetColumn(apply, 3); footer.Children.Add(apply);
            var scroll = new ScrollViewer { Content = cards, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var body = new Grid { Margin = new(16), RowDefinitions = new("Auto,*,Auto,Auto"), RowSpacing = 8 };
            body.Children.Add(toolbar);
            Grid.SetRow(scroll, 1); body.Children.Add(scroll);
            Grid.SetRow(message, 2); body.Children.Add(message);
            Grid.SetRow(footer, 3); body.Children.Add(footer);
            dialog.Content = body;

            void ShowMessage(string? text)
            {
                message.Text = text;
                message.IsVisible = !string.IsNullOrEmpty(text);
            }

            void UpdateSelection()
            {
                foreach (var (id, tile) in tiles)
                {
                    bool active = string.Equals(selected, id, StringComparison.OrdinalIgnoreCase);
                    tile.Frame.BorderBrush = Brush.Parse(active ? "#78501F" : "#B6B39F");
                    tile.Frame.Background = Brush.Parse(active ? "#EBDBB6" : "#FFFEF9");
                    tile.Mark.IsVisible = active;
                    AutomationProperties.SetHelpText(tile.Frame.Child!, active ? "Selected model" : "Choose this model");
                }
                apply.IsEnabled = !editing && selected != null && tiles.TryGetValue(selected, out var current) && current.Frame.Parent == cards;
                edit.IsEnabled = edit.IsVisible && apply.IsEnabled;
                cancel.IsEnabled = cards.IsEnabled = !editing;
            }

            void RenderCards()
            {
                cards.Children.Clear();
                if (UiAudience.CurrentMode == LauncherMode.ContentCreator)
                {
                    var create = MainWindow.CatalogueCreateCard(() => _ = OpenEditor(createNew: true));
                    AutomationProperties.SetName(create, "Create new electricity model");
                    cards.Children.Add(create);
                }
                var matches = modelFilters.Results(state).ToArray();
                foreach (var model in matches) cards.Children.Add(tiles[model.Id].Frame);
                scroll.Offset = default;
                ShowMessage(catalogueError ?? (matches.Length > 0 ? null : models.Length == 0
                    ? "No compatible electricity models are available." : "No models match these filters."));
                UpdateSelection();
            }

            void RefreshFilters()
            {
                MainWindow.CatalogueFilters(filterButtons, chips, state, facets, RefreshFilters);
                RenderCards();
            }

            void Reload(string? reveal = null)
            {
                cards.Children.Clear(); tiles.Clear(); DisposeImages(pickerImages);
                catalogueError = null;
                try
                {
                    var options = DefinitionCatalogueReferences.Read(runtimeRoot, "electricity", "ELECTRICITY_MODEL", draft.Get("NETWORK_KIND"), draft.Text);
                    var files = CatalogueFiles.Read(runtimeRoot, "electricity");
                    models = options.Select(option => ReadModelInfo(option.Id, files)).ToArray();
                    foreach (var model in models)
                    {
                        var mark = new TextBlock { Text = "✓", Background = Brush.Parse("#78501F"), Foreground = Brushes.White,
                            Padding = new(5, 1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
                        var content = new Grid { Children = { Describe(model, pickerImages), mark } };
                        var button = new Button { Content = content, Tag = model.Id, Padding = new(7), BorderThickness = new(0),
                            Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top };
                        AutomationProperties.SetName(button, model.Name + " " + model.Label);
                        var frame = new Border { CornerRadius = new(5), BorderThickness = new(2), Child = button };
                        tiles.Add(model.Id, (frame, mark));
                        button.Click += (_, _) => { selected = model.Id; ShowMessage(null); UpdateSelection(); };
                    }
                }
                catch (Exception ex) when (Unavailable(ex)) { models = []; catalogueError = "Catalogue unavailable: " + ex.Message; }
                modelFilters = new ModelFilters(models);
                facets = modelFilters.Options();
                foreach (var (key, values) in state.Filters.ToArray())
                {
                    if (facets.TryGetValue(key, out var available)) values.IntersectWith(available);
                    if (!facets.ContainsKey(key) || values.Count == 0) state.Filters.Remove(key);
                }
                if (reveal != null && models.FirstOrDefault(m => m.Id == reveal) is { } saved && !modelFilters.Matches(saved, state))
                {
                    state.Filters.Clear();
                    state.Search = "";
                    search.Text = "";
                }
                string[] sorts = facets.ContainsKey(WireFacet) ? ["Name", "Height", "Width", "Length", WireFacet] : ["Name", "Height", "Width", "Length"];
                if (!sorts.Contains(state.Sort)) state.SelectSort("Height");
                MainWindow.ConfigureCatalogueSort(sort, state, sorts, RenderCards);
                RefreshFilters();
                if (reveal != null && tiles.TryGetValue(reveal, out var tile))
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => tile.Frame.BringIntoView(), Avalonia.Threading.DispatcherPriority.Loaded);
            }

            async Task OpenEditor(bool createNew)
            {
                if (editing || (createNew ? UiAudience.CurrentMode != LauncherMode.ContentCreator : !edit.IsEnabled)) return;
                editing = true;
                UpdateSelection();
                try
                {
                    var library = new ElectricityContentLibrary(runtimeRoot);
                    var entry = createNew ? null : library.Load().Single(item => item.Id == selected);
                    string? category = entry?.Category ?? (draft.Flag("SUBCATEGORY_"), draft.Get("MAINTYPE")) switch
                    {
                        ("SUBCATEGORY_UNDERGROUND", _) or (_, "20") => "underground",
                        ("SUBCATEGORY_OVERHEAD", _) or (_, "10") => "overhead",
                        _ => null
                    };
                    if (await ElectricityPickerEditing.OpenAsync(dialog, library, runtimeRoot, entry, category) is not { } saved) return;
                    originalEdited |= string.Equals(original, saved, StringComparison.OrdinalIgnoreCase);
                    selected = saved;
                    Reload(saved);
                }
                catch (Exception ex) when (Unavailable(ex)) { ShowMessage(ex.Message); }
                finally { editing = false; UpdateSelection(); }
            }

            edit.Click += async (_, _) => await OpenEditor(createNew: false);
            apply.Click += (_, _) => { if (apply.IsEnabled) dialog.Close(selected); };
            cancel.Click += (_, _) => dialog.Close();
            dialog.Closing += (_, e) => { if (editing) e.Cancel = true; };
            search.TextChanged += (_, _) =>
            {
                if (state.Search == (search.Text ?? "")) return;
                state.Search = search.Text ?? "";
                RenderCards();
            };
            Reload();
            var confirmed = await dialog.ShowDialog<string?>(owner);
            if (confirmed != null && confirmed != original) selectModel(confirmed);
            else if (originalEdited && original != null) selectModel(original);
        }
        finally { DisposeImages(pickerImages); choosing = false; }
    }

    static Button PickerAction(string caption, string name, string? style = null)
    {
        var button = new Button { Content = caption, Name = name, MinHeight = 32, Padding = new(14, 6), Classes = { "editorAction" } };
        if (style != null) button.Classes.Add(style);
        return button;
    }
}
