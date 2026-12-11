using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private void RailClassOverview()
    {
        leaveDefinitionEditor?.Invoke();
        leaveDefinitionEditor = null;
        definitionDirty = null;
        EditorFooter(false);
        page.Children.Clear();
        DisposeInfrastructureIcons();
        SetPageContentLayout(fullWidth: true);
        pageScroll.Offset = default;
        AddInfrastructureHeader();
        var frame = AddCatalogueFrame(out var body);
        string parent = currentPage == "create_content" ? "create_content" : "infrastructure";
        body.Children.Add(CatalogueHeading("Rail classes", () => Navigate(parent)));
        body.Children.Add(CatalogueText("Track dimensions, operating limits and vehicle compatibility apply to every railway using the class on the next game launch.", 14, "#546050"));

        var library = new RailClassLibrary(RuntimeRoot);
        IReadOnlyList<RailClassEntry> entries;
        try { entries = library.Load(); }
        catch (Exception ex) { body.Children.Add(Text("Rail classes could not be loaded: " + ex.Message)); return; }

        var key = (RuntimeRoot, "infra_rail_classes");
        if (!catalogueStates.TryGetValue(key, out var state))
        {
            catalogueStates[key] = state = new();
            state.SelectSort("Name");
        }
        var groups = entries.ToDictionary(entry => entry, entry => entry.VehicleGroup
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(RailGroupLabel).ToArray());
        var options = new Dictionary<string, string[]>
        {
            ["Vehicle group"] = groups.Values.SelectMany(values => values).Distinct().Order().ToArray(),
            ["Placement"] = entries.Select(entry => CoreFriendly(entry.PlacementMode)).Distinct().Order().ToArray()
        };
        foreach (var (facet, values) in options)
            if (state.Filters.TryGetValue(facet, out var selected))
            {
                selected.IntersectWith(values);
                if (selected.Count == 0) state.Filters.Remove(facet);
            }

        var chips = new WrapPanel();
        var search = AddCatalogueSearch(body, chips, state.Search, "Search rail classes");
        var filters = new WrapPanel();
        var sort = AddCatalogueToolbar(body, filters, "Sort rail classes");
        var error = CatalogueText("", 14, "#9C352A");
        error.Name = "RailClassError";
        error.IsVisible = false;
        body.Children.Add(error);
        var cards = CatalogueGrid();
        body.Children.Add(cards);
        var empty = CatalogueText("No rail classes match these filters.", 14, "#546050");
        body.Children.Add(empty);
        var pager = CataloguePager();
        body.Children.Add(pager);

        bool Active() => !lifetime.IsCancellationRequested && page.Children.Contains(frame) && leaveDefinitionEditor == null;
        void Report(string message) { error.Text = message; error.IsVisible = true; }
        bool Ready()
        {
            if (!Active()) return false;
            if (!busy && !savingDefinition) return true;
            Report("Wait for the current operation to finish.");
            return false;
        }
        async Task Edit(RailClassEntry entry)
        {
            if (!Ready()) return;
            try { await OpenRailClassEditor(library, library.Edit(entry)); }
            catch (Exception ex) { Report(ex.Message); }
        }
        async Task Create()
        {
            if (UiAudience.CurrentMode != LauncherMode.ContentCreator || !Ready()) return;
            try
            {
                var templates = entries.Select(entry => new ContentTemplate(entry.Id, entry.Name,
                    RailClassBadgePath(entry) ?? "")).ToArray();
                var choice = await new NewContentDialog("rail class", templates, loadIllustration: LoadRailClassIllustration)
                    { Icon = Icon }.ShowDialog<NewContentChoice?>(this);
                if (choice == null || UiAudience.CurrentMode != LauncherMode.ContentCreator || !Ready()) return;
                var draft = choice.TemplateId == null ? library.NewDraft() : library.CopyDraft(entries.Single(e => e.Id == choice.TemplateId));
                await OpenRailClassEditor(library, draft);
            }
            catch (Exception ex) { Report(ex.Message); }
        }

        var create = CatalogueCreateCard(() => _ = Create());
        create.Name = "AddRailClass";
        AutomationProperties.SetName(create, "Create new rail class");
        var list = new CatalogueCardList<RailClassEntry>(cards, create);
        releaseCatalogueCards = list.Release;

        void RenderCards()
        {
            var query = state.Search.Trim();
            var matches = entries.Where(entry =>
                (!state.Filters.TryGetValue("Vehicle group", out var vehicles) || vehicles.Overlaps(groups[entry])) &&
                (!state.Filters.TryGetValue("Placement", out var placement) || placement.Contains(CoreFriendly(entry.PlacementMode))) &&
                (entry.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) || entry.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                 CoreFriendly(entry.Id).Contains(query, StringComparison.CurrentCultureIgnoreCase)));
            var names = StringComparer.CurrentCultureIgnoreCase;
            var sorted = state.Sort == "Gauge"
                ? (state.Descending ? matches.OrderByDescending(e => e.Gauge) : matches.OrderBy(e => e.Gauge))
                : (state.Descending ? matches.OrderByDescending(e => e.Name, names) : matches.OrderBy(e => e.Name, names));
            var results = sorted.ThenBy(e => e.Name, names).ThenBy(e => e.Id, StringComparer.OrdinalIgnoreCase).ToList();
            const int size = InfrastructureDefinitions.PageSize;
            int pages = Math.Max(1, (results.Count + size - 1) / size);
            state.Page = Math.Clamp(state.Page, 0, pages - 1);
            list.Render(results.Skip(state.Page * size).Take(size), (entry, images) =>
                RailClassCard(entry, groups[entry], () => _ = Edit(entry), images));
            empty.IsVisible = results.Count == 0;
            UpdateCataloguePager(pager, cards, state, pages, RenderCards);
        }

        void Refresh()
        {
            CatalogueFilters(filters, chips, state, options, Refresh);
            RenderCards();
        }
        search.TextChanged += (_, _) =>
        {
            if (!Active() || state.Search == (search.Text ?? "")) return;
            state.Search = search.Text ?? "";
            state.Page = 0;
            RenderCards();
        };
        ConfigureCatalogueSort(sort, state, ["Name", "Gauge"], RenderCards);
        Refresh();
    }

    private static string RailGroupLabel(string token) => token.Equals("HSR", StringComparison.OrdinalIgnoreCase) ? "HSR" : CoreFriendly(token);

    private static Bitmap? LoadRailClassIllustration(string profileId)
    {
        string? filename = profileId.ToUpperInvariant() switch
        {
            "HSR" => "rail_class_high_speed.png",
            "MAGLEV" => "rail_class_maglev.png",
            "METRO" => "rail_class_metro.png",
            "MONORAIL" => "rail_class_monorail.png",
            "NARROW_GAUGE" => "rail_class_narrow_gauge.png",
            "CONVENTIONAL_CONCRETE" => "rail_class_standard_concrete.png",
            "CONVENTIONAL_WOOD" => "rail_class_standard_wood.png",
            _ => null
        };
        if (filename == null) return null;
        var uri = new Uri("avares://WorldOverhaul.Injector/assets/rail-class-cards/" + filename);
        if (!AssetLoader.Exists(uri)) return null;
        using var stream = AssetLoader.Open(uri);
        return Bitmap.DecodeToWidth(stream, 480, BitmapInterpolationMode.HighQuality);
    }

    private string? RailClassBadgePath(RailClassEntry entry)
    {
        string? file = entry.Settings.GetValueOrDefault("BADGE");
        if (string.IsNullOrWhiteSpace(file) || Path.GetFileName(file) != file ||
            !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return null;
        try { return Configuration.Within(RuntimeRoot, Path.Combine("vfx", "infrastructure", "icon_overlays", file)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException) { return null; }
    }

    private Control RailClassCard(RailClassEntry entry, string[] groups, Action edit, List<Bitmap> images, bool picking = false)
    {
        var body = new Grid { RowDefinitions = new("Auto,Auto,*,Auto") };
        body.Children.Add(CatalogueCardHeader(entry.Name, "rail", "Rail class", false, entry.Id));
        Image? picture;
        string caption;
        if (LoadRailClassIllustration(entry.Id) is { } illustration)
        {
            images.Add(illustration);
            picture = new Image { Source = illustration, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapInterpolationMode(picture, BitmapInterpolationMode.HighQuality);
            caption = CoreFriendly(entry.Id) + " rail class illustration";
        }
        else
        {
            picture = CatalogueImage(RailClassBadgePath(entry), false, images);
            caption = picture == null ? "Rail class" : entry.Name + " badge";
            picture ??= CatalogueTypeIcon("rail", "Rail class", 52, false) as Image;
        }
        var art = CatalogueArtworkFrame(picture, caption, false, single: true);
        art.Margin = new(9, 8, 9, 5);
        Grid.SetRow(art, 1);
        body.Children.Add(art);
        var facts = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        if (picking) {
            facts.Children.Add(CatalogueFacts([("ID", entry.Id)], false));
            if (RailClassMaximumTrackSpeed(entry) is {} speed)
                facts.Children.Add(CatalogueFacts([("Max. track speed", $"{speed:0.###} km/h")], false));
        }
        facts.Children.Add(CatalogueFacts([("Gauge", $"{entry.Gauge:0.###} m"), ("Track width", $"{entry.TrackWidth:0.###} m")], false));
        facts.Children.Add(CatalogueFacts([("Min. radius", $"{entry.MinimumRadius:0.###} m"), ("Max. slope", $"{entry.MaximumGrade:0.###}%")], false));
        facts.Children.Add(CatalogueFacts([("Vehicle group", string.Join(" · ", groups))], false));
        Grid.SetRow(facts, 2);
        body.Children.Add(facts);
        var button = picking ? EditorActionButton("Choose", edit) : CatalogueEditButton(entry.Name + " (" + entry.Id + ")", edit, "EditRailClass_" + entry.Id);
        if (picking) {
            button.Name = "ClassPick_" + entry.Id;
            AutomationProperties.SetName(button, "Choose " + entry.Name + " (" + entry.Id + ")");
        }
        button.HorizontalAlignment = HorizontalAlignment.Left;
        var footer = CatalogueCardFooter(button, false);
        Grid.SetRow(footer, 3);
        body.Children.Add(footer);
        return CatalogueCardFrame(body, entry.Name, entry, false);
    }
}
