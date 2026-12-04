using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal sealed class CoreEraExamples : UserControl, IDisposable
{
    private static readonly (string Catalogue, string Directory, string Label)[] Examples =
    [
        ("props", "benches_standard_1", "Bench"),
        ("props", "bins_standard_2", "Bin"),
        ("lights", "side_1", "Side streetlight"),
        ("junctions", "native_1", "Traffic lights"),
        ("rail_catenary", "rail_catenary_native_3", "Rail catenaries"),
        ("rail_crossings", "native_1", "Railway crossings")
    ];
    private static readonly string[] Eras = ["old", "mid", "late"];
    private readonly string runtimeRoot;
    private readonly Button next = new()
    {
        Name = "CoreEraViewExample", Content = "View example", Padding = new(16, 8),
        Classes = { "editorAction", "secondaryAction" }, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock itemName = new() { IsVisible = false, FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly Grid previews = new() { IsVisible = false, ColumnDefinitions = new("*,*,*"), ColumnSpacing = 12 };
    private readonly TextBlock unavailable = new()
    {
        IsVisible = false, Text = "Era examples are unavailable in this installation.", TextWrapping = TextWrapping.Wrap
    };
    private readonly List<Bitmap> bitmaps = [];
    private int current = -1;
    private bool disposed;

    internal CoreEraExamples(string runtimeRoot)
    {
        this.runtimeRoot = runtimeRoot;
        Name = "CoreEraExamples";
        var body = new StackPanel { Spacing = 12 };
        var heading = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12 };
        var caption = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        caption.Children.Add(new TextBlock { Text = "See the difference", FontSize = 17, FontWeight = FontWeight.SemiBold });
        caption.Children.Add(itemName);
        heading.Children.Add(caption);
        Grid.SetColumn(next, 1); heading.Children.Add(next);
        body.Children.Add(heading);
        body.Children.Add(previews);
        body.Children.Add(unavailable);
        Content = body;
        next.Click += (_, _) => ShowNext();
    }

    private void ShowNext()
    {
        if (disposed) return;
        ClearImages();
        itemName.IsVisible = previews.IsVisible = unavailable.IsVisible = false;
        for (int offset = 1; offset <= Examples.Length; offset++)
        {
            int index = (current + offset) % Examples.Length;
            var example = Examples[index];
            var loaded = new List<Bitmap>();
            try
            {
                var catalogue = CatalogueFiles.Read(runtimeRoot, example.Catalogue).First();
                var entry = catalogue.Entries.EnumerateArray().FirstOrDefault(e =>
                    e.ValueKind == JsonValueKind.Object &&
                    e.TryGetProperty("asset_directory", out var directory) &&
                    directory.ValueKind == JsonValueKind.String && directory.GetString() == example.Directory);
                if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("era", out var eras)) continue;
                string assetRoot = Configuration.Within(catalogue.Folder, example.Directory);
                foreach (string era in Eras)
                {
                    string relative = eras.GetProperty(era).GetProperty("preview").GetString()
                        ?? throw new InvalidDataException("Missing era preview.");
                    using var stream = File.OpenRead(Configuration.Within(assetRoot, relative));
                    if (stream.Length > 16 * 1024 * 1024) throw new InvalidDataException("Era preview is too large.");
                    loaded.Add(Bitmap.DecodeToWidth(stream, 320));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                or InvalidOperationException or ArgumentException or KeyNotFoundException or NotSupportedException)
            {
                foreach (var bitmap in loaded) bitmap.Dispose();
                continue;
            }
            bitmaps.AddRange(loaded);
            for (int column = 0; column < Eras.Length; column++)
            {
                var card = new StackPanel { Spacing = 8 };
                card.Children.Add(new TextBlock
                {
                    Text = new[] { "Old", "Mid", "Late" }[column],
                    HorizontalAlignment = HorizontalAlignment.Center, FontWeight = FontWeight.SemiBold
                });
                var image = new Image { Source = loaded[column], Stretch = Stretch.Uniform };
                Avalonia.Automation.AutomationProperties.SetName(image, example.Label + ", " + Eras[column] + " era");
                card.Children.Add(new Border { Child = image, Height = 170, Background = Brush.Parse("#C9D5E4"), CornerRadius = new(3) });
                Grid.SetColumn(card, column);
                previews.Children.Add(card);
            }
            current = index;
            itemName.Text = example.Label;
            itemName.IsVisible = previews.IsVisible = true;
            next.Content = "View another";
            return;
        }
        unavailable.IsVisible = true;
    }

    private void ClearImages()
    {
        previews.Children.Clear();
        foreach (var bitmap in bitmaps) bitmap.Dispose();
        bitmaps.Clear();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        ClearImages();
        next.IsEnabled = false;
    }
}
