using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Globalization;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal sealed record LaneLightDialogResult(RoadLight? Light);

internal sealed class LaneLightDialog : Window
{
    private readonly RoadLayoutDraft layout;
    private readonly RoadLane lane;
    private readonly string runtime;
    private readonly Action<string?> preview;
    private readonly Action? catalogueChanged;
    private readonly RoadContentLibrary library;
    private readonly CoreEraRanges years;
    private readonly WrapPanel choices = new() { Name = "LaneLightChoices", Orientation = Orientation.Horizontal };
    private readonly Grid previews = new() { Name = "LaneLightPreviews", ColumnDefinitions = new("*,*,*"), ColumnSpacing = 10 };
    private readonly Grid placement = new() { Name = "LaneLightPlacement", ColumnDefinitions = new("Auto,*,Auto"), RowDefinitions = new("Auto,Auto"), ColumnSpacing = 8, RowSpacing = 5 };
    private readonly LaneLightPlacementStrip strip;
    private readonly NumericUpDown spacing = new() { Name = "LaneLightSpacing", Minimum = .01m, Maximum = 10000, ClipValueToMinMax = false, Increment = 1, Width = 82, FormatString = "0.##", ShowButtonSpinner = false };
    private readonly NumericUpDown startSpacing = new() { Name = "LaneLightStartSpacing", Minimum = 0, Maximum = 10000, ClipValueToMinMax = false, Increment = 1, Width = 82, FormatString = "0.##", ShowButtonSpinner = false };
    private readonly TextBlock error = new() { Name = "LaneLightError", Foreground = Brush.Parse("#963C30"), FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly Button edit, apply;
    private readonly List<(Button Button, double Fraction)> placementButtons = [];
    private readonly List<Bitmap> bitmaps = new();
    private IReadOnlyList<RoadContentEntry> entries = [];
    private RoadLight? candidate;
    private RoadLight? previous;
    private string position;
    private bool syncing, editing, closed;
    private bool spacingChanged;

    internal LaneLightDialog(RoadLayoutDraft layout, RoadLane lane, string runtime, Action<string?> preview, Action? catalogueChanged = null)
    {
        this.layout = layout; this.lane = lane; this.runtime = runtime; this.preview = preview; this.catalogueChanged = catalogueChanged;
        if (!layout.Lanes.Contains(lane)) throw new IOException("This lane no longer exists.");
        library = new(runtime); years = CoreEraRanges.Read(runtime);
        previous = layout.Lights.FirstOrDefault(l => ReferenceEquals(l.Lane, lane))?.Copy();
        candidate = previous?.Copy(); position = candidate?.Position ?? (layout.LaneCenter(lane) > 0 ? "RIGHT" : "LEFT");
        Name = "LaneLightsPicker"; Title = "Lights";
        Width = 1000; Height = 620; MinWidth = 850; MinHeight = 550; CanResize = true;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        Background = Brush.Parse("#F0E9D8"); Foreground = Brush.Parse("#252B26"); FontSize = 13;
        var root = new Grid { RowDefinitions = new("*,Auto,Auto"), Margin = new(16), RowSpacing = 10 };
        var body = new Grid { RowDefinitions = new("Auto,Auto,220,Auto"), RowSpacing = 10 };
        Content = root;
        root.Children.Add(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        body.Children.Add(new TextBlock { Text = "Lights", FontSize = 21, FontWeight = FontWeight.SemiBold });
        Grid.SetRow(choices, 1); body.Children.Add(choices);
        Grid.SetRow(previews, 2); body.Children.Add(previews);
        var positionHeader = new DockPanel { LastChildFill = true };
        var positions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var (label, fraction) in new[] { ("Left", -.5), ("Center", 0.0), ("Right", .5) })
        {
            var button = Button(label, "LaneLightPosition" + label, () => SetLanePosition(fraction));
            button.FontSize = 12; button.MinHeight = 28; button.Padding = new(8, 3);
            ToolTip.SetTip(button, fraction == 0 ? "Place the pole base at the centre of this lane."
                : fraction < 0 ? "Fit the pole base inside the left edge (top of this strip)."
                : "Fit the pole base inside the right edge (bottom of this strip).");
            placementButtons.Add((button, fraction)); positions.Children.Add(button);
        }
        DockPanel.SetDock(positions, Dock.Right); positionHeader.Children.Add(positions);
        positionHeader.Children.Add(Label("Position on lane")); Grid.SetColumn(positionHeader, 1); placement.Children.Add(positionHeader);
        strip = new(layout, lane); Grid.SetRow(strip, 1); Grid.SetColumn(strip, 1); placement.Children.Add(strip);
        Height = Math.Clamp(490 + strip.Height, MinHeight, 760);
        var arrows = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var up = Button("↑", "LaneLightMoveUp", () => Nudge(-.1));
        var down = Button("↓", "LaneLightMoveDown", () => Nudge(.1));
        ToolTip.SetTip(up, "Move the pole base upward across the lane by 0.1 m.");
        ToolTip.SetTip(down, "Move the pole base downward across the lane by 0.1 m.");
        arrows.Children.Add(up); arrows.Children.Add(down); Grid.SetRow(arrows, 1); placement.Children.Add(arrows);
        var spacingPanel = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        spacingPanel.Children.Add(Label("Spacing (m)")); spacingPanel.Children.Add(spacing);
        var startPanel = new StackPanel { Spacing = 5, Children = { Label("Start distance (m)"), startSpacing } };
        ToolTip.SetTip(startSpacing, "Absolute distance from the segment start to the first placement; 0 starts at the beginning.");
        var distances = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { spacingPanel, startPanel } };
        Grid.SetColumn(distances, 2); Grid.SetRow(distances, 1); placement.Children.Add(distances);
        Grid.SetRow(placement, 3); body.Children.Add(placement);
        Grid.SetRow(error, 1); root.Children.Add(error);
        var footer = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto"), ColumnSpacing = 8, Margin = new(0, 4, 0, 0) };
        edit = Button("✎  Edit this light", "EditLaneLight", async () => await EditAsync(), null); UiAudience.SetMinimumMode(edit, LauncherMode.ContentCreator); footer.Children.Add(edit);
        var notice = new TextBlock { Name = "LaneLightLivePreviewNotice", Text = "Changes will be visible on the preview right away", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new(10, 0) };
        Grid.SetColumn(notice, 1); footer.Children.Add(notice);
        var cancel = Button("Cancel", "CancelLaneLight", () => Close()); Grid.SetColumn(cancel, 2); footer.Children.Add(cancel);
        apply = Button("Apply", "ApplyLaneLight", Apply, "saveAction");
        Grid.SetColumn(apply, 3); footer.Children.Add(apply); Grid.SetRow(footer, 2); root.Children.Add(footer);
        spacing.ValueChanged += (_, _) => { if (!syncing) { spacingChanged = true; UpdateSpacing(); } };
        spacing.PropertyChanged += (_, args) =>
        {
            if (args.Property == NumericUpDown.TextProperty && !syncing && candidate != null)
                Error(ValidNumbers() ? null : "Enter positive spacing and a nonnegative start distance.");
        };
        startSpacing.ValueChanged += (_, _) => { if (!syncing && candidate != null) { if (ValidStartSpacing()) candidate.StartSpacingMeters = (double)decimal.Parse(startSpacing.Text!, NumberStyles.Number, CultureInfo.CurrentCulture); RequestPreview(); } };
        startSpacing.PropertyChanged += (_, args) => { if (args.Property == NumericUpDown.TextProperty && !syncing && candidate != null) Error(ValidNumbers() ? null : "Enter positive spacing and a nonnegative start distance."); };
        KeyDown += (_, args) => { if (args.Key == Key.Escape && !editing) { args.Handled = true; Close(); } };
        Closing += (_, args) => { if (editing) args.Cancel = true; };
        Closed += (_, _) => { closed = true; preview(null); DisposePreviews(); strip.Dispose(); };
        ReloadEntries(); SyncPlacement(); DrawChoices(); DrawPreviews(); UpdateEnabled();
        // Opening is read-only: the first temporary request is made only on an edit.
    }

    private static TextBlock Label(string text, Thickness margin = default) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = margin };
    private static Button Button(string text, string name, Action action, string? role = "secondaryAction")
    {
        var button = new Button { Name = name, Content = text, Padding = new(9, 5), MinHeight = 30, FontSize = 13,
            VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
            CornerRadius = new(3), Classes = { "editorAction" } };
        if (role != null) button.Classes.Add(role);
        button.Click += (_, _) => action(); return button;
    }
    private static void Selected(Button button, bool selected) => button.Classes.Set("selected", selected);
    private void ReloadEntries() => entries = library.Load(RoadContentKind.Lights);
    private void DrawChoices()
    {
        choices.Children.Clear();
        var none = Button("None", "LaneLightChoice_none", () => Choose(null)); none.Margin = new(0, 0, 6, 6); Selected(none, candidate == null); choices.Children.Add(none);
        foreach (var entry in entries)
        {
            var button = Button(entry.Name, "LaneLightChoice_" + entry.Id, () => Choose(entry)); button.Margin = new(0, 0, 6, 6); button.FontSize = 12;
            Selected(button, candidate?.CatalogueId == entry.Id); choices.Children.Add(button);
        }
        if (candidate != null && entries.All(e => e.Id != candidate.CatalogueId))
        {
            var current = Button("Current light", "LaneLightChoice_legacy", () => { }); current.Margin = new(0, 0, 6, 6); Selected(current, true); choices.Children.Add(current);
        }
        var create = Button("＋ Create new", "CreateLaneLightContent", async () => await EditAsync(true), "saveAction");
        UiAudience.SetMinimumMode(create, LauncherMode.ContentCreator);
        create.Margin = new(0, 0, 6, 6); choices.Children.Add(create);
    }
    private RoadContentEntry? Entry => candidate == null ? null : entries.FirstOrDefault(e => e.Id == candidate.CatalogueId);
    private void DrawPreviews()
    {
        previews.Children.Clear(); DisposePreviews();
        string[] eras = ["old", "mid", "late"];
        for (int i = 0; i < eras.Length; i++)
        {
            string era = eras[i]; var frame = new Grid();
            var card = new Border { Background = Brush.Parse("#FFFCF3"), BorderBrush = Brush.Parse("#CEC4AA"), BorderThickness = new(1), Padding = new(10), Child = frame };
            Grid.SetColumn(card, i); previews.Children.Add(card);
            var label = new TextBlock { Name = "LaneLightMissingPreview_" + era, Text = candidate == null ? "No light selected" : "Preview unavailable", Foreground = Brush.Parse("#746D5B"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            frame.Children.Add(label);
            try
            {
                if (Entry is { } entry)
                {
                    var data = entry.Data["era"] is JsonObject variants ? variants[era] as JsonObject : entry.Data;
                    if (data?["preview"] is JsonValue value && value.TryGetValue<string>(out var relative) && !string.IsNullOrWhiteSpace(relative))
                    {
                        string path = Configuration.Within(entry.Folder, relative);
                        if (File.Exists(path))
                        {
                            var bitmap = RoadLightDialog.LoadPreview(path); bitmaps.Add(bitmap);
                            frame.Children.Add(new Image { Name = "LaneLightPreview_" + era, Source = bitmap, Stretch = Stretch.Uniform, Margin = new(0, 0, 0, 34) }); label.IsVisible = false;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
            { ToolTip.SetTip(label, ex.Message); }
            var badge = new Border { Name = "LaneLightYearBadge_" + era, Background = Brush.Parse("#454C3C"), CornerRadius = new(3), Padding = new(8, 5), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Child = new TextBlock { Text = years.Badge(era), FontSize = 12, Foreground = Brushes.White } };
            if (years.Error != null) ToolTip.SetTip(badge, years.Error);
            frame.Children.Add(badge);
        }
    }
    private void DisposePreviews() { foreach (var bitmap in bitmaps) bitmap.Dispose(); bitmaps.Clear(); }
    private void SyncPlacement()
    {
        syncing = true;
        try
        {
            spacing.Value = (decimal)layout.LightSpacing(candidate ?? previous);
            spacing.Text = spacing.Value.Value.ToString(CultureInfo.CurrentCulture); startSpacing.Value = (decimal)((candidate ?? previous)?.StartSpacingMeters ?? 0); startSpacing.Text = startSpacing.Value.Value.ToString(CultureInfo.CurrentCulture);
            strip.SetLight(candidate, Entry);
            RefreshPlacementButtons();
        }
        finally { syncing = false; }
    }
    private void UpdateEnabled()
    {
        placement.IsEnabled = candidate != null && !editing;
        edit.IsEnabled = Entry != null && !editing;
        ToolTip.SetTip(edit, Entry == null ? "Select a catalogue light to edit." : "Choose whether to edit this light in the shared catalogue or make an independent copy.");
        choices.IsEnabled = !editing; apply.IsEnabled = !editing && !error.IsVisible;
    }
    private void Choose(RoadContentEntry? entry)
    {
        try
        {
            if (entry == null) { if (candidate != null) previous = candidate.Copy(); candidate = null; }
            else
            {
                var preset = layout.Catalogue.Lights.FirstOrDefault(p => p.Id == entry.Id) ?? throw new IOException("This light is unavailable in the current catalogue. Reopen the selector.");
                var basis = candidate ?? previous;
                // A right-side lane needs the opposite facing. Keep the same
                // initial pole base (0.3 m from the lane's left edge), since
                // RIGHT measures its offset from the opposite edge.
                double defaultOffset = position switch { "CENTER" => 0, "RIGHT" => lane.Width - .3, _ => .3 };
                candidate = layout.CreateLaneLight(lane, preset, position, basis?.Offset ?? defaultOffset, spacingChanged ? (double?)spacing.Value : basis?.Spacing, basis);
            }
            DrawChoices(); DrawPreviews(); SyncPlacement(); strip.SetLight(candidate, Entry, reloadAssets: true); RequestPreview();
        }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException) { Error(e.Message); }
    }
    private void Nudge(double amount)
    {
        if (candidate == null) return;
        // Keep the anchor: POSITION also determines the model's facing. Across
        // +X is screen-down, and RIGHT offsets run in the opposite direction.
        candidate.Offset = Math.Clamp(Math.Round(candidate.Offset + (position == "RIGHT" ? -amount : amount), 9), -1000, 1000);
        RequestPreview();
    }
    private void SetLanePosition(double fraction)
    {
        if (candidate == null) return;
        double across = strip.PresetAcross(fraction);
        // Presets only move the base; retain the current model-facing anchor.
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
        double across = candidate == null ? double.NaN : layout.LightCenter(candidate) - layout.LaneCenter(lane);
        foreach (var (button, fraction) in placementButtons)
            Selected(button, Math.Abs(across - strip.PresetAcross(fraction)) < .000001);
    }
    private void UpdateSpacing()
    {
        if (candidate == null) return;
        if (spacing.Value == null) { Error("Enter positive spacing and a nonnegative start distance."); return; }
        candidate.Spacing = (double)spacing.Value.Value;
        RequestPreview();
    }
    private void RequestPreview()
    {
        try { strip.SetLight(candidate, Entry); RefreshPlacementButtons(); preview(layout.PreviewLaneLight(lane, candidate)); Error(candidate != null && !ValidNumbers() ? "Enter positive spacing and a nonnegative start distance." : null); }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException) { Error(e.Message); }
        UpdateEnabled();
    }
    private void Error(string? message) { error.Text = message ?? ""; error.IsVisible = message != null; UpdateEnabled(); }
    private void Apply()
    {
        if (editing) return;
        // Revalidate without mutating the road. Only the caller commits a result.
        try
        {
            if (candidate != null)
            {
                if (!ValidNumbers()) throw new IOException("Enter positive spacing and a nonnegative start distance.");
                double distance = (double)decimal.Parse(spacing.Text!, NumberStyles.Number, CultureInfo.CurrentCulture);
                if (spacingChanged || distance != layout.LightSpacing(candidate)) candidate.Spacing = distance;
                candidate.StartSpacingMeters = (double)decimal.Parse(startSpacing.Text!, NumberStyles.Number, CultureInfo.CurrentCulture);
            }
            _ = layout.PreviewLaneLight(lane, candidate); Close(new LaneLightDialogResult(candidate?.Copy()));
        }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException) { Error(e.Message); }
    }
    private bool ValidNumbers() => decimal.TryParse(spacing.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value) && value >= spacing.Minimum && value <= spacing.Maximum && ValidStartSpacing();
    private bool ValidStartSpacing() => decimal.TryParse(startSpacing.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value) && value >= 0 && value <= startSpacing.Maximum;
    internal static bool IsNative(RoadContentEntry entry) => string.Equals(entry.Data["source"]?.GetValue<string>()?.Trim(), "Native", StringComparison.OrdinalIgnoreCase);
    private async Task EditAsync(bool create = false)
    {
        if (editing || !create && Entry == null) return;
        editing = true; UpdateEnabled();
        try
        {
            var draft = create
                ? await CatalogueItemDialogs.CreateDraftAsync(this, library, RoadContentKind.Lights, "light")
                : await CatalogueItemDialogs.EditDraftAsync(this, library, Entry!, "light");
            if (draft == null || closed) return;
            var editor = new RoadContentEditorDialog(library, draft, runtime);
            if (await editor.ShowDialog<bool>(this) && editor.SavedEntry is { } saved && !closed)
            {
                layout.Catalogue.ViewEra(layout.Catalogue.ViewingEra);
                ReloadEntries();
                var refreshed = entries.FirstOrDefault(e => e.Id == saved.Id) ?? throw new IOException("The saved light could not be reloaded.");
                Choose(refreshed); catalogueChanged?.Invoke();
            }
        }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException) { Error(e.Message); }
        finally { editing = false; UpdateEnabled(); }
    }
}
