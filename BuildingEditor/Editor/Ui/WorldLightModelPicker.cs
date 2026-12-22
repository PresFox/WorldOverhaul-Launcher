using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Ui;

internal sealed class WorldLightModelPicker : Window
{
    readonly List<Image> _previews = [];
    readonly TextBlock _selection = EditorControls.Label("");
    readonly TextBlock _details = EditorControls.Caption("");
    readonly Button _select;
    ToggleButton? _selectedTile;
    WorldLightFixture? _selected;

    public WorldLightModelPicker(WorldLightCatalogue catalogue, WorldLightEra era, WorldLightFixture? current,
        bool allowModels = true, Bitmap? bulbIcon = null)
    {
        Name = "LampModelPicker";
        Title = "Change light model";
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Width = 930;
        Height = 624;
        MinWidth = 740;
        MinHeight = 370;
        EditorTheme.Apply(this);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var eraText = new TextBlock
        {
            Text = era == WorldLightEra.Default ? "Default" : $"{era} era",
            Foreground = EditorTheme.BandTextBright, FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(eraText, 1);
        header.Children.Add(new TextBlock
        {
            Text = "Light models", FontFamily = EditorTheme.DisplayFont, FontSize = 20,
            FontWeight = FontWeight.Bold, Foreground = EditorTheme.HeroText,
        });
        header.Children.Add(eraText);

        _select = EditorControls.PrimaryButton("Select model", () => Close(_selected));
        _select.Name = "LampModelSelect";
        _select.IsDefault = true;
        _select.IsEnabled = false;
        var cancel = EditorControls.Button("Cancel", () => Close());
        cancel.Name = "LampModelCancel";
        cancel.IsCancel = true;
        var buttons = EditorControls.Horizontal(cancel, _select);
        buttons.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(buttons, 1);
        _selection.FontWeight = FontWeight.SemiBold;
        _selection.Text = allowModels ? "Choose a light model" : "All fixture slots are in use. Choose a bare bulb.";
        var footer = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10,
            Children = { new StackPanel { Spacing = 2, Children = { _selection, _details } }, buttons },
        };

        var tiles = new UniformGrid { Columns = 5, Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.Top };
        foreach (var fixture in catalogue.Fixtures.OrderByDescending(f => f.Size == WorldLightSize.Bulb))
        {
            var variant = fixture.GetVariant(era);
            bool bulb = fixture.Size == WorldLightSize.Bulb;
            var tile = new ToggleButton
            {
                Name = "LampModel_" + fixture.Id, IsEnabled = variant != null && (bulb || allowModels),
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                Padding = new Thickness(2), Margin = new Thickness(4), CornerRadius = new CornerRadius(EditorTheme.CardRadius),
                BorderThickness = new Thickness(1),
                Content = new StackPanel
                {
                    Children =
                    {
                        new Border
                        {
                            Height = 100, Padding = new Thickness(4), Background = EditorTheme.Row,
                            Child = bulb ? new Image { Width = 60, Height = 60, Source = bulbIcon, Stretch = Stretch.Uniform } : Preview(variant),
                        },
                        new Border
                        {
                            Margin = new Thickness(4, 3), Height = 35,
                            Child = new TextBlock
                            {
                                Text = fixture.Name, FontSize = 12, FontWeight = FontWeight.SemiBold,
                                TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                                TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2,
                                VerticalAlignment = VerticalAlignment.Center,
                            },
                        },
                    },
                },
            };
            EditorControls.PaintChoice(tile);
            AutomationProperties.SetName(tile, fixture.Name);
            ToolTip.SetTip(tile, bulb ? "Bare point light without a fixture model" : $"{fixture.Name}\n{fixture.Surface} mount · {fixture.Size}");
            tile.Click += (_, _) => SelectModel(tile, fixture, era);
            tile.DoubleTapped += (_, _) => Close(fixture);
            tiles.Children.Add(tile);
            if (tile.IsEnabled && fixture.Id.Equals(current?.Id, StringComparison.OrdinalIgnoreCase))
                SelectModel(tile, fixture, era);
        }

        var gallery = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = tiles,
        };
        var actions = new Border
        {
            Background = EditorTheme.Panel, BorderBrush = EditorTheme.PanelBorder, BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(14, 10), Child = footer,
        };
        Grid.SetRow(gallery, 1);
        Grid.SetRow(actions, 2);
        Content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Children =
            {
                new Border { Background = EditorTheme.Band, Padding = new Thickness(15, 10), Child = header },
                gallery, actions,
            },
        };
        Opened += (_, _) => _selectedTile?.BringIntoView();
    }

    void SelectModel(ToggleButton tile, WorldLightFixture fixture, WorldLightEra era)
    {
        if (_selectedTile != null && _selectedTile != tile) _selectedTile.IsChecked = false;
        _selectedTile = tile;
        tile.IsChecked = true;
        _selected = fixture;
        _select.IsEnabled = true;
        _selection.Text = fixture.Name;
        _details.Text = fixture.Size == WorldLightSize.Bulb ? "Point light · No model · Maximum strength 50" :
            $"{fixture.Shape} · {fixture.Size} · {fixture.Surface} mount" +
            (fixture.GetVariant(era)?.Era == era ? "" : " · Default model");
    }

    Control Preview(WorldLightVariant? variant)
    {
        if (variant?.PreviewPath is { } path)
        {
            try
            {
                using var stream = File.OpenRead(path);
                var image = new Image { Source = Bitmap.DecodeToWidth(stream, 220), Stretch = Stretch.Uniform };
                _previews.Add(image);
                return image;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
                InvalidOperationException or NotSupportedException)
            {
                EditorLog.Write("WorldLight preview unavailable. " + ex.Message);
            }
        }
        var empty = EditorControls.Caption(variant == null ? "Unavailable" : "No preview");
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.VerticalAlignment = VerticalAlignment.Center;
        return empty;
    }

    protected override void OnClosed(EventArgs e)
    {
        foreach (var image in _previews)
        {
            var bitmap = image.Source as Bitmap;
            image.Source = null;
            bitmap?.Dispose();
        }
        _previews.Clear();
        base.OnClosed(e);
    }
}
