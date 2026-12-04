using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

// Uses the same detached renderer as Save. Viewing this image must never apply
// the live layout, stage assets, or write a definition/preview file.
internal sealed class RoadTopPreviewPanel : Border, IDisposable
{
    private readonly DefinitionDraft draft;
    private readonly Image image = new() {
        Name = "RoadTopPreviewImage", Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
        MaxWidth = 800, MaxHeight = 320, HorizontalAlignment = HorizontalAlignment.Left
    };
    private readonly TextBlock status = new() { Name = "RoadTopPreviewStatus", TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private Dictionary<string, byte[]>? previews;
    private Bitmap? bitmap;
    private long revision, renderedRevision = -1;
    private bool active, updating, disposed;
    private Task pending = Task.CompletedTask;
    internal event Action<byte[]>? IconGenerated;

    internal RoadTopPreviewPanel(DefinitionDraft draft)
    {
        this.draft = draft;
        Name = "RoadTopPreviewSettings";
        Padding = new Thickness(10); Margin = new Thickness(0, 8, 0, 0);
        BorderBrush = Brush.Parse("#C9BFA4"); BorderThickness = new Thickness(1);
        Background = Brush.Parse("#F8F3E8"); CornerRadius = new CornerRadius(3);
        var header = new TextBlock { Text = "Top-down preview", FontSize = 14, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var body = new StackPanel { Spacing = 8, Children = { header, image, status } };
        body.Children.Add(new TextBlock {
            Text = "Automatically saved with the road as preview_top.png using Mid-era assets.",
            FontSize = 11, Foreground = Brush.Parse("#706855"), TextWrapping = TextWrapping.Wrap
        });
        Child = body;
    }

    internal void SetActive(bool value)
    {
        active = value;
        if (active) _ = FlushAsync();
    }

    internal void Refresh()
    {
        revision++;
        if (active) _ = FlushAsync();
    }

    internal Task FlushAsync()
    {
        if(draft.IsEmptyNewRoad)return Task.CompletedTask;
        if (!disposed && active && !updating && renderedRevision != revision) pending = UpdateAsync();
        return pending;
    }

    private async Task UpdateAsync()
    {
        updating = true;
        try {
            while (!disposed && active && renderedRevision != revision) {
                long requested = revision;
                string text = draft.Text;
                var snapshot = new DefinitionDraft(draft.Root, "roads", draft.Source with { Original = text }) {
                    LayoutAssets = new(draft.LayoutAssets, StringComparer.OrdinalIgnoreCase), LibrarySource = draft.LibrarySource
                };
                status.Text = "Generating preview…"; status.IsVisible = true;
                try {
                    var result = await Task.Run(() => RoadLayoutRenderer.ExportTopPreviews(snapshot, text, includeIcon: true));
                    if (disposed) return;
                    if (requested != revision) continue;
                    previews = result; renderedRevision = requested;
                    ShowPreview(); status.Text = ""; status.IsVisible = false;
                    IconGenerated?.Invoke(result["icon.png"]);
                } catch (Exception error) {
                    if (disposed) return;
                    if (requested != revision) continue;
                    previews = null; image.Source = null; bitmap?.Dispose(); bitmap = null;
                    status.Text = "Top-down preview unavailable: " + error.Message; status.IsVisible = true;
                    return;
                }
            }
        } finally { updating = false; }
    }

    private void ShowPreview()
    {
        if (disposed || previews is null) return;
        using var stream = new MemoryStream(previews["preview_top.png"]);
        var next = new Bitmap(stream);
        image.Source = next; bitmap?.Dispose(); bitmap = next;
    }

    public void Dispose()
    {
        disposed = true; IconGenerated = null; previews = null; image.Source = null; bitmap?.Dispose(); bitmap = null;
    }
}
