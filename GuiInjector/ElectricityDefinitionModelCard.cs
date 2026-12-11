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
        Background = Brush.Parse("#FFFEF9"); BorderBrush = Brush.Parse("#B6B39F");
        BorderThickness = new(1); CornerRadius = new(5); Padding = new(8);
        Width = 320;
    }

    internal void Refresh(string era)
    {
        this.era = era;
        Child = null;
        DisposeImages(images);
        string id = draft.Get("ELECTRICITY_MODEL") ?? "";
        var model = ReadModelInfo(id);
        var change = CatalogueAppearanceTable.ActionButton("ChangeElectricityModel", model.IsUnderground ? "Change cable set" : "Change");
        if (model.IsUnderground) ToolTip.SetTip(change, "Choose the cable and its matching portal together.");
        change.HorizontalAlignment = HorizontalAlignment.Right;
        change.Click += async (_, _) => await Choose();
        Child = Describe(model, images, action: change);
    }

    private sealed record ModelSize(string Role, double? Height, double? Width, double? Length);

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
            foreach (string role in underground ? new[] { "cable", "portal" } : new[] { "pylon" })
            {
                var metadata = Property(Property(entry, "model_dimensions"), role);
                double? height = Number(metadata, "height_m"), width = Number(metadata, "width_m"), length = Number(metadata, "length_m");
                if ((height == null || width == null || length == null) && String(models, role) is { } model)
                {
                    try
                    {
                        var size = NmfDimensions.Read(Configuration.Within(found.Owner, model));
                        height ??= size.Height; width ??= size.Width; length ??= size.Length;
                    }
                    catch (Exception ex) when (Unavailable(ex)) { }
                }
                sizes.Add(new(role, height, width, length));
            }
            var primary = sizes[0]; // Underground filters describe the cable, with portal sizes shown separately.
            var wires = Property(entry, "wire_attachments");
            info = info with { Height = primary.Height, Width = primary.Width, Length = primary.Length, Sizes = sizes,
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

    Control Describe(ModelInfo info, List<Bitmap> owned, Button? action = null)
    {
        var details = new StackPanel { Spacing = 4 };
        var artwork = new Border { Width = action == null ? double.NaN : 72, Height = action == null ? 100 : 72, Padding = new(3), CornerRadius = new(3),
            Background = Brush.Parse("#F0EEE5"), Child = Text("No preview", 11) };
        var row = new Grid { RowDefinitions = new("Auto,Auto"), RowSpacing = 4 };
        row.Children.Add(artwork); row.Children.Add(details);
        if (action != null) {
            row.ColumnDefinitions = new("Auto,*"); row.ColumnSpacing = 8;
            Grid.SetRowSpan(artwork, 2);
            Grid.SetColumn(details, 1);
            Grid.SetColumn(action, 1); Grid.SetRow(action, 1); row.Children.Add(action);
        }
        else Grid.SetRow(details, 1);
        if (string.IsNullOrWhiteSpace(info.Id)) { details.Children.Add(Text("Choose an electricity model", 14, true)); return row; }
        details.Children.Add(Text(info.Name, 14, true));
        if (!string.IsNullOrWhiteSpace(info.Label)) details.Children.Add(Text(info.Label, 12));
        if (info.PreviewPath is { } preview)
        {
            try
            {
                var bitmap = MainWindow.CatalogueReadThumbnail(preview);
                owned.Add(bitmap); artwork.Child = new Image { Source = bitmap, Stretch = Stretch.Uniform };
            }
            catch (Exception ex) when (Unavailable(ex)) { }
        }
        foreach (var size in info.Sizes)
        {
            string label = info.IsUnderground ? CultureInfo.CurrentCulture.TextInfo.ToTitleCase(size.Role) + ": " : "";
            details.Children.Add(Text(label + "Height " + Metres(size.Height) + " · Width " + Metres(size.Width) + " · Length " + Metres(size.Length), 12));
        }
        if (info.Sizes.Count > 0 && !info.IsUnderground)
            details.Children.Add(Text(info.Wires.HasValue ? $"Wires per span  {info.Wires.Value}" : "Wire count unavailable", 12));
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
