using System.Globalization;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

// Read-only asset summary. Changes stay in the definition editor's existing class/import controls.
internal sealed class RailDefinitionModelCards : Border, IDisposable
{
    readonly string runtimeRoot;
    readonly DefinitionDraft draft;
    readonly Action editLocalAssets;
    readonly List<Bitmap> images = new();
    readonly Dictionary<string, (double Width, double Height, double Length)> dimensions = new();
    string? shownSignature;
    bool disposed;

    internal RailDefinitionModelCards(string runtimeRoot, DefinitionDraft draft, Action editLocalAssets)
    {
        this.runtimeRoot = runtimeRoot; this.draft = draft;
        this.editLocalAssets = editLocalAssets;
        Name = "RailDefinitionModelCards";
    }

    internal void Refresh(string era)
    {
        if (disposed) return;
        string signature = Signature(era);
        if (signature == shownSignature) return;
        shownSignature = signature;
        Child = null; ReleaseImages();
        var body = new StackPanel { Spacing = 5 };
        var header = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        string classId = draft.Get("RAIL_CLASS") ?? "";
        RailClassEntry? profile = null;
        string? issue = null;
        try { profile = new RailClassLibrary(runtimeRoot).Load().FirstOrDefault(p => p.Id.Equals(classId, StringComparison.OrdinalIgnoreCase)); }
        catch (Exception ex) when (Unavailable(ex)) { issue = ex.Message; }
        header.Children.Add(Text(profile == null ? (classId.Length == 0 ? "Choose a rail class" : "Rail class unavailable: " + classId) :
            profile.Name + " · " + profile.Gauge.ToString("0.###", CultureInfo.CurrentCulture) + " m gauge", 13, true));
        var local = CatalogueAppearanceTable.ActionButton("EditDefinitionRailAssets", "Change model", editLocalAssets);
        ToolTip.SetTip(local, "Open definition-local model import and material controls.");
        Grid.SetColumn(local, 1); header.Children.Add(local); body.Children.Add(header);
        if (issue != null) body.Children.Add(Text(issue, 11));
        var cards = new WrapPanel { Name = "RailDefinitionAssetCards" };
        if (profile != null)
        {
            var inherited = new WrapPanel();
            var inheritedDetail = new Expander { Name = "InheritedRailAssets", Header = "Inherited track assets · " + era,
                HorizontalAlignment = HorizontalAlignment.Stretch, IsExpanded = false };
            bool loaded = false;
            inheritedDetail.PropertyChanged += (_, e) =>
            {
              if (e.Property != Expander.IsExpandedProperty || !inheritedDetail.IsExpanded || loaded) return;
              loaded = true;
            foreach (var (key, catalogue) in new[] {
                ("BALLAST_MATERIAL", "ballast"), ("RAIL_MATERIAL", "rail_materials"),
                ("SLEEPER_MODEL", "sleeper_models"), ("SLEEPER_MATERIAL", "sleeper_materials"),
                ("CATANARY_SET", "rail_catenary"), ("WIRE_MATERIAL", "rail_wires"), ("SIGNAL_MODEL", "rail_signals") })
            {
                if (!profile.Settings.TryGetValue(key, out string? reference) || string.IsNullOrWhiteSpace(reference)) continue;
                // Keep the class asset visible and identify definition-local replacements explicitly.
                string provenance = LocalOverrides(key) ? "Rail class · local override below" : "Inherited from rail class";
                inherited.Children.Add(CatalogueCard(key, catalogue, reference, provenance, era));
            }
            if (profile.Settings.TryGetValue("RAIL_TEXTURE", out string? flat) && !string.IsNullOrWhiteSpace(flat))
            {
                var content = new StackPanel { Spacing = 2 };
                content.Children.Add(Text("Flat rail texture", 12, true));
                content.Children.Add(Text(Path.GetFileName(flat), 11));
                content.Children.Add(Text(LocalOverrides("RAIL_TEXTURE") ? "Rail class · local override below" : "Inherited from rail class", 10));
                inherited.Children.Add(Frame("Class_RAIL_TEXTURE", content, flat));
            }
              inheritedDetail.Content = inherited;
            };
            body.Children.Add(inheritedDetail);
        }
        foreach (var directive in InfrastructureDefinitions.Directives(draft.Text)
            .Where(d => d.Key.StartsWith('$') && !d.Key.Contains("BLUEPRINT", StringComparison.Ordinal))
            .DistinctBy(d => d.Key))
        {
            string key = directive.Key[1..], value = directive.Value ?? "";
            if (string.IsNullOrWhiteSpace(value)) continue;
            if (key.EndsWith("_MATERIAL", StringComparison.Ordinal) &&
                draft.Get(key[..^8] + "MODEL") is { Length: > 0 }) continue;
            if (DefinitionCatalogueReferences.Catalogue(draft.Family, key) is { } catalogue)
            {
                cards.Children.Add(CatalogueCard(key, catalogue, value, "Definition selection", era));
                continue;
            }
            if (DefinitionDraft.Extension(key) is not { } extension) continue;
            var content = new StackPanel { Spacing = 2 };
            content.Children.Add(Text(LocalLabel(key), 12, true));
            foreach (string file in value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                content.Children.Add(Text(Path.GetFileName(file), 11));
                if (extension == ".nmf")
                {
                    try
                    {
                        var bytes = draft.BridgeModels.GetValueOrDefault(key) ?? draft.LayoutAssets.GetValueOrDefault(file) ?? draft.ImportedAssets.GetValueOrDefault(file);
                        var size = Size(Configuration.Within(draft.AssetFolder, file), bytes);
                        content.Children.Add(Text(Dimensions(size.Height, size.Width, size.Length), 10));
                    }
                    catch (Exception ex) when (Unavailable(ex)) { content.Children.Add(Text("Dimensions unavailable", 10)); }
                }
            }
            if (key.EndsWith("_MODEL", StringComparison.Ordinal) && draft.Get(key[..^5] + "MATERIAL") is { Length: > 0 } material)
                content.Children.Add(Text(Path.GetFileName(material), 10));
            cards.Children.Add(Frame("Local_" + key, content, value));
        }
        body.Children.Add(cards); Child = body;
    }

    bool LocalOverrides(string key)
    {
        string[] localKeys = key switch
        {
            "BALLAST_MATERIAL" => ["BALLAST_TEXTURE", "BALLAST_MATERIAL"],
            "RAIL_MATERIAL" => ["RAIL_PROFILE_MATERIAL", "RAIL_MATERIAL"],
            "SLEEPER_MATERIAL" => ["SLEEPER_TEXTURE", "SLEEPER_MESH_MATERIAL", "SLEEPER_MODEL_MATERIAL", "SLEEPER_MATERIAL"],
            "WIRE_MATERIAL" => ["WIRE_TEXTURE", "WIRE_MATERIAL"],
            "CATANARY_SET" => ["CATANARY_SET", "POLE_MODEL"], _ => [key]
        };
        return localKeys.Any(k => !string.IsNullOrWhiteSpace(draft.Get(k)));
    }

    Control CatalogueCard(string key, string catalogue, string reference, string provenance, string era)
    {
        var content = new StackPanel { Spacing = 2 };
        content.Children.Add(Text(LocalLabel(key), 12, true));
        try
        {
            var found = DefinitionPreviewAssets.Find(runtimeRoot, catalogue, reference);
            if (found == null) throw new IOException("Catalogue asset unavailable");
            var entry = found.Entry; var appearance = entry;
            var eras = Property(entry, "era");
            if (eras.ValueKind == JsonValueKind.Object)
                appearance = Property(eras, era).ValueKind == JsonValueKind.Object ? Property(eras, era) : Property(eras, "default");
            var name = Text(String(entry, "name") ?? reference, 11);
            string? preview = String(appearance, "preview") ?? String(entry, "preview");
            if (!string.IsNullOrWhiteSpace(preview))
            {
                try
                {
                    var bitmap = MainWindow.CatalogueReadThumbnail(Configuration.Within(found.Owner, preview)); images.Add(bitmap);
                    var identity = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 5 };
                    identity.Children.Add(new Image { Width = 28, Height = 28, Source = bitmap, Stretch = Stretch.Uniform });
                    Grid.SetColumn(name, 1); identity.Children.Add(name); content.Children.Add(identity);
                }
                catch (Exception ex) when (Unavailable(ex)) { content.Children.Add(name); }
            }
            else content.Children.Add(name);
            if (String(appearance, "model") is { } model)
            {
                content.Children.Add(Text(Path.GetFileName(model), 10));
                try
                {
                    var size = Size(Configuration.Within(found.Owner, model));
                    content.Children.Add(Text(Dimensions(size.Height, size.Width, size.Length), 10));
                }
                catch (Exception ex) when (Unavailable(ex)) { content.Children.Add(Text("Dimensions unavailable", 10)); }
            }
            else if (String(appearance, "material") is { } material) content.Children.Add(Text(Path.GetFileName(material), 10));
        }
        catch (Exception ex) when (Unavailable(ex))
        {
            content.Children.Add(Text(reference, 11)); content.Children.Add(Text(ex.Message, 10));
        }
        content.Children.Add(Text(provenance, 10));
        return Frame("Catalogue_" + key, content, reference);
    }

    static string LocalLabel(string key) => key switch
    {
        "PRIMARY_MODEL" => "Deck", "SECONDARY_MODEL" => "Secondary deck", "PILLAR_MODEL" => "Pillar",
        "CATANARY_SET" => "Catenary", "RAIL_MATERIAL" => "Rail profile", "WIRE_MATERIAL" => "Wires",
        _ => DefinitionDraft.Label(key)
    };
    string Signature(string era)
    {
        var values = InfrastructureDefinitions.Directives(draft.Text)
            .Where(d => d.Key is "$RAIL_CLASS" or "$POWER_MODE" || DefinitionDraft.Extension(d.Key.TrimStart('$')) != null)
            .Select(d => d.Key + "=" + d.Value);
        string Staged(Dictionary<string, byte[]> assets) => string.Join(";", assets.OrderBy(a => a.Key, StringComparer.Ordinal)
            .Select(a => a.Key + ":" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(a.Value)));
        string stamp;
        try { var file = new FileInfo(Path.Combine(runtimeRoot, "config/infrastructure/rails/profiles/rail_classes.ini")); stamp = file.Exists ? file.LastWriteTimeUtc.Ticks + ":" + file.Length : "missing"; }
        catch (Exception ex) when (Unavailable(ex)) { stamp = "unavailable"; }
        return era + "|" + stamp + "|" + string.Join(";", values) + "|" + Staged(draft.BridgeModels) + "|" + Staged(draft.LayoutAssets) + "|" + Staged(draft.ImportedAssets);
    }
    (double Width, double Height, double Length) Size(string path, byte[]? bytes = null)
    {
        string key;
        if (bytes != null) key = path + ":staged:" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(bytes);
        else { var file = new FileInfo(path); key = file.FullName + ":" + file.LastWriteTimeUtc.Ticks + ":" + file.Length; }
        if (!dimensions.TryGetValue(key, out var size))
        {
            var model = bytes == null ? NmfReader.Read(path) : NmfReader.Read(bytes, path);
            if (model.Bounds.IsEmpty) throw new InvalidDataException("The model has no drawable geometry.");
            var extent = model.Bounds.Extent;
            dimensions[key] = size = (extent.X, extent.Y, extent.Z);
        }
        return size;
    }
    static Border Frame(string name, Control content, string detail)
    {
        var card = new Border { Name = "RailAsset_" + name, Width = 180, Padding = new(7, 4), Margin = new(0, 0, 5, 5),
            CornerRadius = new(4), BorderThickness = new(1), BorderBrush = Brush.Parse("#B6B39F"), Background = Brush.Parse("#FFFEF9"), Child = content };
        ToolTip.SetTip(card, detail); return card;
    }
    static TextBlock Text(string text, double size, bool bold = false) => new() { Text = text, FontSize = size,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, Foreground = Brush.Parse("#293529"),
        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    static JsonElement Property(JsonElement entry, string key) => entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(key, out var value) ? value : default;
    static string? String(JsonElement entry, string key) => Property(entry, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
    static string Dimensions(double h, double w, double l) => string.Format(CultureInfo.CurrentCulture, "H {0:0.###} · W {1:0.###} · L {2:0.###} m", h, w, l);
    static bool Unavailable(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException or JsonException or OverflowException;
    void ReleaseImages() { foreach (var image in images) image.Dispose(); images.Clear(); }
    public void Dispose() { disposed = true; Child = null; ReleaseImages(); dimensions.Clear(); }
}
