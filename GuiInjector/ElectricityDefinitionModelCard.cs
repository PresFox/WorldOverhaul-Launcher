using System.Globalization;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

internal sealed partial class ElectricityDefinitionModelCard : Border, IDisposable
{
    readonly Window owner;
    readonly string runtimeRoot;
    readonly DefinitionDraft draft;
    readonly Action<string> selectModel;
    readonly List<Bitmap> images = new();
    string era = "default";
    bool choosing;

    internal ElectricityDefinitionModelCard(Window owner, string runtimeRoot, DefinitionDraft draft, Action<string> selectModel)
    {
        this.owner = owner; this.runtimeRoot = runtimeRoot; this.draft = draft; this.selectModel = selectModel;
        Name = "ElectricityDefinitionModelCard";
    }

    internal void Refresh(string era)
    {
        this.era = era;
        Child = null;
        DisposeImages(images);
        string id = draft.Get("ELECTRICITY_MODEL") ?? "";
        var model = ReadModelInfo(id);
        var change = CatalogueAppearanceTable.ActionButton("ChangeElectricityModel", "Change model");
        if (model.IsUnderground) ToolTip.SetTip(change, "Choose the cable and its matching portal together.");
        change.HorizontalAlignment = HorizontalAlignment.Right;
        change.Click += async (_, _) => await Choose();
        Child = SelectedModelRow(model, change);
    }

    private sealed record ModelSize(string Role, string FileName, double? Height, double? Width, double? Length);

    private sealed record ModelInfo(string Id, string Name, string Source, double? Height, double? Width,
        double? Length, int? Wires, bool IsUnderground)
    {
        public string Label { get; init; } = "";
        public string? PreviewPath { get; init; }
        public string? Error { get; init; }
        public IReadOnlyList<ModelSize> Sizes { get; init; } = [];
    }

    ModelInfo ReadModelInfo(string id, IReadOnlyList<CatalogueFile>? files = null)
    {
        var info = new ModelInfo(id, id, "", null, null, null, null, false);
        if (string.IsNullOrWhiteSpace(id)) return info;
        try
        {
            var found = DefinitionPreviewAssets.Find(runtimeRoot, "electricity", id, files);
            if (found == null) return info with { Error = "Model unavailable" };
            var root = found.Entry;
            var entry = root;
            var eras = Property(root, "era");
            if (eras.ValueKind == JsonValueKind.Object)
                entry = Property(eras, era).ValueKind == JsonValueKind.Object ? Property(eras, era) : Property(eras, "default");
            string source = String(root, "source") ?? "";
            if (source.Equals("native", StringComparison.OrdinalIgnoreCase)) source = "Native";
            var catalogueId = Property(root, "id");
            string labelId = catalogueId.ValueKind is JsonValueKind.Number or JsonValueKind.String ? catalogueId.ToString() : id;
            var models = Property(entry, "models");
            bool underground = String(root, "category") == "underground" || String(models, "cable") != null;
            info = info with { Name = String(root, "name") ?? id, Source = source, IsUnderground = underground,
                Label = "Model " + labelId + (string.IsNullOrWhiteSpace(source) ? "" : " · " + source) };
            var sizes = new List<ModelSize>();
            if (models.ValueKind == JsonValueKind.Object)
            {
                foreach (var part in models.EnumerateObject())
                {
                    string? path = part.Value.ValueKind == JsonValueKind.String ? part.Value.GetString() : null;
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    string role = part.Name;
                    var metadata = Property(Property(entry, "model_dimensions"), role);
                    double? height = Number(metadata, "height_m"), width = Number(metadata, "width_m"), length = Number(metadata, "length_m");
                    if (height == null || width == null || length == null)
                    {
                        try
                        {
                            var size = NmfDimensions.Read(Configuration.Within(found.Owner, path));
                            height ??= size.Height; width ??= size.Width; length ??= size.Length;
                        }
                        catch (Exception ex) when (Unavailable(ex)) { }
                    }
                    sizes.Add(new(role, Path.GetFileName(path), height, width, length));
                }
            }
            var primary = sizes.Find(size => size.Role == (underground ? "cable" : "pylon"));
            var wires = Property(entry, "wire_attachments");
            info = info with { Height = primary?.Height, Width = primary?.Width, Length = primary?.Length, Sizes = sizes,
                Wires = !underground && wires.ValueKind == JsonValueKind.Array ? wires.GetArrayLength() : null };
            string? preview = String(entry, "preview") ?? String(root, "preview");
            if (!string.IsNullOrWhiteSpace(preview))
            {
                try { info = info with { PreviewPath = Configuration.Within(found.Owner, preview) }; }
                catch (Exception ex) when (Unavailable(ex)) { }
            }
            return info;
        }
        catch (Exception ex) when (Unavailable(ex)) { return info with { Error = "Model details unavailable: " + ex.Message }; }
    }

    Control SelectedModelRow(ModelInfo info, Button action)
    {
        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        var parts = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var identity = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new(0, 2, 10, 2) };
        identity.Children.Add(Artwork(info, images, 44, 44));
        var title = new StackPanel { MaxWidth = 188, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(Text(string.IsNullOrWhiteSpace(info.Id) ? "Choose an electricity model" : info.Name, 13, true));
        if (info.Label.Length > 0) title.Children.Add(Text(info.Label, 11));
        if (info.Error != null) title.Children.Add(Text(info.Error, 11));
        identity.Children.Add(title);
        parts.Children.Add(identity);
        foreach (var size in info.Sizes)
        {
            var details = new StackPanel { Spacing = 1 };
            string role = DefinitionDraft.Label(size.Role);
            details.Children.Add(Text(role + " · " + size.FileName, 12, true));
            details.Children.Add(Text($"H {Metres(size.Height)} · W {Metres(size.Width)} · L {Metres(size.Length)}", 11));
            if (size.Role == "pylon") details.Children.Add(Text(WireCount(info), 11));
            var block = new Border { Background = Brush.Parse("#FFFEF9"), BorderBrush = Brush.Parse("#B6B39F"),
                BorderThickness = new(1), CornerRadius = new(4), Padding = new(8, 3), Margin = new(0, 2, 6, 2),
                VerticalAlignment = VerticalAlignment.Center, Child = details };
            ToolTip.SetTip(block, Dimensions(size));
            parts.Children.Add(block);
        }
        row.Children.Add(parts);
        action.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(action, 1);
        row.Children.Add(action);
        return row;
    }

    static Border Artwork(ModelInfo info, List<Bitmap> owned, double width, double height)
    {
        var artwork = new Border { Width = width, Height = height, Padding = new(3), CornerRadius = new(3),
            Background = Brush.Parse("#F0EEE5"), Child = Text("No preview", 11) };
        if (info.PreviewPath is { } preview)
        {
            try
            {
                var bitmap = MainWindow.CatalogueReadThumbnail(preview);
                owned.Add(bitmap); artwork.Child = new Image { Source = bitmap, Stretch = Stretch.Uniform };
            }
            catch (Exception ex) when (Unavailable(ex)) { }
        }
        return artwork;
    }

    static string Dimensions(ModelSize size) =>
        $"Height {Metres(size.Height)} · Width {Metres(size.Width)} · Length {Metres(size.Length)}";
    static string WireCount(ModelInfo info) => info.Wires.HasValue ? $"Wires per span  {info.Wires.Value}" : "Wire count unavailable";

    static Control Describe(ModelInfo info, List<Bitmap> owned)
    {
        var details = new StackPanel { Spacing = 4 };
        var row = new Grid { RowDefinitions = new("Auto,Auto"), RowSpacing = 4 };
        row.Children.Add(Artwork(info, owned, double.NaN, 100));
        Grid.SetRow(details, 1);
        row.Children.Add(details);
        if (string.IsNullOrWhiteSpace(info.Id)) { details.Children.Add(Text("Choose an electricity model", 14, true)); return row; }
        details.Children.Add(Text(info.Name, 14, true));
        if (!string.IsNullOrWhiteSpace(info.Label)) details.Children.Add(Text(info.Label, 12));
        foreach (var size in info.Sizes)
        {
            string label = info.IsUnderground ? CultureInfo.CurrentCulture.TextInfo.ToTitleCase(size.Role) + ": " : "";
            details.Children.Add(Text(label + Dimensions(size), 12));
        }
        if (info.Sizes.Count > 0 && !info.IsUnderground)
            details.Children.Add(Text(WireCount(info), 12));
        if (info.Error != null) details.Children.Add(Text(info.Error, 12));
        return row;
    }

    static TextBlock Text(string text, double size, bool bold = false) => new() { Text = text, FontSize = size,
        Foreground = Brush.Parse("#293529"), FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    static JsonElement Property(JsonElement entry, string key) => entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(key, out var value) ? value : default;
    static string? String(JsonElement entry, string key) => Property(entry, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
    static double? Number(JsonElement entry, string key) => Property(entry, key) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out var number) && double.IsFinite(number) && number >= 0 ? number : null;
    static string Metres(double? value) => value.HasValue ? value.Value.ToString("0.###", CultureInfo.CurrentCulture) + " m" : "—";
    static bool Unavailable(Exception ex) => ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException or JsonException or OverflowException;
    static void DisposeImages(List<Bitmap> owned) { foreach (var bitmap in owned) bitmap.Dispose(); owned.Clear(); }
    public void Dispose() { Child = null; DisposeImages(images); }
}
