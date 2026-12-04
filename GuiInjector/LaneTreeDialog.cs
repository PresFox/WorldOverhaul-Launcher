using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Globalization;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal sealed record LaneTreeDialogResult(LaneTreePlacement? Placement);

// The dialog owns a temporary placement. Only the caller applies its result to
// the road; nested catalogue saves are independent, explicit user operations.
internal sealed class LaneTreeDialog : Window
{
    private readonly RoadLayoutDraft layout;
    private readonly RoadLane lane;
    private readonly string runtime;
    private readonly Action<string?> preview;
    private readonly Action? catalogueSaved;
    private readonly TreeContentLibrary trees;
    private readonly RoadContentLibrary content;
    private readonly CoreEraRanges years;
    private readonly WrapPanel choices = new() { Name = "LaneTreeChoices", Orientation = Orientation.Horizontal };
    private readonly Grid treePage = new() { RowDefinitions = new("Auto,Auto"), RowSpacing = 10 };
    private readonly Grid holePage = new() { RowDefinitions = new("220,Auto"), RowSpacing = 10 };
    private readonly Grid panorama = new() { Height = 240, ClipToBounds = true };
    private readonly Image treeImage = new() { Name = "LaneTreePreview", Stretch = Stretch.Uniform };
    private readonly TextBlock missingTree = new() { Name = "LaneTreeMissingPreview", Text = "No tree selected", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brush.Parse("#746D5B") };
    private readonly TreeHeightGuide guide = new() { Name = "LaneTreeHeightGuide", IsHitTestVisible = false };
    private readonly Slider initialSize = new() { Name = "LaneTreeInitialSize", Minimum = 20, Maximum = 100, Value = 100, TickFrequency = 1, SmallChange = 1, LargeChange = 10, Height = 28 };
    private readonly CheckBox growth = new() { Name = "LaneTreeAllowGrowth", Content = "Allow growth", VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock height = new() { Name = "LaneTreeInitialHeight", FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Grid holePreviews = new() { Name = "LaneTreeHolePreviews", ColumnDefinitions = new("*,*,*"), ColumnSpacing = 10 };
    private readonly Grid placement = new() { Name = "LaneTreePlacement", ColumnDefinitions = new("Auto,*,Auto"), RowDefinitions = new("Auto,Auto"), ColumnSpacing = 8, RowSpacing = 5 };
    private readonly LaneTreePlacementStrip strip;
    private readonly NumericUpDown spacing = new() { Name = "LaneTreeSpacing", Minimum = .01m, Maximum = 10000, ClipValueToMinMax = false, Increment = 1, Width = 82, FormatString = "0.##", ShowButtonSpinner = false };
    private readonly NumericUpDown startSpacing = new() { Name = "LaneTreeStartSpacing", Minimum = 0, Maximum = 10000, ClipValueToMinMax = false, Increment = 1, Width = 82, FormatString = "0.##", ShowButtonSpinner = false };
    private readonly TextBlock stepLabel = new() { Name = "LaneTreeStep", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Foreground = Brush.Parse("#746D5B") };
    private readonly TextBlock error = new() { Name = "LaneTreeError", Foreground = Brush.Parse("#963C30"), FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly Button edit, back, next;
    private readonly List<(Button Button, double Fraction)> placementButtons = [];
    private readonly List<Bitmap> bitmaps = [];
    private IReadOnlyList<TreeContentFamily> families = [];
    private IReadOnlyList<RoadContentEntry> holes = [];
    private LaneTreePlacement? candidate, previous;
    private int step = 1;
    private bool syncing, editing, closed;
    internal int Step => step;

    internal LaneTreeDialog(RoadLayoutDraft layout, RoadLane lane, string runtime, Action<string?> preview, Action? catalogueSaved = null)
    {
        this.layout = layout; this.lane = lane; this.runtime = runtime; this.preview = preview; this.catalogueSaved = catalogueSaved;
        if (!layout.Lanes.Contains(lane)) throw new IOException("This lane no longer exists.");
        trees = new(runtime); content = new(runtime); years = CoreEraRanges.Read(runtime);
        candidate = layout.ReadLaneTree(lane)?.Copy(); previous = candidate?.Copy();
        Name = "LaneTreesPicker"; Title = "Trees"; Width = 1000; Height = 650; MinWidth = 850; MinHeight = 560; CanResize = true;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        Background = Brush.Parse("#F0E9D8"); Foreground = Brush.Parse("#252B26"); FontSize = 13;
        var root = new Grid { RowDefinitions = new("Auto,*,Auto,Auto"), Margin = new(16), RowSpacing = 10 }; Content = root;
        var heading = new Grid { ColumnDefinitions = new("*,Auto") };
        heading.Children.Add(new TextBlock { Text = "Trees", FontSize = 21, FontWeight = FontWeight.SemiBold }); Grid.SetColumn(stepLabel, 1); heading.Children.Add(stepLabel); root.Children.Add(heading);
        var body = new StackPanel { Spacing = 10 }; body.Children.Add(choices); body.Children.Add(treePage); body.Children.Add(holePage);
        var scroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1); root.Children.Add(scroll);
        panorama.Children.Add(missingTree); panorama.Children.Add(treeImage); panorama.Children.Add(guide);
        treePage.Children.Add(new Border { Background = Brush.Parse("#FBF7ED"), BorderBrush = Brush.Parse("#CEC4AA"), BorderThickness = new(1), Child = panorama });
        var sizePanel = new Grid { ColumnDefinitions = new("*,Auto"), RowDefinitions = new("Auto,Auto,Auto"), ColumnSpacing = 18, RowSpacing = 2 };
        var sizeHeader = new Grid { ColumnDefinitions = new("*,Auto") }; sizeHeader.Children.Add(Label("Initial size")); Grid.SetColumn(height, 1); sizeHeader.Children.Add(height); sizePanel.Children.Add(sizeHeader);
        Grid.SetRow(initialSize, 1); sizePanel.Children.Add(initialSize); Grid.SetRow(growth, 1); Grid.SetColumn(growth, 1); sizePanel.Children.Add(growth);
        var ends = new Grid { ColumnDefinitions = new("*,Auto") }; ends.Children.Add(new TextBlock { Text = "Young · 20%", FontSize = 12, Foreground = Brush.Parse("#746D5B") });
        var mature = new TextBlock { Text = "Mature", FontSize = 12, Foreground = Brush.Parse("#746D5B") }; Grid.SetColumn(mature, 1); ends.Children.Add(mature); Grid.SetRow(ends, 2); sizePanel.Children.Add(ends);
        Grid.SetRow(sizePanel, 1); treePage.Children.Add(sizePanel);
        holePage.Children.Add(holePreviews);
        var positionHeader = new DockPanel { LastChildFill = true };
        var positions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var (label, fraction) in new[] { ("Left", -.5), ("Center", 0.0), ("Right", .5) })
        {
            var button = Button(label, "LaneTreePosition" + label, () => SetLanePosition(fraction));
            button.FontSize = 12; button.MinHeight = 28; button.Padding = new(8, 3);
            ToolTip.SetTip(button, fraction == 0 ? "Place the tree at the centre of this lane."
                : fraction < 0 ? "Fit the tree base and tree hole inside the left edge (top of this strip)."
                : "Fit the tree base and tree hole inside the right edge (bottom of this strip).");
            placementButtons.Add((button, fraction)); positions.Children.Add(button);
        }
        DockPanel.SetDock(positions, Dock.Right); positionHeader.Children.Add(positions);
        positionHeader.Children.Add(Label("Position on lane")); Grid.SetColumn(positionHeader, 1); placement.Children.Add(positionHeader);
        strip = new(layout, lane); Grid.SetRow(strip, 1); Grid.SetColumn(strip, 1); placement.Children.Add(strip);
        var arrows = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var up = Button("↑", "LaneTreeMoveUp", () => Nudge(-.1)); var down = Button("↓", "LaneTreeMoveDown", () => Nudge(.1));
        ToolTip.SetTip(up, "Move the tree upward across the lane by 0.1 m."); ToolTip.SetTip(down, "Move the tree downward across the lane by 0.1 m.");
        arrows.Children.Add(up); arrows.Children.Add(down); Grid.SetRow(arrows, 1); placement.Children.Add(arrows);
        var spacingPanel = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center }; spacingPanel.Children.Add(Label("Spacing (m)")); spacingPanel.Children.Add(spacing);
        var startPanel = new StackPanel { Spacing = 5, Children = { Label("Start distance (m)"), startSpacing } };
        ToolTip.SetTip(startSpacing, "Absolute distance from the segment start to the first placement; 0 starts at the beginning.");
        var distances = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { spacingPanel, startPanel } };
        Grid.SetColumn(distances, 2); Grid.SetRow(distances, 1); placement.Children.Add(distances); Grid.SetRow(placement, 1); holePage.Children.Add(placement);
        Grid.SetRow(error, 2); root.Children.Add(error);
        var footer = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto,Auto"), ColumnSpacing = 8, Margin = new(0, 4, 0, 0) };
        edit = Button("✎  Edit this tree", "EditLaneTree", async () => await EditAsync(false), null); UiAudience.SetMinimumMode(edit, LauncherMode.ContentCreator); footer.Children.Add(edit);
        var notices = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(10, 0) };
        notices.Children.Add(new TextBlock { Name = "LaneTreeLivePreviewNotice", Text = "Changes will be visible on the preview right away", FontSize = 12, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
        notices.Children.Add(new TextBlock { Name = "LaneTreeMatureNotice", Text = "Road preview shows fully grown trees.", FontSize = 12, Foreground = Brush.Parse("#806434"), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
        Grid.SetColumn(notices, 1); footer.Children.Add(notices);
        var cancel = Button("Cancel", "CancelLaneTree", () => Close()); Grid.SetColumn(cancel, 2); footer.Children.Add(cancel);
        back = Button("← Back", "BackLaneTree", () => ShowStep(1)); Grid.SetColumn(back, 3); footer.Children.Add(back);
        next = Button("Next →", "NextLaneTree", () => { if (step == 1) ShowStep(2); else Apply(); });
        Grid.SetColumn(next, 4); footer.Children.Add(next); Grid.SetRow(footer, 3); root.Children.Add(footer);
        initialSize.PropertyChanged += (_, args) => { if (args.Property == Slider.ValueProperty && !syncing) ChangeSize(); };
        growth.IsCheckedChanged += (_, _) => { if (!syncing && candidate != null) { candidate.Growth = growth.IsChecked == true; RequestPreview(); } };
        spacing.ValueChanged += (_, _) => { if (!syncing && candidate != null) { if (spacing.Value.HasValue) candidate.Spacing = (double)spacing.Value.Value; RequestPreview(); } };
        startSpacing.ValueChanged += (_, _) => { if (!syncing && candidate != null) { if (ValidStartSpacing()) candidate.StartSpacingMeters = (double)decimal.Parse(startSpacing.Text!, NumberStyles.Number, CultureInfo.CurrentCulture); RequestPreview(); } };
        startSpacing.PropertyChanged += (_, args) => { if (args.Property == NumericUpDown.TextProperty && !syncing && candidate != null) Error(ValidSpacing() ? null : "Enter positive spacing and a nonnegative start distance."); };
        spacing.PropertyChanged += (_, args) => { if (args.Property == NumericUpDown.TextProperty && !syncing && candidate != null) Error(ValidSpacing() ? null : "Enter positive spacing and a nonnegative start distance."); };
        KeyDown += (_, args) => { if (args.Key == Key.Escape && !editing) { args.Handled = true; Close(); } };
        Closing += (_, args) => { if (editing) args.Cancel = true; };
        Closed += (_, _) => { closed = true; preview(null); DisposePreviews(); strip.Dispose(); };
        ReloadEntries(); SyncValues(); ShowStep(1);
    }

    private static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };
    private static Button Button(string text, string name, Action action, string? role = "secondaryAction")
    {
        var button = new Button { Name = name, Content = text, Padding = new(9, 5), MinHeight = 30, FontSize = 13,
            VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
            CornerRadius = new(3), Classes = { "editorAction" } };
        if (role != null) button.Classes.Add(role);
        button.Click += (_, _) => action(); return button;
    }
    private static void Selected(Button button, bool selected) => button.Classes.Set("selected", selected);
    private TreeContentEntry? Tree => candidate == null ? null : families.SelectMany(f => f.Variants).FirstOrDefault(e => e.InternalName == candidate.TreeType);
    private RoadContentEntry? Hole => candidate == null ? null : holes.FirstOrDefault(e => e.Id == candidate.HoleId);
    private void ReloadEntries() { families = trees.Families(); holes = content.Load(RoadContentKind.TreeHoles); }
    private void ShowStep(int value)
    {
        if (editing) return;
        step = value; stepLabel.Text = step == 1 ? "1 of 2 · Tree" : "2 of 2 · Tree hole & placement";
        treePage.IsVisible = step == 1; holePage.IsVisible = step == 2; back.IsVisible = step == 2;
        edit.Content = step == 1 ? "✎  Edit this tree" : "✎  Edit this tree hole"; next.Content = step == 1 ? "Next →" : "Apply";
        next.Classes.Set("secondaryAction", step == 1); next.Classes.Set("saveAction", step == 2);
        DrawChoices(); DrawPreviews(); UpdateEnabled();
    }
    private static string HoleName(RoadContentEntry entry) => entry.Id switch { "tree_hole_default_8" => "Tree hole", "tree_hole_native_5" => "Tree grate", "tree_hole_plain_6" => "Tree pit", _ => entry.Name };
    private void DrawChoices()
    {
        choices.Children.Clear();
        void Add(Button button) { button.Margin = new(0, 0, 6, 6); button.FontSize = 12; choices.Children.Add(button); }
        if (step == 1)
        {
            var none = Button("None", "LaneTreeChoice_none", () => ChooseTree(null)); Selected(none, candidate == null); Add(none);
            foreach (var family in families)
            {
                var entry = family.Variants.First();
                var button = Button(family.Name, "LaneTreeChoice_" + family.Key, () => ChooseTree(entry));
                Selected(button, candidate != null && family.Variants.Any(e => e.InternalName == candidate.TreeType)); Add(button);
            }
            if (candidate != null && Tree == null) { var current = Button("Current tree unavailable", "LaneTreeChoice_current", () => { }); Selected(current, true); Add(current); }
        }
        else
        {
            foreach (var hole in holes.OrderBy(e => e.Id == "tree_hole_default_8" ? 0 : e.Id == "tree_hole_native_5" ? 1 : e.Id == "tree_hole_plain_6" ? 2 : 3))
            {
                var button = Button(HoleName(hole), "LaneTreeHoleChoice_" + hole.Id, () => ChooseHole(hole)); Selected(button, candidate?.HoleId == hole.Id); button.IsEnabled = candidate != null; Add(button);
            }
            if (candidate != null && Hole == null) { var current = Button("Current tree hole unavailable", "LaneTreeHoleChoice_current", () => { }); Selected(current, true); Add(current); }
        }
        var create = Button("＋ Create new", "CreateLaneTreeContent", async () => await EditAsync(true), "saveAction"); UiAudience.SetMinimumMode(create, LauncherMode.ContentCreator); Add(create);
    }
    private void DrawPreviews()
    {
        treeImage.Source = null; guide.Source = null; holePreviews.Children.Clear(); DisposePreviews();
        missingTree.Text = candidate == null ? "No tree selected" : "Preview unavailable"; missingTree.IsVisible = true;
        if (step == 1)
        {
            if (Tree is { } tree) TryImage(tree.PreviewPath, bitmap => { treeImage.Source = bitmap; guide.Source = bitmap; missingTree.IsVisible = false; }, missingTree);
            UpdateHeightGuide(); return;
        }
        string[] eras = ["old", "mid", "late"];
        for (int i = 0; i < eras.Length; i++)
        {
            string era = eras[i]; var frame = new Grid(); var card = new Border { Background = Brush.Parse("#FFFCF3"), BorderBrush = Brush.Parse("#CEC4AA"), BorderThickness = new(1), Padding = new(10), Child = frame };
            Grid.SetColumn(card, i); holePreviews.Children.Add(card);
            var label = new TextBlock { Name = "LaneTreeHoleMissingPreview_" + era, Text = candidate == null ? "No tree selected" : "Preview unavailable", Foreground = Brush.Parse("#746D5B"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; frame.Children.Add(label);
            if (Hole is { } hole)
            {
                try
                {
                    JsonObject? data = hole.Data["era"] is JsonObject variants ? variants[era] as JsonObject ?? variants["default"] as JsonObject : hole.Data;
                    if (data?["preview"] is JsonValue value && value.TryGetValue<string>(out var relative) && !string.IsNullOrWhiteSpace(relative))
                        TryImage(Configuration.Within(hole.Folder, relative), bitmap => { frame.Children.Add(new Image { Name = "LaneTreeHolePreview_" + era, Source = bitmap, Stretch = Stretch.Uniform, Margin = new(0, 0, 0, 34) }); label.IsVisible = false; }, label);
                }
                catch (Exception ex) when (Expected(ex)) { ToolTip.SetTip(label, ex.Message); }
            }
            var badge = new Border { Name = "LaneTreeYearBadge_" + era, Background = Brush.Parse("#454C3C"), CornerRadius = new(3), Padding = new(8, 5), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Child = new TextBlock { Text = years.Badge(era), FontSize = 12, Foreground = Brushes.White } };
            if (years.Error != null) ToolTip.SetTip(badge, years.Error); frame.Children.Add(badge);
        }
        strip.SetTree(candidate, Tree, Hole);
    }
    private void TryImage(string path, Action<Bitmap> loaded, Control placeholder)
    {
        try { if (File.Exists(path)) { var bitmap = RoadLightDialog.LoadPreview(path); bitmaps.Add(bitmap); loaded(bitmap); } }
        catch (Exception ex) when (Expected(ex)) { ToolTip.SetTip(placeholder, ex.Message); }
    }
    private void DisposePreviews() { foreach (var bitmap in bitmaps) bitmap.Dispose(); bitmaps.Clear(); }
    private static bool Expected(Exception ex) => ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException or UnauthorizedAccessException;
    private void SyncValues()
    {
        syncing = true;
        try { initialSize.Value = (candidate ?? previous)?.InitialScale * 100 ?? 100; growth.IsChecked = candidate?.Growth ?? false; spacing.Value = (decimal)((candidate ?? previous)?.Spacing ?? 30); spacing.Text = spacing.Value.Value.ToString(CultureInfo.CurrentCulture); startSpacing.Value = (decimal)((candidate ?? previous)?.StartSpacingMeters ?? 0); startSpacing.Text = startSpacing.Value.Value.ToString(CultureInfo.CurrentCulture); }
        finally { syncing = false; }
        UpdateHeightGuide(); strip.SetTree(candidate, Tree, Hole); RefreshPlacementButtons();
    }
    private void UpdateHeightGuide()
    {
        double? metres = Tree is { MatureHeight: > 0 } tree && candidate != null ? tree.MatureHeight * candidate.InitialScale : null;
        height.Text = metres is { } value ? value.ToString("0.0", CultureInfo.CurrentCulture) + " m" : "Height unavailable";
        guide.Fraction = candidate?.InitialScale ?? 1; guide.HeightMetres = metres; guide.IsVisible = candidate != null && candidate.InitialScale < 1 && metres != null; guide.InvalidateVisual();
        ToolTip.SetTip(guide, "Approximate initial height against the mature tree. This guide does not depict a young tree's shape.");
    }
    private void UpdateEnabled()
    {
        initialSize.IsEnabled = growth.IsEnabled = candidate != null && !editing; placement.IsEnabled = candidate != null && !editing;
        edit.IsEnabled = !editing && (step == 1 ? Tree != null : Hole != null);
        ToolTip.SetTip(edit, step == 1 ? "Edit this shared tree or create an independent copy." : "Edit this shared tree hole or create an independent copy.");
        choices.IsEnabled = back.IsEnabled = !editing; next.IsEnabled = !editing && !error.IsVisible;
    }
    private void ChooseTree(TreeContentEntry? entry)
    {
        try
        {
            if (entry == null) { if (candidate != null) previous = candidate.Copy(); candidate = null; }
            else candidate = layout.CreateLaneTree(lane, entry.InternalName, candidate ?? previous);
            SyncValues(); DrawChoices(); DrawPreviews(); RequestPreview();
        }
        catch (Exception ex) when (Expected(ex)) { Error(ex.Message); }
    }
    private void ChooseHole(RoadContentEntry hole)
    {
        if (candidate == null) return;
        candidate.HoleId = hole.Id; DrawChoices(); DrawPreviews(); RequestPreview();
    }
    private void ChangeSize()
    {
        if (candidate == null) return;
        bool wasMature = candidate.Size == 1;
        candidate.InitialScale = initialSize.Value / 100;
        if (candidate.Size == 1) candidate.Growth = false;
        else if (wasMature) candidate.Growth = true;
        syncing = true; growth.IsChecked = candidate.Growth; syncing = false;
        UpdateHeightGuide(); RequestPreview();
    }
    private void Nudge(double amount)
    {
        if (candidate == null) return;
        candidate.Offset = Math.Clamp(Math.Round(candidate.Offset + (candidate.Position == "RIGHT" ? -amount : amount), 9), -1000, 1000); RequestPreview();
    }
    private void RequestPreview()
    {
        try { strip.SetTree(candidate, Tree, Hole); RefreshPlacementButtons(); preview(layout.PreviewLaneTree(lane, candidate)); Error(candidate != null && !ValidSpacing() ? "Enter positive spacing and a nonnegative start distance." : null); }
        catch (Exception ex) when (Expected(ex)) { Error(ex.Message); }
        UpdateEnabled();
    }
    private void SetLanePosition(double fraction)
    {
        if (candidate == null) return;
        double across = strip.PresetAcross(fraction);
        // Move only the offset, retaining the existing placement anchor.
        candidate.Offset = candidate.Position switch
        {
            "LEFT" => across + lane.Width / 2,
            "RIGHT" => lane.Width / 2 - across,
            _ => across
        };
        RequestPreview();
    }
    private void RefreshPlacementButtons()
    {
        double across = candidate == null ? double.NaN : strip.MarkerAcross - layout.LaneCenter(lane);
        foreach (var (button, fraction) in placementButtons)
            Selected(button, Math.Abs(across - strip.PresetAcross(fraction)) < .000001);
    }
    private void Error(string? message) { error.Text = message ?? ""; error.IsVisible = message != null; UpdateEnabled(); }
    private bool ValidStartSpacing() => decimal.TryParse(startSpacing.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value) && value >= 0 && value <= startSpacing.Maximum;
    private bool ValidSpacing() => decimal.TryParse(spacing.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value) && value >= spacing.Minimum && value <= spacing.Maximum && ValidStartSpacing();
    private void Apply()
    {
        if (editing) return;
        try
        {
            if (candidate != null) { if (!ValidSpacing()) throw new IOException("Enter positive spacing and a nonnegative start distance."); candidate.Spacing = (double)decimal.Parse(spacing.Text!, NumberStyles.Number, CultureInfo.CurrentCulture); candidate.StartSpacingMeters = (double)decimal.Parse(startSpacing.Text!, NumberStyles.Number, CultureInfo.CurrentCulture); }
            _ = layout.PreviewLaneTree(lane, candidate); Close(new LaneTreeDialogResult(candidate?.Copy()));
        }
        catch (Exception ex) when (Expected(ex)) { Error(ex.Message); }
    }
    private async Task EditAsync(bool create)
    {
        if (editing || (!create && (step == 1 ? Tree == null : Hole == null))) return;
        editing = true; UpdateEnabled();
        try
        {
            if (step == 1)
            {
                TreeContentDraft draft;
                if(create) {
                    var entries=trees.Load();
                    var templates=entries.Select(entry=>new ContentTemplate(entry.Reference,entry.Name,entry.PreviewPath,
                        DefinitionDirectory:entry.Folder,TopPreviewPath:entry.TopPreviewPath)).ToArray();
                    var chooser=new NewContentDialog("tree",templates){Icon=Icon};
                    if(await chooser.ShowDialog<NewContentChoice?>(this) is not {} choice)return;
                    draft=choice.TemplateId is {} id?trees.CopyDraft(entries.Single(entry=>entry.Reference==id)):trees.NewDraft();
                } else {
                    var choice=await CatalogueItemDialogs.ChooseEditAsync(this,"tree");
                    if(choice==CatalogueEditChoice.Cancel)return;
                    draft=choice==CatalogueEditChoice.Copy?trees.CopyDraft(Tree!):trees.EditShared(Tree!);
                }
                var host = new Window { Name = "TreeCatalogueEditorDialog", Title = draft.IsNew ? "Create tree" : "Edit tree", Width = 850, Height = 760, MinWidth = 700, MinHeight = 550, Background = Background, Foreground = Foreground, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
                TreeContentEntry? saved = null;
                using var editor = new TreeContentEditor(trees, draft, entry => { saved = entry; host.Close(true); }, () => host.Close(false), () => ConfirmSharedAsync(host), owner:this);
                host.Content = editor;
                host.KeyDown += (_, args) => { if (args.Key == Key.Escape) { args.Handled = true; host.Close(false); } };
                await host.ShowDialog<bool>(this);
                if (saved != null && !closed) { ReloadEntries(); ChooseTree(trees.Resolve(saved.InternalName) ?? throw new IOException("The saved tree could not be reloaded.")); strip.SetTree(candidate, Tree, Hole, reloadAssets: true); catalogueSaved?.Invoke(); }
            }
            else
            {
                var draft = create
                    ? await CatalogueItemDialogs.CreateDraftAsync(this,content,RoadContentKind.TreeHoles,"tree hole")
                    : await CatalogueItemDialogs.EditDraftAsync(this,content,Hole!,"tree hole");
                if(draft==null)return;
                var editor = new RoadContentEditorDialog(content, draft, runtime);
                if (await editor.ShowDialog<bool>(this) && editor.SavedEntry is { } saved && !closed)
                {
                    layout.Catalogue.ViewEra(layout.Catalogue.ViewingEra); ReloadEntries();
                    var refreshed = holes.FirstOrDefault(e => e.Id == saved.Id) ?? throw new IOException("The saved tree hole could not be reloaded.");
                    ChooseHole(refreshed); strip.SetTree(candidate, Tree, Hole, reloadAssets: true); catalogueSaved?.Invoke();
                }
            }
        }
        catch (Exception ex) when (Expected(ex)) { Error(ex.Message); }
        finally { editing = false; DrawChoices(); UpdateEnabled(); }
    }
    private static async Task<bool> ConfirmSharedAsync(Window owner)
    {
        var window = new Window { Title = "Save shared tree", Width = 450, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var body = new StackPanel { Spacing = 14, Margin = new(20) };
        body.Children.Add(new TextBlock { Text = "Saving this tree will also update all definitions that use it. Continue?", TextWrapping = TextWrapping.Wrap });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        actions.Children.Add(Button("Cancel", "CancelSharedTree", () => window.Close(false))); actions.Children.Add(Button("Save everywhere", "ConfirmSharedTree", () => window.Close(true))); body.Children.Add(actions); window.Content = body;
        return await window.ShowDialog<bool>(owner);
    }
}

// Authored panoramas include a caption/footer below the trunk bases. Keep the
// approved guide aligned to that image region, not to letterboxing in the panel.
internal sealed class TreeHeightGuide : Control
{
    internal Bitmap? Source;
    internal double Fraction = 1;
    internal double? HeightMetres;
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Source == null || Fraction >= 1 || HeightMetres == null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        double scale = Math.Min(Bounds.Width / Source.Size.Width, Bounds.Height / Source.Size.Height);
        double width = Source.Size.Width * scale, height = Source.Size.Height * scale;
        double x = (Bounds.Width - width) / 2, y = (Bounds.Height - height) / 2;
        double cut = (.86 - (.86 - .07) * Fraction) * height;
        context.FillRectangle(Brush.Parse("#B8EFECE2"), new Rect(x, y, width, cut));
        context.DrawLine(new Pen(Brush.Parse("#14A3AE"), 2), new Point(x, y + cut), new Point(x + width, y + cut));
        var text = new FormattedText("Initial height · ≈ " + HeightMetres.Value.ToString("0.0", CultureInfo.CurrentCulture) + " m", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.White);
        var badge = new Rect(x + width - text.Width - 16, y + cut + 4, text.Width + 12, text.Height + 6);
        context.FillRectangle(Brush.Parse("#D9295657"), badge, 3); context.DrawText(text, new Point(badge.X + 6, badge.Y + 3));
    }
}
