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
        var change = CatalogueAppearanceTable.ActionButton("ChangeElectricityModel", "Change");
        change.HorizontalAlignment = HorizontalAlignment.Right;
        change.Click += async (_, _) => await Choose();
        Child = Describe(id, images, action: change);
    }

    Control Describe(string id, List<Bitmap> owned, IReadOnlyList<CatalogueFile>? files = null, Button? action = null)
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
        if (string.IsNullOrWhiteSpace(id)) { details.Children.Add(Text("Choose an electricity model", 14, true)); return row; }
        try
        {
            var found = DefinitionPreviewAssets.Find(runtimeRoot, "electricity", id, files);
            if (found == null) { details.Children.Add(Text(id, 14, true)); details.Children.Add(Text("Model unavailable", 12)); return row; }
            var root = found.Entry;
            var entry = root;
            var eras = Property(root, "era");
            if (eras.ValueKind == JsonValueKind.Object)
                entry = Property(eras, era).ValueKind == JsonValueKind.Object ? Property(eras, era) : Property(eras, "default");
            details.Children.Add(Text(String(root, "name") ?? id, 14, true));
            string? preview = String(entry, "preview") ?? String(root, "preview");
            if (!string.IsNullOrWhiteSpace(preview))
            {
                try
                {
                    var bitmap = MainWindow.CatalogueReadThumbnail(Configuration.Within(found.Owner, preview));
                    owned.Add(bitmap); artwork.Child = new Image { Source = bitmap, Stretch = Stretch.Uniform };
                }
                catch (Exception ex) when (Unavailable(ex)) { }
            }
            var models = Property(entry, "models");
            bool underground = String(root, "category") == "underground" || String(models, "cable") != null;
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
                string label = underground ? CultureInfo.CurrentCulture.TextInfo.ToTitleCase(role) + ": " : "";
                details.Children.Add(Text(label + "Height " + Metres(height) + " · Width " + Metres(width) + " · Length " + Metres(length), 12));
            }
            var wires = Property(entry, "wire_attachments");
            if (!underground)
                details.Children.Add(Text(wires.ValueKind == JsonValueKind.Array ? $"Wires per span  {wires.GetArrayLength()}" : "Wire count unavailable", 12));
        }
        catch (Exception ex) when (Unavailable(ex))
        {
            if (details.Children.Count == 0) details.Children.Add(Text(id, 14, true));
            details.Children.Add(Text("Model details unavailable: " + ex.Message, 12));
        }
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
