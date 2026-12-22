using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>Hosts the same browser for callers that do not yet have an editor viewport.</summary>
public sealed class OpenBuildingDialog : Window
{
    readonly OpenBuildingBrowser _browser;

    public OpenBuildingDialog(string gameRoot, string? workshopCachePath = null, BuildingSource initialSource = BuildingSource.Editor)
        : this(new BuildingSources(gameRoot, workshopCachePath), initialSource) { }

    public OpenBuildingDialog(EditorEnvironment environment, BuildingSource initialSource = BuildingSource.Editor)
        : this(new BuildingSources(environment), initialSource) { }

    OpenBuildingDialog(BuildingSources sources, BuildingSource initialSource)
    {
        Title = "Open building";
        Width = 900;
        Height = 640;
        MinWidth = 700;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        EditorTheme.Apply(this);
        _browser = new OpenBuildingBrowser(sources, initialSource);
        _browser.Finished += location => Close(location);
        Content = _browser;
        Opened += (_, _) => _browser.FocusSearch();
    }

    public BuildingSource CurrentSource => _browser.CurrentSource;
    public Task<BuildingLocation?> ShowAsync(Window owner) => ShowDialog<BuildingLocation?>(owner);
    public Task<BuildingPage> LoadPageAsync(BuildingSource source, string query, int offset, CancellationToken token = default) =>
        _browser.LoadPageAsync(source, query, offset, token);
}

internal sealed class OpenBuildingBrowser : UserControl
{
    const int PageSize = 60;
    const string AllTypes = "All types";
    static readonly IBrush Muted = EditorTheme.TextMuted;
    static readonly IBrush TagBack = EditorTheme.Chip;
    static readonly IBrush TagFore = EditorTheme.ChipText;
    // The four source buttons read as the launcher's tab strip (UI-R13a-J): the chosen one takes the
    // dark selected-tab colours, the others the strip's own cream.
    static readonly IBrush ActiveBack = EditorTheme.TabSelected;
    static readonly IBrush ActiveText = EditorTheme.TabSelectedText;
    static readonly IBrush IdleBack = EditorTheme.Tab;
    static readonly IBrush IdleText = EditorTheme.TextStrong;
    static readonly IBrush TabEdge = EditorTheme.TabBorder;

    readonly BuildingSources _sources;
    readonly Dictionary<BuildingSource, Button> _sourceButtons = new();
    readonly TextBox _search;
    readonly ComboBox _type = new()
    {
        Name = "OpenType", ItemsSource = new[] { AllTypes }, SelectedIndex = 0, IsEnabled = false,
        HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 34, FontSize = 13,
    };
    readonly ComboBox _worldOverhaul = new()
    {
        Name = "OpenWorldOverhaul", MinWidth = 196, MinHeight = 34, FontSize = 13,
        ItemsSource = new[] { "All buildings", "WorldOverhaul only", "Without WorldOverhaul" },
        SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch,
    };
    readonly TextBlock _count;
    readonly ListBox _list;
    readonly TextBlock _placeholder;
    readonly Button _showMore;
    readonly Button _openButton;
    readonly DropDownButton _languages = new() { Name = "BuildingLanguages", MinHeight = 34, MaxWidth = 180 };
    readonly List<string> _selectedLanguages;
    readonly Dictionary<string, Bitmap?> _pictures = new(StringComparer.Ordinal);
    readonly List<Image> _sourceArt = [];
    public event Action<BuildingLocation?>? Finished;

    BuildingSource _source;
    string? _selectedType;
    bool? _selectedWorldOverhaul;
    bool _updatingTypes, _warmedUp;
    readonly List<BuildingLocation> _entries = new();
    int _total;
    CancellationTokenSource? _cts;
    DispatcherTimer? _debounce;

    public OpenBuildingBrowser(BuildingSources buildingSources, BuildingSource initialSource)
    {
        _sources = buildingSources;
        _source = initialSource;
        _selectedLanguages = [.. _sources.Names.Defaults];
        BuildLanguagePicker();

        Name = "OpenBuildingBrowser";
        Background = EditorTheme.WindowBackground;
        var heading = new TextBlock
        {
            Text = "Open building", FontFamily = EditorTheme.DisplayFont, FontSize = 24,
            Foreground = EditorTheme.TextStrong, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var sourceGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), ColumnSpacing = 6 };
        var sources = new[] { BuildingSource.Editor, BuildingSource.Wip, BuildingSource.Native, BuildingSource.Workshop };
        for (int i = 0; i < sources.Length; i++)
        {
            var button = SourceButton(sources[i]);
            _sourceButtons[sources[i]] = button;
            Grid.SetColumn(button, i);
            sourceGrid.Children.Add(button);
        }
        sourceGrid.Name = "OpenSourceStrip";
        SizeChanged += (_, e) =>
        {
            double size = Math.Clamp(Math.Min((e.NewSize.Width - 120) / 4, e.NewSize.Height * 0.19), 92, 176);
            foreach (var art in _sourceArt) art.Width = art.Height = size;
        };

        _count = new TextBlock { Name = "OpenCount", FontSize = 13, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center };
        var refresh = EditorControls.Button("Refresh", RefreshSource);
        refresh.Name = "OpenRefresh";
        refresh.MinHeight = 34;
        refresh.FontSize = 13;
        ToolTip.SetTip(refresh, "Rescan this building source and reload its previews");
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 10, Margin = new Thickness(0, 0, 0, 12) };
        Grid.SetColumn(_count, 1);
        Grid.SetColumn(_languages, 2);
        Grid.SetColumn(refresh, 3);
        header.Children.Add(heading);
        header.Children.Add(_count);
        header.Children.Add(_languages);
        header.Children.Add(refresh);

        _search = new TextBox { Name = "OpenSearch", MinHeight = 34, FontSize = 13 };
        HighlightSource();
        _search.TextChanged += (_, _) => OnSearchChanged();
        AutomationProperties.SetName(_type, "Building type");
        AutomationProperties.SetName(_worldOverhaul, "WorldOverhaul filter");
        _type.SelectionChanged += (_, _) =>
        {
            if (_updatingTypes || _type.SelectedIndex < 0) return;
            string? type = _type.SelectedIndex == 0 ? null : _type.SelectedItem as string;
            if (_selectedType == type) return;
            _selectedType = type;
            Reload();
        };
        _worldOverhaul.SelectionChanged += (_, _) =>
        {
            bool? filter = _worldOverhaul.SelectedIndex switch { 1 => true, 2 => false, _ => null };
            if (_selectedWorldOverhaul == filter) return;
            _selectedWorldOverhaul = filter;
            Reload();
        };
        var searchRow = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,2*,Auto"), ColumnSpacing = 8, Margin = new Thickness(0, 12) };
        Grid.SetColumn(_type, 1);
        Grid.SetColumn(_worldOverhaul, 2);
        searchRow.Children.Add(_search);
        searchRow.Children.Add(_type);
        searchRow.Children.Add(_worldOverhaul);

        _list = new ListBox
        {
            Name = "OpenList",
            Background = EditorTheme.Panel,
            BorderBrush = EditorTheme.PanelBorder,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 8),
        };
        _list.SelectionChanged += (_, _) => OnSelectionChanged();
        _list.DoubleTapped += (_, _) => OpenSelected();

        _placeholder = new TextBlock
        {
            Name = "OpenPlaceholder",
            Text = "Loading buildings…",
            FontSize = 13,
            Foreground = Muted,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _showMore = EditorControls.Button("Show more", ShowMore);
        _showMore.Name = "OpenShowMore";
        _showMore.HorizontalAlignment = HorizontalAlignment.Center;
        _showMore.IsVisible = false;

        _openButton = EditorControls.PrimaryButton("Open", OpenSelected);
        _openButton.Name = "DialogOpen";
        _openButton.IsEnabled = false;
        _openButton.IsDefault = true;
        _openButton.HorizontalAlignment = HorizontalAlignment.Right;
        var cancel = EditorControls.Button("Cancel", () => Finished?.Invoke(null));
        cancel.Name = "DialogCancel";
        cancel.IsCancel = true;
        cancel.HorizontalAlignment = HorizontalAlignment.Left;
        foreach (var button in new[] { cancel, _openButton, _showMore })
        {
            button.MinWidth = 104;
            button.MinHeight = 36;
            button.FontSize = 14;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
        }
        var buttonsRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), Margin = new Thickness(0, 4, 0, 0) };
        Grid.SetColumn(_showMore, 1);
        Grid.SetColumn(_openButton, 2);
        buttonsRow.Children.Add(cancel);
        buttonsRow.Children.Add(_showMore);
        buttonsRow.Children.Add(_openButton);

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto"),
            Margin = new Thickness(16),
        };
        Grid.SetRow(sourceGrid, 1);
        Grid.SetRow(searchRow, 2);
        Grid.SetRow(_list, 3);
        Grid.SetRow(_placeholder, 3);
        Grid.SetRow(buttonsRow, 4);
        root.Children.Add(header);
        root.Children.Add(sourceGrid);
        root.Children.Add(searchRow);
        root.Children.Add(_list);
        root.Children.Add(_placeholder);
        root.Children.Add(buttonsRow);
        EditorControls.Restyle(root);
        Content = root;
        DetachedFromVisualTree += (_, _) =>
        {
            _debounce?.Stop();
            _cts?.Cancel();
            ClearRowsAndPictures();
            foreach (var art in _sourceArt) (art.Source as Bitmap)?.Dispose();
        };

        Load(_source, "", 0, append: false);
    }

    internal void FocusSearch() => _search.Focus();

    /// <summary>Loads one page of a source on a background task. The optional token cancels the
    /// <see cref="Task.Run"/> before it starts, which the stale-request discard uses.</summary>
    public Task<BuildingPage> LoadPageAsync(BuildingSource source, string query, int offset, CancellationToken token = default)
    {
        var selected = _selectedLanguages.ToArray();
        var type = source == _source ? _selectedType : null;
        var worldOverhaul = _selectedWorldOverhaul;
        return Task.Run(() => _sources.List(source, query, offset, PageSize, selected, type, worldOverhaul), token);
    }

    void BuildLanguagePicker()
    {
        var choices = new StackPanel { Spacing = 2, MinWidth = 205 };
        void Caption()
        {
            _languages.Content = _selectedLanguages.Count switch
            {
                0 => "Internal names", 1 => BuildingNames.Label(_selectedLanguages[0]),
                _ => $"{_selectedLanguages.Count} languages",
            };
            ToolTip.SetTip(_languages, "Building names and search · " +
                string.Join(", ", _selectedLanguages.Select(BuildingNames.Label)));
        }
        foreach (var language in _sources.Names.Languages.OrderByDescending(_selectedLanguages.Contains))
        {
            var check = new CheckBox
            {
                Content = BuildingNames.Label(language), IsChecked = _selectedLanguages.Contains(language),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            check.IsCheckedChanged += (_, _) =>
            {
                if (check.IsChecked == true) _selectedLanguages.Add(language);
                else _selectedLanguages.Remove(language);
                Caption();
                Reload();
            };
            choices.Children.Add(check);
        }
        Caption();
        _languages.Flyout = new Flyout { Content = new ScrollViewer { MaxHeight = 340, Content = choices } };
        AutomationProperties.SetName(_languages, "Building name languages");
        EditorControls.Paint(_languages, EditorTheme.Button, EditorTheme.ButtonHover, EditorTheme.ButtonPressed,
            EditorTheme.ButtonText, EditorTheme.ButtonBorder);
    }

    Button SourceButton(BuildingSource source)
    {
        var hint = _sources.SourceHint(source);
        var title = source switch
        {
            BuildingSource.Editor => "Local buildings",
            BuildingSource.Wip => "Workshop WIP",
            BuildingSource.Native => "Native game",
            BuildingSource.Workshop => "Workshop buildings",
            _ => throw new ArgumentOutOfRangeException(nameof(source)),
        };
        var panel = new StackPanel { Spacing = 5 };
        var asset = new Uri($"avares://WorldOverhaul.BuildingEditor/assets/icons/building-sources/{source}.png");
        if (AssetLoader.Exists(asset))
        {
            using var stream = AssetLoader.Open(asset);
            var image = new Image { Width = 128, Height = 128, Source = new Bitmap(stream), Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
            _sourceArt.Add(image);
            panel.Children.Add(image);
        }
        panel.Children.Add(new TextBlock
        {
            Text = title, FontWeight = FontWeight.SemiBold, FontSize = 14, TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        });
        var button = new Button
        {
            Name = "Source" + source,
            Content = panel,
            Padding = new Thickness(6, 9),
            MinHeight = 46,
            CornerRadius = new CornerRadius(EditorTheme.CardRadius),
            BorderBrush = TabEdge,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        AutomationProperties.SetName(button, title);
        AutomationProperties.SetHelpText(button, hint);
        ToolTip.SetTip(button, hint);
        button.Click += (_, _) => SelectSource(source);
        return button;
    }

    void SelectSource(BuildingSource source)
    {
        if (_source == source) return;
        _source = source;
        HighlightSource();
        SetTypes([]);
        Reload();
    }

    void RefreshSource()
    {
        _sources.Invalidate(_source);
        ClearRowsAndPictures();
        SetTypes([]);
        Reload();
    }

    void SetTypes(IReadOnlyList<string> types)
    {
        // The labels cover this whole source, even when the current query has no matches.
        // Replacing a ComboBox's items raises SelectionChanged while its selection is empty.
        if (_type.ItemsSource is string[] current && current.Skip(1).SequenceEqual(types)) return;
        _updatingTypes = true;
        try
        {
            string[] labels = [AllTypes, .. types];
            _type.ItemsSource = labels;
            _type.SelectedIndex = _selectedType == null ? 0 : Math.Max(0, Array.IndexOf(labels, _selectedType, 1));
            if (_type.SelectedIndex == 0) _selectedType = null;
            _type.IsEnabled = types.Count > 0;
        }
        finally { _updatingTypes = false; }
    }

    void HighlightSource()
    {
        bool workshop = _source is BuildingSource.Workshop or BuildingSource.Wip;
        _search.Watermark = workshop ? "Search Workshop ID, name, type or model" : "Search name, type, subtype or model";
        AutomationProperties.SetName(_search, workshop
            ? "Search by Workshop ID, name, internal name, type, subtype or model"
            : "Search by name, internal name, type, subtype or model");
        _languages.IsVisible = _source == BuildingSource.Native && _sources.Names.Languages.Length != 0;
        foreach (var (source, button) in _sourceButtons)
        {
            bool active = source == _source;
            var background = active ? ActiveBack : IdleBack;
            var foreground = active ? ActiveText : IdleText;
            button.Background = background;
            button.Foreground = foreground;
            EditorControls.Paint(button, background, active ? ActiveBack : EditorTheme.ButtonHover,
                background, foreground, TabEdge);
            if (button.Content is not StackPanel panel) continue;
            foreach (var text in panel.Children.OfType<TextBlock>()) text.Foreground = foreground;
        }
    }

    /// <summary>The source whose list is shown.</summary>
    public BuildingSource CurrentSource => _source;

    void OnSearchChanged()
    {
        _debounce?.Stop();
        _cts?.Cancel();
        ClearSelection();
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _debounce.Tick += (_, _) => { _debounce?.Stop(); Reload(); };
        _debounce.Start();
    }

    void Reload()
    {
        _debounce?.Stop();
        Load(_source, _search.Text ?? "", 0, append: false);
    }

    void ShowMore()
    {
        if (_cts != null || _entries.Count >= _total || !_list.IsEnabled) return;
        Load(_source, _search.Text ?? "", _entries.Count, append: true);
    }

    void ClearSelection()
    {
        _list.IsEnabled = false;
        _list.SelectedIndex = -1;
        _openButton.IsEnabled = false;
        _showMore.IsVisible = false;
    }

    async void Load(BuildingSource source, string query, int offset, bool append)
    {
        var cts = new CancellationTokenSource();
        _cts?.Cancel();
        _cts = cts;
        _showMore.IsEnabled = false;
        if (!append)
        {
            ClearSelection();
            _count.Text = "";
            _placeholder.Text = "Loading buildings…";
            _placeholder.IsVisible = true;
            _list.IsVisible = false;
        }
        try
        {
            var page = await LoadPageAsync(source, query, offset, cts.Token);
            if (cts.Token.IsCancellationRequested) return;
            _total = page.Total;
            if (!append)
            {
                _entries.Clear();
                _list.Items.Clear();
                SetTypes(page.Types);
                TrimPictures(page.Entries);
            }
            foreach (var location in page.Entries)
            {
                _entries.Add(location);
                _list.Items.Add(Row(location));
            }
            UpdateCount();
            bool empty = _entries.Count == 0;
            _list.IsEnabled = true;
            _list.IsVisible = !empty;
            _placeholder.IsVisible = empty;
            _placeholder.Text = empty ? "No matching buildings." : "";
            if (!_warmedUp)
            {
                _warmedUp = true;
                _sources.WarmUp();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (cts.Token.IsCancellationRequested) return;
            ClearSelection();
            _placeholder.Text = "Listing failed: " + ex.Message;
            _placeholder.IsVisible = true;
            _list.IsVisible = false;
        }
        finally
        {
            if (ReferenceEquals(_cts, cts)) _cts = null;
            cts.Dispose();
        }
    }

    void UpdateCount()
    {
        _count.Text = _entries.Count < _total ? $"{_entries.Count} of {_total} buildings"
            : _total == 1 ? "1 building" : $"{_total} buildings";
        _showMore.IsEnabled = true;
        _showMore.IsVisible = _entries.Count < _total;
        int remaining = _total - _entries.Count;
        _showMore.Content = $"Show {Math.Min(PageSize, remaining)} more";
    }

    ListBoxItem Row(BuildingLocation location)
    {
        var panel = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock
        {
            Text = location.DisplayName,
            FontWeight = FontWeight.SemiBold,
            FontSize = 15,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        foreach (var translation in location.Translations.Skip(1))
            panel.Children.Add(new TextBlock { Text = translation, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        if (location.Classification.Length > 0)
            panel.Children.Add(new TextBlock
            {
                Text = location.Classification, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
            });
        string info = location.Source == BuildingSource.Native ? location.InternalName :
            string.Join("  ·  ", new[] { location.InternalName, location.Detail }
                .Where(s => s.Length > 0 && s != location.DisplayName).Distinct());
        if (info.Length > 0 && info != location.DisplayName)
            panel.Children.Add(new TextBlock { Text = info, Foreground = Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        if (!location.Writable)
            panel.Children.Add(MakeTag("read-only"));
        if (location.Disabled is { } reason)
            panel.Children.Add(MakeTag("no model — " + reason));
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("64,*,Auto"), MinHeight = 60 };
        panel.Margin = new Thickness(14, 0, 0, 0);
        if (Picture(location) is { } bitmap)
        {
            var image = new Image { Width = 62, Height = 60, Stretch = Stretch.Uniform, Source = bitmap };
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
            row.Children.Add(image);
        }
        Grid.SetColumn(panel, 1);
        row.Children.Add(panel);
        if (location.IsWorldOverhaul && EditorTheme.Logo() is { } logo)
        {
            var badge = new Image
            {
                Source = logo, Width = 24, Height = 24, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(8, 0, 0, 0),
            };
            RenderOptions.SetBitmapInterpolationMode(badge, BitmapInterpolationMode.HighQuality);
            ToolTip.SetTip(badge, "WorldOverhaul");
            Grid.SetColumn(badge, 2);
            row.Children.Add(badge);
        }
        var item = new ListBoxItem { Content = row, Tag = location, IsEnabled = location.Openable,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 5) };
        string title = location.Classification.Length == 0
            ? location.DisplayName : $"{location.DisplayName}, {location.Classification}";
        AutomationProperties.SetName(item, location.IsWorldOverhaul ? title + ", WorldOverhaul" : title);
        if (location.Detail.Length > 0) ToolTip.SetTip(item, location.Detail);
        return item;
    }

    void ClearRowsAndPictures()
    {
        _list.Items.Clear();
        _entries.Clear();
        foreach (var bitmap in _pictures.Values) bitmap?.Dispose();
        _pictures.Clear();
    }

    // Keep at most one spare page between searches. Appended rows keep their pictures
    // until the list is replaced. The shared logo belongs to EditorTheme.
    void TrimPictures(IEnumerable<BuildingLocation> nextPage)
    {
        if (_pictures.Count <= PageSize) return;
        var keep = nextPage.Select(location => location.IniPath).ToHashSet(StringComparer.Ordinal);
        foreach (var key in _pictures.Keys.Where(key => !keep.Contains(key)).Skip(PageSize).ToArray())
            if (_pictures.Remove(key, out var bitmap)) bitmap?.Dispose();
    }

    Bitmap? Picture(BuildingLocation location)
    {
        if (!_pictures.TryGetValue(location.IniPath, out var bitmap))
            _pictures[location.IniPath] = bitmap = ReadPicture(location);
        return bitmap;
    }

    static Bitmap? ReadPicture(BuildingLocation location)
    {
        string[] stems = location.Source == BuildingSource.Native
            ? [Path.Combine("editor", "tool_" + location.Name)]
            : ["imagegui", "imgpreview", "preview", "previewimage", "workshopimage"];
        foreach (string stem in stems)
        foreach (string extension in new[] { ".png", ".dds", ".jpg", ".jpeg", ".bmp" })
        {
            string path = Path.Combine(location.Folder, stem + extension);
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length > 16 * 1024 * 1024) continue;
                if (extension == ".dds")
                {
                    var pixels = DdsImage.Decode(File.ReadAllBytes(path), path);
                    while (Math.Max(pixels.Width, pixels.Height) > 256) pixels = DdsImage.Downsample(pixels, 2);
                    unsafe
                    {
                        fixed (byte* bytes = pixels.Rgba)
                            return new Bitmap(PixelFormat.Rgba8888, AlphaFormat.Unpremul, (IntPtr)bytes,
                                new PixelSize(pixels.Width, pixels.Height), new Vector(96, 96), pixels.Width * 4);
                    }
                }
                using var input = File.OpenRead(path);
                return Bitmap.DecodeToWidth(input, 128);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                or ArgumentException or InvalidOperationException or NotSupportedException)
            {
                EditorLog.Write($"Cannot load building picture {path}. {ex.Message}");
            }
        }
        return null;
    }

    static Border MakeTag(string text) => new()
    {
        Background = TagBack,
        Padding = new Thickness(5, 1),
        CornerRadius = new CornerRadius(2),
        HorizontalAlignment = HorizontalAlignment.Left,
        Margin = new Thickness(0, 1, 0, 0),
        Child = new TextBlock { Text = text, FontSize = 10, Foreground = TagFore },
    };

    BuildingLocation? SelectedLocation() =>
        _list.SelectedItem is ListBoxItem { Tag: BuildingLocation location } ? location : null;

    void OnSelectionChanged() => _openButton.IsEnabled = _list.IsEnabled && SelectedLocation() is { Openable: true };

    void OpenSelected()
    {
        if (_list.IsVisible && _openButton.IsEnabled && SelectedLocation() is { Openable: true } location)
            Finished?.Invoke(location);
    }
}
