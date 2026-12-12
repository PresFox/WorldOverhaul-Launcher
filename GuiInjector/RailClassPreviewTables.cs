using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

// Keep the tables tied to the last accepted scene. The native viewer resolves
// model variants, disabled entries and signal fallbacks before reporting them.
internal sealed class RailClassPreviewTables : Grid
{
    readonly Dictionary<string, RailClassAssetOption> catalogue = new(StringComparer.OrdinalIgnoreCase);
    readonly TextBlock era = new() { Name = "RailClassAssetEra", FontWeight = FontWeight.SemiBold,
        Foreground = Brush.Parse("#555D50"), HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 10, 0) };
    readonly ScrollViewer appearance = Table("RailClassAppearanceTable");
    readonly ScrollViewer packs = Table("RailClassPacksTable");

    internal RailClassPreviewTables(string runtime)
    {
        RowDefinitions = new("Auto,*");
        RowSpacing = 4;
        var tabs = DefinitionEditorHeader.TabStrip("RailClassTabs",
            DefinitionEditorHeader.Tab("Appearance", "RailClassTabAppearance"),
            DefinitionEditorHeader.Tab("Catenary & signals", "RailClassTabPacks"));
        tabs.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(tabs);
        Children.Add(era);
        SetRow(appearance, 1);
        SetRow(packs, 1);
        Children.Add(appearance);
        Children.Add(packs);
        packs.IsVisible = false;
        tabs.SelectionChanged += (_, _) =>
        {
            appearance.IsVisible = tabs.SelectedIndex == 0;
            packs.IsVisible = tabs.SelectedIndex == 1;
        };

        // Index only the display names. An unavailable catalogue must never
        // prevent the editor opening or the resolved filenames being shown.
        foreach (var family in new[] { "sleeper_models", "sleeper_materials", "rail_materials",
            "ballast", "rail_wires", "rail_catenary", "rail_signals" })
        {
            try
            {
                foreach (var file in CatalogueFiles.Read(runtime, family))
                foreach (var entry in file.Entries.EnumerateArray())
                {
                    string id = CatalogueIdentity.Reference(entry);
                    string folder = entry.TryGetProperty("asset_directory", out var dir) ? dir.GetString() ?? id : id;
                    string name = entry.TryGetProperty("name", out var label) ? label.GetString() ?? id : id;
                    catalogue[Configuration.Within(file.Folder, folder)] = new(id, name);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
                InvalidDataException or ArgumentException or InvalidOperationException) { }
        }
    }

    RailClassAssetOption? Find(string file)
    {
        // A pack may have a further subdirectory for each era.
        for (string? dir = Path.GetDirectoryName(file); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            if (catalogue.TryGetValue(dir, out var item)) return item;
        return null;
    }

    internal void ShowAssets(JsonElement reply, string selectedEra)
    {
        era.Text = char.ToUpperInvariant(selectedEra[0]) + selectedEra[1..] + " era";
        if (!reply.TryGetProperty("railAssets", out var assets))
        {
            appearance.Content = new TextBlock { Text = "This viewer does not report rail models." };
            packs.Content = new TextBlock { Text = "This viewer does not report rail packs." };
            return;
        }
        List<string[]> parts = [], equipment = [];
        bool hasCatenary = false;
        // Keep related surfaces together and both signal types next to one another.
        string[] order = ["sleeper", "guideway", "tower", "rail", "ballast", "flatRail", "flatSleeper",
            "contact", "wall", "train", "mast", "holder", "wire", "regular", "chain"];
        foreach (var item in assets.EnumerateArray().OrderBy(a => Array.IndexOf(order, a.GetProperty("role").GetString())))
        {
            string role = item.GetProperty("role").GetString()!;
            string model = item.GetProperty("model").GetString()!;
            string material = item.GetProperty("material").GetString()!;
            int count = item.GetProperty("count").GetInt32();
            string quantity = count == 0 ? "—" : count.ToString();
            string mesh = model.Length == 0 ? "Generated" : Path.GetFileName(model);
            string mtl = Path.GetFileName(material);
            var source = Find(model) ?? Find(material);
            string label = role switch
            {
                "ballast" => "Ballast", "rail" => "Rails", "sleeper" => "Sleepers",
                "flatSleeper" => "Sleeper surface", "flatRail" => "Rail surface",
                "train" => "Preview train", "guideway" => "Guideway", "tower" => "End tower",
                "wall" => "Metro wall", "contact" => "Contact rail",
                "mast" => "Catenary mast", "holder" => "Third-rail holder", "wire" => "Overhead wire",
                "regular" => "Regular signal", "chain" => "Chain signal", _ => "Model"
            };
            string origin = source?.Name ?? Path.GetFileName(Path.GetDirectoryName(model.Length > 0 ? model : material)) ?? "—";
            if (role is "mast" or "holder" or "wire" or "regular" or "chain")
            {
                hasCatenary |= role is "mast" or "holder" or "wire";
                equipment.Add([label, origin, source?.Reference ?? "—", mesh, mtl, quantity]);
            }
            else
            {
                if (role == "flatRail" && source == null) origin = "Rail class texture";
                if (role == "sleeper" && Find(material) is { } finish) mtl = finish.Name + " · " + mtl;
                parts.Add([label, origin, mesh, mtl, quantity]);
            }
        }
        if (!hasCatenary)
            equipment.Insert(0, ["Catenary", "No overhead equipment", "—", "—", "—", "—"]);
        appearance.Content = Rows("1.2*,2*,2*,2*,80",
            ["Component", "Source", "Model", "Material", "In view"], parts);
        packs.Content = Rows("1.2*,2*,2*,1.6*,1.6*,80",
            ["Component", "Pack", "Catalogue ID", "Model", "Material", "In view"], equipment);
    }

    static ScrollViewer Table(string name) => new()
    {
        Name = name, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new TextBlock { Text = "Loading rail assets…" }
    };

    static Grid Rows(string columns, string[] headings, List<string[]> entries)
    {
        var grid = new Grid { ColumnDefinitions = new(columns), Background = Brush.Parse("#C9C0AB"),
            ColumnSpacing = 1, RowSpacing = 1, Margin = new(1) };
        var header = Brush.Parse("#E5DDC8");
        var light = Brush.Parse("#FCF9F0");
        var alternate = Brush.Parse("#F5F0E3");
        for (int r = 0; r <= entries.Count; r++)
        {
            string[] row = r == 0 ? headings : entries[r - 1];
            grid.RowDefinitions.Add(new RowDefinition { Height = r == 0 ? GridLength.Auto : GridLength.Star, MinHeight = 26 });
            for (int c = 0; c < row.Length; c++)
            {
                var text = new TextBlock { Text = row[c], FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
                    FontWeight = r == 0 || c == 0 ? FontWeight.SemiBold : FontWeight.Normal,
                    VerticalAlignment = VerticalAlignment.Center, TextAlignment = c == row.Length - 1 ? TextAlignment.Center : TextAlignment.Left };
                ToolTip.SetTip(text, row[c]);
                var cell = new Border { Background = r == 0 ? header : r % 2 == 1 ? light : alternate,
                    Padding = new(9, 3), Child = text };
                SetRow(cell, r);
                SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
        return grid;
    }
}
