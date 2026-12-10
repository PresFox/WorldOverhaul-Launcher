using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace WorldOverhaul.Injector;

internal sealed class JunctionMarkingsEditor : StackPanel
{
    sealed record Marking(string Key, string Id, string Label, string AtlasHint);
    static readonly Marking[] Markings =
    [
        new("pedestrian_crossing", "Crossing", "Pedestrian crossing", "The crossing pattern repeats across the road."),
        new("intersection_stop_line", "StopLine", "Stop line", "Place the paint in the top atlas band, at rows 29–122 of a 1024-pixel texture."),
        new("intersection_shark_teeth", "SharkTeeth", "Shark teeth", "Place the teeth in the top atlas band, at rows 32–139 of a 1024-pixel texture.")
    ];
    readonly Window owner;
    readonly AssemblyDraft draft;
    readonly string era;
    readonly Action changed;
    readonly CatalogueAppearanceTable table = new(null, "Auto,*,Auto", "Preview", "Marking and texture", "Action");
    readonly TextBlock status = new() { Name = "JunctionMarkingsStatus", IsVisible = false, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    readonly List<(Marking Mark, Image Preview, TextBlock Filename, Button Change)> rows = [];
    bool importing;

    internal Func<FilePickerOpenOptions, Task<string?>>? PickFile { get; set; }

    internal JunctionMarkingsEditor(Window owner, AssemblyDraft draft, string era, Action changed)
    {
        this.owner = owner;
        this.draft = draft;
        this.era = era;
        this.changed = changed;
        Name = "JunctionMarkingsEditor";
        Spacing = 6;
        foreach (var mark in Markings)
        {
            var preview = new Image { Name = "JunctionMarking" + mark.Id + "Thumbnail", Width = 36, Height = 32, Stretch = Stretch.Uniform };
            var frame = new Border
            {
                Background = Brush.Parse("#444A49"), CornerRadius = new(3),
                Padding = new(2), VerticalAlignment = VerticalAlignment.Center, Child = preview
            };
            var filename = new TextBlock
            {
                Name = "JunctionMarking" + mark.Id + "Filename", FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var caption = CatalogueAppearanceTable.AssetLabel(mark.Label);
            caption.FontSize = 13;
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { caption, filename } };
            var change = CatalogueAppearanceTable.ActionButton("ChooseJunctionMarking" + mark.Id, "Choose texture", () => _ = Change(mark));
            change.MinWidth = 94;
            change.MinHeight = 32;
            change.FontSize = 12;
            change.Padding = new(7, 3);
            AutomationProperties.SetHelpText(change, mark.AtlasHint);
            ToolTip.SetTip(change, mark.AtlasHint + " Landscape artwork rotates 90° clockwise.");
            table.AddRow(frame, label, change);
            rows.Add((mark, preview, filename, change));
        }
        Children.Add(table);
        Children.Add(status);
        AttachedToVisualTree += (_, _) => RefreshRows();
        DetachedFromVisualTree += (_, _) =>
        {
            foreach (var (_, preview, _, _) in rows) SetImage(preview, null);
        };
    }

    void RefreshRows()
    {
        foreach (var (mark, preview, filename, change) in rows)
        {
            string? reference = draft.JunctionMarkingTexture(era, mark.Key);
            bool exists = draft.Exists(reference);
            filename.Text = reference == null ? "No texture selected" : Path.GetFileName(reference);
            ToolTip.SetTip(filename, reference == null ? mark.AtlasHint : reference + Environment.NewLine + mark.AtlasHint);
            change.Content = exists ? "Change texture" : "Choose texture";
            AutomationProperties.SetName(change, change.Content + " for " + mark.Label.ToLowerInvariant());
            ToolTip.SetTip(preview, null);
            Bitmap? bitmap = null;
            if (exists)
            {
                try { bitmap = MainWindow.CatalogueReadThumbnail(draft.Resolve(reference!)); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    ToolTip.SetTip(preview, "Thumbnail unavailable. " + ex.Message);
                }
            }
            SetImage(preview, bitmap);
        }
    }

    static void SetImage(Image preview, Bitmap? bitmap)
    {
        var old = preview.Source;
        preview.Source = bitmap;
        (old as IDisposable)?.Dispose();
    }

    async Task Change(Marking mark)
    {
        if (importing || !IsEffectivelyEnabled) return;
        importing = true;
        table.IsEnabled = false;
        DirectoryInfo? staging = null;
        try
        {
            var options = new FilePickerOpenOptions
            {
                Title = "Choose texture for " + mark.Label.ToLowerInvariant(),
                FileTypeFilter = [new FilePickerFileType("Textures (DDS, PNG, JPEG)") { Patterns = ["*.dds", "*.png", "*.jpg", "*.jpeg"] }]
            };
            string? path = PickFile is {} pick ? await pick(options) :
                (await owner.StorageProvider.OpenFilePickerAsync(options)).FirstOrDefault()?.TryGetLocalPath();
            if (path == null || !CanApply()) return;
            staging = Directory.CreateTempSubdirectory("wo-junction-marking-");
            string directory = staging.FullName;
            var result = await Task.Run(() => JunctionMarkingTextureImport.Prepare(path, directory));
            if (!CanApply()) return;
            draft.SetJunctionMarkingTexture(era, mark.Key, result.Path);
            RefreshRows();
            ShowStatus(result.Message, error: false);
            changed();
        }
        catch (Exception ex)
        {
            if (CanApply()) ShowStatus("The texture could not be imported. " + ex.Message, error: true);
        }
        finally
        {
            if (staging != null) Release(staging);
            importing = false;
            table.IsEnabled = true;
        }
    }

    bool CanApply() => owner.IsVisible && IsEffectivelyVisible && TopLevel.GetTopLevel(this) == owner;

    void ShowStatus(string message, bool error)
    {
        status.Text = message;
        status.Foreground = Brush.Parse(error ? "#9C352A" : "#2F6846");
        status.IsVisible = true;
    }

    static void Release(DirectoryInfo staging)
    {
        string expectedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        string path = Path.GetFullPath(staging.FullName);
        if (!string.Equals(Path.GetDirectoryName(path), expectedRoot, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(path).StartsWith("wo-junction-marking-", StringComparison.Ordinal)) return;
        try { Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
