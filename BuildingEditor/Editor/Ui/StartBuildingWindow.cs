using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed class StartBuildingWindow : Window
{
    readonly EditorEnvironment _environment;
    readonly List<Bitmap> _previews = [];

    public (BuildingLocation Location, NativeViewerTerrainPreset? Terrain)? Choice { get; private set; }
    public event Action? Chosen;

    public StartBuildingWindow(EditorEnvironment environment, bool allowOpenExisting = true)
    {
        _environment = environment;
        Name = "StartBuildingWindow";
        Title = "Start new building";
        Width = 1170;
        Height = 550;
        MinWidth = 440;
        MinHeight = 390;
        WindowStartupLocation = allowOpenExisting ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        EditorTheme.Apply(this);

        var heading = new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = Title, FontFamily = EditorTheme.DisplayFont, FontSize = 36,
                    Foreground = EditorTheme.HeroText,
                },
                new TextBlock
                {
                    Text = "Choose an island for your building.", FontSize = 16,
                    Foreground = EditorTheme.BandText, TextWrapping = TextWrapping.Wrap,
                },
            },
        };
        var brand = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 20 };
        brand.Children.Add(new Image { Source = EditorTheme.Logo(), Width = 58, Height = 58, Stretch = Stretch.Uniform });
        Grid.SetColumn(heading, 1);
        brand.Children.Add(heading);
        var header = new Border { Background = EditorTheme.Band, Padding = new Thickness(28, 19), Child = brand };

        var cards = new UniformGrid
        {
            Columns = 4,
            MaxWidth = 1520,
            Margin = new Thickness(17, 15),
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                IslandCard("StartBuildingPlain", "plain", "Grassy plain",
                    "A level site 50 metres above the sea gives you room to build above ground and plenty of depth to build underground.",
                    NativeViewerTerrainPreset.BuildingPlain),
                IslandCard("StartBuildingCoast", "coast", "Coastline",
                    "Lay out your harbour along 300 metres of straight shoreline, with low, level ground behind the quays.",
                    NativeViewerTerrainPreset.BuildingCoast),
                IslandCard("StartBuildingMountains", "mountains", "Mountains",
                    "Cut mine entrances into the rocky slopes and use the level ground below for conveyors and processing buildings.",
                    NativeViewerTerrainPreset.BuildingMountains),
                IslandCard("StartBuildingBorder", "border", "Straight border",
                    "Lay out a customs house or border crossing on level grassland along a straight national border.",
                    NativeViewerTerrainPreset.BuildingBorder),
            },
        };
        SizeChanged += (_, e) => cards.Columns = e.NewSize.Width switch { < 640 => 1, < 1080 => 2, _ => 4 };
        var landscapes = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = cards,
        };

        var secondary = allowOpenExisting
            ? EditorControls.Button("Open existing building…", OpenExisting)
            : EditorControls.Button("Cancel", Close);
        secondary.Name = allowOpenExisting ? "StartBuildingOpenExisting" : "StartBuildingCancel";
        secondary.Padding = new Thickness(16, 7);
        secondary.FontSize = 14;
        secondary.HorizontalAlignment = HorizontalAlignment.Right;
        var footer = new Border
        {
            Background = EditorTheme.Panel, BorderBrush = EditorTheme.PanelBorder, BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(26, 12), Child = secondary,
        };
        var page = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        page.Children.Add(header);
        Grid.SetRow(landscapes, 1);
        page.Children.Add(landscapes);
        Grid.SetRow(footer, 2);
        page.Children.Add(footer);
        Content = page;
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
    }

    Button IslandCard(string controlName, string imageName, string title, string description, NativeViewerTerrainPreset terrain)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://WorldOverhaul.BuildingEditor/assets/building_editor/islands/{imageName}.jpg"));
        var bitmap = new Bitmap(stream);
        _previews.Add(bitmap);
        var preview = new Image { Source = bitmap, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapInterpolationMode(preview, BitmapInterpolationMode.HighQuality);
        var caption = new StackPanel
        {
            Margin = new Thickness(17, 15, 17, 19),
            Spacing = 7,
            Children =
            {
                new TextBlock { Text = title, FontSize = 23, FontFamily = EditorTheme.DisplayFont, Foreground = EditorTheme.TextStrong },
                new TextBlock { Text = description, FontSize = 15, LineHeight = 21, TextWrapping = TextWrapping.Wrap, Foreground = EditorTheme.Text },
            },
        };
        var card = new Button
        {
            Name = controlName,
            Margin = new Thickness(8),
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(EditorTheme.CardRadius),
            BorderThickness = new Thickness(2),
            BorderBrush = EditorTheme.CardBorder,
            Background = EditorTheme.Panel,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Top,
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = new StackPanel { Children = { preview, caption } },
        };
        EditorControls.Paint(card, EditorTheme.Panel, EditorTheme.Row, EditorTheme.SectionHeader, EditorTheme.Text, EditorTheme.CardBorder);
        card.Resources["ButtonBorderBrushPointerOver"] = EditorTheme.Accent;
        card.Resources["ButtonBorderBrushPressed"] = EditorTheme.Accent;
        AutomationProperties.SetName(card, title);
        AutomationProperties.SetHelpText(card, description);
        card.Click += (_, _) => Choose(BuildingStore.NewLocation(_environment.GameRoot), terrain);
        return card;
    }

    async void OpenExisting()
    {
        var dialog = new OpenBuildingDialog(_environment);
        if (await dialog.ShowAsync(this) is { } location)
            Choose(location, null);
    }

    void Choose(BuildingLocation location, NativeViewerTerrainPreset? terrain)
    {
        if (Choice.HasValue) return;
        Choice = (location, terrain);
        Chosen?.Invoke();
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        foreach (var preview in _previews) preview.Dispose();
    }
}
