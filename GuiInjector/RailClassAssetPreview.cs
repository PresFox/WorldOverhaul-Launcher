using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

// Inspect the selected assets independently; class geometry is not a railway assembly.
internal sealed class RailClassAssetPreview : StackPanel, IDisposable
{
    readonly RailClassDraft draft;
    readonly string runtime;
    readonly Action<string>? log;
    readonly NativeAssetPreview preview;
    readonly ComboBox selection = new() { Name = "RailClassPreviewAsset", HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox era = new() { Name = "RailClassPreviewEra", ItemsSource = new[] { "Default", "Old", "Mid", "Late" }, SelectedIndex = 0, MinWidth = 100 };
    readonly TextBlock status = new() { Name = "RailClassPreviewStatus", FontSize = 12, TextWrapping = TextWrapping.Wrap };
    bool refreshing, disposed;
    string? shownId, shownScene;

    internal RailClassAssetPreview(RailClassDraft draft, string gameRoot, bool headless = false, Action<string>? log = null)
    {
        this.draft = draft; this.log = log;
        runtime = Path.Combine(gameRoot, "WorldOverhaul");
        Name = "RailClassAssetPreview"; Spacing = 6;
        Children.Add(new TextBlock { Text = "Selected asset preview", FontSize = 19, FontWeight = FontWeight.SemiBold });
        Children.Add(new TextBlock { Text = "Inspect the sleeper, materials or catenary separately. Track dimensions and placement are not assembled here.", FontSize = 12, TextWrapping = TextWrapping.Wrap });
        var controls = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        controls.Children.Add(selection); Grid.SetColumn(era, 1); controls.Children.Add(era); Children.Add(controls);
        ToolTip.SetTip(era, "Viewing era for catenary assets. This does not change the rail class or global era settings.");
        Avalonia.Automation.AutomationProperties.SetName(selection, "Rail class asset to preview");
        Avalonia.Automation.AutomationProperties.SetName(era, "Rail class viewing era");
        Children.Add(status);
        preview = new NativeAssetPreview(gameRoot, headless) { Height = 300 };
        Children.Add(preview);
        selection.SelectionChanged += (_, _) => { if (!refreshing) Show(); };
        era.SelectionChanged += (_, _) => { if (!refreshing) Refresh(); };
        Refresh();
    }

    internal void Refresh()
    {
        if (disposed) return;
        string? previous = (selection.SelectedItem as DefinitionPreviewAsset)?.Id;
        try
        {
            var choices = new List<DefinitionPreviewAsset>();
            DefinitionPreviewAssets.AddRailClass(choices, runtime, draft.Settings, ViewingEra);
            // Older profiles may still select a local rail texture instead of a material catalogue.
            if (string.IsNullOrWhiteSpace(draft.Settings.GetValueOrDefault("RAIL_MATERIAL")) && draft.Settings.GetValueOrDefault("RAIL_TEXTURE") is { Length: > 0 } texture)
            {
                string path = Configuration.Within(Configuration.Within(runtime, "config/infrastructure/rails/profiles"), texture);
                var plane = DefinitionPreviewAssets.Plane("rail-texture", path, NativeViewerSurfaceShaderProfile.RailTrack);
                choices.Add(new("class:RAIL_TEXTURE", "Rail class · Rail texture", new([], [plane with { Layer = plane.Layer with { MaterialIsTexture = true } }])));
            }
            refreshing = true;
            selection.ItemsSource = choices;
            selection.SelectedItem = choices.FirstOrDefault(item => item.Id == previous) ?? choices.FirstOrDefault();
            selection.IsEnabled = choices.Count > 1;
            refreshing = false;
            Show();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or ArgumentException)
        {
            refreshing = false; preview.IsVisible = false;
            status.Text = "Asset preview unavailable: " + error.Message;
            log?.Invoke(status.Text);
        }
    }

    string ViewingEra => era.SelectedIndex switch { 1 => "old", 2 => "mid", 3 => "late", _ => "default" };

    void Show()
    {
        if (disposed) return;
        if (selection.SelectedItem is not DefinitionPreviewAsset asset)
        {
            status.Text = "No selected rail-class assets are available to preview.";
            preview.IsVisible = false; shownId = shownScene = null;
            return;
        }
        era.IsEnabled = asset.Id.StartsWith("class:CATANARY_SET", StringComparison.Ordinal);
        status.Text = asset.Scene.Models.Count > 0 ? "Actual selected model and material · native game lighting" : "Material sample · native game shader";
        string signature = System.Text.Json.JsonSerializer.Serialize(asset.Scene);
        bool wasVisible = preview.IsVisible;
        preview.IsVisible = true;
        if (signature == shownScene && asset.Id == shownId && wasVisible) return;
        preview.ShowScene(asset.Scene, preserveView: shownId == asset.Id);
        shownId = asset.Id; shownScene = signature;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; preview.Dispose();
    }
}
