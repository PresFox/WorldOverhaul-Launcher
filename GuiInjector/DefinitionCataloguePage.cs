using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private readonly Dictionary<(string Root, string Route), DefinitionCatalogueState> catalogueStates = new();

    private static IEnumerable<string> CatalogueTilesFor(string family) => family switch
    {
        "pipes" => ["water", "sewage"],
        "electricity" => ["high_voltage", "low_voltage"],
        _ => [DefinitionCatalogueEntry.TileFor(family)]
    };

    private static string CatalogueTileLabel(string tile) => tile switch
    {
        "road" => "Roads",
        "pedestrian" => "Footpaths",
        "road_bridge" => "Road bridges",
        "rail" => "Railways",
        "rail_bridge" => "Railway bridges",
        "high_voltage" => "High voltage",
        "low_voltage" => "Low voltage",
        "airplane" => "Airfields",
        "cargo_connection" => "Factory connections",
        "industrial_pipes" => "Industrial pipes",
        "conveyor" => "Conveyors",
        "fence" => "Fences",
        "cableway" => "Cableways",
        _ => char.ToUpperInvariant(tile[0]) + tile[1..]
    };

    private static Button CatalogueMenuButton(string name, string caption, string accessibleName)
    {
        var button = new Button
        {
            Name = name, Content = caption + "  ▾", Foreground = Brush.Parse("#364036"),
            Background = Brush.Parse("#F4F0E3"), BorderBrush = Brush.Parse("#BEBBA9"),
            BorderThickness = new(1), CornerRadius = new(4), Padding = new(8, 4),
            MinHeight = 29, FontSize = 13, FontWeight = FontWeight.SemiBold, Flyout = new MenuFlyout()
        };
        AutomationProperties.SetName(button, accessibleName);
        return button;
    }

    private void InfrastructureCataloguePage(string route, string title, IReadOnlyList<string> families, Action back)
    {
        AddInfrastructureHeader();
        string root = Path.Combine(ConfigRoot, "infrastructure");
        var key = (root, route);
        if (!catalogueStates.TryGetValue(key, out var state)) catalogueStates[key] = state = new();
        var entries = new List<DefinitionCatalogueEntry>();
        foreach (string family in families)
        {
            var definitions = InfrastructureDefinitions.Read(root, family);
            UpdateInfrastructureCount(family, definitions);
            entries.AddRange(definitions.Select(definition => DefinitionCatalogueEntry.From(family, definition)));
        }

        var body = new StackPanel { Spacing = 10 };
        var frame = new Border
        {
            Name = "InfrastructureCatalogue", Child = body, Margin = new(20, 12, 20, 36), Padding = new(14),
            CornerRadius = new(5), Background = Brush.Parse("#F9F6EC")
        };
        UiAudience.SetMinimumMode(frame, LauncherMode.ContentEditor);
        page.Children.Add(frame);
        bool Active() => currentPage == route && page.Children.Contains(frame) && leaveDefinitionEditor == null;

        var backButton = StyleLauncherAction(ActionButton("←  Back", back));
        backButton.Name = "CatalogueBack";
        backButton.Padding = new(10, 5);
        AutomationProperties.SetName(backButton, "Back");
        var heading = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 10, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(backButton);
        var headingText = CatalogueText(title, 25, "#28362D", true);
        Grid.SetColumn(headingText, 1);
        heading.Children.Add(headingText);

        var typeBar = new WrapPanel();
        var typeBox = new Border
        {
            Child = typeBar, Background = Brush.Parse("#DFE8ED"), BorderBrush = Brush.Parse("#A6BAC6"),
            BorderThickness = new(1), CornerRadius = new(5), Padding = new(5, 3),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
        };
        var header = new Grid { ColumnDefinitions = new("Auto,*"), RowDefinitions = new("Auto,Auto"), ColumnSpacing = 12 };
        header.Children.Add(heading);
        Grid.SetColumn(typeBox, 1);
        header.Children.Add(typeBox);
        body.Children.Add(header);
        var tiles = families.SelectMany(CatalogueTilesFor).Distinct().ToArray();
        header.SizeChanged += (_, e) =>
        {
            // Move the whole selector below the title when the two can no longer fit side by side.
            heading.Measure(Size.Infinity);
            typeBox.Measure(Size.Infinity);
            bool stacked = e.NewSize.Width < heading.DesiredSize.Width + typeBox.DesiredSize.Width + 14;
            Grid.SetColumn(typeBox, stacked ? 0 : 1);
            Grid.SetColumnSpan(typeBox, stacked ? 2 : 1);
            Grid.SetRow(typeBox, stacked ? 1 : 0);
            Grid.SetColumnSpan(heading, stacked ? 2 : 1);
            header.RowSpacing = stacked ? 6 : 0;
        };

        var chips = new WrapPanel();
        var search = new TextBox
        {
            Name = "InfrastructureSearch", Text = state.Search, Watermark = "Search definitions", MaxLength = 160,
            MinWidth = 150, MinHeight = 30, Padding = new(6, 3), FontSize = 14,
            Background = Brushes.White, BorderThickness = new(0), VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(search, "Search definitions");
        var searchIcon = new PathIcon
        {
            Width = 16, Height = 16, Margin = new(3, 0, 5, 0), Foreground = Brush.Parse("#536357"),
            Data = Geometry.Parse("M10 2 A8 8 0 1 0 14.9 16.3 L21 22.4 L22.4 21 L16.3 14.9 A8 8 0 0 0 10 2 Z M10 4 A6 6 0 1 1 10 16 A6 6 0 1 1 10 4 Z")
        };
        var searchRow = new Grid { ColumnDefinitions = new("Auto,Auto,*") };
        searchRow.Children.Add(searchIcon);
        Grid.SetColumn(chips, 1);
        searchRow.Children.Add(chips);
        Grid.SetColumn(search, 2);
        searchRow.Children.Add(search);
        searchRow.SizeChanged += (_, e) => chips.MaxWidth = Math.Max(70, e.NewSize.Width - 215);
        body.Children.Add(new Border
        {
            Child = searchRow, Background = Brushes.White, BorderBrush = Brush.Parse("#A4AC9C"),
            BorderThickness = new(1), CornerRadius = new(4), Padding = new(5, 3)
        });

        var filters = new WrapPanel();
        var showDisabled = new CheckBox
        {
            Name = "CatalogueShowDisabled", Content = "Show disabled", IsChecked = state.ShowDisabled,
            MinHeight = 29, FontSize = 13, Margin = new(3, 0, 6, 3), VerticalAlignment = VerticalAlignment.Center
        };
        var sort = CatalogueMenuButton("CatalogueSort", "", "Sort definitions");
        ToolTip.SetTip(sort, "Choose the current sort again to reverse its order.");
        var tools = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        tools.Children.Add(filters);
        Grid.SetColumn(sort, 1);
        sort.VerticalAlignment = VerticalAlignment.Top;
        tools.Children.Add(sort);
        body.Children.Add(tools);
        var cards = CatalogueGrid();
        body.Children.Add(cards);
        var empty = CatalogueText("", 14, "#546050");
        body.Children.Add(empty);
        var pager = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
        body.Children.Add(pager);

        // Retain thumbnails while their card is visible. Filtering and sorting can reuse a card without re-decoding its art.
        var cache = new Dictionary<DefinitionCatalogueEntry, (Control Card, List<Bitmap> Images)>();
        void Release(DefinitionCatalogueEntry entry)
        {
            if (cache.Remove(entry, out var old)) foreach (var image in old.Images) image.Dispose();
        }
        releaseCatalogueCards = () => { foreach (var old in cache.Keys.ToArray()) Release(old); };

        void RenderTypes()
        {
            typeBar.Children.Clear();
            var show = CatalogueText("Show", 13, "#304C5D", true);
            show.Margin = new(3, 0, 5, 0);
            typeBar.Children.Add(show);
            foreach (var tile in tiles)
            {
                string label = families.Count == 1 && tiles.Length == 1 && route == "infra_" + families[0]
                    ? title : CatalogueTileLabel(tile);
                var button = CatalogueTypeButton(label, tile, !state.HiddenTiles.Contains(tile), () =>
                {
                    if (!state.HiddenTiles.Add(tile)) state.HiddenTiles.Remove(tile);
                    state.Page = 0;
                    RenderTypes();
                    RenderFilters();
                    RenderCards();
                    typeBar.Children.Single(c => c.Tag as string == tile).Focus();
                });
                button.Name = "CatalogueType_" + tile;
                button.Margin = new(2);
                typeBar.Children.Add(button);
            }
        }

        void RenderFilters()
        {
            var options = state.Options(entries, families);
            string[] order = ["Category", "Subcategory", "Lanes", "Access", "Surface", "Direction"];
            var ordered = order.Where(options.ContainsKey).Concat(options.Keys.Except(order.Append("Source")).Order()).Append("Source");
            filters.Children.Clear();
            chips.Children.Clear();
            foreach (string facet in ordered)
            {
                var dropdown = CatalogueMenuButton("Filter" + facet.Replace(" ", ""), facet, facet + " filter");
                dropdown.Margin = new(0, 0, 5, 3);
                var flyout = (MenuFlyout)dropdown.Flyout!;
                void Select(string value)
                {
                    state.ToggleValue(facet, value);
                    RenderFilters();
                    RenderCards();
                    filters.Children.FirstOrDefault(c => c.Name == dropdown.Name)?.Focus();
                }
                foreach (string value in options[facet])
                {
                    bool selected = state.Filters.TryGetValue(facet, out var values) && values.Contains(value);
                    var item = new MenuItem { Header = value, ToggleType = MenuItemToggleType.CheckBox, IsChecked = selected };
                    item.Click += (_, _) => Select(value);
                    flyout.Items.Add(item);
                    if (!selected) continue;
                    var chip = ActionButton(value + "  ×", () => Select(value));
                    chip.Margin = new(2);
                    chip.Padding = new(6, 2);
                    chip.FontSize = 12;
                    chip.MinHeight = 24;
                    chip.Background = Brush.Parse("#DFEAF0");
                    chip.Foreground = Brush.Parse("#294B5F");
                    chip.CornerRadius = new(4);
                    AutomationProperties.SetName(chip, "Remove " + facet + " filter " + value);
                    ToolTip.SetTip(chip, facet + " · " + value);
                    chips.Children.Add(chip);
                }
                filters.Children.Add(dropdown);
            }
            filters.Children.Add(showDisabled);
        }

        void RenderSort()
        {
            string direction = state.Sort == "Last edited" ? (state.Descending ? "Newest first" : "Oldest first")
                : state.Descending ? "Z–A" : "A–Z";
            sort.Content = "Sort by  " + state.Sort + " · " + direction + "  ▾";
            AutomationProperties.SetHelpText(sort, state.Sort + ", " + direction + ". Choose again to reverse.");
            var menu = (MenuFlyout)sort.Flyout!;
            menu.Items.Clear();
            foreach (string label in new[] { "Last edited", "Name", "Type" })
            {
                var item = new MenuItem { Header = label, ToggleType = MenuItemToggleType.Radio, IsChecked = state.Sort == label };
                item.Click += (_, _) => { state.SelectSort(label); RenderSort(); RenderCards(); };
                menu.Items.Add(item);
            }
        }

        var create = CatalogueCreateCard(() =>
        {
            if (!Active()) return;
            var available = families.Where(f => CatalogueTilesFor(f).Any(t => !state.HiddenTiles.Contains(t))).ToArray();
            _ = CreateCatalogueDefinition(root, available.Length == 0 ? families : available, route, () => Navigate(route));
        });

        void Enable(DefinitionCatalogueEntry entry, bool enabled)
        {
            if (!Active() || !entries.Contains(entry)) return;
            try
            {
                if (busy) throw new IOException("Wait for installation preparation to finish before changing definitions.");
                InfrastructureDefinitions.Save(root, entry.Definition, enabled);
                var updated = entry.Definition with
                {
                    Disabled = !enabled, Original = InfrastructureDefinitions.SetEnabled(entry.Definition.Original, enabled)
                };
                entries[entries.IndexOf(entry)] = DefinitionCatalogueEntry.From(entry.Family, updated);
                SetStatus(updated.Name + (enabled ? " enabled." : " disabled.") + " Saved for the next game launch.");
            }
            catch (Exception ex)
            {
                log.WriteException("Definition toggle failed", ex);
                // A conflicting writer may have changed more than the flag. Reload the catalogue before another edit.
                Navigate(route);
                SetStatus(ex.Message);
                return;
            }
            UpdateInfrastructureCount(entry.Family, entries.Where(e => e.Family == entry.Family).Select(e => e.Definition).ToArray());
            RenderCards();
            var updatedCard = cache.FirstOrDefault(pair => pair.Key.Definition.Path == entry.Definition.Path).Value.Card;
            if (updatedCard != null) updatedCard.GetVisualDescendants().OfType<ToggleSwitch>().FirstOrDefault()?.Focus();
            else showDisabled.Focus();
        }

        void RenderCards()
        {
            var results = state.Results(entries, root).ToList();
            const int size = InfrastructureDefinitions.PageSize;
            int pages = Math.Max(1, (results.Count + size - 1) / size);
            state.Page = Math.Clamp(state.Page, 0, pages - 1);
            var visible = results.Skip(state.Page * size).Take(size).ToHashSet();
            cards.Children.Clear();
            foreach (var old in cache.Keys.Where(entry => !visible.Contains(entry)).ToArray()) Release(old);
            cards.Children.Add(create);
            foreach (var entry in results.Skip(state.Page * size).Take(size))
            {
                if (!cache.TryGetValue(entry, out var cached))
                {
                    var images = new List<Bitmap>();
                    var card = CatalogueCard(entry, () =>
                    {
                        if (Active()) _ = EditInfrastructure(root, entry.Family, entry.Definition, returnRoute: route);
                    }, enabled => Enable(entry, enabled), images);
                    cache[entry] = cached = (card, images);
                }
                cards.Children.Add(cached.Card);
            }
            empty.IsVisible = results.Count == 0;
            empty.Text = entries.Count == 0 ? "This catalogue has no definitions yet." :
                tiles.All(state.HiddenTiles.Contains) ? "Select a definition type to see its cards." : "No definitions match these filters.";
            pager.Children.Clear();
            pager.IsVisible = pages > 1;
            if (pages > 1)
            {
                void ChangePage(int delta) { state.Page += delta; RenderCards(); create.BringIntoView(); }
                var previous = StyleLauncherAction(ActionButton("Previous", () => ChangePage(-1)));
                var next = StyleLauncherAction(ActionButton("Next", () => ChangePage(1)));
                previous.IsEnabled = state.Page > 0;
                next.IsEnabled = state.Page + 1 < pages;
                pager.Children.Add(previous);
                pager.Children.Add(CatalogueText($"Page {state.Page + 1} / {pages}", 13, "#42503E"));
                pager.Children.Add(next);
            }
        }
        search.TextChanged += (_, _) =>
        {
            if (!Active() || state.Search == (search.Text ?? "")) return;
            state.Search = search.Text ?? ""; state.Page = 0; RenderCards();
        };
        showDisabled.IsCheckedChanged += (_, _) =>
        {
            state.ShowDisabled = showDisabled.IsChecked == true; state.Page = 0; RenderCards();
        };
        RenderTypes();
        RenderFilters();
        RenderSort();
        RenderCards();
    }
}
