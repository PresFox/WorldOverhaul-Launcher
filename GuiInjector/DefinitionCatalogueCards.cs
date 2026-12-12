using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private readonly Dictionary<(string Name, bool Muted), Bitmap> catalogueTiles = new();

    private sealed class DefinitionCardGrid : UniformGrid
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            const double minimumCardWidth = 194;
            if (double.IsFinite(availableSize.Width))
                Columns = Math.Max(1, (int)((availableSize.Width + ColumnSpacing) / (minimumCardWidth + ColumnSpacing)));
            return base.MeasureOverride(availableSize);
        }
    }

    private sealed class CatalogueCardList<T>(Panel grid, Control? create)
        where T : notnull
    {
        private readonly Dictionary<T, (Control Card, List<Bitmap> Images)> cache = new();

        public void Render(IEnumerable<T> visibleEntries, Func<T, List<Bitmap>, Control> build)
        {
            var entries = visibleEntries.ToArray();
            var visible = entries.ToHashSet();
            grid.Children.Clear();
            foreach (var old in cache.Keys.Where(entry => !visible.Contains(entry)).ToArray())
                Release(old);

            if (create != null) grid.Children.Add(create);

            foreach (var entry in entries)
            {
                if (!cache.TryGetValue(entry, out var cached))
                {
                    var images = new List<Bitmap>();
                    try
                    {
                        cached = (build(entry, images), images);
                        cache.Add(entry, cached);
                    }
                    catch
                    {
                        foreach (var image in images) image.Dispose();
                        throw;
                    }
                }
                grid.Children.Add(cached.Card);
            }
        }

        public Control? Find(T entry) => cache.TryGetValue(entry, out var cached) ? cached.Card : null;

        public void Release()
        {
            foreach (var entry in cache.Keys.ToArray()) Release(entry);
        }

        private void Release(T entry)
        {
            if (cache.Remove(entry, out var cached))
                foreach (var image in cached.Images) image.Dispose();
        }
    }

    internal static Panel CatalogueGrid() => new DefinitionCardGrid
    {
        Name = "CatalogueGrid", Columns = 1, ColumnSpacing = 10, RowSpacing = 10,
        HorizontalAlignment = HorizontalAlignment.Stretch
    };

    private static TextBlock CatalogueText(string value, double size, string color, bool bold = false) => new()
    {
        Text = value, FontSize = size, Foreground = Brush.Parse(color),
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
    };

    private Control CatalogueTypeIcon(string tile, string label, int size, bool muted)
    {
        var key = (tile, muted);
        if (!catalogueTiles.TryGetValue(key, out var bitmap))
        {
            var uri = new Uri($"avares://WorldOverhaul.Injector/assets/infrastructure-content-tiles/{tile}.png");
            if (!AssetLoader.Exists(uri))
            {
                var missing = CatalogueText("—", size * 0.7, "#666C63");
                AutomationProperties.SetName(missing, label + " icon unavailable");
                return missing;
            }
            using var stream = AssetLoader.Open(uri);
            using var original = muted ? Bitmap.DecodeToWidth(stream, 64) : null;
            bitmap = original == null ? Bitmap.DecodeToWidth(stream, 64) : CatalogueGrayscale(original);
            if (catalogueTiles.Count == 0)
                Closed += (_, _) => { foreach (var item in catalogueTiles.Values) item.Dispose(); catalogueTiles.Clear(); };
            catalogueTiles.Add(key, bitmap);
        }
        var image = new Image { Name = "CatalogueTypeIcon", Tag = tile, Source = bitmap, Width = size, Height = size, Stretch = Stretch.Uniform };
        AutomationProperties.SetName(image, label);
        ToolTip.SetTip(image, label);
        return image;
    }

    private static Bitmap CatalogueGrayscale(Bitmap source)
    {
        var result = new WriteableBitmap(source.PixelSize, source.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);
        try
        {
            using var buffer = result.Lock();
            source.CopyPixels(buffer, AlphaFormat.Premul);
            var pixels = new byte[buffer.Size.Width * 4];
            for (int y = 0; y < buffer.Size.Height; y++)
            {
                var address = buffer.Address + y * buffer.RowBytes;
                Marshal.Copy(address, pixels, 0, pixels.Length);
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    byte gray = (byte)((29 * pixels[i] + 150 * pixels[i + 1] + 77 * pixels[i + 2]) >> 8);
                    pixels[i] = pixels[i + 1] = pixels[i + 2] = gray;
                }
                Marshal.Copy(pixels, 0, address, pixels.Length);
            }
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    private static Image? CatalogueImage(string? path, bool muted, List<Bitmap> images)
    {
        if (path == null || !File.Exists(path)) return null;
        try
        {
            var thumbnail = CatalogueReadThumbnail(path);
            if (muted)
            {
                using var original = thumbnail;
                thumbnail = CatalogueGrayscale(original);
            }
            images.Add(thumbnail);
            var image = new Image { Source = thumbnail, Stretch = Stretch.Uniform, Opacity = muted ? .65 : 1 };
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
            return image;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    private static Control CatalogueArtworkFrame(Image? image, string caption, bool muted, bool single)
    {
        var missing = CatalogueText(single ? "Artwork unavailable" : "Unavailable", 11, "#62665C");
        missing.TextAlignment = TextAlignment.Center;
        var frame = new Border
        {
            Height = single ? 80 : 62, Padding = new(2), CornerRadius = new(3), BorderThickness = new(1),
            Background = Brush.Parse(muted ? "#E1E1E1" : "#F0EEE5"), BorderBrush = Brush.Parse(muted ? "#C8C8C8" : "#D8D4C4"),
            Child = (Control?)image ?? missing, ClipToBounds = true
        };
        AutomationProperties.SetName(frame, image == null ? single ? "Artwork unavailable" : caption + " unavailable" : caption);
        if (single) return frame;
        var text = CatalogueText(caption, 11, muted ? "#585858" : "#5B6558");
        text.TextAlignment = TextAlignment.Center;
        return new StackPanel { Spacing = 2, Children = { frame, text } };
    }

    internal static Bitmap CatalogueReadThumbnail(string path, int thumbSide = 160)
    {
        const int maxSide = 4096;
        using var file = File.OpenRead(path);
        if (file.Length is <= 0 or > DefinitionIcon.MaxBytes) throw new IOException("Preview is empty or exceeds 8 MiB.");
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        if (path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
        {
            if (bytes.Length < 128) throw new InvalidDataException("Incomplete DDS preview.");
            uint width = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(16));
            uint height = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12));
            if (width is < 1 or > maxSide || height is < 1 or > maxSide) throw new InvalidDataException("Unsupported DDS preview dimensions.");
            var rgba = WorldOverhaul.BuildingEditor.Formats.DdsImage.Decode(bytes, path);
            int factor = (Math.Max(rgba.Width, rgba.Height) + thumbSide - 1) / thumbSide;
            if (factor > 1) rgba = WorldOverhaul.BuildingEditor.Formats.DdsImage.Downsample(rgba, factor);
            var image = new WriteableBitmap(new PixelSize(rgba.Width, rgba.Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
            using var target = image.Lock();
            for (int y = 0; y < rgba.Height; y++)
                Marshal.Copy(rgba.Rgba, y * rgba.Width * 4, target.Address + y * target.RowBytes, rgba.Width * 4);
            return image;
        }
        var info = SkiaSharp.SKBitmap.DecodeBounds(bytes);
        if (info.Width is < 1 or > maxSide || info.Height is < 1 or > maxSide) throw new InvalidDataException("Unsupported preview dimensions.");
        using var stream = new MemoryStream(bytes, writable: false);
        return info.Width >= info.Height
            ? Bitmap.DecodeToWidth(stream, Math.Min(thumbSide, info.Width))
            : Bitmap.DecodeToHeight(stream, Math.Min(thumbSide, info.Height));
    }

    private Control CatalogueTypeButton(string label, string tile, bool selected, Action toggle)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(CatalogueTypeIcon(tile, label, 24, false));
        string ink = selected ? "#FFFFFF" : "#575D58";
        var text = CatalogueText(label, 13, ink, true);
        var state = CatalogueText(selected ? "ON" : "OFF", 10, ink, true);
        content.Children.Add(text); content.Children.Add(state);
        var button = new ToggleButton
        {
            Name = "CatalogueTypeButton", Tag = tile, Content = content, IsChecked = selected, MinHeight = 32,
            Padding = new(7, 3), CornerRadius = new(3), BorderThickness = new(1),
            Background = Brush.Parse(selected ? "#066EAD" : "#ECE9E2"),
            Foreground = Brush.Parse(ink), BorderBrush = Brush.Parse(selected ? "#005A9E" : "#AAA79F")
        };
        button.Template = new FuncControlTemplate<ToggleButton>((control, _) =>
        {
            var frame = new Border
            {
                CornerRadius = new(3), BorderThickness = new(1), Padding = new(7, 3),
                Child = new ContentPresenter { Content = control.Content }
            };
            frame.Bind(Border.BackgroundProperty, control.GetObservable(BackgroundProperty));
            frame.Bind(Border.BorderBrushProperty, control.GetObservable(BorderBrushProperty));
            return frame;
        });
        void Update()
        {
            bool on = button.IsChecked == true;
            button.Background = Brush.Parse(on ? button.IsPointerOver ? "#075E95" : "#066EAD" : "#ECE9E2");
            button.BorderBrush = Brush.Parse(button.IsKeyboardFocusWithin ? "#A84430" : on ? "#005A9E" : "#AAA79F");
            text.Foreground = state.Foreground = on ? Brushes.White : Brush.Parse("#575D58");
            state.Text = on ? "ON" : "OFF";
        }
        button.PropertyChanged += (_, e) =>
        {
            if (e.Property == ToggleButton.IsCheckedProperty || e.Property == IsPointerOverProperty || e.Property == IsKeyboardFocusWithinProperty) Update();
        };
        button.IsCheckedChanged += (_, _) => toggle();
        AutomationProperties.SetName(button, "Show " + label);
        return button;
    }

    internal static Control CatalogueCreateCard(Action? create)
    {
        var plus = CatalogueText("+", 31, "#FFFFFF");
        plus.TextAlignment = TextAlignment.Center;
        var badge = new Border
        {
            Child = plus, Width = 40, Height = 40, CornerRadius = new(6), Background = Brush.Parse("#316A4B"),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var label = CatalogueText("Create new", 17, "#28563D", true);
        label.TextAlignment = TextAlignment.Center;
        var button = new Button
        {
            Name = "CatalogueCreateCard", MinHeight = 195, Padding = new(8), CornerRadius = new(5),
            Background = Brush.Parse("#EAF2E8"), BorderBrush = Brush.Parse("#79A087"), BorderThickness = new(1.5),
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Content = new StackPanel { Spacing = 7, Children = { badge, label } }
        };
        UiAudience.SetMinimumMode(button, LauncherMode.ContentCreator);
        AutomationProperties.SetName(button, "Create new definition");
        if (create != null) button.Click += (_, _) => create();
        else
        {
            button.IsEnabled = false;
            var soon = CatalogueText("(coming soon)", 13, "#526553");
            soon.TextAlignment = TextAlignment.Center;
            ((StackPanel)button.Content).Children.Add(soon);
        }
        return button;
    }

    private static Control CatalogueFacts(IReadOnlyList<(string Label, string Value)> facts, bool muted)
    {
        var row = new Grid { Margin = new(9, 0), VerticalAlignment = VerticalAlignment.Bottom };
        foreach (var (label, value) in facts)
        {
            int col = row.ColumnDefinitions.Count;
            double share = label switch { "Lanes" => 0.7, "Speed" or "Walk speed" => 1.4, _ => 1 };
            row.ColumnDefinitions.Add(new ColumnDefinition(share, GridUnitType.Star));
            var caption = CatalogueText(label, 11, muted ? "#595959" : "#5B6558");
            var number = CatalogueText(value, 13, muted ? "#505050" : "#293529", true);
            caption.TextAlignment = number.TextAlignment = TextAlignment.Center;
            if (value.Length > 0 && (char.IsDigit(value[0]) || value[0] == '-'))
            {
                number.TextWrapping = TextWrapping.NoWrap;
                number.TextTrimming = TextTrimming.CharacterEllipsis;
                ToolTip.SetTip(number, value);
            }
            var cell = new Border
            {
                Padding = new(3, 4), BorderBrush = Brush.Parse(muted ? "#D1D1D1" : "#E3DFCF"),
                BorderThickness = new(col == 0 ? 0 : 1, 1, 0, 0),
                Child = new StackPanel { Children = { caption, number } }
            };
            Grid.SetColumn(cell, col); row.Children.Add(cell);
        }
        return row;
    }

    private Control CatalogueCardHeader(string name, string tile, string typeLabel, bool muted, string? subtitle = null)
    {
        var titleRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6 };
        var title = CatalogueText(name, 15, muted ? "#505050" : "#2B342A", true);
        title.MaxLines = 2; title.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(title, name);
        if (subtitle == null) titleRow.Children.Add(title);
        else
        {
            var detail = CatalogueText(CoreFriendly(subtitle), 11, muted ? "#595959" : "#5B6558");
            detail.MaxLines = 1;
            detail.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(detail, subtitle);
            titleRow.Children.Add(new StackPanel { Spacing = 2, Children = { title, detail } });
        }
        var type = CatalogueTypeIcon(tile, typeLabel, 23, muted);
        Grid.SetColumn(type, 1); titleRow.Children.Add(type);
        return new Border
        {
            Child = titleRow, MinHeight = 41, Padding = new(9, 6), CornerRadius = new(4, 4, 0, 0),
            Background = Brush.Parse(muted ? "#DADADA" : "#EAE2CD")
        };
    }

    private Button CatalogueEditButton(string label, Action edit, string name = "CatalogueEdit")
    {
        var editButton = EditorActionButton("Edit", edit);
        editButton.Name = name; editButton.MinWidth = 0; editButton.MinHeight = 29;
        editButton.FontSize = 13; editButton.Padding = new(7, 3);
        editButton.ContentTemplate = new FuncDataTemplate<string>((text, _) => new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4,
            Children = { CatalogueText("✎", 14, "#FFFFFF"), CatalogueText(text ?? "Edit", 13, "#FFFFFF", true) }
        });
        AutomationProperties.SetName(editButton, "Edit " + label);
        return editButton;
    }

    private static Border CatalogueCardFooter(Control actions, bool muted)
    {
        return new Border
        {
            Child = actions, Padding = new(7, 5), BorderThickness = new(0, 1, 0, 0), CornerRadius = new(0, 0, 4, 4),
            Background = Brush.Parse(muted ? "#E1E1E1" : "#F3F2E9"), BorderBrush = Brush.Parse(muted ? "#CBCBCB" : "#DDDCCA")
        };
    }

    private static Border CatalogueCardFrame(Control body, string name, object tag, bool muted)
    {
        var card = new Border
        {
            Name = "CatalogueDefinitionCard", Tag = tag, Child = body, MinHeight = 195, CornerRadius = new(5),
            BorderThickness = new(1), BorderBrush = Brush.Parse(muted ? "#B4B4B4" : "#B6B39F"),
            Background = Brush.Parse(muted ? "#EBEBEB" : "#FFFEF9")
        };
        AutomationProperties.SetName(card, name);
        return card;
    }

    private Control CatalogueCard(DefinitionCatalogueEntry entry, Action edit, Action<bool> enable, List<Bitmap> images)
    {
        var definition = entry.Definition;
        bool muted = definition.Disabled || definition.Error != null;
        var body = new Grid { RowDefinitions = new("Auto,Auto,*,Auto,Auto") };
        body.Children.Add(CatalogueCardHeader(definition.Name, entry.Tile, entry.TypeLabel, muted));

        var icon = CatalogueImage(definition.Icon, muted, images);
        var top = CatalogueImage(entry.TopPreview, muted, images);
        var art = new Grid { ColumnDefinitions = new(top == null ? "*" : "0.8*,1.7*"), ColumnSpacing = 7, Margin = new(9, 8, 9, 5) };
        art.Children.Add(CatalogueArtworkFrame(icon, "Icon", muted, single: top == null));
        if (top != null)
        {
            var preview = CatalogueArtworkFrame(top, "Top view", muted, single: false);
            Grid.SetColumn(preview, 1); art.Children.Add(preview);
        }
        Grid.SetRow(art, 1); body.Children.Add(art);
        var facts = CatalogueFacts(entry.Facts, muted);
        Grid.SetRow(facts, 2); body.Children.Add(facts);
        if (definition.Error != null)
        {
            var error = CatalogueText(definition.Error, 12, "#8A382E");
            error.Margin = new(9, 4); Grid.SetRow(error, 3); body.Children.Add(error);
        }
        var actions = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 2 };
        if (!muted) actions.Children.Add(CatalogueEditButton(definition.Name, edit));
        var toggle = new ToggleSwitch
        {
            Name = "CatalogueEnabled", IsChecked = !definition.Disabled, IsEnabled = definition.Error == null,
            OnContent = "Enabled", OffContent = "Disabled", FontSize = 12, MinWidth = 0, MinHeight = 28,
            Foreground = Brush.Parse(muted ? "#555555" : "#40503F"), VerticalAlignment = VerticalAlignment.Center
        };
        toggle.Resources["ToggleSwitchFillOn"] = Brush.Parse("#306849");
        toggle.IsCheckedChanged += (_, _) => enable(toggle.IsChecked == true);
        AutomationProperties.SetName(toggle, "Enable " + definition.Name);
        Grid.SetColumn(toggle, 2); actions.Children.Add(toggle);
        var footer = CatalogueCardFooter(actions, muted);
        Grid.SetRow(footer, 4); body.Children.Add(footer);
        return CatalogueCardFrame(body, definition.Name, entry, muted);
    }
}
